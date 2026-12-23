// SPDX-License-Identifier: GPL-3.0-or-later

package com.the1mason.drawbold

import android.net.LocalServerSocket
import android.net.LocalSocket
import android.os.Process
import android.system.ErrnoException
import android.system.Os
import android.system.OsConstants
import java.io.DataInputStream
import java.io.IOException
import java.util.concurrent.LinkedBlockingQueue
import kotlin.concurrent.thread

/**
 * Waits for the Mac on the input socket and runs one session at a time (docs/protocol.md).
 * [onStatus] is called on a background thread.
 */
internal class InputServer(
    private val panelWidth: Int,
    private val panelHeight: Int,
    private val onStatus: (String) -> Unit,
) {
    private val server = LocalServerSocket("drawbold.input")

    @Volatile
    private var stopped = false

    @Volatile
    private var session: Session? = null

    init {
        thread(name = "Drawbold input server", block = ::acceptLoop)
    }

    /** Queues a message for the Mac; does nothing without a session. Never blocks. */
    fun send(message: ByteArray) {
        session?.outgoing?.offer(message)
    }

    fun stop() {
        stopped = true
        session?.let {
            it.outgoing.offer(Protocol.bye())
            it.outgoing.offer(END)
        }
        // Closing alone does not wake a thread that is blocked in accept().
        try {
            Os.shutdown(server.fileDescriptor, OsConstants.SHUT_RDWR)
        } catch (_: ErrnoException) {
        }
        server.close()
    }

    private fun acceptLoop() {
        onStatus("Waiting for the Mac")
        while (!stopped) {
            val socket = try {
                server.accept()
            } catch (_: IOException) {
                break
            }
            if (!isAdb(socket)) {
                socket.close()
                continue
            }
            val reason = Session(socket).run()
            if (!stopped) onStatus(reason)
        }
    }

    /** Other apps on the tablet can reach the socket too; only adb may use it. */
    private fun isAdb(socket: LocalSocket): Boolean = try {
        socket.peerCredentials.uid.let { it == Process.SHELL_UID || it == Process.ROOT_UID }
    } catch (_: IOException) {
        false
    }

    private inner class Session(private val socket: LocalSocket) {
        val outgoing = LinkedBlockingQueue<ByteArray>()

        /** Returns the status to show afterwards. */
        fun run(): String {
            val writer = thread(name = "Drawbold input writer", priority = Thread.MAX_PRIORITY, block = ::writeLoop)
            return try {
                val input = DataInputStream(socket.inputStream)
                socket.soTimeout = HANDSHAKE_TIMEOUT
                handshake(input)
                socket.soTimeout = SILENCE_TIMEOUT
                readLoop(input)
            } catch (e: ProtocolException) {
                outgoing.offer(Protocol.error(Protocol.ERROR_MALFORMED, "The tablet could not read a message"))
                e.message ?: WAITING
            } catch (e: VersionMismatch) {
                e.message ?: WAITING
            } catch (_: IOException) {
                WAITING
            } finally {
                session = null
                outgoing.offer(END)
                writer.join(CLOSE_TIMEOUT)
                socket.close()
            }
        }

        private fun handshake(input: DataInputStream) {
            val hello = Protocol.read(input) as? HostMessage.Hello
                ?: throw ProtocolException("The Mac did not start with Hello")
            if (hello.major != Protocol.MAJOR) {
                val text = "The Mac app speaks protocol ${hello.major}.${hello.minor}, the tablet app " +
                    "${Protocol.MAJOR}.${Protocol.MINOR}; update the older one"
                outgoing.offer(Protocol.error(Protocol.ERROR_VERSION_MISMATCH, text))
                throw VersionMismatch(text)
            }
            outgoing.offer(Protocol.helloAck(BuildConfig.VERSION_NAME, panelWidth, panelHeight))
            session = this
            onStatus("Connected")
        }

        private fun readLoop(input: DataInputStream): String {
            while (true) {
                when (val message = Protocol.read(input)) {
                    is HostMessage.Ping -> outgoing.offer(Protocol.pong(message.hostTime, System.nanoTime()))
                    is HostMessage.Error -> return message.text
                    is HostMessage.Bye -> return WAITING
                    is HostMessage.Hello, HostMessage.Unknown -> Unit
                }
            }
        }

        private fun writeLoop() {
            try {
                val output = socket.outputStream
                while (true) {
                    val message = outgoing.take()
                    if (message === END) break
                    output.write(message)
                }
            } catch (_: IOException) {
                // The reading side ends the session.
            }
            // Wakes the reader, so that both sides end together.
            try {
                socket.shutdownInput()
            } catch (_: IOException) {
            }
        }
    }

    private class VersionMismatch(message: String) : Exception(message)

    private companion object {
        const val WAITING = "Waiting for the Mac"
        const val HANDSHAKE_TIMEOUT = 3000
        const val SILENCE_TIMEOUT = 6000
        const val CLOSE_TIMEOUT = 500L
        val END = ByteArray(0)
    }
}
