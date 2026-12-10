using System.IO.Compression;
using System.Text;

using Xunit;

namespace Shirabe.Plugins.Packaging.Tests;

public class ManifestTests
{
    private static PluginManifest Valid() => new()
    {
        Id = "example.com.lyrics", Name = "Example", Version = "1.0.0", Api = "0.2", Entry = "Example.dll",
        Authors = ["me"], Permissions = [PluginPermissions.LyricsProvide], Network = ["lyrics.example.com"],
    };

    [Fact]
    public void A_complete_manifest_is_valid_and_survives_json()
    {
        Assert.Empty(Valid().Validate());

        Assert.True(PluginManifest.TryParse(Valid().ToJson(), out var back, out _));
        Assert.Equal("example.com.lyrics", back.Id);
        Assert.Equal(["lyrics.example.com"], back.Network);
        Assert.Empty(back.Validate());
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("\"inprocess\"", true)]
    [InlineData("\"InProcess\"", false)]
    [InlineData("\"sandbox\"", false)]
    [InlineData("\"\"", false)]
    public void Isolation_is_left_out_or_asks_to_run_inside_the_app(string? json, bool valid)
    {
        var text = Valid().ToJson();
        if (json is not null) text = text.Replace("\"isolation\": null", "\"isolation\": " + json);

        Assert.True(PluginManifest.TryParse(text, out var manifest, out _));
        Assert.Equal(json?.Trim('"'), manifest.Isolation);
        Assert.Equal(valid, !manifest.Validate().Any(problem => problem.StartsWith("isolation:")));
    }

    [Theory]
    [InlineData("example")] // one label: not a domain-style id
    [InlineData("Example.com.lyrics")]
    [InlineData("example..lyrics")]
    [InlineData("example.com/../x")]
    [InlineData("-example.com")]
    [InlineData("con.example")] // a device name on Windows, even with an extension
    [InlineData("lpt1.plugin")]
    [InlineData("")]
    public void Ids_that_cannot_be_folder_names_are_refused(string id) =>
        Assert.Contains(new PluginManifest { Id = id, Name = "x", Version = "1.0.0", Api = "0.2", Entry = "x.dll", Authors = ["a"] }
            .Validate(), p => p.StartsWith("id:"));

    [Theory]
    [InlineData("version", "1.0")]
    [InlineData("version", "v1.0.0")]
    [InlineData("api", "1")]
    [InlineData("api", "0.1.0")]
    [InlineData("entry", "dir/Example.dll")]
    [InlineData("entry", "..\\Example.dll")]
    [InlineData("entry", "Example.exe")]
    [InlineData("name", "")]
    public void Bad_members_are_named(string member, string value)
    {
        var m = Valid();
        m = member switch
        {
            "version" => new PluginManifest { Id = m.Id, Name = m.Name, Version = value, Api = m.Api, Entry = m.Entry, Authors = m.Authors },
            "api" => new PluginManifest { Id = m.Id, Name = m.Name, Version = m.Version, Api = value, Entry = m.Entry, Authors = m.Authors },
            "entry" => new PluginManifest { Id = m.Id, Name = m.Name, Version = m.Version, Api = m.Api, Entry = value, Authors = m.Authors },
            _ => new PluginManifest { Id = m.Id, Name = value, Version = m.Version, Api = m.Api, Entry = m.Entry, Authors = m.Authors },
        };

        Assert.Contains(m.Validate(), p => p.StartsWith(member + ":"));
    }

    [Fact]
    public void Permissions_must_be_known_unique_and_network_goes_in_its_own_list()
    {
        var m = new PluginManifest
        {
            Id = "example.com.x", Name = "x", Version = "1.0.0", Api = "0.2", Entry = "x.dll", Authors = ["a"],
            Permissions = ["queue.edit", "queue.edit", "filesystem", "network:example.com"],
            Network = ["https://example.com", "Example.com", "a.com", "a.com"],
        };

        var problems = m.Validate();

        Assert.Contains(problems, p => p.Contains("\"queue.edit\" is listed twice"));
        Assert.Contains(problems, p => p.Contains("\"filesystem\" is not a permission"));
        Assert.Contains(problems, p => p.Contains("belongs in \"network\""));
        Assert.Contains(problems, p => p.Contains("\"https://example.com\" is not a host name"));
        Assert.Contains(problems, p => p.Contains("\"Example.com\" is not a host name"));
        Assert.Contains(problems, p => p.Contains("\"a.com\" is listed twice"));
    }

    [Fact]
    public void Audio_dsp_needs_to_run_inside_the_app()
    {
        PluginManifest With(string? isolation) => new()
        {
            Id = "example.com.x", Name = "x", Version = "1.0.0", Api = "0.2", Entry = "x.dll", Authors = ["a"],
            Permissions = [PluginPermissions.AudioDsp], Isolation = isolation,
        };

        Assert.Contains(With(null).Validate(), p => p.Contains("\"audio.dsp\" needs \"isolation\": \"inprocess\""));
        Assert.Empty(With(PluginManifest.InProcessIsolation).Validate());
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{\"id\": 5}")]
    public void Text_that_is_not_a_manifest_is_reported_not_thrown(string json)
    {
        Assert.False(PluginManifest.TryParse(json, out var manifest, out var error));
        Assert.Null(manifest);
        Assert.NotEmpty(error);
    }

