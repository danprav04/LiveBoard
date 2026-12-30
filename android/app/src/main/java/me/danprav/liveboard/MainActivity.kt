package me.danprav.liveboard

import android.content.Intent
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.view.KeyEvent
import android.view.WindowManager
import androidx.activity.ComponentActivity
import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.contract.ActivityResultContracts
import androidx.activity.viewModels
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.ui.platform.LocalConfiguration
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import me.danprav.liveboard.ui.screens.BoardViewerScreen
import me.danprav.liveboard.ui.screens.FolderBrowserScreen
import me.danprav.liveboard.ui.screens.SettingsSheet
import me.danprav.liveboard.ui.state.LiveBoardViewModel
import me.danprav.liveboard.ui.theme.LiveBoardTheme

class MainActivity : ComponentActivity() {
    private val viewModel: LiveBoardViewModel by viewModels()
    private var openFolderLauncherCallback: (() -> Unit)? = null

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()

        if (savedInstanceState == null) {
            val (imageUri, folderUri) = extractIntentUris(intent)
            viewModel.controller.initialize(
                initialImageUri = imageUri,
                initialFolderUri = folderUri
            )
        }

        setContent {
            val state by viewModel.uiState.collectAsStateWithLifecycle()
            val config = LocalConfiguration.current
            val isCompact = config.screenWidthDp < 600

            val watchFolderPicker = rememberLauncherForActivityResult(
                contract = ActivityResultContracts.OpenDocumentTree()
            ) { uri: Uri? ->
                if (uri != null) {
                    persistTreePermission(uri)
                    viewModel.controller.openFolder(uri.toString(), allowAutoBrowserRedirect = true)
                }
            }

            val defaultFolderPicker = rememberLauncherForActivityResult(
                contract = ActivityResultContracts.OpenDocumentTree()
            ) { uri: Uri? ->
                if (uri != null) {
                    persistTreePermission(uri)
                    viewModel.controller.setDefaultFolder(uri.toString())
                }
            }

            openFolderLauncherCallback = { watchFolderPicker.launch(null) }

            // Keep Screen Awake while viewing a board (replaces desktop Always on Top).
            LaunchedEffect(state.settings.keepScreenAwake, state.hasFolder, state.isFolderBrowserOpen) {
                val keepOn = state.settings.keepScreenAwake && state.hasFolder && !state.isFolderBrowserOpen
                if (keepOn) {
                    window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
                } else {
                    window.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
                }
            }

            // Immersive fullscreen toggle.
            LaunchedEffect(state.isFullscreen) {
                val controller = WindowCompat.getInsetsController(window, window.decorView)
                controller.systemBarsBehavior =
                    WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
                if (state.isFullscreen) {
                    controller.hide(WindowInsetsCompat.Type.systemBars())
                } else {
                    controller.show(WindowInsetsCompat.Type.systemBars())
                }
            }

            // Back button behavior.
            BackHandler(enabled = state.isSettingsOpen || state.isFullscreen || (state.isFolderBrowserOpen && state.hasFolder)) {
                when {
                    state.isSettingsOpen -> viewModel.controller.closeSettings()
                    state.isFullscreen -> viewModel.controller.setFullscreen(false)
                    state.isFolderBrowserOpen && state.hasFolder -> viewModel.controller.closeFolderBrowser()
                }
            }

            LiveBoardTheme(themeMode = state.settings.themeMode) {
                if (state.isFolderBrowserOpen) {
                    FolderBrowserScreen(
                        state = state,
                        isCompact = isCompact,
                        onOpenFolder = { uri ->
                            viewModel.controller.openFolder(uri, allowAutoBrowserRedirect = false)
                        },
                        onBrowseSubfolder = { uri ->
                            viewModel.controller.browseFolder(uri)
                        },
                        onGoUp = viewModel.controller::browserGoUp,
                        onGoHome = viewModel.controller::goToDefaultFolder,
                        onRefresh = viewModel.controller::browserRefresh,
                        onToggleSort = viewModel.controller::toggleBrowserSortMode,
                        onSearchChange = viewModel.controller::setBrowserSearchText,
                        onWatchCurrent = viewModel.controller::watchCurrentBrowserFolder,
                        onPickFolder = { watchFolderPicker.launch(null) },
                        onOpenSettings = viewModel.controller::openSettings,
                        onClose = viewModel.controller::closeFolderBrowser,
                        onJumpToDefaultNotification = viewModel.controller::jumpToDefaultFolderNotification,
                        onDismissDefaultNotification = viewModel.controller::dismissDefaultFolderNotification
                    )
                } else {
                    BoardViewerScreen(
                        state = state,
                        isCompact = isCompact,
                        onPickFolder = { watchFolderPicker.launch(null) },
                        onOpenBrowser = viewModel.controller::openFolderBrowserSmart,
                        onGoHome = viewModel.controller::goToDefaultFolder,
                        onOpenSettings = viewModel.controller::openSettings,
                        onSelectSlide = { idx -> viewModel.controller.selectSlide(idx) },
                        onPrev = viewModel.controller::goPrevious,
                        onNext = viewModel.controller::goNext,
                        onToggleAutoFollow = viewModel.controller::toggleAutoFollow,
                        onToggleSort = viewModel.controller::toggleSortMode,
                        onToggleFilmstrip = viewModel.controller::toggleFilmstrip,
                        onToggleTheme = viewModel.controller::toggleDarkLightTheme,
                        onToggleFullscreen = viewModel.controller::toggleFullscreen,
                        onRefresh = viewModel.controller::refreshActiveNow,
                        onJumpToLatest = viewModel.controller::jumpToLatest,
                        onJumpToDefaultNotification = viewModel.controller::jumpToDefaultFolderNotification,
                        onDismissDefaultNotification = viewModel.controller::dismissDefaultFolderNotification,
                        onSaveZoomState = viewModel.controller::saveZoomState,
                        onResetZoom = viewModel.controller::resetCurrentZoom,
                        onToggleHud = viewModel.controller::toggleHudVisibility,
                        onAutoHideHud = viewModel.controller::hideHud
                    )
                }

                if (state.isSettingsOpen) {
                    SettingsSheet(
                        state = state,
                        onDismiss = viewModel.controller::closeSettings,
                        onPickDefaultFolder = { defaultFolderPicker.launch(null) },
                        onUseCurrentAsDefault = viewModel.controller::useCurrentAsDefaultFolder,
                        onClearDefaultFolder = { viewModel.controller.setDefaultFolder(null) },
                        onGoToDefault = {
                            viewModel.controller.closeSettings()
                            viewModel.controller.goToDefaultFolder()
                        },
                        onToggleOpenPickerOnLaunch = viewModel.controller::setOpenPickerOnLaunch,
                        onToggleWatchSubfolders = viewModel.controller::setWatchSubfolders,
                        onToggleKeepScreenAwake = viewModel.controller::setKeepScreenAwake,
                        onSelectTheme = viewModel.controller::setThemeMode
                    )
                }
            }
        }
    }

    override fun onStart() {
        super.onStart()
        viewModel.controller.setForeground(true)
    }

    override fun onStop() {
        viewModel.controller.setForeground(false)
        super.onStop()
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        setIntent(intent)
        val (imageUri, folderUri) = extractIntentUris(intent)
        when {
            !imageUri.isNullOrBlank() -> viewModel.controller.openSingleExternalImage(imageUri)
            !folderUri.isNullOrBlank() -> viewModel.controller.openFolder(folderUri, allowAutoBrowserRedirect = true)
        }
    }

    override fun onKeyDown(keyCode: Int, event: KeyEvent?): Boolean {
        val controller = viewModel.controller
        val state = viewModel.uiState.value
        if (state.isSettingsOpen) return super.onKeyDown(keyCode, event)

        val handled = when (keyCode) {
            KeyEvent.KEYCODE_DPAD_LEFT, KeyEvent.KEYCODE_PAGE_UP -> {
                if (!state.isFolderBrowserOpen) {
                    controller.goPrevious()
                    true
                } else false
            }
            KeyEvent.KEYCODE_DPAD_RIGHT, KeyEvent.KEYCODE_PAGE_DOWN -> {
                if (!state.isFolderBrowserOpen) {
                    controller.goNext()
                    true
                } else false
            }
            KeyEvent.KEYCODE_MOVE_HOME -> {
                if (event?.isAltPressed == true) {
                    controller.goToDefaultFolder()
                    true
                } else if (!state.isFolderBrowserOpen) {
                    controller.goFirst()
                    true
                } else false
            }
            KeyEvent.KEYCODE_MOVE_END -> {
                if (!state.isFolderBrowserOpen) {
                    controller.goLast()
                    true
                } else false
            }
            KeyEvent.KEYCODE_0 -> {
                if (!state.isFolderBrowserOpen) {
                    controller.resetCurrentZoom()
                    true
                } else false
            }
            KeyEvent.KEYCODE_A -> if (!state.isFolderBrowserOpen) {
                controller.toggleAutoFollow(); true
            } else false
            KeyEvent.KEYCODE_L -> if (!state.isFolderBrowserOpen) {
                controller.toggleDarkLightTheme(); true
            } else false
            KeyEvent.KEYCODE_S -> if (!state.isFolderBrowserOpen) {
                controller.toggleSortMode(); true
            } else false
            KeyEvent.KEYCODE_T -> if (!state.isFolderBrowserOpen) {
                controller.toggleFilmstrip(); true
            } else false
            KeyEvent.KEYCODE_F11 -> {
                controller.toggleFullscreen(); true
            }
            KeyEvent.KEYCODE_F -> if (!state.isFolderBrowserOpen) {
                controller.toggleFullscreen(); true
            } else false
            KeyEvent.KEYCODE_ESCAPE -> if (state.isFullscreen) {
                controller.setFullscreen(false); true
            } else false
            KeyEvent.KEYCODE_B -> if (!state.isFolderBrowserOpen) {
                controller.openFolderBrowserSmart(); true
            } else false
            KeyEvent.KEYCODE_H -> if (!state.isFolderBrowserOpen) {
                controller.goToDefaultFolder(); true
            } else false
            KeyEvent.KEYCODE_O -> if (!state.isFolderBrowserOpen) {
                openFolderLauncherCallback?.invoke(); true
            } else false
            else -> false
        }
        return if (handled) true else super.onKeyDown(keyCode, event)
    }

    private fun persistTreePermission(uri: Uri) {
        val flags = Intent.FLAG_GRANT_READ_URI_PERMISSION
        runCatching {
            contentResolver.takePersistableUriPermission(uri, flags)
        }
    }

    private fun extractIntentUris(intent: Intent?): Pair<String?, String?> {
        if (intent == null) return null to null
        return when (intent.action) {
            Intent.ACTION_VIEW -> {
                val uri = intent.data ?: return null to null
                if (intent.type == "vnd.android.document/directory") {
                    null to uri.toString()
                } else {
                    runCatching {
                        contentResolver.takePersistableUriPermission(uri, Intent.FLAG_GRANT_READ_URI_PERMISSION)
                    }
                    uri.toString() to null
                }
            }
            Intent.ACTION_SEND -> {
                val streamUri = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
                    intent.getParcelableExtra(Intent.EXTRA_STREAM, Uri::class.java)
                } else {
                    @Suppress("DEPRECATION")
                    intent.getParcelableExtra(Intent.EXTRA_STREAM)
                }
                streamUri?.toString() to null
            }
            else -> null to null
        }
    }
}
