package me.danprav.liveboard

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import me.danprav.liveboard.core.filter.FileFilter

class FileFilterTest {
    @Test
    fun supportsExpectedExtensionsCaseInsensitively() {
        assertTrue(FileFilter.isSupportedImage("board.jpg", "board.jpg", 128L))
        assertTrue(FileFilter.isSupportedImage("board.JPEG", "lesson/board.JPEG", 256L))
        assertTrue(FileFilter.isSupportedImage("slide.png", "slide.png", 10L))
        assertTrue(FileFilter.isSupportedImage("diagram.WebP", "diagram.WebP", 512L))
    }

    @Test
    fun rejectsTempZeroByteAndDotPaths() {
        assertFalse(FileFilter.isSupportedImage("a.jpg.tmp", "a.jpg.tmp", 100L))
        assertFalse(FileFilter.isSupportedImage("a.part", "a.part", 100L))
        assertFalse(FileFilter.isSupportedImage("a.crdownload", "a.crdownload", 100L))
        assertFalse(FileFilter.isSupportedImage("empty.png", "empty.png", 0L))
        assertFalse(FileFilter.isSupportedImage(".hidden.jpg", ".hidden.jpg", 100L))
        assertFalse(FileFilter.isSupportedImage("board.jpg", ".cache/board.jpg", 100L))
        assertFalse(FileFilter.isSupportedImage("notes.pdf", "notes.pdf", 100L))
    }

    @Test
    fun fallsBackToMimeTypeOnlyWhenNoExtension() {
        assertTrue(FileFilter.isSupportedImage("blob", "blob", 100L, "image/webp"))
        assertFalse(FileFilter.isSupportedImage("blob", "blob", 100L, "application/pdf"))
    }
}
