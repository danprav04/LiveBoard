package me.danprav.liveboard

import android.graphics.Bitmap
import java.io.InputStream
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.test.StandardTestDispatcher
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.advanceTimeBy
import kotlinx.coroutines.test.advanceUntilIdle
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import me.danprav.liveboard.core.image.FullImageLoadResult
import me.danprav.liveboard.core.model.AppSettings
import me.danprav.liveboard.core.model.ImageEntry
import me.danprav.liveboard.core.model.ImageMetadata
import me.danprav.liveboard.core.model.ImageZoomState
import me.danprav.liveboard.core.model.SortMode
import me.danprav.liveboard.core.settings.SettingsStore
import me.danprav.liveboard.core.source.BoardSource
import me.danprav.liveboard.core.source.SubfolderRef
import me.danprav.liveboard.core.watch.BoardWatcher
import me.danprav.liveboard.ui.state.MainController
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.asStateFlow

private class FakeSettingsStore(initial: AppSettings = AppSettings()) : SettingsStore {
    private val state = MutableStateFlow(initial)
    override val settings: Flow<AppSettings> = state.asStateFlow()
    override suspend fun load(): AppSettings = state.value
    override suspend fun update(transform: (AppSettings) -> AppSettings) {
        state.value = transform(state.value)
    }
}

private class FakeBoardSource : BoardSource {
    val folders = linkedMapOf<String, String>() // uri -> displayName
    val subfolders = linkedMapOf<String, MutableList<SubfolderRef>>()
    val images = linkedMapOf<String, MutableList<ImageEntry>>() // direct folder uri -> images
    val changeFlow = MutableSharedFlow<Unit>(extraBufferCapacity = 16)

    override suspend fun exists(uri: String): Boolean =
        uri in folders || images.values.flatten().any { it.uri == uri }

    override suspend fun getFolderDisplayName(folderUri: String): String =
        folders[folderUri] ?: folderUri.substringAfterLast('/')

    override suspend fun getParentFolderUri(folderUri: String): String? =
        subfolders.entries.firstOrNull { (_, list) -> list.any { it.uri == folderUri } }?.key

    override suspend fun isPathWithinFolder(
        rootFolderUri: String,
        candidateUri: String,
        includeSubfolders: Boolean
    ): Boolean {
        val direct = images[rootFolderUri]?.any { it.uri == candidateUri } == true
        if (direct) return true
        if (!includeSubfolders) return false
        return scanImages(rootFolderUri, true).any { it.uri == candidateUri }
    }

    override suspend fun relativeFolderPath(rootFolderUri: String, folderUri: String): String =
        if (rootFolderUri == folderUri) getFolderDisplayName(rootFolderUri)
        else getFolderDisplayName(folderUri)

    override suspend fun listDirectSubfolders(folderUri: String): List<SubfolderRef> =
        subfolders[folderUri]?.toList() ?: emptyList()

    override suspend fun listDirectImages(folderUri: String): List<ImageEntry> =
        images[folderUri]?.toList() ?: emptyList()

    override suspend fun scanImages(folderUri: String, watchSubfolders: Boolean, maxFiles: Int): List<ImageEntry> {
        val out = ArrayList<ImageEntry>()
        out.addAll(images[folderUri].orEmpty())
        if (watchSubfolders) {
            for (sub in subfolders[folderUri].orEmpty()) {
                out.addAll(scanImages(sub.uri, true, maxFiles))
            }
        }
        return out.take(maxFiles)
    }

    override suspend fun inspectSingleImage(imageUri: String): ImageEntry? =
        images.values.flatten().firstOrNull { it.uri == imageUri }

    override fun openInputStream(imageUri: String): InputStream? = null

    override fun observeChanges(folderUri: String): Flow<Unit> = changeFlow
}

@OptIn(ExperimentalCoroutinesApi::class)
class MainControllerTest {

    private fun image(folderUri: String, name: String, modifiedMs: Long): ImageEntry =
        ImageEntry(
            id = "$folderUri/$name",
            uri = "$folderUri/$name",
            fileName = name,
            relativePath = name,
            parentFolderId = folderUri,
            parentFolderUri = folderUri,
            fileSize = 1024L,
            lastModifiedEpochMs = modifiedMs
        )

    private fun createController(
        scope: TestScope,
        source: FakeBoardSource,
        settings: FakeSettingsStore
    ): MainController {
        val activeWatcher = BoardWatcher(source, scope.backgroundScope, baseIntervalMs = 60_000L, coalesceDelayMs = 0L)
        val defaultWatcher = BoardWatcher(source, scope.backgroundScope, baseIntervalMs = 60_000L, coalesceDelayMs = 0L)
        return MainController(
            source = source,
            settingsStore = settings,
            scope = scope.backgroundScope,
            activeWatcher = activeWatcher,
            defaultWatcher = defaultWatcher,
            loadFullImageOverride = { entry ->
                FullImageLoadResult.Success(
                    bitmap = null,
                    metadata = ImageMetadata(100, 100, entry.fileSize, entry.lastModifiedEpochMs)
                )
            }
        )
    }

