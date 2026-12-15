using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using CheeseBoard.Simulation;

namespace CheeseBoard.App.Audio;

/// <summary>Sound could not be played; the message says why.</summary>
public sealed class AudioPlayerException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Plays a clip to its end.</summary>
public interface IAudioPlayer
{
    /// <exception cref="AudioPlayerException">There is nothing to play it with.</exception>
    /// <exception cref="OperationCanceledException">Stopped.</exception>
    Task PlayAsync(AudioClip clip, CancellationToken cancel);
}

/// <summary>
/// Plays through what the system already has, so no audio library ships with the app: PlaySound on Windows, afplay on
/// macOS, and PipeWire's, PulseAudio's or ALSA's player on Linux. The clip goes through a WAV in <paramref name="folder"/>.
/// </summary>
internal sealed class SystemAudioPlayer(string folder) : IAudioPlayer
{
    private static readonly string[] LinuxPlayers = ["pw-play", "paplay", "aplay"];

    public async Task PlayAsync(AudioClip clip, CancellationToken cancel)
    {
        // A name of its own: two windows, or a clip stopped just now, do not share a file.
        var path = Path.Combine(folder, $"listen-{Guid.NewGuid():N}.wav");
        try
        {
            Directory.CreateDirectory(folder);
            clip.SaveWav(path);
            if (OperatingSystem.IsWindows()) await PlayWindowsAsync(path, clip.Seconds, cancel);
            else await PlayWithAsync(OperatingSystem.IsMacOS() ? ["afplay"] : LinuxPlayers, path, cancel);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new AudioPlayerException(e.Message, e);
        }
        finally
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Still held by the player: it stays in the cache folder.
            }
        }
    }

    /// <summary>The first of the programs that plays the file; one that is missing or fails hands over to the next.</summary>
    internal static async Task PlayWithAsync(IReadOnlyList<string> programs, string path, CancellationToken cancel)
    {
        foreach (var program in programs)
        {
            cancel.ThrowIfCancellationRequested();
            Process? process;
            try
            {
                process = Process.Start(new ProcessStartInfo(program, [path]) { UseShellExecute = false, CreateNoWindow = true });
            }
            catch (Win32Exception)
            {
                continue;
            }
            if (process is null) continue;
            using (process)
            {
                try
                {
                    await process.WaitForExitAsync(cancel);
                }
                catch (OperationCanceledException)
                {
                    process.Kill();
                    throw;
                }
                if (process.ExitCode == 0) return;
            }
        }
        throw new AudioPlayerException($"no sound player worked (tried {string.Join(", ", programs)}); Save WAV still does");
    }

    private static async Task PlayWindowsAsync(string path, double seconds, CancellationToken cancel)
    {
        const uint Async = 0x1, NoDefault = 0x2, FileName = 0x20000;
        if (!PlaySound(path, 0, Async | NoDefault | FileName)) throw new AudioPlayerException("Windows could not play the sound; Save WAV still works");
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(seconds + 0.2), cancel);
        }
        finally
        {
            // Stops it, and lets go of the file.
            PlaySound(null, 0, 0);
        }
    }

    [DllImport("winmm.dll", EntryPoint = "PlaySoundW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PlaySound(string? sound, nint module, uint flags);
}
