using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Shirabe.Plugins.Packaging;

/// <summary>
/// <c>plugin.json</c>: what a plugin says about itself. Reading never judges: a manifest that breaks a rule is still read,
/// and <see cref="Validate"/> says what is wrong. Members this version does not know are ignored.
/// </summary>
public sealed partial class PluginManifest
{
    /// <summary>The value of <see cref="Isolation"/> that asks to run inside the app.</summary>
    public const string InProcessIsolation = "inprocess";

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    // Names a folder, so strict: lower case, dot-separated labels (a reversed domain name such as example.com.lyrics).
    [GeneratedRegex(@"^[a-z0-9]([a-z0-9-]*[a-z0-9])?(\.[a-z0-9]([a-z0-9-]*[a-z0-9])?)+$")]
    private static partial Regex IdPattern();

    [GeneratedRegex(@"^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(-[0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*)?(\+[0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*)?$")]
    private static partial Regex VersionPattern();

    [GeneratedRegex(@"^(0|[1-9]\d*)\.(0|[1-9]\d*)$")]
    private static partial Regex ApiPattern();

    [GeneratedRegex(@"^[A-Za-z0-9._-]+\.dll$")]
    private static partial Regex EntryPattern();

    [GeneratedRegex(@"^[a-z0-9]([a-z0-9-]*[a-z0-9])?(\.[a-z0-9]([a-z0-9-]*[a-z0-9])?)*$")]
    private static partial Regex HostPattern();

    // A device name is reserved on Windows even with an extension, and the id becomes a folder name.
    internal static readonly HashSet<string> ReservedNames = new(StringComparer.Ordinal)
    {
        "con", "prn", "aux", "nul", "com1", "com2", "com3", "com4", "com5", "com6", "com7", "com8", "com9", "lpt1",
        "lpt2", "lpt3", "lpt4", "lpt5", "lpt6", "lpt7", "lpt8", "lpt9",
    };

    /// <summary>The plugin's identity, e.g. <c>example.com.lyrics</c>. Never changes between versions.</summary>
    public string Id { get; init => field = value ?? ""; } = "";

    /// <summary>The name the user reads.</summary>
    public string Name { get; init => field = value ?? ""; } = "";

    /// <summary>The plugin's own version, SemVer such as <c>1.2.0</c>.</summary>
    public string Version { get; init => field = value ?? ""; } = "";

    /// <summary>The contract version the plugin was built for, <c>major.minor</c> (see <see cref="PluginApi.Version"/>).</summary>
    public string Api { get; init => field = value ?? ""; } = "";

    /// <summary>The file name of the plugin's assembly, in the package's top folder, e.g. <c>ExampleLyrics.dll</c>.</summary>
    public string Entry { get; init => field = value ?? ""; } = "";

    /// <summary>Who made it.</summary>
    public IReadOnlyList<string> Authors { get; init => field = value ?? []; } = [];

    /// <summary>One or two sentences about what it does.</summary>
    public string? Description { get; init; }

    /// <summary>The plugin's licence as an SPDX expression such as <c>MIT</c>.</summary>
    public string? License { get; init; }

    /// <summary>The permissions it asks for (see <see cref="PluginPermissions"/>), except network access, which <see cref="Network"/> lists.</summary>
    public IReadOnlyList<string> Permissions { get; init => field = value ?? []; } = [];

    /// <summary>The hosts it reaches, e.g. <c>lyrics.example.com</c>: a name only, no scheme, port or path. The user allows each one.</summary>
    public IReadOnlyList<string> Network { get; init => field = value ?? []; } = [];

    /// <summary>
    /// Left out, the plugin runs in a process of its own that the system restricts. <see cref="InProcessIsolation"/> asks
    /// to run inside the app instead, with everything the user's account can do, which the user has to accept.
    /// </summary>
    public string? Isolation { get; init; }

