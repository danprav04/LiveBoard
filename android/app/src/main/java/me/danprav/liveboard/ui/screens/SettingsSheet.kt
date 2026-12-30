package me.danprav.liveboard.ui.screens

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.Close
import androidx.compose.material.icons.outlined.FolderOpen
import androidx.compose.material.icons.outlined.Home
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import me.danprav.liveboard.BuildConfig
import me.danprav.liveboard.core.model.ThemeMode
import me.danprav.liveboard.core.text.BidiText
import me.danprav.liveboard.ui.state.MainUiState
import me.danprav.liveboard.ui.theme.LiveBoardThemeDefaults

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun SettingsSheet(
    state: MainUiState,
    onDismiss: () -> Unit,
    onPickDefaultFolder: () -> Unit,
    onUseCurrentAsDefault: () -> Unit,
    onClearDefaultFolder: () -> Unit,
    onGoToDefault: () -> Unit,
    onToggleOpenPickerOnLaunch: (Boolean) -> Unit,
    onToggleWatchSubfolders: (Boolean) -> Unit,
    onToggleKeepScreenAwake: (Boolean) -> Unit,
    onSelectTheme: (ThemeMode) -> Unit
) {
    val colors = LiveBoardThemeDefaults.colors
    val sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)

    ModalBottomSheet(
        onDismissRequest = onDismiss,
        sheetState = sheetState,
        containerColor = colors.surfaceCard,
        contentColor = colors.textPrimary
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .verticalScroll(rememberScrollState())
                .padding(horizontal = 20.dp)
                .padding(bottom = 28.dp),
            verticalArrangement = Arrangement.spacedBy(14.dp)
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.SpaceBetween
            ) {
                Text(
                    text = "Settings",
                    color = colors.textPrimary,
                    fontSize = 20.sp,
                    fontWeight = FontWeight.Bold
                )
                IconButton(onClick = onDismiss) {
                    Icon(Icons.Outlined.Close, contentDescription = "Close", tint = colors.textSecondary)
                }
            }

            // Default Folder section
            Surface(
                shape = RoundedCornerShape(14.dp),
                color = colors.surfaceSubtle,
                border = BorderStroke(1.dp, colors.borderHairline),
                modifier = Modifier.fillMaxWidth()
            ) {
                Column(
                    modifier = Modifier.padding(14.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp)
                ) {
                    Text(
                        text = "Default Folder",
                        color = colors.textPrimary,
                        fontSize = 14.sp,
                        fontWeight = FontWeight.SemiBold
                    )
                    Text(
                        text = if (state.hasValidDefaultFolder && state.defaultFolderName.isNotBlank()) {
                            BidiText.formatSegment(state.defaultFolderName)
                        } else if (!state.settings.defaultFolderUri.isNullOrBlank()) {
                            "Folder permission unavailable — choose again"
                        } else {
                            "Not set (starts at last watched folder)"
                        },
                        color = colors.textSecondary,
                        fontSize = 13.sp
                    )
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        OutlinedButton(
                            onClick = onPickDefaultFolder,
                            border = BorderStroke(1.dp, colors.borderHairline),
                            shape = RoundedCornerShape(10.dp)
                        ) {
                            Icon(Icons.Outlined.FolderOpen, contentDescription = null, tint = colors.textPrimary, modifier = Modifier.size(16.dp))
                            Spacer(modifier = Modifier.size(6.dp))
                            Text("Choose", color = colors.textPrimary)
                        }
                        if (state.hasValidDefaultFolder) {
                            OutlinedButton(
                                onClick = onGoToDefault,
                                border = BorderStroke(1.dp, colors.borderHairline),
                                shape = RoundedCornerShape(10.dp)
                            ) {
                                Icon(Icons.Outlined.Home, contentDescription = null, tint = colors.textPrimary, modifier = Modifier.size(16.dp))
                                Spacer(modifier = Modifier.size(6.dp))
                                Text("Open", color = colors.textPrimary)
                            }
                        }
                    }
                    Row(horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                        if (!state.watchedFolderUri.isNullOrBlank() &&
                            state.watchedFolderUri != state.settings.defaultFolderUri
                        ) {
                            TextButton(
                                onClick = onUseCurrentAsDefault,
                                colors = ButtonDefaults.textButtonColors(contentColor = colors.accentText)
                            ) {
                                Text("Use current folder", fontSize = 12.sp)
                            }
                        }
                        if (!state.settings.defaultFolderUri.isNullOrBlank()) {
                            TextButton(
                                onClick = onClearDefaultFolder,
                                colors = ButtonDefaults.textButtonColors(contentColor = colors.textMuted)
                            ) {
                                Text("Clear", fontSize = 12.sp)
                            }
                        }
                    }
                }
            }

            SettingsSwitchRow(
                title = "Show folder browser on launch",
                subtitle = "Opens your default folder's lesson directory on startup",
                checked = state.settings.openPickerOnLaunch,
                onCheckedChange = onToggleOpenPickerOnLaunch
            )
            HorizontalDivider(color = colors.divider)

            SettingsSwitchRow(
                title = "Watch subfolders",
                subtitle = "Include images inside nested subdirectories",
                checked = state.settings.watchSubfolders,
                onCheckedChange = onToggleWatchSubfolders
            )
            HorizontalDivider(color = colors.divider)

            SettingsSwitchRow(
                title = "Keep screen awake",
                subtitle = "Prevent the display from sleeping while viewing a board",
                checked = state.settings.keepScreenAwake,
                onCheckedChange = onToggleKeepScreenAwake
            )
            HorizontalDivider(color = colors.divider)

            // Theme selector (Dark / Light / System)
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Text(
                    text = "Theme",
                    color = colors.textPrimary,
                    fontSize = 14.sp,
                    fontWeight = FontWeight.SemiBold
                )
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(8.dp)
                ) {
                    ThemeOptionChip(
                        label = "Dark",
                        selected = state.settings.themeMode == ThemeMode.DARK,
                        onClick = { onSelectTheme(ThemeMode.DARK) },
                        modifier = Modifier.weight(1f)
                    )
                    ThemeOptionChip(
                        label = "Light",
                        selected = state.settings.themeMode == ThemeMode.LIGHT,
                        onClick = { onSelectTheme(ThemeMode.LIGHT) },
                        modifier = Modifier.weight(1f)
                    )
                    ThemeOptionChip(
                        label = "System",
                        selected = state.settings.themeMode == ThemeMode.SYSTEM,
                        onClick = { onSelectTheme(ThemeMode.SYSTEM) },
                        modifier = Modifier.weight(1f)
                    )
                }
            }

            Spacer(modifier = Modifier.height(4.dp))
            Text(
                text = "LiveBoard Android v${BuildConfig.VERSION_NAME}  •  ${BuildConfig.APPLICATION_ID}",
                color = colors.textMuted,
                fontSize = 11.sp
            )
        }
    }
}

