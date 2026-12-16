using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using CheeseBoard.Core.ThreeD;

namespace CheeseBoard.Formats;

/// <summary>
/// STEP (AP214, millimetres): the model's exact solids (<see cref="Mesh3.Solids"/>) with planar, cylindrical and conical
/// faces, named and coloured. The plain form leaves out what an enclosure's design does without (leads, solder, colour
/// bands, wires and the board's hole grid, but not its screw holes: CAD kernels take many seconds to draw a face with a thousand holes), so a
/// board is a few dozen simple bodies; the detailed one has everything that is a solid.
/// </summary>
public sealed class StepExporter(bool detailed = false) : IModelExporter
{
    public string Id => detailed ? "step-detailed" : "step";

    public string Name => detailed ? "STEP, every detail" : "STEP (board and part bodies)";

    public string Extension => ".step";

    public byte[] Export(Scene3 scene)
    {
        var writer = new Writer();
        foreach (var mesh in scene.Meshes.Where(m => detailed || !m.IsDetail))
        {
            for (var i = 0; i < mesh.Solids.Length; ++i)
            {
                var solid = mesh.Solids[i] is ExtrudedSolid extruded ? extruded with { Holes = detailed ? extruded.Holes.AddRange(extruded.ScrewHoles) : extruded.ScrewHoles } : mesh.Solids[i];
                writer.Add(mesh.Solids.Length == 1 ? mesh.Name : $"{mesh.Name} {i + 1}", mesh.Color, solid);
            }
        }
        return Encoding.ASCII.GetBytes(writer.Finish());
    }

    /// <summary>An edge, and the way along it.</summary>
    private readonly record struct Use(int Edge, bool Forward)
    {
        public Use Back => this with { Forward = !Forward };
    }

    private sealed class Writer
    {
        private readonly StringBuilder _data = new();
        private readonly List<int> _solids = [];
        private readonly List<int> _styled = [];
        private readonly Dictionary<Rgba, int> _styles = [];
        private int _last;

        private int Put(string entity)
        {
            _data.Append('#').Append((++_last).ToString(CultureInfo.InvariantCulture)).Append('=').Append(entity).Append(";\n");
            return _last;
        }

        public void Add(string name, Rgba colour, Solid3 solid)
        {
            var faces = solid switch
            {
                ExtrudedSolid extruded => Extruded(extruded),
                RevolvedSolid revolved => Revolved(revolved),
                _ => [],
            };
            if (faces.Count == 0) return;
            var shell = Put($"CLOSED_SHELL('',({Refs(faces)}))");
            var brep = Put($"MANIFOLD_SOLID_BREP({Text(name)},#{shell})");
            _solids.Add(brep);
            _styled.Add(Put($"STYLED_ITEM('color',(#{Style(colour)}),#{brep})"));
        }

