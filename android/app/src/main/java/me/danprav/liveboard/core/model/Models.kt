package me.danprav.liveboard.core.model

/**
 * Source-agnostic folder location identifier.
 * Phase 1 uses [SafFolder]; Phase 2 can add a Google Drive folder implementation without changing UI/ViewModel layers.
 */
sealed interface BoardLocation {
    val id: String
    val displayName: String

    data class SafFolder(
        val treeUri: String,
        val documentId: String,
        override val displayName: String,
        val relativePath: String = ""
    ) : BoardLocation {
        override val id: String = "$treeUri::$documentId"
    }
}

data class ImageEntry(
    val id: String,
    val uri: String,
    val fileName: String,
    val relativePath: String,
    val parentFolderId: String,
    val parentFolderUri: String,
    val fileSize: Long,
    val lastModifiedEpochMs: Long,
    val mimeType: String? = null
) {
    fun hasSameStamp(other: ImageEntry): Boolean =
        id.equals(other.id, ignoreCase = false) &&
            fileSize == other.fileSize &&
            lastModifiedEpochMs == other.lastModifiedEpochMs

    fun cacheKey(): String = "$id|$fileSize|$lastModifiedEpochMs"
}

data class FolderEntry(
    val id: String,
    val uri: String,
    val treeUri: String,
    val documentId: String,
    val name: String,
    val relativePath: String,
    val directImageCount: Int,
    val totalImageCount: Int,
    val subfolderCount: Int,
    val lastActivityEpochMs: Long,
    val previewImage: ImageEntry?
) {
    val hasDirectImages: Boolean get() = directImageCount > 0
    val hasSubfolders: Boolean get() = subfolderCount > 0
    val isNavigationOnly: Boolean get() = directImageCount == 0 && subfolderCount > 0

    val badgeText: String
        get() = when {
            directImageCount > 0 ->
                if (directImageCount == 1) "1 board" else "$directImageCount boards"
            subfolderCount > 0 -> {
                val folderWord = if (subfolderCount == 1) "folder" else "folders"
                val boardWord = if (totalImageCount == 1) "board" else "boards"
                if (totalImageCount > 0) {
                    "$subfolderCount $folderWord • $totalImageCount $boardWord"
                } else {
                    "$subfolderCount $folderWord"
                }
            }
            else -> "Empty"
        }
}

data class ImageZoomState(
    val scale: Float = 1f,
    val centerX: Float = 0.5f,
    val centerY: Float = 0.5f
) {
    val isZoomed: Boolean get() = scale > MIN_ZOOMED_SCALE

    fun computeOffset(hostWidth: Float, hostHeight: Float): Pair<Float, Float> {
        if (!isZoomed || hostWidth <= 0f || hostHeight <= 0f) {
            return 0f to 0f
        }
        val maxOffsetX = (hostWidth * (scale - 1f)) * 0.5f
        val maxOffsetY = (hostHeight * (scale - 1f)) * 0.5f
        val rawX = (0.5f - centerX) * hostWidth * scale
        val rawY = (0.5f - centerY) * hostHeight * scale
        return rawX.coerceIn(-maxOffsetX, maxOffsetX) to rawY.coerceIn(-maxOffsetY, maxOffsetY)
    }

    companion object {
        const val MIN_SCALE = 1f
        const val MIN_ZOOMED_SCALE = 1.02f
        const val MAX_SCALE = 12f
        const val DOUBLE_TAP_SCALE = 2.5f

        /**
         * Captures zoom state using normalized viewport center coordinates so zoom/pan
         * restores cleanly across orientation changes and window resizes.
         */
        fun capture(
            scale: Float,
            offsetX: Float,
            offsetY: Float,
            hostWidth: Float,
            hostHeight: Float
        ): ImageZoomState? {
            if (scale <= MIN_ZOOMED_SCALE || hostWidth <= 0f || hostHeight <= 0f) {
                return null
            }
            val cx = 0.5f - offsetX / (hostWidth * scale)
            val cy = 0.5f - offsetY / (hostHeight * scale)
            return ImageZoomState(
                scale = scale.coerceIn(MIN_SCALE, MAX_SCALE),
                centerX = cx.coerceIn(0f, 1f),
                centerY = cy.coerceIn(0f, 1f)
            )
        }
    }
}

data class FolderSnapshot(
    val kind: FolderSnapshotKind,
    val rootFolderId: String,
    val rootFolderUri: String,
    val items: List<ImageEntry>,
    val added: List<ImageEntry>,
    val modified: List<ImageEntry>,
    val deletedIds: List<String>,
    val renamedIds: Map<String, String>
)

data class FolderChangeNotification(
    val folderId: String,
    val folderUri: String,
    val treeUri: String,
    val folderDocumentId: String,
    val imageId: String,
    val imageUri: String,
    val folderDisplayName: String,
    val relativeFolderPath: String,
    val fileName: String,
    val headline: String,
    val changeCount: Int
)

data class AppSettings(
    val defaultFolderUri: String? = null,
    val openPickerOnLaunch: Boolean = true,
    val lastWatchedFolderUri: String? = null,
    val sortMode: SortMode = SortMode.NAME,
    val themeMode: ThemeMode = ThemeMode.DARK,
    val watchSubfolders: Boolean = false,
    val keepScreenAwake: Boolean = true
)

data class ImageMetadata(
    val pixelWidth: Int = 0,
    val pixelHeight: Int = 0,
    val fileSize: Long = 0L,
    val lastModifiedEpochMs: Long = 0L
)
