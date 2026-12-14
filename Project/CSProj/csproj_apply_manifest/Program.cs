using VSXml;

if (args.Length == 0 || args.Any(a => a is "-h" or "--help" or "help"))
{
    Console.WriteLine("""
        Apply an authored set of .NET references to a project. No workspace required.
        csproj_apply_manifest App.csproj File.cs_proj.json ... [--recursive] [--catalog DIR] [--dry-run] [-u]
        Named includes need --catalog. Relative includes start beside their parent.
        Includes are always resolved. --recursive lists contributing offerings.
        Use --dry-run first. -u/--update permits simple version or path changes.
        """);
    return 0;
}
try
{
    var options = new ManifestArguments(args, ["--catalog"], ["--dry-run","--update","--recursive"]);
    if (options.Words.Count < 2) throw new ArgumentException("Expected project and one or more manifests. See --help.");
    var catalog = options["--catalog"] is string dir ? ManifestCatalog.DirectoryCatalog(dir) : new ManifestCatalog();
    var roots = options.Words.Skip(1).Select(file => Offering.Read(file)).ToArray();
    options.Apply(options.Words[0], catalog.Resolve(roots));
    return 0;
}
catch (Exception e)
{
    Console.Error.WriteLine(e.Message);
    return e is ArgumentException ? 2 : 1;
}
