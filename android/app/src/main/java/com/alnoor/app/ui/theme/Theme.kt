package com.alnoor.app.ui.theme

import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Shapes
import androidx.compose.material3.Typography
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

// ALNoor palette (owner decision 2026-12-10, second change that day): the colours of the app icon – emerald green and
// gold on a soft sage background with white cards.
// The teacher web app (web/src/index.css) uses the same colours.
val Emerald = Color(0xFF0B5D45)
val DeepEmerald = Color(0xFF003824)
val Jade = Color(0xFF1C7A5A)
val SoftGreen = Color(0xFFDCEFE5)
val SubtleGold = Color(0xFFC9A227)
val SoftGold = Color(0xFFFBF3DA)
val Ink = Color(0xFF14231C)
val Muted = Color(0xFF52625A)
val Sage = Color(0xFFF3F5EF)
val ErrorRed = Color(0xFFB3261E)
val SoftRed = Color(0xFFFCE4E2)

private val LightColors = lightColorScheme(
    primary = Emerald,
    onPrimary = Color.White,
    primaryContainer = SoftGreen,
    onPrimaryContainer = DeepEmerald,
    secondary = SubtleGold,
    onSecondary = Color(0xFF2B2200),
    secondaryContainer = SoftGold,
    onSecondaryContainer = Color(0xFF4A3B00),
    tertiaryContainer = SoftGold,
    onTertiaryContainer = Color(0xFF4A3B00),
    background = Sage,
    onBackground = Ink,
    surface = Color.White,
    onSurface = Ink,
    surfaceVariant = Color(0xFFE8EFE9),
    onSurfaceVariant = Muted,
    // Sheets, menus and dialogs: white and soft sage instead of Material's default lilac tints.
    surfaceContainerLowest = Color.White,
    surfaceContainerLow = Color(0xFFF7F9F5),
    surfaceContainer = Color(0xFFF3F6F1),
    surfaceContainerHigh = Color(0xFFEEF2EC),
    surfaceContainerHighest = Color(0xFFE8EDE6),
    surfaceTint = Emerald,
    outline = Color(0xFFC3D2C8),
    outlineVariant = Color(0xFFE0E8E2),
    error = ErrorRed,
    onError = Color.White,
    errorContainer = SoftRed,
    onErrorContainer = Color(0xFF7A1410),
)

private val AppShapes = Shapes(
    extraSmall = RoundedCornerShape(8.dp),
    small = RoundedCornerShape(12.dp),
    medium = RoundedCornerShape(16.dp),
    large = RoundedCornerShape(22.dp),
    extraLarge = RoundedCornerShape(28.dp),
)

private val AppTypography = Typography().run {
    copy(
        headlineMedium = headlineMedium.copy(fontWeight = FontWeight.Bold),
        // Big, bold screen titles, as in the 2026-12-10 theme.
        headlineSmall = headlineSmall.copy(fontWeight = FontWeight.Bold, fontSize = 26.sp),
        titleLarge = titleLarge.copy(fontWeight = FontWeight.SemiBold),
        titleMedium = titleMedium.copy(fontWeight = FontWeight.SemiBold),
        // Button text: a little larger and bolder than the default, easier to read for everyone.
        labelLarge = labelLarge.copy(fontWeight = FontWeight.SemiBold, fontSize = 16.sp),
    )
}

@Composable
fun ALNoorTheme(content: @Composable () -> Unit) {
    MaterialTheme(colorScheme = LightColors, shapes = AppShapes, typography = AppTypography, content = content)
}
