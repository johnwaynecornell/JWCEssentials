using JWCEssentials.net.FileSystems;
using Xunit;

namespace MethodTests;

public sealed class FileSystemTests
{
    [Fact]
    public void CollectionSelectionIsAtomicOrderedAndPolicyDriven()
    {
        var fs = new FileSystem();
        string root = Directory.CreateTempSubdirectory("selection-policies-").FullName;
        try
        {
            string a = Path.Combine(root, "a.png"), b = Path.Combine(root, "b.txt");
            File.WriteAllText(a, ""); File.WriteAllText(b, "");
            string child = Directory.CreateDirectory(Path.Combine(root, "child")).FullName;
            var single = new FileSelectionOptions(FilePickerMode.Open, [".png"]);
            var directories = single with { EligibleEntries = FileEntryKind.Directory };
            var mixed = single with { EligibleEntries = FileEntryKind.Directory | FileEntryKind.File, AllowMultiple = true };
            Assert.Equal(FileSelectionStatus.Directory, FileSelection.Validate(fs, root, ".", single).Status);
            Assert.Equal(root, FileSelection.Validate(fs, root, ".", directories).Path);
            Assert.Equal(FileSelectionStatus.Accepted, FileSelection.Validate(fs, root, ".", directories).Status);
            Assert.Equal(FileSelectionStatus.Rejected, FileSelection.Validate(fs, root, a, directories).Status);
            var result = FileSelection.ValidateMany(fs, root, ["child", "a.png", ".", a], mixed);
            Assert.Equal(FileSelectionStatus.Accepted, result.Status);
            Assert.Equal(new[] { child, a, root }, result.Paths);
            Assert.Equal(new[] { a }, FileSelection.ValidateMany(fs, root, ["a.png", a], single).Paths);
            foreach (var (paths, policy) in new (string[], FileSelectionOptions)[]
            {
                ([], mixed), (["a.png", "missing"], mixed), (["a.png", "b.txt"], mixed),
                ([".", "child"], directories), (["."], single),
                (["a.png"], single with { Mode = FilePickerMode.Save, AllowMultiple = true }),
                (["a.png"], single with { Mode = FilePickerMode.Save, EligibleEntries = FileEntryKind.Directory }),
                (["a.png"], single with { EligibleEntries = (FileEntryKind)8 })
            })
            {
                var rejected = FileSelection.ValidateMany(fs, root, paths, policy);
                Assert.Equal(FileSelectionStatus.Rejected, rejected.Status);
                Assert.Empty(rejected.Paths);
                Assert.NotNull(rejected.Error);
            }
            Assert.Equal(new[] { root, child }, FileSelection.ValidateMany(fs, root, [".", "child"],
                directories with { AllowMultiple = true }).Paths);
            Assert.Equal(FileSelectionStatus.Rejected, FileSelection.Validate(fs, root, a, new(FilePickerMode.Save)).Status);
            Assert.Equal(FileSelectionStatus.Accepted, FileSelection.Validate(fs, root, a, new(FilePickerMode.Save, AllowExisting: true)).Status);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task HistoryAndSelectionPreserveAcceptedLocation()
    {
        var fs = new FileSystem();
        string root = Directory.CreateTempSubdirectory("newage-picker-").FullName;
        try
        {
            string a = Directory.CreateDirectory(Path.Combine(root, "é space")).FullName;
            string b = Directory.CreateDirectory(Path.Combine(root, "empty")).FullName;
            File.WriteAllText(Path.Combine(a, "a.JSON"), "test");
            if (!OperatingSystem.IsWindows()) File.WriteAllText(Path.Combine(a, "back\\slash"), "test");
            Assert.Contains(fs.GetRoots(), r => fs.PathComparer.Equals(r, Path.GetPathRoot(root)));
            Assert.Null(fs.GetParent(Path.GetPathRoot(root)!));
            using var nav = new FileSystemNavigation(fs, root);
            Assert.Equal(NavigationStatus.Accepted, (await nav.NavigateAsync(root)).Status);
            Assert.Equal(a, (await nav.NavigateAsync("é space")).Snapshot!.Path);
            Assert.Equal(NavigationStatus.Failed, (await nav.NavigateAsync("missing")).Status);
            Assert.Equal(a, nav.Current!.Path);
            Assert.Equal(NavigationStatus.Accepted, (await nav.RefreshAsync()).Status);
            Assert.Equal(root, (await nav.BackAsync()).Snapshot!.Path);
            Assert.Equal(a, (await nav.ForwardAsync()).Snapshot!.Path);
            Assert.Equal(root, (await nav.BackAsync()).Snapshot!.Path);
            Assert.Empty((await nav.NavigateAsync(b)).Snapshot!.Entries);
            Assert.False(nav.CanForward);
            Assert.Equal(FileSelectionStatus.Accepted, FileSelection.Validate(fs,a,"a.JSON",new(FilePickerMode.Open,[".json"])).Status);
            Assert.Equal(FileSelectionStatus.Rejected, FileSelection.Validate(fs,a,"missing",new(FilePickerMode.Open)).Status);
            Assert.Equal(FileSelectionStatus.Rejected, FileSelection.Validate(fs,a,"a.JSON",new(FilePickerMode.Save)).Status);
            var save = FileSelection.Validate(fs,a,"new",new(FilePickerMode.Save,[".json"],".json"));
            Assert.Equal(Path.Combine(a,"new.json"),save.Path);
            Assert.False(File.Exists(save.Path));
            Assert.Equal(FileSelectionStatus.Directory,FileSelection.Validate(fs,root,"empty",new(FilePickerMode.Open)).Status);
        }
        finally { Directory.Delete(root,true); }
    }

    [Fact]
    public void HiddenMetadataIncludesDotNamesOnEveryPlatform()
    {
        var fs = new FileSystem();
        string root = Directory.CreateTempSubdirectory("newage-hidden-").FullName;
        try
        {
            string dotDirectory = Directory.CreateDirectory(Path.Combine(root, ".settings")).FullName;
            string dotFile = Path.Combine(root, ".config");
            File.WriteAllText(dotFile, "");
            string normal = Directory.CreateDirectory(Path.Combine(root, "visible")).FullName;
            if (OperatingSystem.IsWindows())
            {
                // Dot names alone, without the Windows Hidden attribute, must still be hidden.
                foreach (var path in new[] { dotDirectory, dotFile })
                    File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.Hidden);
                string nativeHidden = Directory.CreateDirectory(Path.Combine(root, "native-hidden")).FullName;
                File.SetAttributes(nativeHidden, File.GetAttributes(nativeHidden) | FileAttributes.Hidden);
                Assert.True(fs.GetEntry(nativeHidden)!.IsHidden);
                Assert.Contains(fs.ReadDirectory(root), e => e.Path == nativeHidden && e.IsHidden);
            }
            Assert.True(fs.GetEntry(dotDirectory)!.IsHidden);
            Assert.True(fs.GetEntry(dotFile)!.IsHidden);
            Assert.False(fs.GetEntry(normal)!.IsHidden);
            var entries = fs.ReadDirectory(root);
            Assert.Contains(entries, e => e.Path == dotDirectory && e.IsDirectory && e.IsHidden);
            Assert.Contains(entries, e => e.Path == dotFile && !e.IsDirectory && e.IsHidden);
            Assert.Contains(entries, e => e.Path == normal && !e.IsHidden);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task ObsoleteAndDisposedDiscoveryCannotCommit()
    {
        string root = Directory.CreateTempSubdirectory("newage-nav-").FullName;
        var timeout = TimeSpan.FromSeconds(30);
        var fs = new DelayedFileSystem();
        try
        {
            using var nav = new FileSystemNavigation(fs,root);
            var old = nav.NavigateAsync("slow");
            // Yield the test runner's worker while waiting for the discovery worker to start.
            await fs.Slow.Started.Task.WaitAsync(timeout);
            Assert.Equal(NavigationStatus.Accepted,(await nav.NavigateAsync(root).WaitAsync(timeout)).Status);
            Assert.False(old.IsCompleted);
            fs.Slow.Release.TrySetResult();
            Assert.Equal(NavigationStatus.Obsolete,(await old.WaitAsync(timeout)).Status);
            Assert.Equal(root,nav.Current!.Path);
            Assert.False(nav.CanBack);
            Assert.False(nav.CanForward);

            var closing = nav.NavigateAsync("closing");
            await fs.Closing.Started.Task.WaitAsync(timeout);
            nav.Dispose();
            Assert.False(closing.IsCompleted);
            fs.Closing.Release.TrySetResult();
            Assert.Equal(NavigationStatus.Obsolete,(await closing.WaitAsync(timeout)).Status);
            Assert.Equal(root,nav.Current!.Path);
            Assert.False(nav.IsBusy);
        }
        finally
        {
            // Always unblock both simulated OS reads, even if an assertion or timeout fails.
            fs.Slow.Release.TrySetResult();
            fs.Closing.Release.TrySetResult();
            Directory.Delete(root,true);
        }
    }

    private sealed class ReadGate
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class DelayedFileSystem : IFileSystem
    {
        private readonly FileSystem inner = new();
        public ReadGate Slow { get; } = new();
        public ReadGate Closing { get; } = new();
        public StringComparer PathComparer => inner.PathComparer;
        public string HomeDirectory => inner.HomeDirectory;
        public string ResolvePath(string path,string basis) => inner.ResolvePath(path,basis);
        public string? GetParent(string path) => inner.GetParent(path);
        public IReadOnlyList<string> GetRoots() => inner.GetRoots();
        public FileSystemEntry? GetEntry(string path) => inner.GetEntry(path);
        public IReadOnlyList<FileSystemEntry> ReadDirectory(string path,CancellationToken cancellation = default)
        {
            var gate = Path.GetFileName(path) switch { "slow" => Slow, "closing" => Closing, _ => null };
            if (gate is null) return inner.ReadDirectory(path,cancellation);
            gate.Started.TrySetResult();
            // Simulate a synchronous OS read that cannot be interrupted by cancellation.
            // Only the test releases it; no timer can accidentally complete the read early.
            gate.Release.Task.GetAwaiter().GetResult();
            return [];
        }
    }
}
