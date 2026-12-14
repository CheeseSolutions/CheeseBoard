using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using CheeseBoard.App.Schematic;
using CheeseBoard.Core.ThreeD;
using Point = Avalonia.Point;
using Rect = Avalonia.Rect;

namespace CheeseBoard.App.Layouts;

/// <summary>
/// Shows a board's 3D model through the software <see cref="Rasterizer"/> (depth buffer, smooth light, supersampled;
/// one sample a pixel while dragging, so turning stays quick) into a bitmap: no GPU context, so it renders in headless
/// tests too. Left drag orbits, middle or right drag pans, the wheel zooms; Home or a double click resets the view.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001", Justification = "A control is never disposed: the bitmap is freed when the view leaves the visual tree.")]
public sealed class BoardView3D : Control
{
    public static readonly StyledProperty<Scene3?> SceneProperty = AvaloniaProperty.Register<BoardView3D, Scene3?>(nameof(Scene));

    private const double DefaultYaw = -0.55;
    private const double DefaultPitch = 0.75;
    private const double FieldOfView = 0.35;

    private Rasterizer? _rasterizer;
    private WriteableBitmap? _bitmap;
    private int[] _pixels = [];
    private Vec3 _target;
    private double _distance = 125;
    private (Vec3 Min, Vec3 Max) _bounds;
    private bool _fit = true;
    private double _yaw = DefaultYaw;
    private double _pitch = DefaultPitch;
    private double _zoom = 1;
    private Point? _orbitFrom;
    private Point? _panFrom;
    private Palette? _palette;

    // Runs while the wheel turns: until it stops, frames take one sample a pixel, like dragging.
    private readonly Avalonia.Threading.DispatcherTimer _settle = new() { Interval = TimeSpan.FromMilliseconds(180) };

    static BoardView3D()
    {
        AffectsRender<BoardView3D>(SceneProperty);
        FocusableProperty.OverrideDefaultValue<BoardView3D>(true);
        ClipToBoundsProperty.OverrideDefaultValue<BoardView3D>(true);
    }

    public BoardView3D()
    {
        ActualThemeVariantChanged += (_, _) =>
        {
            _palette = null;
            InvalidateVisual();
        };
        _settle.Tick += (_, _) =>
        {
            _settle.Stop();
            InvalidateVisual();
        };
    }

    public Scene3? Scene
    {
        get => GetValue(SceneProperty);
        set => SetValue(SceneProperty, value);
    }

    /// <summary>Looks at the whole board again from the default angle.</summary>
    public void ResetView()
    {
        (_yaw, _pitch, _zoom) = (DefaultYaw, DefaultPitch, 1);
        _fit = true;
        InvalidateVisual();
    }

    /// <summary>Zooms in (above 1) or out, for the ribbon.</summary>
    public void ZoomBy(double factor)
    {
        _zoom = Math.Clamp(_zoom * factor, 0.2, 20);
        InvalidateVisual();
    }

    // Looks at the middle of the model from just far enough to see all of it, whatever the view's shape.
    private void Fit()
    {
        var (min, max) = _bounds;
        _target = (min + max) / 2;
        var (right, up, back) = Axes();
        var focal = Bounds.Height / 2 / Math.Tan(FieldOfView);
        var (halfWidth, halfHeight) = (Bounds.Width / 2 * 0.9, Bounds.Height / 2 * 0.9);
        var distance = 10.0;
        for (var i = 0; i < 8; ++i)
        {
            var d = new Vec3((i & 1) == 0 ? min.X : max.X, (i & 2) == 0 ? min.Y : max.Y, (i & 4) == 0 ? min.Z : max.Z) - _target;
            var toward = Vec3.Dot(d, back);
            distance = Math.Max(distance, toward + Math.Abs(Vec3.Dot(d, right)) * focal / halfWidth);
            distance = Math.Max(distance, toward + Math.Abs(Vec3.Dot(d, up)) * focal / halfHeight);
        }
        _distance = distance;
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
        var scene = change.NewValue as Scene3;
        _rasterizer = scene is null ? null : new Rasterizer(scene);
        if (scene is null) return;
        // An edit keeps the view; a first model, or one of another size (another board), is looked at afresh.
        var bounds = scene.Bounds;
        if (change.OldValue is null || (bounds.Max - bounds.Min - (_bounds.Max - _bounds.Min)).Length > 20) _fit = true;
        _bounds = bounds;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var point = e.GetCurrentPoint(this);
        if (e.ClickCount == 2 && point.Properties.IsLeftButtonPressed)
        {
            ResetView();
            return;
        }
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
            var scale = 2 * Math.Tan(FieldOfView) * _distance / _zoom / Math.Max(Bounds.Height, 1);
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
        InvalidateVisual();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        _zoom = Math.Clamp(_zoom * Math.Pow(1.15, e.Delta.Y), 0.2, 20);
        _settle.Stop();
        _settle.Start();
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
            case Key.Add or Key.OemPlus:
                ZoomBy(1.25);
                break;
            case Key.Subtract or Key.OemMinus:
                ZoomBy(1 / 1.25);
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

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _settle.Stop();
        _bitmap?.Dispose();
        _bitmap = null;
    }

    public override void Render(DrawingContext context)
    {
        var palette = _palette ??= Palette.Resolve(this);
        context.FillRectangle(palette.Background, new Rect(Bounds.Size));
        if (_rasterizer is null || Bounds.Width < 2 || Bounds.Height < 2) return;

        // Device pixels, so the image is sharp on a scaled screen.
        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var (width, height) = ((int)Math.Ceiling(Bounds.Width * scale), (int)Math.Ceiling(Bounds.Height * scale));
        var dragging = _orbitFrom is not null || _panFrom is not null || _settle.IsEnabled;
        var supersample = dragging || width * height > 4_000_000 ? 1 : 2;
        if (_fit)
        {
            Fit();
            _fit = false;
        }
        var (right, up, back) = Axes();
        var camera = new Camera(_target + back * (_distance / _zoom), right, up, back, height / 2.0 / Math.Tan(FieldOfView));
        var background = palette.Background is ISolidColorBrush solid ? solid.Color : Colors.Black;
        if (_pixels.Length != width * height) _pixels = new int[width * height];
        _rasterizer.Render(camera, width, height, supersample, new Rgba(background.R, background.G, background.B), _pixels, contactShade: dragging ? 0 : 2.5);

        if (_bitmap is null || _bitmap.PixelSize.Width != width || _bitmap.PixelSize.Height != height)
        {
            _bitmap?.Dispose();
            _bitmap = new WriteableBitmap(new PixelSize(width, height), new Vector(96 * scale, 96 * scale), PixelFormat.Bgra8888, AlphaFormat.Premul);
        }
        using (var frame = _bitmap.Lock())
        {
            for (var y = 0; y < height; ++y) System.Runtime.InteropServices.Marshal.Copy(_pixels, y * width, frame.Address + y * frame.RowBytes, width);
        }
        context.DrawImage(_bitmap, new Rect(0, 0, width / scale, height / scale));
    }
}
