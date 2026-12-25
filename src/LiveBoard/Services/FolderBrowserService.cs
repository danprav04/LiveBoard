using System.IO;
using LiveBoard.Models;

namespace LiveBoard.Services;

public sealed class FolderBrowserService
{
    public bool HasVisibleSubfolders(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
        {
            return false;
        }

        try
        {
            foreach (string dir in Directory.EnumerateDirectories(folderPath, "*", TopLevelOptions))
            {
                string name = Path.GetFileName(dir);
                if (!string.IsNullOrEmpty(name) && !name.StartsWith('.'))
                {
                    return true;
                }
            }
        }
        catch
        {
        }

        return false;
    }

    public bool HasDirectSupportedImages(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
        {
            return false;
        }

        try
        {
            foreach (string file in Directory.EnumerateFiles(folderPath, "*", TopLevelOptions))
            {
                if (FileFilter.TryBuildImageItem(folderPath, file, out _))
                {
                    return true;
                }
            }
        }
        catch
        {
        }

        return false;
    }

    public async Task<IReadOnlyList<FolderEntry>> ListSubfoldersAsync(
        string rootFolder,
        FolderSortMode sortMode,
        CancellationToken cancellationToken)
    {
        return await Task.Run(() => ListSubfolders(rootFolder, sortMode, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
    }

    public IReadOnlyList<FolderEntry> ListSubfolders(
        string rootFolder,
        FolderSortMode sortMode,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(rootFolder) || !Directory.Exists(rootFolder))
        {
            return Array.Empty<FolderEntry>();
        }

        string normalizedRoot;
        try
        {
            normalizedRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootFolder));
        }
        catch
        {
            return Array.Empty<FolderEntry>();
        }

        var entries = new List<FolderEntry>();
        IEnumerable<string> subDirs;
        try
        {
            subDirs = Directory.EnumerateDirectories(normalizedRoot, "*", TopLevelOptions);
        }
        catch
        {
            return entries;
        }

        foreach (string dir in subDirs)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string name = Path.GetFileName(dir);
            if (string.IsNullOrEmpty(name) || name.StartsWith('.'))
            {
                continue;
            }

            try
            {
                var info = new DirectoryInfo(dir);
                if (!info.Exists || (info.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0)
                {
                    continue;
                }

                entries.Add(InspectFolder(dir, name, info.LastWriteTimeUtc, cancellationToken));
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // Skip inaccessible cloud/system directories gracefully.
            }
        }

        SortEntries(entries, sortMode);
        return entries;
    }

    public static void SortEntries(List<FolderEntry> entries, FolderSortMode sortMode)
    {
        entries.Sort((a, b) =>
        {
            if (sortMode == FolderSortMode.Recent)
            {
                int dateCmp = b.LastActivityUtc.CompareTo(a.LastActivityUtc);
                if (dateCmp != 0) return dateCmp;
            }

            return NaturalStringComparer.Instance.Compare(a.Name, b.Name);
        });
    }

    private static FolderEntry InspectFolder(
        string folderPath,
        string name,
        DateTime folderWriteUtc,
        CancellationToken ct)
    {
        int directImages = 0;
        int totalImages = 0;
        int directSubfolders = 0;
        DateTime latestUtc = folderWriteUtc;
        ImageItem? latestPreview = null;

        // Direct children first (fast, non-recursive).
        try
        {
            foreach (string file in Directory.EnumerateFiles(folderPath, "*", TopLevelOptions))
            {
                ct.ThrowIfCancellationRequested();
                if (FileFilter.TryBuildImageItem(folderPath, file, out var item) && item is not null)
                {
                    directImages++;
                    totalImages++;
                    if (item.LastWriteTimeUtc > latestUtc)
                    {
                        latestUtc = item.LastWriteTimeUtc;
                    }

                    if (latestPreview is null || item.LastWriteTimeUtc >= latestPreview.LastWriteTimeUtc)
                    {
                        latestPreview = item;
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
        }

        try
        {
            foreach (string sub in Directory.EnumerateDirectories(folderPath, "*", TopLevelOptions))
            {
                string subName = Path.GetFileName(sub);
                if (!string.IsNullOrEmpty(subName) && !subName.StartsWith('.'))
                {
                    directSubfolders++;
                }
            }
        }
        catch
        {
        }

        // If a folder contains nested subfolders and no direct images, lightly probe nested images
        // (bounded to avoid stalling giant cloud drives) so preview thumbnails & counts shine.
        if (directImages == 0 && directSubfolders > 0)
        {
            const int maxProbedFiles = 250;
            int probed = 0;
            try
            {
                foreach (string file in Directory.EnumerateFiles(folderPath, "*", RecursiveOptions))
                {
                    ct.ThrowIfCancellationRequested();
                    if (++probed > maxProbedFiles) break;

                    if (FileFilter.TryBuildImageItem(folderPath, file, out var item) && item is not null)
                    {
                        totalImages++;
                        if (item.LastWriteTimeUtc > latestUtc)
                        {
                            latestUtc = item.LastWriteTimeUtc;
                        }

                        if (latestPreview is null || item.LastWriteTimeUtc >= latestPreview.LastWriteTimeUtc)
                        {
                            latestPreview = item;
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
            }
        }

        return new FolderEntry(
            FullPath: Path.TrimEndingDirectorySeparator(Path.GetFullPath(folderPath)),
            Name: name,
            DirectImageCount: directImages,
            TotalImageCount: totalImages,
            SubfolderCount: directSubfolders,
            LastActivityUtc: latestUtc,
            PreviewImage: latestPreview);
    }

    private static readonly EnumerationOptions TopLevelOptions = new()
    {
        RecurseSubdirectories = false,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
        ReturnSpecialDirectories = false
    };

    private static readonly EnumerationOptions RecursiveOptions = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
        ReturnSpecialDirectories = false
    };
}
