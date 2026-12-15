using System.Diagnostics;
using System.Text.Json;
using VSXml;
using Xunit;

namespace Manifest.Tests;

public sealed class NativeTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("native fixtures ").FullName;
    public void Dispose() => Directory.Delete(dir, true);
    string Write(string name, string content)
    {
        var path = Path.Combine(dir, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    [Theory]
    [InlineData("../escape")]
    [InlineData("relative/../escape")]
    [InlineData("folder//x")]
    [InlineData("folder/./x")]
    [InlineData("C:/tools/a")]
    [InlineData("/a")]
    [InlineData(@"a\b")]
    [InlineData("a:stream")]
    [InlineData("a/NUL.dll")]
    [InlineData("x.")]
    [InlineData("")]
    public void RejectUnsafePaths(string path)
    {
        var file = Write("A.cs_proj.json", JsonSerializer.Serialize(new
            { name = "A", native = new { Windows = new { bin = new[] { path } } } }));
        Assert.Throws<InvalidDataException>(() => Offering.Read(file));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("""{"Windows":{"bin":"x"}}""")]
    [InlineData("""{"Linux":{"lib":[null]}}""")]
    [InlineData("""{"Linux":{"lib":[],"lib":[]}}""")]
    [InlineData("""{"Linux":{"libs":[]}}""")]
    [InlineData("""{"Other":{}}""")]
    public void RejectInvalidNative(string json)
    {
        var file = Write("A.cs_proj.json", """{"name":"A","native":""" + json + "}");
        Assert.Throws<InvalidDataException>(() => Offering.Read(file));
    }

    [Fact]
    public void MixedRootsPreserveProvenanceAndPlatformCase()
    {
        Write("A.cs_proj.json", """
            {"name":"A","native":{"Windows":{"optionalLib":["X.dll"]},"Linux":{"lib":["X","x","x"]}}}
            """);
        Write("B.cs_proj.json", """
            {"name":"B","include":["A"],"native":{"Windows":{"lib":["x.dll"],"bin":["x.dll"]}}}
            """);
        Write("C.cs_proj.json", """{"name":"C","include":["A"]}""");
        var catalog = ManifestCatalog.DirectoryCatalog(dir);
        var b = catalog.Find("B");
        var c = catalog.Find("C");
        Assert.Equal("undeclared", c.Native.Status("Windows"));
        Assert.Equal("unknownPlatform", b.Native.Status("Linux"));
        Assert.Empty(catalog.Resolve([c], direct: true).NativeRequirements);
        var requirements = catalog.Resolve([b, c]).NativeRequirements;
        Assert.Equal(4, requirements.Count);
        var shared = Assert.Single(requirements, r => r.Artifact is { Platform: "Windows", Surface: "lib" });
        Assert.False(shared.Artifact.Optional);
        Assert.Equal(["B", "A"], shared.Origins.Select(o => o.Name));
    }

    [Fact]
    public void ScanByMetadataWithNoDepsAndNoAggregateInference()
    {
        var name = typeof(Offering).Assembly.GetName().Name!;
        var file = Write("nested/renamed.dll", "");
        File.Copy(typeof(Offering).Assembly.Location, file, true);
        File.Copy(GetType().Assembly.Location, Path.Combine(dir, "Guest.dll"));
        Write("runtimes/linux-x64/native/lib.so", "\u007fELF");
        var manifest = JsonSerializer.Serialize(new { name = "Provider", myReferences = new[] { name } });
        Write(name + Offering.Suffix, manifest);
        Write("Bundle.cs_proj.json", JsonSerializer.Serialize(new
            { name = "Bundle", myReferences = new[] { name }, include = new[] { "Provider" } }));
        var app = ApplicationInspection.Scan(dir);
        Assert.Null(app.Dependencies);
        Assert.Contains(app.Files, f => f.Path == "nested/renamed.dll" && f.Assembly == name);
        Assert.Contains(app.Files, f => f.Kind == "elf");
        Assert.Equal("Provider", Assert.Single(app.Match(ManifestCatalog.DirectoryCatalog(dir))).Name);
        var catalog = ManifestCatalog.DirectoryCatalog(dir);
        catalog.Add(Write("other/" + name + Offering.Suffix, manifest));
        Assert.Throws<InvalidDataException>(() => app.Match(catalog));
    }

    [Fact]
    public void InspectLinkedAssembliesWithoutTraversingDirectoryLinks()
    {
        if (OperatingSystem.IsWindows()) return; // Creating links can require elevated privileges.
        var assembly = typeof(Offering).Assembly;
        File.CreateSymbolicLink(Path.Combine(dir, "linked.dll"), assembly.Location);
        File.CreateSymbolicLink(Path.Combine(dir, "missing.dll"), Path.Combine(dir, "absent"));
        Directory.CreateSymbolicLink(Path.Combine(dir, "cycle"), dir);
        var app = ApplicationInspection.Scan(dir);
        Assert.Equal(2, app.Files.Length);
        Assert.Equal(assembly.GetName().Name, app.Files[0].Assembly);
        Assert.Equal("brokenLink", app.Files[1].Kind);
    }

    [Fact]
    public void SelectDependencyMetadataWithoutTreatingItAsObservation()
    {
        Write("A.deps.json", """
            {
              "runtimeTarget":{"name":".NETCoreApp,Version=v10.0/linux-x64"},
              "targets":{".NETCoreApp,Version=v10.0/linux-x64":{
                "Example/1":{"runtimeTargets":{"runtimes/linux-x64/native/example.so":{"rid":"linux-x64","assetType":"native"}}}
              }},
              "libraries":{"Example/1":{"type":"package"}}
            }
            """);
        Write("B.deps.json", "{}");
        Assert.Throws<InvalidDataException>(() => ApplicationInspection.Scan(dir));
        var app = ApplicationInspection.Scan(dir, "A.deps.json");
        Assert.Equal("net10.0", app.Dependencies!.Framework);
        Assert.Equal("Example/1", Assert.Single(app.Dependencies.Packages));
        Assert.Equal("linux-x64", Assert.Single(app.Dependencies.Assets).Rid);
        Assert.DoesNotContain(app.Files, f => f.Path.EndsWith(".so"));
    }

    [Fact]
    public void VerifyForeignLaneAndRelativeCompanions()
    {
        var lane = new NativeLane(dir, "Debug", @"Windows\AMD64\msvc");
        var a = new NativeArtifact("Windows", "bin", "tools/helper.exe", false);
        Assert.Equal("unavailable", lane.Check(a).Status);
        Write("bin/Debug/Windows/AMD64/msvc/helper.exe", "");
        Assert.Equal("missing", lane.Check(a).Status);
        Write("bin/Debug/Windows/AMD64/msvc/tools/Helper.exe", "");
        Assert.Equal("found", lane.Check(a).Status);
        Assert.Throws<InvalidDataException>(() => new NativeLane(dir, "..", "Windows/AMD64/msvc"));
    }

    [Fact]
    public void NativeOnlyIsNonMutating()
    {
        var path = Write("Consumer.csproj", "<Project />");
        var file = Write("Native.cs_proj.json", """{"name":"Native","native":{"Linux":{},"Windows":{"bin":["helper.exe"]}}}""");
        var native = Offering.Read(file);
        Assert.Equal("empty", native.Native.Status("Linux"));
        Assert.False(new ManifestPlan(path, new ManifestCatalog().Resolve(native), false).Changed);
    }

    [Fact]
    public async Task CliDistinguishesObservedFromStagedAndReportsFailuresAsJson()
    {
        var assembly = typeof(Offering).Assembly;
        var name = assembly.GetName().Name!;
        var app = Directory.CreateDirectory(Path.Combine(dir, "app")).FullName;
        File.Copy(assembly.Location, Path.Combine(app, "renamed.dll"));
        Write("app/tools/helper.exe", "app copy");
        Write(name + Offering.Suffix, JsonSerializer.Serialize(new
            { name = "Owner", myReferences = new[] { name }, include = new[] { "Support" } }));
        Write("Support.cs_proj.json", """
            {"name":"Support","native":{"Windows":{"bin":["tools/helper.exe"],"optionalLib":["optional.dll"]}}}
            """);

        async Task<JsonElement> Run(int exit, params string[] args)
        {
            var output = await Query(exit, [.. args, "--ref-dir", dir, "--json"]);
            using var doc = JsonDocument.Parse(output);
            Assert.Equal(exit, doc.RootElement.GetProperty("exitCode").GetInt32());
            return doc.RootElement.Clone();
        }

        var direct = await Run(0, "inspect", app);
        Assert.Empty(direct.GetProperty("nativeRequirements").EnumerateArray());
        var composed = await Run(0, "inspect", app, "--recursive");
        Assert.Equal(2, composed.GetProperty("nativeRequirements").GetArrayLength());
        await Run(4, "check", "Owner", "--lane", "Linux/x86_64/gcc");
        await Run(5, "check", "--app", app);
        Directory.CreateDirectory(Path.Combine(dir, "bin/Debug/Windows/AMD64/msvc"));
        var missing = await Run(3, "check", "--app", app);
        var helper = missing.GetProperty("nativeRequirements")[0];
        Assert.Equal("tools/helper.exe", helper.GetProperty("applicationPaths")[0].GetString());
        Assert.Equal("missing", helper.GetProperty("status").GetString());
        Write("bin/Debug/Windows/AMD64/msvc/tools/Helper.exe", "staged copy");
        await Run(0, "check", "--app", app);
    }

    async Task<string> Query(int exit, params string[] args)
    {
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true };
        start.Environment["NewAge"] = dir;
        start.Environment["NewAge_Lane"] = "Windows/AMD64/msvc";
        start.Environment["NewAge_Config"] = "Debug";
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "newage_csproj.dll"));
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.Equal(exit, process.ExitCode);
        if (exit == 2) Assert.NotEmpty(await error);
        else Assert.Equal("", await error);
        return await output;
    }

    [Fact]
    public async Task CatalogCombinesFrameworksWithoutReconcilingManagedVersions()
    {
        foreach (var framework in new[] { "net8.0", "net10.0" })
        {
            foreach (var version in new[] { 1, 2 })
            {
                var name = "Provider" + version;
                Write($"DotNet/Libs/lib/Debug/{framework}/{name}.cs_proj.json", JsonSerializer.Serialize(new
                {
                    name, packageReferences = new[] { $"<PackageReference Include='Shared' Version='{version}.0.0' />" },
                    native = new { Windows = new { bin = new[] { "tools/my helper.exe", "missing.exe" } } }
                }));
            }
        }
        Write("bin/Debug/Windows/AMD64/msvc/tools/my helper.exe", "");
        Assert.Equal("missing.exe\ntools/my helper.exe\n", await Query(0, "natives", "--bare"));
        Assert.Equal("bin/Debug/Windows/AMD64/msvc/tools/my helper.exe\n",
            await Query(3, "check", "--all", "--bare"));
        using var report = JsonDocument.Parse(await Query(3, "check", "--all", "--json"));
        var files = report.RootElement.GetProperty("nativeRequirements");
        Assert.Equal(2, files.GetArrayLength());
        Assert.Equal(4, files[0].GetProperty("origins").GetArrayLength());
        Assert.Empty(await Query(2, "check", "--all", "Provider1"));
        Assert.Empty(await Query(2, "natives", "--bare", "--json"));
    }

    [Fact]
    public async Task BareNamesKeepCompanionDirectoriesAndCombineIdenticalPaths()
    {
        Write("Widget.cs_proj.json", """
            {"name":"Widget","native":{
                "Linux":{"lib":["libWidget.so","tools/shared"],"bin":["tools/shared"]},
                "Windows":{"lib":["Widget.dll"],"optionalBin":["tools/shared"]}
            }}
            """);
        Assert.Equal("Widget.dll\nlibWidget.so\ntools/shared\n",
            await Query(0, "natives", "--all-platforms", "--bare", "--ref-dir", dir));
        Assert.Equal("libWidget.so\ntools/shared\n",
            await Query(0, "natives", "Widget", "--platform", "Linux", "--bare", "--ref-dir", dir));
    }

    [Fact]
    public async Task BareInspectionListsAllRelativeFilesWithoutCatalogOrMetadataSelection()
    {
        var app = Directory.CreateDirectory(Path.Combine(dir, "guest app")).FullName;
        Write("guest app/B.deps.json", "{}");
        Write("guest app/A.deps.json", "{}");
        Write("guest app/runtimes/linux/native/helper tool", "");
        Write("guest app/settings.json", "{}");
        File.Copy(typeof(Offering).Assembly.Location, Path.Combine(app, "Guest.dll"));
        const string expected = "A.deps.json\nB.deps.json\nGuest.dll\nruntimes/linux/native/helper tool\nsettings.json\n";
        Assert.Equal(expected, await Query(0, "inspect", app, "--bare"));
        Assert.Equal(expected, await Query(0, "inspect", app, "--bare", "--recursive"));
        Assert.Empty(await Query(2, "inspect", app, "--bare", "--json"));
    }
}
