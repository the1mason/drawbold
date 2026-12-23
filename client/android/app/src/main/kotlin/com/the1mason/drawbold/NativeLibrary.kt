// SPDX-License-Identifier: GPL-3.0-or-later

package com.the1mason.drawbold

import android.view.Surface

/** Called from C++. */
internal fun interface ShownListener {
    /** Times are on the clock of [System.nanoTime]. */
    fun onShown(frame: Int, received: Long, shown: Long)
}

/** Entry points of the C++ library in src/main/cpp. Handles are pointers to its objects. */
internal object NativeLibrary {
    init {
        System.loadLibrary("drawbold")
    }

    /** Ties the calling thread to the fastest core. */
    external fun createCoreAwake(): Long
    external fun extendCoreAwake(handle: Long)
    external fun deleteCoreAwake(handle: Long)

    /** Returns 0 if there is no working decoder. [isDirect] says that the surface goes straight to the panel. */
    external fun createDecoder(surface: Surface, width: Int, height: Int, refreshRate: Int, isDirect: Boolean): Long
    external fun feedDecoder(
        handle: Long, bytes: ByteArray, offset: Int, length: Int, frame: Int, last: Boolean): Boolean

    /** Continues on another surface. Returns false if the decoder cannot; it still uses the old one then. */
    external fun setDecoderSurface(handle: Long, surface: Surface, isDirect: Boolean): Boolean

    /** Runs on the calling thread until [stopDecoder] or a failure. */
    external fun runDecoder(handle: Long, listener: ShownListener)
    external fun stopDecoder(handle: Long)

    /** Nothing may use the decoder any more. */
    external fun deleteDecoder(handle: Long)
}
