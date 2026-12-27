package com.remoteinput.android

import kotlin.math.abs

/** Standard Gamepad order shared by Android and the browser. */
internal class PadState {
    val axes = FloatArray(4)
    private val keys = BooleanArray(16)
    private var hatX = 0f
    private var hatY = 0f
    private val analog = arrayOfNulls<Float>(2)

    fun button(index: Int, down: Boolean) { keys[index] = down }

    fun updateHat(x: Float, y: Float) {
        hatX = x
        hatY = y
    }

    // A controller can generate both digital L2/R2 events and analog axes.
    // Prefer the latter even when the digital threshold has already fired.
    fun trigger(index: Int, value: Float?) { analog[index] = value }

    fun value(index: Int): Float {
        if (index in 6..7) analog[index - 6]?.let { return it }
        val hat = when (index) {
            12 -> hatY < -0.5f
            13 -> hatY > 0.5f
            14 -> hatX < -0.5f
            15 -> hatX > 0.5f
            else -> false
        }
        return if (keys[index] || hat) 1f else 0f
    }

    fun report(id: Int): String {
        val sticks = axes.joinToString(",")
        val buttons = keys.indices.joinToString(",") { value(it).toString() }
        return "window.astraPad?.receive($id,[$sticks],[$buttons])"
    }

    companion object {
        fun normalize(raw: Float, min: Float, max: Float, flat: Float, trigger: Boolean): Float {
            if (!raw.isFinite() || !min.isFinite() || !max.isFinite() || max <= min) return 0f
            if (trigger) {
                if (raw <= min + flat) return 0f
                return ((raw - min) / (max - min)).coerceIn(0f, 1f)
            }
            val center = (max + min) / 2
            if (abs(raw - center) <= flat) return 0f
            return ((raw - center) / ((max - min) / 2)).coerceIn(-1f, 1f)
        }
    }
}
