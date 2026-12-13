using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using CheeseBoard.App.Schematic;
using CheeseBoard.Core.Library;

namespace CheeseBoard.App.Ui;

/// <summary>
/// The ribbon's building blocks (as CheeseCAD's): tabs of captioned groups of big icon-over-caption buttons. The look
/// (flat, the accent behind an active tool) is in <c>Ribbon.axaml</c>.
/// </summary>
public sealed class RibbonGroup : HeaderedContentControl
{
}

/// <summary>A big ribbon button: an icon over a caption.</summary>
public class RibbonButton : Button
{
    public static readonly StyledProperty<string?> GlyphProperty = AvaloniaProperty.Register<RibbonButton, string?>(nameof(Glyph));
    public static readonly StyledProperty<string?> LabelProperty = AvaloniaProperty.Register<RibbonButton, string?>(nameof(Label));

    private readonly ToolIcon _icon = new() { Width = 28, Height = 28, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _label = new() { FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center };

    public RibbonButton()
    {
        Classes.Add("ribbon");
        Content = new StackPanel { Spacing = 2, Children = { _icon, _label } };
    }

    protected override Type StyleKeyOverride => typeof(Button);

    public string? Glyph
    {
        get => GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    public string? Label
    {
        get => GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == GlyphProperty) _icon.Glyph = Glyph;
        if (change.Property == LabelProperty) _label.Text = Label;
    }
}

/// <summary>A small ribbon button: an icon beside a caption, stacked three high in a group.</summary>
public sealed class RibbonSmallButton : Button
{
    public static readonly StyledProperty<string?> GlyphProperty = RibbonButton.GlyphProperty.AddOwner<RibbonSmallButton>();
    public static readonly StyledProperty<string?> LabelProperty = RibbonButton.LabelProperty.AddOwner<RibbonSmallButton>();

    private readonly ToolIcon _icon = new() { Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _label = new() { FontSize = 11, VerticalAlignment = VerticalAlignment.Center };

    public RibbonSmallButton()
    {
        Classes.Add("ribbon-small");
        Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Children = { _icon, _label } };
    }

    protected override Type StyleKeyOverride => typeof(Button);

    public string? Glyph
    {
        get => GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    public string? Label
    {
        get => GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == GlyphProperty) _icon.Glyph = Glyph;
        if (change.Property == LabelProperty) _label.Text = Label;
    }
}

/// <summary>A big ribbon tool button that shows whether its tool is active.</summary>
public sealed class RibbonToggle : ToggleButton
{
    public static readonly StyledProperty<string?> GlyphProperty = RibbonButton.GlyphProperty.AddOwner<RibbonToggle>();
    public static readonly StyledProperty<string?> LabelProperty = RibbonButton.LabelProperty.AddOwner<RibbonToggle>();

    private readonly ToolIcon _icon = new() { Width = 28, Height = 28, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _label = new() { FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center };

    public RibbonToggle()
    {
        Classes.Add("ribbon");
        Content = new StackPanel { Spacing = 2, Children = { _icon, _label } };
    }

    protected override Type StyleKeyOverride => typeof(ToggleButton);

    public string? Glyph
    {
        get => GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    public string? Label
    {
        get => GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == GlyphProperty) _icon.Glyph = Glyph;
        if (change.Property == LabelProperty) _label.Text = Label;
    }
}

/// <summary>A ribbon button that puts a part on the place tool: its real symbol over its short name.</summary>
public sealed class RibbonPartButton : Button
{
    public static readonly StyledProperty<Part?> PartProperty = AvaloniaProperty.Register<RibbonPartButton, Part?>(nameof(Part));
    public static readonly StyledProperty<string?> LabelProperty = RibbonButton.LabelProperty.AddOwner<RibbonPartButton>();

    private readonly SymbolPreview _symbol = new() { Width = 28, Height = 28, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _label = new() { FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center };

    public RibbonPartButton()
    {
        Classes.Add("ribbon");
        Content = new StackPanel { Spacing = 2, Children = { _symbol, _label } };
    }

    protected override Type StyleKeyOverride => typeof(Button);

    public Part? Part
    {
        get => GetValue(PartProperty);
        set => SetValue(PartProperty, value);
    }

    public string? Label
    {
        get => GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PartProperty)
        {
            _symbol.Part = Part;
            ToolTip.SetTip(this, Part is { } p ? $"{p.Name}: {p.Description}" : null);
        }
        if (change.Property == LabelProperty) _label.Text = Label;
    }
}
