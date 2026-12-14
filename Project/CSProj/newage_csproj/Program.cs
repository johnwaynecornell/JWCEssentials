using VSXml;

if (args.Length == 0 || args.Any(a => a is "help" or "-h" or "--help"))
{
    Console.WriteLine("""
        Discover library offerings and add ordinary MSBuild references to your project.

        newage_csproj path                       Locate managed reference directories
        newage_csproj list [--all]               List offerings, plus DLLs with --all
        newage_csproj list --source [--repo REPO]    Discover before building
        newage_csproj show NAME [--recursive]    Inspect direct or composed requirements
        newage_csproj apply NAME App.csproj [--dry-run] [-u|--update]

        Staged by default. Choose --config Debug --framework net10.0 or --ref-dir DIR.
        Use --source [--repo REPO] with list/show/apply for workspace sources instead.
        Try newage_csproj show CrystalOpenGL --recursive --framework net10.0
        Preview with --dry-run. Updates allow simple version or path changes only.
        For a standalone JSON file see csproj_apply_manifest --help.
        """);
    return 0;
}

string Workspace() => Environment.GetEnvironmentVariable("NewAge")
    ?? throw new InvalidDataException("Enter a NewAge workspace or supply --ref-dir DIR.");

try
{
    var cmd = args[0];
    var options = new ManifestArguments(args[1..], ["--repo","--config","--framework","--ref-dir"],
        ["--dry-run","--update","--source","--recursive","--all"]);
    var words = options.Words;
    var source = options.Has("--source");
    var repo = options["--repo"];
    var dir = options["--ref-dir"];
    bool selection = options.Has("--framework") || options.Has("--config");
    if (words.Count != (cmd switch { "list" or "path" => 0, "show" => 1, "apply" => 2, _ => -1 })
        || source && (selection || dir != null || cmd == "path" || options.Has("--all"))
        || !source && repo != null || dir != null && selection
        || cmd != "apply" && (options.Has("--dry-run") || options.Has("--update"))
        || cmd != "show" && options.Has("--recursive") || cmd != "list" && options.Has("--all"))
        throw new ArgumentException("Invalid arguments or discovery combination. See newage_csproj --help.");

    string[] Directories()
    {
        if (dir != null) return [Path.GetFullPath(dir)];
        var config = options["--config"] ?? Environment.GetEnvironmentVariable("NewAge_Config") ?? "Debug";
        static string Segment(string value)
        {
            if (value is "." or ".." || string.IsNullOrWhiteSpace(value) || value.IndexOfAny(['/', '\\', ':']) >= 0)
                throw new ArgumentException($"Invalid configuration or framework '{value}'. Use --ref-dir for a path.");
            return value;
        }
        var parent = Path.Combine(Workspace(),"DotNet","Libs","lib", Segment(config));
        var framework = options["--framework"] ?? (cmd == "apply" ? ManifestPlan.Framework(words[1]) : null);
        if (framework != null) return [Path.Combine(parent, Segment(framework))];
        var paths = Directory.Exists(parent) ? Directory.GetDirectories(parent).Order().ToArray() : [];
        if (paths.Length == 0) throw new DirectoryNotFoundException($"No staged frameworks under {parent}. Build providers or use list --source.");
        return paths;
    }

    void Run(ManifestCatalog catalog)
    {
        if (cmd == "list")
        {
            var entries = catalog.Entries.Where(m => repo == null || string.Equals(repo,m.Repo,StringComparison.OrdinalIgnoreCase)).ToList();
            if (entries.Count == 0) Console.WriteLine(repo == null ? "No offerings found." : $"No offerings found for {repo}.");
            foreach (var m in entries) Console.WriteLine($"{m.Name}  {m.Repo}  {m.Description}");
            return;
        }
        var root = catalog.Find(words[0], repo);
        if (cmd == "apply")
        {
            options.Apply(words[1], catalog.Resolve(root));
            return;
        }
        var resolved = options.Has("--recursive") ? catalog.Resolve(root) : null;
        foreach (var m in resolved?.Providers ?? [root])
        {
            Console.WriteLine($"{m.Name}  {m.Description}\n  {m.Repo} {m.File}");
            foreach (var include in m.Includes) Console.WriteLine($"  includes {include}");
            foreach (var item in m.Items) Console.WriteLine($"  {item.Element}");
        }
        if (resolved != null) Console.WriteLine($"{resolved.Items.Count} distinct requirements.");
    }

    if (source) Run(ManifestCatalog.Source(Workspace()));
    else
    {
        var paths = Directories();
        if (paths.Length > 1 && cmd is "apply" or "show")
        {
            var candidates = paths.Where(p => ManifestCatalog.DirectoryCatalog(p).Entries.Any(m =>
                string.Equals(m.Name,words[0],StringComparison.OrdinalIgnoreCase))).ToArray();
            if (candidates.Length != 1)
                throw new InvalidDataException($"Found {words[0]} in {candidates.Length} frameworks. Use list and --framework. Checked {string.Join(", ",paths)}");
            paths = candidates;
        }
        foreach (var path in paths)
        {
            if (!Directory.Exists(path)) throw new DirectoryNotFoundException($"Missing {path}. Build providers or use list --source.");
            Console.WriteLine(path);
            if (cmd == "path") continue;
            if (options.Has("--all"))
                foreach (var dll in Directory.EnumerateFiles(path,"*.dll").Order()) Console.WriteLine($"  {Path.GetFileName(dll)}");
            Run(ManifestCatalog.DirectoryCatalog(path));
        }
    }
    return 0;
}
catch (Exception e)
{
    Console.Error.WriteLine(e.Message);
    return e is ArgumentException ? 2 : 1;
}
