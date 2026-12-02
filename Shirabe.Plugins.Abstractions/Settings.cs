namespace Shirabe.Plugins;

/// <summary>What a setting looks like and holds.</summary>
public enum SettingKind
{
    /// <summary>A line of text.</summary>
    Text,

    /// <summary>A secret such as an API key: the page hides it, and Shirabe keeps it in secure storage. Read it with <see cref="ISecrets"/> under the field's key.</summary>
    Secret,

    /// <summary>A switch. The value is <c>true</c> or <c>false</c>.</summary>
    Bool,

    /// <summary>A number. The value is written with the invariant culture, e.g. <c>0.5</c>.</summary>
    Number,

    /// <summary>One of <see cref="SettingField.Choices"/>. The value is the choice's id.</summary>
    Choice,

    /// <summary>A button. It holds no value; <see cref="IPluginSettings.ButtonClicked"/> is raised when it is pressed.</summary>
    Button,

    /// <summary>
    /// The address of a server the user runs or picks (<c>https://...</c>). Shirabe adds the address's host to the plugin's
    /// network permissions, switched off until the user allows it; a plain <c>http</c> address works only after a warning.
    /// </summary>
    ServerAddress,
}

/// <summary>An option of a <see cref="SettingKind.Choice"/> setting.</summary>
/// <param name="Id">What the value is when it is chosen.</param>
/// <param name="Label">What the user reads.</param>
public sealed record SettingChoice(string Id, string Label);

/// <summary>A setting the plugin wants on its page.</summary>
/// <param name="Key">Names the setting within the plugin: letters, digits, <c>-</c>, <c>_</c> and <c>.</c>.</param>
/// <param name="Kind">What it looks like and holds.</param>
/// <param name="Label">The text the user reads, already in <see cref="IPluginHost.Language"/>.</param>
/// <param name="Description">A sentence of explanation.</param>
/// <param name="Default">The value until the user sets one, as text (see <see cref="SettingKind"/>).</param>
/// <param name="Choices">The options of a <see cref="SettingKind.Choice"/> setting; null for the other kinds.</param>
public sealed record SettingField(
    string Key,
    SettingKind Kind,
    string Label,
    string? Description = null,
    string? Default = null,
    IReadOnlyList<SettingChoice>? Choices = null);

/// <summary>Data of the events of <see cref="IPluginSettings"/>.</summary>
public sealed class SettingEventArgs(string key) : EventArgs
{
    /// <summary>The key of the setting that changed or whose button was pressed.</summary>
    public string Key { get; } = key;
}

/// <summary>The plugin's own settings. Shirabe draws them on the plugin's page and keeps the values.</summary>
public interface IPluginSettings
{
    /// <summary>
    /// Sets what the page shows, replacing an earlier declaration (a value the user set is kept for a key that stays).
    /// Declare again when <see cref="IPluginHost.LanguageChanged"/> is raised.
    /// </summary>
    Task DeclareAsync(IReadOnlyList<SettingField> fields, CancellationToken cancellationToken = default);

    /// <summary>
    /// The value of a setting as text (see <see cref="SettingKind"/>), the default when the user has set none, or null when
    /// there is neither. Not for <see cref="SettingKind.Secret"/> settings: use <see cref="ISecrets"/>.
    /// </summary>
    Task<string?> GetAsync(string key, CancellationToken cancellationToken = default);

    /// <summary>The user changed a setting.</summary>
    event EventHandler<SettingEventArgs>? Changed;

    /// <summary>The user pressed a <see cref="SettingKind.Button"/>.</summary>
    event EventHandler<SettingEventArgs>? ButtonClicked;
}
