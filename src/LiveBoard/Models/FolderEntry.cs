namespace LiveBoard.Models;

public enum FolderSortMode
{
    Recent = 0,
    Name = 1
}

public sealed record FolderEntry(
    string FullPath,
    string Name,
    int DirectImageCount,
    int TotalImageCount,
    int SubfolderCount,
    DateTime LastActivityUtc,
    ImageItem? PreviewImage)
{
    public bool HasDirectImages => DirectImageCount > 0;
    public bool HasSubfolders => SubfolderCount > 0;
    public bool IsNavigationOnly => DirectImageCount == 0 && SubfolderCount > 0;

    public string BadgeText
    {
        get
        {
            if (DirectImageCount > 0)
            {
                return DirectImageCount == 1 ? "1 board" : $"{DirectImageCount} boards";
            }

            if (SubfolderCount > 0)
            {
                string folderWord = SubfolderCount == 1 ? "folder" : "folders";
                string boardWord = TotalImageCount == 1 ? "board" : "boards";
                return TotalImageCount > 0
                    ? $"{SubfolderCount} {folderWord} • {TotalImageCount} {boardWord}"
                    : $"{SubfolderCount} {folderWord}";
            }

            return "Empty";
        }
    }
}
