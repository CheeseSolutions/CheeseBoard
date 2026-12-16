using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using CheeseBoard.App.Layouts;
using CheeseBoard.App.Schematic;
using CheeseBoard.App.Scripts;
using CheeseBoard.Core.Library;
using CheeseBoard.Core.Persistence;
using CheeseSolutions.Avalonia;

namespace CheeseBoard.App;

public sealed partial class MainWindow : Window
{
    /// <summary>For the previewer.</summary>
    public MainWindow()
    {
        InitializeComponent();
        // The suite's window chrome (CheeseSolutions.Avalonia, CheeseHub ADR 0018): drag and double-click the title
        // area, resize at the edges, an outline on Linux; macOS keeps its traffic lights at the left.
        CheeseWindowChrome.MakeBorderless(this);
        CheeseWindowChrome.TitleBar(this, TitleBarDrag);
        CheeseWindowChrome.ResizeGrips(this, RootPanel);
        CheeseWindowChrome.Outline(this, Frame);
        TitleRow.Padding = CheeseWindowChrome.TitleBarInset;
    }

    internal MainWindow(AppMain app, MainViewModel viewModel)
        : this()
    {
        DataContext = viewModel;
        viewModel.OpenUrl = url => Launcher.LaunchUriAsync(new Uri(url));
        // The window reopens where it was.
        WindowPlacement.Track(this, app.Settings.Settings.Window, placement =>
        {
            app.Settings.Settings.Window = placement;
            app.Settings.Save();
        });
        WireDocument(viewModel);
        // Hovering a theme in the Settings list previews it (as in CheeseGit); closing the list goes back to the chosen
        // one. The drawings paint themselves, so they follow each step of the fade.
        ThemeBox.ContainerPrepared += (_, e) =>
        {
            if (e.Container is not ComboBoxItem item) return;
            item.PointerEntered += (_, _) =>
            {
                if (ThemeBox.IsDropDownOpen && item.DataContext is string choice) viewModel.PreviewTheme(choice);
            };
        };
        SpeedSlider.DoubleTapped += (_, _) => viewModel.Document.Simulation.SpeedExponent = 0;
        ThemeBox.DropDownClosed += (_, _) => viewModel.PreviewTheme(null);
        viewModel.ThemeTick += () =>
        {
            Canvas.InvalidateVisual();
            Board.InvalidateVisual();
            View3D.InvalidateVisual();
            Scope.InvalidateVisual();
            AnalysisChart.InvalidateVisual();
        };
        // Unsaved changes go to the autosave every 30 seconds; a clean close removes it.
        var autosave = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        autosave.Tick += (_, _) => viewModel.Document.AutosaveTick();
        autosave.Start();
        // The live simulation's frames reach the canvas through this poll (about 30 a second).
        var simulation = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        simulation.Tick += (_, _) =>
        {
            viewModel.Document.Simulation.Poll();
            viewModel.Document.Listen.Refresh();
            viewModel.Document.Analysis.Refresh();
        };
        simulation.Start();
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.F5) return;
            viewModel.Document.Simulation.ToggleRunningCommand.Execute(null);
            e.Handled = true;
        };
        // Keys nobody took (the focus is on a list, a slider, a tab, or nowhere yet) go to the open drawing, so R, Del,
        // Esc, Ctrl+Z and the tool letters work without clicking the drawing first. Never while typing in a box.
        var forwarding = false;
        KeyDown += (_, e) =>
        {
            if (forwarding || e.Handled || e.Source is TextBox || FocusManager?.GetFocusedElement() is TextBox) return;
            // On every tab, also in 3D.
            if (e.Key == Key.Escape && viewModel.Document.Layouts.ShowsWork)
            {
                viewModel.Document.Layouts.StopAutoCommand.Execute(null);
                e.Handled = true;
                return;
            }
            var view = ActiveView(viewModel.Document);
            if (ReferenceEquals(e.Source, view)) return;
            var command = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
            var plain = e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift;
            if (!(command && e.Key is Key.Z or Key.Y or Key.A or Key.C or Key.X or Key.V)
                && !(plain && (e.Key is >= Key.A and <= Key.Z or Key.Delete or Key.Escape or Key.Home)))
            {
                return;
            }
            forwarding = true;
            try
            {
                view.Focus();
                var forwarded = new KeyEventArgs { RoutedEvent = KeyDownEvent, Source = view, Key = e.Key, KeyModifiers = e.KeyModifiers, PhysicalKey = e.PhysicalKey, KeySymbol = e.KeySymbol };
                view.RaiseEvent(forwarded);
                e.Handled = forwarded.Handled;
            }
            finally
            {
                forwarding = false;
            }
        };
        // A project or another program's circuit dropped on the window opens.
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            if (DroppedFile(e) is null) return;
            e.DragEffects = DragDropEffects.Copy;
            e.Handled = true;
        });
        AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            if (DroppedFile(e) is not { } path) return;
            e.Handled = true;
            viewModel.Document.OpenFileCommand.Execute(path);
        });
        Closed += (_, _) =>
        {
            simulation.Stop();
            viewModel.Document.Simulation.Dispose();
            viewModel.Document.Listen.Dispose();
            viewModel.Document.Analysis.Dispose();
            autosave.Stop();
            viewModel.Document.Autosave?.Dispose();
        };
        Opened += async (_, _) =>
        {
            Canvas.Focus();
            // A file the app was started with (a double click in the file manager) opens first; unsaved work of a crash is
            // offered after it, and replaces it only when asked for.
            if (App.FileToOpen is { } file) viewModel.Document.Open(file);
            await OfferRecoveryAsync(viewModel.Document, MainViewModel.AutosaveFolder(app.Paths));
            viewModel.Updates.ShowWhatsNewIfUpdated();
            viewModel.CheckMenuEntry();
            await viewModel.Updates.CheckOnStartAsync();
        };
    }

    private static string? DroppedFile(DragEventArgs e) =>
        e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath()).FirstOrDefault(p => p is not null && (p.EndsWith(".cheeseboard", StringComparison.OrdinalIgnoreCase) || Formats.SchematicImports.Handles(p)));

    // The drawing in front: the schematic, the open board, or its 3D view.
    private Control ActiveView(DocumentViewModel document) =>
        document.Layouts.IsSchematic ? Canvas : document.Layouts.Show3D ? View3D : Board;

    // After a crash: offers the newest autosave left behind; Discard deletes it and offers the next.
    private async Task OfferRecoveryAsync(DocumentViewModel document, string folder)
    {
        foreach (var recovery in Autosave.FindOrphans(folder))
        {
            var answer = await RecoverDialog.AskAsync(this, recovery);
            if (answer == true)
            {
                document.Recover(recovery);
                return;
            }
            if (answer is null) return;
            recovery.Delete();
        }
    }

    // The recent files, rebuilt each time the menu opens.
    private static MenuFlyout RecentMenu(DocumentViewModel document)
    {
        var menu = new MenuFlyout();
        menu.Opening += (_, _) =>
        {
            menu.Items.Clear();
            foreach (var path in document.Recent.Paths)
            {
                // An underscore in a menu header marks an access key: doubled, it shows as itself.
                var item = new MenuItem { Header = Path.GetFileNameWithoutExtension(path).Replace("_", "__", StringComparison.Ordinal), Command = document.OpenRecentCommand, CommandParameter = path };
                ToolTip.SetTip(item, path);
                menu.Items.Add(item);
            }
            if (document.Recent.Paths.Count == 0)
            {
                menu.Items.Add(new MenuItem { Header = "No recent files", IsEnabled = false });
                return;
            }
            menu.Items.Add(new Separator());
            var clear = new MenuItem { Header = "Clear the list" };
            clear.Click += (_, _) => document.Recent.Clear();
            menu.Items.Add(clear);
        };
        return menu;
    }

    private static readonly FilePickerFileType ProjectFiles = new("CheeseBoard project") { Patterns = ["*" + ProjectFile.Extension] };

    private void WireDocument(MainViewModel viewModel)
    {
        var document = viewModel.Document;
        document.PickOpenPath = async () =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Open",
                FileTypeFilter = [
                    new("CheeseBoard, LTspice and KiCad netlists") { Patterns = ["*" + ProjectFile.Extension, .. Formats.SchematicImports.Patterns] },
                    ProjectFiles, new("LTspice schematic") { Patterns = ["*.asc"] }, new("KiCad netlist") { Patterns = ["*.net"] },
                ],
            });
            return files.Count > 0 ? files[0].TryGetLocalPath() : null;
        };
        document.PickSavePath = async name =>
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save project",
                SuggestedFileName = name + ProjectFile.Extension,
                DefaultExtension = ProjectFile.Extension,
                FileTypeChoices = [ProjectFiles],
            });
            return file?.TryGetLocalPath();
        };
        document.PickExportPath = async (name, exporter) =>
        {
            var type = new FilePickerFileType(exporter.Name) { Patterns = ["*" + exporter.Extension] };
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export " + exporter.Name,
                SuggestedFileName = name + exporter.Extension,
                DefaultExtension = exporter.Extension,
                FileTypeChoices = [type],
            });
            return file?.TryGetLocalPath();
        };
        document.Library.PickImportPaths = async () =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Import parts",
                AllowMultiple = true,
                FileTypeFilter = [new FilePickerFileType("KiCad and SPICE libraries") { Patterns = [.. Formats.PartImport.Patterns, .. Formats.PartImport.Patterns.Select(p => p.ToUpperInvariant())] }, FilePickerFileTypes.All],
            });
            return [.. files.Select(f => f.TryGetLocalPath()).OfType<string>()];
        };
        document.Library.ChooseParts = import => ImportDialog.AskAsync(this, import);
        document.Listen.PickInputPath = async () =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "A sound to play through the circuit",
                FileTypeFilter = [new FilePickerFileType("WAV sound") { Patterns = ["*.wav", "*.WAV"] }],
            });
            return files.Count > 0 ? files[0].TryGetLocalPath() : null;
        };
        document.Listen.PickWavPath = async name =>
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save the sound",
                SuggestedFileName = name + ".wav",
                DefaultExtension = ".wav",
                FileTypeChoices = [new FilePickerFileType("WAV sound") { Patterns = ["*.wav"] }],
            });
            return file?.TryGetLocalPath();
        };
        document.Layouts.PickModelPath = async (name, exporter) =>
        {
            var type = new FilePickerFileType(exporter.Name) { Patterns = ["*" + exporter.Extension] };
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export " + exporter.Name,
                SuggestedFileName = name + exporter.Extension,
                DefaultExtension = exporter.Extension,
                FileTypeChoices = [type],
            });
            return file?.TryGetLocalPath();
        };
        document.Layouts.PickPcbPath = async (name, what, extension) =>
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export " + what,
                SuggestedFileName = name + extension,
                DefaultExtension = extension,
                FileTypeChoices = [new FilePickerFileType(what) { Patterns = ["*" + extension] }],
            });
            return file?.TryGetLocalPath();
        };
        document.Layouts.PickSessionPath = async () =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Import an autorouter's tracks",
                FileTypeFilter = [new FilePickerFileType("Specctra session") { Patterns = ["*.ses", "*.SES"] }],
            });
            return files.Count > 0 ? files[0].TryGetLocalPath() : null;
        };
        document.ShowNotes = (title, notes) => NotesDialog.ShowAsync(this, title, notes);
        document.Snippets.AskName = suggestion => NameDialog.AskAsync(this, "Save the selection as a snippet", "Its name, such as Input buffer", suggestion, "Save");
        document.Snippets.Confirm = (question, detail, action) => ConfirmDialog.AskAsync(this, question, detail, action);
        WireScripts(document.Scripts);
        document.AskSaveChanges = name => SaveChangesDialog.AskAsync(this, name);
        document.Layouts.ConfirmDelete = name => ConfirmDialog.AskAsync(this, $"Delete {name}?",
            "The layout, its parts' places and its wires go; the schematic stays. Undo brings it back.", "Delete");
        RecentButton.Flyout = RecentMenu(document);
        // Closing with unsaved changes asks first; the close is retried once the user decided.
        var closeConfirmed = false;
        Closing += async (_, e) =>
        {
            if (closeConfirmed || !document.Editor.History.IsDirty) return;
            e.Cancel = true;
            if (await document.ConfirmDiscardAsync())
            {
                closeConfirmed = true;
                Close();
            }
        };
        document.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(document.Message)) viewModel.Notify(document.Message ?? "");
        };
        if (document.Message is { } early) viewModel.Notify(early);
        LabelMore.Flyout = NameFlyout("Label name", document.LabelPresets, document.NetLabelCommand, "Other name");
        SupplyMore.Flyout = NameFlyout("Supply net (its voltage)", document.SupplyPresets, document.SupplyCommand, "Other, e.g. +15V");
        var examples = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        foreach (var example in document.Examples)
        {
            var item = new MenuItem { Header = example.Title, Command = document.OpenExampleCommand, CommandParameter = example };
            ToolTip.SetTip(item, example.Description);
            examples.Items.Add(item);
        }
        ExamplesButton.Flyout = examples;
        void Zoom(double factor)
        {
            if (document.Layouts.IsSchematic) Canvas.ZoomBy(factor);
            else if (document.Layouts.Show3D) View3D.ZoomBy(factor);
            else Board.ZoomBy(factor);
        }
        FitButton.Click += (_, _) =>
        {
            if (document.Layouts.IsSchematic) Canvas.ZoomToFit();
            else if (document.Layouts.Show3D) View3D.ResetView();
            else Board.ZoomToFit();
        };
        // Once the command has run: the new drawing is elsewhere.
        RedrawButton.Click += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(Canvas.ZoomToFit);
        // How a part in the tray will be mounted. A right click only asks: it does not take the part to the board.
        TrayList.AddHandler(PointerPressedEvent, (_, e) => e.Handled = e.GetCurrentPoint(TrayList).Properties.IsRightButtonPressed, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        TrayList.ContextRequested += (_, e) =>
        {
            if ((e.Source as Control)?.DataContext is not TrayItem item) return;
            var menu = new MenuFlyout();
            var current = document.Layouts.MountingOf(item.Component);
            foreach (var way in document.Layouts.MountingsOf(item.Component))
            {
                var entry = new MenuItem { Header = way.Name, ToggleType = MenuItemToggleType.Radio, IsChecked = way.Name == current };
                if (way.Description.Length > 0) ToolTip.SetTip(entry, way.Description);
                // Beside the menu, not over its next entry.
                ToolTip.SetPlacement(entry, PlacementMode.Right);
                entry.Click += (_, _) => document.Layouts.Mount([item.Component], way.Name);
                menu.Items.Add(entry);
            }
            menu.ShowAt((Control)e.Source!, showAtPointer: true);
            e.Handled = true;
        };
        CropBoardButton.Click += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(Board.ZoomToFit);
        // Holes in the corners can make the board bigger.
        foreach (var corners in ((MenuFlyout)ScrewHolesButton.Flyout!).Items.OfType<MenuItem>().Where(m => m.CommandParameter is not null)) corners.Click += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(Board.ZoomToFit);
        ZoomInButton.Click += (_, _) => Zoom(1.25);
        ZoomOutButton.Click += (_, _) => Zoom(1 / 1.25);
        // A layout tab opens the LAYOUT ribbon, the schematic tab the SCHEMATIC one (unless SIMULATE or VIEW is open).
        document.Layouts.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LayoutsViewModel.Show3D))
            {
                ActiveView(document).Focus();
                return;
            }
            if (e.PropertyName != nameof(LayoutsViewModel.Selected)) return;
            if (document.Layouts.IsLayout) Ribbon.SelectedItem = LayoutTab;
            else if (Ribbon.SelectedItem == LayoutTab) Ribbon.SelectedIndex = 0;
            ActiveView(document).Focus();
        };
        // A click on a tray part puts it on the place tool.
        TrayList.SelectionChanged += (_, _) =>
        {
            if (TrayList.SelectedItem is not TrayItem item) return;
            document.Layouts.PlaceCommand.Execute(item);
            TrayList.SelectedItem = null;
            Board.Focus();
        };
        // A click on a problem selects what it is about and pans to it.
        ProblemList.SelectionChanged += (_, _) =>
        {
            if (ProblemList.SelectedItem is not ProblemItem item) return;
            document.ShowProblemCommand.Execute(item);
            // No selection is kept, so the same problem can be clicked again; the keys go on to the drawing.
            ProblemList.SelectedItem = null;
            ActiveView(document).Focus();
        };
        // A click on a part puts it on the place tool; the list keeps no selection, so the same part can be clicked again.
        PartList.SelectionChanged += (_, _) =>
        {
            if (PartList.SelectedItem is not Part part) return;
            document.PlaceCommand.Execute(part);
            PartList.SelectedItem = null;
            Canvas.Focus();
        };
        SnippetList.SelectionChanged += (_, _) =>
        {
            if (SnippetList.SelectedItem is not Schematic.SnippetItem snippet) return;
            document.Snippets.Insert(snippet, Canvas.Middle);
            SnippetList.SelectedItem = null;
            Canvas.ShowSelection();
            Canvas.Focus();
        };
        KeyDown += (_, e) =>
        {
            if (!e.KeyModifiers.HasFlag(KeyModifiers.Control) && !e.KeyModifiers.HasFlag(KeyModifiers.Meta)) return;
            // AltGr reports Ctrl+Alt: typing ń, ó or ś is not New, Open or Save.
            if (e.KeyModifiers.HasFlag(KeyModifiers.Alt)) return;
            switch (e.Key)
            {
                case Key.N:
                    document.NewCommand.Execute(null);
                    break;
                case Key.O:
                    document.OpenCommand.Execute(null);
                    break;
                case Key.S when e.KeyModifiers.HasFlag(KeyModifiers.Shift):
                    document.SaveAsCommand.Execute(null);
                    break;
                case Key.S:
                    document.SaveCommand.Execute(null);
                    break;
                default:
                    return;
            }
            e.Handled = true;
        };
    }

    private void WireScripts(ScriptsViewModel scripts)
    {
        scripts.OpenEditor = session => new ScriptEditorWindow(scripts, session).Show(this);
        scripts.ShowOutput = (title, lines) => NotesDialog.ShowAsync(this, title, lines, isOutput: true);
        scripts.AskName = suggestion => NameDialog.AskAsync(this, "Save the macro", "Its name, such as Renumber", suggestion, "Save");
        scripts.Confirm = (question, detail, action) => ConfirmDialog.AskAsync(this, question, detail, action);
        scripts.AskTrust = parts => ScriptTrustDialog.AskAsync(this, parts);
        MacroFolderButton.Click += async (_, _) =>
        {
            if (scripts.Folder is not { } folder) return;
            Directory.CreateDirectory(folder);
            await Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(folder));
        };
        RunMacroButton.Flyout = MacroMenu(scripts, scripts.RunCommand, examples: true);
        EditMacroButton.Flyout = MacroMenu(scripts, scripts.EditMacroCommand, examples: true);
        DeleteMacroButton.Flyout = MacroMenu(scripts, scripts.DeleteMacroCommand, examples: false);
        var parts = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        parts.Items.Add(new MenuItem { Header = "Empty", Command = scripts.AddPartCommand });
        parts.Items.Add(new Separator());
        foreach (var example in scripts.PartExamples) parts.Items.Add(new MenuItem { Header = example.Name, Command = scripts.AddPartCommand, CommandParameter = example });
        NewPartButton.Flyout = parts;
    }

    // The user's macros and the examples, rebuilt each time the menu opens.
    private static MenuFlyout MacroMenu(ScriptsViewModel scripts, ICommand command, bool examples)
    {
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        // An underscore in a menu header marks an access key: doubled, it shows as itself.
        MenuItem Item(MacroItem macro) => new() { Header = macro.Name.Replace("_", "__", StringComparison.Ordinal), Command = command, CommandParameter = macro };
        menu.Opening += (_, _) =>
        {
            menu.Items.Clear();
            var mine = scripts.Mine();
            foreach (var macro in mine) menu.Items.Add(Item(macro));
            if (mine.Count == 0) menu.Items.Add(new MenuItem { Header = "No macros of your own yet", IsEnabled = false });
            if (!examples) return;
            menu.Items.Add(new Separator());
            menu.Items.Add(new MenuItem { Header = "Examples", ItemsSource = scripts.Examples.Select(Item).ToList() });
        };
        return menu;
    }

    /// <summary>The ▾ menu of a named tool: preset names, and a box for another one; picking one starts the tool.</summary>
    private Flyout NameFlyout(string title, IReadOnlyList<string> presets, ICommand pick, string placeholder)
    {
        var flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        void Pick(string name)
        {
            pick.Execute(name);
            flyout.Hide();
            Canvas.Focus();
        }
        var buttons = new WrapPanel { Orientation = Orientation.Horizontal, MaxWidth = 200 };
        foreach (var name in presets)
        {
            var button = new Button { Content = name, Margin = new Thickness(0, 0, 4, 4), MinWidth = 56, HorizontalContentAlignment = HorizontalAlignment.Center };
            button.Click += (_, _) => Pick(name);
            buttons.Children.Add(button);
        }
        var other = new TextBox { PlaceholderText = placeholder };
        other.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || other.Text is not { } text || text.Trim().Length == 0) return;
            Pick(text);
            other.Text = "";
            e.Handled = true;
        };
        flyout.Content = new StackPanel
        {
            Spacing = 6,
            Width = 200,
            Children = { new TextBlock { Text = title, Classes = { "muted" } }, buttons, other },
        };
        return flyout;
    }
}
