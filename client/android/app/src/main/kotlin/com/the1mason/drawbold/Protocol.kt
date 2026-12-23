// SPDX-License-Identifier: GPL-3.0-or-later

package com.the1mason.drawbold

import java.io.IOException
import java.nio.ByteBuffer
import java.nio.ByteOrder

/** The host broke the protocol; the session cannot continue. */
internal class ProtocolException(message: String) : IOException(message)

/** The host has started over; its Hello comes next. */
internal class HostRestarted : Exception()

/** The screen, in landscape. */
internal data class Panel(val width: Int, val height: Int, val refreshRate: Int)

/** One stylus reading; see docs/protocol.md §4 for the units. */
internal data class PenSample(
    val time: Long,
    val x: Float,
    val y: Float,
    val pressure: Float,
    val tilt: Float,
    val orientation: Float,
    val inContact: Boolean,
    val sideButton: Boolean,
)

/** One reading of a finger that acts as a mouse. Positions are fractions of the display. */
internal data class MouseSample(val time: Long, val x: Float, val y: Float, val isDown: Boolean)

/** Messages that the host sends. */
internal sealed interface HostMessage {
    data class Hello(val major: Int, val minor: Int, val appVersion: String) : HostMessage
    data class Error(val code: Int, val text: String) : HostMessage
    data object Bye : HostMessage
    data class Ping(val hostTime: Long) : HostMessage
    data class BenchRequest(val size: Int, val count: Int) : HostMessage
    data class VideoStart(val width: Int, val height: Int, val refreshRate: Int) : HostMessage

    /** A part of a frame, at [offset] in [bytes]. Valid only until the next message is read. */
    class VideoData(
        val frame: Int,
        val isKeyframe: Boolean,
        val isLast: Boolean,
        val bytes: ByteArray,
        val offset: Int,
        val length: Int,
    ) : HostMessage

    data object Unknown : HostMessage
}

/** Encodes and decodes messages as docs/protocol.md describes. */
internal object Protocol {
    const val MAJOR = 0
    const val MINOR = 3

    const val ERROR_VERSION_MISMATCH = 1
    const val ERROR_MALFORMED = 2

    const val MAX_SAMPLES = 256
    const val MAX_BENCH_SIZE = 1 shl 20

    private const val HEADER_SIZE = 8
    private const val MAX_LENGTH = 1024
    private const val MAX_UNKNOWN_LENGTH = 65536
    private const val MAX_STRING_LENGTH = 256
    private const val SAMPLE_SIZE = 32
    private const val MOUSE_SAMPLE_SIZE = 20
    private const val VIDEO_FIELDS_SIZE = 8

    private const val HELLO = 1
    private const val HELLO_ACK = 2
    private const val ERROR = 3
    private const val BYE = 4
    private const val PING = 5
    private const val PONG = 6
    private const val SYNC = 7
    private const val PEN_SAMPLES = 16
    private const val PEN_LEAVE = 17
    private const val MOUSE_SAMPLES = 18
    private const val VIDEO_START = 32
    private const val VIDEO_DATA = 33
    private const val KEYFRAME_REQUEST = 34
    private const val FRAME_SHOWN = 35
    private const val BENCH_REQUEST = 240
    private const val BENCH_DATA = 241

    private val SYNC_MAGIC = byteArrayOf(0x89.toByte(), 0x44, 0x52, 0x57, 0x0D, 0x0A, 0x1A, 0x0A)

    fun sync(): ByteArray = message(SYNC, SYNC_MAGIC.size) { put(SYNC_MAGIC) }

    fun benchData(size: Int): ByteArray = message(BENCH_DATA, size) {}

    fun helloAck(appVersion: String, panel: Panel): ByteArray {
        val version = appVersion.toByteArray()
        return message(HELLO_ACK, 12 + version.size) {
            putShort(MAJOR.toShort())
            putShort(MINOR.toShort())
            putString(version)
            putShort(panel.width.toShort())
            putShort(panel.height.toShort())
            putShort(panel.refreshRate.toShort())
        }
    }

    fun error(code: Int, text: String): ByteArray {
        val bytes = text.toByteArray()
        return message(ERROR, 4 + bytes.size) {
            putShort(code.toShort())
            putString(bytes)
        }
    }

    fun bye(): ByteArray = message(BYE, 0) {}

    fun pong(hostTime: Long, clientTime: Long): ByteArray = message(PONG, 16) {
        putLong(hostTime)
        putLong(clientTime)
    }

    fun penSamples(samples: List<PenSample>): ByteArray {
        require(samples.size in 1..MAX_SAMPLES)
        return message(PEN_SAMPLES, 4 + samples.size * SAMPLE_SIZE) {
            putShort(samples.size.toShort())
            putShort(0)
            for (sample in samples) {
                putLong(sample.time)
                putFloat(sample.x)
                putFloat(sample.y)
                putFloat(sample.pressure)
                putFloat(sample.tilt)
                putFloat(sample.orientation)
                putInt((if (sample.inContact) 1 else 0) or (if (sample.sideButton) 2 else 0))
            }
        }
    }

    fun penLeave(time: Long): ByteArray = message(PEN_LEAVE, 8) { putLong(time) }

