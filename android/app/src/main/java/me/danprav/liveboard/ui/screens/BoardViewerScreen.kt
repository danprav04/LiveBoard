package me.danprav.liveboard.ui.screens

import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.Crossfade
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.gestures.calculateCentroid
import androidx.compose.foundation.gestures.calculatePan
import androidx.compose.foundation.gestures.calculateZoom
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.asPaddingValues
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.navigationBars
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBars
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.pager.HorizontalPager
import androidx.compose.foundation.pager.rememberPagerState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.BrokenImage
import androidx.compose.material.icons.outlined.ChevronLeft
import androidx.compose.material.icons.outlined.ChevronRight
import androidx.compose.material.icons.outlined.FolderOpen
import androidx.compose.material.icons.outlined.GridView
import androidx.compose.material.icons.outlined.Home
import androidx.compose.material.icons.outlined.Settings
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.runtime.snapshotFlow
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.input.pointer.positionChanged
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import coil3.compose.AsyncImage
import coil3.request.ImageRequest
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.distinctUntilChanged
import me.danprav.liveboard.core.model.ImageEntry
import me.danprav.liveboard.core.model.ImageZoomState
import me.danprav.liveboard.ui.components.FilmstripBar
import me.danprav.liveboard.ui.components.FloatingHudBar
import me.danprav.liveboard.ui.components.LiveStatusDot
import me.danprav.liveboard.ui.components.NewImageBannerPill
import me.danprav.liveboard.ui.components.ToastPill
import me.danprav.liveboard.ui.components.UnwatchedFolderBanner
import me.danprav.liveboard.ui.state.MainUiState
import me.danprav.liveboard.ui.theme.LiveBoardThemeDefaults

