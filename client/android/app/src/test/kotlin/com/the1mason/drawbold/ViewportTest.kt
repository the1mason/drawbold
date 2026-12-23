// SPDX-License-Identifier: GPL-3.0-or-later

package com.the1mason.drawbold

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class ViewportTest {
    @Test
    fun `zooming and turning keep the point between the fingers in place`() {
        val fingers = Point(1400f, 876f)
        for (rotation in listOf(0f, 30f, 90f, -135f, 180f)) {
            val moved = Viewport().moved(2f, rotation, fingers, fingers, WIDTH, HEIGHT)

            assertEquals(2f, moved.scale)
            assertEquals(rotation, moved.rotation)
            assertClose(Point(0.5f, 0.5f), moved.toPicture(fingers, WIDTH, HEIGHT), 1e-5f)
        }
    }

    @Test
    fun `screen and picture positions are inverse at any zoom and rotation`() {
        for (rotation in listOf(0f, 17f, 90f, 180f, -60f)) {
            val viewport = Viewport().moved(3f, rotation, Point(1000f, 900f), Point(1300f, 700f), WIDTH, HEIGHT)
            val corner = Point(2799f, 1751f)

            assertClose(corner, viewport.toScreen(viewport.toPicture(corner, WIDTH, HEIGHT), WIDTH, HEIGHT), 0.01f)
        }
    }

    @Test
    fun `a quarter turn is clockwise`() {
        val turned = Viewport(rotation = 90f)

        assertClose(Point(0f, 2800f), turned.toScreen(Point(1f, 0f), WIDTH, HEIGHT), 0.01f)
        assertClose(Point(-1752f, 0f), turned.toScreen(Point(0f, 1f), WIDTH, HEIGHT), 0.01f)
    }

    @Test
    fun `without rotation the picture always fills the screen`() {
        val zoomed = Viewport().moved(2f, 0f, Point(0f, 0f), Point(500f, 500f), WIDTH, HEIGHT)
        assertEquals(Viewport(2f, 0f, 0f), zoomed)

        assertEquals(
            Viewport(2f, -2800f, -1752f),
            zoomed.moved(1f, 0f, Point(0f, 0f), Point(-9000f, -9000f), WIDTH, HEIGHT))
        assertEquals(Viewport(), zoomed.moved(0.1f, 0f, Point(900f, 900f), Point(100f, 100f), WIDTH, HEIGHT))
    }

    @Test
    fun `a turned picture can shrink until all of it is on the screen, and stays there`() {
        for (rotation in listOf(90f, 45f, -90f, 20f)) {
            val small = Viewport().moved(0.01f, rotation, Point(0f, 0f), Point(-9000f, 9000f), WIDTH, HEIGHT)

            for (corner in listOf(Point(0f, 0f), Point(1f, 0f), Point(0f, 1f), Point(1f, 1f))) {
                val (x, y) = small.toScreen(corner, WIDTH, HEIGHT)
                assertTrue("$corner at $x, $y", x in -0.5f..WIDTH + 0.5f && y in -0.5f..HEIGHT + 0.5f)
            }
        }
    }

    @Test
    fun `turning back returns to the full picture`() {
        val center = Point(1400f, 876f)
        val small = Viewport().moved(0.1f, 90f, center, center, WIDTH, HEIGHT)

        assertEquals(Viewport(), small.moved(1f, 0f, center, center, WIDTH, HEIGHT))
    }

    @Test
    fun `angles near a quarter turn snap to it`() {
        assertEquals(0f, Viewport.snapped(-4.9f))
        assertEquals(6f, Viewport.snapped(6f))
        assertEquals(90f, Viewport.snapped(86f))
        assertEquals(-90f, Viewport.snapped(272f))
        assertEquals(0f, Viewport.snapped(-361f))
        assertEquals(-160f, Viewport.snapped(200f))
    }

    private fun assertClose(expected: Point, actual: Point, delta: Float) {
        assertEquals(expected.x, actual.x, delta)
        assertEquals(expected.y, actual.y, delta)
    }

    private companion object {
        const val WIDTH = 2800
        const val HEIGHT = 1752
    }
}
