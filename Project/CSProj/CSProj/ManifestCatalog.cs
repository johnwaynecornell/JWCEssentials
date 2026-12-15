namespace VSXml;

public sealed record Composition(IReadOnlyList<Offering> Providers, IReadOnlyList<Requirement> Items)
{
    public IReadOnlyList<NativeRequirement> NativeRequirements { get; } = NativeRequirement.Merge(Providers);
}

public sealed class ManifestCatalog
{
    internal static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
    static readonly StringComparer Paths = OperatingSystem.IsWindows() ? Names : StringComparer.Ordinal;
    readonly Dictionary<string, Offering> files = new(Paths);
    public IEnumerable<Offering> Entries => files.Values.OrderBy(m => m.Name, Names);

    public void Add(string file, string? repo = null)
    {
        var entry = Offering.Read(file, repo);
        files.TryAdd(entry.File, entry);
    }

    public static ManifestCatalog DirectoryCatalog(string dir)
    {
        var catalog = new ManifestCatalog();
        foreach (var file in Directory.EnumerateFiles(dir).Where(Offering.IsFile))
        {
            if (new FileInfo(file).LinkTarget != null && File.ResolveLinkTarget(file, true)?.Exists != true)
                continue;
            catalog.Add(file);
        }
        return catalog;
    }

    public static ManifestCatalog Source(string workspace)
    {
        var result = new ManifestCatalog();
        var seen = new HashSet<string>(Paths);
        var visiting = new HashSet<string>(Paths);
        var excluded = new HashSet<string>(["bin","obj","out","build","artifacts","node_modules","packages"], Names);

        void Scan(string dir, string repo)
        {
            foreach (var entry in new DirectoryInfo(dir).EnumerateFileSystemInfos())
            {
                if (entry.Name.StartsWith('.') || entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                if (entry is DirectoryInfo sub)
                {
                    if (!excluded.Contains(entry.Name) && !entry.Name.StartsWith("cmake-build-")
                        && !Directory.Exists(Path.Combine(sub.FullName, ".git"))) Scan(sub.FullName, repo);
                }
                else if (Offering.IsFile(entry.Name)) result.Add(entry.FullName, repo);
            }
        }

        void Visit(string list)
        {
            foreach (var line in File.ReadLines(list))
            {
                var repo = line.Split('|')[0].Trim();
                if (repo.StartsWith('#') || line.Trim() == "") continue;
                if (repo.Contains('\\') || repo.Contains(':') || repo.Split('/').Any(s => s is "" or "." or ".."))
                    throw new InvalidDataException($"Invalid repository '{repo}' in {list}");
                if (seen.Contains(repo)) continue;
                if (!visiting.Add(repo)) throw new InvalidDataException($"Repository dependency cycle at {repo}");
                var root = Path.Combine(workspace, repo);
                if (!Directory.Exists(root)) throw new DirectoryNotFoundException($"Missing checkout {root}");
                var deps = Path.Combine(root, "Dev", "NewAgeDeps.lst");
                if (File.Exists(deps)) Visit(deps);
                Scan(root, repo);
                visiting.Remove(repo);
                seen.Add(repo);
            }
        }
        Visit(Path.Combine(workspace, "NewAgeRepo.lst"));
        return result;
    }

    public Offering Find(string name, string? repo = null)
    {
        var matches = Entries.Where(m => Names.Equals(name, m.Name) && (repo == null || Names.Equals(repo, m.Repo))).ToArray();
        return matches.Length switch
        {
            1 => matches[0],
            0 => throw new InvalidDataException($"Missing offering '{name}'. Check list or the selected catalog."),
            _ => throw new InvalidDataException($"Ambiguous offering '{name}': {string.Join(", ", matches.Select(m => m.File))}")
        };
    }

    public Composition Resolve(Offering root) => Resolve([root]);

    public Composition Resolve(IReadOnlyList<Offering> roots) => Resolve(roots, direct: false);

    public Composition Resolve(IReadOnlyList<Offering> roots, bool direct)
    {
        if (roots.Count == 0) throw new ArgumentException("Specify at least one offering.");
        var items = new Dictionary<string, Requirement>(Names);
        void Reconcile(Offering m)
        {
            foreach (var item in m.Items)
            {
                if (!items.TryAdd(item.Key, item) &&
                    Requirement.Signature(items[item.Key].Element) != Requirement.Signature(item.Element))
                    throw new InvalidDataException($"Conflicting {item.Key} in {items[item.Key].Origin} and {item.Origin}");
            }
        }
        var providers = Traverse(roots, direct, Reconcile);
        return new(providers, items.Values.ToArray());
    }

    // An inventory does not require unrelated managed package versions to reconcile.
    public IReadOnlyList<Offering> Providers(IReadOnlyList<Offering> roots, bool direct = false) =>
        Traverse(roots, direct, null);

    IReadOnlyList<Offering> Traverse(IReadOnlyList<Offering> roots, bool direct, Action<Offering>? onResolved)
    {
        var providers = new List<Offering>();
        var done = new HashSet<string>(Paths);
        var stack = new List<Offering>();
        void Visit(Offering m)
        {
            if (done.Contains(m.File)) return;
            if (stack.Any(a => Paths.Equals(a.File, m.File)) || stack.Count >= 128)
                throw new InvalidDataException("Cycle or excessive include depth: " +
                    string.Join(" -> ", stack.Append(m).Select(a => a.Name)));
            stack.Add(m);
            providers.Add(m);
            foreach (var include in direct ? Array.Empty<string>() : m.Includes)
            {
                Offering child;
                try
                {
                    if (Offering.IsFile(include))
                    {
                        var path = Path.GetFullPath(include, Path.GetDirectoryName(m.File)!);
                        child = files.GetValueOrDefault(path) ?? Offering.Read(path);
                    }
                    else child = Find(include);
                }
                catch (Exception e) when (e is IOException or InvalidDataException)
                {
                    throw new InvalidDataException($"{m.File} includes '{include}': {e.Message}", e);
                }
                Visit(child);
            }
            onResolved?.Invoke(m);
            stack.RemoveAt(stack.Count - 1);
            done.Add(m.File);
        }
        foreach (var root in roots) Visit(root);
        return providers;
    }
}
