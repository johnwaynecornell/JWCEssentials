using VSXml;

if (args.Length == 0 || args.Any(a => a is "-h" or "--help" or "help"))
{
    Console.WriteLine("""
        Apply an authored set of .NET references to a project. No workspace required.
        csproj_apply_manifest App.csproj File.cs_proj.json [--catalog DIR] [--dry-run] [-u]
        Named includes need --catalog. Relative includes start beside their parent.
        Use --dry-run first. -u/--update permits simple version or path changes.
        """);
    return 0;
}
try
{
    var options = new ManifestArguments(args, ["--catalog"], ["--dry-run","--update"]);
    if (options.Words.Count != 2) throw new ArgumentException("Expected project and manifest. See --help.");
    var catalog = options["--catalog"] is string dir ? ManifestCatalog.DirectoryCatalog(dir) : new ManifestCatalog();
    var root = Offering.Read(options.Words[1]);
    options.Apply(options.Words[0], catalog.Resolve(root));
    return 0;
}
catch (Exception e)
{
    Console.Error.WriteLine(e.Message);
    return e is ArgumentException ? 2 : 1;
}
