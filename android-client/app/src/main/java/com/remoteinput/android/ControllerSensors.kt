package com.remoteinput.android

import android.content.Context
import android.hardware.Sensor
import android.hardware.SensorEvent
import android.hardware.SensorEventListener
import android.hardware.SensorManager
import android.hardware.input.InputManager
import android.view.InputDevice
import android.view.KeyEvent
import android.view.MotionEvent

/** Main-thread input for the paired, bundled controller page only. */
internal class ControllerSensors(
    context: Context,
    private val rotation: () -> Int,
    private val send: (String) -> Unit
) : InputManager.InputDeviceListener, SensorEventListener {
    private val devices = context.getSystemService(InputManager::class.java)
    private val sensors = context.getSystemService(SensorManager::class.java)
    private var wanted = 0
    private var foreground = false
    private var padActive = false
    private var gyroActive = false
    private var lastSample = 0L
    private var padId: Int? = null
    private var pad = PadState()

    fun request(mask: Int, gesture: Boolean) {
        // Only a deliberate tap can add a new input source. Automatic cleanup
        // on disconnect or sensor failure may always remove one.
        wanted = if (gesture) mask else wanted and mask
        update()
    }

    fun focus(active: Boolean) {
        foreground = active
        update()
    }

    private fun update() {
        val enablePad = foreground && (wanted and 1) != 0
        if (padActive != enablePad) {
            padActive = enablePad
            if (enablePad) devices.registerInputDeviceListener(this, null)
            else {
                devices.unregisterInputDeviceListener(this)
                disconnect()
            }
        }
        val enableGyro = foreground && (wanted and 2) != 0
        if (gyroActive == enableGyro) return
        lastSample = 0L
        if (!enableGyro) {
            sensors.unregisterListener(this)
            gyroActive = false
            return
        }
        val sensor = sensors.getDefaultSensor(Sensor.TYPE_GYROSCOPE)
        gyroActive = sensor != null && sensors.registerListener(this, sensor, 10000)
        if (!gyroActive) {
            wanted = wanted and 1
            send("window.astraGyro?.unavailable()")
        }
    }

    private fun disconnect() {
        padId = null
        pad = PadState()
        send("window.astraPad?.receive(null,null,null)")
    }

    override fun onInputDeviceAdded(id: Int) = Unit
    override fun onInputDeviceRemoved(id: Int) { if (padId == id) disconnect() }
    override fun onInputDeviceChanged(id: Int) { if (padId == id) disconnect() }

    private fun claim(device: InputDevice): Boolean {
        if (device.isVirtual || !(device.supportsSource(InputDevice.SOURCE_GAMEPAD) ||
                device.supportsSource(InputDevice.SOURCE_JOYSTICK))) return false
        if (padId == null) padId = device.id
        return padId == device.id
    }

    fun key(event: KeyEvent): Boolean {
        if (!padActive || event.action !in KeyEvent.ACTION_DOWN..KeyEvent.ACTION_UP) return false
        val index = when (event.keyCode) {
            KeyEvent.KEYCODE_BUTTON_A -> 0
            KeyEvent.KEYCODE_BUTTON_B -> 1
            KeyEvent.KEYCODE_BUTTON_X -> 2
            KeyEvent.KEYCODE_BUTTON_Y -> 3
            KeyEvent.KEYCODE_BUTTON_L1 -> 4
            KeyEvent.KEYCODE_BUTTON_R1 -> 5
            KeyEvent.KEYCODE_BUTTON_L2 -> 6
            KeyEvent.KEYCODE_BUTTON_R2 -> 7
            KeyEvent.KEYCODE_BUTTON_SELECT -> 8
            KeyEvent.KEYCODE_BUTTON_START -> 9
            KeyEvent.KEYCODE_BUTTON_THUMBL -> 10
            KeyEvent.KEYCODE_BUTTON_THUMBR -> 11
            KeyEvent.KEYCODE_DPAD_UP -> 12
            KeyEvent.KEYCODE_DPAD_DOWN -> 13
            KeyEvent.KEYCODE_DPAD_LEFT -> 14
            KeyEvent.KEYCODE_DPAD_RIGHT -> 15
            else -> return false
        }
        val device = event.device ?: return false
        if (!claim(device)) return false
        if (event.repeatCount == 0 || event.action == KeyEvent.ACTION_UP) {
            pad.button(index, event.action == KeyEvent.ACTION_DOWN)
            send(pad.report(device.id))
        }
        return true
    }

    fun motion(event: MotionEvent): Boolean {
        if (!padActive || !event.isFromSource(InputDevice.SOURCE_JOYSTICK) ||
            event.actionMasked != MotionEvent.ACTION_MOVE) return false
        val device = event.device ?: return false
        if (!claim(device)) return false
        fun axis(code: Int, trigger: Boolean = false): Float? {
            val range = device.getMotionRange(code, event.source) ?: device.getMotionRange(code) ?: return null
            return PadState.normalize(event.getAxisValue(code), range.min, range.max, range.flat, trigger)
        }
        pad.axes[0] = axis(MotionEvent.AXIS_X) ?: 0f
        pad.axes[1] = axis(MotionEvent.AXIS_Y) ?: 0f
        pad.axes[2] = axis(MotionEvent.AXIS_Z) ?: axis(MotionEvent.AXIS_RX) ?: 0f
        pad.axes[3] = axis(MotionEvent.AXIS_RZ) ?: axis(MotionEvent.AXIS_RY) ?: 0f
        pad.updateHat(axis(MotionEvent.AXIS_HAT_X) ?: 0f, axis(MotionEvent.AXIS_HAT_Y) ?: 0f)
        pad.trigger(0, axis(MotionEvent.AXIS_LTRIGGER, true) ?: axis(MotionEvent.AXIS_BRAKE, true))
        pad.trigger(1, axis(MotionEvent.AXIS_RTRIGGER, true) ?: axis(MotionEvent.AXIS_GAS, true))
        send(pad.report(device.id))
        return true
    }

    override fun onSensorChanged(event: SensorEvent) {
        if (!gyroActive || event.sensor.type != Sensor.TYPE_GYROSCOPE ||
            event.timestamp - lastSample < 8_000_000L) return
        lastSample = event.timestamp
        val x = Math.toDegrees(event.values[0].toDouble())
        val y = Math.toDegrees(event.values[1].toDouble())
        if (x.isFinite() && y.isFinite()) {
            send("window.astraGyro?.receive(" + (event.timestamp / 1_000_000.0) + ",$x,$y," + rotation() + ")")
        }
    }

    override fun onAccuracyChanged(sensor: Sensor?, accuracy: Int) = Unit
}
