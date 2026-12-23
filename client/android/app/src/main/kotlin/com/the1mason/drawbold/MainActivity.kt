// SPDX-License-Identifier: GPL-3.0-or-later

package com.the1mason.drawbold

import android.app.Activity
import android.os.Bundle
import android.view.WindowInsets
import android.view.WindowInsetsController
import android.view.WindowManager

class MainActivity : Activity() {
    private lateinit var penView: PenView
    private var server: InputServer? = null

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        penView = PenView(this, object : PenListener {
            override fun onSamples(samples: List<PenSample>) {
                server?.send(Protocol.penSamples(samples))
            }

            override fun onLeave(time: Long) {
                server?.send(Protocol.penLeave(time))
            }
        })
        setContentView(penView)
    }

    override fun onStart() {
        super.onStart()
        // The app may start before the screen has turned to landscape.
        val panel = windowManager.maximumWindowMetrics.bounds
        val width = maxOf(panel.width(), panel.height())
        val height = minOf(panel.width(), panel.height())
        server = InputServer(width, height) { status ->
            runOnUiThread { penView.status = status }
        }
    }

    override fun onStop() {
        server?.stop()
        server = null
        super.onStop()
    }

    override fun onWindowFocusChanged(hasFocus: Boolean) {
        super.onWindowFocusChanged(hasFocus)
        if (hasFocus) {
            window.insetsController?.apply {
                systemBarsBehavior = WindowInsetsController.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
                hide(WindowInsets.Type.systemBars())
            }
        }
    }
}
