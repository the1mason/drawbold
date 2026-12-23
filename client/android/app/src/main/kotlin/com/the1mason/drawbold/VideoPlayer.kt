// SPDX-License-Identifier: GPL-3.0-or-later

package com.the1mason.drawbold

import android.view.Surface
import kotlin.concurrent.thread

/** Where the picture of the host goes. Called on the receiving thread. */
internal interface VideoSink {
    fun onStart(start: HostMessage.VideoStart)

    fun onData(data: HostMessage.VideoData)

    /** The session is over. */
    fun onEnd()
}

/**
 * Shows the picture on whatever surface the app has at the moment. The surface comes and goes with
 * the app being visible; the stream comes and goes with the host.
 */
internal class VideoPlayer(
    private val send: (ByteArray) -> Unit,
    private val onPicture: (Boolean) -> Unit,
) : VideoSink {
    private var surface: Surface? = null
    private var isDirect = true
    private var stream: HostMessage.VideoStart? = null
    private var decoder: Decoder? = null
    private var awaitsKeyframe = true
    private var isFrameStart = true
    private var hasPicture = false

    /**
     * Called on the UI thread. Afterwards nothing uses the old surface any more. [isDirect] says that the
     * surface goes straight to the panel. Reports the picture again once the new surface shows it.
     */
    @Synchronized
    fun setSurface(value: Surface?, isDirect: Boolean) {
        if (surface === value) return
        surface = value
        this.isDirect = isDirect
        if (value == null || decoder?.setSurface(value, isDirect) != true) restart()
        // If nothing moves on the Mac, no frame would come by itself.
        if (value != null && stream != null) send(Protocol.keyframeRequest())
    }

    @Synchronized
    override fun onStart(start: HostMessage.VideoStart) {
        stream = start
        isFrameStart = true
        restart()
    }

    @Synchronized
    override fun onData(data: HostMessage.VideoData) {
        val isFirstPart = isFrameStart
        isFrameStart = data.isLast
        if (awaitsKeyframe) {
            if (!data.isKeyframe || !isFirstPart) return
            if (decoder == null) decoder = create()
        }
        val decoder = decoder ?: return
        awaitsKeyframe = false
        if (!decoder.feed(data)) {
            restart()
            send(Protocol.keyframeRequest())
        }
    }

    @Synchronized
    override fun onEnd() {
        stream = null
        restart()
    }

    private fun restart() {
        decoder?.close()
        decoder = null
        awaitsKeyframe = true
        if (hasPicture) {
            hasPicture = false
            onPicture(false)
        }
    }

    private fun create(): Decoder? {
        val surface = surface ?: return null
        val stream = stream ?: return null
        val handle = NativeLibrary.createDecoder(surface, stream.width, stream.height, stream.refreshRate, isDirect)
        return if (handle == 0L) null else Decoder(handle)
    }

    @Synchronized
    private fun onFirstShown(from: Decoder) {
        if (from === decoder) {
            hasPicture = true
            onPicture(true)
        }
    }

    private inner class Decoder(private val handle: Long) {
        @Volatile
        private var isFirst = true

        @Volatile
        private var surfaceSince = 0L

        @Volatile
        private var closing = false

        private val output = thread(name = "Drawbold decoder", priority = Thread.MAX_PRIORITY) {
            NativeLibrary.runDecoder(handle) { frame, received, shown ->
                send(Protocol.frameShown(frame, received, shown))
                if (isFirst && received > surfaceSince && !closing) {
                    isFirst = false
                    // On another thread, because close() waits for this one while holding the lock.
                    thread { onFirstShown(this) }
                }
            }
        }

        fun feed(data: HostMessage.VideoData): Boolean = NativeLibrary.feedDecoder(
            handle, data.bytes, data.offset, data.length, data.frame, data.isLast)

        fun setSurface(value: Surface, isDirect: Boolean): Boolean {
            if (!NativeLibrary.setDecoderSurface(handle, value, isDirect)) return false
            surfaceSince = System.nanoTime()
            isFirst = true
            return true
        }

        fun close() {
            closing = true
            NativeLibrary.stopDecoder(handle)
            output.join()
            NativeLibrary.deleteDecoder(handle)
        }
    }
}
