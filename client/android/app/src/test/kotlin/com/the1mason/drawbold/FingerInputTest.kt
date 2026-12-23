// SPDX-License-Identifier: GPL-3.0-or-later

package com.the1mason.drawbold

import org.junit.Assert.assertEquals
import org.junit.Test
import kotlin.math.cos
import kotlin.math.sin

class FingerInputTest {
    private val log = mutableListOf<String>()
    private var turned = 0f
    private val input = FingerInput(10f, object : FingerListener {
        override fun onDraw(x: Float, y: Float, isDown: Boolean, time: Long) {
            log += "${if (isDown) "down" else "up"} ${x.toInt()}"
        }

        override fun onZoomStart() {
            log += "start"
        }

        override fun onZoom(factor: Float, turn: Float, from: Point, to: Point) {
            log += "zoom $factor ${from.x.toInt()} ${to.x.toInt()}"
            turned += turn
        }

        override fun onZoomCancel() {
            log += "cancel"
        }

        override fun onThreeFingerTap() {
            log += "tap"
        }
    }).apply { drawingEnabled = true }

    @Test
    fun `a stroke starts where the finger landed`() {
        touch(100)
        touch(105)
        touch(120)
        touch(130)
        touch()

        assertEquals(listOf("down 100", "down 120", "down 130", "up 130"), log)
    }

    @Test
    fun `a tap clicks`() {
        touch(100)
        touch()

        assertEquals(listOf("down 100", "up 100"), log)
    }

    @Test
    fun `a finger never draws while that is off`() {
        input.drawingEnabled = false
        touch(100)
        touch(200)
        touch()
        touch(100)
        touch()

        assertEquals(emptyList<String>(), log)
    }

    @Test
    fun `two fingers zoom without drawing, also after one of them lifts`() {
        touch(100)
        touch(100, 200)
        touch(50, 250)
        touch(50)
        touch(300)
        touch()

        assertEquals(listOf("start", "zoom 2.0 150 150"), log)
    }

    @Test
    fun `a second finger ends the stroke`() {
        touch(100)
        touch(150)
        touch(150, 300)
        touch()

        assertEquals(listOf("down 100", "down 150", "up 150", "start"), log)
    }

    @Test
    fun `three fingers tap for the settings`() {
        touch(100)
        touch(100, 200, 300)
        touch(101, 200, 300)
        touch(200)
        touch()

        assertEquals(listOf("start", "tap"), log)
    }

    @Test
    fun `the pen coming near ends the stroke and the rest of the touch is ignored`() {
        touch(100)
        touch(150)
        input.cancel(0)
        touch(200)
        touch()
        assertEquals(listOf("down 100", "down 150", "up 150"), log)

        touch(100)
        touch()
        assertEquals(listOf("down 100", "up 100"), log.drop(3))
    }

    @Test
    fun `locked, two fingers do nothing but three still open the settings`() {
        input.zoomEnabled = false
        touch(100, 200)
        touch(50, 250)
        input.cancel(0)
        touch()
        touch(100, 200, 300)
        touch()

        assertEquals(listOf("tap"), log)
    }

    @Test
    fun `turning starts after a clear turn and then follows the fingers`() {
        turnTo(0)
        turnTo(8)
        assertEquals(0f, turned)
        turnTo(30)
        assertEquals(20f, turned, 0.01f)
        turnTo(170)
        turnTo(190)
        assertEquals(180f, turned, 0.01f)
        turnTo(40)
        assertEquals(30f, turned, 0.01f)
    }

    @Test
    fun `a hand that lands just before the pen changes nothing, a finished gesture stays`() {
        touch(100, 200)
        touch(50, 250)
        input.cancel(499_000_000)
        assertEquals("cancel", log.last())
        touch()

        log.clear()
        touch(100, 200)
        touch(50, 250)
        input.cancel(501_000_000)
        assertEquals(listOf("start", "zoom 2.0 150 150"), log)
    }

    private fun touch(vararg positions: Int) = input.update(positions.map { Point(it.toFloat(), 0f) }, 0)

    /** Two fingers around the same center, turned clockwise from horizontal. */
    private fun turnTo(degrees: Int) {
        val x = 500 * cos(Math.toRadians(degrees.toDouble())).toFloat()
        val y = 500 * sin(Math.toRadians(degrees.toDouble())).toFloat()
        input.update(listOf(Point(-x, -y), Point(x, y)), 0)
    }
}
