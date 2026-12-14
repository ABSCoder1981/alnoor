package com.alnoor.app.ui.lessons

/** Same ayah rules as the server (the server checks again). */
object LessonRules {
    fun validRange(from: Int?, to: Int?): Boolean {
        if (from != null && from !in 1..286) return false
        return to == null || (from != null && to in from..286)
    }
}
