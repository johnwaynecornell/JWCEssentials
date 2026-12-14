using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace VSXml;

/// <summary>Plan on a private XML tree. Commit only if the input still matches the snapshot.</summary>
public sealed class ManifestPlan
{
    public const string ReferencePath = @"$(NewAge)\DotNet\Libs\lib\$(Configuration)\$(TargetFramework)";
    readonly string path;
    readonly byte[] original;
    readonly XDocument doc;
    readonly XElement root;
    readonly List<string> actions = [];
    public IReadOnlyList<string> Actions => actions;
    public bool Changed { get; private set; }
    XNamespace Ns => root.Name.Namespace;
    static readonly StringComparer Names = ManifestCatalog.Names;

    static XDocument Read(byte[] bytes)
    {
        using var reader = XmlReader.Create(new MemoryStream(bytes), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
        var doc = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        if (doc.Root?.Name.LocalName != "Project") throw new InvalidDataException("Expected an MSBuild Project");
        return doc;
    }

    public static string? Framework(string path)
    {
        var project = Read(File.ReadAllBytes(path)).Root!;
        var targets = project.Descendants().Where(x => x.Name.LocalName is "TargetFramework" or "TargetFrameworks").ToArray();
        return targets.Length == 1 && Simple(targets[0], project) && targets[0].Value.IndexOfAny([';', '$']) < 0
            ? targets[0].Value.Trim() : null;
    }

    static bool Simple(XElement x, XElement root) =>
        x.Parent?.Parent == root && !x.AncestorsAndSelf().Any(a => a.Attribute("Condition") != null);

    static string Assembly(XElement project, string file)
    {
        var names = project.Descendants(project.Name.Namespace + "AssemblyName").ToArray();
        if (names.Length == 0) return Path.GetFileNameWithoutExtension(file);
        if (names.Length != 1 || !Simple(names[0], project))
            throw new InvalidDataException($"Uncertain AssemblyName in {file}");
        return Offering.Literal(names[0].Value.Trim());
    }

    string ExistingId(XElement x)
    {
        var include = (string?)x.Attribute("Include");
        if (include == null)
        {
            var spec = (string?)x.Attribute("Update") ?? (string?)x.Attribute("Remove") ?? "";
            return x.Name.LocalName == "PackageReference" ? spec : Requirement.AssemblyId(spec);
        }
        if (include.IndexOfAny([';', '*', '?']) >= 0)
            throw new InvalidDataException($"Review compound reference manually: {include}");
        if (x.Name.LocalName != "ProjectReference") return Requirement.Identity(x);
        var file = Path.GetFullPath(include.Replace('\\','/'), Path.GetDirectoryName(path)!);
        return File.Exists(file) ? Assembly(Read(File.ReadAllBytes(file)).Root!, file)
            : Path.GetFileNameWithoutExtension(file);
    }

    static bool IsProvider(string file, string project)
    {
        var source = File.ResolveLinkTarget(file, true)?.FullName ?? file;
        return Offering.IsFile(source) && Names.Equals(source[..^Offering.Suffix.Length] + ".csproj", project);
    }

    public ManifestPlan(string project, Composition composition, bool update = false)
    {
        path = Path.GetFullPath(project);
        if (!path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) || new FileInfo(path).LinkTarget != null)
            throw new InvalidDataException("Choose a regular .csproj file.");
        original = File.ReadAllBytes(path);
        doc = Read(original);
        root = doc.Root!;
        if (doc.Declaration?.Encoding is string encoding && !Names.Equals(encoding,"utf-8") ||
            original.AsSpan().StartsWith(Encoding.Unicode.Preamble) ||
            original.AsSpan().StartsWith(Encoding.BigEndianUnicode.Preamble))
            throw new InvalidDataException("Only UTF-8 project edits are supported.");
        var owner = Assembly(root, path);
        if (composition.Providers.Any(m => IsProvider(m.File, path)))
            throw new InvalidDataException("Cannot apply an offering to its own provider.");
        var existing = root.Descendants().Where(x => x.Parent?.Name == Ns + "ItemGroup" &&
            x.Name.LocalName is "Reference" or "ProjectReference" or "PackageReference")
            .Select(x => (Node: x, Id: ExistingId(x))).ToArray();

        var additions = new XElement(Ns + "ItemGroup");
        bool needsPath = false;
        foreach (var item in composition.Items)
        {
            if (!item.Package && Names.Equals(owner, item.Id))
                throw new InvalidDataException($"Self-reference to {owner} via {item.Origin}");
            var matches = existing.Where(e => (e.Node.Name.LocalName == "PackageReference") == item.Package &&
                Names.Equals(e.Id, item.Id)).Select(e => e.Node).ToArray();
            var old = matches.FirstOrDefault();
            if (old != null)
            {
                if (matches.Length > 1 || !Simple(old, root) || old.Attribute("Include") == null ||
                    old.Descendants().Any(m => m.Attribute("Condition") != null))
                    throw new InvalidDataException($"Conditional, modified or multiple declarations for {item.Key}. Review manually.");
                if (old.Name.LocalName == "ProjectReference")
                {
                    if (old.Attributes().Any(a => a.Name != "Include") || old.HasElements)
                        throw new InvalidDataException($"Review ProjectReference metadata for {item.Id}");
                    actions.Add($"keep ProjectReference {old.Attribute("Include")!.Value} for {item.Id}");
                    continue;
                }
            }
            needsPath |= item.UsesPath;
            if (old == null)
            {
                var copy = new XElement(item.Element);
                foreach (var m in copy.DescendantsAndSelf()) m.Name = Ns + m.Name.LocalName;
                additions.Add("\n    ", copy);
                Change($"add {item.Element}");
            }
            else if (Requirement.Signature(old) == Requirement.Signature(item.Element))
                actions.Add($"keep {item.Key}");
            else if (update && TryUpdate(old, item))
                Change($"update {item.Key} to {item.Element}");
            else throw new InvalidDataException($"Conflict for {item.Key}: {old} vs {item.Element} ({item.Origin})");
        }
        if (needsPath) EnsurePath();
        if (additions.HasElements)
        {
            additions.Add("\n  ");
            AppendGroup(additions);
        }
    }

