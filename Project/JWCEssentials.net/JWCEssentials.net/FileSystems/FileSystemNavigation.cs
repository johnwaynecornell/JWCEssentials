namespace JWCEssentials.net.FileSystems;

public sealed record DirectorySnapshot(string Path, IReadOnlyList<FileSystemEntry> Entries);
public enum NavigationStatus { Accepted, Failed, Obsolete }
public sealed record NavigationResult(NavigationStatus Status, DirectorySnapshot? Snapshot = null, string? Error = null);

/// <summary>Latest-request-wins directory navigation. Only successful discovery commits location and history.
/// No callbacks are delivered on worker threads; callers publish completed results on their own thread.</summary>
public sealed class FileSystemNavigation : IDisposable
{
    private readonly object gate = new();
    private readonly IFileSystem fs;
    private readonly string initial;
    private readonly List<string> history = [];
    private int cursor = -1;
    private long generation;
    private bool disposed;
    private CancellationTokenSource? pending;
    private DirectorySnapshot? current;
    public FileSystemNavigation(IFileSystem fs, string initialDirectory)
    {
        this.fs = fs ?? throw new ArgumentNullException(nameof(fs));
        if (!Path.IsPathFullyQualified(initialDirectory)) throw new ArgumentException("An absolute initial directory is required.");
        initial = initialDirectory;
    }
    public DirectorySnapshot? Current { get { lock (gate) return current; } }
    public bool CanBack { get { lock (gate) return cursor > 0; } }
    public bool CanForward { get { lock (gate) return cursor + 1 < history.Count; } }
    public bool IsBusy { get { lock (gate) return pending is not null; } }
    public Task<NavigationResult> NavigateAsync(string path) => Start(path, 0);
    public Task<NavigationResult> BackAsync() => Start(null, -1);
    public Task<NavigationResult> ForwardAsync() => Start(null, 1);
    public Task<NavigationResult> RefreshAsync() => Start(null, 2);
    private Task<NavigationResult> Start(string? path, int action)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            string basis = current?.Path ?? initial;
            int target = action switch { -1 => cursor - 1, 1 => cursor + 1, _ => cursor };
            if ((action is -1 or 1) && (target < 0 || target >= history.Count))
                return Task.FromResult(new NavigationResult(NavigationStatus.Failed, Error: "No history in that direction."));
            path = action switch { -1 or 1 => history[target], 2 => basis, _ => path };
            long request = ++generation;
            pending?.Cancel();
            var cancellation = new CancellationTokenSource();
            pending = cancellation;
            return Task.Run(() =>
            {
                DirectorySnapshot? snapshot = null;
                string? error = null;
                try
                {
                    string resolved = fs.ResolvePath(path!, basis);
                    var entries = fs.ReadDirectory(resolved, cancellation.Token);
                    snapshot = new(resolved, Array.AsReadOnly(entries.ToArray()));
                }
                catch (Exception ex) { error = ex.Message; }
                lock (gate)
                {
                    try
                    {
                        if (disposed || request != generation) return new NavigationResult(NavigationStatus.Obsolete);
                        if (snapshot is null) return new NavigationResult(NavigationStatus.Failed, Error: error);
                        if (action is -1 or 1) cursor = target;
                        else if (cursor < 0 || (action == 0 && !fs.PathComparer.Equals(history[cursor], snapshot.Path)))
                        {
                            history.RemoveRange(cursor + 1, history.Count - cursor - 1);
                            history.Add(snapshot.Path);
                            cursor = history.Count - 1;
                        }
                        current = snapshot;
                        return new NavigationResult(NavigationStatus.Accepted, snapshot);
                    }
                    finally
                    {
                        if (ReferenceEquals(pending, cancellation)) pending = null;
                        cancellation.Dispose();
                    }
                }
            });
        }
    }
    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            ++generation;
            pending?.Cancel();
            pending = null;
        }
    }
}
