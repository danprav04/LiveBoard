package me.danprav.liveboard.ui.state

import android.graphics.Bitmap
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import me.danprav.liveboard.core.browser.FolderBrowser
import me.danprav.liveboard.core.image.BoardImageLoader
import me.danprav.liveboard.core.image.FullImageLoadResult
import me.danprav.liveboard.core.model.AppSettings
import me.danprav.liveboard.core.model.DefaultFolderChangeKind
import me.danprav.liveboard.core.model.FolderChangeNotification
import me.danprav.liveboard.core.model.FolderEntry
import me.danprav.liveboard.core.model.FolderSnapshot
import me.danprav.liveboard.core.model.FolderSnapshotKind
import me.danprav.liveboard.core.model.FolderSortMode
import me.danprav.liveboard.core.model.ImageEntry
import me.danprav.liveboard.core.model.ImageMetadata
import me.danprav.liveboard.core.model.ImageZoomState
import me.danprav.liveboard.core.model.SortMode
import me.danprav.liveboard.core.model.ThemeMode
import me.danprav.liveboard.core.settings.SettingsStore
import me.danprav.liveboard.core.sort.NaturalComparator
import me.danprav.liveboard.core.source.BoardSource
import me.danprav.liveboard.core.text.BidiText
import me.danprav.liveboard.core.watch.BoardWatcher

data class ActiveSlideFrame(
    val entryId: String,
    val bitmap: Bitmap?,
    val metadata: ImageMetadata?,
    val errorMessage: String? = null
)

data class MainUiState(
    val initialized: Boolean = false,
    val watchedFolderUri: String? = null,
    val watchedFolderName: String = "",
    val isSingleExternalImage: Boolean = false,
    val items: List<ImageEntry> = emptyList(),
    val currentIndex: Int = -1,
    val currentSlide: ActiveSlideFrame? = null,
    val autoFollow: Boolean = true,
    val isFilmstripVisible: Boolean = false,
    val isFullscreen: Boolean = false,
    val isSettingsOpen: Boolean = false,
    val isFolderBrowserOpen: Boolean = false,
    val browserFolderUri: String? = null,
    val browserFolderName: String = "Folders",
    val canBrowserGoUp: Boolean = false,
    val canBrowserJumpToDefault: Boolean = false,
    val canSetBrowserAsDefault: Boolean = false,
    val browserSearchText: String = "",
    val browserSortMode: FolderSortMode = FolderSortMode.RECENT,
    val isBrowserLoading: Boolean = false,
    val browserFolders: List<FolderEntry> = emptyList(),
    val settings: AppSettings = AppSettings(),
    val defaultFolderName: String = "",
    val hasValidDefaultFolder: Boolean = false,
    val zoomStates: Map<String, ImageZoomState> = emptyMap(),
    val zoomPercent: Int = 100,
    val toastText: String? = null,
    val newImageBannerText: String? = null,
    val defaultFolderNotification: FolderChangeNotification? = null,
    val hudVisible: Boolean = true,
    val hudInteractionTick: Long = 0L
) {
    val hasFolder: Boolean get() = !watchedFolderUri.isNullOrBlank() || isSingleExternalImage
    val hasImages: Boolean get() = items.isNotEmpty()
    val showWelcomeState: Boolean get() = !hasFolder && !isFolderBrowserOpen
    val isWaitingForImages: Boolean get() = !watchedFolderUri.isNullOrBlank() && items.isEmpty() && !isSingleExternalImage
    val currentItem: ImageEntry? get() = items.getOrNull(currentIndex)
    val counterText: String get() = if (items.isEmpty() || currentIndex < 0) "0 / 0" else "${currentIndex + 1} / ${items.size}"
    val canGoPrevious: Boolean get() = currentIndex > 0
    val canGoNext: Boolean get() = currentIndex >= 0 && currentIndex < items.lastIndex
    val isCurrentSlideZoomed: Boolean
        get() = currentItem?.let { zoomStates[it.id]?.isZoomed == true } == true

    val formattedCurrentFileName: String
        get() = currentItem?.let { BidiText.formatFileName(it.fileName) }.orEmpty()

    val formattedWatchedFolderName: String
        get() = BidiText.formatSegment(watchedFolderName)

    val browserEmptyMessage: String
        get() = if (browserSearchText.isBlank()) {
            "No subfolders in this directory yet"
        } else {
            "No folders matching \"${BidiText.formatSegment(browserSearchText.trim())}\""
        }

    val sortLabel: String get() = if (settings.sortMode == SortMode.DATE_MODIFIED) "Date" else "Name"
    val browserSortLabel: String get() = if (browserSortMode == FolderSortMode.RECENT) "Recent" else "Name"
    val themeLabel: String
        get() = when (settings.themeMode) {
            ThemeMode.DARK -> "Dark"
            ThemeMode.LIGHT -> "Light"
            ThemeMode.SYSTEM -> "System"
        }
}

