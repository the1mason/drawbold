// SPDX-License-Identifier: GPL-3.0-or-later

package com.the1mason.drawbold

import android.content.Context
import android.graphics.Color
import android.graphics.SurfaceTexture
import android.view.Surface
import android.view.SurfaceHolder
import android.view.SurfaceView
import android.view.TextureView
import android.view.View
import android.widget.FrameLayout

/**
 * Holds the surface that the picture is decoded to. Normally that is a [SurfaceView], the fastest way
 * to the panel, but Android cannot turn one. So a turned picture (FR-30) goes to a [TextureView] on
 * top, which takes longer because the app itself has to draw it.
 *
 * Each view stays visible until the other one has a frame, so that changing between them does not flash.
 */
internal class PictureView(
    context: Context,
    private val setSurface: (surface: Surface?, isDirect: Boolean) -> Unit,
) : FrameLayout(context), SurfaceHolder.Callback, TextureView.SurfaceTextureListener {
    private val direct = SurfaceView(context)
    private val backdrop = View(context).apply {
        setBackgroundColor(Color.BLACK)
        visibility = INVISIBLE
    }
    private var directSurface: Surface? = null
    private var turned: TextureView? = null
    private var turnedSurface: Surface? = null

    var viewport = Viewport()
        set(value) {
            val changesView = (field.rotation != 0f) != (value.rotation != 0f)
            field = value
            if (value.rotation == 0f) place(direct)
            turned?.let(::place)
            if (changesView) changeView()
        }

    init {
        addView(direct)
        addView(backdrop)
        direct.holder.addCallback(this)
    }

    /** The first frame after a change of the surface is on the screen. */
    fun onPictureShown() {
        if (viewport.rotation == 0f) removeTurned()
    }

    private fun changeView() {
        if (viewport.rotation != 0f && turned == null) {
            // Its surface comes later, in onSurfaceTextureAvailable.
            turned = TextureView(context).also {
                it.isOpaque = false
                it.surfaceTextureListener = this
                place(it)
                addView(it)
            }
        } else {
            useSurface()
        }
    }

    private fun useSurface() {
        // Without the direct surface the app is not visible.
        val direct = directSurface
        val turned = turnedSurface
        when {
            direct == null -> setSurface(null, true)
            viewport.rotation != 0f && turned != null -> setSurface(turned, false)
            else -> setSurface(direct, true)
        }
    }

    private fun place(view: View) {
        view.pivotX = 0f
        view.pivotY = 0f
        view.scaleX = viewport.scale
        view.scaleY = viewport.scale
        view.rotation = viewport.rotation
        view.translationX = viewport.left
        view.translationY = viewport.top
    }

    private fun removeTurned() {
        backdrop.visibility = INVISIBLE
        turned?.let(::removeView)
        turned = null
    }

    override fun surfaceCreated(holder: SurfaceHolder) = Unit

    override fun surfaceChanged(holder: SurfaceHolder, format: Int, width: Int, height: Int) {
        val refreshRate = display.supportedModes.maxOf { it.refreshRate }
        holder.surface.setFrameRate(
            refreshRate, Surface.FRAME_RATE_COMPATIBILITY_FIXED_SOURCE, Surface.CHANGE_FRAME_RATE_ALWAYS)
        directSurface = holder.surface
        useSurface()
    }

    override fun surfaceDestroyed(holder: SurfaceHolder) {
        directSurface = null
        useSurface()
    }

    override fun onSurfaceTextureAvailable(texture: SurfaceTexture, width: Int, height: Int) {
        turnedSurface = Surface(texture)
        useSurface()
    }

    override fun onSurfaceTextureSizeChanged(texture: SurfaceTexture, width: Int, height: Int) = Unit

    override fun onSurfaceTextureUpdated(texture: SurfaceTexture) {
        if (turned != null) backdrop.visibility = VISIBLE
    }

    override fun onSurfaceTextureDestroyed(texture: SurfaceTexture): Boolean {
        val old = turnedSurface
        turnedSurface = null
        useSurface()
        old?.release()
        return true
    }
}
