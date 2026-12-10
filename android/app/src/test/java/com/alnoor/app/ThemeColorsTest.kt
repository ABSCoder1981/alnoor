package com.alnoor.app

import androidx.compose.ui.graphics.toArgb
import com.alnoor.app.ui.theme.ErrorRed
import com.alnoor.app.ui.theme.Navy
import com.alnoor.app.ui.theme.SteelBlue
import org.junit.Assert.assertEquals
import org.junit.Test

class ThemeColorsTest {
    @Test
    fun paletteMatchesPrd() {
        assertEquals(0xFF1F3B63.toInt(), Navy.toArgb())
        assertEquals(0xFF4A6FA5.toInt(), SteelBlue.toArgb())
        assertEquals(0xFFB3261E.toInt(), ErrorRed.toArgb())
    }
}
