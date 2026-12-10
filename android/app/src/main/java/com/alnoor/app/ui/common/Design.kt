package com.alnoor.app.ui.common

import androidx.annotation.DrawableRes
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.RowScope
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.FilledTonalIconButton
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButtonDefaults
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import com.alnoor.app.R
import com.alnoor.app.ui.theme.DeepEmerald
import com.alnoor.app.ui.theme.Emerald
import com.alnoor.app.ui.theme.Jade
import com.alnoor.app.ui.theme.SubtleGold

/*
 * ALNoor design kit. Colours of the app icon (owner decision 2026-12-10): soft sage background, white rounded cards with
 * a soft shadow, emerald pill buttons, gold highlights, the icon picture as the logo, a floating emerald control bar in
 * class. The web app matches it. Every button is at least 48 dp tall (PRD accessibility), main actions 56–60 dp.
 */

/** The soft sage background behind every screen, with a faint green and gold glow. */
@Composable
fun GlassBackground(modifier: Modifier = Modifier, content: @Composable BoxScope.() -> Unit) {
    val base = MaterialTheme.colorScheme.background
    Box(
        modifier
            .fillMaxSize()
            .background(base)
            .drawBehind {
                val r = size.maxDimension * 0.7f
                drawRect(Brush.radialGradient(listOf(Color(0x66D3EADD), Color.Transparent), center = Offset(0f, 0f), radius = r))
                drawRect(Brush.radialGradient(listOf(Color(0x4DF3E6C2), Color.Transparent), center = Offset(size.width, size.height), radius = r))
            },
        content = content,
    )
}

/** A white, slightly translucent rounded card. With [onClick] the whole card is one large touch target. */
@Composable
fun GlassCard(
    modifier: Modifier = Modifier,
    onClick: (() -> Unit)? = null,
    highlight: Color? = null,
    contentPadding: Dp = 18.dp,
    content: @Composable ColumnScope.() -> Unit,
) {
    val shape = RoundedCornerShape(24.dp)
    val border = BorderStroke(if (highlight != null) 2.dp else 1.dp, highlight ?: Color.White)
    // Solid white: a see-through card shows its own shadow as a lighter rectangle inside it.
    val color = Color.White
    val inner: @Composable () -> Unit = {
        Column(Modifier.padding(contentPadding), verticalArrangement = Arrangement.spacedBy(10.dp), content = content)
    }
    if (onClick != null) {
        Surface(onClick = onClick, modifier = modifier.fillMaxWidth(), shape = shape, color = color, border = border, shadowElevation = 2.dp, content = inner)
    } else {
        Surface(modifier = modifier.fillMaxWidth(), shape = shape, color = color, border = border, shadowElevation = 2.dp, content = inner)
    }
}

/** The ALNoor logo: the app icon picture (owner image, 2026-12-10; same as the web app). Decorative unless [description] is given. */
@Composable
fun BrandMark(size: Dp = 48.dp, description: String? = null) {
    Image(painterResource(R.drawable.alnoor_logo), contentDescription = description, modifier = Modifier.size(size))
}

/** A scrolling screen with the standard spacing. */
@Composable
fun ScreenColumn(modifier: Modifier = Modifier, content: @Composable ColumnScope.() -> Unit) {
    Column(
        modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(horizontal = 16.dp, vertical = 12.dp),
        verticalArrangement = Arrangement.spacedBy(14.dp),
        content = content,
    )
}

/** Screen title row: a round Back button (or the ALNoor mark on the home screen), title and optional subtitle. */
@Composable
fun ScreenHeader(title: String, subtitle: String? = null, onBack: (() -> Unit)? = null, actions: @Composable RowScope.() -> Unit = {}) {
    Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
        if (onBack != null) {
            FilledTonalIconButton(
                onClick = onBack,
                modifier = Modifier.size(48.dp),
                colors = IconButtonDefaults.filledTonalIconButtonColors(containerColor = Color.White, contentColor = MaterialTheme.colorScheme.primary),
            ) {
                Icon(painterResource(R.drawable.ic_arrow_back), contentDescription = stringResource(R.string.back))
            }
        } else {
            BrandMark()
        }
        Column(Modifier.weight(1f)) {
            Text(title, style = MaterialTheme.typography.headlineSmall, color = MaterialTheme.colorScheme.onBackground, maxLines = 2, overflow = TextOverflow.Ellipsis)
            subtitle?.let { Text(it, style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant) }
        }
        actions()
    }
}

