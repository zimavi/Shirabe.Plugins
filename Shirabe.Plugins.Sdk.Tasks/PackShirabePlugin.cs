using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;

using Shirabe.Plugins.Packaging;

namespace Shirabe.Plugins.Sdk.Tasks;

/// <summary>Builds the <c>.shplugin</c> from a plugin's output folder and reports every problem as a build error.</summary>
public sealed class PackShirabePlugin : Microsoft.Build.Utilities.Task
{
    /// <summary>The build's output folder: it holds <c>plugin.json</c>, the plugin assembly and its dependencies.</summary>
    [Required]
    public string OutputDirectory { get; set; } = "";

    /// <summary>The file name of the assembly this project builds (<c>$(TargetFileName)</c>).</summary>
    [Required]
    public string EntryAssembly { get; set; } = "";

    /// <summary>The project's version (<c>$(Version)</c>).</summary>
    [Required]
    public string Version { get; set; } = "";

    /// <summary>The package that was made.</summary>
    [Output]
    public string? PackagePath { get; set; }

    public override bool Execute()
    {
        try
        {
            PackagePath = PluginBuild.Pack(OutputDirectory, EntryAssembly, Version);
        }
        catch (InvalidPackageException ex)
        {
            foreach (var problem in ex.Problems)
                Log.LogError(subcategory: null, errorCode: "SHPLUGIN", helpKeyword: null, file: PluginPackage.ManifestFileName,
                    lineNumber: 0, columnNumber: 0, endLineNumber: 0, endColumnNumber: 0, message: problem);
        }

        return !Log.HasLoggedErrors;
    }
}
