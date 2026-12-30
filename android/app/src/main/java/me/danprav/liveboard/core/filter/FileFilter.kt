package me.danprav.liveboard.core.filter

object FileFilter {
    val supportedExtensions: Set<String> = setOf("jpg", "jpeg", "png", "webp")
    val ignoredTempExtensions: Set<String> = setOf("tmp", "part", "crdownload")

    private val supportedMimeTypes: Set<String> = setOf(
        "image/jpeg",
        "image/png",
        "image/webp"
    )

    fun extensionOf(fileName: String): String {
        val dot = fileName.lastIndexOf('.')
        if (dot < 0 || dot == fileName.length - 1) return ""
        return fileName.substring(dot + 1).lowercase()
    }

    fun isSupportedExtension(nameOrPath: String?): Boolean {
        if (nameOrPath.isNullOrBlank()) return false
        val ext = extensionOf(nameOrPath)
        if (ext.isEmpty()) return false
        if (ext in ignoredTempExtensions) return false
        return ext in supportedExtensions
    }

    fun isSupportedMimeType(mimeType: String?): Boolean {
        if (mimeType.isNullOrBlank()) return false
        return mimeType.lowercase() in supportedMimeTypes
    }

    /**
     * Ignores dotfiles and any item residing inside a dot-prefixed subfolder.
     */
    fun hasHiddenDotSegment(relativePath: String): Boolean {
        if (relativePath.isBlank()) return true
        val segments = relativePath.split('/', '\\').filter { it.isNotEmpty() }
        if (segments.isEmpty()) return true
        return segments.any { it.startsWith('.') }
    }

    fun isSupportedImage(
        fileName: String,
        relativePath: String,
        fileSize: Long,
        mimeType: String? = null
    ): Boolean {
        if (fileSize <= 0L) return false
        if (hasHiddenDotSegment(relativePath)) return false
        val ext = extensionOf(fileName)
        if (ext in ignoredTempExtensions) return false
        if (ext.isNotEmpty()) {
            return ext in supportedExtensions
        }
        return isSupportedMimeType(mimeType)
    }

    fun isVisibleDirectoryName(name: String?): Boolean {
        if (name.isNullOrBlank()) return false
        return !name.startsWith('.')
    }
}
