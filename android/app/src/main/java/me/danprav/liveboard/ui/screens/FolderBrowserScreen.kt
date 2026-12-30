package me.danprav.liveboard.ui.screens

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.asPaddingValues
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.navigationBars
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBars
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.ArrowUpward
import androidx.compose.material.icons.outlined.Close
import androidx.compose.material.icons.outlined.Folder
import androidx.compose.material.icons.outlined.FolderOpen
import androidx.compose.material.icons.outlined.Home
import androidx.compose.material.icons.outlined.PlayArrow
import androidx.compose.material.icons.outlined.Refresh
import androidx.compose.material.icons.outlined.Search
import androidx.compose.material.icons.outlined.Settings
import androidx.compose.material.icons.outlined.SortByAlpha
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.OutlinedTextFieldDefaults
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import coil3.compose.AsyncImage
import coil3.request.ImageRequest
import coil3.request.crossfade
import java.text.DateFormat
import java.util.Date
import me.danprav.liveboard.core.model.FolderEntry
import me.danprav.liveboard.core.text.BidiText
import me.danprav.liveboard.ui.components.HudIconButton
import me.danprav.liveboard.ui.components.UnwatchedFolderBanner
import me.danprav.liveboard.ui.state.MainUiState
import me.danprav.liveboard.ui.theme.LiveBoardThemeDefaults

@Composable
fun FolderBrowserScreen(
    state: MainUiState,
    isCompact: Boolean,
    onOpenFolder: (String) -> Unit,
    onBrowseSubfolder: (String) -> Unit,
    onGoUp: () -> Unit,
    onGoHome: () -> Unit,
    onRefresh: () -> Unit,
    onToggleSort: () -> Unit,
    onSearchChange: (String) -> Unit,
    onWatchCurrent: () -> Unit,
    onPickFolder: () -> Unit,
    onOpenSettings: () -> Unit,
    onClose: () -> Unit,
    onJumpToDefaultNotification: () -> Unit,
    onDismissDefaultNotification: () -> Unit
) {
    val colors = LiveBoardThemeDefaults.colors
    val statusPad = WindowInsets.statusBars.asPaddingValues()
    val navPad = WindowInsets.navigationBars.asPaddingValues()

    Column(
        modifier = Modifier
            .fillMaxSize()
            .background(colors.canvasBackground)
            .padding(
                top = statusPad.calculateTopPadding() + 8.dp,
                bottom = navPad.calculateBottomPadding()
            )
    ) {
        // Header bar
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 12.dp, vertical = 4.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(4.dp)
        ) {
            if (state.canBrowserGoUp) {
                HudIconButton(Icons.Outlined.ArrowUpward, "Parent folder", onGoUp)
            }
            Column(modifier = Modifier.weight(1f).padding(horizontal = 4.dp)) {
                Text(
                    text = BidiText.formatSegment(state.browserFolderName),
                    color = colors.textPrimary,
                    fontSize = 18.sp,
                    fontWeight = FontWeight.Bold,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis
                )
                Text(
                    text = "${state.browserFolders.size} folders",
                    color = colors.textMuted,
                    fontSize = 12.sp
                )
            }
            if (state.canBrowserJumpToDefault) {
                HudIconButton(Icons.Outlined.Home, "Default folder", onGoHome)
            }
            HudIconButton(Icons.Outlined.FolderOpen, "Open folder", onPickFolder)
            HudIconButton(Icons.Outlined.Refresh, "Refresh", onRefresh)
            HudIconButton(Icons.Outlined.Settings, "Settings", onOpenSettings)
            if (state.hasFolder) {
                HudIconButton(Icons.Outlined.Close, "Back to viewer", onClose)
            }
        }

        // Unwatched folder notification banner if active
        state.defaultFolderNotification?.let { notif ->
            UnwatchedFolderBanner(
                notification = notif,
                onJump = onJumpToDefaultNotification,
                onDismiss = onDismissDefaultNotification,
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 14.dp, vertical = 6.dp)
            )
        }

        // Search + Sort + Watch Here toolbar
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 14.dp, vertical = 8.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(8.dp)
        ) {
            OutlinedTextField(
                value = state.browserSearchText,
                onValueChange = onSearchChange,
                placeholder = { Text("Search folders...", color = colors.textMuted, fontSize = 14.sp) },
                leadingIcon = { Icon(Icons.Outlined.Search, contentDescription = null, tint = colors.textSecondary) },
                trailingIcon = if (state.browserSearchText.isNotEmpty()) {
                    {
                        Icon(
                            imageVector = Icons.Outlined.Close,
                            contentDescription = "Clear search",
                            tint = colors.textSecondary,
                            modifier = Modifier.clickable { onSearchChange("") }
                        )
                    }
                } else null,
                singleLine = true,
                shape = RoundedCornerShape(12.dp),
                colors = OutlinedTextFieldDefaults.colors(
                    focusedBorderColor = colors.accent,
                    unfocusedBorderColor = colors.borderHairline,
                    focusedTextColor = colors.textPrimary,
                    unfocusedTextColor = colors.textPrimary,
                    focusedContainerColor = colors.surfaceSubtle,
                    unfocusedContainerColor = colors.surfaceSubtle
                ),
                modifier = Modifier.weight(1f)
            )
            Surface(
                shape = RoundedCornerShape(12.dp),
                color = colors.surfaceSubtle,
                border = BorderStroke(1.dp, colors.borderHairline),
                modifier = Modifier
                    .height(52.dp)
                    .clickable(onClick = onToggleSort)
            ) {
                Row(
                    modifier = Modifier.padding(horizontal = 12.dp),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(5.dp)
                ) {
                    Icon(Icons.Outlined.SortByAlpha, contentDescription = null, tint = colors.textSecondary, modifier = Modifier.size(16.dp))
                    Text(state.browserSortLabel, color = colors.textPrimary, fontSize = 13.sp, fontWeight = FontWeight.Medium)
                }
            }
            if (!state.browserFolderUri.isNullOrBlank()) {
                TextButton(onClick = onWatchCurrent) {
                    Icon(Icons.Outlined.PlayArrow, contentDescription = null, tint = colors.accentText, modifier = Modifier.size(18.dp))
                    if (!isCompact) {
                        Spacer(modifier = Modifier.size(4.dp))
                        Text("Watch here", color = colors.accentText, fontSize = 13.sp, fontWeight = FontWeight.SemiBold)
                    }
                }
            }
        }

        when {
            state.isBrowserLoading -> {
                Box(modifier = Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
                    CircularProgressIndicator(color = colors.accent, strokeWidth = 2.5.dp)
                }
            }
            state.browserFolders.isEmpty() -> {
                Box(modifier = Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
                    Column(
                        horizontalAlignment = Alignment.CenterHorizontally,
                        verticalArrangement = Arrangement.spacedBy(10.dp),
                        modifier = Modifier.padding(24.dp)
                    ) {
                        Icon(Icons.Outlined.Folder, contentDescription = null, tint = colors.textMuted, modifier = Modifier.size(44.dp))
                        Text(state.browserEmptyMessage, color = colors.textSecondary, fontSize = 14.sp)
                        TextButton(onClick = onWatchCurrent) {
                            Text("Watch this folder", color = colors.accentText, fontWeight = FontWeight.SemiBold)
                        }
                    }
                }
            }
            else -> {
                LazyVerticalGrid(
                    columns = GridCells.Adaptive(minSize = if (isCompact) 160.dp else 210.dp),
                    contentPadding = PaddingValues(horizontal = 14.dp, vertical = 6.dp),
                    horizontalArrangement = Arrangement.spacedBy(12.dp),
                    verticalArrangement = Arrangement.spacedBy(12.dp),
                    modifier = Modifier.fillMaxSize()
                ) {
                    items(
                        items = state.browserFolders,
                        key = { it.id }
                    ) { entry ->
                        FolderCard(
                            entry = entry,
                            onClick = {
                                if (entry.isNavigationOnly) {
                                    onBrowseSubfolder(entry.uri)
                                } else {
                                    onOpenFolder(entry.uri)
                                }
                            }
                        )
                    }
                }
            }
        }
    }
}

