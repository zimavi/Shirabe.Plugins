using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Shirabe.Plugins.Packaging;

/// <summary>What is allowed in a package. A package comes from anywhere, so every limit is checked while unpacking.</summary>
/// <param name="MaxFiles">Most files in a package.</param>
/// <param name="MaxTotalBytes">Most bytes of all files together, once unpacked.</param>
/// <param name="MaxFileBytes">Most bytes of one file, once unpacked.</param>
public sealed record PackageLimits(int MaxFiles = 2000, long MaxTotalBytes = 250L * 1024 * 1024,
    long MaxFileBytes = 100L * 1024 * 1024)
{
    /// <summary>The manifest is a few lines; this much is already far too much.</summary>
    public const int MaxManifestBytes = 64 * 1024;

    /// <summary>The limits Shirabe uses.</summary>
    public static PackageLimits Default { get; } = new();
}

/// <summary>What a package holds, checked.</summary>
/// <param name="Manifest">The plugin's manifest; it follows the rules of <see cref="PluginManifest.Validate"/>.</param>
/// <param name="Sha256">The SHA-256 of the package file as lower-case hexadecimal, for the user to compare.</param>
/// <param name="FileCount">How many files the package holds.</param>
/// <param name="TotalBytes">Their size once unpacked, as the package states it.</param>
public sealed record PackageInfo(PluginManifest Manifest, string Sha256, int FileCount, long TotalBytes);

/// <summary>The package cannot be used. <see cref="Problems"/> says why, one sentence each.</summary>
public sealed class InvalidPackageException(IReadOnlyList<string> problems)
    : Exception("The plugin package is not valid: " + problems[0])
{
    /// <summary>Everything that is wrong, as sentences for the user.</summary>
    public IReadOnlyList<string> Problems { get; } = problems;
}

/// <summary>
/// A <c>.shplugin</c> file: a zip with <c>plugin.json</c> and the plugin's files in its top folder. These calls do file work
/// and take a moment on a large package; call them off the interface thread.
/// </summary>
public static class PluginPackage
{
    /// <summary>The file extension of a package, with the dot.</summary>
    public const string Extension = ".shplugin";

    /// <summary>The manifest's name, in the package's top folder.</summary>
    public const string ManifestFileName = "plugin.json";

    /// <summary>
    /// Opens a package and checks it without unpacking: the file names, the limits, the manifest, and that the assembly the
    /// manifest names is there. Nothing is written.
    /// </summary>
    /// <exception cref="InvalidPackageException">The package breaks a rule.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public static PackageInfo Inspect(string packagePath, PackageLimits? limits = null)
    {
        using var archive = Open(packagePath);
        return Check(archive, packagePath, limits ?? PackageLimits.Default);
    }

