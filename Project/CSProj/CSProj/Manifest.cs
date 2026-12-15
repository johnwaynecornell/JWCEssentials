using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace VSXml;

public sealed record Offering(string File, string? Repo, string Name, string Description,
    string[] Includes, IReadOnlyList<Requirement> Items)
{
    public const string Suffix = ".cs_proj.json";

    public NativeDeclaration Native { get; init; } = new([], []);

    // Only a direct assembly matching the companion filename identifies this offering.
    public string? Assembly => !IsFile(File) ? null : Items.FirstOrDefault(i => !i.Package &&
        ManifestCatalog.Names.Equals(i.Id, Path.GetFileName(File)[..^Suffix.Length]))?.Id;

    private sealed class Data
    {
        public JsonElement Native { get; init; }
        public required string Name { get; init; }
        public string Description { get; init; } = "";
        public string[] Include { get; init; } = [];
        public string[] MyReferences { get; init; } = [];
        public string[] References { get; init; } = [];
        public string[] PackageReferences { get; init; } = [];
    }

    internal static string Literal(string value)
    {
        if (value == null || !Regex.IsMatch(value, @"\A[\w+][\w.+-]*\z"))
            throw new InvalidDataException($"Expected a literal name, got '{value}'.");
        return value;
    }

    public static Offering Read(string file, string? repo = null)
    {
        try
        {
            var data = JsonSerializer.Deserialize<Data>(System.IO.File.ReadAllText(file), new JsonSerializerOptions
            {
                AllowDuplicateProperties = false,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
                RespectNullableAnnotations = true
            }) ?? throw new InvalidDataException("Empty manifest");
            Literal(data.Name);
            foreach (var include in data.Include)
            {
                if (string.IsNullOrWhiteSpace(include)) throw new InvalidDataException("Empty include");
                if (!IsFile(include)) Literal(include);
                else if (Path.IsPathRooted(include) || include.Contains(':') || include.Contains('\\'))
                    throw new InvalidDataException($"Use relative paths with / for {include}");
            }
            var items = data.MyReferences.Select(id => new XElement("Reference",
                    new XAttribute("Include", $@"$(MyReferencePath)\{Literal(id)}.dll")))
                .Concat(data.References.Select(s => Requirement.Parse(s, "Reference")))
                .Concat(data.PackageReferences.Select(s => Requirement.Parse(s, "PackageReference")))
                .Select(x => new Requirement(x, file)).ToArray();
            return new(Path.GetFullPath(file), repo, data.Name, data.Description, data.Include, items)
                { Native = NativeDeclaration.Parse(data.Native) };
        }
        catch (Exception e) when (e is JsonException or XmlException or InvalidDataException or ArgumentException)
        {
            throw new InvalidDataException($"{file}: {e.Message}", e);
        }
    }

    internal static bool IsFile(string name) => name.EndsWith(Suffix, StringComparison.OrdinalIgnoreCase);
}

public sealed record Requirement(XElement Element, string Origin)
{
    public bool Package => Element.Name.LocalName == "PackageReference";
    public string Id => Identity(Element);
    public string Key => (Package ? "package " : "assembly ") + Id;
    public bool UsesPath => Element.ToString().Contains("$(MyReferencePath)", StringComparison.OrdinalIgnoreCase);

    internal static string AssemblyId(string include)
    {
        string name = include.Split(',')[0].Replace('\\','/').Split('/').Last().Trim();
        return name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }

    internal static string Identity(XElement x)
    {
        var value = (string?)x.Attribute("Include") ?? "";
        return x.Name.LocalName == "PackageReference" ? value : AssemblyId(value);
    }

    internal static XElement Parse(string? xml, string kind)
    {
        if (string.IsNullOrWhiteSpace(xml)) throw new InvalidDataException($"Empty {kind}");
        using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
        var x = XDocument.Load(reader).Root!;
        string[] metadata = kind == "Reference"
            ? ["HintPath","Aliases","Private","SpecificVersion","EmbedInteropTypes"]
            : ["Version","PrivateAssets","IncludeAssets","ExcludeAssets","GeneratePathProperty","NoWarn"];
        bool Valid(XName key) => key.Namespace == XNamespace.None && metadata.Contains(key.LocalName);
        if (x.Name != kind || x.Attributes().Any(a => a.Name != "Include" && !Valid(a.Name)) ||
            x.Nodes().Any(n => n is not XElement m || !Valid(m.Name) || m.HasAttributes || m.HasElements) ||
            x.Elements().Any(m => x.Attribute(m.Name) != null || x.Elements(m.Name).Count() > 1) ||
            x.Attributes().Select(a => a.Value).Concat(x.Elements().Select(e => e.Value))
                .Any(v => v.Replace("$(MyReferencePath)", "").Contains("$(") || v.Contains("@(") || v.Contains("%(")))
            throw new InvalidDataException($"Unsupported {kind} declaration: {xml}");
        var include = (string?)x.Attribute("Include") ?? "";
        if (string.IsNullOrWhiteSpace(include) || include.IndexOfAny([';','*','?','%','@']) >= 0 || include.Contains("$(") && !include.StartsWith("$(MyReferencePath)"))
            throw new InvalidDataException($"Expected a single literal reference: {include}");
        Offering.Literal(Identity(x));
        return x;
    }

    // Compare metadata independently of XML ordering and attribute/child spelling.
    internal static string Signature(XElement x)
    {
        string include = (string?)x.Attribute("Include") ?? "";
        var metadata = x.Attributes().Where(a => a.Name != "Include").Select(a => (a.Name.LocalName, a.Value))
            .Concat(x.Elements().Select(m => (m.Name.LocalName, m.Value))).ToList();
        if (x.Name.LocalName == "Reference")
        {
            var hint = metadata.FirstOrDefault(m => m.LocalName == "HintPath");
            if (hint.Value != null && include == AssemblyId(include) &&
                AssemblyId(hint.Value).Equals(include, StringComparison.OrdinalIgnoreCase))
            {
                include = hint.Value;
                metadata.Remove(hint);
            }
            include = include.Replace('\\','/');
        }
        // Literal paths may differ only by case on a case-sensitive filesystem.
        if (!include.Contains('/') || OperatingSystem.IsWindows()) include = include.ToUpperInvariant();
        return JsonSerializer.Serialize(new { include,
            metadata = metadata.OrderBy(m => m.LocalName, StringComparer.Ordinal)
                .Select(m => new { m.LocalName, m.Value }) });
    }
}
