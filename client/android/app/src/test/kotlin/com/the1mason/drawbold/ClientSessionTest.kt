// SPDX-License-Identifier: GPL-3.0-or-later

package com.the1mason.drawbold

import java.io.OutputStream
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.util.concurrent.LinkedBlockingQueue
import java.util.concurrent.TimeUnit
import kotlin.concurrent.thread
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Before
import org.junit.Rule
import org.junit.Test
import org.junit.rules.Timeout

/** Runs the session against a fake Mac. */
class ClientSessionTest {
    private val statuses = LinkedBlockingQueue<String>()
    private val toTablet = FakeSource()
    private val sink = object : OutputStream() {
        override fun write(byte: Int) = throw UnsupportedOperationException()
        override fun write(message: ByteArray) = toMac.put(message)
    }
    private val pictures = LinkedBlockingQueue<String>()
    private val video = object : VideoSink {
        override fun onStart(start: HostMessage.VideoStart) = pictures.put("start ${start.width}")
        override fun onData(data: HostMessage.VideoData) = pictures.put("data ${data.length}")
        override fun onEnd() = pictures.put("end")
    }
    private val toMac = LinkedBlockingQueue<ByteArray>()
    private lateinit var session: ClientSession
    private lateinit var runner: Thread

    @get:Rule
    val timeout: Timeout = Timeout.seconds(20)

    @Before
    fun start() {
        session = ClientSession(
            toTablet, sink, Panel(2800, 1752, 120), video, silenceNanos = 600_000_000, statuses::put)
        runner = thread { session.run() }
        expectStatus("Waiting for the Mac")
    }

    @After
    fun stop() {
        toTablet.end()
        runner.join(5000)
        assertFalse("The session did not end with the connection", runner.isAlive)
    }

    @Test
    fun `pen input flows only during a session`() {
        session.send(Protocol.penLeave(1))
        connect()
        session.send(Protocol.penLeave(2))
        assertEquals(17, receive().first)

        send(BYE)
        expectStatus("Waiting for the Mac")
        session.send(Protocol.penLeave(3))
        connect()
    }

    @Test
    fun `answers pings`() {
        connect()
        send(PING, ByteArray(8) { 7 })

        val (type, payload) = receive()

        assertEquals(6, type)
        assertEquals(0x0707070707070707, ByteBuffer.wrap(payload).getLong())
    }

    @Test
    fun `a restarted Mac app takes over at once`() {
        connect()
        send(PING, ByteArray(8))
        receive()

        connect(statusBefore = "Waiting for the Mac")
    }

    @Test
    fun `a Mac app that crashed in the middle of a message can start again`() {
        connect()
        toTablet.add(byteArrayOf(241.toByte(), 0, 0, 0, 0, 0, 16, 0) + ByteArray(5000))

        connect(statusBefore = "Waiting for the Mac")
    }

    @Test
    fun `the picture reaches the player until the session ends`() {
        connect()
        send(32, byteArrayOf(0xF0.toByte(), 0x0A, 0xD8.toByte(), 0x06, 120, 0))
        send(33, ByteArray(8 + 1000))
        send(BYE)

        for (expected in listOf("start 2800", "data 1000", "end")) {
            assertEquals(expected, pictures.poll(5, TimeUnit.SECONDS))
        }
    }

    @Test
    fun `silence ends the session`() {
        connect()

        expectStatus("Waiting for the Mac")

        connect()
    }

    @Test
    fun `another version is refused`() {
        send(SYNC, SYNC_MAGIC)
        send(HELLO, hello(1))

        assertEquals(SYNC, receive().first)
        assertEquals(3, receive().first)
        expectStatus("The Mac app speaks protocol 0.1, the tablet app 0.3; update the older one")
    }

    @Test
    fun `sends the requested bench data`() {
        connect()
        send(240, byteArrayOf(0, 1, 0, 0, 3, 0, 0, 0))

        repeat(3) {
            val (type, payload) = receive()
            assertEquals(241, type)
            assertEquals(256, payload.size)
        }
    }

    private fun connect(statusBefore: String? = null) {
        send(SYNC, SYNC_MAGIC)
        send(HELLO, hello(3))
        assertEquals(SYNC, receive().first)
        assertEquals(2, receive().first)
        statusBefore?.let(::expectStatus)
        expectStatus("Connected")
    }

    private fun hello(minor: Byte) = byteArrayOf(0, 0, minor, 0, 1, 0, 'x'.code.toByte())

    private fun send(type: Int, payload: ByteArray = ByteArray(0)) {
        val message = ByteBuffer.allocate(8 + payload.size).order(ByteOrder.LITTLE_ENDIAN)
        message.putShort(type.toShort()).putShort(0).putInt(payload.size).put(payload)
        toTablet.add(message.array())
    }

    /** The next message as its type and payload. */
    private fun receive(): Pair<Int, ByteArray> {
        val message = checkNotNull(toMac.poll(5, TimeUnit.SECONDS)) { "The tablet sent nothing" }
        val header = ByteBuffer.wrap(message).order(ByteOrder.LITTLE_ENDIAN)
        assertEquals(message.size - 8, header.getInt(4))
        return header.getShort(0).toInt() to message.copyOfRange(8, message.size)
    }

    private fun expectStatus(text: String) = assertEquals(text, statuses.poll(5, TimeUnit.SECONDS))

    private companion object {
        const val HELLO = 1
        const val BYE = 4
        const val PING = 5
        const val SYNC = 7
        val SYNC_MAGIC = byteArrayOf(0x89.toByte(), 0x44, 0x52, 0x57, 0x0D, 0x0A, 0x1A, 0x0A)
    }
}
