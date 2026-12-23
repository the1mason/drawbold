// SPDX-License-Identifier: GPL-3.0-or-later

package com.the1mason.drawbold

import java.io.EOFException
import java.io.File
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Test

/** Checks messages against the shared examples in tests/protocol-vectors. */
class ProtocolTest {
    @Test
    fun `host messages are read`() {
        assertEquals(HostMessage.Hello(0, 3, "0.1.0"), read(vector("hello")))
        assertEquals(HostMessage.Error(1, "Update the app"), read(vector("error")))
        assertEquals(HostMessage.Bye, read(vector("bye")))
        assertEquals(HostMessage.Ping(1234567890123), read(vector("ping")))
        assertEquals(HostMessage.BenchRequest(65536, 1000), read(vector("bench-request")))
        assertEquals(HostMessage.VideoStart(2800, 1752, 120), read(vector("video-start")))
    }

    @Test
    fun `picture data is read in place`() {
        val data = read(vector("video-data")) as HostMessage.VideoData

        assertEquals(7, data.frame)
        assertTrue(data.isKeyframe)
        assertTrue(data.isLast)
        assertArrayEquals(
            byteArrayOf(0, 0, 0, 1, 0x40), data.bytes.copyOfRange(data.offset, data.offset + data.length))
    }

    @Test
    fun `client messages are written`() {
        assertArrayEquals(vector("hello-ack"), Protocol.helloAck("0.1.0-é", Panel(2800, 1752, 120)))
        assertArrayEquals(vector("error"), Protocol.error(1, "Update the app"))
        assertArrayEquals(vector("bye"), Protocol.bye())
        assertArrayEquals(vector("sync"), Protocol.sync())
        assertArrayEquals(vector("pong"), Protocol.pong(1234567890123, -5))
        assertArrayEquals(vector("pen-leave"), Protocol.penLeave(3000000))
        assertArrayEquals(vector("keyframe-request"), Protocol.keyframeRequest())
        assertArrayEquals(vector("frame-shown"), Protocol.frameShown(7, 1000000, 2000000))
        assertArrayEquals(
            vector("mouse-samples"),
            Protocol.mouseSamples(listOf(MouseSample(1000000, 0.25f, 0.75f, true), MouseSample(2000000, 1f, 0f, false))),
        )
        assertArrayEquals(
            vector("pen-samples"),
            Protocol.penSamples(
                listOf(
                    PenSample(1000000, 0.25f, 0.75f, 0.5f, 0.125f, -1.5f, inContact = true, sideButton = false),
                    PenSample(2000000, 1f, 0f, 0f, 0f, 0f, inContact = false, sideButton = true),
                ),
            ),
        )
    }

    @Test
    fun `unknown messages are skipped whole`() {
        val reader = reader(byteArrayOf(99, 0, 0, 0, 2, 0, 0, 0, 1, 2) + vector("bye"))

        assertEquals(HostMessage.Unknown, reader.read())
        assertEquals(HostMessage.Bye, reader.read())
    }

    @Test
    fun `everything before the start marker is skipped`() {
        val reader = reader(vector("ping"), byteArrayOf(1, 2, 3), vector("sync"), vector("bye"))

        reader.skipToSync()

        assertEquals(HostMessage.Bye, reader.read())
    }

    @Test
    fun `the start marker is found inside an unfinished message`() {
        val unfinished = byteArrayOf(241.toByte(), 0, 0, 0, 0, 0, 16, 0) + ByteArray(5000)
        val reader = reader(unfinished, vector("sync"), vector("bye"))

        assertThrows(HostRestarted::class.java) { reader.read() }

        assertEquals(HostMessage.Bye, reader.read())
    }

    @Test
    fun `the start marker is found behind a transfer that was cut off`() {
        val reader = reader(byteArrayOf(241.toByte(), 0, 0, 0, 0, 0, 16, 0) + ByteArray(1016) + vector("sync"), vector("bye"))

        assertThrows(HostRestarted::class.java) { reader.read() }

        assertEquals(HostMessage.Bye, reader.read())
    }

    @Test
    fun `messages may span transfers and share them`() {
        val large = byteArrayOf(241.toByte(), 0, 0, 0, 0, 0, 1, 0) + ByteArray(65536)
        val reader = reader(large + vector("ping"), vector("bye"))

        assertEquals(HostMessage.Unknown, reader.read())
        assertEquals(HostMessage.Ping(1234567890123), reader.read())
        assertEquals(HostMessage.Bye, reader.read())
    }

    @Test
    fun `malformed messages are rejected`() {
        val tooLong = byteArrayOf(5, 0, 0, 0, 1, 4, 0, 0)
        val negativeLength = byteArrayOf(99, 0, 0, 0, -1, -1, -1, -1)
        val tooShort = byteArrayOf(5, 0, 0, 0, 1, 0, 0, 0, 0)

        for (bytes in listOf(tooLong, negativeLength, tooShort)) {
            assertThrows(ProtocolException::class.java) { read(bytes) }
        }
        assertThrows(EOFException::class.java) { read(vector("ping").copyOf(12)) }
    }

    private fun read(bytes: ByteArray) = reader(bytes).read()

    private fun reader(vararg transfers: ByteArray) = FakeSource().run {
        transfers.forEach(::add)
        end()
        Protocol.Reader(this)
    }

    // Unit tests run in client/android/app.
    private fun vector(name: String) = File("../../../tests/protocol-vectors/$name.bin").readBytes()
}
