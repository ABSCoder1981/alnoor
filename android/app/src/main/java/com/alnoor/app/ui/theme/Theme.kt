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

// ALNoor palette, the same as the teacher web app (web/src/index.css): deep green with gold accents on a soft,
// light "glass" background (owner decision 2026-12-08: the Android app matches the web design).
val DeepGreen = Color(0xFF0F5132)
val DarkGreen = Color(0xFF0B3D26)
val SoftGreen = Color(0xFFE3F1E8)
val SubtleGold = Color(0xFFC9A227)
val SoftGold = Color(0xFFFBF3DA)
val Ink = Color(0xFF16211B)
val Muted = Color(0xFF55655C)
val OffWhite = Color(0xFFF4F7F5)
val ErrorRed = Color(0xFFB3261E)
val SoftRed = Color(0xFFFCE4E2)

private val LightColors = lightColorScheme(
    primary = DeepGreen,
    onPrimary = Color.White,
    primaryContainer = SoftGreen,
    onPrimaryContainer = DarkGreen,
    secondary = SubtleGold,
    onSecondary = Color.Black,
    secondaryContainer = SoftGold,
    onSecondaryContainer = Color(0xFF4A3B00),
    tertiaryContainer = SoftGold,
    onTertiaryContainer = Color(0xFF4A3B00),
    background = OffWhite,
    onBackground = Ink,
    surface = Color.White,
    onSurface = Ink,
    surfaceVariant = Color(0xFFEDF2EE),
    onSurfaceVariant = Muted,
    outline = Color(0xFFC3D0C8),
    outlineVariant = Color(0xFFE1E8E3),
    error = ErrorRed,
    onError = Color.White,
    errorContainer = SoftRed,
    onErrorContainer = Color(0xFF7A1410),
)

private val AppShapes = Shapes(
    extraSmall = RoundedCornerShape(8.dp),
    small = RoundedCornerShape(12.dp),
    medium = RoundedCornerShape(16.dp),
    large = RoundedCornerShape(24.dp),
    extraLarge = RoundedCornerShape(28.dp),
)

private val AppTypography = Typography().run {
    copy(
        headlineMedium = headlineMedium.copy(fontWeight = FontWeight.Bold),
        headlineSmall = headlineSmall.copy(fontWeight = FontWeight.SemiBold),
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
