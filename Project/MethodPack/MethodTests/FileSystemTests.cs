using JWCEssentials.net.FileSystems;
using Xunit;

namespace MethodTests;

public sealed class FileSystemTests
{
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
        try
        {
            var fs = new DelayedFileSystem();
            using var nav = new FileSystemNavigation(fs,root);
            var old = nav.NavigateAsync("slow");
            Assert.True(fs.Started.Wait(TimeSpan.FromSeconds(5)));
            Assert.Equal(NavigationStatus.Accepted,(await nav.NavigateAsync(root)).Status);
            fs.Release.Set();
            Assert.Equal(NavigationStatus.Obsolete,(await old).Status);
            Assert.Equal(root,nav.Current!.Path);
            fs.Started.Reset(); fs.Release.Reset();
            var closing = nav.NavigateAsync("slow");
            Assert.True(fs.Started.Wait(TimeSpan.FromSeconds(5)));
            nav.Dispose();
            fs.Release.Set();
            Assert.Equal(NavigationStatus.Obsolete,(await closing).Status);
        }
        finally { Directory.Delete(root,true); }
    }

    private sealed class DelayedFileSystem : IFileSystem
    {
        private readonly FileSystem inner = new();
        public ManualResetEventSlim Started { get; } = new();
        public ManualResetEventSlim Release { get; } = new();
        public StringComparer PathComparer => inner.PathComparer;
        public string HomeDirectory => inner.HomeDirectory;
        public string ResolvePath(string path,string basis) => inner.ResolvePath(path,basis);
        public string? GetParent(string path) => inner.GetParent(path);
        public IReadOnlyList<string> GetRoots() => inner.GetRoots();
        public FileSystemEntry? GetEntry(string path) => inner.GetEntry(path);
        public IReadOnlyList<FileSystemEntry> ReadDirectory(string path,CancellationToken cancellation = default)
        {
            if (Path.GetFileName(path) == "slow") { Started.Set(); Release.Wait(TimeSpan.FromSeconds(10)); return []; }
            return inner.ReadDirectory(path,cancellation);
        }
    }
}
