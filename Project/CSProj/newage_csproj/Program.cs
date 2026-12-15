using VSXml;

if (args.Length == 0 || args.Any(a => a is "help" or "-h" or "--help"))
{
    Console.WriteLine("""
        Discover library offerings and add ordinary MSBuild references to your project.

        newage_csproj path                       Locate managed reference directories
        newage_csproj list [--all]               List offerings, plus DLLs with --all
        newage_csproj list --source [--repo REPO]    Discover before building
        newage_csproj show NAME... [--recursive]    Inspect direct or composed requirements
        newage_csproj apply App.csproj NAME... [--recursive] [--dry-run] [-u|--update]

        newage_csproj list --native              Direct or inherited native artifacts (any OS)
        newage_csproj natives [NAME...] [--direct] [--platform Linux|Windows | --all-platforms]
        newage_csproj inspect DIRECTORY [--recursive]   Scan files and identify offering owners
        newage_csproj check (NAME... | --all) [--lane Windows/AMD64/msvc]   Verify staged files
        With no names, natives lists all declared files. check --all verifies that inventory.
        natives --bare prints distinct filenames including any companion subdirectories.
        Try natives --all-platforms --bare. Use --json for platform, surface and origins.
        inspect DIRECTORY --bare lists every observed file relative to DIRECTORY.
        check --bare lists found files relative to the workspace.
        natives/check accept --app DIRECTORY instead of names. Includes resolve by default.
        All three accept --json. Select metadata with --deps App.deps.json in shared outputs.
        Platform defaults to NewAge_Lane then host. Check needs a lane. No libraries are loaded.

        Staged by default. Choose --config Debug --framework net10.0 or --ref-dir DIR.
        Use --source [--repo REPO] with offering commands for workspace sources instead.
        Try newage_csproj show CrystalOpenGL --recursive --framework net10.0
        Apply always includes dependencies. --recursive also lists contributing offerings.
        Try newage_csproj apply PilotRefsProj.csproj NewLib_Crystal CrystalOpenGL --dry-run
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
    bool report = cmd is "natives" or "inspect" or "check";
    var values = new List<string> { "--repo", "--config", "--framework", "--ref-dir" };
    var flags = new List<string> { "--source" };
    if (report)
    {
        flags.Add("--json");
        values.Add("--deps");
        if (cmd != "inspect") values.Add("--app");
        flags.Add("--bare");
        if (cmd == "check")
        {
            values.Add("--lane");
            flags.Add("--all");
        }
        else
        {
            values.Add("--platform");
            flags.Add("--all-platforms");
        }
        if (cmd == "natives") flags.Add("--direct");
    }
    if (cmd is "show" or "apply" or "inspect") flags.Add("--recursive");
    if (cmd == "apply") flags.AddRange(["--dry-run", "--update"]);
    if (cmd == "list") flags.AddRange(["--all", "--native"]);
    var options = new ManifestArguments(args[1..], values.ToArray(), flags.ToArray());
    var words = options.Words;
    var source = options.Has("--source");
    var repo = options["--repo"];
    var dir = options["--ref-dir"];
    var config = options["--config"] ?? Environment.GetEnvironmentVariable("NewAge_Config") ?? "Debug";
    bool selection = options.Has("--framework") || options.Has("--config") && cmd != "check";
    var appPath = cmd == "inspect" ? words.FirstOrDefault() : options["--app"];
    bool inventory = appPath == null && words.Count == 0 &&
        (cmd == "natives" || cmd == "check" && options.Has("--all"));
    var valid = cmd switch
    {
        "list" or "path" => words.Count == 0,
        "inspect" => words.Count == 1,
        "natives" => appPath == null || words.Count == 0,
        "check" => options.Has("--all") ? inventory : appPath == null ? words.Count > 0 : words.Count == 0,
        "show" => words.Count >= 1,
        "apply" => words.Count >= 2 && words[0].EndsWith(".csproj", StringComparison.OrdinalIgnoreCase),
        _ => false
    };
    if (!valid && cmd == "apply")
        throw new ArgumentException("Expected newage_csproj apply App.csproj NAME [NAME ...]. Put the project first.");
    if (!valid
        || source && (selection || dir != null || cmd == "path" || cmd == "list" && options.Has("--all"))
        || !source && repo != null || dir != null && selection
        || options.Has("--deps") && appPath == null
        || options.Has("--bare") && options.Has("--json")
        || options.Has("--platform") && options.Has("--all-platforms"))
        throw new ArgumentException("Invalid arguments or discovery combination. See newage_csproj --help.");

    if (cmd == "inspect" && options.Has("--bare"))
    {
        var paths = ApplicationInspection.ListPaths(words[0]);
        if (paths.Any(path => path.IndexOfAny(['\r', '\n']) >= 0))
            throw new InvalidDataException("A filename contains a line break. Use inspect --json instead.");
        foreach (var path in paths) Console.Write(path + "\n");
        return 0;
    }

    var app = appPath == null ? null : ApplicationInspection.Scan(appPath, options["--deps"]);
    var names = app != null ? Array.Empty<string>() : words.Skip(cmd == "apply" ? 1 : 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    string[] Directories()
    {
        if (dir != null) return [Path.GetFullPath(dir)];
        static string Segment(string value)
        {
            if (value is "." or ".." || string.IsNullOrWhiteSpace(value) || value.IndexOfAny(['/', '\\', ':']) >= 0)
                throw new ArgumentException($"Invalid configuration or framework '{value}'. Use --ref-dir for a path.");
            return value;
        }
        var parent = Path.Combine(Workspace(),"DotNet","Libs","lib", Segment(config));
        var framework = options["--framework"] ?? app?.Dependencies?.Framework ?? (cmd == "apply" ? ManifestPlan.Framework(words[0]) : null);
        if (framework != null) return [Path.Combine(parent, Segment(framework))];
        var paths = Directory.Exists(parent) ? Directory.GetDirectories(parent).Order().ToArray() : [];
        if (paths.Length == 0) throw new DirectoryNotFoundException($"No staged frameworks under {parent}. Build providers or use list --source.");
        return paths;
    }

    int exit = 0;
    var inventoryRoots = new List<Offering>();
    var inventoryProviders = new List<Offering>();
    void Report(Offering[] roots, Composition composition)
    {
        var lane = cmd == "check" ? new NativeLane(Workspace(), config, options["--lane"]
            ?? Environment.GetEnvironmentVariable("NewAge_Lane")
            ?? throw new ArgumentException("Enter a NewAge context or specify --lane PLATFORM/ARCH/TOOLCHAIN.")) : null;
        exit = NativeReport.Write(cmd, options, app, roots, composition, lane, inventory);
    }

    void Run(ManifestCatalog catalog)
    {
        if (inventory || cmd == "list")
        {
            var entries = catalog.Entries.Where(m => repo == null || string.Equals(repo,m.Repo,StringComparison.OrdinalIgnoreCase)).ToList();
            if (inventory)
            {
                inventoryRoots.AddRange(entries);
                inventoryProviders.AddRange(catalog.Providers(entries, options.Has("--direct")));
                return;
            }
            if (options.Has("--native"))
                entries.RemoveAll(m => catalog.Resolve(m).NativeRequirements.Count == 0);
            if (entries.Count == 0) Console.WriteLine(repo == null ? "No offerings found." : $"No offerings found for {repo}.");
            foreach (var m in entries) Console.WriteLine($"{m.Name}  {m.Repo}  {m.Description}");
            return;
        }
        var roots = app?.Match(catalog, repo) ?? names.Select(name => catalog.Find(name, repo)).ToArray();
        if (report)
        {
            var composition = roots.Length == 0 ? new Composition([], []) :
                catalog.Resolve(roots, options.Has("--direct") || cmd == "inspect" && !options.Has("--recursive"));
            Report(roots, composition);
            return;
        }
        if (cmd == "apply")
        {
            options.Apply(words[0], catalog.Resolve(roots));
            return;
        }
        var resolved = options.Has("--recursive") ? catalog.Resolve(roots) : null;
        foreach (var m in resolved?.Providers ?? roots)
        {
            Console.WriteLine($"{m.Name}  {m.Description}\n  {m.Repo} {m.File}");
            foreach (var platform in m.Native.Platforms)
                Console.WriteLine($"  {platform} native: {m.Native.Status(platform)}");
            foreach (var a in m.Native.Artifacts)
                Console.WriteLine($"  {a.Platform} {a.Surface}/{a.Path}{(a.Optional ? " (optional)" : "")}");
            foreach (var include in m.Includes) Console.WriteLine($"  includes {include}");
            foreach (var item in m.Items) Console.WriteLine($"  {item.Element}");
        }
        if (resolved != null)
            Console.WriteLine($"{resolved.Items.Count} distinct managed requirements, {resolved.NativeRequirements.Count} native artifacts across platforms.");
    }

    if (source) Run(ManifestCatalog.Source(Workspace()));
    else
    {
        var paths = Directories();
        if (paths.Length > 1 && !inventory && (report || cmd is "apply" or "show"))
        {
            if (app != null)
                throw new InvalidDataException($"Cannot determine an application framework. Use --framework with one of {string.Join(", ", paths.Select(Path.GetFileName))}.");
            var candidates = paths.Where(p =>
            {
                var available = ManifestCatalog.DirectoryCatalog(p).Entries.Select(m => m.Name)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                return names.All(available.Contains);
            }).ToArray();
            if (candidates.Length != 1)
                throw new InvalidDataException($"Found all of [{string.Join(", ", names)}] in {candidates.Length} frameworks. Use list and --framework. Checked {string.Join(", ",paths)}");
            paths = candidates;
        }
        foreach (var path in paths)
        {
            if (!Directory.Exists(path)) throw new DirectoryNotFoundException($"Missing {path}. Build providers or use list --source.");
            if (!inventory && !options.Has("--json") && !options.Has("--bare")) Console.WriteLine(path);
            if (cmd == "path") continue;
            if (cmd == "list" && options.Has("--all"))
                foreach (var dll in Directory.EnumerateFiles(path,"*.dll").Order()) Console.WriteLine($"  {Path.GetFileName(dll)}");
            Run(ManifestCatalog.DirectoryCatalog(path));
        }
    }
    if (inventory)
    {
        // Resolve names within each framework before combining native identities.
        Report(inventoryRoots.ToArray(), new Composition(inventoryProviders, []));
    }
    return exit;
}
catch (Exception e)
{
    Console.Error.WriteLine(e.Message);
    return e is ArgumentException ? 2 : 1;
}
