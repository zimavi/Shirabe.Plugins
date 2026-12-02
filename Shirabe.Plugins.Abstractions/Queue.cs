namespace Shirabe.Plugins;

/// <summary>One place in the queue. The same song queued twice has two entries.</summary>
/// <param name="Id">Names the entry for <see cref="IQueue"/> calls. Opaque; it is only valid while the entry is in the queue.</param>
/// <param name="Track">The song.</param>
/// <param name="IsCurrent">True for the entry that is loaded now.</param>
public sealed record QueueEntry(string Id, TrackInfo Track, bool IsCurrent);

/// <summary>Data of <see cref="IQueue.Changed"/>.</summary>
public sealed class QueueChangedEventArgs(IReadOnlyList<QueueEntry> entries) : EventArgs
{
    /// <summary>The whole queue after the change, in play order.</summary>
    public IReadOnlyList<QueueEntry> Entries { get; } = entries;
}

/// <summary>The play queue. Entries are in play order, including the ones already played.</summary>
public interface IQueue
{
    /// <summary>The queue now. Needs <see cref="PluginPermissions.QueueRead"/>.</summary>
    Task<IReadOnlyList<QueueEntry>> GetAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// The list changed (entries added, removed or reordered, shuffle turned on or off), or the current entry moved. Needs
    /// <see cref="PluginPermissions.QueueRead"/>; without it none are raised.
    /// </summary>
    event EventHandler<QueueChangedEventArgs>? Changed;

    /// <summary>Plays the entry now. Needs <see cref="PluginPermissions.QueueEdit"/>.</summary>
    /// <returns>False when the entry is no longer in the queue.</returns>
    Task<bool> JumpAsync(string entryId, CancellationToken cancellationToken = default);

    /// <summary>Removes an entry. The entry that is loaded cannot be removed. Needs <see cref="PluginPermissions.QueueEdit"/>.</summary>
    /// <returns>False when it was not removed.</returns>
    Task<bool> RemoveAsync(string entryId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Moves an entry to <paramref name="newIndex"/> (a place in <see cref="GetAsync"/>'s list, counted after the move).
    /// The loaded song stays loaded, and keeps playing. Needs <see cref="PluginPermissions.QueueEdit"/>.
    /// </summary>
    /// <returns>False when the entry is gone or the index is out of range.</returns>
    Task<bool> MoveAsync(string entryId, int newIndex, CancellationToken cancellationToken = default);

    /// <summary>Removes everything except the entry that is loaded. Needs <see cref="PluginPermissions.QueueEdit"/>.</summary>
    Task ClearUpcomingAsync(CancellationToken cancellationToken = default);
}
