// SPDX-License-Identifier: GPL-3.0-or-later

package com.the1mason.drawbold

import java.io.IOException
import java.io.OutputStream
import java.util.Timer
import java.util.concurrent.LinkedBlockingQueue
import kotlin.concurrent.schedule
import kotlin.concurrent.thread

/**
 * Talks to the host over one two-way connection (docs/protocol.md). The host may come and go while
 * the connection stays, so sessions follow each other on it. [onStatus] is called on background threads.
 */
internal class ClientSession(
    source: TransferSource,
    private val output: OutputStream,
    private val panel: Panel,
    private val video: VideoSink,
    private val silenceNanos: Long = 6_000_000_000,
    private val onStatus: (String) -> Unit,
) {
    private val reader = Protocol.Reader(source)
    private val outgoing = LinkedBlockingQueue<ByteArray>()

    @Volatile
    private var connected = false

    @Volatile
    private var stopped = false

    @Volatile
    private var lastReceived = 0L

    /** Runs on the calling thread until the connection fails or [stop] is called. */
    fun run() {
        val writer = thread(name = "Drawbold writer", priority = Thread.MAX_PRIORITY, block = ::writeLoop)
        // Reading from an accessory cannot time out, so watch for silence from the side.
        val watchdog = Timer("Drawbold watchdog", true)
        watchdog.schedule(silenceNanos / 6_000_000, silenceNanos / 6_000_000) {
            if (connected && System.nanoTime() - lastReceived > silenceNanos) disconnect(WAITING)
        }
        try {
            onStatus(WAITING)
            var synced = false
            while (!stopped) {
                if (!synced) reader.skipToSync()
                synced = serve()
            }
        } catch (_: IOException) {
            // The cable was pulled.
        } finally {
            watchdog.cancel()
            connected = false
            outgoing.offer(END)
            writer.join(500)
        }
    }

    /** Queues a message for the host; does nothing without a session. Never blocks. */
    fun send(message: ByteArray) {
        if (connected) outgoing.offer(message)
    }

    /** Says goodbye. [run] returns once the host sends something or the connection ends. */
    fun stop() {
        send(Protocol.bye())
        stopped = true
        connected = false
        outgoing.offer(END)
    }

    /** Serves one session. Returns true if the host has already started the next one. */
    private fun serve(): Boolean = try {
        serveMessages()
    } finally {
        video.onEnd()
    }

    private fun serveMessages(): Boolean {
        try {
            when (val hello = reader.read()) {
                is HostMessage.Hello -> if (!accept(hello)) return false
                else -> throw ProtocolException("The Mac did not start with Hello")
            }
            while (!stopped) {
                val message = reader.read()
                lastReceived = System.nanoTime()
                if (!connected) return false
                if (!handle(message)) return false
            }
        } catch (_: HostRestarted) {
            if (connected) disconnect(WAITING)
            return true
        } catch (e: ProtocolException) {
            outgoing.offer(Protocol.error(Protocol.ERROR_MALFORMED, "The tablet could not read a message"))
            disconnect(e.message ?: WAITING)
        }
        return false
    }

    private fun accept(hello: HostMessage.Hello): Boolean {
        outgoing.clear()
        outgoing.offer(Protocol.sync())
        // Before 1.0 every version may change anything.
        if (hello.major != Protocol.MAJOR || hello.minor != Protocol.MINOR) {
            val text = "The Mac app speaks protocol ${hello.major}.${hello.minor}, the tablet app " +
                "${Protocol.MAJOR}.${Protocol.MINOR}; update the older one"
            outgoing.offer(Protocol.error(Protocol.ERROR_VERSION_MISMATCH, text))
            onStatus(text)
            return false
        }
        outgoing.offer(Protocol.helloAck(BuildConfig.VERSION_NAME, panel))
        lastReceived = System.nanoTime()
        connected = true
        onStatus("Connected")
        return true
    }

    /** Returns false if the session is over. */
    private fun handle(message: HostMessage): Boolean {
        when (message) {
            is HostMessage.Ping -> outgoing.offer(Protocol.pong(message.hostTime, System.nanoTime()))
            is HostMessage.VideoStart -> video.onStart(message)
            is HostMessage.VideoData -> video.onData(message)
            is HostMessage.BenchRequest -> sendBenchData(message)
            is HostMessage.Error -> {
                disconnect(message.text)
                return false
            }
            is HostMessage.Bye -> {
                disconnect(WAITING)
                return false
            }
            is HostMessage.Hello, HostMessage.Unknown -> Unit
        }
        return true
    }

    private fun sendBenchData(request: HostMessage.BenchRequest) {
        if (request.size !in 1..Protocol.MAX_BENCH_SIZE || request.count !in 1..MAX_BENCH_COUNT) {
            throw ProtocolException("The bench request is out of range")
        }
        val data = Protocol.benchData(request.size)
        repeat(request.count) { outgoing.offer(data) }
    }

    private fun disconnect(status: String) {
        connected = false
        onStatus(status)
    }

    private fun writeLoop() {
        try {
            while (true) {
                val message = outgoing.take()
                if (message === END) break
                output.write(message)
            }
        } catch (_: IOException) {
            // The reading side ends the connection.
        }
    }

    private companion object {
        const val WAITING = "Waiting for the Mac"
        const val MAX_BENCH_COUNT = 200_000
        val END = ByteArray(0)
    }
}
