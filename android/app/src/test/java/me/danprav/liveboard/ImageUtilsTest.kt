package me.danprav.liveboard

import me.danprav.liveboard.core.image.ImageCompleteness
import me.danprav.liveboard.core.model.ImageZoomState
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class ImageUtilsTest {
    @Test
    fun detectsCompleteAndTruncatedPng() {
        val validPng = ByteArray(32)
        val sig = byteArrayOf(0x89.toByte(), 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A)
        val iend = byteArrayOf(0x49, 0x45, 0x4E, 0x44, 0xAE.toByte(), 0x42, 0x60, 0x82.toByte())
        sig.copyInto(validPng, 0)
        iend.copyInto(validPng, 24)
        assertTrue(ImageCompleteness.isLikelyComplete(validPng, "board.png"))

        val truncated = validPng.copyOfRange(0, 20)
        assertFalse(ImageCompleteness.isLikelyComplete(truncated, "board.png"))
    }

    @Test
    fun detectsCompleteAndTruncatedJpeg() {
        val validJpeg = ByteArray(16)
        validJpeg[0] = 0xFF.toByte()
        validJpeg[1] = 0xD8.toByte()
        validJpeg[14] = 0xFF.toByte()
        validJpeg[15] = 0xD9.toByte()
        assertTrue(ImageCompleteness.isLikelyComplete(validJpeg, "board.jpg"))

        val partial = validJpeg.copyOfRange(0, 12)
        assertFalse(ImageCompleteness.isLikelyComplete(partial, "board.jpg"))
    }

    @Test
    fun capturesAndRestoresNormalizedZoomState() {
        assertNull(ImageZoomState.capture(1.0f, 0f, 0f, 1000f, 500f))
        val captured = ImageZoomState.capture(2.5f, -150f, 75f, 1000f, 500f)
        assertNotNull(captured)
        assertTrue(captured!!.isZoomed)
        val (ox, oy) = captured.computeOffset(1000f, 500f)
        assertEquals(-150f, ox, 1f)
        assertEquals(75f, oy, 1f)
    }
}
