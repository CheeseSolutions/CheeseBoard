using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Rendering;
using CheeseBoard.App.Schematic;
using CheeseBoard.Core.Layouts;
using CheeseBoard.Core.Library;
using CheeseSolutions.Avalonia;
using Microsoft.CodeAnalysis.Completion;

namespace CheeseBoard.App.Scripts;

/// <summary>
/// The script editor (grown out of CheeseCAD's): C# colours, completion with documentation, the compiler's messages while
/// typing. Its button runs a macro on the open circuit, or builds the part a script describes.
/// </summary>
internal sealed class ScriptEditorWindow : Window
{
    private readonly ScriptsViewModel _scripts;
    private readonly ScriptSession _session;
    private readonly CodeBox _code;
    private readonly ListBox _problems = new() { Name = "ProblemList", MaxHeight = 110, IsVisible = false, Background = Brushes.Transparent };
    private readonly SelectableTextBlock _output = new() { Name = "Output", FontSize = 12, FontFamily = Fonts.Monospace, TextWrapping = TextWrapping.Wrap };
    private readonly ScrollViewer _outputPanel;
    private readonly TextBlock _status = new() { Name = "ScriptStatus", FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new(0, 0, 12, 0), Classes = { "muted" } };
    private readonly Button _run = new() { Name = "RunScript", Classes = { "accent" } };
    private readonly SymbolPreview _symbol = new() { Height = 190 };
    private readonly TextBlock _part = new() { Name = "PartSummary", FontSize = 12, TextWrapping = TextWrapping.Wrap };
    private readonly DiagnosticRenderer _underlines = new();
    private readonly DispatcherTimer _typing = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private CompletionWindow? _completion;
    private string _kept;
    private int _requests;
    private bool _closing;

    public ScriptEditorWindow(ScriptsViewModel scripts, ScriptSession session)
    {
        (_scripts, _session, _kept) = (scripts, session, session.Code);
        (Width, Height, MinWidth, MinHeight) = (session.IsMacro ? 860 : 980, 660, 480, 360);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Bind(BackgroundProperty, this.GetResourceObservable(ThemeKeys.Surface));
        _code = new CodeBox(session.Code) { Name = "Code" };
        _code.TextArea.TextView.BackgroundRenderers.Add(_underlines);
        ActualThemeVariantChanged += (_, _) => _code.TextArea.TextView.Redraw();
        _code.TextArea.TextEntered += (_, e) =>
        {
            if (e.Text is [var c] && (c == '.' || (char.IsLetter(c) && _completion is null))) _ = CompleteAsync(c);
        };
        _code.TextChanged += (_, _) =>
        {
            _typing.Stop();
            _typing.Start();
            ShowTitle();
        };
        _typing.Tick += async (_, _) =>
        {
            _typing.Stop();
            await DiagnoseAsync();
        };
        _problems.SelectionChanged += (_, _) =>
        {
            if (_problems.SelectedItem is ListBoxItem { Tag: ScriptDiagnostic d }) GoTo(d.Start);
            _problems.SelectedItem = null;
        };
        _outputPanel = new ScrollViewer { Content = _output, MaxHeight = 170, Margin = new(0, 6, 0, 0), IsVisible = false };
        Content = Layout();
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        Opened += async (_, _) =>
        {
            _code.Focus();
            await DiagnoseAsync();
        };
        Closing += OnClosing;
        Closed += (_, _) => _typing.Stop();
        ShowTitle();
        ShowPart();
    }

    /// <summary>The text, for the tests.</summary>
    internal string Code
    {
        get => _code.Text;
        set => _code.Text = value;
    }

    private bool IsChanged => _code.Text != _kept;

