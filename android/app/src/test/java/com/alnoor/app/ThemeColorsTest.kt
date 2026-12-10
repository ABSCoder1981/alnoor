package com.alnoor.app

import androidx.compose.ui.graphics.toArgb
import com.alnoor.app.ui.theme.Emerald
import com.alnoor.app.ui.theme.ErrorRed
import com.alnoor.app.ui.theme.SubtleGold
import org.junit.Assert.assertEquals
import org.junit.Test

class ThemeColorsTest {
    @Test
    fun paletteMatchesPrd() {
        assertEquals(0xFF0B5D45.toInt(), Emerald.toArgb())
        assertEquals(0xFFC9A227.toInt(), SubtleGold.toArgb())
        assertEquals(0xFFB3261E.toInt(), ErrorRed.toArgb())
    }
}
