package me.danprav.liveboard.core.source

import java.io.InputStream
import kotlinx.coroutines.flow.Flow
import me.danprav.liveboard.core.model.ImageEntry

data class SubfolderRef(
    val id: String,
    val uri: String,
    val treeUri: String,
    val documentId: String,
    val name: String,
    val lastModifiedEpochMs: Long
)

/**
 * Abstraction over a live-watched image folder provider.
 * Phase 1 implements [SafBoardSource]. Phase 2 can add GoogleDriveBoardSource behind this interface.
 */
interface BoardSource {
    suspend fun exists(uri: String): Boolean
    suspend fun getFolderDisplayName(folderUri: String): String
    suspend fun getParentFolderUri(folderUri: String): String?
    suspend fun isPathWithinFolder(
        rootFolderUri: String,
        candidateUri: String,
        includeSubfolders: Boolean
    ): Boolean
    suspend fun relativeFolderPath(rootFolderUri: String, folderUri: String): String
    suspend fun listDirectSubfolders(folderUri: String): List<SubfolderRef>
    suspend fun listDirectImages(folderUri: String): List<ImageEntry>
    suspend fun scanImages(
        folderUri: String,
        watchSubfolders: Boolean,
        maxFiles: Int = Int.MAX_VALUE
    ): List<ImageEntry>
    suspend fun inspectSingleImage(imageUri: String): ImageEntry?
    fun openInputStream(imageUri: String): InputStream?
    fun observeChanges(folderUri: String): Flow<Unit>
}
