using System.Diagnostics.CodeAnalysis;

namespace Shirabe.Plugins;

/// <summary>
/// The ids of the permissions a plugin can ask for in its manifest. The user switches each one on or off.
/// </summary>
public static class PluginPermissions
{
    /// <summary>The plugin is asked for lyrics (<see cref="ILyricsProvider"/>).</summary>
    public const string LyricsProvide = "lyrics.provide";

    /// <summary>The plugin is asked for covers (<see cref="ICoverProvider"/>).</summary>
    public const string CoverProvide = "cover.provide";

    /// <summary>The plugin is asked for metadata documents (<see cref="IMetadataProvider"/>).</summary>
    public const string MetadataProvide = "metadata.provide";

    /// <summary>The plugin may read what is playing and be told when it changes.</summary>
    public const string PlaybackObserve = "playback.observe";

    /// <summary>The plugin may play, pause, skip, seek and set the volume.</summary>
    public const string PlaybackControl = "playback.control";

    /// <summary>The plugin may read the queue.</summary>
    public const string QueueRead = "queue.read";

    /// <summary>The plugin may jump to, remove and reorder queue entries and clear what is upcoming.</summary>
    public const string QueueEdit = "queue.edit";

    /// <summary>The plugin may keep secrets in secure storage.</summary>
    public const string Secrets = "secrets";

    /// <summary>The plugin may show notifications.</summary>
    public const string Notifications = "notifications";

    /// <summary>
    /// The plugin may change the sound (<see cref="IDspProcessorFactory"/>). It runs inside Shirabe's audio thread, so the
    /// manifest must also ask for <c>"isolation": "inprocess"</c>, and the user must allow full access.
    /// </summary>
    public const string AudioDsp = "audio.dsp";

    private const string NetworkPrefix = "network:";

    /// <summary>The permission to reach one host through <see cref="IPluginHost.Http"/>, e.g. <c>network:lyrics.example.com</c>.</summary>
    public static string Network(string host) => NetworkPrefix + host.Trim().ToLowerInvariant();

    /// <summary>Whether <paramref name="id"/> is a network permission, and for which host (lower case).</summary>
    public static bool TryGetNetworkHost(string id, [NotNullWhen(true)] out string? host)
    {
        host = null;
        if (!id.StartsWith(NetworkPrefix, StringComparison.Ordinal) || id.Length == NetworkPrefix.Length) return false;

        host = id[NetworkPrefix.Length..];
        return true;
    }

    /// <summary>Whether <paramref name="id"/> is a permission of this version of the contract.</summary>
    public static bool IsKnown(string id) => All.Contains(id) || TryGetNetworkHost(id, out _);

    /// <summary>Every permission except the per-host network ones.</summary>
    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        LyricsProvide, CoverProvide, MetadataProvide, PlaybackObserve, PlaybackControl, QueueRead, QueueEdit, Secrets,
        Notifications, AudioDsp,
    };
}

/// <summary>What the user has allowed the plugin.</summary>
public interface IPermissions
{
    /// <summary>Whether the user allows <paramref name="id"/> right now (see <see cref="PluginPermissions"/>).</summary>
    bool IsGranted(string id);

    /// <summary>The user switched a permission on or off.</summary>
    event EventHandler? Changed;
}

/// <summary>A call needs a permission the user has not given (or has taken back).</summary>
public sealed class PermissionDeniedException(string permission)
    : InvalidOperationException($"The permission \"{permission}\" is not granted.")
{
    /// <summary>The id of the missing permission.</summary>
    public string Permission { get; } = permission;
}
