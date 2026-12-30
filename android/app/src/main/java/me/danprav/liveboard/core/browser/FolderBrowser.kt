package me.danprav.liveboard.core.browser

import me.danprav.liveboard.core.model.FolderEntry
import me.danprav.liveboard.core.model.FolderSortMode
import me.danprav.liveboard.core.model.ImageEntry
import me.danprav.liveboard.core.sort.NaturalComparator
import me.danprav.liveboard.core.source.BoardSource
import me.danprav.liveboard.core.source.SubfolderRef

/**
 * Port of FolderBrowserService.cs: lists visible subfolders with preview thumbnails,
 * board counts, timestamps, and a bounded nested probe (250 files) for navigation-only folders.
 */
class FolderBrowser(
    private val source: BoardSource,
    private val maxNestedProbeFiles: Int = 250
) {
    suspend fun hasVisibleSubfolders(folderUri: String): Boolean =
        source.listDirectSubfolders(folderUri).isNotEmpty()

    suspend fun hasDirectSupportedImages(folderUri: String): Boolean =
        source.listDirectImages(folderUri).isNotEmpty()

    suspend fun listSubfolders(
        rootFolderUri: String,
        sortMode: FolderSortMode
    ): List<FolderEntry> {
        val refs = source.listDirectSubfolders(rootFolderUri)
        val entries = refs.map { ref -> inspectSubfolder(rootFolderUri, ref) }
        return entries.sortedWith(NaturalComparator.forFolders(sortMode))
    }

    private suspend fun inspectSubfolder(
        rootFolderUri: String,
        ref: SubfolderRef
    ): FolderEntry {
        val directImages = source.listDirectImages(ref.uri)
        val nestedFolders = source.listDirectSubfolders(ref.uri)

        var totalImages = directImages.size
        var latestActivity = ref.lastModifiedEpochMs
        var preview: ImageEntry? = null

        for (item in directImages) {
            if (item.lastModifiedEpochMs > latestActivity) {
                latestActivity = item.lastModifiedEpochMs
            }
            if (preview == null || item.lastModifiedEpochMs >= preview.lastModifiedEpochMs) {
                preview = item
            }
        }

        // Light bounded recursive probe when a folder only contains subfolders.
        if (directImages.isEmpty() && nestedFolders.isNotEmpty()) {
            val probed = source.scanImages(
                folderUri = ref.uri,
                watchSubfolders = true,
                maxFiles = maxNestedProbeFiles
            )
            totalImages = probed.size
            for (item in probed) {
                if (item.lastModifiedEpochMs > latestActivity) {
                    latestActivity = item.lastModifiedEpochMs
                }
                if (preview == null || item.lastModifiedEpochMs >= preview.lastModifiedEpochMs) {
                    preview = item
                }
            }
        }

        val relPath = source.relativeFolderPath(rootFolderUri, ref.uri)
        return FolderEntry(
            id = ref.id,
            uri = ref.uri,
            treeUri = ref.treeUri,
            documentId = ref.documentId,
            name = ref.name,
            relativePath = relPath,
            directImageCount = directImages.size,
            totalImageCount = totalImages,
            subfolderCount = nestedFolders.size,
            lastActivityEpochMs = latestActivity,
            previewImage = preview
        )
    }
}
