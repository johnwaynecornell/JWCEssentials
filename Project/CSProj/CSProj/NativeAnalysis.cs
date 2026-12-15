namespace VSXml;

public sealed record ProviderInfo(string Name, string? Repo, string File, string? Assembly, string[] Includes,
    bool Root, Dictionary<string, string> Declarations);

public sealed record ArtifactInfo(string Platform, string Surface, string Path, bool Optional,
    NativeOrigin[] Origins, string[]? ApplicationPaths, string? StagedPath, string Status);

public sealed record NativeAnalysis(ApplicationInspection? Application, string[] MatchedOfferings,
    ObservedFile[]? UnmatchedAssemblies, ProviderInfo[] Providers, ArtifactInfo[] NativeRequirements,
    string[] Warnings)
{
    public static NativeAnalysis Create(ApplicationInspection? app, Offering[] roots, Composition composition,
        string[] platforms, NativeLane? lane = null)
    {
        var providers = composition.Providers.Select(m => new ProviderInfo(m.Name, m.Repo, m.File, m.Assembly,
            m.Includes, roots.Contains(m), platforms.ToDictionary(p => p, m.Native.Status))).ToArray();
        var owners = roots.Select(m => m.Assembly).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var unmatched = app?.Files.Where(f => f.Kind == "managed" && !owners.Contains(f.Assembly)).ToArray();
        var requirements = composition.NativeRequirements.Where(r => platforms.Contains(r.Artifact.Platform)).Select(r =>
        {
            var a = r.Artifact;
            var check = lane?.Check(a);
            var comparison = a.Platform == "Windows" ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            var observed = app?.Files.Where(f => f.Kind is not ("managed" or "satellite" or "module" or "invalid" or "brokenLink") &&
                (f.Path.Equals(a.Path, comparison) || f.Path.EndsWith("/" + a.Path, comparison))).Select(f => f.Path).ToArray();
            return new ArtifactInfo(a.Platform, a.Surface, a.Path, a.Optional, r.Origins, observed,
                check?.Path, check?.Status ?? "unchecked");
        }).ToArray();

        var warnings = new List<string>(app?.Warnings ?? []);
        if (roots.Length == 0) warnings.Add(app == null ? "No offerings in the selected catalog." :
            "No offering matched the observed managed assemblies.");
        if (unmatched?.Length > 0) warnings.Add($"{unmatched.Length} managed assemblies have no matching offering.");
        if (providers.Any(m => m.Declarations.Values.Any(v => v is "undeclared" or "unknownPlatform")))
            warnings.Add("Some offerings lack declarations for the selection. Native coverage may be incomplete.");
        return new(app, roots.Select(m => m.Name).ToArray(), unmatched, providers, requirements, warnings.ToArray());
    }
}
