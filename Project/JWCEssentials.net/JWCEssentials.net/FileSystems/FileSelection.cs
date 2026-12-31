namespace JWCEssentials.net.FileSystems;

public enum FilePickerMode { Open, Save }
public enum FileSelectionStatus { Accepted, Directory, Rejected }
public sealed record FileSelectionResult(FileSelectionStatus Status, string? Path = null, string? Error = null);
public sealed record FileSelectionOptions(FilePickerMode Mode, IReadOnlyList<string>? Extensions = null,
    string? DefaultExtension = null, bool AllowExisting = false)
{
    public bool Matches(string path) => Extensions is null || Extensions.Count == 0 ||
        Extensions.Any(e => string.Equals(System.IO.Path.GetExtension(path), NormalizeExtension(e), StringComparison.OrdinalIgnoreCase));
    internal static string NormalizeExtension(string value) => value.StartsWith('.') ? value : "." + value;
}

/// <summary>Selection only: never creates, opens for writing, or truncates a destination.
/// The actual operation must recheck all conditions, including overwrite policy.</summary>
public static class FileSelection
{
    public static FileSelectionResult Validate(IFileSystem fs, string directory, string input, FileSelectionOptions options)
    {
        try
        {
            if (options.Mode is not (FilePickerMode.Open or FilePickerMode.Save))
                return new(FileSelectionStatus.Rejected, Error: "Unknown selection mode.");
            if (options.DefaultExtension is { Length: > 0 } suffix &&
                suffix.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                return new(FileSelectionStatus.Rejected, Error: "Invalid default extension.");
            string path = fs.ResolvePath(input, directory);
            var entry = fs.GetEntry(path);
            if (entry?.IsDirectory == true) return new(FileSelectionStatus.Directory, path);
            if (Path.EndsInDirectorySeparator(input)) return new(FileSelectionStatus.Rejected, Error: "Directory does not exist.");
            if (options.Mode == FilePickerMode.Save && options.DefaultExtension is { Length: > 0 } extension &&
                !Path.HasExtension(path))
            {
                path += FileSelectionOptions.NormalizeExtension(extension);
                entry = fs.GetEntry(path);
            }
            if (entry?.IsDirectory == true) return new(FileSelectionStatus.Rejected, Error: "Destination is a directory.");
            if (!options.Matches(path)) return new(FileSelectionStatus.Rejected, Error: "File does not match the selected filter.");
            if (options.Mode == FilePickerMode.Open && entry is null)
                return new(FileSelectionStatus.Rejected, Error: "File does not exist.");
            if (options.Mode == FilePickerMode.Save)
            {
                if (entry is not null && !options.AllowExisting)
                    return new(FileSelectionStatus.Rejected, Error: "Destination already exists.");
                if (Path.GetFileName(path).IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                    fs.GetParent(path) is not { } parent || fs.GetEntry(parent)?.IsDirectory != true)
                    return new(FileSelectionStatus.Rejected, Error: "Invalid destination or missing parent directory.");
            }
            return new(FileSelectionStatus.Accepted, path);
        }
        catch (Exception ex) { return new(FileSelectionStatus.Rejected, Error: ex.Message); }
    }
}
