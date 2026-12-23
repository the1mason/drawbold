// SPDX-License-Identifier: GPL-3.0-or-later

package com.the1mason.drawbold

import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.util.Log
import android.util.TypedValue
import android.view.InputDevice
import android.view.MotionEvent
import android.view.View
import android.view.ViewConfiguration
import kotlin.math.hypot

/** Receives the input of the pen and the fingers. */
internal interface PenListener {
    fun onSamples(samples: List<PenSample>)
    fun onLeave(time: Long)
    fun onMouse(samples: List<MouseSample>)
    fun onViewport(viewport: Viewport)
    fun onSettings()
}

/**
 * Lies over the picture and covers the whole screen. Reports every stylus sample, including the ones
 * Android batches, draws the local cursor (FR-17) and handles the fingers (FR-16, FR-27, FR-28, FR-30, FR-31).
 */
internal class PenView(
    context: Context,
    private val settings: Settings,
    private val listener: PenListener,
) : View(context), FingerListener {
    private val textPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = Color.LTGRAY
        textSize = TypedValue.applyDimension(TypedValue.COMPLEX_UNIT_SP, 16f, resources.displayMetrics)
        textAlign = Paint.Align.CENTER
    }
    private val cursorPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = Color.WHITE
        style = Paint.Style.STROKE
        strokeWidth = 2 * resources.displayMetrics.density
    }
    private val cursorOutlinePaint = Paint(cursorPaint).apply {
        color = Color.BLACK
        strokeWidth = resources.displayMetrics.density
    }
    private val cursorRadius = 5 * resources.displayMetrics.density

    private val fingers = FingerInput(ViewConfiguration.get(context).scaledTouchSlop.toFloat(), this)
    private val mouseSamples = ArrayList<MouseSample>()

    private var last: PenSample? = null
    private var lastOnScreen = Point(0f, 0f)

    // The pen is beside a turned picture, or its stroke began there.
    private var isOutside = false

    // The view when two fingers landed, and how far they have turned it since, before snapping.
    private var viewportBefore = Viewport()
    private var angle = 0f

    private var viewport = Viewport()
        set(value) {
            if (field == value) return
            field = value
            listener.onViewport(value)
            invalidate()
        }

    // Android ends hovering when the pen touches down, and hovering may or may not resume when it
    // lifts. So the pen has left only if nothing follows shortly after.
    private val leave = Runnable {
        last = null
        listener.onLeave(System.nanoTime())
        invalidate()
    }

    var status: String = ""
        set(value) {
            field = value
            invalidate()
        }

    /** Whether there is a picture below; without one, this view shows the status. */
    var hasPicture = false
        set(value) {
            field = value
            invalidate()
        }

    init {
        // Without this, Android holds samples back until the next screen refresh.
        requestUnbufferedDispatch(InputDevice.SOURCE_STYLUS)
    }

    override fun onTouchEvent(event: MotionEvent): Boolean {
        if (event.actionMasked == MotionEvent.ACTION_DOWN) requestUnbufferedDispatch(event)
        if (event.getToolType(0) == MotionEvent.TOOL_TYPE_FINGER) handleFingers(event) else handle(event)
        return true
    }

    override fun onHoverEvent(event: MotionEvent): Boolean {
        handle(event)
        return true
    }

    override fun onDetachedFromWindow() {
        removeCallbacks(leave)
        super.onDetachedFromWindow()
    }

    override fun onDraw(canvas: Canvas) {
        if (!hasPicture) {
            canvas.drawColor(Color.BLACK)
            canvas.drawText(status, width / 2f, height / 2f, textPaint)
            canvas.drawText(
                context.getString(R.string.settings_hint), width / 2f, height / 2f + 2 * textPaint.textSize, textPaint)
        }
        last?.let {
            val (x, y) = viewport.toScreen(Point(it.x, it.y), width, height)
            canvas.drawCircle(x, y, cursorRadius + cursorPaint.strokeWidth, cursorOutlinePaint)
            canvas.drawCircle(x, y, cursorRadius, cursorPaint)
        }
    }

    fun resetView() {
        viewport = Viewport()
    }

    override fun onDraw(x: Float, y: Float, isDown: Boolean, time: Long) {
        val place = viewport.toPicture(Point(x, y), width, height)
        mouseSamples += MouseSample(time, place.x, place.y, isDown)
    }

    override fun onZoomStart() {
        viewportBefore = viewport
        angle = viewport.rotation
    }

    override fun onZoom(factor: Float, turn: Float, from: Point, to: Point) {
        angle += turn
        viewport = viewport.moved(factor, Viewport.snapped(angle), from, to, width, height)
    }

    override fun onZoomCancel() {
        viewport = viewportBefore
    }

    override fun onThreeFingerTap() = listener.onSettings()

    private fun handleFingers(event: MotionEvent) {
        val time = event.eventTimeNanos
        fingers.drawingEnabled = settings.fingerDrawing
        fingers.zoomEnabled = !settings.viewLock
        if (event.actionMasked == MotionEvent.ACTION_CANCEL || (settings.palmRejection && last != null)) {
            fingers.cancel(time)
        }
        for (i in 0 until event.historySize) {
            fingers.update(
                List(event.pointerCount) { Point(event.getHistoricalX(it, i), event.getHistoricalY(it, i)) },
                event.getHistoricalEventTimeNanos(i),
            )
        }
        val lifted = when (event.actionMasked) {
            MotionEvent.ACTION_UP, MotionEvent.ACTION_POINTER_UP -> event.actionIndex
            else -> -1
        }
        val remaining = if (event.actionMasked == MotionEvent.ACTION_CANCEL) emptyList() else
            (0 until event.pointerCount).filter { it != lifted }.map { Point(event.getX(it), event.getY(it)) }
        fingers.update(remaining, time)
        sendMouse()
    }

    private fun sendMouse() {
        if (mouseSamples.isEmpty()) return
        mouseSamples.chunked(Protocol.MAX_SAMPLES).forEach(listener::onMouse)
        mouseSamples.clear()
    }

    private fun handle(event: MotionEvent) {
        val pointer = (0 until event.pointerCount)
            .firstOrNull { event.getToolType(it) == MotionEvent.TOOL_TYPE_STYLUS } ?: return
        if (width == 0 || height == 0) return
        if (settings.palmRejection) {
            fingers.cancel(event.eventTimeNanos)
            sendMouse()
        }

        val inContact = isInContact(event, pointer)
        val sideButton = event.isButtonPressed(MotionEvent.BUTTON_STYLUS_PRIMARY)
        val samples = ArrayList<PenSample>(event.historySize + 1)
        for (i in 0 until event.historySize) {
            val place = viewport.toPicture(
                Point(event.getHistoricalX(pointer, i), event.getHistoricalY(pointer, i)), width, height)
            samples += PenSample(
                time = event.getHistoricalEventTimeNanos(i),
                x = place.x,
                y = place.y,
                pressure = event.getHistoricalPressure(pointer, i).coerceIn(0f, 1f),
                tilt = event.getHistoricalAxisValue(MotionEvent.AXIS_TILT, pointer, i),
                orientation = inPicture(event.getHistoricalOrientation(pointer, i)),
                inContact = inContact,
                sideButton = sideButton,
            )
        }
        val place = viewport.toPicture(Point(event.getX(pointer), event.getY(pointer)), width, height)
        samples += PenSample(
            time = event.eventTimeNanos,
            x = place.x,
            y = place.y,
            pressure = event.getPressure(pointer).coerceIn(0f, 1f),
            tilt = event.getAxisValue(MotionEvent.AXIS_TILT, pointer),
            orientation = inPicture(event.getOrientation(pointer)),
            inContact = inContact,
            sideButton = sideButton,
        )
        logJump(samples, event)
        if (last?.isPressed != true) isOutside = samples[0].x !in 0f..1f || samples[0].y !in 0f..1f
        if (!isOutside) samples.chunked(Protocol.MAX_SAMPLES).forEach(listener::onSamples)
        last = samples.last()

        removeCallbacks(leave)
        val mayLeave = event.actionMasked == MotionEvent.ACTION_HOVER_EXIT ||
            (!inContact && !event.isHover())
        if (mayLeave) postDelayed(leave, LEAVE_DELAY_MS)
        invalidate()
    }

    private val PenSample.isPressed get() = inContact || sideButton

    /** The direction of the pen relative to the picture, which may be turned. */
    private fun inPicture(orientation: Float): Float =
        Math.IEEEremainder(orientation - Math.toRadians(viewport.rotation.toDouble()), 2 * Math.PI).toFloat()

    /** Strokes were once seen to jump across the screen; this tells whether that happens on the tablet. */
    private fun logJump(samples: List<PenSample>, event: MotionEvent) {
        var before = last
        var beforeOnScreen = lastOnScreen
        for (sample in samples) {
            val onScreen = viewport.toScreen(Point(sample.x, sample.y), width, height)
            val distance = hypot(onScreen.x - beforeOnScreen.x, onScreen.y - beforeOnScreen.y)
            if (before != null && before.inContact && sample.inContact && distance > width * JUMP) {
                Log.w("Drawbold", "Pen jumped from $beforeOnScreen to $onScreen in " +
                    "${(sample.time - before.time) / 1000} us; $before; $sample; $viewport; $event")
            }
            before = sample
            beforeOnScreen = onScreen
        }
        lastOnScreen = beforeOnScreen
    }

    private fun isInContact(event: MotionEvent, pointer: Int): Boolean = when (event.actionMasked) {
        MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL, SAMSUNG_PEN_UP -> false
        MotionEvent.ACTION_POINTER_UP -> event.actionIndex != pointer
        else -> !event.isHover()
    }

    private fun MotionEvent.isHover(): Boolean =
        actionMasked == MotionEvent.ACTION_HOVER_ENTER ||
            actionMasked == MotionEvent.ACTION_HOVER_MOVE ||
            actionMasked == MotionEvent.ACTION_HOVER_EXIT

    private companion object {
        const val LEAVE_DELAY_MS = 100L

        // Part of the screen's width between two samples of a stroke, which are a few milliseconds apart.
        const val JUMP = 0.1f

        // Samsung reports touches made with the side button held as actions 211 (down), 212 (up)
        // and 213 (move) instead of the standard ones.
        const val SAMSUNG_PEN_UP = 212
    }
}