@Composable
fun BoardViewerScreen(
    state: MainUiState,
    isCompact: Boolean,
    onPickFolder: () -> Unit,
    onOpenBrowser: () -> Unit,
    onGoHome: () -> Unit,
    onOpenSettings: () -> Unit,
    onSelectSlide: (Int) -> Unit,
    onPrev: () -> Unit,
    onNext: () -> Unit,
    onToggleAutoFollow: () -> Unit,
    onToggleSort: () -> Unit,
    onToggleFilmstrip: () -> Unit,
    onToggleTheme: () -> Unit,
    onToggleFullscreen: () -> Unit,
    onRefresh: () -> Unit,
    onJumpToLatest: () -> Unit,
    onJumpToDefaultNotification: () -> Unit,
    onDismissDefaultNotification: () -> Unit,
    onSaveZoomState: (String, ImageZoomState?) -> Unit,
    onResetZoom: () -> Unit,
    onToggleHud: () -> Unit,
    onAutoHideHud: () -> Unit
) {
    val colors = LiveBoardThemeDefaults.colors
    val statusPadding = WindowInsets.statusBars.asPaddingValues()
    val navPadding = WindowInsets.navigationBars.asPaddingValues()

    // Auto-hide HUD after ~3 seconds of idle time when viewing images.
    LaunchedEffect(state.hudVisible, state.hudInteractionTick, state.hasImages, state.isSettingsOpen, state.isFolderBrowserOpen) {
        if (state.hudVisible && state.hasImages && !state.isSettingsOpen && !state.isFolderBrowserOpen) {
            delay(3_000L)
            onAutoHideHud()
        }
    }

    Box(
        modifier = Modifier
            .fillMaxSize()
            .background(colors.canvasBackground)
    ) {
        when {
            state.showWelcomeState -> {
                WelcomeStateView(
                    hasDefaultFolder = state.hasValidDefaultFolder,
                    onPickFolder = onPickFolder,
                    onGoHome = onGoHome,
                    onOpenSettings = onOpenSettings
                )
            }
            state.isWaitingForImages -> {
                WaitingStateView(
                    folderName = state.formattedWatchedFolderName,
                    hasDefaultFolder = state.hasValidDefaultFolder,
                    onPickFolder = onPickFolder,
                    onOpenBrowser = onOpenBrowser,
                    onGoHome = onGoHome,
                    onRefresh = onRefresh
                )
            }
            else -> {
                val pagerState = rememberPagerState(
                    initialPage = state.currentIndex.coerceAtLeast(0),
                    pageCount = { state.items.size }
                )

                // Sync controller selection -> pager smoothly.
                LaunchedEffect(state.currentIndex, state.items.size) {
                    if (state.currentIndex in state.items.indices &&
                        pagerState.currentPage != state.currentIndex
                    ) {
                        pagerState.scrollToPage(state.currentIndex)
                    }
                }

                // Sync user pager swipe -> controller selection.
                LaunchedEffect(pagerState) {
                    snapshotFlow { pagerState.currentPage }
                        .distinctUntilChanged()
                        .collect { page ->
                            if (page in state.items.indices && page != state.currentIndex) {
                                onSelectSlide(page)
                            }
                        }
                }

                HorizontalPager(
                    state = pagerState,
                    userScrollEnabled = !state.isCurrentSlideZoomed && state.items.size > 1,
                    beyondViewportPageCount = 1,
                    modifier = Modifier.fillMaxSize()
                ) { page ->
                    val entry = state.items[page]
                    val isCurrentPage = page == state.currentIndex
                    val activeFrame = if (isCurrentPage && state.currentSlide?.entryId == entry.id) {
                        state.currentSlide
                    } else {
                        null
                    }
                    val savedZoom = state.zoomStates[entry.id]

                    ZoomableBoardPage(
                        entry = entry,
                        activeBitmap = activeFrame?.bitmap,
                        errorMessage = activeFrame?.errorMessage,
                        savedZoom = savedZoom,
                        onZoomChanged = { zoomState -> onSaveZoomState(entry.id, zoomState) },
                        onSingleTap = onToggleHud
                    )
                }

                // Edge Prev / Next buttons on tablets/foldables when HUD is visible.
                if (!isCompact && state.items.size > 1) {
                    AnimatedVisibility(
                        visible = state.hudVisible && state.canGoPrevious,
                        enter = fadeIn(tween(150)),
                        exit = fadeOut(tween(150)),
                        modifier = Modifier
                            .align(Alignment.CenterStart)
                            .padding(start = 16.dp)
                    ) {
                        EdgeNavButton(
                            icon = Icons.Outlined.ChevronLeft,
                            contentDescription = "Previous image",
                            onClick = onPrev
                        )
                    }
                    AnimatedVisibility(
                        visible = state.hudVisible && state.canGoNext,
                        enter = fadeIn(tween(150)),
                        exit = fadeOut(tween(150)),
                        modifier = Modifier
                            .align(Alignment.CenterEnd)
                            .padding(end = 16.dp)
                    ) {
                        EdgeNavButton(
                            icon = Icons.Outlined.ChevronRight,
                            contentDescription = "Next image",
                            onClick = onNext
                        )
                    }
                }
            }
        }

        // Top overlay stack: unwatched folder notification + toast + new-image pill.
        Column(
            modifier = Modifier
                .align(Alignment.TopCenter)
                .fillMaxWidth()
                .padding(
                    top = (if (state.isFullscreen) 12.dp else statusPadding.calculateTopPadding() + 12.dp),
                    start = 14.dp,
                    end = 14.dp
                ),
            horizontalAlignment = Alignment.CenterHorizontally,
            verticalArrangement = Arrangement.spacedBy(8.dp)
        ) {
            AnimatedVisibility(
                visible = state.defaultFolderNotification != null,
                enter = fadeIn(tween(160)),
                exit = fadeOut(tween(160))
            ) {
                state.defaultFolderNotification?.let { notif ->
                    UnwatchedFolderBanner(
                        notification = notif,
                        onJump = onJumpToDefaultNotification,
                        onDismiss = onDismissDefaultNotification,
                        modifier = Modifier.widthIn(max = 520.dp)
                    )
                }
            }

            AnimatedVisibility(
                visible = state.toastText != null,
                enter = fadeIn(tween(140)),
                exit = fadeOut(tween(180))
            ) {
                state.toastText?.let { ToastPill(text = it) }
            }

            AnimatedVisibility(
                visible = state.newImageBannerText != null && state.hasImages,
                enter = fadeIn(tween(160)),
                exit = fadeOut(tween(160))
            ) {
                state.newImageBannerText?.let {
                    NewImageBannerPill(text = it, onClick = onJumpToLatest)
                }
            }
        }

        // Bottom overlay stack: floating HUD bar + optional virtualized filmstrip.
        if (state.hasFolder) {
            Column(
                modifier = Modifier
                    .align(Alignment.BottomCenter)
                    .fillMaxWidth()
                    .padding(bottom = if (state.isFullscreen) 8.dp else navPadding.calculateBottomPadding()),
                horizontalAlignment = Alignment.CenterHorizontally,
                verticalArrangement = Arrangement.spacedBy(8.dp)
            ) {
                AnimatedVisibility(
                    visible = state.hudVisible || state.isWaitingForImages,
                    enter = fadeIn(tween(150)),
                    exit = fadeOut(tween(180)),
                    modifier = Modifier.padding(horizontal = 12.dp)
                ) {
                    FloatingHudBar(
                        state = state,
                        isCompact = isCompact,
                        onPickFolder = onPickFolder,
                        onOpenBrowser = onOpenBrowser,
                        onGoHome = onGoHome,
                        onToggleAutoFollow = onToggleAutoFollow,
                        onToggleSort = onToggleSort,
                        onToggleFilmstrip = onToggleFilmstrip,
                        onToggleTheme = onToggleTheme,
                        onToggleFullscreen = onToggleFullscreen,
                        onRefresh = onRefresh,
                        onOpenSettings = onOpenSettings,
                        onResetZoom = onResetZoom
                    )
                }

                AnimatedVisibility(
                    visible = state.isFilmstripVisible && state.hasImages,
                    enter = fadeIn(tween(140)),
                    exit = fadeOut(tween(140))
                ) {
                    FilmstripBar(
                        items = state.items,
                        activeIndex = state.currentIndex,
                        isCompact = isCompact,
                        onSelect = onSelectSlide
                    )
                }
            }
        }
    }
}

