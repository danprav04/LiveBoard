using System.IO;
using LiveBoard.Models;

namespace LiveBoard.Services;

public sealed class FolderWatcherService : IDisposable
{
    private readonly TimeSpan _reconcileInterval;
    private readonly object _stateLock = new();
    private readonly Dictionary<string, ImageItem> _knownItems = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _pendingRenamesNewToOld = new(StringComparer.OrdinalIgnoreCase);

    private CancellationTokenSource? _sessionCts;
    private FileSystemWatcher? _watcher;
    private Task? _backgroundLoop;
    private readonly SemaphoreSlim _scanGate = new(1, 1);
    private readonly SemaphoreSlim _wakeSignal = new(0, 1);

    private string? _rootFolder;
    private bool _watchSubfolders;
    private SortMode _sortMode = SortMode.Name;
    private volatile bool _needsWatcherRecreate;
    private bool _hasInitialScan;
    private int _sessionId;
    private bool _disposed;

    public FolderWatcherService(TimeSpan? reconcileInterval = null)
    {
        _reconcileInterval = reconcileInterval ?? TimeSpan.FromMilliseconds(1500);
    }

    public event EventHandler<FolderSnapshotEventArgs>? SnapshotUpdated;

    public string? CurrentFolder
    {
        get
        {
            lock (_stateLock) return _rootFolder;
        }
    }

    public bool WatchSubfolders
    {
        get
        {
            lock (_stateLock) return _watchSubfolders;
        }
    }

    public SortMode SortMode
    {
        get
        {
            lock (_stateLock) return _sortMode;
        }
    }

