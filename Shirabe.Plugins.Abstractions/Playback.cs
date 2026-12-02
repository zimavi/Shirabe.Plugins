namespace Shirabe.Plugins;

/// <summary>
/// A song as a plugin sees it. There is deliberately no file path or media address: where a song's audio lives is the
/// user's business.
/// </summary>
/// <param name="Title">The song's title.</param>
/// <param name="Artists">Main and featured artists, one by one; may be empty.</param>
/// <param name="Album">The album's title, if the song has one.</param>
/// <param name="Duration">The song's length, if known.</param>
public sealed record TrackInfo(
    string Title,
    IReadOnlyList<string> Artists,
    string? Album = null,
    TimeSpan? Duration = null);

/// <summary>What the player is doing.</summary>
public enum PlaybackState
{
    /// <summary>Nothing is loaded.</summary>
    Stopped,

    /// <summary>A song is playing.</summary>
    Playing,

    /// <summary>A song is loaded and paused.</summary>
    Paused,
}

/// <summary>Why <see cref="IPlayback.Changed"/> was raised.</summary>
public enum PlaybackChangeReason
{
    /// <summary>A song was loaded, also when it replaced one that was playing and also when it is the same song again.</summary>
    Loaded,

    /// <summary>Playback was paused.</summary>
    Paused,

    /// <summary>Playback was started or resumed.</summary>
    Resumed,

    /// <summary>The position jumped (a seek or a restart).</summary>
    Seeked,

    /// <summary>Playback stopped (the queue ended or was cleared).</summary>
    Stopped,
}

/// <summary>The player at one moment.</summary>
/// <param name="Track">The loaded song, or null when <paramref name="State"/> is <see cref="PlaybackState.Stopped"/>.</param>
/// <param name="State">Whether it plays.</param>
/// <param name="Position">Where it is, in the song's own time (not scaled by the playback speed).</param>
/// <param name="Duration">The song's length, if known.</param>
/// <param name="Speed">The playback speed, 1 being normal.</param>
/// <param name="Volume">From 0 (silent) to 1.</param>
public sealed record PlaybackSnapshot(
    TrackInfo? Track,
    PlaybackState State,
    TimeSpan Position,
    TimeSpan? Duration,
    double Speed,
    double Volume);

/// <summary>Data of <see cref="IPlayback.Changed"/>.</summary>
public sealed class PlaybackChangedEventArgs(PlaybackSnapshot snapshot, PlaybackChangeReason reason) : EventArgs
{
    /// <summary>The player right after the change.</summary>
    public PlaybackSnapshot Snapshot { get; } = snapshot;

    /// <summary>What happened. While playing, the position moves on its own and raises nothing: work it out from <see cref="PlaybackSnapshot.Position"/> and the time of the event.</summary>
    public PlaybackChangeReason Reason { get; } = reason;
}

/// <summary>The player: what plays, and controls.</summary>
public interface IPlayback
{
    /// <summary>The player now. Needs <see cref="PluginPermissions.PlaybackObserve"/>.</summary>
    Task<PlaybackSnapshot> GetSnapshotAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// The player changed. Events arrive in order, never on the app's interface thread. Without
    /// <see cref="PluginPermissions.PlaybackObserve"/> none are raised.
    /// </summary>
    event EventHandler<PlaybackChangedEventArgs>? Changed;

    /// <summary>Pauses what plays, or plays what is paused. Needs <see cref="PluginPermissions.PlaybackControl"/>.</summary>
    Task PlayPauseAsync(CancellationToken cancellationToken = default);

    /// <summary>Plays the next song. Needs <see cref="PluginPermissions.PlaybackControl"/>.</summary>
    Task NextAsync(CancellationToken cancellationToken = default);

    /// <summary>Plays the previous song, or restarts this one when it is well under way. Needs <see cref="PluginPermissions.PlaybackControl"/>.</summary>
    Task PreviousAsync(CancellationToken cancellationToken = default);

    /// <summary>Moves to <paramref name="position"/> in the song's own time. Needs <see cref="PluginPermissions.PlaybackControl"/>.</summary>
    Task SeekAsync(TimeSpan position, CancellationToken cancellationToken = default);

    /// <summary>Sets the volume, 0 to 1. Needs <see cref="PluginPermissions.PlaybackControl"/>.</summary>
    Task SetVolumeAsync(double volume, CancellationToken cancellationToken = default);
}