@Composable
private fun ZoomableBoardPage(
    entry: ImageEntry,
    activeBitmap: android.graphics.Bitmap?,
    errorMessage: String?,
    savedZoom: ImageZoomState?,
    onZoomChanged: (ImageZoomState?) -> Unit,
    onSingleTap: () -> Unit
) {
    val colors = LiveBoardThemeDefaults.colors
    val context = LocalContext.current
    val density = LocalDensity.current

    var scale by remember(entry.id) { mutableFloatStateOf(savedZoom?.scale ?: 1f) }
    var offset by remember(entry.id) { mutableStateOf(Offset.Zero) }
    var initializedOffset by remember(entry.id) { mutableStateOf(false) }

    BoxWithConstraints(
        modifier = Modifier
            .fillMaxSize()
            .background(colors.canvasBackground)
    ) {
        val hostW = with(density) { maxWidth.toPx() }
        val hostH = with(density) { maxHeight.toPx() }

        // Restore normalized per-image pan/zoom once container size is known.
        LaunchedEffect(entry.id, savedZoom, hostW, hostH) {
            if (savedZoom == null || !savedZoom.isZoomed) {
                scale = 1f
                offset = Offset.Zero
                initializedOffset = true
            } else if (!initializedOffset && hostW > 0f && hostH > 0f) {
                scale = savedZoom.scale
                val (ox, oy) = savedZoom.computeOffset(hostW, hostH)
                offset = Offset(ox, oy)
                initializedOffset = true
            }
        }

        fun clampOffset(targetScale: Float, candidate: Offset): Offset {
            if (targetScale <= ImageZoomState.MIN_ZOOMED_SCALE) return Offset.Zero
            val maxX = (hostW * (targetScale - 1f)) * 0.5f
            val maxY = (hostH * (targetScale - 1f)) * 0.5f
            return Offset(
                candidate.x.coerceIn(-maxX, maxX),
                candidate.y.coerceIn(-maxY, maxY)
            )
        }

        fun persistZoom(targetScale: Float, targetOffset: Offset) {
            val captured = ImageZoomState.capture(targetScale, targetOffset.x, targetOffset.y, hostW, hostH)
            onZoomChanged(captured)
        }

        Box(
            modifier = Modifier
                .fillMaxSize()
                .pointerInput(entry.id) {
                    detectTapGestures(
                        onTap = { onSingleTap() },
                        onDoubleTap = { tapPos ->
                            if (scale > ImageZoomState.MIN_ZOOMED_SCALE) {
                                scale = 1f
                                offset = Offset.Zero
                                persistZoom(1f, Offset.Zero)
                            } else {
                                val nextScale = ImageZoomState.DOUBLE_TAP_SCALE
                                val center = Offset(hostW * 0.5f, hostH * 0.5f)
                                val delta = (center - tapPos) * (nextScale - 1f)
                                val clamped = clampOffset(nextScale, delta)
                                scale = nextScale
                                offset = clamped
                                persistZoom(nextScale, clamped)
                            }
                        }
                    )
                }
                .pointerInput(entry.id, hostW, hostH) {
                    // Only consume single-finger drags when already zoomed, so 1x swipes drive HorizontalPager.
                    awaitEachGesture {
                        awaitFirstDown(requireUnconsumed = false)
                        do {
                            val event = awaitPointerEvent()
                            val pressedCount = event.changes.count { it.pressed }
                            if (pressedCount >= 2 || scale > ImageZoomState.MIN_ZOOMED_SCALE) {
                                val zoomChange = event.calculateZoom()
                                val panChange = event.calculatePan()
                                val centroid = event.calculateCentroid(useCurrent = false)
                                val oldScale = scale
                                val newScale = (oldScale * zoomChange).coerceIn(
                                    ImageZoomState.MIN_SCALE,
                                    ImageZoomState.MAX_SCALE
                                )
                                val effectiveZoom = if (oldScale > 0f) newScale / oldScale else 1f
                                val center = Offset(hostW * 0.5f, hostH * 0.5f)
                                val focalShift = if (pressedCount >= 2 && centroid != Offset.Unspecified) {
                                    (centroid - center) * (1f - effectiveZoom)
                                } else {
                                    Offset.Zero
                                }
                                val newOffset = clampOffset(
                                    newScale,
                                    (offset * effectiveZoom) + panChange + focalShift
                                )
                                if (newScale != oldScale || newOffset != offset) {
                                    scale = newScale
                                    offset = newOffset
                                    persistZoom(newScale, newOffset)
                                }
                                if (pressedCount >= 2 || newScale > ImageZoomState.MIN_ZOOMED_SCALE) {
                                    event.changes.forEach { change ->
                                        if (change.positionChanged()) {
                                            change.consume()
                                        }
                                    }
                                }
                            }
                        } while (event.changes.any { it.pressed })
                    }
                },
            contentAlignment = Alignment.Center
        ) {
            if (errorMessage != null) {
                Column(
                    horizontalAlignment = Alignment.CenterHorizontally,
                    verticalArrangement = Arrangement.spacedBy(10.dp),
                    modifier = Modifier.padding(24.dp)
                ) {
                    Icon(
                        imageVector = Icons.Outlined.BrokenImage,
                        contentDescription = null,
                        tint = colors.textMuted,
                        modifier = Modifier.size(48.dp)
                    )
                    Text(
                        text = errorMessage,
                        color = colors.textSecondary,
                        fontSize = 14.sp,
                        textAlign = TextAlign.Center
                    )
                }
            } else {
                val imageModifier = Modifier
                    .fillMaxSize()
                    .graphicsLayer {
                        scaleX = scale
                        scaleY = scale
                        translationX = offset.x
                        translationY = offset.y
                    }

                Crossfade(
                    targetState = activeBitmap,
                    animationSpec = tween(durationMillis = 120),
                    label = "slide_crossfade"
                ) { bmp ->
                    if (bmp != null) {
                        Image(
                            bitmap = bmp.asImageBitmap(),
                            contentDescription = entry.fileName,
                            contentScale = ContentScale.Fit,
                            modifier = imageModifier
                        )
                    } else {
                        // Fast preview fallback while full bitmap loads/retries.
                        AsyncImage(
                            model = ImageRequest.Builder(context)
                                .data(entry.uri)
                                .memoryCacheKey("preview:${entry.cacheKey()}")
                                .build(),
                            contentDescription = entry.fileName,
                            contentScale = ContentScale.Fit,
                            modifier = imageModifier
                        )
                    }
                }
            }
        }
    }
}

