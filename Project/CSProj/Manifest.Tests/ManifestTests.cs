using System.Text.Json;
using VSXml;
using Xunit;

namespace Manifest.Tests;

public sealed class ManifestTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("manifest tests ").FullName;
    string Project => Path.Combine(dir, "Consumer.csproj");
    string Write(string name, string text)
    {
        var file = Path.Combine(dir, name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
        return file;
    }

    string Offer(string name, string[]? include = null, string[]? staged = null,
        string[]? references = null, string[]? packages = null) =>
        Write(name + Offering.Suffix, JsonSerializer.Serialize(new
        {
            name = Path.GetFileName(name), include = include ?? [], myReferences = staged ?? [],
            references = references ?? [], packageReferences = packages ?? []
        }));

    Composition Resolve(string name) => ManifestCatalog.DirectoryCatalog(dir).Resolve(Offering.Read(Path.Combine(dir,name+Offering.Suffix)));

    [Fact]
    public void DiamondAndRelativeIncludesDeduplicate()
    {
        Offer("Base", staged:["A"]);
        Offer("One", ["Base"]);
        Offer("sub/Two", ["../Base.cs_proj.json"], references:[@"<Reference Include='A'><HintPath>$(MyReferencePath)/A.dll</HintPath></Reference>"]);
        Offer("Bundle", ["one", "sub/Two.cs_proj.json"]);
        var result = Resolve("Bundle");
        Assert.Equal(4, result.Providers.Count);
        Assert.Single(result.Items);
    }

    [Fact]
    public void IncludesRequireUniqueAcyclicResolution()
    {
        Offer("A", ["B"]);
        Assert.Contains("Missing", Assert.Throws<InvalidDataException>(() => Resolve("A")).Message);
        Offer("B", ["A"]);
        Assert.Contains("Cycle", Assert.Throws<InvalidDataException>(() => Resolve("A")).Message);
        Write("second.cs_proj.json", """{"name":"b"}""");
        Assert.Contains("Ambiguous", Assert.Throws<InvalidDataException>(() => Resolve("A")).Message);
    }

    [Theory]
    [InlineData("""{"name":"A","name":"B"}""")]
    [InlineData("""{"name":"A","typo":[]}""")]
    [InlineData("""{"name":"A","myReferences":["../A"]}""")]
    [InlineData("""{"name":"A","references":["<Import Project='bad'/>"]}""")]
    [InlineData("""{"name":"A","references":["<Reference Include='A'><Target/></Reference>"]}""")]
    [InlineData("""{"name":"A","references":["<Reference Include='A;B'/>"]}""")]
    [InlineData("""{"name":"A","packageReferences":[null]}""")]
    public void RejectsInvalidData(string json) =>
        Assert.Throws<InvalidDataException>(() => Offering.Read(Write("invalid.json",json)));

    [Fact]
    public void ConflictInsideGraphCannotBeUpdated()
    {
        Offer("A", packages:["<PackageReference Include='P' Version='1'/>"]);
        Offer("B", ["A"], packages:["<PackageReference Include='p' Version='2'/>"]);
        Assert.Contains("Conflicting",Assert.Throws<InvalidDataException>(() => Resolve("B")).Message);
    }

    [Theory]
    [InlineData("<ItemGroup Condition=\"'$(OS)'=='Unix'\"><Reference Include='Lib'/></ItemGroup>")]
    [InlineData("<ItemGroup><Reference Include='Lib' Condition='true'/></ItemGroup>")]
    [InlineData("<ItemGroup><Reference Include='Lib'><Private>false</Private></Reference></ItemGroup>")]
    [InlineData("<PropertyGroup><AssemblyName>Lib</AssemblyName></PropertyGroup>")]
    [InlineData("<PropertyGroup><MyReferencePath>custom</MyReferencePath></PropertyGroup>")]
    public void RejectsUnsafeChangesEvenWithUpdate(string xml)
    {
        var original = $"<Project>{xml}</Project>";
        Write("Consumer.csproj", original);
        Offer("B", staged:["Lib"]);
        Offer("A", ["B"], ["Another"]);
        Assert.Throws<InvalidDataException>(() => new ManifestPlan(Project, Resolve("A"), true));
        Assert.Equal(original,File.ReadAllText(Project));
        Assert.Empty(Directory.GetFiles(dir,"*.bak"));
    }

    [Fact]
    public void KeepsProjectReferenceByActualAssemblyName()
    {
        Write("Other.csproj","<Project><PropertyGroup><AssemblyName>Lib</AssemblyName></PropertyGroup></Project>");
        Write("Consumer.csproj","<Project><ItemGroup><ProjectReference Include='Other.csproj'/></ItemGroup></Project>");
        Offer("A", staged:["Lib"]);
        Assert.False(new ManifestPlan(Project, Resolve("A"), true).Changed);
    }

    [Fact]
    public void PlanThenCommitOnceAndPreserveCommentsNamespaceAndMetadata()
    {
        const string original = "<Project xmlns='http://schemas.microsoft.com/developer/msbuild/2003'>\r\n<!--keep--><ItemGroup><PackageReference Include='P'><Version>1</Version></PackageReference></ItemGroup></Project>";
        Write("Consumer.csproj",original);
        Offer("A", staged:["Lib"], packages:["<PackageReference Version='2' Include='P'/>"]);
        var graph = Resolve("A");
        Assert.Throws<InvalidDataException>(() => new ManifestPlan(Project, graph));
        var plan = new ManifestPlan(Project, graph,true);
        Assert.Equal(original, File.ReadAllText(Project));
        Assert.Empty(Directory.GetFiles(dir,"*.bak"));
        Assert.Equal(original, File.ReadAllText(plan.Commit()!));
        var text = File.ReadAllText(Project);
        Assert.Contains("\r\n<!--keep-->",text);
        Assert.Contains("<Version>2</Version>",text);
        Assert.DoesNotContain("xmlns=\"\"",text);
        Assert.Null(new ManifestPlan(Project,graph).Commit());
        Assert.Single(Directory.GetFiles(dir,"*.bak"));
    }

    [Fact]
    public void DetectsConcurrentEdit()
    {
        Write("Consumer.csproj","<Project/>");
        Offer("A", staged:["Lib"]);
        var plan = new ManifestPlan(Project,Resolve("A"));
        Write("Consumer.csproj","<Project><!--edited--></Project>");
        Assert.Throws<IOException>(() => plan.Commit());
        Assert.Empty(Directory.GetFiles(dir,"*.bak"));
    }

    [Fact]
    public void SourceFollowsInventoryAndSkipsGeneratedTrees()
    {
        Write("NewAgeRepo.lst","# comment\r\nGuest|url|main\r\n");
        Write("Guest/Dev/NewAgeDeps.lst","Libs/Base|url");
        Offer("Guest/App",["B"]);
        Offer("Libs/Base/B",staged:["Widget"]);
        Offer("Guest/bin/B");
        Offer("Guest/obj/B");
        Offer("Unrelated/B");
        var catalog = ManifestCatalog.Source(dir);
        Assert.Equal(2,catalog.Entries.Count());
        Assert.Single(catalog.Resolve(catalog.Find("App","Guest")).Items);
    }

    [Fact]
    public void PackageOnlyBundleCannotApplyToItsProvider()
    {
        Write("Consumer.csproj","<Project/>");
        Offer("Consumer", packages:["<PackageReference Include='Lib' Version='1'/>"]);
        Assert.Throws<InvalidDataException>(() => new ManifestPlan(Project, Resolve("Consumer")));
    }

    [Fact]
    public void SimpleAssemblyPathUpdateIsExplicit()
    {
        Write("Consumer.csproj","<Project><ItemGroup><Reference Include='old/Lib.dll'/></ItemGroup></Project>");
        Offer("A", staged:["Lib"]);
        Assert.Throws<InvalidDataException>(() => new ManifestPlan(Project,Resolve("A")));
        new ManifestPlan(Project,Resolve("A"),true).Commit();
        Assert.Contains(@"$(MyReferencePath)\Lib.dll",File.ReadAllText(Project));
        Assert.False(new ManifestPlan(Project,Resolve("A")).Changed);
    }

    [Fact]
    public void PreserveUnrelatedConditionalGroupAndComments()
    {
        Write("Consumer.csproj","<Project><ItemGroup Condition='false'><!--local--><Reference Include='Other'/></ItemGroup></Project>");
        Offer("A", staged:["Lib"]);
        new ManifestPlan(Project,Resolve("A")).Commit();
        var text = File.ReadAllText(Project);
        Assert.Contains("<!--local-->", text);
        Assert.True(text.IndexOf("</ItemGroup>",StringComparison.Ordinal) < text.IndexOf("Lib.dll",StringComparison.Ordinal));
    }

    [Fact]
    public void FrameworkInferenceRequiresOneUnconditionalTarget()
    {
        Write("Consumer.csproj","<Project><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        Assert.Equal("net10.0",ManifestPlan.Framework(Project));
        Write("Consumer.csproj","<Project><PropertyGroup><TargetFrameworks>net8.0;net10.0</TargetFrameworks></PropertyGroup></Project>");
        Assert.Null(ManifestPlan.Framework(Project));
    }

    [Fact]
    public void RepositoryPathsCannotEscapeInventory()
    {
        Write("NewAgeRepo.lst","../outside");
        Assert.Throws<InvalidDataException>(() => ManifestCatalog.Source(dir));
    }

    [Fact]
    public void MultipleRootsShareIncludesAndCommitOnce()
    {
        Write("Consumer.csproj", "<Project/>");
        Offer("Core", staged:["Core"]);
        Offer("Adapter", ["Core"], ["Adapter"]);
        Offer("Renderer", ["Core"], ["Renderer"]);
        var catalog = ManifestCatalog.DirectoryCatalog(dir);
        var graph = catalog.Resolve([catalog.Find("Adapter"), catalog.Find("Renderer"), catalog.Find("Core")]);
        Assert.Equal(3, graph.Providers.Count);
        Assert.Equal(3, graph.Items.Count);
        new ManifestPlan(Project, graph).Commit();
        Assert.Contains("Core.dll", File.ReadAllText(Project));
        var reverse = catalog.Resolve([catalog.Find("Renderer"), catalog.Find("Adapter")]);
        Assert.Null(new ManifestPlan(Project, reverse).Commit());
        Assert.Single(Directory.GetFiles(dir, "*.bak"));
    }

    [Fact]
    public void ConflictAcrossRootsStopsBeforeAnyWriteEvenWithUpdate()
    {
        Write("Consumer.csproj", "<Project/>");
        Offer("A", staged:["First"], packages:["<PackageReference Include='P' Version='1'/>"]);
        Offer("B", packages:["<PackageReference Include='P' Version='2'/>"]);
        var catalog = ManifestCatalog.DirectoryCatalog(dir);
        var options = new ManifestArguments(["--update"], [], ["--update"]);
        Assert.Throws<InvalidDataException>(() => options.Apply(Project,
            catalog.Resolve([catalog.Find("A"), catalog.Find("B")])));
        Assert.Equal("<Project/>", File.ReadAllText(Project));
        Assert.Empty(Directory.GetFiles(dir, "*.bak"));
    }

    public void Dispose() => Directory.Delete(dir,true);
}
