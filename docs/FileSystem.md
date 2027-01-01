# Filesystem discovery and navigation

`JWCEssentials.net.FileSystems` is independent of Crystal and does not change the
process working directory. `FileSystem` is a managed implementation of the small
`IFileSystem` discovery contract. A path is lexical identity, not physical identity:
Windows uses ordinal-ignore-case comparison, Unix ordinal comparison. The host OS
interprets separators, drive roots and UNC paths; Unix backslashes remain filenames.
`GetRoots` returns actual roots; HomeDirectory is an independent shortcut.
`GetEntry` returns null for missing entries; other IO failures propagate.
`ReadDirectory` returns an immutable list of immediate entries (including hidden and
link metadata). Hidden means a native Hidden attribute or a dot-prefixed name,
including on Windows for portable workspace discovery. An empty list is a successful empty directory, not an error.
A link is not recursively followed during discovery.

## Headless example

```csharp
using JWCEssentials.net.FileSystems;

var fs = new FileSystem();
using var navigation = new FileSystemNavigation(fs, fs.HomeDirectory);
var result = await navigation.NavigateAsync(fs.HomeDirectory);
if (result.Status == NavigationStatus.Accepted)
{
    foreach (var entry in result.Snapshot!.Entries)
        Console.WriteLine($"{entry.Name} ({(entry.IsDirectory ? "directory" : "file")})");
}
else Console.WriteLine(result.Error);
```

Navigation commits a new read-only snapshot and history cursor only after successful
discovery. Back/Forward discover again; failure keeps the accepted location and
history. Refresh does not append; a new accepted destination after Back clears
forward history. Each request supersedes the previous request (including on disposal).
Cancellation is cooperative between entries; a blocked OS call may finish later,
but cannot publish an obsolete snapshot. No GUI callbacks run on a worker. A consumer
can await the result or poll the latest task on its own presentation thread.
Custom filesystem implementations must support concurrent discovery and return coherent
snapshots. No symlink resolution, access-control policy, or transactional filesystem is
implied.

`FileSelection.Validate` returns Accepted, Directory (navigate), or Rejected.
Open requires an existing eligible file; Save may add an optional extension and
defaults to rejecting an existing destination. The filter is case-insensitive by
explicit policy, independently of path identity. Save validates the existing parent
and filename but does not test writability by opening a file. A caller choosing
AllowExisting is responsible for its own overwrite policy. An accepted path is only a
proposal: recheck existence, access and overwrite policy at actual execution.
No file is created, truncated or changed by selection.

### Selection policy and collection validation

The existing `FileSelectionOptions(FilePickerMode.Open)` still identifies a
single file. Set `EligibleEntries` to `FileEntryKind.Directory` (or combine
`File | Directory`) and independently set `AllowMultiple`. Save remains a
single file destination; `PolicyError` reports unsupported combinations.
`IsEligible(entry)` applies extension filters only to files. Directories
remain navigable regardless of selection eligibility.

```csharp
var policy = new FileSelectionOptions(FilePickerMode.Open, [".png"])
{
    EligibleEntries = FileEntryKind.File | FileEntryKind.Directory,
    AllowMultiple = true
};
var result = FileSelection.ValidateMany(fs, currentDirectory,
    ["study.png", ".", "ornaments"], policy);
if (result.Status == FileSelectionStatus.Accepted)
    foreach (string path in result.Paths) Console.WriteLine(path);
```

Collection validation resolves every proposed path, validates the entire
collection, removes lexical duplicates using the filesystem's comparer and
returns the first-occurrence ordering. An invalid member rejects the whole
collection; no paths are returned. Cardinality is checked after duplicate
removal. No file is opened or written. `Validate` remains the individual path
offering: a noneligible existing directory returns the historical
`Directory` navigation status, an eligible directory returns `Accepted`.
`ValidateMany` treats navigation status as rejection, not partial success.
Dot names are ordinary filesystem names except that the picker supplies
synthetic navigation/choice rows; `"." ` resolves normally against the
explicit directory. Selection does not establish physical identity through
links or guarantee future availability.
