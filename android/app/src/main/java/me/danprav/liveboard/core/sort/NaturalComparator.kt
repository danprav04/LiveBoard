package me.danprav.liveboard.core.sort

import me.danprav.liveboard.core.model.FolderEntry
import me.danprav.liveboard.core.model.FolderSortMode
import me.danprav.liveboard.core.model.ImageEntry
import me.danprav.liveboard.core.model.SortMode

/**
 * Pure Kotlin natural string comparator matching Windows StrCmpLogicalW behavior
 * (case-insensitive, comparing contiguous ASCII digit runs numerically).
 */
object NaturalComparator : Comparator<String> {
    override fun compare(a: String, b: String): Int {
        var i = 0
        var j = 0
        val lenA = a.length
        val lenB = b.length

        while (i < lenA && j < lenB) {
            val chA = a[i]
            val chB = b[j]
            val digitA = chA in '0'..'9'
            val digitB = chB in '0'..'9'

            if (digitA && digitB) {
                val startA = i
                val startB = j
                while (i < lenA && a[i] in '0'..'9') i++
                while (j < lenB && b[j] in '0'..'9') j++

                var sigA = startA
                while (sigA < i && a[sigA] == '0') sigA++
                var sigB = startB
                while (sigB < j && b[sigB] == '0') sigB++

                val sigLenA = i - sigA
                val sigLenB = j - sigB

                if (sigLenA != sigLenB) {
                    return sigLenA - sigLenB
                }

                for (k in 0 until sigLenA) {
                    val cmp = a[sigA + k] - b[sigB + k]
                    if (cmp != 0) return cmp
                }

                // Same numeric value; shorter leading-zero run sorts first for determinism.
                val rawLenA = i - startA
                val rawLenB = j - startB
                if (rawLenA != rawLenB) {
                    return rawLenA - rawLenB
                }
            } else {
                val lowerA = chA.lowercaseChar()
                val lowerB = chB.lowercaseChar()
                if (lowerA != lowerB) {
                    return lowerA - lowerB
                }
                i++
                j++
            }
        }

        return (lenA - i) - (lenB - j)
    }

    fun forImages(mode: SortMode): Comparator<ImageEntry> = when (mode) {
        SortMode.NAME -> Comparator { a, b ->
            val relCmp = compare(a.relativePath, b.relativePath)
            if (relCmp != 0) relCmp else compare(a.fileName, b.fileName)
        }
        SortMode.DATE_MODIFIED -> Comparator { a, b ->
            val dateCmp = a.lastModifiedEpochMs.compareTo(b.lastModifiedEpochMs)
            if (dateCmp != 0) dateCmp else compare(a.relativePath, b.relativePath)
        }
    }

    fun forFolders(mode: FolderSortMode): Comparator<FolderEntry> = when (mode) {
        FolderSortMode.RECENT -> Comparator { a, b ->
            val dateCmp = b.lastActivityEpochMs.compareTo(a.lastActivityEpochMs)
            if (dateCmp != 0) dateCmp else compare(a.name, b.name)
        }
        FolderSortMode.NAME -> Comparator { a, b -> compare(a.name, b.name) }
    }
}
