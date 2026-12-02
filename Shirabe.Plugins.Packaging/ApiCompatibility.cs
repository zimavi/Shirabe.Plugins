namespace Shirabe.Plugins.Packaging;

/// <summary>Whether a plugin built for one contract version runs on a host that has another.</summary>
public static class ApiCompatibility
{
    /// <summary>
    /// From major 1 on, a plugin runs when its major equals the host's and its minor is not above the host's. While the major
    /// is 0 every minor may break the contract, so both numbers must be equal.
    /// </summary>
    /// <param name="pluginApi">The manifest's <c>api</c>, <c>major.minor</c>.</param>
    /// <param name="hostApi">The host's contract version, usually <see cref="PluginApi.Version"/>.</param>
    /// <returns>False also when either text is not <c>major.minor</c>.</returns>
    public static bool IsSupported(string pluginApi, string hostApi)
    {
        if (!TryParse(pluginApi, out var plugin) || !TryParse(hostApi, out var host)) return false;

        return plugin.Major == host.Major && (plugin.Major == 0 ? plugin.Minor == host.Minor : plugin.Minor <= host.Minor);
    }

    private static bool TryParse(string text, out (int Major, int Minor) version)
    {
        version = default;
        var parts = text.Split('.');
        if (parts.Length != 2 || !int.TryParse(parts[0], out var major) || !int.TryParse(parts[1], out var minor) ||
            major < 0 || minor < 0 || parts.Any(p => p.Length == 0 || p.Any(c => !char.IsAsciiDigit(c)))) return false;

        version = (major, minor);
        return true;
    }
}
