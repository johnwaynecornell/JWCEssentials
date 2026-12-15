namespace VSXml;

public sealed class ManifestArguments
{
    readonly Dictionary<string,string> options = [];
    public List<string> Words { get; } = [];
    public string? this[string key] => options.GetValueOrDefault(key);
    public bool Has(string key) => options.ContainsKey(key);

    public ManifestArguments(string[] args, string[] values, string[] flags)
    {
        for (int i = 0; i < args.Length; i++)
        {
            string key = args[i] == "-u" ? "--update" : args[i];
            if (!key.StartsWith('-')) Words.Add(key);
            else if (Has(key)) throw new ArgumentException($"Repeated option {key}");
            else if (flags.Contains(key)) options.Add(key, "");
            else if (values.Contains(key) && ++i < args.Length && !args[i].StartsWith('-'))
                options.Add(key, args[i]);
            else throw new ArgumentException($"Unknown or incomplete option {key}. See --help.");
        }
    }

    public void Apply(string project, Composition composition)
    {
        if (Has("--recursive"))
        {
            foreach (var provider in composition.Providers)
                Console.WriteLine($"{provider.Name}  {provider.File}");
            Console.WriteLine($"{composition.Items.Count} distinct requirements.");
        }
        if (composition.NativeRequirements.Count > 0)
            Console.WriteLine($"Native artifacts declared across platforms: {composition.NativeRequirements.Count}. Apply only configures managed references.");
        var plan = new ManifestPlan(project, composition, Has("--update"));
        foreach (var action in plan.Actions) Console.WriteLine(action);
        if (!plan.Changed) Console.WriteLine("No changes.");
        else if (Has("--dry-run")) Console.WriteLine("Dry run. Project unchanged.");
        else Console.WriteLine($"Updated {project}. Backup: {plan.Commit()}");
    }
}
