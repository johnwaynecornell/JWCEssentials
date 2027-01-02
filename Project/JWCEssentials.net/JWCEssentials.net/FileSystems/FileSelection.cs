namespace JWCEssentials.net.FileSystems;

public enum FilePickerMode { Open, Save }
[Flags]
public enum FileEntryKind { File = 1, Directory = 2 }
public enum FileSelectionStatus { Accepted, Directory, Rejected }
public sealed record FileSelectionResult(FileSelectionStatus Status, string? Path = null, string? Error = null);
public sealed record FileSelectionOptions(FilePickerMode Mode, IReadOnlyList<string>? Extensions = null,
    string? DefaultExtension = null, bool AllowExisting = false)
{
    public FileEntryKind EligibleEntries { get; init; } = FileEntryKind.File;
    public bool AllowMultiple { get; init; }
    public bool IsEligible(FileSystemEntry entry) => entry.IsDirectory
        ? EligibleEntries.HasFlag(FileEntryKind.Directory)
        : EligibleEntries.HasFlag(FileEntryKind.File) && Matches(entry.Path);
    public string? PolicyError =>
        Mode is not (FilePickerMode.Open or FilePickerMode.Save) ? "Unknown selection mode." :
        EligibleEntries == 0 || (EligibleEntries & ~(FileEntryKind.File | FileEntryKind.Directory)) != 0 ? "Invalid entry eligibility." :
        Mode == FilePickerMode.Save && (AllowMultiple || EligibleEntries != FileEntryKind.File) ? "Save requires a single file destination." :
        DefaultExtension is { Length: > 0 } suffix && suffix.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ? "Invalid default extension." : null;
    public bool Matches(string path) => Extensions is null || Extensions.Count == 0 ||
        Extensions.Any(e => string.Equals(System.IO.Path.GetExtension(path), NormalizeExtension(e), StringComparison.OrdinalIgnoreCase));
    internal static string NormalizeExtension(string value) => value.StartsWith('.') ? value : "." + value;
}

/// <summary>Selection only: never creates, opens for writing, or truncates a destination.
/// The actual operation must recheck all conditions, including overwrite policy.</summary>
public sealed record FileSelectionsResult(FileSelectionStatus Status, IReadOnlyList<string> Paths, string? Error = null);

public static class FileSelection
{
    /// <summary>Validate the entire proposal, preserving first occurrence order and lexical path identity.
    /// Directory navigation is not acceptance. Duplicates are counted once.</summary>
    public static FileSelectionsResult ValidateMany(IFileSystem fs, string directory, IEnumerable<string> inputs, FileSelectionOptions options)
    {
        if (options.PolicyError is { } policyError) return new(FileSelectionStatus.Rejected, [], policyError);
        var paths = new List<string>();
        var seen = new HashSet<string>(fs.PathComparer);
        foreach (var input in inputs)
        {
            var result = Validate(fs, directory, input, options);
            if (result.Status != FileSelectionStatus.Accepted)
                return new(FileSelectionStatus.Rejected, [], $"{input}: {result.Error ?? "Entry is not eligible."}");
            if (seen.Add(result.Path!)) paths.Add(result.Path!);
        }
        if (paths.Count == 0 || (!options.AllowMultiple && paths.Count != 1))
            return new(FileSelectionStatus.Rejected, [], paths.Count == 0 ? "Choose at least one entry." : "Choose only one entry.");
        return new(FileSelectionStatus.Accepted, paths.AsReadOnly());
    }

    public static FileSelectionResult Validate(IFileSystem fs, string directory, string input, FileSelectionOptions options)
    {
        try
        {
            if (options.PolicyError is { } error) return new(FileSelectionStatus.Rejected, Error: error);
            string path = fs.ResolvePath(input, directory);
            var entry = fs.GetEntry(path);
            if (entry?.IsDirectory == true)
                return new(options.Mode == FilePickerMode.Open && options.IsEligible(entry)
                    ? FileSelectionStatus.Accepted : FileSelectionStatus.Directory, path);
            if (!options.EligibleEntries.HasFlag(FileEntryKind.File))
                return new(FileSelectionStatus.Rejected, Error: "Choose an existing directory.");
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