    void AppendGroup(XElement group)
    {
        if (root.LastNode is XText t && string.IsNullOrWhiteSpace(t.Value)) t.AddBeforeSelf("\n  ", group);
        else root.Add("\n  ", group, "\n");
    }

    // Change only one scalar, never drop user metadata or convert reference mechanisms.
    static bool TryUpdate(XElement old, Requirement item)
    {
        string key = item.Package ? "Version" : "HintPath";
        static XObject? Field(XElement x, string name) =>
            (XObject?)x.Attribute(name) ?? x.Element(x.Name.Namespace + name);
        static string? Value(XObject? field) => field is XAttribute a ? a.Value : (field as XElement)?.Value;
        static void Set(XObject field, string value)
        {
            if (field is XAttribute a) a.Value = value;
            else ((XElement)field).Value = value;
        }
        if (!item.Package && Field(old, key) == null && Field(item.Element, key) == null) key = "Include";
        var field = Field(old, key);
        var value = Value(Field(item.Element, key));
        if (field == null || value == null || field is XElement e && e.Nodes().Any(n => n is not XText)) return false;
        if (key == "Include" && (!value.EndsWith(".dll") || !Value(field)!.EndsWith(".dll"))) return false;
        var trial = new XElement(old);
        Set(Field(trial, key)!, value);
        if (Requirement.Signature(trial) != Requirement.Signature(item.Element)) return false;
        Set(field, value);
        return true;
    }

    void Change(string message)
    {
        Changed = true;
        actions.Add(message);
    }

    void EnsurePath()
    {
        var paths = root.Descendants().Where(x => Names.Equals(x.Name.LocalName, "MyReferencePath")).ToArray();
        if (paths.Length == 0)
        {
            var group = new XElement(Ns + "PropertyGroup", "\n    ", new XElement(Ns + "MyReferencePath", ReferencePath), "\n  ");
            var firstUse = root.Elements().FirstOrDefault(x => x.ToString().Contains("$(MyReferencePath)", StringComparison.OrdinalIgnoreCase));
            if (firstUse == null) AppendGroup(group);
            else firstUse.AddBeforeSelf(group, "\n  ");
            Change($"add MyReferencePath = {ReferencePath}");
        }
        else if (paths.Length != 1 || !Simple(paths[0], root) || paths[0].Value.Replace('/','\\').TrimEnd('\\') != ReferencePath)
            throw new InvalidDataException("Custom or conditional MyReferencePath. Review manually before applying.");
    }

    public string? Commit()
    {
        if (!Changed) return null;
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var backup = path + "." + DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fffffff") + ".bak";
        try
        {
            var settings = new XmlWriterSettings
            {
                Encoding = new UTF8Encoding(original.AsSpan().StartsWith(Encoding.UTF8.Preamble)),
                OmitXmlDeclaration = doc.Declaration == null,
                NewLineChars = Encoding.UTF8.GetString(original).Contains("\r\n") ? "\r\n" : "\n"
            };
            using (var writer = XmlWriter.Create(temp, settings)) doc.Save(writer);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temp, File.GetUnixFileMode(path));
            if (!File.ReadAllBytes(path).SequenceEqual(original)) throw new IOException("Project changed since planning.");
            File.Replace(temp, path, backup);
            return backup;
        }
        finally { File.Delete(temp); }
    }
}
