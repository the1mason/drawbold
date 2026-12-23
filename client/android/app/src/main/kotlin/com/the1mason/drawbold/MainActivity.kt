// SPDX-License-Identifier: GPL-3.0-or-later

package com.the1mason.drawbold

import android.app.Activity
import android.app.AlertDialog
import android.app.PendingIntent
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.hardware.usb.UsbManager
import android.os.Bundle
import android.view.WindowInsets
import android.view.WindowInsetsController
import android.view.WindowManager
import android.widget.FrameLayout

internal class MainActivity : Activity(), PenListener {
    private lateinit var penView: PenView
    private lateinit var picture: PictureView
    private lateinit var settings: Settings
    private lateinit var usbManager: UsbManager

    private val permissionResult = object : BroadcastReceiver() {
        override fun onReceive(context: Context, intent: Intent) {
            val accessory = AccessoryService.findAccessory(usbManager) ?: return
            if (usbManager.hasPermission(accessory)) AccessoryService.start(this@MainActivity)
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        usbManager = getSystemService(UsbManager::class.java)
        registerReceiver(permissionResult, IntentFilter(ACTION_PERMISSION), RECEIVER_NOT_EXPORTED)
        settings = Settings(this)
        penView = PenView(this, settings, this)
        picture = PictureView(this, AccessoryService::setSurface)
        setContentView(FrameLayout(this).apply {
            addView(picture)
            addView(penView)
        })
    }

    override fun onSamples(samples: List<PenSample>) = AccessoryService.send(Protocol.penSamples(samples))

    override fun onLeave(time: Long) = AccessoryService.send(Protocol.penLeave(time))

    override fun onMouse(samples: List<MouseSample>) = AccessoryService.send(Protocol.mouseSamples(samples))

    override fun onViewport(viewport: Viewport) {
        picture.viewport = viewport
    }

    override fun onSettings() {
        val names = arrayOf(
            getString(R.string.palm_rejection), getString(R.string.view_lock), getString(R.string.finger_drawing))
        val values = booleanArrayOf(settings.palmRejection, settings.viewLock, settings.fingerDrawing)
        AlertDialog.Builder(this)
            .setTitle(R.string.settings)
            .setMultiChoiceItems(names, values) { _, index, value ->
                when (index) {
                    0 -> settings.palmRejection = value
                    1 -> settings.viewLock = value
                    else -> settings.fingerDrawing = value
                }
            }
            .setNeutralButton(R.string.reset_view) { _, _ -> penView.resetView() }
            .setPositiveButton(android.R.string.ok, null)
            .show()
    }

    override fun onDestroy() {
        unregisterReceiver(permissionResult)
        super.onDestroy()
    }

    // Android also sends this when the Mac switches the tablet while the app is open.
    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        connect()
    }

    override fun onStart() {
        super.onStart()
        AccessoryService.onStatus = { status -> runOnUiThread { penView.status = status } }
        AccessoryService.onPicture = { shown ->
            runOnUiThread {
                penView.hasPicture = shown
                if (shown) picture.onPictureShown()
            }
        }
        penView.status = AccessoryService.status
        penView.hasPicture = AccessoryService.hasPicture
        connect()
    }

    override fun onStop() {
        AccessoryService.onStatus = null
        AccessoryService.onPicture = null
        // Another app gets the pen now; do not leave a stroke hanging.
        AccessoryService.send(Protocol.penLeave(System.nanoTime()))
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

    private fun connect() {
        val accessory = AccessoryService.findAccessory(usbManager) ?: return
        if (usbManager.hasPermission(accessory)) {
            AccessoryService.start(this)
        } else {
            // The system adds the result to the intent, so it must be mutable.
            val result = PendingIntent.getBroadcast(
                this, 0, Intent(ACTION_PERMISSION).setPackage(packageName), PendingIntent.FLAG_MUTABLE)
            usbManager.requestPermission(accessory, result)
        }
    }

    private companion object {
        const val ACTION_PERMISSION = "com.the1mason.drawbold.USB_PERMISSION"
    }
}
