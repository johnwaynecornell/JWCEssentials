using System.Text.Json;
using VSXml;

internal static class NativeReport
{
    public static int Write(string command, ManifestArguments options, ApplicationInspection? app,
        Offering[] roots, Composition composition, NativeLane? lane, bool inventory)
    {
        var active = Environment.GetEnvironmentVariable("NewAge_Lane")?.Replace('\\', '/').Split('/');
        string? platform = lane?.Platform ?? options["--platform"] ??
            (active is { Length: >= 3 } ? active[^3] : OperatingSystem.IsWindows() ? "Windows" :
                OperatingSystem.IsLinux() ? "Linux" : null);
        string[] platforms = options.Has("--all-platforms") ? ["Linux", "Windows"] :
            platform is "Linux" or "Windows" ? [platform] : throw new ArgumentException("Choose --platform Linux or Windows.");

        var result = NativeAnalysis.Create(app, roots, composition, platforms, lane);
        var requirements = result.NativeRequirements;
        var providers = result.Providers;
        int exit = lane == null ? 0 :
            requirements.Any(r => !r.Optional && r.Status == "unavailable") ? 5 :
            requirements.Any(r => !r.Optional && r.Status == "missing") ? 3 :
            !providers.Any(m => m.Declarations.Values.Any(v => v is "declared" or "empty")) ? 4 : 0;
        if (options.Has("--bare"))
        {
            var paths = lane == null
                ? requirements.Select(r => r.Path).Distinct(StringComparer.Ordinal)
                : requirements.Where(r => r.Status == "found")
                    .Select(r => Path.GetRelativePath(lane.Workspace, r.StagedPath!).Replace('\\', '/'));
            foreach (var path in paths.Order(StringComparer.Ordinal)) Console.Write(path + "\n");
            return exit;
        }
        if (options.Has("--json"))
        {
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                version = 1, command, inventory, platforms, lane, result.Application, result.MatchedOfferings,
                result.UnmatchedAssemblies, providers, result.NativeRequirements, result.Warnings, exitCode = exit
            }, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }));
            return exit;
        }

        if (app != null && command == "inspect")
        {
            foreach (var f in app.Files.Where(f => f.Kind != "other"))
                Console.WriteLine($"{f.Kind}  {f.Path}  {f.Assembly}");
            if (app.Dependencies is { } deps)
                Console.WriteLine($"{deps.File}  {deps.Target}  {deps.Packages.Length} packages, {deps.Assets.Length} assets (details in --json)");
        }
        foreach (var m in providers.Where(_ => !inventory))
            Console.WriteLine($"{(m.Root ? "root" : "included")}  {m.Name}  {m.Assembly}  " +
                string.Join(", ", m.Declarations.Select(d => $"{d.Key} {d.Value}")));
        if (requirements.Length == 0) Console.WriteLine("No declared native files for this selection.");
        foreach (var r in requirements)
        {
            Console.WriteLine($"{r.Platform} {r.Surface}/{r.Path}{(r.Optional ? " (optional)" : "")}  " +
                $"from {string.Join(", ", r.Origins.Select(o => o.Name).Distinct())}");
            if (lane != null) Console.WriteLine($"  {r.Status}  {r.StagedPath}");
            if (r.ApplicationPaths is { Length: > 0 }) Console.WriteLine($"  in output: {string.Join(", ", r.ApplicationPaths)}");
        }
        foreach (var message in result.Warnings) Console.WriteLine($"Warning: {message}");
        return exit;
    }
}
