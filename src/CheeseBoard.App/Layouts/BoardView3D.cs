using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using CheeseBoard.App.Schematic;
using CheeseBoard.Core.ThreeD;
using Point = Avalonia.Point;
using Rect = Avalonia.Rect;

namespace CheeseBoard.App.Layouts;

/// <summary>
/// Shows a board's 3D model: a small software renderer (flat shading, back faces culled, far triangles first) drawn
/// through the <see cref="DrawingContext"/>, so it needs no GPU context and renders in headless tests too. Left drag
/// orbits, middle or right drag pans, the wheel zooms; Home resets the view.
/// </summary>
public sealed class BoardView3D : Control
{
    public static readonly StyledProperty<Scene3?> SceneProperty = AvaloniaProperty.Register<BoardView3D, Scene3?>(nameof(Scene));

    private const double DefaultYaw = -0.55;
    private const double DefaultPitch = 0.75;

    private Triangle[] _triangles = [];
    private Vec3 _target;
    private double _radius = 50;
    private double _yaw = DefaultYaw;
    private double _pitch = DefaultPitch;
    private double _zoom = 1;
    private Point? _orbitFrom;
    private Point? _panFrom;
    private Palette? _palette;

    static BoardView3D()
    {
        AffectsRender<BoardView3D>(SceneProperty);
        FocusableProperty.OverrideDefaultValue<BoardView3D>(true);
        ClipToBoundsProperty.OverrideDefaultValue<BoardView3D>(true);
    }

    public BoardView3D() => ActualThemeVariantChanged += (_, _) =>
    {
        _palette = null;
        InvalidateVisual();
    };

    public Scene3? Scene
    {
        get => GetValue(SceneProperty);
        set => SetValue(SceneProperty, value);
    }

    private readonly record struct Triangle(Vec3 A, Vec3 B, Vec3 C, Vec3 Normal, Rgba Color, bool IsBoard)
    {
        public double MinZ => Math.Min(A.Z, Math.Min(B.Z, C.Z));

        public double MaxZ => Math.Max(A.Z, Math.Max(B.Z, C.Z));
    }

    /// <summary>Looks at the whole board again from the default angle.</summary>
    public void ResetView()
    {
        (_yaw, _pitch, _zoom) = (DefaultYaw, DefaultPitch, 1);
        if (Scene is { } scene)
        {
            var (min, max) = scene.Bounds;
            _target = (min + max) / 2;
        }
        InvalidateVisual();
    }

