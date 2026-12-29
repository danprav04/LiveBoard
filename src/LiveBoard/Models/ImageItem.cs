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

public readonly record struct ImageZoomState(double Scale, double CenterX = 0.5, double CenterY = 0.5)
{
    public const double MinZoomedScale = 1.02;

    public bool IsZoomed => Scale > MinZoomedScale;

    public static ImageZoomState? Capture(
        double scale,
        double translateX,
        double translateY,
        double hostWidth,
        double hostHeight)
    {
        if (scale <= MinZoomedScale || hostWidth <= 0 || hostHeight <= 0)
        {
            return null;
        }

        double centerX = (hostWidth * 0.5 - translateX) / (hostWidth * scale);
        double centerY = (hostHeight * 0.5 - translateY) / (hostHeight * scale);
        return new ImageZoomState(
            scale,
            Math.Clamp(centerX, 0.0, 1.0),
            Math.Clamp(centerY, 0.0, 1.0));
    }

    public (double TranslateX, double TranslateY) ComputeTranslate(double hostWidth, double hostHeight)
    {
        if (!IsZoomed || hostWidth <= 0 || hostHeight <= 0)
        {
            return (0.0, 0.0);
        }

        double minX = hostWidth - hostWidth * Scale;
        double minY = hostHeight - hostHeight * Scale;
        double tx = hostWidth * 0.5 - CenterX * hostWidth * Scale;
        double ty = hostHeight * 0.5 - CenterY * hostHeight * Scale;
        return (Math.Clamp(tx, minX, 0.0), Math.Clamp(ty, minY, 0.0));
    }
}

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

public enum DefaultFolderChangeKind
{
    Added = 0,
    Modified = 1,
    Renamed = 2
}

public sealed record FolderChangeNotification(
    string FolderPath,
    string ImagePath,
    string FolderDisplayName,
    string RelativeFolderPath,
    string FileName,
    string Headline,
    int ChangeCount);
