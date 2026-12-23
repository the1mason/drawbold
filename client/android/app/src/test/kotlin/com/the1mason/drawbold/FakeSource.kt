// SPDX-License-Identifier: GPL-3.0-or-later

package com.the1mason.drawbold

import java.io.EOFException
import java.nio.ByteBuffer
import java.util.concurrent.LinkedBlockingQueue

/** Delivers transfers like Android's accessory driver: one per read, long ones in pieces. */
internal class FakeSource : TransferSource {
    private val reads = LinkedBlockingQueue<ByteArray>()

    fun add(transfer: ByteArray) = transfer.asList().chunked(TransferSource.MAX_READ).forEach { reads.add(it.toByteArray()) }

    fun end() = reads.add(ByteArray(0)).let {}

    override fun read(buffer: ByteBuffer): Int {
        val bytes = reads.take()
        if (bytes.isEmpty()) throw EOFException()
        buffer.put(bytes)
        return bytes.size
    }
}
