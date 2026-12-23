// SPDX-License-Identifier: GPL-3.0-or-later

package com.the1mason.drawbold

import kotlin.math.abs
import kotlin.math.atan2
import kotlin.math.hypot
import kotlin.math.sign

/** What the fingers mean. Positions are in screen pixels. */
internal interface FingerListener {
    fun onDraw(x: Float, y: Float, isDown: Boolean, time: Long)

    fun onZoomStart()

    /** Zoom by [factor], turn clockwise by [turn] degrees and move what was under [from] to [to]. */
    fun onZoom(factor: Float, turn: Float, from: Point, to: Point)

    /** That was a hand and not a gesture; go back to how it was at [onZoomStart]. */
    fun onZoomCancel()

    fun onThreeFingerTap()
}

/**
 * Tells drawing with one finger from zooming and turning with two and from the three-finger tap that opens the
 * settings. Fingers rarely land together, so a stroke starts only once the finger has moved or lifted.
 */
internal class FingerInput(private val slop: Float, private val listener: FingerListener) {
    private enum class State { IDLE, UNDECIDED, DRAWING, ZOOMING, IGNORING }

    private var state = State.IDLE
    private var start = Point(0f, 0f)
    private var startTime = 0L
    private var last = Point(0f, 0f)
    private var previous = emptyList<Point>()
    private var mostFingers = 0
    private var startSpread = 0f
    private var hasMoved = false

    private var turned = 0f
    private var isTurning = false

    var drawingEnabled = false

    /** Whether two fingers zoom, move and turn the picture. */
    var zoomEnabled = true

    /** The fingers on the screen after a change or a movement. An empty list means that all have lifted. */
    fun update(fingers: List<Point>, time: Long) {
        if (fingers.isEmpty()) {
            lift(time)
            return
        }
        if (state == State.IDLE) {
            state = State.UNDECIDED
            start = fingers[0]
            startTime = time
            mostFingers = 0
            hasMoved = false
        }
        mostFingers = maxOf(mostFingers, fingers.size)
        when {
            state == State.IGNORING -> Unit
            fingers.size == 1 -> if (state == State.ZOOMING) Unit else moveOne(fingers[0], time)
            else -> zoom(fingers, time)
        }
        previous = fingers
    }

    /** The touch was a palm after all, or the pen came near. Ends a stroke; ignores the fingers until all lift. */
    fun cancel(time: Long) {
        if (state == State.DRAWING) listener.onDraw(last.x, last.y, false, time)
        // A hand often lands just before the pen comes near.
        if (state == State.ZOOMING && zoomEnabled && time - startTime < HAND_NANOS) listener.onZoomCancel()
        if (state != State.IDLE) state = State.IGNORING
    }

    private fun moveOne(finger: Point, time: Long) {
        if (state == State.UNDECIDED) {
            if (distance(start, finger) < slop) return
            hasMoved = true
            if (!drawingEnabled) return
            state = State.DRAWING
            listener.onDraw(start.x, start.y, true, startTime)
        }
        last = finger
        listener.onDraw(finger.x, finger.y, true, time)
    }

    private fun zoom(fingers: List<Point>, time: Long) {
        if (state == State.DRAWING) listener.onDraw(last.x, last.y, false, time)
        val isNew = state != State.ZOOMING || previous.size != fingers.size
        if (isNew) {
            start = center(fingers)
            startSpread = spread(fingers, start)
            turned = 0f
            isTurning = false
        }
        if (state != State.ZOOMING && zoomEnabled) listener.onZoomStart()
        state = State.ZOOMING
        if (isNew) return
        val from = center(previous)
        val to = center(fingers)
        val now = spread(fingers, to)
        val turn = turn(previous, fingers)
        if (turn != 0f || distance(start, to) > slop || abs(now - startSpread) > slop) hasMoved = true
        if (!hasMoved || !zoomEnabled) return
        val before = spread(previous, from)
        val factor = if (before > 0) now / before else 1f
        listener.onZoom(factor, turn, from, to)
    }

    /** How far two fingers turned, in degrees. Fingers always turn a little, so it starts with a clear turn. */
    private fun turn(before: List<Point>, now: List<Point>): Float {
        if (now.size != 2) return 0f
        val turn = Math.IEEEremainder((direction(now) - direction(before)).toDouble(), 360.0).toFloat()
        if (isTurning) return turn
        turned += turn
        if (abs(turned) <= TURN_SLOP_DEGREES) return 0f
        isTurning = true
        return turned - sign(turned) * TURN_SLOP_DEGREES
    }

    private fun direction(fingers: List<Point>) = Math.toDegrees(
        atan2(fingers[1].y - fingers[0].y, fingers[1].x - fingers[0].x).toDouble()).toFloat()

    private fun lift(time: Long) {
        when (state) {
            State.DRAWING -> listener.onDraw(last.x, last.y, false, time)
            State.UNDECIDED -> if (drawingEnabled && !hasMoved) {
                listener.onDraw(start.x, start.y, true, startTime)
                listener.onDraw(start.x, start.y, false, time)
            }
            State.ZOOMING -> if (mostFingers == 3 && !hasMoved && time - startTime < TAP_NANOS) listener.onThreeFingerTap()
            State.IDLE, State.IGNORING -> Unit
        }
        state = State.IDLE
        previous = emptyList()
    }

    private fun center(fingers: List<Point>) =
        Point(fingers.map { it.x }.average().toFloat(), fingers.map { it.y }.average().toFloat())

    private fun spread(fingers: List<Point>, center: Point) =
        fingers.map { distance(it, center) }.average().toFloat()

    private fun distance(a: Point, b: Point) = hypot(a.x - b.x, a.y - b.y)

    private companion object {
        const val TAP_NANOS = 400_000_000L
        const val HAND_NANOS = 500_000_000L
        const val TURN_SLOP_DEGREES = 10f
    }
}
