using System.Collections.Concurrent;
using System.Windows.Media.Imaging;
using LiveBoard.Models;

namespace LiveBoard.Services;

public sealed class ThumbnailCache : IDisposable
{
    private readonly ImageLoaderService _imageLoader;
    private readonly int _capacity;
    private readonly int _targetHeight;
    private readonly int _maxWidth;
    private readonly SemaphoreSlim _concurrencyGate;
    private readonly object _lruLock = new();
    private readonly Dictionary<ThumbnailCacheKey, LinkedListNode<LruEntry>> _map = new();
    private readonly LinkedList<LruEntry> _lru = new();
    private readonly ConcurrentDictionary<ThumbnailCacheKey, Task<BitmapSource?>> _inflight = new();
    private bool _disposed;

    private sealed record LruEntry(ThumbnailCacheKey Key, BitmapSource Bitmap);

    public ThumbnailCache(
        ImageLoaderService imageLoader,
        int capacity = 160,
        int targetHeight = 128,
        int maxWidth = 240,
        int maxConcurrency = 3)
    {
        _imageLoader = imageLoader;
        _capacity = Math.Max(1, capacity);
        _targetHeight = targetHeight;
        _maxWidth = maxWidth;
        _concurrencyGate = new SemaphoreSlim(Math.Max(1, maxConcurrency), Math.Max(1, maxConcurrency));
    }

    public int Count
    {
        get
        {
            lock (_lruLock)
            {
                return _map.Count;
            }
        }
    }

    public bool TryGetCached(ThumbnailCacheKey key, out BitmapSource? bitmap)
    {
        lock (_lruLock)
        {
            if (_map.TryGetValue(key, out var node))
            {
                _lru.Remove(node);
                _lru.AddFirst(node);
                bitmap = node.Value.Bitmap;
                return true;
            }
        }

        bitmap = null;
        return false;
    }

    public async Task<BitmapSource?> GetOrLoadAsync(ThumbnailCacheKey key, CancellationToken cancellationToken)
    {
        if (_disposed) return null;

        if (TryGetCached(key, out var cached))
        {
            return cached;
        }

        var task = _inflight.GetOrAdd(key, k => LoadCoreAsync(k));
        try
        {
            return await task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    private async Task<BitmapSource?> LoadCoreAsync(ThumbnailCacheKey key)
    {
        try
        {
            await _concurrencyGate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (_disposed) return null;
                if (TryGetCached(key, out var alreadyLoaded))
                {
                    return alreadyLoaded;
                }

                BitmapSource? bitmap = await _imageLoader
                    .LoadThumbnailAsync(key.FullPath, _targetHeight, _maxWidth, CancellationToken.None)
                    .ConfigureAwait(false);

                if (bitmap is not null && !_disposed)
                {
                    Store(key, bitmap);
                }

                return bitmap;
            }
            catch
            {
                return null;
            }
            finally
            {
                _concurrencyGate.Release();
            }
        }
        finally
        {
            _inflight.TryRemove(key, out _);
        }
    }

    private void Store(ThumbnailCacheKey key, BitmapSource bitmap)
    {
        lock (_lruLock)
        {
            if (_map.TryGetValue(key, out var existing))
            {
                _lru.Remove(existing);
                _lru.AddFirst(existing);
                return;
            }

            var node = new LinkedListNode<LruEntry>(new LruEntry(key, bitmap));
            _lru.AddFirst(node);
            _map[key] = node;

            while (_map.Count > _capacity && _lru.Last is not null)
            {
                var tail = _lru.Last;
                _lru.RemoveLast();
                _map.Remove(tail.Value.Key);
            }
        }
    }

    public void RemovePath(string fullPath)
    {
        lock (_lruLock)
        {
            List<ThumbnailCacheKey>? toRemove = null;
            foreach (var key in _map.Keys)
            {
                if (string.Equals(key.FullPath, fullPath, StringComparison.OrdinalIgnoreCase))
                {
                    (toRemove ??= new List<ThumbnailCacheKey>()).Add(key);
                }
            }

            if (toRemove is null) return;
            foreach (var key in toRemove)
            {
                if (_map.TryGetValue(key, out var node))
                {
                    _lru.Remove(node);
                    _map.Remove(key);
                }
            }
        }
    }

    public void Clear()
    {
        lock (_lruLock)
        {
            _map.Clear();
            _lru.Clear();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Clear();
        _concurrencyGate.Dispose();
    }
}