    fun mouseSamples(samples: List<MouseSample>): ByteArray {
        require(samples.size in 1..MAX_SAMPLES)
        return message(MOUSE_SAMPLES, 4 + samples.size * MOUSE_SAMPLE_SIZE) {
            putShort(samples.size.toShort())
            putShort(0)
            for (sample in samples) {
                putLong(sample.time)
                putFloat(sample.x)
                putFloat(sample.y)
                putInt(if (sample.isDown) 1 else 0)
            }
        }
    }

    fun keyframeRequest(): ByteArray = message(KEYFRAME_REQUEST, 0) {}

    fun frameShown(frame: Int, received: Long, shown: Long): ByteArray = message(FRAME_SHOWN, 20) {
        putInt(frame)
        putLong(received)
        putLong(shown)
    }

    /**
     * Reads the messages of the host. The payload buffer is reused, so that large messages do not cause garbage.
     *
     * The host sends Sync as a transfer of its own, so it is always the end of what one read returns,
     * perhaps after the rest of a transfer that was cut off. Looking there notices a restarted host
     * even if the old one stopped in the middle of a message.
     */
    class Reader(private val source: TransferSource) {
        private val sync = sync()
        private val transfer = ByteBuffer.allocateDirect(TransferSource.MAX_READ).apply { limit(0) }
        private val header = ByteArray(HEADER_SIZE)
        private var buffer = ByteArray(65536)

        /** Skips whatever an earlier session left in the connection, up to and including Sync. */
        fun skipToSync() {
            while (!nextTransfer()) Unit
        }

        /** Blocks until the next message arrives. Throws [HostRestarted] if Sync comes instead. */
        fun read(): HostMessage {
            readFully(header, HEADER_SIZE)
            val fields = header.littleEndian()
            val type = fields.getShort().toInt() and 0xFFFF
            fields.getShort()
            val length = fields.getInt().toLong() and 0xFFFFFFFFL
            val limit = when (type) {
                in HELLO..SYNC, VIDEO_START, BENCH_REQUEST -> MAX_LENGTH
                BENCH_DATA -> MAX_BENCH_SIZE
                else -> MAX_UNKNOWN_LENGTH
            }
            if (length > limit) throw ProtocolException("Message $type is too long: $length bytes")

            if (length > buffer.size) buffer = ByteArray(length.toInt())
            readFully(buffer, length.toInt())
            return decode(type, ByteBuffer.wrap(buffer, 0, length.toInt()).order(ByteOrder.LITTLE_ENDIAN))
        }

        private fun decode(type: Int, payload: ByteBuffer): HostMessage = when (type) {
            HELLO -> HostMessage.Hello(payload.u16(), payload.u16(), payload.string())
            ERROR -> HostMessage.Error(payload.u16(), payload.string())
            BYE -> HostMessage.Bye
            PING -> {
                payload.need(8)
                HostMessage.Ping(payload.getLong())
            }
            VIDEO_START -> HostMessage.VideoStart(payload.u16(), payload.u16(), payload.u16())
            VIDEO_DATA -> {
                payload.need(VIDEO_FIELDS_SIZE)
                val frame = payload.getInt()
                val flags = payload.getInt()
                HostMessage.VideoData(
                    frame, flags and 1 != 0, flags and 2 != 0, payload.array(), VIDEO_FIELDS_SIZE, payload.remaining())
            }
            BENCH_REQUEST -> {
                payload.need(8)
                HostMessage.BenchRequest(payload.getInt(), payload.getInt())
            }
            else -> HostMessage.Unknown
        }

        private fun readFully(bytes: ByteArray, length: Int) {
            var done = 0
            while (done < length) {
                if (!transfer.hasRemaining() && nextTransfer()) throw HostRestarted()
                val count = minOf(length - done, transfer.remaining())
                transfer.get(bytes, done, count)
                done += count
            }
        }

        /** Replaces the current transfer with the next one. Returns true, with nothing left to read, if it ends with Sync. */
        private fun nextTransfer(): Boolean {
            transfer.clear()
            val count = source.read(transfer)
            transfer.position(0).limit(count)
            val start = count - sync.size
            if (start < 0 || !sync.indices.all { transfer.get(start + it) == sync[it] }) return false
            transfer.limit(0)
            return true
        }
    }

    private inline fun message(type: Int, length: Int, payload: ByteBuffer.() -> Unit): ByteArray {
        val bytes = ByteArray(HEADER_SIZE + length)
        bytes.littleEndian().apply {
            putShort(type.toShort())
            putShort(0)
            putInt(length)
            payload()
        }
        return bytes
    }

    private fun ByteArray.littleEndian(): ByteBuffer = ByteBuffer.wrap(this).order(ByteOrder.LITTLE_ENDIAN)

    private fun ByteBuffer.putString(utf8: ByteArray) {
        require(utf8.size <= MAX_STRING_LENGTH)
        putShort(utf8.size.toShort())
        put(utf8)
    }

    private fun ByteBuffer.need(bytes: Int) {
        if (remaining() < bytes) throw ProtocolException("A message is too short")
    }

    private fun ByteBuffer.u16(): Int {
        need(2)
        return getShort().toInt() and 0xFFFF
    }

    private fun ByteBuffer.string(): String {
        val length = u16()
        if (length > MAX_STRING_LENGTH) throw ProtocolException("A string is too long")
        need(length)
        return ByteArray(length).also { get(it) }.decodeToString()
    }
}
