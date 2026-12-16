using System.Collections.Immutable;
using CheeseBoard.App.Audio;
using CheeseBoard.App.Schematic;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Editing;
using CheeseBoard.Simulation;

namespace CheeseBoard.App.Tests.Schematic;

public sealed class ListenViewModelTests
{
    private sealed class FakePlayer(Func<CancellationToken, Task>? play = null) : IAudioPlayer
    {
        public List<AudioClip> Played { get; } = [];

        public Task PlayAsync(AudioClip clip, CancellationToken cancel)
        {
            Played.Add(clip);
            return play?.Invoke(cancel) ?? Task.CompletedTask;
        }
    }

    private static ListenViewModel Listen(SchematicEditor editor, IAudioPlayer player, Func<ImmutableDictionary<ComponentId, double>>? positions = null)
    {
        var listen = new ListenViewModel(editor, positions ?? (() => ImmutableDictionary<ComponentId, double>.Empty)) { Player = player };
        listen.Length = listen.Lengths[0];
        return listen;
    }

    private static SchematicEditor Amp() => new(Example.All.Single(e => e.File == "class-a-transistor.cheeseboard").Load());

    [Fact]
    public async Task Plays_the_output_and_renders_again_only_after_a_change()
    {
        var editor = Amp();
        var player = new FakePlayer();
        var positions = ImmutableDictionary<ComponentId, double>.Empty;
        using var listen = Listen(editor, player, () => positions);
        await listen.ListenAsync();
        Assert.Equal("OUT", listen.Net);
        Assert.Null(listen.Message);
        Assert.Equal(1, Assert.Single(player.Played).Seconds, 6);
        Assert.StartsWith("peak ", listen.Status, StringComparison.Ordinal);
        Assert.False(listen.IsActive);

        await listen.ListenAsync();
        Assert.Same(player.Played[0], player.Played[1]);

        var r1 = editor.Project.Schematic.FindByDesignator("R1")!.Id;
        positions = positions.Add(r1, 0.2);
        await listen.ListenAsync();
        Assert.NotSame(player.Played[1], player.Played[2]);
        Assert.True(editor.History.Do(SchematicEdits.SetValue(r1, "120k")));
        await listen.ListenAsync();
        Assert.NotSame(player.Played[2], player.Played[3]);
    }

    [Fact]
    public async Task Plays_a_test_sound_or_an_opened_file_through_the_circuit()
    {
        var player = new FakePlayer();
        using var listen = Listen(Amp(), player);
        listen.Input = listen.Inputs[1];
        await listen.ListenAsync();
        Assert.Null(listen.Message);

        var folder = Directory.CreateTempSubdirectory("cheeseboard").FullName;
        try
        {
            var path = Path.Combine(folder, "riff.wav");
            new AudioClip([.. Enumerable.Range(0, 4800).Select(i => (float)Math.Sin(i * 0.05))], 48000).SaveWav(path);
            listen.PickInputPath = () => Task.FromResult<string?>(path);
            await listen.OpenInputAsync();
            Assert.Equal("riff", listen.Input!.Label);
            await listen.ListenAsync();
            // As long as the file, and a little for what rings on.
            Assert.Equal(0.4, player.Played[^1].Seconds, 2);
            Assert.NotSame(player.Played[0], player.Played[1]);

            await File.WriteAllTextAsync(path, "no sound", TestContext.Current.CancellationToken);
            await listen.OpenInputAsync();
            Assert.StartsWith("Could not open riff.wav", listen.Message, StringComparison.Ordinal);
            Assert.Equal("riff", listen.Input!.Label);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }

        using var silent = Listen(new SchematicEditor(Example.All.Single(e => e.File == "starter.cheeseboard").Load()), player);
        silent.Input = silent.Inputs[2];
        await silent.ListenAsync();
        Assert.Contains("no signal source", silent.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_button_stops_the_sound()
    {
        var started = new TaskCompletionSource();
        var player = new FakePlayer(async cancel =>
        {
            started.SetResult();
            await Task.Delay(Timeout.Infinite, cancel);
        });
        using var listen = Listen(Amp(), player);
        var playing = listen.ListenAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        Assert.True(listen.IsActive);
        Assert.Equal("Stop", listen.Label);
        await listen.ListenAsync();
        await playing.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        Assert.False(listen.IsActive);
        Assert.Null(listen.Message);
    }

    [Fact]
    public async Task A_silent_net_an_empty_sheet_and_a_missing_player_say_so()
    {
        var player = new FakePlayer(_ => throw new AudioPlayerException("no player"));
        using var listen = Listen(Amp(), player);
        listen.Refresh();
        listen.Net = "+9V";
        await listen.ListenAsync();
        Assert.Empty(player.Played);
        Assert.Contains("silent", listen.Message, StringComparison.Ordinal);
        listen.Net = "OUT";
        await listen.ListenAsync();
        Assert.Contains("no player", listen.Message, StringComparison.Ordinal);

        using var empty = Listen(new SchematicEditor(Project.Empty), player);
        await empty.ListenAsync();
        Assert.Contains("no net", empty.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Saves_a_wav()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cheeseboard-{Guid.NewGuid():N}.wav");
        try
        {
            using var listen = Listen(Amp(), new FakePlayer());
            listen.PickWavPath = name => Task.FromResult<string?>(name == "OUT" ? path : null);
            await listen.SaveWavAsync();
            Assert.Equal(44 + 48000 * 2, new FileInfo(path).Length);
            Assert.StartsWith("Saved OUT", listen.Message, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task The_system_player_skips_programs_that_are_not_there()
    {
        var error = await Assert.ThrowsAsync<AudioPlayerException>(() =>
            SystemAudioPlayer.PlayWithAsync(["cheeseboard-no-such-player"], "x.wav", TestContext.Current.CancellationToken));
        Assert.Contains("cheeseboard-no-such-player", error.Message, StringComparison.Ordinal);
    }
}
