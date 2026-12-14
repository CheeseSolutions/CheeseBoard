namespace CheeseBoard.Core.ThreeD;

/// <summary>A pinhole camera: where it is, its right, up and backward (toward the eye) axes, and the focal length in
/// pixels of the image it renders.</summary>
public readonly record struct Camera(Vec3 Eye, Vec3 Right, Vec3 Up, Vec3 Back, double Focal);

/// <summary>
/// A small software renderer for a <see cref="Scene3"/>: a depth buffer (so leads, bands and marks a hair off a face
/// come out in the right order whatever the angle), normals smoothed across the facets of round shapes but not across
/// edges, per-pixel light (a key light, a fill and a highlight), see-through meshes blended after the solid ones, and
/// supersampling against jagged edges, and on request a soft shade where one thing stands close in front of another. It needs no GPU, so it runs anywhere, headless tests included.
/// </summary>
public sealed class Rasterizer
{
    // Facets meeting at less than this (cosine of about 63°) are one round surface; sharper meet at an edge.
    private const double SmoothCosine = 0.45;
    private const double Near = 0.5;

    private readonly Triangle[] _opaque;
    private readonly Triangle[] _transparent;
    private float[] _depth = [];
    private int[] _colour = [];
    private Projected[] _opaqueOnScreen = [];
    private float[] _top = [];
    private float[] _bottom = [];

    private readonly record struct Triangle(Vec3 A, Vec3 B, Vec3 C, Vec3 NA, Vec3 NB, Vec3 NC, Vec3 Face, Rgba Color);

    public Rasterizer(Scene3 scene)
    {
        var triangles = scene.Meshes.SelectMany(Smooth).ToList();
        _opaque = [.. triangles.Where(t => t.Color.A == 255)];
        _transparent = [.. triangles.Where(t => t.Color.A < 255)];
    }

    public int TriangleCount => _opaque.Length + _transparent.Length;

    // Each corner's normal: the mean of the faces that share the corner and lie within the smoothing angle of its own.
    private static IEnumerable<Triangle> Smooth(Mesh3 mesh)
    {
        var faces = Enumerable.Range(0, mesh.TriangleCount).Select(mesh.Normal).ToArray();
        // Weighted by area, so a big flat face keeps its direction where a narrow bevel meets it (and the bevel, between
        // two big faces, turns from one to the other: a rounded edge).
        var areas = Enumerable.Range(0, mesh.TriangleCount)
            .Select(t => Vec3.Cross(mesh.Corners[3 * t + 1] - mesh.Corners[3 * t], mesh.Corners[3 * t + 2] - mesh.Corners[3 * t]).Length).ToArray();
        static (long, long, long) Key(Vec3 v) => ((long)Math.Round(v.X * 1e4), (long)Math.Round(v.Y * 1e4), (long)Math.Round(v.Z * 1e4));
        var shared = new Dictionary<(long, long, long), List<int>>();
        for (var i = 0; i < mesh.Corners.Length; ++i)
        {
            var key = Key(mesh.Corners[i]);
            if (!shared.TryGetValue(key, out var list)) shared[key] = list = [];
            list.Add(i / 3);
        }
        Vec3 Normal(int corner)
        {
            var own = faces[corner / 3];
            var sum = Vec3.Zero;
            foreach (var t in shared[Key(mesh.Corners[corner])])
            {
                if (Vec3.Dot(faces[t], own) > SmoothCosine) sum += faces[t] * areas[t];
            }
            return sum.Normalized;
        }
        for (var t = 0; t < mesh.TriangleCount; ++t)
        {
            var i = 3 * t;
            yield return new(mesh.Corners[i], mesh.Corners[i + 1], mesh.Corners[i + 2], Normal(i), Normal(i + 1), Normal(i + 2), faces[t], mesh.Color);
        }
    }

