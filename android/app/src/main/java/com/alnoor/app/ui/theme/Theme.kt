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

// ALNoor palette (owner decision 2026-12-10): navy and steel blue on a soft grey-blue background with white cards.
// Gold stays for the "ن" brand mark and highlight notes. The teacher web app (web/src/index.css) uses the same colours.
val Navy = Color(0xFF1F3B63)
val DeepNavy = Color(0xFF152B4B)
val SteelBlue = Color(0xFF4A6FA5)
val SoftBlue = Color(0xFFDDE6F3)
val SubtleGold = Color(0xFFC9A227)
val SoftGold = Color(0xFFFBF3DA)
val Ink = Color(0xFF17223A)
val Muted = Color(0xFF556178)
val Mist = Color(0xFFEEF1F6)
val ErrorRed = Color(0xFFB3261E)
val SoftRed = Color(0xFFFCE4E2)

private val LightColors = lightColorScheme(
    primary = Navy,
    onPrimary = Color.White,
    primaryContainer = SoftBlue,
    onPrimaryContainer = DeepNavy,
    secondary = SteelBlue,
    onSecondary = Color.White,
    secondaryContainer = SoftGold,
    onSecondaryContainer = Color(0xFF4A3B00),
    tertiaryContainer = SoftGold,
    onTertiaryContainer = Color(0xFF4A3B00),
    background = Mist,
    onBackground = Ink,
    surface = Color.White,
    onSurface = Ink,
    surfaceVariant = Color(0xFFE9EEF5),
    onSurfaceVariant = Muted,
    outline = Color(0xFFC5CFDD),
    outlineVariant = Color(0xFFE1E6EE),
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