    /// <summary>
    /// Checks the package as <see cref="Inspect"/> does, then unpacks it into <paramref name="targetFolder"/>, which must not
    /// exist yet (use a fresh temporary folder, and move it where it belongs once everything passed). Sizes are counted as the
    /// files are written, not taken from the package. On any failure the folder is removed again.
    /// </summary>
    /// <exception cref="InvalidPackageException">The package breaks a rule.</exception>
    /// <exception cref="IOException">The package cannot be read, or the folder already exists or cannot be written.</exception>
    public static PackageInfo Extract(string packagePath, string targetFolder, PackageLimits? limits = null)
    {
        limits ??= PackageLimits.Default;
        if (Directory.Exists(targetFolder) || File.Exists(targetFolder))
            throw new IOException($"\"{targetFolder}\" already exists.");

        using var archive = Open(packagePath);
        var info = Check(archive, packagePath, limits);

        var root = Path.GetFullPath(targetFolder) + Path.DirectorySeparatorChar;
        try
        {
            Directory.CreateDirectory(targetFolder);
            long total = 0;
            foreach (var entry in archive.Entries.Where(e => !IsFolder(e)))
            {
                var path = Path.GetFullPath(Path.Combine(root, entry.FullName));
                if (!path.StartsWith(root, StringComparison.Ordinal)) // checked once more, in the file system's terms
                    throw new InvalidPackageException([$"\"{entry.FullName}\" would be written outside the plugin's folder."]);

                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using var input = entry.Open();
                using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                var written = CopyLimited(input, output, limits.MaxFileBytes);
                if (written < 0)
                    throw new InvalidPackageException([$"\"{entry.FullName}\" is larger than {limits.MaxFileBytes} bytes."]);

                total += written;
                if (total > limits.MaxTotalBytes)
                    throw new InvalidPackageException([$"The files are larger than {limits.MaxTotalBytes} bytes together."]);
            }
        }
        catch
        {
            try
            {
                Directory.Delete(targetFolder, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The folder is temporary; the caller's cleanup of temporary folders gets it later.
            }

            throw;
        }

        return info;
    }

    /// <summary>
    /// Makes a package from a folder that holds <c>plugin.json</c> and the plugin's files (what a build of the plugin puts in
    /// its output folder). Left out: files ending in <c>.shplugin</c> or <c>.pdb</c>, and the shared contract
    /// (<c>Shirabe.Plugins.Abstractions.dll</c> and its XML file, in the top folder): Shirabe supplies that assembly, and a second
    /// copy would make the plugin's types differ from Shirabe's. The manifest must be valid and name an assembly that is in the folder.
    /// </summary>
    /// <exception cref="InvalidPackageException">The manifest is missing or invalid, or the assembly is not there.</exception>
    public static void Pack(string sourceFolder, string packagePath)
    {
        var manifestPath = Path.Combine(sourceFolder, ManifestFileName);
        var problems = new List<string>();
        if (!File.Exists(manifestPath))
            throw new InvalidPackageException([$"\"{ManifestFileName}\" is missing from the folder."]);

        if (!PluginManifest.TryParse(File.ReadAllText(manifestPath, Encoding.UTF8), out var manifest, out var error))
            throw new InvalidPackageException([error]);

        problems.AddRange(manifest.Validate());
        if (problems.Count == 0 && !File.Exists(Path.Combine(sourceFolder, manifest.Entry)))
            problems.Add($"entry: \"{manifest.Entry}\" is not in the folder.");
        if (problems.Count > 0) throw new InvalidPackageException(problems);

        // Listed before the package is started: it is often written into the folder it is made from.
        var files = Directory.EnumerateFiles(sourceFolder, "*", SearchOption.AllDirectories)
            .Where(f => !f.EndsWith(Extension, StringComparison.OrdinalIgnoreCase) &&
                        !f.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase) && !IsShared(sourceFolder, f))
            .Order(StringComparer.Ordinal)
            .ToList();

        var temporary = packagePath + ".tmp";
        try
        {
            using (var archive = ZipFile.Open(temporary, ZipArchiveMode.Create))
            {
                foreach (var file in files)
                    archive.CreateEntryFromFile(file, Path.GetRelativePath(sourceFolder, file).Replace('\\', '/'),
                        CompressionLevel.Optimal);
            }

            File.Move(temporary, packagePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    /// <summary>The SHA-256 of a file as lower-case hexadecimal.</summary>
    public static string Sha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    private static bool IsShared(string sourceFolder, string file) =>
        Path.GetDirectoryName(Path.GetFullPath(file)) == Path.TrimEndingDirectorySeparator(Path.GetFullPath(sourceFolder)) &&
        Path.GetFileNameWithoutExtension(file).Equals("Shirabe.Plugins.Abstractions", StringComparison.OrdinalIgnoreCase);

    private static ZipArchive Open(string packagePath)
    {
        try
        {
            return ZipFile.OpenRead(packagePath);
        }
        catch (InvalidDataException)
        {
            throw new InvalidPackageException(["The file is not a zip archive."]);
        }
    }

    private static PackageInfo Check(ZipArchive archive, string packagePath, PackageLimits limits)
    {
        var problems = new List<string>();
        var files = archive.Entries.Where(e => !IsFolder(e)).ToList();

        if (files.Count > limits.MaxFiles)
            problems.Add($"The package has {files.Count} files; at most {limits.MaxFiles} are allowed.");
        if (files.Sum(e => e.Length) > limits.MaxTotalBytes)
            problems.Add($"The files are larger than {limits.MaxTotalBytes} bytes together.");
        foreach (var big in files.Where(e => e.Length > limits.MaxFileBytes))
            problems.Add($"\"{big.FullName}\" is larger than {limits.MaxFileBytes} bytes.");

        foreach (var entry in archive.Entries)
            if (NameProblem(entry.FullName) is { } problem)
                problems.Add($"\"{entry.FullName}\": {problem}");
        foreach (var same in files.GroupBy(e => e.FullName, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            problems.Add($"\"{same.Key}\" appears more than once (names are compared without case).");

        // Reading the manifest is safe only after the names and sizes have passed.
        PluginManifest? manifest = null;
        var manifestEntry = files.FirstOrDefault(e => e.FullName == ManifestFileName);
        if (manifestEntry is null)
            problems.Add($"\"{ManifestFileName}\" is missing from the package's top folder.");
        else if (manifestEntry.Length > PackageLimits.MaxManifestBytes)
            problems.Add($"\"{ManifestFileName}\" is larger than {PackageLimits.MaxManifestBytes} bytes.");
        else if (problems.Count == 0)
        {
            using var reader = new StreamReader(manifestEntry.Open(), Encoding.UTF8);
            if (!PluginManifest.TryParse(reader.ReadToEnd(), out manifest, out var error)) problems.Add(error);
            else
            {
                problems.AddRange(manifest.Validate());
                if (problems.Count == 0 && files.All(e => e.FullName != manifest.Entry))
                    problems.Add($"entry: \"{manifest.Entry}\" is not in the package.");
            }
        }

        if (problems.Count > 0 || manifest is null) throw new InvalidPackageException(problems);

        return new PackageInfo(manifest, Sha256(packagePath), files.Count, files.Sum(e => e.Length));
    }

    private static bool IsFolder(ZipArchiveEntry entry) => entry.FullName.EndsWith('/');

    // Names are the part of a hostile package that reaches the disk: refuse everything that is not plain relative.
    private static string? NameProblem(string name)
    {
        if (name.Length == 0) return "the name is empty.";
        if (name.Contains('\\')) return "it uses \\ in the name; zip names use /.";
        if (name.StartsWith('/')) return "the name is an absolute path.";
        if (name.Any(c => c < ' ' || c == ':' || c == '*' || c == '?' || c == '"' || c == '<' || c == '>' || c == '|'))
            return "the name has a character that is not allowed.";

        foreach (var part in name.TrimEnd('/').Split('/'))
        {
            if (part.Length == 0) return "the name has an empty part.";
            if (part is "." or "..") return "the name goes up or stays in place (. or ..).";
            if (part.EndsWith('.') || part.EndsWith(' ')) return "a part of the name ends with a dot or a space.";
            if (PluginManifest.ReservedNames.Contains(part.Split('.')[0].ToLowerInvariant()))
                return "a part of the name is a device name that Windows reserves.";
        }

        return null;
    }

    /// <returns>The bytes copied, or -1 when the input has more than <paramref name="limit"/> bytes.</returns>
    private static long CopyLimited(Stream input, Stream output, long limit)
    {
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            total += read;
            if (total > limit) return -1;

            output.Write(buffer, 0, read);
        }

        return total;
    }
}
