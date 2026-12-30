package me.danprav.liveboard.core.source

import android.content.Context
import android.database.ContentObserver
import android.net.Uri
import android.os.Handler
import android.os.Looper
import android.provider.DocumentsContract
import android.provider.OpenableColumns
import java.io.InputStream
import java.util.ArrayDeque
import java.util.concurrent.ConcurrentHashMap
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.channels.awaitClose
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.callbackFlow
import kotlinx.coroutines.withContext
import me.danprav.liveboard.core.filter.FileFilter
import me.danprav.liveboard.core.model.ImageEntry

/**
 * Storage Access Framework implementation using direct DocumentsContract ContentResolver queries
 * (significantly faster than DocumentFile wrappers) paired with ContentObserver wake-up.
 */
class SafBoardSource(
    private val context: Context
) : BoardSource {

    private val resolver = context.contentResolver
    private val parentUriCache = ConcurrentHashMap<String, String>()
    private val relativeFolderCache = ConcurrentHashMap<String, String>()
    private val displayNameCache = ConcurrentHashMap<String, String>()

    override suspend fun exists(uri: String): Boolean = withContext(Dispatchers.IO) {
        if (uri.isBlank()) return@withContext false
        val parsed = Uri.parse(uri)
        try {
            val docUri = toDocumentUri(parsed) ?: return@withContext false
            resolver.query(
                docUri,
                arrayOf(DocumentsContract.Document.COLUMN_DOCUMENT_ID),
                null,
                null,
                null
            )?.use { cursor ->
                cursor.moveToFirst()
            } ?: false
        } catch (_: Exception) {
            false
        }
    }

    override suspend fun getFolderDisplayName(folderUri: String): String = withContext(Dispatchers.IO) {
        displayNameCache[folderUri]?.let { return@withContext it }
        val parsed = Uri.parse(folderUri)
        val docUri = toDocumentUri(parsed)
        val queried = docUri?.let { querySingleString(it, DocumentsContract.Document.COLUMN_DISPLAY_NAME) }
        val resolved = queried?.takeIf { it.isNotBlank() }
            ?: runCatching {
                val docId = getDocumentIdSafe(parsed)
                docId?.substringAfterLast('/')?.substringAfterLast(':')?.takeIf { it.isNotBlank() }
            }.getOrNull()
            ?: "Folder"
        displayNameCache[folderUri] = resolved
        resolved
    }

    override suspend fun getParentFolderUri(folderUri: String): String? = withContext(Dispatchers.IO) {
        val parsed = Uri.parse(folderUri)
        val treeUriStr = extractTreeUri(parsed) ?: return@withContext null
        val treeUri = Uri.parse(treeUriStr)
        val rootDocId = runCatching { DocumentsContract.getTreeDocumentId(treeUri) }.getOrNull()
            ?: return@withContext null
        val docId = getDocumentIdSafe(parsed) ?: return@withContext null
        if (docId == rootDocId) return@withContext null

        parentUriCache[folderUri]?.let { return@withContext it }

        // Fallback for hierarchical ExternalStorage document IDs (e.g. "primary:Root/Sub").
        if (docId.startsWith("$rootDocId/")) {
            val parentDocId = docId.substringBeforeLast('/')
            val parentUri = DocumentsContract.buildDocumentUriUsingTree(treeUri, parentDocId).toString()
            parentUriCache[folderUri] = parentUri
            return@withContext parentUri
        }
        null
    }

    override suspend fun isPathWithinFolder(
        rootFolderUri: String,
        candidateUri: String,
        includeSubfolders: Boolean
    ): Boolean = withContext(Dispatchers.IO) {
        val rootParsed = Uri.parse(rootFolderUri)
        val candParsed = Uri.parse(candidateUri)
        val rootTree = extractTreeUri(rootParsed) ?: return@withContext false
        val candTree = extractTreeUri(candParsed) ?: return@withContext false
        if (rootTree != candTree) return@withContext false

        val rootDocId = getDocumentIdSafe(rootParsed) ?: return@withContext false
        val candDocId = getDocumentIdSafe(candParsed) ?: return@withContext false
        if (candDocId == rootDocId) return@withContext false

        if (candDocId.startsWith("$rootDocId/")) {
            return@withContext if (includeSubfolders) {
                true
            } else {
                val remainder = candDocId.removePrefix("$rootDocId/")
                !remainder.contains('/')
            }
        }

        // Opaque provider fallback via cached parent map.
        var cur: String? = parentUriCache[candidateUri]
        var depth = 0
        while (cur != null && depth < 32) {
            if (cur == rootFolderUri) return@withContext true
            if (!includeSubfolders) return@withContext false
            cur = parentUriCache[cur]
            depth++
        }
        false
    }

    override suspend fun relativeFolderPath(rootFolderUri: String, folderUri: String): String =
        withContext(Dispatchers.IO) {
            if (rootFolderUri == folderUri) {
                return@withContext getFolderDisplayName(rootFolderUri)
            }
            val key = "$rootFolderUri|$folderUri"
            relativeFolderCache[key]?.let { return@withContext it }

            val rootParsed = Uri.parse(rootFolderUri)
            val folderParsed = Uri.parse(folderUri)
            val rootDocId = getDocumentIdSafe(rootParsed)
            val folderDocId = getDocumentIdSafe(folderParsed)
            if (rootDocId != null && folderDocId != null && folderDocId.startsWith("$rootDocId/")) {
                val rel = folderDocId.removePrefix("$rootDocId/")
                relativeFolderCache[key] = rel
                return@withContext rel
            }

            // Opaque provider fallback.
            val parts = ArrayList<String>()
            var cur: String? = folderUri
            var depth = 0
            while (cur != null && cur != rootFolderUri && depth < 16) {
                parts.add(getFolderDisplayName(cur))
                cur = parentUriCache[cur]
                depth++
            }
            val built = if (parts.isEmpty()) getFolderDisplayName(folderUri) else parts.reversed().joinToString("/")
            relativeFolderCache[key] = built
            built
        }

    override suspend fun listDirectSubfolders(folderUri: String): List<SubfolderRef> =
        withContext(Dispatchers.IO) {
            val parsed = Uri.parse(folderUri)
            val treeUriStr = extractTreeUri(parsed) ?: return@withContext emptyList()
            val treeUri = Uri.parse(treeUriStr)
            val parentDocId = getDocumentIdSafe(parsed) ?: return@withContext emptyList()
            val canonicalParentUri = canonicalFolderUri(treeUri, parentDocId)

            val result = ArrayList<SubfolderRef>()
            queryChildren(treeUri, parentDocId) { row ->
                if (row.mimeType == DocumentsContract.Document.MIME_TYPE_DIR &&
                    FileFilter.isVisibleDirectoryName(row.displayName)
                ) {
                    val childUri = DocumentsContract.buildDocumentUriUsingTree(treeUri, row.docId).toString()
                    parentUriCache[childUri] = canonicalParentUri
                    displayNameCache[childUri] = row.displayName
                    result.add(
                        SubfolderRef(
                            id = "$treeUriStr::${row.docId}",
                            uri = childUri,
                            treeUri = treeUriStr,
                            documentId = row.docId,
                            name = row.displayName,
                            lastModifiedEpochMs = row.lastModified
                        )
                    )
                }
            }
            result
        }

    override suspend fun listDirectImages(folderUri: String): List<ImageEntry> =
        scanImages(folderUri, watchSubfolders = false)

    override suspend fun scanImages(
        folderUri: String,
        watchSubfolders: Boolean,
        maxFiles: Int
    ): List<ImageEntry> = withContext(Dispatchers.IO) {
        val parsed = Uri.parse(folderUri)
        val treeUriStr = extractTreeUri(parsed) ?: return@withContext emptyList()
        val treeUri = Uri.parse(treeUriStr)
        val rootDocId = getDocumentIdSafe(parsed) ?: return@withContext emptyList()
        val rootCanonicalUri = canonicalFolderUri(treeUri, rootDocId)

        val queue = ArrayDeque<Pair<String, String>>()
        queue.add(rootDocId to "")
        val results = ArrayList<ImageEntry>()
        var visited = 0

        while (queue.isNotEmpty() && visited < maxFiles) {
            val (dirDocId, relPrefix) = queue.removeFirst()
            val dirUriStr = canonicalFolderUri(treeUri, dirDocId)
            val dirId = "$treeUriStr::$dirDocId"
            if (relPrefix.isNotEmpty()) {
                relativeFolderCache["$rootCanonicalUri|$dirUriStr"] = relPrefix
            }

            queryChildren(treeUri, dirDocId) { row ->
                if (visited >= maxFiles) return@queryChildren
                visited++
                val name = row.displayName
                if (row.mimeType == DocumentsContract.Document.MIME_TYPE_DIR) {
                    if (watchSubfolders && FileFilter.isVisibleDirectoryName(name)) {
                        val subUri = DocumentsContract.buildDocumentUriUsingTree(treeUri, row.docId).toString()
                        parentUriCache[subUri] = dirUriStr
                        displayNameCache[subUri] = name
                        val nextPrefix = if (relPrefix.isEmpty()) name else "$relPrefix/$name"
                        queue.add(row.docId to nextPrefix)
                    }
                } else {
                    val relPath = if (relPrefix.isEmpty()) name else "$relPrefix/$name"
                    if (FileFilter.isSupportedImage(name, relPath, row.size, row.mimeType)) {
                        val imgUri = DocumentsContract.buildDocumentUriUsingTree(treeUri, row.docId).toString()
                        parentUriCache[imgUri] = dirUriStr
                        results.add(
                            ImageEntry(
                                id = "$treeUriStr::${row.docId}",
                                uri = imgUri,
                                fileName = name,
                                relativePath = relPath,
                                parentFolderId = dirId,
                                parentFolderUri = dirUriStr,
                                fileSize = row.size,
                                lastModifiedEpochMs = row.lastModified,
                                mimeType = row.mimeType
                            )
                        )
                    }
                }
            }
        }
        results
    }

    override suspend fun inspectSingleImage(imageUri: String): ImageEntry? = withContext(Dispatchers.IO) {
        val parsed = Uri.parse(imageUri)
        var name = ""
        var size = 0L
        var lastModified = System.currentTimeMillis()
        var mimeType: String? = resolver.getType(parsed)

        try {
            val projection = if (DocumentsContract.isDocumentUri(context, parsed)) {
                arrayOf(
                    DocumentsContract.Document.COLUMN_DISPLAY_NAME,
                    DocumentsContract.Document.COLUMN_SIZE,
                    DocumentsContract.Document.COLUMN_LAST_MODIFIED,
                    DocumentsContract.Document.COLUMN_MIME_TYPE
                )
            } else {
                arrayOf(OpenableColumns.DISPLAY_NAME, OpenableColumns.SIZE)
            }
            resolver.query(parsed, projection, null, null, null)?.use { cursor ->
                if (cursor.moveToFirst()) {
                    val nameIdx = cursor.getColumnIndex(OpenableColumns.DISPLAY_NAME)
                    val sizeIdx = cursor.getColumnIndex(OpenableColumns.SIZE)
                    val modIdx = cursor.getColumnIndex(DocumentsContract.Document.COLUMN_LAST_MODIFIED)
                    val mimeIdx = cursor.getColumnIndex(DocumentsContract.Document.COLUMN_MIME_TYPE)
                    if (nameIdx >= 0 && !cursor.isNull(nameIdx)) name = cursor.getString(nameIdx)
                    if (sizeIdx >= 0 && !cursor.isNull(sizeIdx)) size = cursor.getLong(sizeIdx)
                    if (modIdx >= 0 && !cursor.isNull(modIdx)) lastModified = cursor.getLong(modIdx)
                    if (mimeIdx >= 0 && !cursor.isNull(mimeIdx)) mimeType = cursor.getString(mimeIdx)
                }
            }
        } catch (_: Exception) {
            return@withContext null
        }

        if (name.isBlank()) {
            name = parsed.lastPathSegment?.substringAfterLast('/')?.substringAfterLast(':') ?: "Image"
        }

        val effectiveSize = if (size > 0L) size else 1L
        if (!FileFilter.isSupportedImage(name, name, effectiveSize, mimeType)) {
            if (!FileFilter.isSupportedMimeType(mimeType)) {
                return@withContext null
            }
        }

        ImageEntry(
            id = imageUri,
            uri = imageUri,
            fileName = name,
            relativePath = name,
            parentFolderId = "",
            parentFolderUri = "",
            fileSize = size,
            lastModifiedEpochMs = lastModified,
            mimeType = mimeType
        )
    }

    override fun openInputStream(imageUri: String): InputStream? =
        resolver.openInputStream(Uri.parse(imageUri))

    override fun observeChanges(folderUri: String): Flow<Unit> = callbackFlow {
        val parsed = Uri.parse(folderUri)
        val treeUriStr = extractTreeUri(parsed)
        val docId = getDocumentIdSafe(parsed)
        val watchUri = if (treeUriStr != null && docId != null) {
            DocumentsContract.buildChildDocumentsUriUsingTree(Uri.parse(treeUriStr), docId)
        } else {
            parsed
        }

        val observer = object : ContentObserver(Handler(Looper.getMainLooper())) {
            override fun onChange(selfChange: Boolean) {
                trySend(Unit)
            }
        }

        runCatching {
            resolver.registerContentObserver(watchUri, true, observer)
        }

        awaitClose {
            runCatching { resolver.unregisterContentObserver(observer) }
        }
    }

    private data class ChildRow(
        val docId: String,
        val displayName: String,
        val mimeType: String,
        val size: Long,
        val lastModified: Long
    )

    private inline fun queryChildren(
        treeUri: Uri,
        parentDocId: String,
        onRow: (ChildRow) -> Unit
    ) {
        val childrenUri = DocumentsContract.buildChildDocumentsUriUsingTree(treeUri, parentDocId)
        val projection = arrayOf(
            DocumentsContract.Document.COLUMN_DOCUMENT_ID,
            DocumentsContract.Document.COLUMN_DISPLAY_NAME,
            DocumentsContract.Document.COLUMN_MIME_TYPE,
            DocumentsContract.Document.COLUMN_SIZE,
            DocumentsContract.Document.COLUMN_LAST_MODIFIED
        )
        try {
            resolver.query(childrenUri, projection, null, null, null)?.use { cursor ->
                val idIdx = cursor.getColumnIndex(DocumentsContract.Document.COLUMN_DOCUMENT_ID)
                val nameIdx = cursor.getColumnIndex(DocumentsContract.Document.COLUMN_DISPLAY_NAME)
                val mimeIdx = cursor.getColumnIndex(DocumentsContract.Document.COLUMN_MIME_TYPE)
                val sizeIdx = cursor.getColumnIndex(DocumentsContract.Document.COLUMN_SIZE)
                val modIdx = cursor.getColumnIndex(DocumentsContract.Document.COLUMN_LAST_MODIFIED)
                while (cursor.moveToNext()) {
                    val docId = if (idIdx >= 0 && !cursor.isNull(idIdx)) cursor.getString(idIdx) else continue
                    val name = if (nameIdx >= 0 && !cursor.isNull(nameIdx)) cursor.getString(nameIdx) else continue
                    val mime = if (mimeIdx >= 0 && !cursor.isNull(mimeIdx)) cursor.getString(mimeIdx) else ""
                    val size = if (sizeIdx >= 0 && !cursor.isNull(sizeIdx)) cursor.getLong(sizeIdx) else 0L
                    val lastMod = if (modIdx >= 0 && !cursor.isNull(modIdx)) cursor.getLong(modIdx) else 0L
                    onRow(ChildRow(docId, name, mime, size, lastMod))
                }
            }
        } catch (_: Exception) {
            // Gracefully skip unreadable/transient cloud SAF folders.
        }
    }

    private fun querySingleString(uri: Uri, column: String): String? =
        try {
            resolver.query(uri, arrayOf(column), null, null, null)?.use { cursor ->
                if (cursor.moveToFirst()) {
                    val idx = cursor.getColumnIndex(column)
                    if (idx >= 0 && !cursor.isNull(idx)) cursor.getString(idx) else null
                } else {
                    null
                }
            }
        } catch (_: Exception) {
            null
        }

    private fun extractTreeUri(uri: Uri): String? =
        try {
            if (DocumentsContract.isTreeUri(uri)) {
                val treeDocId = DocumentsContract.getTreeDocumentId(uri)
                DocumentsContract.buildTreeDocumentUri(uri.authority, treeDocId).toString()
            } else {
                null
            }
        } catch (_: Exception) {
            null
        }

    private fun getDocumentIdSafe(uri: Uri): String? =
        try {
            if (DocumentsContract.isDocumentUri(context, uri)) {
                DocumentsContract.getDocumentId(uri)
            } else if (DocumentsContract.isTreeUri(uri)) {
                DocumentsContract.getTreeDocumentId(uri)
            } else {
                null
            }
        } catch (_: Exception) {
            null
        }

    private fun toDocumentUri(uri: Uri): Uri? =
        try {
            if (DocumentsContract.isDocumentUri(context, uri)) {
                uri
            } else if (DocumentsContract.isTreeUri(uri)) {
                val docId = DocumentsContract.getTreeDocumentId(uri)
                DocumentsContract.buildDocumentUriUsingTree(uri, docId)
            } else {
                uri
            }
        } catch (_: Exception) {
            null
        }

    private fun canonicalFolderUri(treeUri: Uri, docId: String): String =
        DocumentsContract.buildDocumentUriUsingTree(treeUri, docId).toString()
}