@Composable
private fun SettingsSwitchRow(
    title: String,
    subtitle: String,
    checked: Boolean,
    onCheckedChange: (Boolean) -> Unit
) {
    val colors = LiveBoardThemeDefaults.colors
    Row(
        modifier = Modifier
            .fillMaxWidth()
            .clickable { onCheckedChange(!checked) }
            .padding(vertical = 2.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(12.dp)
    ) {
        Column(modifier = Modifier.weight(1f)) {
            Text(text = title, color = colors.textPrimary, fontSize = 14.sp, fontWeight = FontWeight.Medium)
            Text(text = subtitle, color = colors.textSecondary, fontSize = 12.sp)
        }
        Switch(
            checked = checked,
            onCheckedChange = onCheckedChange,
            colors = SwitchDefaults.colors(
                checkedThumbColor = colors.accentSolidText,
                checkedTrackColor = colors.accent
            )
        )
    }
}

@Composable
private fun ThemeOptionChip(
    label: String,
    selected: Boolean,
    onClick: () -> Unit,
    modifier: Modifier = Modifier
) {
    val colors = LiveBoardThemeDefaults.colors
    Surface(
        shape = RoundedCornerShape(10.dp),
        color = if (selected) colors.accentSoftFill else colors.surfaceSubtle,
        border = BorderStroke(
            width = 1.dp,
            color = if (selected) colors.accentSoftBorder else colors.borderHairline
        ),
        modifier = modifier
            .clip(RoundedCornerShape(10.dp))
            .clickable(onClick = onClick)
    ) {
        Text(
            text = label,
            color = if (selected) colors.accentText else colors.textSecondary,
            fontSize = 13.sp,
            fontWeight = if (selected) FontWeight.SemiBold else FontWeight.Normal,
            modifier = Modifier
                .padding(vertical = 10.dp)
                .fillMaxWidth(),
            textAlign = androidx.compose.ui.text.style.TextAlign.Center
        )
    }
}
