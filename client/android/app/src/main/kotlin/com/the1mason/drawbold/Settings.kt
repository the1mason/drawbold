// SPDX-License-Identifier: GPL-3.0-or-later

package com.the1mason.drawbold

import android.content.Context

/** The choices of the user, kept across restarts. */
internal class Settings(context: Context) {
    private val store = context.getSharedPreferences("settings", Context.MODE_PRIVATE)

    /** Ignore fingers while the pen is near (FR-16). */
    var palmRejection: Boolean
        get() = store.getBoolean("palmRejection", true)
        set(value) = store.edit().putBoolean("palmRejection", value).apply()

    /** Two fingers do not zoom, move or turn the picture (FR-31). */
    var viewLock: Boolean
        get() = store.getBoolean("viewLock", false)
        set(value) = store.edit().putBoolean("viewLock", value).apply()

    /** A finger acts as a mouse (FR-27). */
    var fingerDrawing: Boolean
        get() = store.getBoolean("fingerDrawing", false)
        set(value) = store.edit().putBoolean("fingerDrawing", value).apply()
}