@Composable
fun SectionTitle(text: String, modifier: Modifier = Modifier) {
    Text(text, style = MaterialTheme.typography.titleMedium, color = MaterialTheme.colorScheme.onBackground, modifier = modifier.padding(top = 4.dp))
}

@Composable
private fun ButtonContent(text: String, @DrawableRes icon: Int?) {
    if (icon != null) {
        Icon(painterResource(icon), contentDescription = null, modifier = Modifier.size(20.dp))
        Spacer(Modifier.width(8.dp))
    }
    // Up to two centred lines, so a long label in a narrow button wraps instead of being cut off.
    Text(text, maxLines = 2, overflow = TextOverflow.Ellipsis, textAlign = TextAlign.Center)
}

/** The main action of a card or screen: filled emerald (or red for [danger]) pill. */
@Composable
fun PrimaryButton(
    text: String,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    @DrawableRes icon: Int? = null,
    enabled: Boolean = true,
    danger: Boolean = false,
    large: Boolean = false,
) {
    Button(
        onClick = onClick,
        enabled = enabled,
        modifier = modifier.heightIn(min = if (large) 60.dp else 52.dp),
        colors = if (danger) ButtonDefaults.buttonColors(containerColor = MaterialTheme.colorScheme.error, contentColor = MaterialTheme.colorScheme.onError) else ButtonDefaults.buttonColors(),
        contentPadding = PaddingValues(horizontal = 22.dp, vertical = 10.dp),
    ) { ButtonContent(text, icon) }
}

/** A second action: outlined emerald (or red for [danger]) pill. */
@Composable
fun SecondaryButton(
    text: String,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    @DrawableRes icon: Int? = null,
    enabled: Boolean = true,
    danger: Boolean = false,
) {
    val color = if (danger) MaterialTheme.colorScheme.error else MaterialTheme.colorScheme.primary
    OutlinedButton(
        onClick = onClick,
        enabled = enabled,
        modifier = modifier.heightIn(min = 48.dp),
        border = BorderStroke(1.5.dp, if (enabled) color.copy(alpha = 0.6f) else MaterialTheme.colorScheme.outlineVariant),
        colors = ButtonDefaults.outlinedButtonColors(contentColor = color, containerColor = Color.White.copy(alpha = 0.6f)),
        contentPadding = PaddingValues(horizontal = 18.dp, vertical = 8.dp),
    ) { ButtonContent(text, icon) }
}

/** A soft blue pill, for frequent but not main actions. */
@Composable
fun TonalButton(text: String, onClick: () -> Unit, modifier: Modifier = Modifier, @DrawableRes icon: Int? = null, enabled: Boolean = true) {
    FilledTonalButton(
        onClick = onClick,
        enabled = enabled,
        modifier = modifier.heightIn(min = 48.dp),
        colors = ButtonDefaults.filledTonalButtonColors(containerColor = MaterialTheme.colorScheme.primaryContainer, contentColor = MaterialTheme.colorScheme.onPrimaryContainer),
        contentPadding = PaddingValues(horizontal = 18.dp, vertical = 8.dp),
    ) { ButtonContent(text, icon) }
}

/** A small rounded label, e.g. "LIVE NOW" or "Present". */
@Composable
fun StatusPill(text: String, container: Color, content: Color, modifier: Modifier = Modifier) {
    Surface(color = container, contentColor = content, shape = RoundedCornerShape(50), modifier = modifier) {
        Text(text, style = MaterialTheme.typography.labelMedium, fontWeight = FontWeight.Bold, modifier = Modifier.padding(horizontal = 12.dp, vertical = 4.dp))
    }
}

