using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;

namespace VSXml;

public sealed record ObservedFile(string Path, string Kind, string? Assembly = null);
public sealed record DependencyAsset(string Library, string Group, string Path, string? Rid, string? AssetType);

public sealed record DependencyInfo(string File, string Target, string? Framework,
    string[] Packages, DependencyAsset[] Assets)
{
    internal static DependencyInfo Read(string path)
    {
        using var stream = System.IO.File.OpenRead(path);
        using var doc = JsonDocument.Parse(stream);
        var root = doc.RootElement;
        var target = root.GetProperty("runtimeTarget").GetProperty("name").GetString()
            ?? throw new InvalidDataException($"Missing runtime target in {path}");
        var libraries = root.GetProperty("libraries");
        var packages = new List<string>();
        var assets = new List<DependencyAsset>();
        foreach (var library in root.GetProperty("targets").GetProperty(target).EnumerateObject())
        {
            if (libraries.TryGetProperty(library.Name, out var info) &&
                info.GetProperty("type").GetString() == "package") packages.Add(library.Name);
            foreach (var group in library.Value.EnumerateObject())
            {
                if (group.Name is not ("runtime" or "native" or "runtimeTargets" or "resources")) continue;
                foreach (var asset in group.Value.EnumerateObject())
                {
                    string? Field(string key) => asset.Value.TryGetProperty(key, out var field) ? field.GetString() : null;
                    assets.Add(new(library.Name, group.Name, asset.Name, Field("rid"), Field("assetType")));
                }
            }
        }
        const string prefix = ".NETCoreApp,Version=v";
        string? framework = target.StartsWith(prefix, StringComparison.Ordinal)
            ? "net" + target[prefix.Length..].Split('/')[0] : null;
        return new(Path.GetFileName(path), target, framework, packages.ToArray(), assets.ToArray());
    }
}

public sealed record ApplicationInspection(string DirectoryPath, ObservedFile[] Files, DependencyInfo? Dependencies,
    string[] Warnings)
{
    static IEnumerable<FileSystemInfo> Walk(string root)
    {
        // Copy-local outputs can be links to staged assemblies. Follow file
        // links for metadata, but never descend through a directory link.
        var pending = new Stack<DirectoryInfo>();
        pending.Push(new DirectoryInfo(root));
        while (pending.TryPop(out var folder))
        {
            foreach (var entry in folder.EnumerateFileSystemInfos())
            {
                if (entry is DirectoryInfo child)
                {
                    if (!child.Attributes.HasFlag(FileAttributes.ReparsePoint)) pending.Push(child);
                    continue;
                }
                yield return entry;
            }
        }
    }

    static string Relative(string root, FileSystemInfo file) =>
        Path.GetRelativePath(root, file.FullName).Replace(Path.DirectorySeparatorChar, '/');

    public static string[] ListPaths(string directory)
    {
        var root = Path.GetFullPath(directory);
        return Walk(root).Select(file => Relative(root, file)).Order(StringComparer.Ordinal).ToArray();
    }

    public static ApplicationInspection Scan(string directory, string? deps = null)
    {
        var root = Path.GetFullPath(directory);
        var files = new List<ObservedFile>();
        var warnings = new List<string>();
        foreach (var entry in Walk(root))
        {
            var relative = Relative(root, entry);
            if (entry.LinkTarget != null && entry.ResolveLinkTarget(true)?.Exists != true)
            {
                warnings.Add($"Broken file link: {relative}");
                files.Add(new(relative, "brokenLink"));
                continue;
            }
            try { files.Add(Identify(entry.FullName, relative)); }
            catch (BadImageFormatException)
            {
                warnings.Add($"Invalid PE image: {relative}");
                files.Add(new(relative, "invalid"));
            }
        }
        files.Sort((x, y) => StringComparer.Ordinal.Compare(x.Path, y.Path));

        var candidates = files.Select(f => f.Path).Where(f => !f.Contains('/') &&
            f.EndsWith(".deps.json", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (deps != null && !candidates.Contains(deps))
            throw new ArgumentException($"Select a top-level .deps.json filename in {root}.");
        if (deps == null && candidates.Length > 1)
            throw new InvalidDataException($"Choose --deps FILE from {string.Join(", ", candidates)}. All observed files remain in scope.");
        deps ??= candidates.SingleOrDefault();
        if (deps == null) warnings.Add("No .deps.json found. Reporting filesystem observations only.");
        return new(root, files.ToArray(), deps == null ? null : DependencyInfo.Read(Path.Combine(root, deps)), warnings.ToArray());
    }

    static ObservedFile Identify(string path, string relative)
    {
        using var stream = File.OpenRead(path);
        Span<byte> header = stackalloc byte[4];
        var length = stream.ReadAtLeast(header, 4, throwOnEndOfStream: false);
        if (header[..length].SequenceEqual("\u007fELF"u8)) return new(relative, "elf");
        if (!header[..length].StartsWith("MZ"u8)) return new(relative, "other");
        stream.Position = 0;
        using var pe = new PEReader(stream);
        if (!pe.HasMetadata) return new(relative, "nativePE");
        var metadata = pe.GetMetadataReader();
        if (!metadata.IsAssembly) return new(relative, "module");
        var definition = metadata.GetAssemblyDefinition();
        var name = metadata.GetString(definition.Name);
        return new(relative, !definition.Culture.IsNil && name.EndsWith(".resources", StringComparison.OrdinalIgnoreCase)
            ? "satellite" : "managed", name);
    }

    public Offering[] Match(ManifestCatalog catalog, string? repo = null)
    {
        var index = catalog.Entries.Where(m => m.Assembly != null &&
            (repo == null || ManifestCatalog.Names.Equals(repo, m.Repo)))
            .ToLookup(m => m.Assembly!, ManifestCatalog.Names);
        var matches = new List<Offering>();
        foreach (var name in Files.Where(f => f.Kind == "managed").Select(f => f.Assembly!).Distinct(ManifestCatalog.Names))
        {
            var candidates = index[name].ToArray();
            if (candidates.Length > 1)
                throw new InvalidDataException($"Ambiguous owners of {name}: {string.Join(", ", candidates.Select(m => m.File))}");
            if (candidates.Length == 1) matches.Add(candidates[0]);
        }
        return matches.ToArray();
    }
}