    [Fact]
    public void Nulls_in_json_become_validation_problems_not_crashes()
    {
        Assert.True(PluginManifest.TryParse(
            """{"id":null,"name":null,"authors":null,"permissions":["a",null],"network":null}""", out var m, out _));

        Assert.NotEmpty(m.Validate());
    }

    [Fact]
    public void Unknown_members_are_ignored() =>
        Assert.True(PluginManifest.TryParse("""{"id":"a.b","future":{"x":1}}""", out _, out _));

    [Theory]
    [InlineData("0.1", "0.1", true)]
    [InlineData("0.1", "0.2", false)] // major 0: every minor may break
    [InlineData("0.2", "0.1", false)]
    [InlineData("1.0", "1.2", true)]
    [InlineData("1.3", "1.2", false)]
    [InlineData("2.0", "1.9", false)]
    [InlineData("1.0", "2.0", false)]
    [InlineData("1", "1.0", false)]
    [InlineData("a.b", "1.0", false)]
    [InlineData("1.-1", "1.0", false)]
    public void Api_compatibility(string plugin, string host, bool supported) =>
        Assert.Equal(supported, ApiCompatibility.IsSupported(plugin, host));
}

public class PackageTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "shirabe-plugins-test-" + Guid.NewGuid().ToString("N"));

    public PackageTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static string ManifestJson(string entry = "Example.dll") => new PluginManifest
    {
        Id = "example.com.lyrics", Name = "Example", Version = "1.0.0", Api = "0.2", Entry = entry, Authors = ["me"],
    }.ToJson();

    // Writes a zip with exactly these entries, whatever their names (ZipFile.CreateFromDirectory would tidy them).
    private string Zip(params (string Name, string Text)[] entries)
    {
        var path = Path.Combine(_folder, Guid.NewGuid().ToString("N") + PluginPackage.Extension);
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, text) in entries)
        {
            using var writer = new StreamWriter(archive.CreateEntry(name).Open(), new UTF8Encoding(false));
            writer.Write(text);
        }

        return path;
    }

    private string Target() => Path.Combine(_folder, "out-" + Guid.NewGuid().ToString("N"));

    private static InvalidPackageException Refused(Action action) => Assert.Throws<InvalidPackageException>(action);

    [Fact]
    public void Pack_inspect_and_extract_round_trip()
    {
        var source = Path.Combine(_folder, "src");
        Directory.CreateDirectory(Path.Combine(source, "lib"));
        File.WriteAllText(Path.Combine(source, "plugin.json"), ManifestJson());
        File.WriteAllText(Path.Combine(source, "Example.dll"), "dll");
        File.WriteAllText(Path.Combine(source, "Example.pdb"), "symbols");
        File.WriteAllText(Path.Combine(source, "lib", "Dep.dll"), "dep");
        var package = Path.Combine(_folder, "example" + PluginPackage.Extension);

        PluginPackage.Pack(source, package);
        var info = PluginPackage.Inspect(package);
        var target = Target();
        PluginPackage.Extract(package, target);

        Assert.Equal("example.com.lyrics", info.Manifest.Id);
        Assert.Equal(3, info.FileCount); // the .pdb stayed out
        Assert.Equal(PluginPackage.Sha256(package), info.Sha256);
        Assert.Equal(64, info.Sha256.Length);
        Assert.Equal("dep", File.ReadAllText(Path.Combine(target, "lib", "Dep.dll")));
        Assert.False(File.Exists(Path.Combine(target, "Example.pdb")));
        Assert.False(File.Exists(package + ".tmp"));
    }

    [Fact]
    public void Pack_refuses_a_missing_or_wrong_manifest_or_entry()
    {
        var source = Path.Combine(_folder, "src");
        Directory.CreateDirectory(source);
        var package = Path.Combine(_folder, "x.shplugin");

        Refused(() => PluginPackage.Pack(source, package)); // no manifest
        File.WriteAllText(Path.Combine(source, "plugin.json"), ManifestJson());
        var noEntry = Refused(() => PluginPackage.Pack(source, package));
        File.WriteAllText(Path.Combine(source, "plugin.json"), "{}");

        Assert.Contains("entry:", noEntry.Problems[0]);
        Refused(() => PluginPackage.Pack(source, package)); // invalid manifest
        Assert.False(File.Exists(package));
    }

    [Theory]
    [InlineData("../evil.dll")]
    [InlineData("lib/../../evil.dll")]
    [InlineData("/etc/evil.dll")]
    [InlineData("C:/evil.dll")]
    [InlineData("lib\\evil.dll")]
    [InlineData("lib//evil.dll")]
    [InlineData("./evil.dll")]
    [InlineData("evil.dll.")]
    [InlineData("stream.dll:hidden")]
    [InlineData("con.txt")]
    [InlineData("lib/NUL.dll")]
    public void Hostile_names_are_refused_and_nothing_is_written(string name)
    {
        var package = Zip(("plugin.json", ManifestJson()), ("Example.dll", "x"), (name, "evil"));
        var target = Target();

        var ex = Refused(() => PluginPackage.Extract(package, target));

        Assert.Contains(ex.Problems, p => p.Contains(name.Replace("\\", "\\")));
        Assert.False(Directory.Exists(target));
        Assert.False(File.Exists(Path.Combine(_folder, "evil.dll")));
    }

    [Fact]
    public void Names_that_differ_only_by_case_are_refused() =>
        Assert.Contains("more than once", Refused(() => PluginPackage.Inspect(Zip(
            ("plugin.json", ManifestJson()), ("Example.dll", "x"), ("example.DLL", "y")))).Problems[0]);

    [Fact]
    public void A_package_needs_its_manifest_and_entry()
    {
        Assert.Contains("plugin.json", Refused(() => PluginPackage.Inspect(Zip(("Example.dll", "x")))).Problems[0]);
        Assert.Contains("plugin.json", Refused(() => PluginPackage.Inspect(Zip(("sub/plugin.json", ManifestJson()),
            ("Example.dll", "x")))).Problems[0]);
        Assert.Contains("entry:", Refused(() => PluginPackage.Inspect(Zip(("plugin.json", ManifestJson())))).Problems[0]);
        Assert.Contains("entry:", Refused(() => PluginPackage.Inspect(Zip(("plugin.json", ManifestJson()),
            ("sub/Example.dll", "x")))).Problems[0]);
    }

    [Fact]
    public void A_broken_manifest_is_refused_with_its_problems()
    {
        Assert.Contains("not valid", Refused(() => PluginPackage.Inspect(Zip(("plugin.json", "nope")))).Problems[0]);
        var ex = Refused(() => PluginPackage.Inspect(Zip(("plugin.json", "{\"id\":\"x\"}"), ("Example.dll", "x"))));

        Assert.True(ex.Problems.Count > 1);
    }

    [Fact]
    public void A_file_that_is_not_a_zip_is_refused()
    {
        var path = Path.Combine(_folder, "text.shplugin");
        File.WriteAllText(path, "this is not a zip");

        Assert.Contains("zip", Refused(() => PluginPackage.Inspect(path)).Problems[0]);
    }

    [Fact]
    public void Limits_stop_too_many_and_too_large_files_and_clean_up()
    {
        var package = Zip(("plugin.json", ManifestJson()), ("Example.dll", new string('x', 1000)));
        var target = Target();

        Assert.Contains("files", Refused(() => PluginPackage.Inspect(package, new PackageLimits(MaxFiles: 1))).Problems[0]);
        Assert.Contains("larger", Refused(() => PluginPackage.Inspect(package, new PackageLimits(MaxFileBytes: 500))).Problems[0]);
        Assert.Contains("together", Refused(() => PluginPackage.Extract(package, target, new PackageLimits(MaxTotalBytes: 500))).Problems[0]);
        Assert.False(Directory.Exists(target));
    }

    [Fact]
    public void A_package_that_states_a_smaller_size_cannot_write_past_the_limit()
    {
        // The central directory is edited to claim 10 bytes for a file that really holds 1000, so Inspect's check passes.
        // .NET stops reading at the stated size (and the copy loop counts anyway); either way nothing past the limit is written.
        var package = Zip(("plugin.json", ManifestJson()), ("Example.dll", new string('x', 1000)));
        var bytes = File.ReadAllBytes(package);
        PatchUncompressedSize(bytes, "Example.dll", 10);
        File.WriteAllBytes(package, bytes);
        var target = Target();

        try
        {
            PluginPackage.Extract(package, target, new PackageLimits(MaxFileBytes: 500));
        }
        catch (Exception ex) when (ex is InvalidPackageException or InvalidDataException)
        {
            Assert.False(Directory.Exists(target)); // refused: nothing is left behind
            return;
        }

        Assert.True(new FileInfo(Path.Combine(target, "Example.dll")).Length <= 500);
    }

    [Fact]
    public void Extract_never_writes_into_an_existing_folder()
    {
        var package = Zip(("plugin.json", ManifestJson()), ("Example.dll", "x"));
        var target = Target();
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "keep.txt"), "mine");

        Assert.Throws<IOException>(() => PluginPackage.Extract(package, target));
        Assert.Equal("mine", File.ReadAllText(Path.Combine(target, "keep.txt")));
    }

    // Sets the uncompressed size in the central directory record of the named entry.
    private static void PatchUncompressedSize(byte[] zip, string name, uint size)
    {
        var needle = Encoding.ASCII.GetBytes(name);
        for (var i = 0; i + 46 + needle.Length <= zip.Length; i++)
        {
            if (zip[i] != 0x50 || zip[i + 1] != 0x4B || zip[i + 2] != 0x01 || zip[i + 3] != 0x02) continue;
            if (!zip.AsSpan(i + 46, needle.Length).SequenceEqual(needle)) continue;

            BitConverter.GetBytes(size).CopyTo(zip, i + 24);
            return;
        }

        throw new InvalidOperationException("entry not found");
    }
}