        private int Style(Rgba colour)
        {
            if (_styles.TryGetValue(colour, out var style)) return style;
            var rgb = Put($"COLOUR_RGB('',{N(colour.R / 255.0)},{N(colour.G / 255.0)},{N(colour.B / 255.0)})");
            var fill = Put($"FILL_AREA_STYLE('',(#{Put($"FILL_AREA_STYLE_COLOUR('',#{rgb})")}))");
            var side = Put($"SURFACE_SIDE_STYLE('',(#{Put($"SURFACE_STYLE_FILL_AREA(#{fill})")}))");
            return _styles[colour] = Put($"PRESENTATION_STYLE_ASSIGNMENT((#{Put($"SURFACE_STYLE_USAGE(.BOTH.,#{side})")}))");
        }

        // Geometry

        private int Point(Vec3 p) => Put($"CARTESIAN_POINT('',({N(p.X)},{N(p.Y)},{N(p.Z)}))");

        private int Direction(Vec3 d) => Put($"DIRECTION('',({N(d.X)},{N(d.Y)},{N(d.Z)}))");

        private int Vertex(Vec3 p) => Put($"VERTEX_POINT('',#{Point(p)})");

        private int Placement(Vec3 origin, Vec3 axis, Vec3 reference) =>
            Put($"AXIS2_PLACEMENT_3D('',#{Point(origin)},#{Direction(axis)},#{Direction(reference)})");

        private Use Line(int from, Vec3 a, int to, Vec3 b)
        {
            var length = (b - a).Length;
            var vector = Put($"VECTOR('',#{Direction((b - a) / length)},1.)");
            return new(Put($"EDGE_CURVE('',#{from},#{to},#{Put($"LINE('',#{Point(a)},#{vector})")},.T.)"), true);
        }

        // Counter-clockwise round the axis; a whole circle when it ends where it starts.
        private Use Arc(int from, Vec3 a, int to, Vec3 centre, Vec3 axis)
        {
            var radius = (a - centre).Length;
            return new(Put($"EDGE_CURVE('',#{from},#{to},#{Put($"CIRCLE('',#{Placement(centre, axis, (a - centre) / radius)},{N(radius)})")},.T.)"), true);
        }

        private int Loop(IEnumerable<Use> uses) =>
            Put($"EDGE_LOOP('',({Refs([.. uses.Select(u => Put($"ORIENTED_EDGE('',*,*,#{u.Edge},{(u.Forward ? ".T." : ".F.")})"))])}))");

        private int Face(int surface, bool sameSense, IEnumerable<Use> outer, IEnumerable<Use>? holes = null)
        {
            var bounds = new List<int> { Put($"FACE_OUTER_BOUND('',#{Loop(outer)},.T.)") };
            bounds.AddRange((holes ?? []).Select(h => Put($"FACE_BOUND('',#{Loop([h])},.T.)")));
            return Put($"ADVANCED_FACE('',({Refs(bounds)}),#{surface},{(sameSense ? ".T." : ".F.")})");
        }

        private int Plane(Vec3 at, Vec3 normal, Vec3 reference) => Put($"PLANE('',#{Placement(at, normal, reference)})");

        // Solids: each face's outline runs counter-clockwise seen from outside, so every edge is used once each way.

        private List<int> Extruded(ExtrudedSolid solid)
        {
            var axis = solid.Sweep.Normalized;
            var outline = Clean(solid.Outline);
            if (outline.Count < 2 || solid.Sweep.Length < 1e-9) return [];
            if (Area(outline, axis) < 0) outline = Reversed(outline);
            var n = outline.Count;
            var (bottom, top) = (outline.Select(p => p.At).ToArray(), outline.Select(p => p.At + solid.Sweep).ToArray());
            var (bottomVertex, topVertex) = (bottom.Select(Vertex).ToArray(), top.Select(Vertex).ToArray());
            var (along, above, up) = (new Use[n], new Use[n], new Use[n]);
            for (var i = 0; i < n; ++i)
            {
                var j = (i + 1) % n;
                if (outline[i].ArcCentre is { } centre)
                {
                    along[i] = Arc(bottomVertex[i], bottom[i], bottomVertex[j], centre, axis);
                    above[i] = Arc(topVertex[i], top[i], topVertex[j], centre + solid.Sweep, axis);
                }
                else
                {
                    along[i] = Line(bottomVertex[i], bottom[i], bottomVertex[j], bottom[j]);
                    above[i] = Line(topVertex[i], top[i], topVertex[j], top[j]);
                }
                up[i] = Line(bottomVertex[i], bottom[i], topVertex[i], top[i]);
            }
            var faces = new List<int>();
            for (var i = 0; i < n; ++i)
            {
                var j = (i + 1) % n;
                int surface;
                if (outline[i].ArcCentre is { } centre)
                {
                    var radius = bottom[i] - centre;
                    surface = Put($"CYLINDRICAL_SURFACE('',#{Placement(centre, axis, radius.Normalized)},{N(radius.Length)})");
                }
                else
                {
                    var edge = (bottom[j] - bottom[i]).Normalized;
                    surface = Plane(bottom[i], Vec3.Cross(edge, axis), edge);
                }
                faces.Add(Face(surface, true, [along[i], up[j], above[i].Back, up[i].Back]));
            }

            var reference = Perpendicular(axis);
            var (below, over) = (new List<Use>(), new List<Use>());
            foreach (var (centre, radius) in solid.Holes)
            {
                var (low, high) = (centre + reference * radius, centre + reference * radius + solid.Sweep);
                var (a, b) = (Vertex(low), Vertex(high));
                var (lower, upper, seam) = (Arc(a, low, a, centre, axis), Arc(b, high, b, centre + solid.Sweep, axis), Line(a, low, b, high));
                var wall = Put($"CYLINDRICAL_SURFACE('',#{Placement(centre, axis, reference)},{N(radius)})");
                faces.Add(Face(wall, false, [seam, upper, seam.Back, lower.Back]));
                below.Add(lower);
                over.Add(upper.Back);
            }
            faces.Add(Face(Plane(bottom[0], axis * -1, reference), true, along.Reverse().Select(u => u.Back), below));
            faces.Add(Face(Plane(top[0], axis, reference), true, above, over));
            return faces;
        }

        private List<int> Revolved(RevolvedSolid solid)
        {
            var length = solid.To - solid.From;
            if (length.Length < 1e-9) return [];
            var axis = length.Normalized;
            var reference = Perpendicular(axis);
            // Rings so close that they are one within a CAD kernel's tolerance are one; a straight run needs no ring in it.
            var rings = new List<(Vec3 Centre, double At, double Radius)>();
            foreach (var (at, radius) in solid.Profile)
            {
                var along = at * length.Length;
                if (rings.Count > 0 && along - rings[^1].At < 1e-3) continue;
                if (rings.Count > 1 && Math.Abs(rings[^1].Radius - radius) < 1e-6 && Math.Abs(rings[^2].Radius - radius) < 1e-6) rings.RemoveAt(rings.Count - 1);
                rings.Add((solid.From + axis * along, along, radius));
            }
            if (rings.Count < 2) return [];
            var points = rings.Select(r => r.Centre + reference * r.Radius).ToArray();
            var vertices = points.Select(Vertex).ToArray();
            var circles = rings.Select((r, i) => Arc(vertices[i], points[i], vertices[i], r.Centre, axis)).ToArray();
            var faces = new List<int>();
            for (var i = 0; i + 1 < rings.Count; ++i)
            {
                var (r0, r1) = (rings[i].Radius, rings[i + 1].Radius);
                var seam = Line(vertices[i], points[i], vertices[i + 1], points[i + 1]);
                // A cone's surface is given at its narrow end, opening along its axis.
                var surface = Math.Abs(r1 - r0) < 1e-6
                    ? Put($"CYLINDRICAL_SURFACE('',#{Placement(rings[i].Centre, axis, reference)},{N(r0)})")
                    : Put($"CONICAL_SURFACE('',#{Placement(rings[r1 > r0 ? i : i + 1].Centre, r1 > r0 ? axis : axis * -1, reference)},{N(Math.Min(r0, r1))},{N(Math.Atan(Math.Abs(r1 - r0) / (rings[i + 1].At - rings[i].At)))})");
                faces.Add(Face(surface, true, [circles[i], seam, circles[i + 1].Back, seam.Back]));
            }
            faces.Add(Face(Plane(rings[0].Centre, axis * -1, reference), true, [circles[0].Back]));
            faces.Add(Face(Plane(rings[^1].Centre, axis, reference), true, [circles[^1]]));
            return faces;
        }

        // Without points that lie on the one before them.
        private static List<OutlinePoint> Clean(ImmutableArray<OutlinePoint> outline)
        {
            var result = new List<OutlinePoint>();
            foreach (var p in outline)
            {
                if (result.Count > 0 && (p.At - result[^1].At).Length < 1e-3) result[^1] = p with { At = result[^1].At };
                else result.Add(p);
            }
            while (result.Count > 1 && (result[^1].At - result[0].At).Length < 1e-3) result.RemoveAt(result.Count - 1);
            return result;
        }

        // The same outline the other way round: an arc belongs to the point it starts from, so it moves to the other end.
        private static List<OutlinePoint> Reversed(List<OutlinePoint> outline)
        {
            var n = outline.Count;
            return [.. Enumerable.Range(0, n).Select(i => new OutlinePoint(outline[n - 1 - i].At, outline[(2 * n - 2 - i) % n].ArcCentre))];
        }

        private static double Area(List<OutlinePoint> outline, Vec3 axis)
        {
            var sum = Vec3.Zero;
            for (var i = 0; i < outline.Count; ++i) sum += Vec3.Cross(outline[i].At - outline[0].At, outline[(i + 1) % outline.Count].At - outline[0].At);
            return Vec3.Dot(sum, axis);
        }

        private static Vec3 Perpendicular(Vec3 axis) => Vec3.Cross(axis, Math.Abs(axis.Z) < 0.9 ? new(0, 0, 1) : new(1, 0, 0)).Normalized;

        public string Finish()
        {
            var length = Put("(LENGTH_UNIT()NAMED_UNIT(*)SI_UNIT(.MILLI.,.METRE.))");
            var angle = Put("(NAMED_UNIT(*)PLANE_ANGLE_UNIT()SI_UNIT($,.RADIAN.))");
            var solid = Put("(NAMED_UNIT(*)SI_UNIT($,.STERADIAN.)SOLID_ANGLE_UNIT())");
            var precision = Put($"UNCERTAINTY_MEASURE_WITH_UNIT(LENGTH_MEASURE(1.E-5),#{length},'distance_accuracy_value','confusion accuracy')");
            var context = Put($"(GEOMETRIC_REPRESENTATION_CONTEXT(3)GLOBAL_UNCERTAINTY_ASSIGNED_CONTEXT((#{precision}))GLOBAL_UNIT_ASSIGNED_CONTEXT((#{length},#{angle},#{solid}))REPRESENTATION_CONTEXT('',''))");
            var origin = Placement(Vec3.Zero, new(0, 0, 1), new(1, 0, 0));
            var shape = Put($"ADVANCED_BREP_SHAPE_REPRESENTATION('',({Refs([origin, .. _solids])}),#{context})");
            var application = Put("APPLICATION_CONTEXT('core data for automotive mechanical design processes')");
            Put($"APPLICATION_PROTOCOL_DEFINITION('international standard','automotive_design',2000,#{application})");
            var product = Put($"PRODUCT('Board','Board','',(#{Put($"PRODUCT_CONTEXT('',#{application},'mechanical')")}))");
            Put($"PRODUCT_RELATED_PRODUCT_CATEGORY('part',$,(#{product}))");
            var formation = Put($"PRODUCT_DEFINITION_FORMATION('','',#{product})");
            var definition = Put($"PRODUCT_DEFINITION('design','',#{formation},#{Put($"PRODUCT_DEFINITION_CONTEXT('part definition',#{application},'design')")})");
            Put($"SHAPE_DEFINITION_REPRESENTATION(#{Put($"PRODUCT_DEFINITION_SHAPE('','',#{definition})")},#{shape})");
            if (_styled.Count > 0) Put($"MECHANICAL_DESIGN_GEOMETRIC_PRESENTATION_REPRESENTATION('',({Refs(_styled)}),#{context})");
            return "ISO-10303-21;\nHEADER;\nFILE_DESCRIPTION(('A board from CheeseBoard'),'2;1');\n"
                + "FILE_NAME('board.step','1970-01-01T00:00:00',(''),(''),'CheeseBoard','CheeseBoard','');\n"
                + "FILE_SCHEMA(('AUTOMOTIVE_DESIGN { 1 0 10303 214 1 1 1 1 }'));\nENDSEC;\nDATA;\n" + _data + "ENDSEC;\nEND-ISO-10303-21;\n";
        }

        private static string Refs(IReadOnlyCollection<int> ids) => string.Join(',', ids.Select(i => FormattableString.Invariant($"#{i}")));

        // A real always has its point in STEP; minus zero is zero.
        private static string N(double v)
        {
            var text = Math.Round(v, 9).ToString("0.0########", CultureInfo.InvariantCulture);
            return text == "-0.0" ? "0.0" : text;
        }

        // Plain ASCII: a quote is doubled, anything else STEP would need an escape for becomes _.
        private static string Text(string s) => $"'{string.Concat(s.Select(c => c is '\'' ? "''" : c is '\\' or < ' ' or > '~' ? "_" : c.ToString()))}'";
    }
}
