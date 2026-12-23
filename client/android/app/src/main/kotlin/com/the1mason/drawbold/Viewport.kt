// SPDX-License-Identifier: GPL-3.0-or-later

package com.the1mason.drawbold

import kotlin.math.abs
import kotlin.math.cos
import kotlin.math.min
import kotlin.math.round
import kotlin.math.sin

/** A position on the screen in pixels, or in the picture as fractions of its size. */
internal data class Point(val x: Float, val y: Float)

/**
 * How the picture lies on the screen (FR-28, FR-30). [left] and [top] are where the picture's top left
 * corner is, in screen pixels; the picture is enlarged by [scale] and turned clockwise around that
 * corner by [rotation] degrees.
 */
internal data class Viewport(
    val scale: Float = 1f,
    val left: Float = 0f,
    val top: Float = 0f,
    val rotation: Float = 0f,
) {
    private val cos get() = cos(Math.toRadians(rotation.toDouble()))
    private val sin get() = sin(Math.toRadians(rotation.toDouble()))

    /** The place in the picture under a point of the screen; outside 0 to 1 there is no picture. */
    fun toPicture(point: Point, width: Int, height: Int): Point {
        val x = point.x - left
        val y = point.y - top
        return Point(
            ((x * cos + y * sin) / (width * scale)).toFloat(),
            ((y * cos - x * sin) / (height * scale)).toFloat(),
        )
    }

    fun toScreen(place: Point, width: Int, height: Int): Point {
        val x = place.x * width * scale
        val y = place.y * height * scale
        return Point((left + x * cos - y * sin).toFloat(), (top + x * sin + y * cos).toFloat())
    }

    /** Zooms by [factor] and turns to [newRotation], so that what was under [from] comes to [to]. */
    fun moved(factor: Float, newRotation: Float, from: Point, to: Point, width: Int, height: Int): Viewport {
        val place = toPicture(from, width, height)
        val turned = Viewport(rotation = newRotation)
        val newScale = (scale * factor).coerceIn(turned.smallestScale(width, height), MAX_SCALE)
        val offset = turned.copy(scale = newScale).toScreen(place, width, height)
        return Viewport(newScale, to.x - offset.x, to.y - offset.y, newRotation).inside(width, height)
    }

    /** The scale at which the whole picture just fits; 1 without rotation. */
    private fun smallestScale(width: Int, height: Int): Float {
        val c = abs(cos)
        val s = abs(sin)
        return min(width / (width * c + height * s), height / (width * s + height * c)).toFloat()
    }

    /** Along each side, the picture either covers the screen or lies completely on it. */
    private fun inside(width: Int, height: Int): Viewport {
        val corners = listOf(Point(0f, 0f), Point(1f, 0f), Point(0f, 1f), Point(1f, 1f))
            .map { copy(left = 0f, top = 0f).toScreen(it, width, height) }
        return copy(
            left = limit(left, corners.minOf { it.x }, corners.maxOf { it.x }, width),
            top = limit(top, corners.minOf { it.y }, corners.maxOf { it.y }, height),
        )
    }

    private fun limit(value: Float, low: Float, high: Float, size: Int): Float {
        val atStart = 0f - low
        val atEnd = size - high
        return value.coerceIn(minOf(atStart, atEnd), maxOf(atStart, atEnd))
    }

    companion object {
        const val MAX_SCALE = 8f
        private const val SNAP_DEGREES = 5f

        /** The angle in degrees between -180 and 180, straightened if it is nearly a quarter turn. */
        fun snapped(angle: Float): Float {
            val quarter = round(angle / 90) * 90
            val result = if (abs(angle - quarter) <= SNAP_DEGREES) quarter else angle
            return Math.IEEEremainder(result.toDouble(), 360.0).toFloat() + 0f  // never -0
        }
    }
}
