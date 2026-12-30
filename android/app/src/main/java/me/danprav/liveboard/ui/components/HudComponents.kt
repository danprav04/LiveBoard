package me.danprav.liveboard.ui.components

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.AccountTree
import androidx.compose.material.icons.outlined.Close
import androidx.compose.material.icons.outlined.DarkMode
import androidx.compose.material.icons.outlined.FolderOpen
import androidx.compose.material.icons.outlined.Fullscreen
import androidx.compose.material.icons.outlined.FullscreenExit
import androidx.compose.material.icons.outlined.GridView
import androidx.compose.material.icons.outlined.Home
import androidx.compose.material.icons.outlined.LightMode
import androidx.compose.material.icons.outlined.Refresh
import androidx.compose.material.icons.outlined.Settings
import androidx.compose.material.icons.outlined.SortByAlpha
import androidx.compose.material.icons.outlined.ViewCarousel
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import me.danprav.liveboard.core.model.FolderChangeNotification
import me.danprav.liveboard.core.model.ThemeMode
import me.danprav.liveboard.core.text.BidiText
import me.danprav.liveboard.ui.state.MainUiState
import me.danprav.liveboard.ui.theme.LiveBoardThemeDefaults

@Composable
fun FloatingHudBar(
    state: MainUiState,
    isCompact: Boolean,
    onPickFolder: () -> Unit,
    onOpenBrowser: () -> Unit,
    onGoHome: () -> Unit,
    onToggleAutoFollow: () -> Unit,
    onToggleSort: () -> Unit,
    onToggleFilmstrip: () -> Unit,
    onToggleTheme: () -> Unit,
    onToggleFullscreen: () -> Unit,
    onRefresh: () -> Unit,
    onOpenSettings: () -> Unit,
    onResetZoom: () -> Unit,
    modifier: Modifier = Modifier
) {
    val colors = LiveBoardThemeDefaults.colors

    Surface(
        modifier = modifier,
        shape = RoundedCornerShape(if (isCompact) 18.dp else 999.dp),
        color = colors.surfaceGlass,
        border = BorderStroke(1.dp, colors.borderHairline),
        shadowElevation = 10.dp
    ) {
        if (isCompact) {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 10.dp, vertical = 6.dp),
                verticalArrangement = Arrangement.spacedBy(4.dp)
            ) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.SpaceBetween
                ) {
                    Row(
                        modifier = Modifier.weight(1f),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(8.dp)
                    ) {
                        LiveStatusDot(active = state.autoFollow && !state.isSingleExternalImage)
                        Text(
                            text = if (state.hasImages) state.counterText else "0 / 0",
                            color = colors.textPrimary,
                            fontSize = 13.sp,
                            fontWeight = FontWeight.SemiBold,
                            maxLines = 1
                        )
                        if (state.formattedCurrentFileName.isNotEmpty()) {
                            Text(
                                text = state.formattedCurrentFileName,
                                color = colors.textSecondary,
                                fontSize = 12.sp,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis
                            )
                        }
                    }
                    if (state.zoomPercent != 100) {
                        ZoomPill(zoomPercent = state.zoomPercent, onClick = onResetZoom)
                    }
                }
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .horizontalScroll(rememberScrollState()),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(2.dp)
                ) {
                    HudIconButton(Icons.Outlined.Home, "Home", onGoHome)
                    HudIconButton(Icons.Outlined.GridView, "Browse folders", onOpenBrowser)
                    HudIconButton(Icons.Outlined.FolderOpen, "Open folder", onPickFolder)
                    HudTogglePill(
                        label = if (state.autoFollow) "Live" else "Paused",
                        active = state.autoFollow,
                        onClick = onToggleAutoFollow,
                        isLive = true
                    )
                    HudTextPill(label = state.sortLabel, onClick = onToggleSort)
                    HudIconButton(
                        icon = Icons.Outlined.ViewCarousel,
                        contentDescription = "Filmstrip",
                        onClick = onToggleFilmstrip,
                        active = state.isFilmstripVisible
                    )
                    HudIconButton(
                        icon = if (colors.isDark) Icons.Outlined.LightMode else Icons.Outlined.DarkMode,
                        contentDescription = "Theme",
                        onClick = onToggleTheme
                    )
                    HudIconButton(
                        icon = if (state.isFullscreen) Icons.Outlined.FullscreenExit else Icons.Outlined.Fullscreen,
                        contentDescription = "Fullscreen",
                        onClick = onToggleFullscreen,
                        active = state.isFullscreen
                    )
                    HudIconButton(Icons.Outlined.Refresh, "Refresh", onRefresh)
                    HudIconButton(Icons.Outlined.Settings, "Settings", onOpenSettings)
                }
            }
        } else {
            Row(
                modifier = Modifier
                    .horizontalScroll(rememberScrollState())
                    .padding(horizontal = 12.dp, vertical = 6.dp),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(6.dp)
            ) {
                LiveStatusDot(active = state.autoFollow && !state.isSingleExternalImage)
                Text(
                    text = state.counterText,
                    color = colors.textPrimary,
                    fontSize = 13.sp,
                    fontWeight = FontWeight.SemiBold,
                    maxLines = 1
                )
                if (state.formattedCurrentFileName.isNotEmpty()) {
                    Text(
                        text = state.formattedCurrentFileName,
                        color = colors.textSecondary,
                        fontSize = 12.sp,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                        modifier = Modifier.padding(end = 4.dp)
                    )
                }
                if (state.zoomPercent != 100) {
                    ZoomPill(zoomPercent = state.zoomPercent, onClick = onResetZoom)
                }
                HudDivider()
                HudTogglePill(
                    label = if (state.autoFollow) "Auto-Follow" else "Paused",
                    active = state.autoFollow,
                    onClick = onToggleAutoFollow,
                    isLive = true
                )
                HudTextPill(label = "Sort: ${state.sortLabel}", onClick = onToggleSort)
                HudDivider()
                HudIconButton(Icons.Outlined.Home, "Home", onGoHome)
                HudIconButton(Icons.Outlined.GridView, "Browse folders", onOpenBrowser)
                HudIconButton(Icons.Outlined.FolderOpen, "Open folder", onPickFolder)
                HudIconButton(
                    icon = Icons.Outlined.ViewCarousel,
                    contentDescription = "Filmstrip",
                    onClick = onToggleFilmstrip,
                    active = state.isFilmstripVisible
                )
                HudIconButton(
                    icon = when (state.settings.themeMode) {
                        ThemeMode.LIGHT -> Icons.Outlined.DarkMode
                        else -> Icons.Outlined.LightMode
                    },
                    contentDescription = "Toggle theme",
                    onClick = onToggleTheme
                )
                HudIconButton(
                    icon = if (state.isFullscreen) Icons.Outlined.FullscreenExit else Icons.Outlined.Fullscreen,
                    contentDescription = "Fullscreen",
                    onClick = onToggleFullscreen,
                    active = state.isFullscreen
                )
                HudIconButton(Icons.Outlined.Refresh, "Refresh", onRefresh)
                HudIconButton(Icons.Outlined.Settings, "Settings", onOpenSettings)
            }
        }
    }
}

