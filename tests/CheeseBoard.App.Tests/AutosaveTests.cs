using CheeseBoard.App.Schematic;
using CheeseBoard.Core.Persistence;

namespace CheeseBoard.App.Tests;

public sealed class AutosaveTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("cheeseboard-tests-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Folder => Path.Combine(_dir, "autosave");

    [Fact]
    public async Task Unsaved_changes_are_autosaved_and_saving_removes_them()
    {
        using var autosave = new Autosave(Folder);
        var doc = new DocumentViewModel("0.0.0-test") { Autosave = autosave };
        await doc.OpenExampleCommand.ExecuteAsync(doc.Examples[0]);
        doc.AutosaveTick();
        Assert.False(autosave.HasCopy);

        doc.Editor.KeyPressed("A", EditorModifiers.Control);
        doc.Editor.DeleteSelection();
        doc.AutosaveTick();
        Assert.True(autosave.HasCopy);
        // The running session holds its lock: nothing to recover while it lives.
        Assert.Empty(Autosave.FindOrphans(Folder));

        Assert.True(doc.Save(Path.Combine(_dir, "mine.cheeseboard")));
        Assert.False(autosave.HasCopy);
    }

    [Fact]
    public async Task A_crashed_session_is_offered_and_recovers_as_unsaved()
    {
        var original = Path.Combine(_dir, "amp.cheeseboard");
        var crashed = new DocumentViewModel("0.0.0-test") { Autosave = new Autosave(Folder) };
        await crashed.OpenExampleCommand.ExecuteAsync(crashed.Examples[1]);
        crashed.Save(original);
        crashed.Editor.KeyPressed("A", EditorModifiers.Control);
        crashed.Editor.DeleteSelection();
        crashed.AutosaveTick();
        // A crash: the files stay, the lock goes with the process. Copying them under another id is the same on disk.
        foreach (var file in Directory.GetFiles(Folder).Where(f => !f.EndsWith(".lock", StringComparison.Ordinal)))
        {
            File.Copy(file, Path.Combine(Folder, "crashed" + Path.GetExtension(file)));
        }

        var recovery = Assert.Single(Autosave.FindOrphans(Folder));
        Assert.Equal(original, recovery.Info.OriginalPath);
        var doc = new DocumentViewModel("0.0.0-test") { Autosave = new Autosave(Path.Combine(_dir, "other")) };
        Assert.True(doc.Recover(recovery));
        Assert.True(doc.Editor.History.IsDirty);
        Assert.Equal(original, doc.FilePath);
        Assert.Empty(doc.Editor.Project.Schematic.Components);
        Assert.Empty(Autosave.FindOrphans(Folder));
        crashed.Autosave!.Dispose();
        doc.Autosave!.Dispose();
    }

    [Fact]
    public void The_recent_list_puts_the_newest_first_without_repeats()
    {
        var saves = 0;
        var recent = new RecentFiles([], () => ++saves);
        for (var i = 0; i < 12; ++i) recent.Add(Path.Combine(_dir, $"{i}.cheeseboard"));
        recent.Add(Path.Combine(_dir, "5.cheeseboard"));
        Assert.Equal(RecentFiles.Max, recent.Paths.Count);
        Assert.Equal(Path.Combine(_dir, "5.cheeseboard"), recent.Paths[0]);
        Assert.Single(recent.Paths, p => p.EndsWith("5.cheeseboard", StringComparison.Ordinal));
        Assert.DoesNotContain(Path.Combine(_dir, "0.cheeseboard"), recent.Paths);
        Assert.Equal(13, saves);
    }

    [Fact]
    public async Task Open_and_save_remember_the_file_and_a_missing_one_is_forgotten()
    {
        var doc = new DocumentViewModel("0.0.0-test");
        var path = Path.Combine(_dir, "a.cheeseboard");
        ProjectFile.Save(Example.All[0].Load(), path, "test");
        Assert.True(doc.Open(path));
        Assert.Equal([path], doc.Recent.Paths);
        File.Delete(path);
        await doc.OpenRecentCommand.ExecuteAsync(path);
        Assert.Empty(doc.Recent.Paths);
        Assert.Contains("no longer there", doc.Message, StringComparison.Ordinal);
    }
}
