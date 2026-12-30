package me.danprav.liveboard

import me.danprav.liveboard.core.model.ImageEntry
import me.danprav.liveboard.core.model.SortMode
import me.danprav.liveboard.core.sort.NaturalComparator
import org.junit.Assert.assertEquals
import org.junit.Test

class NaturalComparatorTest {
    @Test
    fun sortsNumbersNaturallyAndCaseInsensitively() {
        val names = listOf("board10.png", "Board2.png", "board1.png", "board02.png", "board20.png")
        val sorted = names.sortedWith(NaturalComparator)
        assertEquals(
            listOf("board1.png", "Board2.png", "board02.png", "board10.png", "board20.png"),
            sorted
        )
    }

    @Test
    fun handlesHugeNumbersWithoutOverflow() {
        val a = "img_99999999999999999999999991.png"
        val b = "img_99999999999999999999999992.png"
        assertEquals(listOf(a, b), listOf(b, a).sortedWith(NaturalComparator))
    }

    @Test
    fun sortsImagesByDateModified() {
        val e1 = ImageEntry("1", "u1", "b.png", "b.png", "p", "pu", 10L, 200L)
        val e2 = ImageEntry("2", "u2", "a.png", "a.png", "p", "pu", 10L, 100L)
        val sorted = listOf(e1, e2).sortedWith(NaturalComparator.forImages(SortMode.DATE_MODIFIED))
        assertEquals(listOf("2", "1"), sorted.map { it.id })
    }
}
