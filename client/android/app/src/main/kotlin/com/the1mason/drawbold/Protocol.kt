// SPDX-License-Identifier: GPL-3.0-or-later

package com.the1mason.drawbold

import java.io.DataInputStream
import java.io.IOException
import java.nio.ByteBuffer
import java.nio.ByteOrder

/** The host broke the protocol; the session cannot continue. */
internal class ProtocolException(message: String) : IOException(message)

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

/** Messages that the host sends. */
internal sealed interface HostMessage {
    data class Hello(val major: Int, val minor: Int, val appVersion: String) : HostMessage
    data class Error(val code: Int, val text: String) : HostMessage
    data object Bye : HostMessage
    data class Ping(val hostTime: Long) : HostMessage
    data object Unknown : HostMessage
}

/** Encodes and decodes messages as docs/protocol.md describes. */
internal object Protocol {
    const val MAJOR = 0
    const val MINOR = 1

    const val ERROR_VERSION_MISMATCH = 1
    const val ERROR_MALFORMED = 2

    const val MAX_SAMPLES = 256

    private const val HEADER_SIZE = 8
    private const val MAX_LENGTH = 1024
    private const val MAX_UNKNOWN_LENGTH = 65536
    private const val MAX_STRING_LENGTH = 256
    private const val SAMPLE_SIZE = 32

    private const val HELLO = 1
    private const val HELLO_ACK = 2
    private const val ERROR = 3
    private const val BYE = 4
    private const val PING = 5
    private const val PONG = 6
    private const val PEN_SAMPLES = 16
    private const val PEN_LEAVE = 17

    fun helloAck(appVersion: String, panelWidth: Int, panelHeight: Int): ByteArray {
        val version = appVersion.toByteArray()
        return message(HELLO_ACK, 10 + version.size) {
            putShort(MAJOR.toShort())
            putShort(MINOR.toShort())
            putString(version)
            putShort(panelWidth.toShort())
            putShort(panelHeight.toShort())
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

    /** Blocks until the next message arrives. */
    fun read(input: DataInputStream): HostMessage {
        val header = ByteArray(HEADER_SIZE).also(input::readFully).littleEndian()
        val type = header.getShort().toInt() and 0xFFFF
        header.getShort()
        val length = header.getInt().toLong() and 0xFFFFFFFFL
        val limit = if (type in HELLO..PONG) MAX_LENGTH else MAX_UNKNOWN_LENGTH
        if (length > limit) throw ProtocolException("Message $type is too long: $length bytes")

        val payload = ByteArray(length.toInt()).also(input::readFully).littleEndian()
        return when (type) {
            HELLO -> HostMessage.Hello(payload.u16(), payload.u16(), payload.string())
            ERROR -> HostMessage.Error(payload.u16(), payload.string())
            BYE -> HostMessage.Bye
            PING -> {
                payload.need(8)
                HostMessage.Ping(payload.getLong())
            }
            else -> HostMessage.Unknown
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
