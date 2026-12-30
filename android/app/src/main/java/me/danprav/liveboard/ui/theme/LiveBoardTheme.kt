package me.danprav.liveboard.ui.theme

import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.Immutable
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.graphics.Color
import me.danprav.liveboard.core.model.ThemeMode

@Immutable
data class LiveBoardColors(
    val isDark: Boolean,
    val canvasBackground: Color,
    val surfaceGlass: Color,
    val surfaceCard: Color,
    val surfaceOverlay: Color,
    val surfaceSubtle: Color,
    val surfaceHover: Color,
    val surfacePressed: Color,
    val surfaceThumbIdle: Color,
    val borderHairline: Color,
    val borderCard: Color,
    val borderTopSpecular: Color,
    val divider: Color,
    val textPrimary: Color,
    val textSecondary: Color,
    val textMuted: Color,
    val accent: Color,
    val accentHover: Color,
    val accentSoftFill: Color,
    val accentSoftBorder: Color,
    val accentText: Color,
    val accentSolidText: Color,
    val liveDot: Color,
    val liveSoftFill: Color,
    val liveSoftBorder: Color,
    val liveText: Color,
    val kbdBackground: Color,
    val kbdBorder: Color,
    val kbdText: Color,
    val badgeOnImageBg: Color
)

/** Exact hex palette from src/LiveBoard/Themes/DarkTheme.xaml */
val DarkLiveBoardColors = LiveBoardColors(
    isDark = true,
    canvasBackground = Color(0xFF0E0F12),
    surfaceGlass = Color(0xE614161C),
    surfaceCard = Color(0xF016181F),
    surfaceOverlay = Color(0xCC0E0F12),
    surfaceSubtle = Color(0xFF1A1C23),
    surfaceHover = Color(0x1EFFFFFF),
    surfacePressed = Color(0x2CFFFFFF),
    surfaceThumbIdle = Color(0xFF191B22),
    borderHairline = Color(0x22FFFFFF),
    borderCard = Color(0x1FFFFFFF),
    borderTopSpecular = Color(0x2DFFFFFF),
    divider = Color(0x1CFFFFFF),
    textPrimary = Color(0xFFF4F4F5),
    textSecondary = Color(0xFFA1A1AA),
    textMuted = Color(0xFF71717A),
    accent = Color(0xFF5E6AD2),
    accentHover = Color(0xFF6E7BE2),
    accentSoftFill = Color(0x2E5E6AD2),
    accentSoftBorder = Color(0x887B86E8),
    accentText = Color(0xFFC7D2FE),
    accentSolidText = Color(0xFFFFFFFF),
    liveDot = Color(0xFF10B981),
    liveSoftFill = Color(0x2410B981),
    liveSoftBorder = Color(0x7010B981),
    liveText = Color(0xFF6EE7B7),
    kbdBackground = Color(0xFF1E2028),
    kbdBorder = Color(0x28FFFFFF),
    kbdText = Color(0xFFA1A1AA),
    badgeOnImageBg = Color(0xBA0B0C0F)
)

/** Exact hex palette from src/LiveBoard/Themes/LightTheme.xaml */
val LightLiveBoardColors = LiveBoardColors(
    isDark = false,
    canvasBackground = Color(0xFFF8F9FA),
    surfaceGlass = Color(0xEEFFFFFF),
    surfaceCard = Color(0xF5FFFFFF),
    surfaceOverlay = Color(0xE0F8F9FA),
    surfaceSubtle = Color(0xFFF1F3F5),
    surfaceHover = Color(0x12000000),
    surfacePressed = Color(0x1E000000),
    surfaceThumbIdle = Color(0xFFE9ECEF),
    borderHairline = Color(0x1C000000),
    borderCard = Color(0x18000000),
    borderTopSpecular = Color(0xAAFFFFFF),
    divider = Color(0x16000000),
    textPrimary = Color(0xFF111827),
    textSecondary = Color(0xFF4B5563),
    textMuted = Color(0xFF6B7280),
    accent = Color(0xFF4F46E5),
    accentHover = Color(0xFF4338CA),
    accentSoftFill = Color(0x1C4F46E5),
    accentSoftBorder = Color(0x664F46E5),
    accentText = Color(0xFF3730A3),
    accentSolidText = Color(0xFFFFFFFF),
    liveDot = Color(0xFF059669),
    liveSoftFill = Color(0x18059669),
    liveSoftBorder = Color(0x55059669),
    liveText = Color(0xFF047857),
    kbdBackground = Color(0xFFF1F5F9),
    kbdBorder = Color(0x1E000000),
    kbdText = Color(0xFF475569),
    badgeOnImageBg = Color(0xBA0E1117)
)

val LocalLiveBoardColors = staticCompositionLocalOf { DarkLiveBoardColors }

object LiveBoardThemeDefaults {
    val colors: LiveBoardColors
        @Composable get() = LocalLiveBoardColors.current
}

@Composable
fun LiveBoardTheme(
    themeMode: ThemeMode,
    content: @Composable () -> Unit
) {
    val useDark = when (themeMode) {
        ThemeMode.DARK -> true
        ThemeMode.LIGHT -> false
        ThemeMode.SYSTEM -> isSystemInDarkTheme()
    }
    val palette = if (useDark) DarkLiveBoardColors else LightLiveBoardColors

    val materialScheme = if (useDark) {
        darkColorScheme(
            primary = palette.accent,
            onPrimary = palette.accentSolidText,
            secondary = palette.liveDot,
            background = palette.canvasBackground,
            onBackground = palette.textPrimary,
            surface = palette.surfaceCard,
            onSurface = palette.textPrimary,
            surfaceVariant = palette.surfaceSubtle,
            onSurfaceVariant = palette.textSecondary,
            outline = palette.borderHairline
        )
    } else {
        lightColorScheme(
            primary = palette.accent,
            onPrimary = palette.accentSolidText,
            secondary = palette.liveDot,
            background = palette.canvasBackground,
            onBackground = palette.textPrimary,
            surface = palette.surfaceCard,
            onSurface = palette.textPrimary,
            surfaceVariant = palette.surfaceSubtle,
            onSurfaceVariant = palette.textSecondary,
            outline = palette.borderHairline
        )
    }

    CompositionLocalProvider(LocalLiveBoardColors provides palette) {
        MaterialTheme(
            colorScheme = materialScheme,
            content = content
        )
    }
}
