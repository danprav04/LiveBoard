package me.danprav.liveboard.core.text

/**
 * Direct port of Windows BidiText.cs.
 * Formats paths and display names with Unicode directional marks (LRM/RLM)
 * so LTR hierarchy order is preserved while RTL segments keep bracket pairing
 * and ASCII file extensions stay on the right.
 * Purely LTR strings are returned unchanged.
 */
object BidiText {
    const val LEFT_TO_RIGHT_MARK: Char = '\u200E'
    const val RIGHT_TO_LEFT_MARK: Char = '\u200F'

    fun formatPath(path: String?, lastSegmentIsFileName: Boolean = false): String {
        if (path.isNullOrEmpty() || !containsRtl(path)) {
            return path.orEmpty()
        }

        val sb = StringBuilder(path.length + 24)
        sb.append(LEFT_TO_RIGHT_MARK)

        var start = 0
        while (start < path.length) {
            val sepIdx = path.indexOfAny(charArrayOf('\\', '/'), start)
            val end = if (sepIdx < 0) path.length else sepIdx
            val isLast = sepIdx < 0

            if (end > start) {
                val segment = path.substring(start, end)
                sb.append(
                    if (isLast && lastSegmentIsFileName) {
                        formatFileNameCore(segment)
                    } else {
                        formatSegmentCore(segment)
                    }
                )
            }

            if (sepIdx >= 0) {
                appendMarkIfMissing(sb, LEFT_TO_RIGHT_MARK)
                sb.append(path[sepIdx])
                sb.append(LEFT_TO_RIGHT_MARK)
                start = sepIdx + 1
            } else {
                break
            }
        }

        appendMarkIfMissing(sb, LEFT_TO_RIGHT_MARK)
        return sb.toString()
    }

    fun formatSegment(text: String?): String {
        if (text.isNullOrEmpty() || !containsRtl(text)) {
            return text.orEmpty()
        }
        return formatSegmentCore(text)
    }

    fun formatFileName(fileName: String?): String {
        if (fileName.isNullOrEmpty() || !containsRtl(fileName)) {
            return fileName.orEmpty()
        }
        return formatFileNameCore(fileName)
    }

    private fun formatSegmentCore(segment: String): String {
        val rtlStart = startsWithRtl(segment)
        val rtlEnd = endsWithRtl(segment)

        // Close RTL bracket context before an ASCII dot-suffix (e.g., "מד״ר מ (104136).v2").
        val dot = segment.lastIndexOf('.')
        if (dot > 0 && dot < segment.length - 1) {
            val prefix = segment.substring(0, dot)
            val suffix = segment.substring(dot)
            if (endsWithRtl(prefix) && !containsRtl(suffix)) {
                return formatSegmentCore(prefix) + suffix + LEFT_TO_RIGHT_MARK
            }
        }

        val sb = StringBuilder(segment.length + 3)
        if (rtlStart) {
            sb.append(RIGHT_TO_LEFT_MARK)
        }
        sb.append(segment)
        if (rtlEnd) {
            appendMarkIfMissing(sb, RIGHT_TO_LEFT_MARK)
        }
        appendMarkIfMissing(sb, LEFT_TO_RIGHT_MARK)
        return sb.toString()
    }

    private fun formatFileNameCore(fileName: String): String {
        val dot = fileName.lastIndexOf('.')
        if (dot > 0 && dot < fileName.length - 1) {
            val stem = fileName.substring(0, dot)
            val ext = fileName.substring(dot)
            if (containsRtl(stem) && !containsRtl(ext)) {
                return formatSegmentCore(stem) + ext + LEFT_TO_RIGHT_MARK
            }
        }
        return formatSegmentCore(fileName)
    }

    private fun appendMarkIfMissing(sb: StringBuilder, mark: Char) {
        if (sb.isEmpty() || sb[sb.length - 1] != mark) {
            sb.append(mark)
        }
    }

    internal fun containsRtl(text: String): Boolean {
        var i = 0
        while (i < text.length) {
            val cp = Character.codePointAt(text, i)
            if (isStrongRtl(cp)) return true
            i += Character.charCount(cp)
        }
        return false
    }

    private fun startsWithRtl(text: String): Boolean {
        var i = 0
        while (i < text.length) {
            val cp = Character.codePointAt(text, i)
            if (isStrongRtl(cp)) return true
            // Keep leading ASCII digits (e.g., "01 - גיליון") and strong LTR text left-to-right.
            if (isStrongLtr(cp) || cp in '0'.code..'9'.code) return false
            i += Character.charCount(cp)
        }
        return false
    }

    private fun endsWithRtl(text: String): Boolean {
        var seenStrongRtl = false
        var lastStrongIsRtl = false
        var i = 0
        while (i < text.length) {
            val cp = Character.codePointAt(text, i)
            if (isStrongRtl(cp)) {
                seenStrongRtl = true
                lastStrongIsRtl = true
            } else if (isStrongLtr(cp)) {
                lastStrongIsRtl = false
            }
            i += Character.charCount(cp)
        }
        return seenStrongRtl && lastStrongIsRtl
    }

    private fun isStrongRtl(cp: Int): Boolean =
        cp in 0x0590..0x05FF ||   // Hebrew
            cp in 0x0600..0x06FF || // Arabic
            cp in 0x0700..0x074F || // Syriac
            cp in 0x0750..0x077F || // Arabic Supplement
            cp in 0x0780..0x07BF || // Thaana
            cp in 0x07C0..0x07FF || // NKo
            cp in 0x0800..0x085F || // Samaritan / Mandaic
            cp in 0x0860..0x08FF || // Arabic Extended-A/B
            cp in 0xFB1D..0xFB4F || // Hebrew Presentation Forms
            cp in 0xFB50..0xFDFF || // Arabic Presentation Forms-A
            cp in 0xFE70..0xFEFF || // Arabic Presentation Forms-B
            cp in 0x10800..0x10FFF || // Ancient RTL scripts
            cp in 0x1EE00..0x1EEFF    // Arabic Mathematical Alphabetic Symbols

    private fun isStrongLtr(cp: Int): Boolean =
        cp in 'A'.code..'Z'.code ||
            cp in 'a'.code..'z'.code ||
            cp in 0x00C0..0x058F
}
