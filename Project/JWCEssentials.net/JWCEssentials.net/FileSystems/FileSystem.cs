namespace JWCEssentials.net.FileSystems;

/// <summary>Lexical path identity, independent of its presentation. Links are not resolved.</summary>
public sealed record FileSystemEntry(string Path, string Name, bool IsDirectory, bool IsLink, bool IsHidden);

public interface IFileSystem
{
    StringComparer PathComparer { get; }
    string ResolvePath(string path, string baseDirectory);
    string? GetParent(string path);
    IReadOnlyList<string> GetRoots();
    string HomeDirectory { get; }
    IReadOnlyList<FileSystemEntry> ReadDirectory(string path, CancellationToken cancellation = default);
    FileSystemEntry? GetEntry(string path);
}

/// <summary>Managed discovery. Missing entries and failed directory enumeration are distinct.</summary>
public sealed class FileSystem : IFileSystem
{
    public StringComparer PathComparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    public string HomeDirectory => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    public string ResolvePath(string path, string baseDirectory)
    {
        if (string.IsNullOrEmpty(path)) throw new ArgumentException("A path is required.", nameof(path));
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path, baseDirectory));
    }
    public string? GetParent(string path) => Directory.GetParent(path)?.FullName;
    public IReadOnlyList<string> GetRoots() => Array.AsReadOnly(OperatingSystem.IsWindows()
        ? DriveInfo.GetDrives().Select(d => d.RootDirectory.FullName).ToArray() : new[] { "/" });
    public FileSystemEntry? GetEntry(string path)
    {
        try { return Describe(path, File.GetAttributes(path)); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }
    private static FileSystemEntry Describe(string path, FileAttributes attributes)
    {
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        return new(path, name.Length == 0 ? path : name,
            attributes.HasFlag(FileAttributes.Directory), attributes.HasFlag(FileAttributes.ReparsePoint),
            attributes.HasFlag(FileAttributes.Hidden) || (!OperatingSystem.IsWindows() && name.StartsWith('.')));
    }
    public IReadOnlyList<FileSystemEntry> ReadDirectory(string path, CancellationToken cancellation = default)
    {
        var result = new List<FileSystemEntry>();
        foreach (var info in new DirectoryInfo(path).EnumerateFileSystemInfos())
        {
            cancellation.ThrowIfCancellationRequested();
            result.Add(Describe(info.FullName, info.Attributes));
        }
        cancellation.ThrowIfCancellationRequested();
        return result.AsReadOnly();
    }
}