@Composable
private fun FolderCard(
    entry: FolderEntry,
    onClick: () -> Unit
) {
    val colors = LiveBoardThemeDefaults.colors
    val context = LocalContext.current
    val dateText = if (entry.lastActivityEpochMs > 0L) {
        DateFormat.getDateTimeInstance(DateFormat.SHORT, DateFormat.SHORT)
            .format(Date(entry.lastActivityEpochMs))
    } else {
        ""
    }

    Surface(
        shape = RoundedCornerShape(14.dp),
        color = colors.surfaceCard,
        border = BorderStroke(1.dp, colors.borderCard),
        modifier = Modifier
            .fillMaxWidth()
            .clickable(onClick = onClick)
    ) {
        Column {
            Box(
                modifier = Modifier
                    .fillMaxWidth()
                    .aspectRatio(16f / 10f)
                    .background(colors.surfaceThumbIdle),
                contentAlignment = Alignment.Center
            ) {
                val preview = entry.previewImage
                if (preview != null) {
                    AsyncImage(
                        model = ImageRequest.Builder(context)
                            .data(preview.uri)
                            .memoryCacheKey("card:${preview.cacheKey()}")
                            .diskCacheKey("card:${preview.cacheKey()}")
                            .crossfade(true)
                            .build(),
                        contentDescription = entry.name,
                        contentScale = ContentScale.Crop,
                        modifier = Modifier.fillMaxSize()
                    )
                } else {
                    Icon(
                        imageVector = Icons.Outlined.Folder,
                        contentDescription = null,
                        tint = colors.textMuted,
                        modifier = Modifier.size(38.dp)
                    )
                }
                Box(
                    modifier = Modifier
                        .align(Alignment.BottomStart)
                        .padding(8.dp)
                        .clip(RoundedCornerShape(6.dp))
                        .background(colors.badgeOnImageBg)
                        .padding(horizontal = 7.dp, vertical = 3.dp)
                ) {
                    Text(
                        text = entry.badgeText,
                        color = androidx.compose.ui.graphics.Color.White,
                        fontSize = 11.sp,
                        fontWeight = FontWeight.Medium
                    )
                }
            }
            Column(
                modifier = Modifier.padding(horizontal = 11.dp, vertical = 9.dp),
                verticalArrangement = Arrangement.spacedBy(2.dp)
            ) {
                Text(
                    text = BidiText.formatSegment(entry.name),
                    color = colors.textPrimary,
                    fontSize = 14.sp,
                    fontWeight = FontWeight.SemiBold,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis
                )
                if (dateText.isNotEmpty()) {
                    Text(
                        text = dateText,
                        color = colors.textMuted,
                        fontSize = 11.sp,
                        maxLines = 1
                    )
                }
            }
        }
    }
}