@Composable
private fun EdgeNavButton(
    icon: androidx.compose.ui.graphics.vector.ImageVector,
    contentDescription: String,
    onClick: () -> Unit
) {
    val colors = LiveBoardThemeDefaults.colors
    Surface(
        shape = CircleShape,
        color = colors.surfaceGlass,
        border = BorderStroke(1.dp, colors.borderHairline),
        shadowElevation = 6.dp,
        modifier = Modifier
            .size(46.dp)
            .clip(CircleShape)
            .clickable(onClick = onClick)
    ) {
        Box(contentAlignment = Alignment.Center) {
            Icon(
                imageVector = icon,
                contentDescription = contentDescription,
                tint = colors.textPrimary,
                modifier = Modifier.size(26.dp)
            )
        }
    }
}

@Composable
private fun WelcomeStateView(
    hasDefaultFolder: Boolean,
    onPickFolder: () -> Unit,
    onGoHome: () -> Unit,
    onOpenSettings: () -> Unit
) {
    val colors = LiveBoardThemeDefaults.colors
    Box(modifier = Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
        Column(
            modifier = Modifier
                .widthIn(max = 420.dp)
                .padding(28.dp),
            horizontalAlignment = Alignment.CenterHorizontally,
            verticalArrangement = Arrangement.spacedBy(14.dp)
        ) {
            Row(
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(10.dp)
            ) {
                LiveStatusDot(active = true, modifier = Modifier.size(10.dp))
                Text(
                    text = "LiveBoard",
                    color = colors.textPrimary,
                    fontSize = 30.sp,
                    fontWeight = FontWeight.Bold
                )
            }
            Text(
                text = "Pick a local or synced folder of images (.jpg, .jpeg, .png, .webp) to view them like a live, distraction-free whiteboard.",
                color = colors.textSecondary,
                fontSize = 14.sp,
                textAlign = TextAlign.Center
            )
            Spacer(modifier = Modifier.height(4.dp))
            Button(
                onClick = onPickFolder,
                colors = ButtonDefaults.buttonColors(
                    containerColor = colors.accent,
                    contentColor = colors.accentSolidText
                ),
                shape = RoundedCornerShape(12.dp)
            ) {
                Icon(Icons.Outlined.FolderOpen, contentDescription = null, modifier = Modifier.size(18.dp))
                Spacer(modifier = Modifier.size(8.dp))
                Text("Open Folder", fontWeight = FontWeight.SemiBold)
            }
            Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                if (hasDefaultFolder) {
                    OutlinedButton(
                        onClick = onGoHome,
                        border = BorderStroke(1.dp, colors.borderHairline),
                        shape = RoundedCornerShape(10.dp)
                    ) {
                        Icon(Icons.Outlined.Home, contentDescription = null, tint = colors.textPrimary, modifier = Modifier.size(16.dp))
                        Spacer(modifier = Modifier.size(6.dp))
                        Text("Home", color = colors.textPrimary)
                    }
                }
                OutlinedButton(
                    onClick = onOpenSettings,
                    border = BorderStroke(1.dp, colors.borderHairline),
                    shape = RoundedCornerShape(10.dp)
                ) {
                    Icon(Icons.Outlined.Settings, contentDescription = null, tint = colors.textPrimary, modifier = Modifier.size(16.dp))
                    Spacer(modifier = Modifier.size(6.dp))
                    Text("Settings", color = colors.textPrimary)
                }
            }
        }
    }
}

