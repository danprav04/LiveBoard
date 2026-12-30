package me.danprav.liveboard.core.image

import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.Matrix
import androidx.exifinterface.media.ExifInterface
import coil3.ImageLoader
import coil3.disk.DiskCache
import coil3.disk.directory
import coil3.memory.MemoryCache
import java.io.ByteArrayInputStream
import java.io.FileNotFoundException
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.withContext
import me.danprav.liveboard.core.model.ImageEntry
import me.danprav.liveboard.core.model.ImageMetadata
import me.danprav.liveboard.core.source.BoardSource

sealed class FullImageLoadResult {
    data class Success(
        val bitmap: Bitmap?,
        val metadata: ImageMetadata
    ) : FullImageLoadResult()

    data object Disappeared : FullImageLoadResult()

    data class Failure(val message: String) : FullImageLoadResult()
}

/**
 * Non-locking image loader mirroring ImageLoaderService.cs:
 * reads bytes via BoardSource.openInputStream, closes immediately, checks PNG/JPEG/WebP completeness,
 * retries partial writes with backoff up to ~3s, and applies EXIF orientation.
 */
class BoardImageLoader(
    private val source: BoardSource
) {
    private val retryDelaysMs = longArrayOf(60L, 100L, 140L, 180L, 220L, 250L)

    suspend fun loadFullImage(
        entry: ImageEntry,
        maxWaitMs: Long = 3_000L,
        maxDimensionPx: Int = 4096
    ): FullImageLoadResult = withContext(Dispatchers.IO) {
        val startMs = System.currentTimeMillis()
        var attempt = 0
        var lastError: String? = null
        var finalResult: FullImageLoadResult? = null

        while (finalResult == null) {
            val elapsed = System.currentTimeMillis() - startMs
            val isFinalAttempt = elapsed >= maxWaitMs

            try {
                val stream = source.openInputStream(entry.uri)
                if (stream == null) {
                    finalResult = FullImageLoadResult.Disappeared
                    continue
                }

                val bytes = stream.use { it.readBytes() }
                if (bytes.isEmpty()) {
                    lastError = "File is empty."
                } else if (!isFinalAttempt && !ImageCompleteness.isLikelyComplete(bytes, entry.fileName)) {
                    lastError = "Image file is still writing."
                } else {
                    val decoded = decodeWithExif(bytes, maxDimensionPx)
                    if (decoded != null) {
                        val (bitmap, rawWidth, rawHeight) = decoded
                        finalResult = FullImageLoadResult.Success(
                            bitmap = bitmap,
                            metadata = ImageMetadata(
                                pixelWidth = rawWidth,
                                pixelHeight = rawHeight,
                                fileSize = bytes.size.toLong(),
                                lastModifiedEpochMs = entry.lastModifiedEpochMs
                            )
                        )
                    } else {
                        lastError = "Unable to decode image."
                    }
                }
            } catch (ce: CancellationException) {
                throw ce
            } catch (_: FileNotFoundException) {
                finalResult = FullImageLoadResult.Disappeared
            } catch (e: Exception) {
                lastError = e.message ?: "Unable to read image."
            }

            if (finalResult != null) {
                break
            }

            if (isFinalAttempt) {
                finalResult = FullImageLoadResult.Failure(lastError ?: "Unable to decode image.")
                break
            }

            val delayMs = retryDelaysMs[attempt.coerceAtMost(retryDelaysMs.lastIndex)]
            attempt++
            val remaining = (maxWaitMs - (System.currentTimeMillis() - startMs)).coerceAtLeast(25L)
            delay(delayMs.coerceIn(25L, remaining))
        }

        finalResult ?: FullImageLoadResult.Failure(lastError ?: "Unable to decode image.")
    }

    private fun decodeWithExif(bytes: ByteArray, maxDimensionPx: Int): Triple<Bitmap, Int, Int>? {
        val boundsOpts = BitmapFactory.Options().apply { inJustDecodeBounds = true }
        BitmapFactory.decodeByteArray(bytes, 0, bytes.size, boundsOpts)
        val rawW = boundsOpts.outWidth
        val rawH = boundsOpts.outHeight
        if (rawW <= 0 || rawH <= 0) return null

        var sampleSize = 1
        while ((rawW / sampleSize) > maxDimensionPx || (rawH / sampleSize) > maxDimensionPx) {
            sampleSize *= 2
        }

        val decodeOpts = BitmapFactory.Options().apply {
            inSampleSize = sampleSize
            inPreferredConfig = Bitmap.Config.ARGB_8888
        }
        val base = BitmapFactory.decodeByteArray(bytes, 0, bytes.size, decodeOpts) ?: return null

        val orientation = runCatching {
            ByteArrayInputStream(bytes).use { stream ->
                ExifInterface(stream).getAttributeInt(
                    ExifInterface.TAG_ORIENTATION,
                    ExifInterface.ORIENTATION_NORMAL
                )
            }
        }.getOrDefault(ExifInterface.ORIENTATION_NORMAL)

        val rotated = applyExifOrientation(base, orientation)
        val finalW = if (isSwappedOrientation(orientation)) rawH else rawW
        val finalH = if (isSwappedOrientation(orientation)) rawW else rawH
        return Triple(rotated, finalW, finalH)
    }

    private fun isSwappedOrientation(orientation: Int): Boolean =
        orientation == ExifInterface.ORIENTATION_TRANSPOSE ||
            orientation == ExifInterface.ORIENTATION_ROTATE_90 ||
            orientation == ExifInterface.ORIENTATION_TRANSVERSE ||
            orientation == ExifInterface.ORIENTATION_ROTATE_270

    private fun applyExifOrientation(bitmap: Bitmap, orientation: Int): Bitmap {
        val matrix = Matrix()
        when (orientation) {
            ExifInterface.ORIENTATION_FLIP_HORIZONTAL -> matrix.setScale(-1f, 1f)
            ExifInterface.ORIENTATION_ROTATE_180 -> matrix.setRotate(180f)
            ExifInterface.ORIENTATION_FLIP_VERTICAL -> matrix.setScale(1f, -1f)
            ExifInterface.ORIENTATION_TRANSPOSE -> {
                matrix.setRotate(90f)
                matrix.postScale(-1f, 1f)
            }
            ExifInterface.ORIENTATION_ROTATE_90 -> matrix.setRotate(90f)
            ExifInterface.ORIENTATION_TRANSVERSE -> {
                matrix.setRotate(-90f)
                matrix.postScale(-1f, 1f)
            }
            ExifInterface.ORIENTATION_ROTATE_270 -> matrix.setRotate(-90f)
            else -> return bitmap
        }
        return runCatching {
            val transformed = Bitmap.createBitmap(bitmap, 0, 0, bitmap.width, bitmap.height, matrix, true)
            if (transformed != bitmap) bitmap.recycle()
            transformed
        }.getOrDefault(bitmap)
    }

    companion object {
        fun buildThumbnailImageLoader(context: Context): ImageLoader =
            ImageLoader.Builder(context)
                .memoryCache {
                    MemoryCache.Builder()
                        .maxSizePercent(context, 0.25)
                        .build()
                }
                .diskCache {
                    DiskCache.Builder()
                        .directory(context.cacheDir.resolve("coil_thumbnails"))
                        .maxSizeBytes(128L * 1024L * 1024L)
                        .build()
                }
                .build()
    }
}
