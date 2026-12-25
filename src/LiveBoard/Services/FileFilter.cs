using System.IO;
using LiveBoard.Models;

namespace LiveBoard.Services;

public static class FileFilter
{
    public static readonly IReadOnlySet<string> SupportedExtensions =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".jpg",
            ".jpeg",
            ".png",
            ".webp"
        };

    public static readonly IReadOnlySet<string> IgnoredTempExtensions =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".tmp",
            ".part",
            ".crdownload"
        };

    public static bool IsSupportedExtension(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        string ext = Path.GetExtension(path);
        if (string.IsNullOrEmpty(ext)) return false;
        if (IgnoredTempExtensions.Contains(ext)) return false;
        return SupportedExtensions.Contains(ext);
    }

    public static bool IsSupportedImagePath(string rootFolder, string fullPath)
    {
        if (string.IsNullOrWhiteSpace(rootFolder) || string.IsNullOrWhiteSpace(fullPath))
        {
            return false;
        }

        string normalizedRoot;
        string normalizedFull;
        try
        {
            normalizedRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootFolder));
            normalizedFull = Path.GetFullPath(fullPath);
        }
        catch
        {
            return false;
        }

        if (!IsWithinRoot(normalizedRoot, normalizedFull))
        {
            return false;
        }

        string relative = Path.GetRelativePath(normalizedRoot, normalizedFull);
        if (string.IsNullOrWhiteSpace(relative) || relative == ".")
        {
            return false;
        }

        // Ignore dotfiles and any path residing inside a dot-prefixed subfolder.
        string[] segments = relative.Split(
            new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar },
            StringSplitOptions.RemoveEmptyEntries);

        foreach (string segment in segments)
        {
            if (segment.StartsWith('.'))
            {
                return false;
            }
        }

        return IsSupportedExtension(normalizedFull);
    }

    public static bool IsWithinRoot(string normalizedRoot, string normalizedFull)
    {
        if (normalizedFull.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
        {
            if (normalizedFull.Length == normalizedRoot.Length)
            {
                return false;
            }

            char next = normalizedFull[normalizedRoot.Length];
            return next == Path.DirectorySeparatorChar || next == Path.AltDirectorySeparatorChar;
        }

        return false;
    }

    public static bool TryBuildImageItem(string rootFolder, string fullPath, out ImageItem? item)
    {
        item = null;
        if (!IsSupportedImagePath(rootFolder, fullPath))
        {
            return false;
        }

        try
        {
            var info = new FileInfo(fullPath);
            return TryBuildImageItem(rootFolder, info, out item);
        }
        catch
        {
            return false;
        }
    }

    public static bool TryBuildImageItem(string rootFolder, FileInfo info, out ImageItem? item)
    {
        item = null;
        try
        {
            if (!info.Exists)
            {
                return false;
            }

            var attrs = info.Attributes;
            if ((attrs & (FileAttributes.Directory | FileAttributes.Hidden | FileAttributes.System)) != 0)
            {
                return false;
            }

            if (info.Length <= 0)
            {
                return false;
            }

            if (!IsSupportedImagePath(rootFolder, info.FullName))
            {
                return false;
            }

            // Ensure no parent directory *inside* rootFolder is hidden/system.
            string normalizedRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootFolder));
            string normalizedFull = Path.GetFullPath(info.FullName);
            string relative = Path.GetRelativePath(normalizedRoot, normalizedFull);

            string? dir = Path.GetDirectoryName(normalizedFull);
            while (!string.IsNullOrEmpty(dir) &&
                   !string.Equals(Path.TrimEndingDirectorySeparator(dir), normalizedRoot, StringComparison.OrdinalIgnoreCase))
            {
                var dirAttrs = File.GetAttributes(dir);
                if ((dirAttrs & (FileAttributes.Hidden | FileAttributes.System)) != 0)
                {
                    return false;
                }

                dir = Path.GetDirectoryName(dir);
            }

            item = new ImageItem(
                FullPath: normalizedFull,
                FileName: info.Name,
                RelativePath: relative,
                FileSize: info.Length,
                LastWriteTimeUtc: info.LastWriteTimeUtc);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
