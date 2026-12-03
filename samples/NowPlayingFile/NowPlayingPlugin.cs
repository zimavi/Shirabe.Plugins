using Shirabe.Plugins;

namespace NowPlayingFile;

/// <summary>
/// Keeps <c>now-playing.txt</c> in the plugin's data folder up to date with the playing song. Shows playback events, the
/// playback controls, settings and what to do about permissions.
/// </summary>
public sealed class NowPlayingPlugin : ShirabePlugin
{
    public const string FileName = "now-playing.txt";

    private readonly Lock _file = new();
    private volatile bool _clearWhenPaused;

    protected override async Task OnStartAsync(CancellationToken cancellationToken)
    {
        await Host.Settings.DeclareAsync(
        [
            SettingFields.Bool("clearWhenPaused", "Empty the file while paused"),
            SettingFields.Button("next", "Skip to the next song", "Needs the permission to control playback."),
        ], cancellationToken);

        // Events arrive in order. Without the permission to see playback, none arrive.
        WhenPlaybackChanges((_, e) => Write(e.Snapshot));
        WhenSettingChanges((_, _) => _ = RunAsync(RefreshAsync));
        WhenPermissionsChange((_, _) => _ = RunAsync(RefreshAsync));
        WhenButtonClicked((_, _) => _ = RunAsync(() => Host.Playback.NextAsync(StoppingToken)));

        // A song that was loaded before the plugin started is not announced: look once.
        await RefreshAsync();
    }

    protected override ValueTask OnStopAsync()
    {
        Write(null); // an overlay must not keep showing a song after the plugin is gone
        return ValueTask.CompletedTask;
    }

    private async Task RefreshAsync()
    {
        _clearWhenPaused = await Host.Settings.GetBoolAsync("clearWhenPaused", false, StoppingToken);
        Write(Host.Permissions.IsGranted(PluginPermissions.PlaybackObserve)
            ? await Host.Playback.GetSnapshotAsync(StoppingToken)
            : null);
    }

    // For work nobody awaits (event handlers): a failure goes to the plugin's log instead of getting lost.
    private async Task RunAsync(Func<Task> work)
    {
        try
        {
            await work();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Host.Log(ex.Message); // for example "The permission ... is not granted."
        }
    }

    private void Write(PlaybackSnapshot? snapshot)
    {
        var text = snapshot?.Track is not { } track || (_clearWhenPaused && snapshot.State != PlaybackState.Playing)
            ? ""
            : track.Artists.Count == 0 ? track.Title : $"{string.Join(", ", track.Artists)} - {track.Title}";
        lock (_file) File.WriteAllText(Path.Combine(Host.DataFolder, FileName), text);
    }
}