    @Test
    fun startupOpensBrowserWhenDefaultFolderConfigured() = runTest(StandardTestDispatcher()) {
        val source = FakeBoardSource()
        source.folders["root"] = "Gemini Whiteboards"
        source.folders["root/lesson1"] = "Lesson 1"
        source.subfolders["root"] = mutableListOf(
            SubfolderRef("root/lesson1", "root/lesson1", "root", "lesson1", "Lesson 1", 100L)
        )
        source.images["root/lesson1"] = mutableListOf(image("root/lesson1", "1.png", 100L))

        val settings = FakeSettingsStore(AppSettings(defaultFolderUri = "root", openPickerOnLaunch = true))
        val controller = createController(this, source, settings)

        controller.initialize()
        runCurrent()

        assertTrue(controller.uiState.value.isFolderBrowserOpen)
        assertEquals(1, controller.uiState.value.browserFolders.size)
        controller.dispose()
    }

    @Test
    fun autoFollowOffShowsJumpBannerAndPreservesSlide() = runTest(StandardTestDispatcher()) {
        val source = FakeBoardSource()
        source.folders["lesson1"] = "Lesson 1"
        source.images["lesson1"] = mutableListOf(
            image("lesson1", "1.png", 100L),
            image("lesson1", "2.png", 200L)
        )
        val settings = FakeSettingsStore(AppSettings(openPickerOnLaunch = false))
        val controller = createController(this, source, settings)

        controller.openFolder("lesson1", allowAutoBrowserRedirect = false)
        runCurrent()
        assertEquals(0, controller.uiState.value.currentIndex)

        controller.toggleAutoFollow() // pause
        source.images["lesson1"]!!.add(image("lesson1", "3.png", 300L))
        source.changeFlow.emit(Unit)
        runCurrent()

        assertEquals(0, controller.uiState.value.currentIndex)
        assertNotNull(controller.uiState.value.newImageBannerText)

        controller.jumpToLatest()
        runCurrent()
        assertEquals(2, controller.uiState.value.currentIndex)
        assertNull(controller.uiState.value.newImageBannerText)
        controller.dispose()
    }

    @Test
    fun notifiesUnwatchedSubfolderAndDismissesOnJump() = runTest(StandardTestDispatcher()) {
        val source = FakeBoardSource()
        source.folders["root"] = "Whiteboards"
        source.folders["root/l1"] = "Lesson 1"
        source.folders["root/l2"] = "Lesson 2"
        source.subfolders["root"] = mutableListOf(
            SubfolderRef("l1", "root/l1", "root", "l1", "Lesson 1", 100L),
            SubfolderRef("l2", "root/l2", "root", "l2", "Lesson 2", 100L)
        )
        source.images["root/l1"] = mutableListOf(image("root/l1", "1.png", 100L))
        source.images["root/l2"] = mutableListOf(image("root/l2", "1.png", 100L))

        val settings = FakeSettingsStore(AppSettings(defaultFolderUri = "root", openPickerOnLaunch = false))
        val controller = createController(this, source, settings)
        controller.initialize()
        runCurrent()
        controller.openFolder("root/l1", allowAutoBrowserRedirect = false)
        runCurrent()

        // New board arrives in unwatched Lesson 2.
        source.images["root/l2"]!!.add(image("root/l2", "2.png", 500L))
        source.changeFlow.emit(Unit)
        runCurrent()

        val notif = controller.uiState.value.defaultFolderNotification
        assertNotNull(notif)
        assertEquals("Lesson 2", notif!!.folderDisplayName)
        assertEquals("New image", notif.headline)

        controller.jumpToDefaultFolderNotification()
        runCurrent()
        assertNull(controller.uiState.value.defaultFolderNotification)
        assertEquals("root/l2", controller.uiState.value.watchedFolderUri)
        assertEquals(1, controller.uiState.value.currentIndex)
        controller.dispose()
    }

    @Test
    fun remembersZoomStatePerImageAndClearsOnDelete() = runTest(StandardTestDispatcher()) {
        val source = FakeBoardSource()
        source.folders["l1"] = "L1"
        source.images["l1"] = mutableListOf(
            image("l1", "1.png", 100L),
            image("l1", "2.png", 200L)
        )
        val settings = FakeSettingsStore()
        val controller = createController(this, source, settings)
        controller.openFolder("l1", allowAutoBrowserRedirect = false)
        runCurrent()

        controller.saveZoomState("l1/1.png", ImageZoomState(2.5f, 0.3f, 0.4f))
        controller.selectSlide(1)
        runCurrent()
        assertEquals(100, controller.uiState.value.zoomPercent)

        controller.selectSlide(0)
        runCurrent()
        assertEquals(250, controller.uiState.value.zoomPercent)

        // Delete active zoomed image -> moves to neighbor cleanly and clears saved zoom.
        source.images["l1"]!!.removeAt(0)
        source.changeFlow.emit(Unit)
        runCurrent()
        assertEquals(0, controller.uiState.value.currentIndex)
        assertNull(controller.uiState.value.zoomStates["l1/1.png"])
        controller.dispose()
    }
}
