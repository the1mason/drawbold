// SPDX-License-Identifier: GPL-3.0-or-later

package com.the1mason.drawbold

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.hardware.display.DisplayManager
import android.hardware.usb.UsbAccessory
import android.hardware.usb.UsbManager
import android.os.Handler
import android.os.IBinder
import android.os.Looper
import android.os.ParcelFileDescriptor
import android.view.Display
import android.view.Surface
import android.view.WindowManager
import java.io.FileOutputStream
import kotlin.math.roundToInt
import kotlin.concurrent.thread

/** Holds the USB connection to the Mac, so that it survives leaving the app. */
class AccessoryService : Service() {
    @Volatile
    private var stopped = false
    private var running = false

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        startForeground(1, notification(), ServiceInfo.FOREGROUND_SERVICE_TYPE_CONNECTED_DEVICE)
        if (!running) {
            running = true
            thread(name = "Drawbold reader", priority = Thread.MAX_PRIORITY) {
                connect()
                Handler(Looper.getMainLooper()).post { stopSelf() }
            }
        }
        return START_NOT_STICKY
    }

    override fun onTaskRemoved(rootIntent: Intent?) {
        stopSelf()
    }

    override fun onDestroy() {
        stopped = true
        session?.stop()
        session = null
        super.onDestroy()
    }

    private fun connect() {
        val file = open() ?: return
        val awake = NativeLibrary.createCoreAwake()
        val video = object : VideoSink by player {
            override fun onData(data: HostMessage.VideoData) {
                if (!data.isLast) NativeLibrary.extendCoreAwake(awake)
                player.onData(data)
            }
        }
        val connection = file.use {
            ClientSession(
                AccessorySource(it.fileDescriptor), FileOutputStream(it.fileDescriptor), panel(), video,
            ) { text -> status = text }.also { connection ->
                session = connection
                if (stopped) connection.stop()
                connection.run()
            }
        }
        NativeLibrary.deleteCoreAwake(awake)
        if (session === connection) session = null
        status = DISCONNECTED
    }

    private fun panel(): Panel {
        val bounds = getSystemService(WindowManager::class.java).maximumWindowMetrics.bounds
        val display = getSystemService(DisplayManager::class.java).getDisplay(Display.DEFAULT_DISPLAY)
        // The screen may not have turned to landscape yet.
        return Panel(
            maxOf(bounds.width(), bounds.height()),
            minOf(bounds.width(), bounds.height()),
            display.supportedModes.maxOf { it.refreshRate }.roundToInt(),
        )
    }

    /** After a restart of the app, the old connection may need a moment to close. */
    private fun open(): ParcelFileDescriptor? {
        val manager = getSystemService(UsbManager::class.java)
        repeat(20) {
            val accessory = findAccessory(manager)
            if (stopped || accessory == null || !manager.hasPermission(accessory)) return null
            try {
                manager.openAccessory(accessory)?.let { return it }
            } catch (_: IllegalArgumentException) {
                // Not possible right now; try again.
            } catch (_: SecurityException) {
                return null
            }
            Thread.sleep(500)
        }
        return null
    }

    private fun notification(): Notification {
        val channel = NotificationChannel(
            "connection", getString(R.string.connection_channel), NotificationManager.IMPORTANCE_LOW)
        getSystemService(NotificationManager::class.java).createNotificationChannel(channel)
        val open = PendingIntent.getActivity(
            this, 0, Intent(this, MainActivity::class.java), PendingIntent.FLAG_IMMUTABLE)
        return Notification.Builder(this, channel.id)
            .setSmallIcon(android.R.drawable.ic_menu_edit)
            .setContentTitle(getString(R.string.connection_running))
            .setContentIntent(open)
            .setOngoing(true)
            .build()
    }

    internal companion object {
        const val DISCONNECTED = "Connect the tablet to the Mac"

        @Volatile
        private var session: ClientSession? = null

        /** What to show the user. */
        @Volatile
        var status = DISCONNECTED
            private set(value) {
                field = value
                onStatus?.invoke(value)
            }

        /** Called on background threads. */
        @Volatile
        var onStatus: ((String) -> Unit)? = null

        /** Whether the picture of the Mac is on the screen. */
        @Volatile
        var hasPicture = false
            private set(value) {
                field = value
                onPicture?.invoke(value)
            }

        /** Called on background threads. */
        @Volatile
        var onPicture: ((Boolean) -> Unit)? = null

        private val player = VideoPlayer(::send) { hasPicture = it }

        fun setSurface(surface: Surface?, isDirect: Boolean) = player.setSurface(surface, isDirect)

        fun send(message: ByteArray) {
            session?.send(message)
        }

        fun findAccessory(manager: UsbManager): UsbAccessory? =
            manager.accessoryList?.firstOrNull { it.manufacturer == "the1mason" && it.model == "Drawbold" }

        fun start(context: Context) {
            context.startForegroundService(Intent(context, AccessoryService::class.java))
        }
    }
}