    public void StartWatching(string folderPath, bool watchSubfolders, SortMode sortMode)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(FolderWatcherService));

        string normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folderPath));
        StopWatchingInternal();

        var cts = new CancellationTokenSource();
        int mySession;
        lock (_stateLock)
        {
            _sessionId++;
            mySession = _sessionId;
            _rootFolder = normalized;
            _watchSubfolders = watchSubfolders;
            _sortMode = sortMode;
            _knownItems.Clear();
            _pendingRenamesNewToOld.Clear();
            _hasInitialScan = false;
            _needsWatcherRecreate = false;
            _sessionCts = cts;
        }

        TryAttachWatcher(normalized, watchSubfolders, mySession);

        _backgroundLoop = Task.Run(() => RunHybridLoopAsync(mySession, normalized, watchSubfolders, cts.Token));
    }

    public void StopWatching()
    {
        StopWatchingInternal();
    }

    public void UpdateSortMode(SortMode sortMode)
    {
        FolderSnapshotEventArgs? args = null;
        lock (_stateLock)
        {
            if (_sortMode == sortMode) return;
            _sortMode = sortMode;

            if (_rootFolder is not null && _hasInitialScan)
            {
                var sorted = _knownItems.Values.ToList();
                sorted.Sort(ImageItemComparer.ForMode(_sortMode));
                args = new FolderSnapshotEventArgs(
                    Kind: FolderSnapshotKind.Update,
                    RootFolder: _rootFolder,
                    Items: sorted,
                    Added: Array.Empty<ImageItem>(),
                    Modified: Array.Empty<ImageItem>(),
                    DeletedPaths: Array.Empty<string>(),
                    RenamedPaths: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
            }
        }

        if (args is not null)
        {
            SnapshotUpdated?.Invoke(this, args);
        }
    }

    public void RequestImmediateScan()
    {
        SignalWake();
    }

    private void StopWatchingInternal()
    {
        CancellationTokenSource? cts;
        FileSystemWatcher? watcher;
        lock (_stateLock)
        {
            _sessionId++;
            cts = _sessionCts;
            _sessionCts = null;
            watcher = _watcher;
            _watcher = null;
            _rootFolder = null;
            _knownItems.Clear();
            _pendingRenamesNewToOld.Clear();
            _hasInitialScan = false;
            _needsWatcherRecreate = false;
        }

        DisposeWatcher(watcher);
        if (cts is not null)
        {
            try { cts.Cancel(); } catch { }
            cts.Dispose();
        }
    }

    private void TryAttachWatcher(string rootFolder, bool watchSubfolders, int sessionId)
    {
        if (!Directory.Exists(rootFolder))
        {
            _needsWatcherRecreate = true;
            return;
        }

        FileSystemWatcher? created = null;
        try
        {
            created = new FileSystemWatcher(rootFolder)
            {
                IncludeSubdirectories = watchSubfolders,
                NotifyFilter =
                    NotifyFilters.FileName |
                    NotifyFilters.DirectoryName |
                    NotifyFilters.LastWrite |
                    NotifyFilters.Size |
                    NotifyFilters.Attributes,
                InternalBufferSize = 65536,
                Filter = "*"
            };

            created.Created += (_, e) => OnFsEvent(sessionId, e.FullPath);
            created.Changed += (_, e) => OnFsEvent(sessionId, e.FullPath);
            created.Deleted += (_, e) => OnFsEvent(sessionId, e.FullPath);
            created.Renamed += (_, e) => OnFsRenamed(sessionId, e.OldFullPath, e.FullPath);
            created.Error += (_, _) =>
            {
                if (!IsCurrentSession(sessionId)) return;
                _needsWatcherRecreate = true;
                SignalWake();
            };

            created.EnableRaisingEvents = true;

            FileSystemWatcher? oldWatcher = null;
            lock (_stateLock)
            {
                if (_sessionId != sessionId)
                {
                    oldWatcher = created;
                }
                else
                {
                    oldWatcher = _watcher;
                    _watcher = created;
                    _needsWatcherRecreate = false;
                }
            }

            DisposeWatcher(oldWatcher);
        }
        catch
        {
            DisposeWatcher(created);
            _needsWatcherRecreate = true;
        }
    }

    private void OnFsEvent(int sessionId, string fullPath)
    {
        if (!IsCurrentSession(sessionId)) return;
        // Wake even on directory changes or renames when watching subfolders.
        SignalWake();
    }

    private void OnFsRenamed(int sessionId, string oldFullPath, string newFullPath)
    {
        if (!IsCurrentSession(sessionId)) return;

        lock (_stateLock)
        {
            if (_sessionId != sessionId || _rootFolder is null) return;
            if (FileFilter.IsSupportedImagePath(_rootFolder, newFullPath))
            {
                // Preserve original path across chained renames within a single coalesce window.
                if (_pendingRenamesNewToOld.TryGetValue(oldFullPath, out string? earlierOld))
                {
                    _pendingRenamesNewToOld.Remove(oldFullPath);
                    _pendingRenamesNewToOld[newFullPath] = earlierOld;
                }
                else
                {
                    _pendingRenamesNewToOld[newFullPath] = oldFullPath;
                }
            }
        }

        SignalWake();
    }

    private bool IsCurrentSession(int sessionId)
    {
        lock (_stateLock)
        {
            return !_disposed && _sessionId == sessionId;
        }
    }

    private void SignalWake()
    {
        if (_wakeSignal.CurrentCount == 0)
        {
            try
            {
                _wakeSignal.Release();
            }
            catch (SemaphoreFullException)
            {
            }
        }
    }

    private async Task RunHybridLoopAsync(int sessionId, string rootFolder, bool watchSubfolders, CancellationToken ct)
    {
        // Initial baseline scan runs immediately.
        await ReconcileAsync(sessionId, rootFolder, watchSubfolders, ct).ConfigureAwait(false);

        while (!ct.IsCancellationRequested && IsCurrentSession(sessionId))
        {
            bool signaled;
            try
            {
                signaled = await _wakeSignal.WaitAsync(_reconcileInterval, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            if (ct.IsCancellationRequested || !IsCurrentSession(sessionId))
            {
                break;
            }

            if (signaled)
            {
                // Brief coalesce delay so burst writes/renames produce a single crisp update.
                try
                {
                    await Task.Delay(35, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                // Drain any duplicate signal queued during the coalesce delay.
                while (_wakeSignal.CurrentCount > 0)
                {
                    _wakeSignal.Wait(0);
                }
            }

            if (_needsWatcherRecreate)
            {
                TryAttachWatcher(rootFolder, watchSubfolders, sessionId);
            }

            await ReconcileAsync(sessionId, rootFolder, watchSubfolders, ct).ConfigureAwait(false);
        }
    }

    private async Task ReconcileAsync(int sessionId, string rootFolder, bool watchSubfolders, CancellationToken ct)
    {
        await _scanGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (ct.IsCancellationRequested || !IsCurrentSession(sessionId)) return;

            var discovered = ScanDirectory(rootFolder, watchSubfolders, ct);
            FolderSnapshotEventArgs? eventArgs = null;

            lock (_stateLock)
            {
                if (_sessionId != sessionId) return;

                var added = new List<ImageItem>();
                var modified = new List<ImageItem>();
                var deletedPaths = new List<string>();
                var renamedMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                // Match renames first so a renamed active slide stays selected smoothly.
                var handledNewPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var handledOldPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                if (_pendingRenamesNewToOld.Count > 0)
                {
                    foreach (var (newPath, oldPath) in _pendingRenamesNewToOld)
                    {
                        if (discovered.ContainsKey(newPath) &&
                            _knownItems.ContainsKey(oldPath) &&
                            !discovered.ContainsKey(oldPath))
                        {
                            renamedMap[oldPath] = newPath;
                            handledNewPaths.Add(newPath);
                            handledOldPaths.Add(oldPath);
                        }
                    }

                    _pendingRenamesNewToOld.Clear();
                }

                foreach (var (path, item) in discovered)
                {
                    if (!_knownItems.TryGetValue(path, out var previous))
                    {
                        if (!handledNewPaths.Contains(path))
                        {
                            added.Add(item);
                        }
                        else if (renamedMap.Values.Contains(path, StringComparer.OrdinalIgnoreCase))
                        {
                            string oldPath = renamedMap.First(kvp =>
                                string.Equals(kvp.Value, path, StringComparison.OrdinalIgnoreCase)).Key;
                            if (_knownItems.TryGetValue(oldPath, out var oldItem) &&
                                (oldItem.FileSize != item.FileSize || oldItem.LastWriteTimeUtc != item.LastWriteTimeUtc))
                            {
                                modified.Add(item);
                            }
                        }
                    }
                    else if (!previous.HasSameStamp(item))
                    {
                        modified.Add(item);
                    }
                }

                foreach (var oldPath in _knownItems.Keys)
                {
                    if (!discovered.ContainsKey(oldPath) && !handledOldPaths.Contains(oldPath))
                    {
                        deletedPaths.Add(oldPath);
                    }
                }

                bool isInitial = !_hasInitialScan;
                bool hasChanges = added.Count > 0 || modified.Count > 0 || deletedPaths.Count > 0 || renamedMap.Count > 0;

                if (isInitial || hasChanges)
                {
                    _knownItems.Clear();
                    foreach (var (k, v) in discovered)
                    {
                        _knownItems[k] = v;
                    }

                    _hasInitialScan = true;
                    var comparer = ImageItemComparer.ForMode(_sortMode);
                    var sorted = discovered.Values.ToList();
                    sorted.Sort(comparer);
                    added.Sort(comparer);
                    modified.Sort(comparer);

                    eventArgs = new FolderSnapshotEventArgs(
                        Kind: isInitial ? FolderSnapshotKind.Initial : FolderSnapshotKind.Update,
                        RootFolder: rootFolder,
                        Items: sorted,
                        Added: isInitial ? Array.Empty<ImageItem>() : added,
                        Modified: isInitial ? Array.Empty<ImageItem>() : modified,
                        DeletedPaths: isInitial ? Array.Empty<string>() : deletedPaths,
                        RenamedPaths: isInitial
                            ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                            : renamedMap);
                }
            }

            if (eventArgs is not null && !ct.IsCancellationRequested)
            {
                SnapshotUpdated?.Invoke(this, eventArgs);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            _scanGate.Release();
        }
    }

    private static Dictionary<string, ImageItem> ScanDirectory(string rootFolder, bool watchSubfolders, CancellationToken ct)
    {
        var result = new Dictionary<string, ImageItem>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(rootFolder))
        {
            return result;
        }

        var enumOptions = new EnumerationOptions
        {
            RecurseSubdirectories = watchSubfolders,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
            ReturnSpecialDirectories = false
        };

        try
        {
            foreach (string path in Directory.EnumerateFiles(rootFolder, "*", enumOptions))
            {
                ct.ThrowIfCancellationRequested();
                if (FileFilter.TryBuildImageItem(rootFolder, path, out var item) && item is not null)
                {
                    result[item.FullPath] = item;
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Keep whatever items were already safely enumerated if a cloud folder flickers.
        }

        return result;
    }

    private static void DisposeWatcher(FileSystemWatcher? watcher)
    {
        if (watcher is null) return;
        try
        {
            watcher.EnableRaisingEvents = false;
            watcher.Dispose();
        }
        catch
        {
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopWatchingInternal();
        _wakeSignal.Dispose();
        _scanGate.Dispose();
    }
}
