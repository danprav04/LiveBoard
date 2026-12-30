package me.danprav.liveboard.core.image

import me.danprav.liveboard.core.filter.FileFilter

/**
 * Lightweight structural completeness check ported from ImageLoaderService.cs
 * so partial writes from sync apps trigger retry/backoff cleanly instead of flashing broken frames.
 */
object ImageCompleteness {
    private val pngSignature = byteArrayOf(
        0x89.toByte(), 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A
    )
    private val pngIend = byteArrayOf(
        0x49, 0x45, 0x4E, 0x44, 0xAE.toByte(), 0x42, 0x60, 0x82.toByte()
    )

    fun isLikelyComplete(bytes: ByteArray, fileNameOrExt: String): Boolean {
        if (bytes.size < 12) return false
        val ext = if (fileNameOrExt.contains('.')) {
            FileFilter.extensionOf(fileNameOrExt)
        } else {
            fileNameOrExt.lowercase()
        }

        return when (ext) {
            "png" -> isCompletePng(bytes)
            "jpg", "jpeg" -> isCompleteJpeg(bytes)
            "webp" -> isCompleteWebp(bytes)
            else -> true
        }
    }

    private fun isCompletePng(bytes: ByteArray): Boolean {
        if (bytes.size < 24) return false
        for (i in pngSignature.indices) {
            if (bytes[i] != pngSignature[i]) return false
        }
        val start = (bytes.size - 64).coerceAtLeast(0)
        return indexOfSubArray(bytes, pngIend, start) >= 0
    }

    private fun isCompleteJpeg(bytes: ByteArray): Boolean {
        if (bytes[0] != 0xFF.toByte() || bytes[1] != 0xD8.toByte()) return false
        val start = (bytes.size - 128).coerceAtLeast(2)
        for (i in bytes.size - 2 downTo start) {
            if (bytes[i] == 0xFF.toByte() && bytes[i + 1] == 0xD9.toByte()) {
                return true
            }
        }
        return false
    }

    private fun isCompleteWebp(bytes: ByteArray): Boolean {
        if (bytes[0] != 'R'.code.toByte() ||
            bytes[1] != 'I'.code.toByte() ||
            bytes[2] != 'F'.code.toByte() ||
            bytes[3] != 'F'.code.toByte() ||
            bytes[8] != 'W'.code.toByte() ||
            bytes[9] != 'E'.code.toByte() ||
            bytes[10] != 'B'.code.toByte() ||
            bytes[11] != 'P'.code.toByte()
        ) {
            return false
        }
        val riffSize = (bytes[4].toLong() and 0xFFL) or
            ((bytes[5].toLong() and 0xFFL) shl 8) or
            ((bytes[6].toLong() and 0xFFL) shl 16) or
            ((bytes[7].toLong() and 0xFFL) shl 24)
        return riffSize >= 4L && bytes.size.toLong() >= riffSize + 8L
    }

    private fun indexOfSubArray(haystack: ByteArray, needle: ByteArray, start: Int): Int {
        val lastStart = haystack.size - needle.size
        for (i in start..lastStart) {
            var match = true
            for (j in needle.indices) {
                if (haystack[i + j] != needle[j]) {
                    match = false
                    break
                }
            }
            if (match) return i
        }
        return -1
    }
}
