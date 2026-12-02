using System.IO.Compression;

using Shirabe.Plugins.Packaging;
using Shirabe.Plugins.Sdk.Tasks;

using Xunit;

namespace Shirabe.Plugins.Sdk.Tests;

public class PluginBuildTests : IDisposable
{
    private readonly string _out = Path.Combine(Path.GetTempPath(), "shirabe-sdk-test-" + Guid.NewGuid().ToString("N"));

    public PluginBuildTests() => Directory.CreateDirectory(_out);

    public void Dispose() => Directory.Delete(_out, recursive: true);

    private void Write(string name, string text = "x") => File.WriteAllText(Path.Combine(_out, name), text);

    private void Manifest(string version = "1.0.0", string entry = "Example.dll", string api = PluginApi.Version) =>
        Write("plugin.json", new PluginManifest
        {
            Id = "example.com.lyrics", Name = "Example", Version = version, Api = api, Entry = entry, Authors = ["me"],
            Permissions = [PluginPermissions.LyricsProvide],
        }.ToJson());

    private static InvalidPackageException Refused(Action action) => Assert.Throws<InvalidPackageException>(action);

    [Fact]
    public void A_build_folder_becomes_a_package_without_the_shared_assembly()
    {
        Manifest();
        Write("Example.dll");
        Write("Example.pdb");
        Write("Example.deps.json");
        Write("Dependency.dll");
        Write("Shirabe.Plugins.Abstractions.dll");
        Write("Shirabe.Plugins.Abstractions.xml");

        var package = PluginBuild.Pack(_out, "Example.dll", "1.0.0");

        Assert.Equal(Path.Combine(_out, "example.com.lyrics-1.0.0.shplugin"), package);
        using var archive = ZipFile.OpenRead(package);
        Assert.Equal(["Dependency.dll", "Example.deps.json", "Example.dll", "plugin.json"],
            archive.Entries.Select(e => e.FullName).Order().ToArray());
    }

    [Fact]
    public void Building_again_next_to_an_old_package_works_and_does_not_pack_it()
    {
        Manifest();
        Write("Example.dll");
        PluginBuild.Pack(_out, "Example.dll", "1.0.0");

        var package = PluginBuild.Pack(_out, "Example.dll", "1.0.0");

        Assert.Equal(3 - 1, PluginPackage.Inspect(package).FileCount); // Example.dll and plugin.json
        Assert.False(File.Exists(package + ".tmp"));
    }

    [Fact]
    public void A_missing_manifest_says_how_to_add_one() =>
        Assert.Contains("Add a plugin.json", Refused(() => PluginBuild.Pack(_out, "Example.dll", "1.0.0")).Problems[0]);

    [Fact]
    public void Entry_version_and_api_must_agree_with_the_build_and_all_problems_are_reported()
    {
        Manifest(version: "1.0.1", entry: "Other.dll", api: "9.9");
        Write("Other.dll");

        var problems = Refused(() => PluginBuild.Pack(_out, "Example.dll", "1.0.0")).Problems;

        Assert.Contains(problems, p => p.StartsWith("entry:") && p.Contains("Example.dll"));
        Assert.Contains(problems, p => p.StartsWith("version:") && p.Contains("1.0.1"));
        Assert.Contains(problems, p => p.StartsWith("api:") && p.Contains("9.9"));
        Assert.Empty(Directory.GetFiles(_out, "*.shplugin"));
    }

    [Fact]
    public void Manifest_rule_breaks_are_reported_too()
    {
        Write("plugin.json", """{"id":"x","name":"Example","version":"1.0.0","api":"0.1","entry":"Example.dll","authors":["me"]}""");
        Write("Example.dll");

        Assert.Contains(Refused(() => PluginBuild.Pack(_out, "Example.dll", "1.0.0")).Problems, p => p.StartsWith("id:"));
    }
}