/** A shortcut on the home screen: icon in a soft blue circle beside its label. */
@Composable
fun ActionTile(text: String, @DrawableRes icon: Int, onClick: () -> Unit, modifier: Modifier = Modifier) {
    GlassCard(modifier = modifier.heightIn(min = 72.dp), onClick = onClick, contentPadding = 14.dp) {
        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
            Box(Modifier.size(42.dp).clip(CircleShape).background(MaterialTheme.colorScheme.primaryContainer), contentAlignment = Alignment.Center) {
                Icon(painterResource(icon), contentDescription = null, tint = MaterialTheme.colorScheme.primary)
            }
            Text(text, style = MaterialTheme.typography.titleSmall, fontWeight = FontWeight.SemiBold, color = MaterialTheme.colorScheme.onSurface, maxLines = 2)
        }
    }
}

/** An icon and a line of text, for details such as the next class time. */
@Composable
fun InfoRow(@DrawableRes icon: Int, text: String, color: Color = MaterialTheme.colorScheme.onSurfaceVariant) {
    Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        Icon(painterResource(icon), contentDescription = null, tint = color, modifier = Modifier.size(18.dp))
        Text(text, style = MaterialTheme.typography.bodyMedium, color = color)
    }
}

/** The person's initial in a soft blue circle. */
@Composable
fun Avatar(name: String, size: Dp = 40.dp) {
    Box(Modifier.size(size).clip(CircleShape).background(MaterialTheme.colorScheme.primaryContainer), contentAlignment = Alignment.Center) {
        Text(name.trim().take(1).uppercase(), color = MaterialTheme.colorScheme.primary, fontWeight = FontWeight.Bold)
    }
}

/** "Nothing here yet" inside a card. */
@Composable
fun EmptyNote(text: String) {
    GlassCard { Text(text, color = MaterialTheme.colorScheme.onSurfaceVariant) }
}

/** The emerald "hero" card (white text on a green gradient with a thin gold edge, like the icon), for the most important item on a screen. */
@Composable
fun HeroCard(modifier: Modifier = Modifier, onClick: (() -> Unit)? = null, content: @Composable ColumnScope.() -> Unit) {
    val shape = RoundedCornerShape(26.dp)
    val inner: @Composable () -> Unit = {
        Column(
            Modifier.background(Brush.linearGradient(listOf(Jade, Emerald, DeepEmerald))).padding(20.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
            content = content,
        )
    }
    if (onClick != null) {
        Surface(onClick = onClick, modifier = modifier.fillMaxWidth(), shape = shape, color = Emerald, contentColor = Color.White, border = BorderStroke(1.5.dp, SubtleGold.copy(alpha = 0.7f)), shadowElevation = 4.dp, content = inner)
    } else {
        Surface(modifier = modifier.fillMaxWidth(), shape = shape, color = Emerald, contentColor = Color.White, border = BorderStroke(1.5.dp, SubtleGold.copy(alpha = 0.7f)), shadowElevation = 4.dp, content = inner)
    }
}

/** A gold pill with dark green text (the icon's colours): the main action on a [HeroCard] or a dark screen. */
@Composable
fun GoldButton(text: String, onClick: () -> Unit, modifier: Modifier = Modifier, @DrawableRes icon: Int? = null, enabled: Boolean = true) {
    Button(
        onClick = onClick,
        enabled = enabled,
        modifier = modifier.heightIn(min = 56.dp),
        colors = ButtonDefaults.buttonColors(containerColor = SubtleGold, contentColor = DeepEmerald, disabledContainerColor = SubtleGold.copy(alpha = 0.5f), disabledContentColor = DeepEmerald.copy(alpha = 0.7f)),
        contentPadding = PaddingValues(horizontal = 22.dp, vertical = 10.dp),
    ) { ButtonContent(text, icon) }
}

/** An outlined white pill, the second action on a [HeroCard]. */
@Composable
fun OnDarkOutlinedButton(text: String, onClick: () -> Unit, modifier: Modifier = Modifier, @DrawableRes icon: Int? = null) {
    OutlinedButton(
        onClick = onClick,
        modifier = modifier.heightIn(min = 48.dp),
        border = BorderStroke(1.5.dp, Color.White.copy(alpha = 0.55f)),
        colors = ButtonDefaults.outlinedButtonColors(contentColor = Color.White),
        contentPadding = PaddingValues(horizontal = 18.dp, vertical = 8.dp),
    ) { ButtonContent(text, icon) }
}
