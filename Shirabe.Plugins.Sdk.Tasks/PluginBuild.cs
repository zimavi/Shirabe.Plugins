using System.Text;

using Shirabe.Plugins.Packaging;

namespace Shirabe.Plugins.Sdk.Tasks;

/// <summary>What happens when a plugin is built, apart from MSBuild: kept here so a test can run it.</summary>
public static class PluginBuild
{
    /// <summary>
    /// Checks the manifest in <paramref name="outputDirectory"/> against the build and packs the folder into
    /// <c>&lt;id&gt;-&lt;version&gt;.shplugin</c> beside it.
    /// </summary>
    /// <param name="entryAssembly">The assembly the project builds; the manifest's <c>entry</c> must name it.</param>
    /// <param name="version">The project's version; the manifest's <c>version</c> must equal it, or the two would drift apart.</param>
    /// <param name="hostApi">The contract version the Sdk was built with.</param>
    /// <returns>The path of the package.</returns>
    /// <exception cref="InvalidPackageException">Everything that is wrong, one sentence each.</exception>
    public static string Pack(string outputDirectory, string entryAssembly, string version, string hostApi = PluginApi.Version)
    {
        var manifestPath = Path.Combine(outputDirectory, PluginPackage.ManifestFileName);
        if (!File.Exists(manifestPath))
            throw new InvalidPackageException(
                [$"\"{PluginPackage.ManifestFileName}\" was not found. Add a plugin.json to the project (or set ShirabePluginManifest to its path)."]);

        if (!PluginManifest.TryParse(File.ReadAllText(manifestPath, Encoding.UTF8), out var manifest, out var error))
            throw new InvalidPackageException([error]);

        var problems = manifest.Validate().ToList();
        if (manifest.Entry != entryAssembly)
            problems.Add($"entry: is \"{manifest.Entry}\" but this project builds \"{entryAssembly}\".");
        if (manifest.Version != version)
            problems.Add($"version: is \"{manifest.Version}\" in plugin.json but \"{version}\" in the project (<Version>); make them equal.");
        if (!ApiCompatibility.IsSupported(manifest.Api, hostApi))
            problems.Add($"api: is \"{manifest.Api}\" but the Shirabe.Plugins packages this project uses are for API {hostApi}.");
        if (problems.Count > 0) throw new InvalidPackageException(problems);

        var package = Path.Combine(outputDirectory, $"{manifest.Id}-{manifest.Version}{PluginPackage.Extension}");
        PluginPackage.Pack(outputDirectory, package);
        return package;
    }
}