@Composable
fun LiveStatusDot(active: Boolean, modifier: Modifier = Modifier) {
    val colors = LiveBoardThemeDefaults.colors
    Box(
        modifier = modifier
            .size(8.dp)
            .clip(CircleShape)
            .background(if (active) colors.liveDot else colors.textMuted)
    )
}

@Composable
private fun HudDivider() {
    val colors = LiveBoardThemeDefaults.colors
    Box(
        modifier = Modifier
            .width(1.dp)
            .height(20.dp)
            .background(colors.divider)
    )
}

@Composable
fun HudIconButton(
    icon: ImageVector,
    contentDescription: String,
    onClick: () -> Unit,
    active: Boolean = false
) {
    val colors = LiveBoardThemeDefaults.colors
    IconButton(
        onClick = onClick,
        modifier = Modifier
            .size(36.dp)
            .clip(CircleShape)
            .background(if (active) colors.accentSoftFill else androidx.compose.ui.graphics.Color.Transparent)
    ) {
        Icon(
            imageVector = icon,
            contentDescription = contentDescription,
            tint = if (active) colors.accentText else colors.textPrimary,
            modifier = Modifier.size(19.dp)
        )
    }
}

@Composable
private fun HudTogglePill(
    label: String,
    active: Boolean,
    onClick: () -> Unit,
    isLive: Boolean = false
) {
    val colors = LiveBoardThemeDefaults.colors
    val bg = when {
        active && isLive -> colors.liveSoftFill
        active -> colors.accentSoftFill
        else -> colors.surfaceSubtle
    }
    val border = when {
        active && isLive -> colors.liveSoftBorder
        active -> colors.accentSoftBorder
        else -> colors.borderHairline
    }
    val textColor = when {
        active && isLive -> colors.liveText
        active -> colors.accentText
        else -> colors.textSecondary
    }
    Row(
        modifier = Modifier
            .clip(RoundedCornerShape(999.dp))
            .background(bg)
            .border(1.dp, border, RoundedCornerShape(999.dp))
            .clickable(onClick = onClick)
            .padding(horizontal = 10.dp, vertical = 6.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(5.dp)
    ) {
        if (isLive) {
            LiveStatusDot(active = active, modifier = Modifier.size(6.dp))
        }
        Text(
            text = label,
            color = textColor,
            fontSize = 12.sp,
            fontWeight = FontWeight.Medium,
            maxLines = 1
        )
    }
}

@Composable
private fun HudTextPill(
    label: String,
    onClick: () -> Unit
) {
    val colors = LiveBoardThemeDefaults.colors
    Row(
        modifier = Modifier
            .clip(RoundedCornerShape(999.dp))
            .background(colors.surfaceSubtle)
            .border(1.dp, colors.borderHairline, RoundedCornerShape(999.dp))
            .clickable(onClick = onClick)
            .padding(horizontal = 10.dp, vertical = 6.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(4.dp)
    ) {
        Icon(
            imageVector = Icons.Outlined.SortByAlpha,
            contentDescription = null,
            tint = colors.textSecondary,
            modifier = Modifier.size(14.dp)
        )
        Text(
            text = label,
            color = colors.textPrimary,
            fontSize = 12.sp,
            fontWeight = FontWeight.Medium,
            maxLines = 1
        )
    }
}

@Composable
private fun ZoomPill(zoomPercent: Int, onClick: () -> Unit) {
    val colors = LiveBoardThemeDefaults.colors
    Box(
        modifier = Modifier
            .clip(RoundedCornerShape(999.dp))
            .background(colors.accentSoftFill)
            .border(1.dp, colors.accentSoftBorder, RoundedCornerShape(999.dp))
            .clickable(onClick = onClick)
            .padding(horizontal = 8.dp, vertical = 4.dp)
    ) {
        Text(
            text = "$zoomPercent%",
            color = colors.accentText,
            fontSize = 11.sp,
            fontWeight = FontWeight.SemiBold,
            maxLines = 1
        )
    }
}

@Composable
fun ToastPill(
    text: String,
    modifier: Modifier = Modifier
) {
    val colors = LiveBoardThemeDefaults.colors
    Surface(
        modifier = modifier,
        shape = RoundedCornerShape(999.dp),
        color = colors.surfaceGlass,
        border = BorderStroke(1.dp, colors.borderHairline),
        shadowElevation = 6.dp
    ) {
        Text(
            text = text,
            color = colors.textPrimary,
            fontSize = 13.sp,
            fontWeight = FontWeight.Medium,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis,
            modifier = Modifier.padding(horizontal = 14.dp, vertical = 8.dp)
        )
    }
}

@Composable
fun NewImageBannerPill(
    text: String,
    onClick: () -> Unit,
    modifier: Modifier = Modifier
) {
    val colors = LiveBoardThemeDefaults.colors
    Surface(
        modifier = modifier.clickable(onClick = onClick),
        shape = RoundedCornerShape(999.dp),
        color = colors.accentSoftFill,
        border = BorderStroke(1.dp, colors.accentSoftBorder),
        shadowElevation = 8.dp
    ) {
        Row(
            modifier = Modifier.padding(horizontal = 14.dp, vertical = 9.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(8.dp)
        ) {
            LiveStatusDot(active = true)
            Text(
                text = text,
                color = colors.accentText,
                fontSize = 13.sp,
                fontWeight = FontWeight.SemiBold,
                maxLines = 1
            )
        }
    }
}

@Composable
fun UnwatchedFolderBanner(
    notification: FolderChangeNotification,
    onJump: () -> Unit,
    onDismiss: () -> Unit,
    modifier: Modifier = Modifier
) {
    val colors = LiveBoardThemeDefaults.colors
    Surface(
        modifier = modifier,
        shape = RoundedCornerShape(14.dp),
        color = colors.surfaceCard,
        border = BorderStroke(1.dp, colors.liveSoftBorder),
        shadowElevation = 10.dp
    ) {
        Row(
            modifier = Modifier
                .padding(start = 12.dp, end = 6.dp, top = 8.dp, bottom = 8.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(10.dp)
        ) {
            Icon(
                imageVector = Icons.Outlined.AccountTree,
                contentDescription = null,
                tint = colors.liveDot,
                modifier = Modifier.size(18.dp)
            )
            Column(modifier = Modifier.weight(1f)) {
                Text(
                    text = notification.headline,
                    color = colors.liveText,
                    fontSize = 12.sp,
                    fontWeight = FontWeight.SemiBold,
                    maxLines = 1
                )
                Text(
                    text = BidiText.formatPath(notification.relativeFolderPath),
                    color = colors.textPrimary,
                    fontSize = 12.sp,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis
                )
                Text(
                    text = BidiText.formatFileName(notification.fileName),
                    color = colors.textSecondary,
                    fontSize = 11.sp,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis
                )
            }
            TextButton(
                onClick = onJump,
                colors = ButtonDefaults.textButtonColors(
                    containerColor = colors.liveSoftFill,
                    contentColor = colors.liveText
                )
            ) {
                Text("Jump", fontSize = 12.sp, fontWeight = FontWeight.SemiBold)
            }
            IconButton(
                onClick = onDismiss,
                modifier = Modifier.size(30.dp)
            ) {
                Icon(
                    imageVector = Icons.Outlined.Close,
                    contentDescription = "Dismiss notification",
                    tint = colors.textSecondary,
                    modifier = Modifier.size(16.dp)
                )
            }
        }
    }
}