/**
 * Source-agnostic state machine mirroring Windows MainViewModel.cs (v1.5.0).
 * Keeps UI pure and enables deterministic unit testing with fake BoardSource/SettingsStore.
 */
class MainController(
    private val source: BoardSource,
    private val settingsStore: SettingsStore,
    private val scope: CoroutineScope,
    private val imageLoader: BoardImageLoader? = null,
    private val folderBrowser: FolderBrowser = FolderBrowser(source),
    private val activeWatcher: BoardWatcher = BoardWatcher(source, scope, baseIntervalMs = 2_000L),
    private val defaultWatcher: BoardWatcher = BoardWatcher(source, scope, baseIntervalMs = 4_000L),
    private val loadFullImageOverride: (suspend (ImageEntry) -> FullImageLoadResult)? = null
) {
    private val _uiState = MutableStateFlow(MainUiState())
    val uiState: StateFlow<MainUiState> = _uiState.asStateFlow()

    private var allBrowserEntries: List<FolderEntry> = emptyList()
    private var pendingInitialSelectId: String? = null
    private var latestAddedId: String? = null
    private var pendingNewCount: Int = 0
    private var browserAutoOpenedForEmptyFolder: Boolean = false
    private var watchedDefaultFolderRoot: String? = null
    private val pendingDefaultChanges = LinkedHashMap<String, DefaultFolderChangeKind>()

    private var activeLoadJob: Job? = null
    private var pendingNewLoadJob: Job? = null
    private var browserLoadJob: Job? = null
    private var toastJob: Job? = null
    private var loadRequestId: Long = 0L
    private var pendingNewRequestId: Long = 0L
    private var browserScanId: Long = 0L

    init {
        scope.launch {
            activeWatcher.snapshots.collect { snapshot ->
                onActiveSnapshot(snapshot)
            }
        }
        scope.launch {
            defaultWatcher.snapshots.collect { snapshot ->
                onDefaultFolderSnapshot(snapshot)
            }
        }
    }

    fun initialize(initialImageUri: String? = null, initialFolderUri: String? = null) {
        scope.launch {
            val loaded = settingsStore.load()
            _uiState.update { it.copy(settings = loaded) }
            syncDefaultFolderWatcher(loaded.defaultFolderUri, resetNotification = true)

            if (!initialImageUri.isNullOrBlank()) {
                openSingleExternalImage(initialImageUri)
                _uiState.update { it.copy(initialized = true) }
                return@launch
            }
            if (!initialFolderUri.isNullOrBlank() && source.exists(initialFolderUri)) {
                openFolder(initialFolderUri, allowAutoBrowserRedirect = true)
                _uiState.update { it.copy(initialized = true) }
                return@launch
            }

            val defaultValid = !loaded.defaultFolderUri.isNullOrBlank() && source.exists(loaded.defaultFolderUri)
            val lastValid = !loaded.lastWatchedFolderUri.isNullOrBlank() && source.exists(loaded.lastWatchedFolderUri)
            val startFolder = when {
                defaultValid -> loaded.defaultFolderUri!!
                lastValid -> loaded.lastWatchedFolderUri!!
                else -> null
            }

            if (startFolder != null) {
                val hasSubfolders = folderBrowser.hasVisibleSubfolders(startFolder)
                val hasDirectImages = folderBrowser.hasDirectSupportedImages(startFolder)
                if (loaded.openPickerOnLaunch && (defaultValid || hasSubfolders)) {
                    browseFolder(startFolder)
                } else if (!hasDirectImages && hasSubfolders && !loaded.watchSubfolders) {
                    browseFolder(startFolder)
                } else {
                    openFolder(startFolder, allowAutoBrowserRedirect = true)
                }
            }

            _uiState.update { it.copy(initialized = true) }
        }
    }

    fun setForeground(isForeground: Boolean) {
        activeWatcher.setPaused(!isForeground)
        defaultWatcher.setPaused(!isForeground)
    }

    fun refreshActiveNow() {
        activeWatcher.requestImmediateScan()
        defaultWatcher.requestImmediateScan()
    }

    fun onUserInteraction() {
        _uiState.update {
            it.copy(hudVisible = true, hudInteractionTick = it.hudInteractionTick + 1L)
        }
    }

    fun toggleHudVisibility() {
        _uiState.update {
            val next = !it.hudVisible
            it.copy(hudVisible = next, hudInteractionTick = it.hudInteractionTick + 1L)
        }
    }

    fun hideHud() {
        _uiState.update { it.copy(hudVisible = false) }
    }

    fun openSingleExternalImage(imageUri: String) {
        scope.launch {
            val entry = source.inspectSingleImage(imageUri)
            if (entry == null) {
                showToast("Unsupported or unreadable image")
                return@launch
            }
            activeWatcher.stopWatching()
            cancelAllLoads()
            pendingInitialSelectId = null
            latestAddedId = null
            pendingNewCount = 0
            browserAutoOpenedForEmptyFolder = false

            _uiState.update {
                it.copy(
                    watchedFolderUri = null,
                    watchedFolderName = entry.fileName,
                    isSingleExternalImage = true,
                    isFolderBrowserOpen = false,
                    isSettingsOpen = false,
                    items = listOf(entry),
                    currentIndex = 0,
                    currentSlide = null,
                    newImageBannerText = null,
                    zoomStates = emptyMap(),
                    zoomPercent = 100
                )
            }
            loadSlide(entry, resetZoom = true)
        }
    }

    fun openFolder(
        folderUri: String,
        initialSelectImageId: String? = null,
        allowAutoBrowserRedirect: Boolean = true
    ) {
        scope.launch {
            if (!source.exists(folderUri)) {
                showToast("Folder not accessible")
                return@launch
            }
            val displayName = source.getFolderDisplayName(folderUri)
            val currentSettings = _uiState.value.settings

            if (allowAutoBrowserRedirect && initialSelectImageId == null && !currentSettings.watchSubfolders) {
                val hasDirect = folderBrowser.hasDirectSupportedImages(folderUri)
                val hasSubs = folderBrowser.hasVisibleSubfolders(folderUri)
                if (!hasDirect && hasSubs) {
                    browserAutoOpenedForEmptyFolder = true
                    browseFolder(folderUri)
                    return@launch
                }
            }

            browserAutoOpenedForEmptyFolder = false
            cancelAllLoads()
            pendingInitialSelectId = initialSelectImageId
            latestAddedId = null
            pendingNewCount = 0

            val updatedSettings = currentSettings.copy(lastWatchedFolderUri = folderUri)
            settingsStore.update { it.copy(lastWatchedFolderUri = folderUri) }

            _uiState.update {
                it.copy(
                    watchedFolderUri = folderUri,
                    watchedFolderName = displayName,
                    isSingleExternalImage = false,
                    isFolderBrowserOpen = false,
                    isSettingsOpen = false,
                    items = emptyList(),
                    currentIndex = -1,
                    currentSlide = null,
                    newImageBannerText = null,
                    zoomStates = emptyMap(),
                    zoomPercent = 100,
                    settings = updatedSettings,
                    hudVisible = true,
                    hudInteractionTick = it.hudInteractionTick + 1L
                )
            }

            // Dismiss unwatched notification if opening the notified folder.
            val notif = _uiState.value.defaultFolderNotification
            if (notif != null && isImageActivelyWatched(notif.imageUri)) {
                dismissDefaultFolderNotification()
            }

            activeWatcher.startWatching(folderUri, updatedSettings.watchSubfolders, updatedSettings.sortMode)
        }
    }

    fun browseFolder(folderUri: String) {
        scope.launch {
            if (!source.exists(folderUri)) {
                showToast("Folder not accessible")
                return@launch
            }
            val name = source.getFolderDisplayName(folderUri)
            val canUp = source.getParentFolderUri(folderUri) != null
            val defaultUri = _uiState.value.settings.defaultFolderUri
            val hasValidDef = !defaultUri.isNullOrBlank() && source.exists(defaultUri)

            _uiState.update {
                it.copy(
                    isFolderBrowserOpen = true,
                    isSettingsOpen = false,
                    browserFolderUri = folderUri,
                    browserFolderName = name,
                    canBrowserGoUp = canUp,
                    canBrowserJumpToDefault = hasValidDef && folderUri != defaultUri,
                    canSetBrowserAsDefault = folderUri != defaultUri,
                    browserSearchText = ""
                )
            }
            refreshBrowserEntries(folderUri)
        }
    }

    fun openFolderBrowserSmart() {
        val state = _uiState.value
        if (state.isFolderBrowserOpen && state.hasFolder) {
            closeFolderBrowser()
            return
        }
        val target = when {
            state.hasValidDefaultFolder && !state.settings.defaultFolderUri.isNullOrBlank() ->
                state.settings.defaultFolderUri
            !state.watchedFolderUri.isNullOrBlank() -> state.watchedFolderUri
            !state.settings.lastWatchedFolderUri.isNullOrBlank() -> state.settings.lastWatchedFolderUri
            else -> null
        }
        if (target != null) {
            browseFolder(target)
        } else {
            showToast("Choose a folder first")
        }
    }

    fun closeFolderBrowser() {
        if (!_uiState.value.hasFolder) return
        browserLoadJob?.cancel()
        _uiState.update { it.copy(isFolderBrowserOpen = false) }
    }

    fun browserGoUp() {
        val current = _uiState.value.browserFolderUri ?: return
        scope.launch {
            val parent = source.getParentFolderUri(current) ?: return@launch
            browseFolder(parent)
        }
    }

    fun browserRefresh() {
        val current = _uiState.value.browserFolderUri ?: return
        refreshBrowserEntries(current)
    }

    fun setBrowserSearchText(query: String) {
        _uiState.update { it.copy(browserSearchText = query) }
        applyBrowserFilterAndSort()
    }

    fun toggleBrowserSortMode() {
        val next = if (_uiState.value.browserSortMode == FolderSortMode.RECENT) {
            FolderSortMode.NAME
        } else {
            FolderSortMode.RECENT
        }
        _uiState.update { it.copy(browserSortMode = next) }
        applyBrowserFilterAndSort()
    }

    fun watchCurrentBrowserFolder() {
        val current = _uiState.value.browserFolderUri ?: return
        openFolder(current, allowAutoBrowserRedirect = false)
    }

    fun goToDefaultFolder() {
        val defaultUri = _uiState.value.settings.defaultFolderUri
        if (defaultUri.isNullOrBlank()) {
            openSettings()
            showToast("Set a default folder first")
            return
        }
        browseFolder(defaultUri)
    }

    fun setDefaultFolder(folderUri: String?) {
        scope.launch {
            val normalized = folderUri?.takeIf { it.isNotBlank() }
            settingsStore.update { it.copy(defaultFolderUri = normalized) }
            val newSettings = _uiState.value.settings.copy(defaultFolderUri = normalized)
            val valid = normalized != null && source.exists(normalized)
            val name = if (valid && normalized != null) source.getFolderDisplayName(normalized) else ""
            _uiState.update {
                it.copy(
                    settings = newSettings,
                    hasValidDefaultFolder = valid,
                    defaultFolderName = name,
                    canBrowserJumpToDefault = valid && it.browserFolderUri != normalized,
                    canSetBrowserAsDefault = it.browserFolderUri != null && it.browserFolderUri != normalized
                )
            }
            syncDefaultFolderWatcher(normalized, resetNotification = true)
            showToast(if (normalized == null) "Default folder cleared" else "Default folder saved")
        }
    }

    fun useCurrentAsDefaultFolder() {
        val current = _uiState.value.watchedFolderUri ?: return
        setDefaultFolder(current)
    }

    fun setOpenPickerOnLaunch(enabled: Boolean) {
        scope.launch {
            settingsStore.update { it.copy(openPickerOnLaunch = enabled) }
            _uiState.update { it.copy(settings = it.settings.copy(openPickerOnLaunch = enabled)) }
        }
    }

    fun setWatchSubfolders(enabled: Boolean) {
        scope.launch {
            settingsStore.update { it.copy(watchSubfolders = enabled) }
            _uiState.update { it.copy(settings = it.settings.copy(watchSubfolders = enabled)) }
            showToast(if (enabled) "Watching subfolders" else "Top folder only")

            val watched = _uiState.value.watchedFolderUri
            if (!watched.isNullOrBlank()) {
                activeWatcher.startWatching(watched, enabled, _uiState.value.settings.sortMode)
            }
            val notif = _uiState.value.defaultFolderNotification
            if (notif != null && isImageActivelyWatched(notif.imageUri)) {
                dismissDefaultFolderNotification()
            }
        }
    }

    fun setKeepScreenAwake(enabled: Boolean) {
        scope.launch {
            settingsStore.update { it.copy(keepScreenAwake = enabled) }
            _uiState.update { it.copy(settings = it.settings.copy(keepScreenAwake = enabled)) }
            showToast(if (enabled) "Screen stays awake" else "Normal screen timeout")
        }
    }

    fun setThemeMode(mode: ThemeMode) {
        scope.launch {
            settingsStore.update { it.copy(themeMode = mode) }
            _uiState.update { it.copy(settings = it.settings.copy(themeMode = mode)) }
            val label = when (mode) {
                ThemeMode.DARK -> "Dark canvas"
                ThemeMode.LIGHT -> "Light whiteboard"
                ThemeMode.SYSTEM -> "System theme"
            }
            showToast(label)
        }
    }

    fun cycleThemeMode() {
        val next = when (_uiState.value.settings.themeMode) {
            ThemeMode.DARK -> ThemeMode.LIGHT
            ThemeMode.LIGHT -> ThemeMode.SYSTEM
            ThemeMode.SYSTEM -> ThemeMode.DARK
        }
        setThemeMode(next)
    }

    fun toggleDarkLightTheme() {
        val next = if (_uiState.value.settings.themeMode == ThemeMode.LIGHT) {
            ThemeMode.DARK
        } else {
            ThemeMode.LIGHT
        }
        setThemeMode(next)
    }

    fun toggleSortMode() {
        scope.launch {
            val next = if (_uiState.value.settings.sortMode == SortMode.NAME) {
                SortMode.DATE_MODIFIED
            } else {
                SortMode.NAME
            }
            settingsStore.update { it.copy(sortMode = next) }
            _uiState.update { it.copy(settings = it.settings.copy(sortMode = next)) }
            activeWatcher.updateSortMode(next)
            showToast(if (next == SortMode.NAME) "Sorted by Name" else "Sorted by Date Modified")
        }
    }

    fun toggleAutoFollow() {
        val next = !_uiState.value.autoFollow
        _uiState.update { it.copy(autoFollow = next) }
        showToast(if (next) "Auto-Follow on" else "Auto-Follow paused")
        if (next && _uiState.value.newImageBannerText != null && latestAddedId != null) {
            jumpToLatest()
        }
    }

    fun toggleFilmstrip() {
        _uiState.update { it.copy(isFilmstripVisible = !it.isFilmstripVisible) }
    }

    fun toggleFullscreen() {
        _uiState.update { it.copy(isFullscreen = !it.isFullscreen) }
    }

    fun setFullscreen(enabled: Boolean) {
        _uiState.update { it.copy(isFullscreen = enabled) }
    }

    fun openSettings() {
        _uiState.update { it.copy(isSettingsOpen = true) }
    }

    fun closeSettings() {
        _uiState.update { it.copy(isSettingsOpen = false) }
    }

    fun selectSlide(index: Int, resetZoom: Boolean = false) {
        val items = _uiState.value.items
        if (index !in items.indices) return
        val item = items[index]
        if (item.id == latestAddedId) {
            clearNewImageBanner()
        }
        val savedZoom = if (resetZoom) null else _uiState.value.zoomStates[item.id]
        val zoomPercent = ((savedZoom?.scale ?: 1f) * 100f).toInt()
        _uiState.update {
            it.copy(
                currentIndex = index,
                zoomPercent = zoomPercent,
                zoomStates = if (resetZoom) it.zoomStates - item.id else it.zoomStates,
                hudInteractionTick = it.hudInteractionTick + 1L
            )
        }
        pendingNewLoadJob?.cancel()
        loadSlide(item, resetZoom = resetZoom)
    }

    fun goPrevious() {
        if (_uiState.value.canGoPrevious) selectSlide(_uiState.value.currentIndex - 1)
    }

    fun goNext() {
        if (_uiState.value.canGoNext) selectSlide(_uiState.value.currentIndex + 1)
    }

    fun goFirst() {
        if (_uiState.value.items.isNotEmpty()) selectSlide(0)
    }

    fun goLast() {
        if (_uiState.value.items.isNotEmpty()) selectSlide(_uiState.value.items.lastIndex)
    }

    fun jumpToLatest() {
        val targetId = latestAddedId ?: return
        val idx = _uiState.value.items.indexOfFirst { it.id == targetId }
        if (idx >= 0) {
            clearNewImageBanner()
            selectSlide(idx, resetZoom = true)
        }
    }

    fun saveZoomState(imageId: String, state: ImageZoomState?) {
        _uiState.update { current ->
            val updatedMap = if (state == null || !state.isZoomed) {
                current.zoomStates - imageId
            } else {
                current.zoomStates + (imageId to state)
            }
            val pct = if (current.currentItem?.id == imageId) {
                ((state?.scale ?: 1f) * 100f).toInt()
            } else {
                current.zoomPercent
            }
            current.copy(zoomStates = updatedMap, zoomPercent = pct)
        }
    }

    fun resetCurrentZoom() {
        val item = _uiState.value.currentItem ?: return
        saveZoomState(item.id, null)
    }

    fun jumpToDefaultFolderNotification() {
        val notification = _uiState.value.defaultFolderNotification ?: return
        dismissDefaultFolderNotification()
        _uiState.update { it.copy(isSettingsOpen = false) }

        scope.launch {
            val fileExists = source.exists(notification.imageUri)
            val dirExists = source.exists(notification.folderUri)
            if (!fileExists) {
                if (dirExists) {
                    openFolder(notification.folderUri, allowAutoBrowserRedirect = false)
                    showToast("Image was removed — opened folder")
                } else {
                    showToast("Folder no longer exists")
                }
                return@launch
            }

            if (_uiState.value.watchedFolderUri == notification.folderUri) {
                val existingIdx = _uiState.value.items.indexOfFirst { it.id == notification.imageId }
                if (existingIdx >= 0) {
                    _uiState.update { it.copy(isFolderBrowserOpen = false) }
                    selectSlide(existingIdx, resetZoom = true)
                    return@launch
                }
            }

            openFolder(
                folderUri = notification.folderUri,
                initialSelectImageId = notification.imageId,
                allowAutoBrowserRedirect = false
            )
        }
    }

    fun dismissDefaultFolderNotification() {
        pendingDefaultChanges.clear()
        _uiState.update { it.copy(defaultFolderNotification = null) }
    }

    fun showToast(text: String, durationMs: Long = 2_400L) {
        toastJob?.cancel()
        _uiState.update { it.copy(toastText = text) }
        toastJob = scope.launch {
            delay(durationMs)
            _uiState.update { current ->
                if (current.toastText == text) current.copy(toastText = null) else current
            }
        }
    }

    private fun refreshBrowserEntries(folderUri: String) {
        browserLoadJob?.cancel()
        val reqId = ++browserScanId
        _uiState.update { it.copy(isBrowserLoading = true) }
        browserLoadJob = scope.launch {
            val entries = folderBrowser.listSubfolders(folderUri, _uiState.value.browserSortMode)
            if (reqId != browserScanId) return@launch
            allBrowserEntries = entries
            _uiState.update { it.copy(isBrowserLoading = false) }
            applyBrowserFilterAndSort()
        }
    }

    private fun applyBrowserFilterAndSort() {
        val query = _uiState.value.browserSearchText.trim()
        val sortMode = _uiState.value.browserSortMode
        val filtered = if (query.isEmpty()) {
            allBrowserEntries
        } else {
            allBrowserEntries.filter { it.name.contains(query, ignoreCase = true) }
        }.sortedWith(NaturalComparator.forFolders(sortMode))
        _uiState.update { it.copy(browserFolders = filtered) }
    }

    private suspend fun syncDefaultFolderWatcher(defaultUri: String?, resetNotification: Boolean) {
        if (defaultUri.isNullOrBlank() || !source.exists(defaultUri)) {
            watchedDefaultFolderRoot = null
            defaultWatcher.stopWatching()
            _uiState.update { it.copy(hasValidDefaultFolder = false, defaultFolderName = "") }
            dismissDefaultFolderNotification()
            return
        }
        val name = source.getFolderDisplayName(defaultUri)
        _uiState.update { it.copy(hasValidDefaultFolder = true, defaultFolderName = name) }

        if (watchedDefaultFolderRoot == defaultUri) return
        watchedDefaultFolderRoot = defaultUri
        if (resetNotification) {
            dismissDefaultFolderNotification()
        }
        defaultWatcher.startWatching(defaultUri, watchSubfolders = true, sortMode = SortMode.DATE_MODIFIED)
    }

    private suspend fun onActiveSnapshot(snapshot: FolderSnapshot) {
        val currentState = _uiState.value
        if (snapshot.rootFolderUri != currentState.watchedFolderUri) return

        val previousItem = currentState.currentItem
        val prevIndex = currentState.currentIndex
        val deletedSet = snapshot.deletedIds.toSet()

        val cleanedZooms = currentState.zoomStates.filterKeys { it !in deletedSet }
        val currentWasDeleted = previousItem != null && previousItem.id in deletedSet
        val currentWasModified = previousItem != null && snapshot.modified.any { it.id == previousItem.id }
        val latestWasDeleted = latestAddedId != null && latestAddedId in deletedSet

        if (snapshot.items.isEmpty()) {
            if (browserAutoOpenedForEmptyFolder) {
                _uiState.update { it.copy(items = emptyList(), zoomStates = emptyMap()) }
                return
            }
            cancelAllLoads()
            latestAddedId = null
            pendingInitialSelectId = null
            clearNewImageBanner()
            _uiState.update {
                it.copy(
                    items = emptyList(),
                    currentIndex = -1,
                    currentSlide = null,
                    zoomStates = emptyMap(),
                    zoomPercent = 100
                )
            }
            return
        }

        _uiState.update { it.copy(items = snapshot.items, zoomStates = cleanedZooms) }

        if (snapshot.kind == FolderSnapshotKind.INITIAL) {
            val targetIdx = pendingInitialSelectId?.let { id ->
                snapshot.items.indexOfFirst { it.id == id }.takeIf { it >= 0 }
            } ?: 0
            pendingInitialSelectId = null
            selectSlide(targetIdx, resetZoom = true)
            return
        }

        if (latestWasDeleted) {
            clearNewImageBanner()
            latestAddedId = null
        }

        if (currentWasDeleted) {
            val fallbackIdx = prevIndex.coerceIn(0, snapshot.items.lastIndex)
            selectSlide(fallbackIdx, resetZoom = true)
        } else if (previousItem != null) {
            val newIdx = snapshot.items.indexOfFirst { it.id == previousItem.id }
            if (newIdx >= 0) {
                _uiState.update { it.copy(currentIndex = newIdx) }
                if (currentWasModified) {
                    loadSlide(snapshot.items[newIdx], resetZoom = false)
                }
            } else {
                val fallbackIdx = prevIndex.coerceIn(0, snapshot.items.lastIndex)
                selectSlide(fallbackIdx, resetZoom = true)
            }
        }

        if (snapshot.added.isNotEmpty()) {
            val newest = snapshot.added
                .sortedWith(NaturalComparator.forImages(SortMode.DATE_MODIFIED))
                .last()
            latestAddedId = newest.id

            val stateNow = _uiState.value
            if (stateNow.currentIndex < 0 || stateNow.autoFollow) {
                clearNewImageBanner()
                loadNewArrival(newest)
            } else {
                pendingNewCount += snapshot.added.size
                val bannerText = if (pendingNewCount == 1) {
                    "New image added  →  Jump to latest"
                } else {
                    "$pendingNewCount new images added  →  Jump to latest"
                }
                _uiState.update { it.copy(newImageBannerText = bannerText) }
            }
        }
    }

    private suspend fun onDefaultFolderSnapshot(snapshot: FolderSnapshot) {
        if (snapshot.kind == FolderSnapshotKind.INITIAL) return
        val defaultRoot = watchedDefaultFolderRoot ?: return
        if (snapshot.rootFolderUri != defaultRoot) return

        for (deleted in snapshot.deletedIds) {
            pendingDefaultChanges.remove(deleted)
        }

        val unwatchedAdded = snapshot.added.filter { !isImageActivelyWatched(it.uri) }
        val unwatchedModified = snapshot.modified.filter { !isImageActivelyWatched(it.uri) }

        for (item in unwatchedAdded) {
            pendingDefaultChanges[item.id] = DefaultFolderChangeKind.ADDED
        }
        for (item in unwatchedModified) {
            if (pendingDefaultChanges[item.id] != DefaultFolderChangeKind.ADDED) {
                pendingDefaultChanges[item.id] = DefaultFolderChangeKind.MODIFIED
            }
        }

        if (unwatchedAdded.isEmpty() && unwatchedModified.isEmpty()) return

        val (target, targetKind) = if (unwatchedAdded.isNotEmpty()) {
            unwatchedAdded.sortedWith(NaturalComparator.forImages(SortMode.DATE_MODIFIED)).last() to
                DefaultFolderChangeKind.ADDED
        } else {
            unwatchedModified.sortedWith(NaturalComparator.forImages(SortMode.DATE_MODIFIED)).last() to
                DefaultFolderChangeKind.MODIFIED
        }

        val folderLeaf = source.getFolderDisplayName(target.parentFolderUri)
        val relFolder = source.relativeFolderPath(defaultRoot, target.parentFolderUri)
        val count = pendingDefaultChanges.size
        val headline = buildNotificationHeadline(count, targetKind)

        _uiState.update {
            it.copy(
                defaultFolderNotification = FolderChangeNotification(
                    folderId = target.parentFolderId,
                    folderUri = target.parentFolderUri,
                    treeUri = defaultRoot,
                    folderDocumentId = target.parentFolderId,
                    imageId = target.id,
                    imageUri = target.uri,
                    folderDisplayName = folderLeaf,
                    relativeFolderPath = relFolder,
                    fileName = target.fileName,
                    headline = headline,
                    changeCount = count
                )
            )
        }
    }

    private fun buildNotificationHeadline(totalCount: Int, latestKind: DefaultFolderChangeKind): String {
        if (totalCount <= 1) {
            return when (latestKind) {
                DefaultFolderChangeKind.ADDED -> "New image"
                DefaultFolderChangeKind.MODIFIED -> "Image updated"
                DefaultFolderChangeKind.RENAMED -> "Image renamed"
            }
        }
        val allAdded = pendingDefaultChanges.values.all { it == DefaultFolderChangeKind.ADDED }
        return if (allAdded) "$totalCount new images" else "$totalCount updates"
    }

    private suspend fun isImageActivelyWatched(imageUri: String): Boolean {
        val watched = _uiState.value.watchedFolderUri ?: return false
        return source.isPathWithinFolder(
            rootFolderUri = watched,
            candidateUri = imageUri,
            includeSubfolders = _uiState.value.settings.watchSubfolders
        )
    }

    private fun loadNewArrival(entry: ImageEntry) {
        pendingNewLoadJob?.cancel()
        val reqId = ++pendingNewRequestId
        pendingNewLoadJob = scope.launch {
            val result = performLoad(entry)
            if (reqId != pendingNewRequestId) return@launch
            if (result is FullImageLoadResult.Disappeared) return@launch

            val idx = _uiState.value.items.indexOfFirst { it.id == entry.id }
            if (idx < 0) return@launch

            activeLoadJob?.cancel()
            val frame = result.toSlideFrame(entry.id)
            _uiState.update {
                it.copy(
                    currentIndex = idx,
                    currentSlide = frame,
                    zoomPercent = 100
                )
            }
            if (result is FullImageLoadResult.Success) {
                showToast("New image  •  ${idx + 1} / ${_uiState.value.items.size}")
            }
        }
    }

    private fun loadSlide(entry: ImageEntry, resetZoom: Boolean) {
        activeLoadJob?.cancel()
        val reqId = ++loadRequestId
        activeLoadJob = scope.launch {
            val result = performLoad(entry)
            if (reqId != loadRequestId) return@launch
            if (result is FullImageLoadResult.Disappeared) {
                activeWatcher.requestImmediateScan()
                return@launch
            }
            if (_uiState.value.currentItem?.id != entry.id) return@launch

            val savedZoom = if (resetZoom) null else _uiState.value.zoomStates[entry.id]
            _uiState.update {
                it.copy(
                    currentSlide = result.toSlideFrame(entry.id),
                    zoomPercent = ((savedZoom?.scale ?: 1f) * 100f).toInt()
                )
            }
        }
    }

    private suspend fun performLoad(entry: ImageEntry): FullImageLoadResult {
        loadFullImageOverride?.let { return it(entry) }
        val loader = imageLoader ?: return FullImageLoadResult.Failure("Image loader not initialized.")
        return loader.loadFullImage(entry)
    }

    private fun FullImageLoadResult.toSlideFrame(entryId: String): ActiveSlideFrame =
        when (this) {
            is FullImageLoadResult.Success -> ActiveSlideFrame(entryId, bitmap, metadata, null)
            is FullImageLoadResult.Failure -> ActiveSlideFrame(entryId, null, null, message)
            FullImageLoadResult.Disappeared -> ActiveSlideFrame(entryId, null, null, "File was removed.")
        }

    private fun clearNewImageBanner() {
        pendingNewCount = 0
        _uiState.update { it.copy(newImageBannerText = null) }
    }

    private fun cancelAllLoads() {
        activeLoadJob?.cancel()
        pendingNewLoadJob?.cancel()
    }

    fun dispose() {
        activeWatcher.stopWatching()
        defaultWatcher.stopWatching()
        cancelAllLoads()
        browserLoadJob?.cancel()
        toastJob?.cancel()
    }
}
