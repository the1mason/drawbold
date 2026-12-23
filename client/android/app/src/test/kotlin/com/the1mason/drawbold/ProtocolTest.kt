// SPDX-License-Identifier: GPL-3.0-or-later

package com.the1mason.drawbold

import java.io.ByteArrayInputStream
import java.io.DataInputStream
import java.io.EOFException
import java.io.File
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertThrows
import org.junit.Test

/** Checks messages against the shared examples in tests/protocol-vectors. */
class ProtocolTest {
    @Test
    fun `host messages are read`() {
        assertEquals(HostMessage.Hello(0, 1, "0.1.0"), read(vector("hello")))
        assertEquals(HostMessage.Error(1, "Update the app"), read(vector("error")))
        assertEquals(HostMessage.Bye, read(vector("bye")))
        assertEquals(HostMessage.Ping(1234567890123), read(vector("ping")))
    }

    @Test
    fun `client messages are written`() {
        assertArrayEquals(vector("hello-ack"), Protocol.helloAck("0.1.0-é", 2800, 1752))
        assertArrayEquals(vector("error"), Protocol.error(1, "Update the app"))
        assertArrayEquals(vector("bye"), Protocol.bye())
        assertArrayEquals(vector("pong"), Protocol.pong(1234567890123, -5))
        assertArrayEquals(vector("pen-leave"), Protocol.penLeave(3000000))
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
        val input = input(byteArrayOf(99, 0, 0, 0, 2, 0, 0, 0, 1, 2) + vector("bye"))

        assertEquals(HostMessage.Unknown, Protocol.read(input))
        assertEquals(HostMessage.Bye, Protocol.read(input))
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

    private fun read(bytes: ByteArray) = Protocol.read(input(bytes))

    private fun input(bytes: ByteArray) = DataInputStream(ByteArrayInputStream(bytes))

    // Unit tests run in client/android/app.
    private fun vector(name: String) = File("../../../tests/protocol-vectors/$name.bin").readBytes()
}