    /// <summary>Reads a manifest. Fails only when the text is not JSON of the right shape (see <see cref="Validate"/> for the rules).</summary>
    public static bool TryParse(string json, [NotNullWhen(true)] out PluginManifest? manifest,
        [NotNullWhen(false)] out string? error)
    {
        try
        {
            manifest = JsonSerializer.Deserialize<PluginManifest>(json, Json);
            error = manifest is null ? "plugin.json is empty." : null;
            return manifest is not null;
        }
        catch (JsonException ex)
        {
            manifest = null;
            error = $"plugin.json is not valid: {ex.Message}";
            return false;
        }
    }

    /// <summary>The manifest as JSON, as a package author would write it.</summary>
    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>Every rule the manifest breaks, as sentences naming the member; empty when it is fine.</summary>
    public IReadOnlyList<string> Validate()
    {
        var problems = new List<string>();
        var permissions = Permissions.Where(p => p is not null).ToList(); // "null" inside a JSON list is a mistake, not a crash
        var hosts = Network.Where(h => h is not null).ToList();
        if (permissions.Count != Permissions.Count || hosts.Count != Network.Count)
            problems.Add("permissions and network: a list has an empty (null) entry.");

        if (!IdPattern().IsMatch(Id) || Id.Length > 100)
            problems.Add("id: use a reversed domain name in lower case, such as example.com.lyrics (letters, digits, - and dots; at most 100 characters).");
        else if (ReservedNames.Contains(Id.Split('.')[0]))
            problems.Add($"id: \"{Id.Split('.')[0]}\" is a reserved name on Windows and cannot start an id.");

        if (string.IsNullOrWhiteSpace(Name) || Name.Length > 100)
            problems.Add("name: required, at most 100 characters.");
        if (!VersionPattern().IsMatch(Version))
            problems.Add("version: use SemVer, such as 1.2.0 or 1.0.0-beta.1.");
        if (!ApiPattern().IsMatch(Api))
            problems.Add("api: use major.minor, such as 0.2.");
        if (!EntryPattern().IsMatch(Entry))
            problems.Add("entry: the file name of the plugin's .dll in the package's top folder, without a path.");

        if (Authors.Count == 0 || Authors.Any(string.IsNullOrWhiteSpace))
            problems.Add("authors: at least one name, none empty.");
        if (Description is { Length: > 1000 })
            problems.Add("description: at most 1000 characters.");
        if (License is { Length: > 100 })
            problems.Add("license: at most 100 characters.");
        if (Isolation is not (null or InProcessIsolation))
            problems.Add($"isolation: leave it out, or use \"{InProcessIsolation}\".");

        foreach (var duplicate in permissions.GroupBy(p => p).Where(g => g.Count() > 1))
            problems.Add($"permissions: \"{duplicate.Key}\" is listed twice.");
        foreach (var permission in permissions.Distinct())
        {
            if (PluginPermissions.TryGetNetworkHost(permission, out _))
                problems.Add($"permissions: \"{permission}\" belongs in \"network\", as the host name alone.");
            else if (!PluginPermissions.IsKnown(permission))
                problems.Add($"permissions: \"{permission}\" is not a permission of API {PluginApi.Version}.");
        }

        if (permissions.Contains(PluginPermissions.AudioDsp) && Isolation != InProcessIsolation)
            problems.Add($"permissions: \"{PluginPermissions.AudioDsp}\" needs \"isolation\": \"{InProcessIsolation}\", since the effect runs in Shirabe's audio thread.");

        foreach (var duplicate in hosts.GroupBy(h => h).Where(g => g.Count() > 1))
            problems.Add($"network: \"{duplicate.Key}\" is listed twice.");
        foreach (var host in hosts.Distinct())
            if (host.Length > 253 || !HostPattern().IsMatch(host))
                problems.Add($"network: \"{host}\" is not a host name (lower case, no scheme, port or path).");

        return problems;
    }
}
