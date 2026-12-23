// SPDX-License-Identifier: GPL-3.0-or-later

package com.the1mason.drawbold

import android.system.ErrnoException
import android.system.Os
import java.io.FileDescriptor
import java.io.IOException
import java.nio.ByteBuffer

/** Where USB transfers from the host come from. */
internal fun interface TransferSource {
    /**
     * Blocks until data arrives and reads at most one transfer into the empty [buffer], which has
     * room for [MAX_READ] bytes. Longer transfers arrive in several reads. Returns the byte count.
     */
    fun read(buffer: ByteBuffer): Int

    companion object {
        /** Android's accessory driver returns no more than this, and drops what does not fit the buffer. */
        const val MAX_READ = 16384
    }
}

internal class AccessorySource(private val descriptor: FileDescriptor) : TransferSource {
    override fun read(buffer: ByteBuffer): Int = try {
        Os.read(descriptor, buffer)
    } catch (e: ErrnoException) {
        throw IOException("The connection to the Mac was lost", e)
    }
}
