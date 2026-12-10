namespace Shirabe.Plugins;

/// <summary>
/// What Shirabe offers a plugin. Every member that reaches something the user can switch off is checked at the moment it
/// is called, so a revoked permission takes effect at once.
/// </summary>
/// <remarks>
/// After the plugin is stopped every member throws <see cref="ObjectDisposedException"/>; keep nothing from the host that
/// a stopped plugin could still use.
/// </remarks>
public interface IPluginHost
{
    /// <summary>What the user has allowed right now.</summary>
    IPermissions Permissions { get; }

    /// <summary>The song that is playing, and controls. Needs <see cref="PluginPermissions.PlaybackObserve"/> and <see cref="PluginPermissions.PlaybackControl"/>.</summary>
    IPlayback Playback { get; }

    /// <summary>The play queue. Needs <see cref="PluginPermissions.QueueRead"/> and <see cref="PluginPermissions.QueueEdit"/>.</summary>
    IQueue Queue { get; }

    /// <summary>The plugin's own settings, drawn by Shirabe. No permission needed.</summary>
    IPluginSettings Settings { get; }

    /// <summary>Secure storage for this plugin alone. Needs <see cref="PluginPermissions.Secrets"/>.</summary>
    ISecrets Secrets { get; }

    /// <summary>
    /// For web requests. Only <c>https</c> and the hosts the user has allowed work (plain <c>http</c> only for a server
    /// address the user typed into a <see cref="SettingKind.ServerAddress"/> setting). Redirects are checked again; a refused
    /// request throws <see cref="PermissionDeniedException"/>. This covers requests made through this client only, not
    /// other ways a plugin can reach the network.
    /// </summary>
    HttpClient Http { get; }

    /// <summary>A folder for the plugin's own files. It exists, belongs to this plugin, and needs no permission.</summary>
    string DataFolder { get; }

    /// <summary>The language of Shirabe's interface as a tag such as <c>en</c> or <c>uk-UA</c>.</summary>
    string Language { get; }

    /// <summary>
    /// The language changed. A plugin that translates its own texts declares its settings again with
    /// <see cref="IPluginSettings.DeclareAsync"/>.
    /// </summary>
    event EventHandler? LanguageChanged;

    /// <summary>Writes a line to Shirabe's log (the plugin's page and the debug console).</summary>
    void Log(string message);

    /// <summary>Shows a message in Shirabe's notifications. Ignored without <see cref="PluginPermissions.Notifications"/>.</summary>
    void Notify(string message);

    /// <summary>Offers lyrics for songs that have none of their own. Without <see cref="PluginPermissions.LyricsProvide"/> it is never asked.</summary>
    void Register(ILyricsProvider provider);

    /// <summary>Offers covers. Without <see cref="PluginPermissions.CoverProvide"/> it is never asked.</summary>
    void Register(ICoverProvider provider);

    /// <summary>Offers metadata documents the user can look through. Without <see cref="PluginPermissions.MetadataProvide"/> it is never asked.</summary>
    void Register(IMetadataProvider provider);

    /// <summary>
    /// Offers an effect on the sound. Without <see cref="PluginPermissions.AudioDsp"/> it is never created, and a plugin that
    /// does not run inside Shirabe (<c>"isolation": "inprocess"</c>) cannot register one.
    /// </summary>
    void Register(IDspProcessorFactory factory);
}

/// <summary>Secure storage (the platform's own, such as Windows Credential Manager) for one plugin.</summary>
/// <remarks>Where the platform has none, secrets are kept in memory until the app closes, and the user is told so.</remarks>
public interface ISecrets
{
    /// <summary>The secret saved as <paramref name="name"/>, or null when there is none.</summary>
    Task<string?> GetAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>Saves <paramref name="secret"/>, replacing what was there.</summary>
    Task SetAsync(string name, string secret, CancellationToken cancellationToken = default);

    /// <summary>Removes the secret; nothing happens when there is none.</summary>
    Task DeleteAsync(string name, CancellationToken cancellationToken = default);
}
