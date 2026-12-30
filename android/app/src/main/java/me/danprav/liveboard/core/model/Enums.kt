package me.danprav.liveboard.core.model

enum class SortMode {
    NAME,
    DATE_MODIFIED
}

enum class FolderSortMode {
    RECENT,
    NAME
}

enum class ThemeMode {
    DARK,
    LIGHT,
    SYSTEM
}

enum class FolderSnapshotKind {
    INITIAL,
    UPDATE
}

enum class DefaultFolderChangeKind {
    ADDED,
    MODIFIED,
    RENAMED
}
