using System.Windows.Media.Imaging;

namespace LiveBoard.Models;

public sealed record ImageItem(
    string FullPath,
    string FileName,
    string RelativePath,
    long FileSize,
    DateTime LastWriteTimeUtc)
{
    public bool HasSameStamp(ImageItem other) =>
        string.Equals(FullPath, other.FullPath, StringComparison.OrdinalIgnoreCase) &&
        FileSize == other.FileSize &&
        LastWriteTimeUtc == other.LastWriteTimeUtc;

    public ThumbnailCacheKey ToThumbnailKey() =>
        new(FullPath, FileSize, LastWriteTimeUtc.Ticks);
}

public readonly record struct ThumbnailCacheKey(string FullPath, long FileSize, long LastWriteTimeTicks);

public sealed record LoadedImageResult(
    BitmapSource? Image,
    int PixelWidth,
    int PixelHeight,
    long FileSize,
    DateTime LastWriteTimeUtc,
    string? ErrorMessage = null,
    bool IsCodecMissing = false,
    bool FileDisappeared = false)
{
    public bool IsSuccess => Image is not null;
}

public sealed record FolderSnapshotEventArgs(
    FolderSnapshotKind Kind,
    string RootFolder,
    IReadOnlyList<ImageItem> Items,
    IReadOnlyList<ImageItem> Added,
    IReadOnlyList<ImageItem> Modified,
    IReadOnlyList<string> DeletedPaths,
    IReadOnlyDictionary<string, string> RenamedPaths);
