using VSXml;
using Xunit;

namespace Manifest.Tests;

public sealed class LegacyProjectTests : IDisposable
{
    private readonly string directory = Directory.CreateTempSubdirectory("legacy project ").FullName;

    [Fact]
    public void MissingOptionalValuesAreNullAndReferencesCanBeAddedToEmptyProject()
    {
        var path = Path.Combine(directory, "test.csproj");
        Assert.Null(CSProj.Open(path));
        File.WriteAllText(path, "<Project />");
        var project = Assert.IsType<CSProj>(CSProj.Open(path));
        Assert.Null(project.GetPropertyValue("AssemblyName"));
        Assert.Null(project.GetReferences());
        Assert.True(project.AddMyReference("NewLib"));
        Assert.False(project.AddMyReference("NewLib"));
        Assert.Equal("NewLib", Assert.Single(project.ListReferences()));
    }

    [Fact]
    public void MissingRequiredReferenceIncludeIsReported()
    {
        var path = Path.Combine(directory, "invalid.csproj");
        File.WriteAllText(path, "<Project><ItemGroup><Reference /></ItemGroup></Project>");
        var project = Assert.IsType<CSProj>(CSProj.Open(path));
        Assert.Throws<InvalidDataException>(() => project.ListReferences().ToArray());
    }

    public void Dispose() => Directory.Delete(directory, true);
}