    private DockPanel Layout()
    {
        _run.Content = _session.IsMacro ? "Run" : "Build";
        ToolTip.SetTip(_run, _session.IsMacro ? "Run it on the open circuit (Ctrl+Enter); one run is one undo step" : "Run the script and put the part into your parts, or over the one it was (Ctrl+Enter)");
        _run.Click += async (_, _) => await RunAsync();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _run } };
        if (_session.IsMacro)
        {
            var stop = new Button { Content = "Stop", Command = _scripts.StopCommand };
            ToolTip.SetTip(stop, "Stop the running macro; the circuit stays as it was");
            var save = new Button { Content = "Save" };
            ToolTip.SetTip(save, "Keep it among your macros (Ctrl+S)");
            save.Click += async (_, _) => await SaveAsync();
            buttons.Children.Add(stop);
            buttons.Children.Add(save);
        }
        var bar = new DockPanel { Margin = new(0, 8, 0, 0), Children = { buttons, _status } };
        DockPanel.SetDock(buttons, Dock.Right);

        var code = Framed(_code);
        var middle = new Grid { ColumnDefinitions = new(_session.IsMacro ? "*" : "*,250"), Children = { code } };
        if (!_session.IsMacro)
        {
            var preview = new StackPanel { Spacing = 10, Margin = new(12, 0, 0, 0), Children = { Framed(new Border { Padding = new(8), Child = _symbol }), _part } };
            Grid.SetColumn(preview, 1);
            middle.Children.Add(preview);
        }
        var root = new DockPanel { Margin = new(12) };
        foreach (var control in (Control[])[bar, _outputPanel, _problems])
        {
            DockPanel.SetDock(control, Dock.Bottom);
            root.Children.Add(control);
        }
        root.Children.Add(middle);
        return root;
    }

    private static Border Framed(Control content)
    {
        var frame = new Border { BorderThickness = new(1), Child = content };
        frame.Bind(Border.BorderBrushProperty, frame.GetResourceObservable(ThemeKeys.Border));
        return frame;
    }

    private async void OnKey(object? sender, KeyEventArgs e)
    {
        if (!e.KeyModifiers.HasFlag(KeyModifiers.Control) && !e.KeyModifiers.HasFlag(KeyModifiers.Meta)) return;
        // AltGr reports Ctrl+Alt.
        if (e.KeyModifiers.HasFlag(KeyModifiers.Alt)) return;
        switch (e.Key)
        {
            case Key.Enter:
                e.Handled = true;
                await RunAsync();
                break;
            case Key.Space:
                e.Handled = true;
                await CompleteAsync(null);
                break;
            case Key.S:
                e.Handled = true;
                if (_session.IsMacro) await SaveAsync();
                else await RunAsync();
                break;
        }
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closing || !IsChanged) return;
        e.Cancel = true;
        var what = _session.IsMacro ? "saved" : "built into the part";
        if (_scripts.Confirm is null || !await _scripts.Confirm($"Discard the changes to {_session.Name}?", $"They were not {what} yet.", "Discard")) return;
        _closing = true;
        Close();
    }

    private void ShowTitle() => Title = $"{_session.Name}{(IsChanged ? " •" : "")} - {(_session.IsMacro ? "macro" : "part script")}";

    private void GoTo(int offset)
    {
        _code.CaretOffset = Math.Clamp(offset, 0, _code.Document.TextLength);
        _code.TextArea.Caret.BringCaretToView();
        _code.Focus();
    }

    internal async Task SaveAsync()
    {
        var code = _code.Text;
        if (!await _scripts.SaveMacroAsync(_session, code))
        {
            return;
        }
        _kept = code;
        _status.Text = "Saved";
        ShowTitle();
    }

    internal async Task RunAsync()
    {
        if (!_run.IsEnabled) return;
        var code = _code.Text;
        _run.IsEnabled = false;
        _status.Text = "Running…";
        try
        {
            var result = _session.IsMacro ? await _scripts.RunMacroAsync(_session.Name, code) : await _scripts.BuildPartAsync(_session, code);
            _output.Text = string.Join("\n", result.Output);
            _outputPanel.IsVisible = _output.Text.Length > 0;
            _status.Text = result.Error is { } error ? error : _session.IsMacro ? "Done; Undo takes it back" : _scripts.Message;
            ToolTip.SetTip(_status, _status.Text);
            if (result.Error is null && !_session.IsMacro)
            {
                _kept = code;
                ShowPart();
            }
            ShowTitle();
        }
        finally
        {
            _run.IsEnabled = true;
        }
    }

    private void ShowPart()
    {
        _symbol.Part = _session.Part;
        if (_session.Part is not { } part)
        {
            _part.Text = "Build shows the part here.";
            return;
        }
        var footprint = part.Footprint is { } id ? Footprints.Find(id)?.Name ?? id : "chosen by its pins";
        var simulated = part.Spice?.Kind switch
        {
            null => "not simulated",
            SpiceKind.Behaviour => "programmed by its Step",
            _ => "by its SPICE model",
        };
        _part.Text = $"{part.Name}\n{part.Symbol.Pins.Length} pins\nFootprint: {footprint}\nSimulation: {simulated}";
    }

    private async Task DiagnoseAsync()
    {
        var (code, macro) = (_code.Text, _session.IsMacro);
        // The first call loads the compiler.
        var found = await Task.Run(() => ScriptServices.For(macro).DiagnoseAsync(code));
        if (code != _code.Text) return;
        _underlines.Diagnostics = found;
        _code.TextArea.TextView.InvalidateLayer(KnownLayer.Selection);
        _problems.ItemsSource = found.Select(d =>
        {
            var text = new TextBlock { Text = $"line {d.Line}: {d.Message}", FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
            text.Bind(TextBlock.ForegroundProperty, text.GetResourceObservable(d.IsError ? ThemeKeys.Danger : ThemeKeys.Warning));
            var item = new ListBoxItem { Content = text, Tag = d, Padding = new(6, 3) };
            ToolTip.SetTip(item, d.Message);
            return item;
        }).ToList();
        _problems.IsVisible = found.Count > 0;
    }

    private async Task CompleteAsync(char? typed)
    {
        var request = ++_requests;
        var (code, caret, macro) = (_code.Text, _code.CaretOffset, _session.IsMacro);
        var (items, span) = await Task.Run(() => ScriptServices.For(macro).CompleteAsync(code, caret, typed));
        // Typing went on, or there is nothing to offer.
        if (request != _requests || items.Count == 0 || _code.Text != code || !IsVisible) return;
        _completion?.Close();
        var window = new CompletionWindow(_code.TextArea)
        {
            StartOffset = Math.Min(span.Start, _code.Document.TextLength),
            EndOffset = _code.CaretOffset,
            CloseWhenCaretAtBeginning = true,
        };
        foreach (var item in items.OrderBy(i => i.SortText, StringComparer.Ordinal)) window.CompletionList.CompletionData.Add(new Completion(item, code, macro));
        window.Closed += (_, _) =>
        {
            if (_completion == window) _completion = null;
        };
        _completion = window;
        window.Show();
        if (span.Length > 0) window.CompletionList.SelectItem(code.Substring(span.Start, Math.Min(span.Length, code.Length - span.Start)));
    }

    private sealed class Completion(CompletionItem item, string code, bool macro) : ICompletionData
    {
        private TextBlock? _description;

        public IImage? Image => null;

        public string Text => item.FilterText;

        public object Content => item.DisplayTextPrefix + item.DisplayText + item.DisplayTextSuffix + (item.InlineDescription.Length > 0 ? "  " + item.InlineDescription : "");

        public object Description
        {
            get
            {
                if (_description is null)
                {
                    _description = new TextBlock { Text = item.DisplayText, FontSize = 12, MaxWidth = 420, TextWrapping = TextWrapping.Wrap };
                    _ = DescribeAsync(_description);
                }
                return _description;
            }
        }

        private async Task DescribeAsync(TextBlock into) => into.Text = await Task.Run(() => ScriptServices.For(macro).DescribeAsync(code, item));

        public double Priority => item.Rules.MatchPriority;

        public void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs) =>
            textArea.Document.Replace(completionSegment, item.DisplayText);
    }

    /// <summary>Squiggly lines under errors and warnings.</summary>
    private sealed class DiagnosticRenderer : IBackgroundRenderer
    {
        public IReadOnlyList<ScriptDiagnostic> Diagnostics { get; set; } = [];

        public KnownLayer Layer => KnownLayer.Selection;

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (!textView.VisualLinesValid) return;
            var length = textView.Document.TextLength;
            foreach (var d in Diagnostics)
            {
                var start = Math.Min(d.Start, length);
                var end = Math.Min(d.Start + Math.Max(d.Length, 1), length);
                if (end <= start) (start, end) = (Math.Max(0, start - 1), start);
                var pen = new Pen(CodeBox.Brush(d.IsError ? ThemeKeys.Danger : ThemeKeys.Warning), 1.2);
                foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, new TextSegment { StartOffset = start, EndOffset = end }))
                {
                    var y = rect.Bottom - 1;
                    var geometry = new StreamGeometry();
                    using (var g = geometry.Open())
                    {
                        g.BeginFigure(new(rect.Left, y), false);
                        for (var x = rect.Left; x < rect.Right; x += 3)
                        {
                            g.LineTo(new(x + 1.5, y - 2));
                            g.LineTo(new(x + 3, y));
                        }
                        g.EndFigure(false);
                    }
                    drawingContext.DrawGeometry(null, pen, geometry);
                }
            }
        }
    }
}