    /// <summary>Turns the view (radians), for tests and the keyboard.</summary>
    public void Orbit(double yaw, double pitch)
    {
        _yaw += yaw;
        _pitch = Math.Clamp(_pitch + pitch, -1.5, 1.5);
        InvalidateVisual();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != SceneProperty) return;
        var first = change.OldValue is null;
        var scene = change.NewValue as Scene3;
        _triangles = scene is null ? [] : [.. scene.Meshes.SelectMany(m => Enumerable.Range(0, m.TriangleCount)
            .Select(t => new Triangle(m.Corners[3 * t], m.Corners[3 * t + 1], m.Corners[3 * t + 2], m.Normal(t), m.Color, m.Name == "Board")))];
        if (scene is not null)
        {
            var (min, max) = scene.Bounds;
            _radius = Math.Max((max - min).Length / 2, 10);
            if (first) _target = (min + max) / 2;
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var point = e.GetCurrentPoint(this);
        if (point.Properties.IsLeftButtonPressed) _orbitFrom = point.Position;
        else _panFrom = point.Position;
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var position = e.GetPosition(this);
        if (_orbitFrom is { } from)
        {
            Orbit(-(position.X - from.X) * 0.01, (position.Y - from.Y) * 0.01);
            _orbitFrom = position;
        }
        else if (_panFrom is { } start)
        {
            var (right, up, _) = Axes();
            var scale = 2 * _radius / _zoom / Math.Max(Bounds.Height, 1);
            _target -= right * ((position.X - start.X) * scale) - up * ((position.Y - start.Y) * scale);
            _panFrom = position;
            InvalidateVisual();
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        (_orbitFrom, _panFrom) = (null, null);
        e.Pointer.Capture(null);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        _zoom = Math.Clamp(_zoom * Math.Pow(1.15, e.Delta.Y), 0.2, 20);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        switch (e.Key)
        {
            case Key.Home:
                ResetView();
                break;
            case Key.Left:
                Orbit(0.15, 0);
                break;
            case Key.Right:
                Orbit(-0.15, 0);
                break;
            case Key.Up:
                Orbit(0, 0.15);
                break;
            case Key.Down:
                Orbit(0, -0.15);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    // The camera's right, up and backward (toward the eye) directions.
    private (Vec3 Right, Vec3 Up, Vec3 Back) Axes()
    {
        var back = new Vec3(Math.Sin(_yaw) * Math.Cos(_pitch), -Math.Cos(_yaw) * Math.Cos(_pitch), Math.Sin(_pitch));
        var right = Vec3.Cross(new Vec3(0, 0, 1), back).Normalized;
        var up = Vec3.Cross(back, right);
        return (right, up, back);
    }

    public override void Render(DrawingContext context)
    {
        var palette = _palette ??= Palette.Resolve(this);
        context.FillRectangle(palette.Background, new Rect(Bounds.Size));
        if (_triangles.Length == 0 || Bounds.Width < 2 || Bounds.Height < 2) return;
        var (right, up, back) = Axes();
        var distance = _radius * 2.5 / _zoom;
        var eye = _target + back * distance;
        var focal = Bounds.Height / 2 / Math.Tan(0.35);
        var centre = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var light = (back * 0.6 + up * 0.7 - right * 0.3).Normalized;

        Point Project(Vec3 v, out double depth)
        {
            var d = v - eye;
            depth = -Vec3.Dot(d, back);
            var z = Math.Max(depth, 0.1);
            return new Point(centre.X + Vec3.Dot(d, right) * focal / z, centre.Y - Vec3.Dot(d, up) * focal / z);
        }

        // The board hides one side: it is drawn first, and what lies wholly on its far side is skipped. Sorting by depth
        // alone fails on a board, whose two big top triangles would be "behind" the hole marks on half of it.
        var fromAbove = eye.Z > 0;
        var fromBelow = eye.Z < -BoardModel.Thickness;
        var visible = new List<(double Depth, Point A, Point B, Point C, Color Color)>(_triangles.Length / 2);
        var boardCount = 0;
        foreach (var t in _triangles)
        {
            if (!t.IsBoard && ((fromAbove && t.MaxZ <= -BoardModel.Thickness + 0.01) || (fromBelow && t.MinZ >= -0.01))) continue;
            var mid = (t.A + t.B + t.C) / 3;
            var towardEye = Vec3.Dot(t.Normal, eye - mid);
            if (towardEye <= 0 && t.Color.A == 255) continue;
            var a = Project(t.A, out var da);
            var b = Project(t.B, out var db);
            var c = Project(t.C, out var dc);
            if (da < 0.1 || db < 0.1 || dc < 0.1) continue;
            var normal = towardEye > 0 ? t.Normal : -t.Normal;
            var shade = 0.42 + 0.58 * Math.Max(0, Vec3.Dot(normal, light));
            var colour = Color.FromArgb(t.Color.A, Shade(t.Color.R, shade), Shade(t.Color.G, shade), Shade(t.Color.B, shade));
            if (t.IsBoard && (fromAbove || fromBelow))
            {
                visible.Insert(boardCount++, (double.MaxValue, a, b, c, colour));
            }
            else
            {
                visible.Add(((da + db + dc) / 3, a, b, c, colour));
            }
        }
        visible.Sort(boardCount, visible.Count - boardCount, Comparer<(double Depth, Point A, Point B, Point C, Color Color)>.Create((x, y) => y.Depth.CompareTo(x.Depth)));

        // Runs of one colour share a geometry; the hairline stroke in the same colour hides the seams between triangles.
        var i = 0;
        while (i < visible.Count)
        {
            var colour = visible[i].Color;
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                for (; i < visible.Count && visible[i].Color == colour; ++i)
                {
                    g.BeginFigure(visible[i].A, true);
                    g.LineTo(visible[i].B);
                    g.LineTo(visible[i].C);
                    g.EndFigure(true);
                }
            }
            var brush = new SolidColorBrush(colour);
            context.DrawGeometry(brush, colour.A == 255 ? new Pen(brush, 0.7, lineJoin: PenLineJoin.Round) : null, geometry);
        }
    }

    private static byte Shade(byte c, double k) => (byte)Math.Clamp(c * k, 0, 255);
}
