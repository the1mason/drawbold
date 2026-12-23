// SPDX-License-Identifier: GPL-3.0-or-later

package com.the1mason.drawbold

import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.util.TypedValue
import android.view.InputDevice
import android.view.MotionEvent
import android.view.View

/** Receives pen input and draws the local cursor. */
internal interface PenListener {
    fun onSamples(samples: List<PenSample>)
    fun onLeave(time: Long)
}

/**
 * The full-screen pen surface. Reports every stylus sample, including the ones Android batches.
 * Fingers do nothing yet (FR-16, FR-27).
 */
internal class PenView(context: Context, private val listener: PenListener) : View(context) {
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
    private val cursorRadius = 5 * resources.displayMetrics.density

    private var last: PenSample? = null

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

    init {
        setBackgroundColor(Color.BLACK)
        // Without this, Android holds samples back until the next screen refresh.
        requestUnbufferedDispatch(InputDevice.SOURCE_STYLUS)
    }

    override fun onTouchEvent(event: MotionEvent): Boolean {
        if (event.actionMasked == MotionEvent.ACTION_DOWN) requestUnbufferedDispatch(event)
        handle(event)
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
        canvas.drawText(status, width / 2f, height / 2f, textPaint)
        last?.let { canvas.drawCircle(it.x * width, it.y * height, cursorRadius, cursorPaint) }
    }

    private fun handle(event: MotionEvent) {
        val pointer = (0 until event.pointerCount)
            .firstOrNull { event.getToolType(it) == MotionEvent.TOOL_TYPE_STYLUS } ?: return
        if (width == 0 || height == 0) return

        val inContact = isInContact(event, pointer)
        val sideButton = event.isButtonPressed(MotionEvent.BUTTON_STYLUS_PRIMARY)
        val samples = ArrayList<PenSample>(event.historySize + 1)
        for (i in 0 until event.historySize) {
            samples += PenSample(
                time = event.getHistoricalEventTimeNanos(i),
                x = event.getHistoricalX(pointer, i) / width,
                y = event.getHistoricalY(pointer, i) / height,
                pressure = event.getHistoricalPressure(pointer, i).coerceIn(0f, 1f),
                tilt = event.getHistoricalAxisValue(MotionEvent.AXIS_TILT, pointer, i),
                orientation = event.getHistoricalOrientation(pointer, i),
                inContact = inContact,
                sideButton = sideButton,
            )
        }
        samples += PenSample(
            time = event.eventTimeNanos,
            x = event.getX(pointer) / width,
            y = event.getY(pointer) / height,
            pressure = event.getPressure(pointer).coerceIn(0f, 1f),
            tilt = event.getAxisValue(MotionEvent.AXIS_TILT, pointer),
            orientation = event.getOrientation(pointer),
            inContact = inContact,
            sideButton = sideButton,
        )
        samples.chunked(Protocol.MAX_SAMPLES).forEach(listener::onSamples)
        last = samples.last()

        removeCallbacks(leave)
        val mayLeave = event.actionMasked == MotionEvent.ACTION_HOVER_EXIT ||
            (!inContact && !event.isHover())
        if (mayLeave) postDelayed(leave, LEAVE_DELAY_MS)
        invalidate()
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

        // Samsung reports touches made with the side button held as actions 211 (down), 212 (up)
        // and 213 (move) instead of the standard ones.
        const val SAMSUNG_PEN_UP = 212
    }
}
