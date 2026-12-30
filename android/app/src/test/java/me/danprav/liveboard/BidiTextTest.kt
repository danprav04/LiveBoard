package me.danprav.liveboard

import me.danprav.liveboard.core.text.BidiText
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class BidiTextTest {
    @Test
    fun leavesPureLtrStringsUnchanged() {
        assertEquals("Lesson 1/board_2.png", BidiText.formatPath("Lesson 1/board_2.png", lastSegmentIsFileName = true))
        assertEquals("Gemini Whiteboards", BidiText.formatSegment("Gemini Whiteboards"))
        assertEquals("slide1.jpg", BidiText.formatFileName("slide1.jpg"))
    }

    @Test
    fun preservesHebrewBracketsAndFileExtension() {
        val name = "מד״ר מ (104136).png"
        val formatted = BidiText.formatFileName(name)
        assertTrue(formatted.startsWith(BidiText.RIGHT_TO_LEFT_MARK))
        assertTrue(formatted.endsWith(".png${BidiText.LEFT_TO_RIGHT_MARK}"))
    }

    @Test
    fun keepsLeadingDigitsLtrForHebrewSegment() {
        val seg = "01 - גיליון"
        val formatted = BidiText.formatSegment(seg)
        assertEquals(seg + BidiText.RIGHT_TO_LEFT_MARK + BidiText.LEFT_TO_RIGHT_MARK, formatted)
    }

    @Test
    fun wrapsPathSeparatorsWithLrm() {
        val path = "קורס/תרגול 1/לוח.png"
        val formatted = BidiText.formatPath(path, lastSegmentIsFileName = true)
        assertTrue(formatted.startsWith(BidiText.LEFT_TO_RIGHT_MARK))
        assertTrue(formatted.contains("${BidiText.LEFT_TO_RIGHT_MARK}/${BidiText.LEFT_TO_RIGHT_MARK}"))
        assertTrue(formatted.endsWith(".png${BidiText.LEFT_TO_RIGHT_MARK}"))
    }
}
