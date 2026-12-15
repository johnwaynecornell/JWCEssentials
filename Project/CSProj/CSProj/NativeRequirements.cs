using System.Text.Json;
using System.Text.RegularExpressions;

namespace VSXml;

public sealed record NativeArtifact(string Platform, string Surface, string Path, bool Optional)
{
    internal (string, string, string) Key =>
        (Platform, Surface, Platform == "Windows" ? Path.ToUpperInvariant() : Path);

    internal static string Segment(string value)
    {
        if (!Regex.IsMatch(value, @"\A[\w+.-][\w+. -]*\z") || value.EndsWith('.') || value.EndsWith(' ') ||
            Regex.IsMatch(value, @"^(CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³]) *(\.|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            throw new InvalidDataException($"Invalid native path component '{value}'. Use relative paths with /.");
        return value;
    }
}

public sealed record NativeDeclaration(string[] Platforms, NativeArtifact[] Artifacts)
{
    public string Status(string platform) => Platforms.Length == 0 ? "undeclared" :
        !Platforms.Contains(platform) ? "unknownPlatform" :
        Artifacts.Any(a => a.Platform == platform) ? "declared" : "empty";

    internal static NativeDeclaration Parse(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Undefined) return new([], []);
        if (element.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Expected native object.");
        var platforms = new List<string>();
        var artifacts = new List<NativeArtifact>();
        foreach (var property in element.EnumerateObject())
        {
            var (platform, surfaces) = (property.Name, property.Value);
            if (platform is not ("Linux" or "Windows") || surfaces.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"Expected Linux or Windows object in native, got {platform}.");
            platforms.Add(platform);
            foreach (var surface in surfaces.EnumerateObject())
            {
                var (key, paths) = (surface.Name, surface.Value);
                if (key is not ("lib" or "bin" or "optionalLib" or "optionalBin") || paths.ValueKind != JsonValueKind.Array)
                    throw new InvalidDataException($"Invalid native surface or array: {platform}/{key}");
                foreach (var path in paths.EnumerateArray())
                {
                    if (path.ValueKind != JsonValueKind.String)
                        throw new InvalidDataException($"Expected string in native {platform}/{key}.");
                    var value = path.GetString()!;
                    foreach (var segment in value.Split('/')) NativeArtifact.Segment(segment);
                    artifacts.Add(new(platform, key is "lib" or "optionalLib" ? "lib" : "bin",
                        value, key.StartsWith("optional", StringComparison.Ordinal)));
                }
            }
        }
        return new(platforms.ToArray(), artifacts.ToArray());
    }
}

public sealed record NativeOrigin(string Name, string File, bool Optional);
public sealed record NativeRequirement(NativeArtifact Artifact, NativeOrigin[] Origins)
{
    internal static NativeRequirement[] Merge(IReadOnlyList<Offering> providers) =>
        providers.SelectMany(m => m.Native.Artifacts.Select(a => (Provider: m, Artifact: a)))
            .GroupBy(x => x.Artifact.Key)
            .Select(g => new NativeRequirement(g.First().Artifact with { Optional = g.All(x => x.Artifact.Optional) },
                g.Select(x => new NativeOrigin(x.Provider.Name, x.Provider.File, x.Artifact.Optional)).Distinct().ToArray()))
            .ToArray();
}

public sealed record NativeLane
{
    public string Platform { get; }
    public string Lane { get; }
    public string Configuration { get; }
    public string Workspace { get; }

    public NativeLane(string workspace, string config, string lane)
    {
        Workspace = Path.GetFullPath(workspace);
        Configuration = NativeArtifact.Segment(config);
        var parts = lane.Replace('\\','/').Split('/');
        if (parts.Length == 4 && parts[0] == config) parts = parts[1..];
        if (parts.Length != 3 || parts[0] is not ("Linux" or "Windows"))
            throw new ArgumentException("Use --lane PLATFORM/ARCH/TOOLCHAIN, e.g. Windows/AMD64/msvc.");
        Platform = parts[0];
        Lane = string.Join('/', parts.Select(NativeArtifact.Segment));
    }

    public (string Path, string Status) Check(NativeArtifact artifact)
    {
        if (artifact.Platform != Platform || artifact.Surface is not ("lib" or "bin"))
            throw new ArgumentException("Native platform or surface does not match lane.");
        var root = Path.Combine(Workspace, artifact.Surface, Configuration, Lane);
        var path = root;
        foreach (var part in artifact.Path.Split('/'))
        {
            if (path != root && Directory.Exists(path) &&
                File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException($"Refusing to traverse linked native subdirectory {path}");
            var segment = NativeArtifact.Segment(part);
            // A collected Windows lane may live on a case-sensitive host.
            if (Directory.Exists(path) && (Platform == "Windows") != OperatingSystem.IsWindows())
            {
                var entries = Directory.EnumerateFileSystemEntries(path);
                if (Platform == "Linux" && !entries.Any(f => Path.GetFileName(f) == segment))
                    return (Path.Combine(root, artifact.Path), "missing");
                var matches = entries.Where(f => ManifestCatalog.Names.Equals(Path.GetFileName(f), segment)).ToArray();
                if (matches.Length > 1) throw new InvalidDataException($"Ambiguous Windows path {path}/{segment}");
                if (matches.Length == 1) segment = Path.GetFileName(matches[0]);
            }
            path = Path.Combine(path, segment);
        }
        return (path, !Directory.Exists(root) ? "unavailable" :
            File.Exists(path) && (new FileInfo(path).LinkTarget == null || File.ResolveLinkTarget(path, true)?.Exists == true)
                ? "found" : "missing");
    }
}