    /// <summary>
    /// Renders into <paramref name="pixels"/> (<paramref name="width"/> × <paramref name="height"/>, BGRA as one int per
    /// pixel, opaque), drawing <paramref name="supersample"/>² samples per pixel. The camera's focal length is in output
    /// pixels.
    /// </summary>
    /// <param name="contactShade">Above 0, surfaces close behind something nearer are darkened: parts get a soft shadow
    /// where they meet the board. It is the reach of that shadow in millimetres.</param>
    public void Render(Camera camera, int width, int height, int supersample, Rgba background, int[] pixels, double contactShade = 0)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pixels.Length, width * height);
        var ss = Math.Max(1, supersample);
        var (w, h) = (width * ss, height * ss);
        if (_depth.Length != w * h)
        {
            _depth = new float[w * h];
            _colour = new int[w * h];
        }
        Array.Clear(_depth);
        Array.Fill(_colour, Pack(background.R, background.G, background.B));

        // Project every triangle once, then fill horizontal bands of the image in parallel: a band only writes its own
        // rows, so the bands need no locks, and each draws the see-through triangles last, far to near.
        var light = new Lighting(camera);
        var view = new View(camera, w, h, camera.Focal * ss);
        if (_opaqueOnScreen.Length != _opaque.Length) _opaqueOnScreen = new Projected[_opaque.Length];
        if (_top.Length != _opaque.Length) (_top, _bottom) = (new float[_opaque.Length], new float[_opaque.Length]);
        Parallel.For(0, _opaque.Length, i =>
        {
            var t = _opaque[i];
            var p = Vec3.Dot(t.Face, camera.Eye - t.A) > 0 ? Project(t, view, flip: false) : default;
            _opaqueOnScreen[i] = p;
            (_top[i], _bottom[i]) = p.Visible ? ((float)p.Top, (float)p.Bottom) : (float.MaxValue, float.MinValue);
        });
        var glass = _transparent
            .Select(t => (Triangle: t, Depth: -Vec3.Dot((t.A + t.B + t.C) / 3 - camera.Eye, camera.Back)))
            .OrderByDescending(x => x.Depth)
            .Select(x => Project(x.Triangle, view, flip: Vec3.Dot(x.Triangle.Face, camera.Eye - x.Triangle.A) < 0))
            .ToArray();
        var bands = Math.Clamp(Environment.ProcessorCount * 2, 1, Math.Max(1, h / 8));
        Parallel.For(0, bands, band =>
        {
            var (y0, y1) = (band * h / bands, (band + 1) * h / bands - 1);
            for (var i = 0; i < _opaque.Length; ++i)
            {
                if (_top[i] <= y1 + 1 && _bottom[i] >= y0 - 1) Draw(in _opaqueOnScreen[i], light, w, y0, y1, blend: false);
            }
            foreach (var onScreen in glass)
            {
                if (onScreen.Visible) Draw(in onScreen, light, w, y0, y1, blend: true);
            }
        });

        if (contactShade > 0) Shade(w, h, contactShade * camera.Focal * ss);

        // Each output pixel is the mean of its samples.
        var n = ss * ss;
        Parallel.For(0, height, y =>
        {
            for (var x = 0; x < width; ++x)
            {
                int r = 0, g = 0, b = 0;
                for (var sy = 0; sy < ss; ++sy)
                {
                    var row = (y * ss + sy) * w + x * ss;
                    for (var sx = 0; sx < ss; ++sx)
                    {
                        var c = _colour[row + sx];
                        r += (c >> 16) & 0xff;
                        g += (c >> 8) & 0xff;
                        b += c & 0xff;
                    }
                }
                pixels[y * width + x] = Pack(r / n, g / n, b / n);
            }
        });
    }

    private float[] _blurRow = [];
    private float[] _blur = [];

    // Darkens what lies just behind something nearer (unsharp masking of the depth buffer): each sample is compared with
    // the mean depth around it, and the farther behind that it is, the darker. reach is millimetres × focal length, so
    // the neighbourhood is that many millimetres wide at each sample's own depth, on average.
    private void Shade(int w, int h, double reach)
    {
        if (_blur.Length != w * h) (_blurRow, _blur) = (new float[2 * w * h], new float[2 * w * h]);
        double sum = 0;
        long count = 0;
        for (var i = 0; i < _depth.Length; i += 7)
        {
            if (_depth[i] <= 0) continue;
            sum += 1 / _depth[i];
            ++count;
        }
        if (count == 0) return;
        var mean = sum / count;
        var radius = Math.Clamp((int)(reach / mean), 2, 48);

        // Sum and count of the depths within the radius: along the rows, then down the columns.
        Parallel.For(0, h, y =>
        {
            var row = y * w;
            float total = 0, n = 0;
            for (var x = 0; x < Math.Min(radius, w); ++x)
            {
                if (_depth[row + x] > 0) (total, n) = (total + 1 / _depth[row + x], n + 1);
            }
            for (var x = 0; x < w; ++x)
            {
                var (enter, leave) = (x + radius, x - radius - 1);
                if (enter < w && _depth[row + enter] > 0) (total, n) = (total + 1 / _depth[row + enter], n + 1);
                if (leave >= 0 && _depth[row + leave] > 0) (total, n) = (total - 1 / _depth[row + leave], n - 1);
                _blurRow[2 * (row + x)] = total;
                _blurRow[2 * (row + x) + 1] = n;
            }
        });
        var strips = Math.Clamp(Environment.ProcessorCount, 1, Math.Max(1, w / 16));
        Parallel.For(0, strips, strip =>
        {
            var (x0, x1) = (strip * w / strips, (strip + 1) * w / strips);
            for (var x = x0; x < x1; ++x)
            {
                float total = 0, n = 0;
                for (var y = 0; y < Math.Min(radius, h); ++y) (total, n) = (total + _blurRow[2 * (y * w + x)], n + _blurRow[2 * (y * w + x) + 1]);
                for (var y = 0; y < h; ++y)
                {
                    var (enter, leave) = (y + radius, y - radius - 1);
                    if (enter < h) (total, n) = (total + _blurRow[2 * (enter * w + x)], n + _blurRow[2 * (enter * w + x) + 1]);
                    if (leave >= 0) (total, n) = (total - _blurRow[2 * (leave * w + x)], n - _blurRow[2 * (leave * w + x) + 1]);
                    _blur[2 * (y * w + x)] = total;
                    _blur[2 * (y * w + x) + 1] = n;
                }
            }
        });
        Parallel.For(0, h, y =>
        {
            for (var i = y * w; i < (y + 1) * w; ++i)
            {
                if (_depth[i] <= 0 || _blur[2 * i + 1] < 1) continue;
                var behind = 1 / _depth[i] - _blur[2 * i] / _blur[2 * i + 1];
                if (behind <= 0.05) continue;
                var keep = 1 - 0.38 * Math.Min(1, behind / 7);
                var c = _colour[i];
                _colour[i] = Pack((int)(((c >> 16) & 0xff) * keep), (int)(((c >> 8) & 0xff) * keep), (int)((c & 0xff) * keep));
            }
        });
    }

    // A triangle on screen: its corners in pixels with 1/depth, the normals to light it with, and whether it shows.
    private readonly record struct Projected(bool Visible, double AX, double AY, double AZ, double BX, double BY, double BZ, double CX, double CY, double CZ, Vec3 NA, Vec3 NB, Vec3 NC, Rgba Color)
    {
        public double Top => Math.Min(AY, Math.Min(BY, CY));

        public double Bottom => Math.Max(AY, Math.Max(BY, CY));
    }

    private static Projected Project(Triangle t, View view, bool flip)
    {
        if (!view.Project(t.A, out var ax, out var ay, out var az) || !view.Project(t.B, out var bx, out var by, out var bz)
            || !view.Project(t.C, out var cx, out var cy, out var cz))
        {
            return default;
        }
        var visible = Math.Abs((bx - ax) * (cy - ay) - (by - ay) * (cx - ax)) >= 1e-9;
        return flip
            ? new(visible, ax, ay, az, bx, by, bz, cx, cy, cz, -t.NA, -t.NB, -t.NC, t.Color)
            : new(visible, ax, ay, az, bx, by, bz, cx, cy, cz, t.NA, t.NB, t.NC, t.Color);
    }

    private static int Pack(int r, int g, int b) => unchecked((int)0xff000000) | (r << 16) | (g << 8) | b;

    private readonly struct View(Camera camera, int width, int height, double focal)
    {
        public readonly Camera Camera = camera;

        /// <summary>Screen position and 1/depth; false behind the near plane.</summary>
        public bool Project(Vec3 v, out double x, out double y, out double inverseDepth)
        {
            var d = v - Camera.Eye;
            var z = -Vec3.Dot(d, Camera.Back);
            (x, y, inverseDepth) = (0, 0, 0);
            if (z < Near) return false;
            inverseDepth = 1 / z;
            x = width / 2.0 + Vec3.Dot(d, Camera.Right) * focal * inverseDepth;
            y = height / 2.0 - Vec3.Dot(d, Camera.Up) * focal * inverseDepth;
            return true;
        }
    }

    // A key light from above the viewer's left shoulder, a dimmer fill from the right, a highlight from the key.
    private readonly struct Lighting
    {
        private readonly Vec3 _key;
        private readonly Vec3 _fill;
        private readonly Vec3 _half;

        public Lighting(Camera camera)
        {
            _key = (camera.Back * 0.55 + camera.Up * 0.75 - camera.Right * 0.4 + new Vec3(0, 0, 0.3)).Normalized;
            _fill = (camera.Back * 0.7 + camera.Right * 0.6 - camera.Up * 0.1).Normalized;
            _half = (_key + camera.Back).Normalized;
        }

        public (double Diffuse, double Specular) At(Vec3 n)
        {
            var diffuse = 0.34 + 0.62 * Math.Max(0, Vec3.Dot(n, _key)) + 0.22 * Math.Max(0, Vec3.Dot(n, _fill));
            var s = Math.Max(0, Vec3.Dot(n, _half));
            s *= s;
            s *= s;
            s *= s;
            s *= s;
            s *= s;
            return (diffuse, 0.28 * s);
        }
    }

    // Fills the triangle's pixels within rows y0..y1.
    private void Draw(in Projected p, Lighting light, int w, int y0, int y1, bool blend)
    {
        var (ax, ay, az, bx, by, bz, cx, cy, cz) = (p.AX, p.AY, p.AZ, p.BX, p.BY, p.BZ, p.CX, p.CY, p.CZ);
        var area = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
        var minX = Math.Max(0, (int)Math.Floor(Math.Min(ax, Math.Min(bx, cx))));
        var maxX = Math.Min(w - 1, (int)Math.Ceiling(Math.Max(ax, Math.Max(bx, cx))));
        var minY = Math.Max(y0, (int)Math.Floor(Math.Min(ay, Math.Min(by, cy))));
        var maxY = Math.Min(y1, (int)Math.Ceiling(Math.Max(ay, Math.Max(by, cy))));
        if (minX > maxX || minY > maxY) return;

        // Barycentric weights, linear across the screen: w = w(x0, y) + dx · step.
        var inv = 1 / area;
        var (s0, s1, s2) = (-(cy - by) * inv, -(ay - cy) * inv, -(by - ay) * inv);
        var (na, nb, nc) = (p.NA, p.NB, p.NC);
        var colour = p.Color;
        var alpha = colour.A / 255.0;
        for (var y = minY; y <= maxY; ++y)
        {
            var py = y + 0.5;
            var px = minX + 0.5;
            var w0 = ((cx - bx) * (py - by) - (cy - by) * (px - bx)) * inv;
            var w1 = ((ax - cx) * (py - cy) - (ay - cy) * (px - cx)) * inv;
            var w2 = ((bx - ax) * (py - ay) - (by - ay) * (px - ax)) * inv;
            var row = y * w;
            for (var x = minX; x <= maxX; ++x, w0 += s0, w1 += s1, w2 += s2)
            {
                if (w0 < -1e-9 || w1 < -1e-9 || w2 < -1e-9) continue;
                var depth = w0 * az + w1 * bz + w2 * cz;
                var i = row + x;
                if (depth <= _depth[i]) continue;
                // Perspective-correct weights for the normal.
                var (p0, p1, p2) = (w0 * az / depth, w1 * bz / depth, w2 * cz / depth);
                var n = (na * p0 + nb * p1 + nc * p2).Normalized;
                var (diffuse, specular) = light.At(n);
                var add = specular * 255;
                var r = Math.Min(255, colour.R * diffuse + add);
                var g = Math.Min(255, colour.G * diffuse + add);
                var b = Math.Min(255, colour.B * diffuse + add);
                if (blend)
                {
                    var under = _colour[i];
                    r = r * alpha + ((under >> 16) & 0xff) * (1 - alpha);
                    g = g * alpha + ((under >> 8) & 0xff) * (1 - alpha);
                    b = b * alpha + (under & 0xff) * (1 - alpha);
                }
                else
                {
                    _depth[i] = (float)depth;
                }
                _colour[i] = Pack((int)r, (int)g, (int)b);
            }
        }
    }
}
