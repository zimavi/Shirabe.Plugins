using System.Globalization;

namespace Shirabe.Plugins;

/// <summary>Reads settings as the types they hold (see <see cref="SettingKind"/>).</summary>
public static class SettingsExtensions
{
    /// <summary>A <see cref="SettingKind.Bool"/> setting; <paramref name="fallback"/> when it has no readable value.</summary>
    public static async Task<bool> GetBoolAsync(this IPluginSettings settings, string key, bool fallback,
        CancellationToken cancellationToken = default) =>
        bool.TryParse(await settings.GetAsync(key, cancellationToken).ConfigureAwait(false), out var value) ? value : fallback;

    /// <summary>A <see cref="SettingKind.Number"/> setting; <paramref name="fallback"/> when it has no readable value.</summary>
    public static async Task<double> GetNumberAsync(this IPluginSettings settings, string key, double fallback,
        CancellationToken cancellationToken = default) =>
        double.TryParse(await settings.GetAsync(key, cancellationToken).ConfigureAwait(false), NumberStyles.Float,
            CultureInfo.InvariantCulture, out var value)
            ? value
            : fallback;

    /// <summary>A <see cref="SettingKind.ServerAddress"/> setting, or null when it is empty or not an http(s) address.</summary>
    public static async Task<Uri?> GetServerAddressAsync(this IPluginSettings settings, string key,
        CancellationToken cancellationToken = default) =>
        Uri.TryCreate(await settings.GetAsync(key, cancellationToken).ConfigureAwait(false), UriKind.Absolute, out var uri) &&
        uri.Scheme is "http" or "https"
            ? uri
            : null;
}

/// <summary>Short ways to write the <see cref="SettingField"/> list for <see cref="IPluginSettings.DeclareAsync"/>.</summary>
public static class SettingFields
{
    /// <summary>A line of text.</summary>
    public static SettingField Text(string key, string label, string? description = null, string? @default = null) =>
        new(key, SettingKind.Text, label, description, @default);

    /// <summary>A secret such as an API key (read it with <see cref="ISecrets"/>).</summary>
    public static SettingField Secret(string key, string label, string? description = null) =>
        new(key, SettingKind.Secret, label, description);

    /// <summary>A switch.</summary>
    public static SettingField Bool(string key, string label, bool @default = false, string? description = null) =>
        new(key, SettingKind.Bool, label, description, @default ? "true" : "false");

    /// <summary>A number.</summary>
    public static SettingField Number(string key, string label, double @default = 0, string? description = null) =>
        new(key, SettingKind.Number, label, description, @default.ToString(CultureInfo.InvariantCulture));

    /// <summary>One of <paramref name="choices"/>; <paramref name="default"/> is a choice's id.</summary>
    public static SettingField Choice(string key, string label, IReadOnlyList<SettingChoice> choices,
        string? @default = null, string? description = null) =>
        new(key, SettingKind.Choice, label, description, @default, choices);

    /// <summary>A button; <see cref="IPluginSettings.ButtonClicked"/> reports presses.</summary>
    public static SettingField Button(string key, string label, string? description = null) =>
        new(key, SettingKind.Button, label, description);

    /// <summary>The address of a server the user picks; its host becomes a network permission the user must allow.</summary>
    public static SettingField ServerAddress(string key, string label, string? description = null,
        string? @default = null) =>
        new(key, SettingKind.ServerAddress, label, description, @default);
}
