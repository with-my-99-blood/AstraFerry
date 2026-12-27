package com.remoteinput.android

import org.junit.Assert.*
import org.junit.Test

class PadStateTest {
    @Test fun normalizeBothTriggerRanges() {
        assertEquals(.25f, PadState.normalize(-.5f, -1f, 1f, 0f, true))
        assertEquals(.75f, PadState.normalize(.75f, 0f, 1f, 0f, true))
        assertEquals(0f, PadState.normalize(.01f, 0f, 1f, .02f, true))
    }

    @Test fun normalizeStickAndClampFaultySamples() {
        assertEquals(-1f, PadState.normalize(-5f, -1f, 1f, .02f, false))
        assertEquals(0f, PadState.normalize(127f, 0f, 255f, 2f, false))
        assertEquals(0f, PadState.normalize(Float.NaN, -1f, 1f, 0f, false))
        assertEquals(0f, PadState.normalize(0f, 1f, 1f, 0f, true))
    }

    @Test fun digitalFallbackDoesNotOverrideAnalog() {
        val p = PadState()
        p.button(6, true)
        assertEquals(1f, p.value(6))
        p.trigger(0, .3f)
        p.trigger(1, .82f)
        assertEquals(.3f, p.value(6))
        assertEquals(.82f, p.value(7))
        p.button(6, false)
        assertEquals(.3f, p.value(6))
    }

    @Test fun hatAndDpadCanOverlapAndRelease() {
        val p = PadState()
        p.updateHat(1f, -1f)
        p.button(12, true)
        assertEquals(1f, p.value(15))
        p.updateHat(0f, 0f)
        assertEquals(1f, p.value(12))
        assertEquals(0f, p.value(15))
        p.button(12, false)
        assertTrue((0..15).all { p.value(it) == 0f })
        assertTrue(p.report(4).startsWith("window.astraPad?.receive(4,[0.0,0.0,0.0,0.0],["))
    }
}