@Composable
private fun WaitingStateView(
    folderName: String,
    hasDefaultFolder: Boolean,
    onPickFolder: () -> Unit,
    onOpenBrowser: () -> Unit,
    onGoHome: () -> Unit,
    onRefresh: () -> Unit
) {
    val colors = LiveBoardThemeDefaults.colors
    Box(modifier = Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
        Column(
            modifier = Modifier
                .widthIn(max = 420.dp)
                .padding(24.dp),
            horizontalAlignment = Alignment.CenterHorizontally,
            verticalArrangement = Arrangement.spacedBy(12.dp)
        ) {
            CircularProgressIndicator(
                color = colors.liveDot,
                strokeWidth = 2.5.dp,
                modifier = Modifier.size(30.dp)
            )
            Text(
                text = "Watching folder — waiting for images...",
                color = colors.textPrimary,
                fontSize = 16.sp,
                fontWeight = FontWeight.SemiBold,
                textAlign = TextAlign.Center
            )
            if (folderName.isNotBlank()) {
                Text(
                    text = folderName,
                    color = colors.textSecondary,
                    fontSize = 13.sp,
                    textAlign = TextAlign.Center
                )
            }
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                OutlinedButton(
                    onClick = onOpenBrowser,
                    border = BorderStroke(1.dp, colors.borderHairline),
                    shape = RoundedCornerShape(10.dp)
                ) {
                    Icon(Icons.Outlined.GridView, contentDescription = null, tint = colors.textPrimary, modifier = Modifier.size(16.dp))
                    Spacer(modifier = Modifier.size(6.dp))
                    Text("Browse", color = colors.textPrimary)
                }
                if (hasDefaultFolder) {
                    OutlinedButton(
                        onClick = onGoHome,
                        border = BorderStroke(1.dp, colors.borderHairline),
                        shape = RoundedCornerShape(10.dp)
                    ) {
                        Icon(Icons.Outlined.Home, contentDescription = null, tint = colors.textPrimary, modifier = Modifier.size(16.dp))
                        Spacer(modifier = Modifier.size(6.dp))
                        Text("Home", color = colors.textPrimary)
                    }
                }
                OutlinedButton(
                    onClick = onPickFolder,
                    border = BorderStroke(1.dp, colors.borderHairline),
                    shape = RoundedCornerShape(10.dp)
                ) {
                    Text("Change", color = colors.textPrimary)
                }
            }
            Text(
                text = "Tap to refresh now",
                color = colors.accentText,
                fontSize = 12.sp,
                modifier = Modifier
                    .clip(RoundedCornerShape(6.dp))
                    .clickable(onClick = onRefresh)
                    .padding(horizontal = 8.dp, vertical = 4.dp)
            )
        }
    }
}
