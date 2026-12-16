using Avalonia.Controls;
using CheeseBoard.App.Schematic;
using CheeseBoard.Core.Library;
using CheeseBoard.Formats;

namespace CheeseBoard.App;

/// <summary>Which of the parts read from library files to keep.</summary>
internal sealed partial class ImportDialog : Window
{
    public ImportDialog() => InitializeComponent();

    public ImportDialog(ImportViewModel viewModel)
        : this()
    {
        DataContext = viewModel;
        AddButton.Click += (_, _) => Close(viewModel.Ticked);
        CancelButton.Click += (_, _) => Close(null);
    }

    public static async Task<IReadOnlyList<Part>?> AskAsync(Window owner, PartImport import) =>
        await new ImportDialog(new(import)).ShowDialog<IReadOnlyList<Part>?>(owner);
}
