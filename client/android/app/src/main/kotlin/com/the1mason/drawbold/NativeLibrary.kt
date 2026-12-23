// SPDX-License-Identifier: GPL-3.0-or-later

package com.the1mason.drawbold

/** Entry points of the C++ library in src/main/cpp. */
internal object NativeLibrary {
    init {
        System.loadLibrary("drawbold")
    }

    external fun version(): String
}
