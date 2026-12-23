use std::{
    mem::size_of,
    time::{Duration, Instant},
};

#[cfg(windows)]
use remote_input_core::InputInjector;
use remote_input_core::{KeyCode, MouseButton, TextPayload};

#[cfg(windows)]
const DESKTOP_ALL_ACCESS: u32 = 0x000F_01FF;
#[cfg(windows)]
const UOI_NAME: i32 = 2;
const DESKTOP_CHECK_INTERVAL: Duration = Duration::from_millis(100);

const INPUT_MOUSE: u32 = 0;
const INPUT_KEYBOARD: u32 = 1;
const KEYEVENTF_EXTENDEDKEY: u32 = 0x0001;
const KEYEVENTF_KEYUP: u32 = 0x0002;
const KEYEVENTF_UNICODE: u32 = 0x0004;
const KEYEVENTF_SCANCODE: u32 = 0x0008;
const VK_PAUSE: u16 = 0x13;

const MOUSEEVENTF_MOVE: u32 = 0x0001;
const MOUSEEVENTF_LEFTDOWN: u32 = 0x0002;
const MOUSEEVENTF_LEFTUP: u32 = 0x0004;
const MOUSEEVENTF_RIGHTDOWN: u32 = 0x0008;
const MOUSEEVENTF_RIGHTUP: u32 = 0x0010;
const MOUSEEVENTF_MIDDLEDOWN: u32 = 0x0020;
const MOUSEEVENTF_MIDDLEUP: u32 = 0x0040;
const MOUSEEVENTF_XDOWN: u32 = 0x0080;
const MOUSEEVENTF_XUP: u32 = 0x0100;
const MOUSEEVENTF_WHEEL: u32 = 0x0800;
const MOUSEEVENTF_HWHEEL: u32 = 0x1000;
const MOUSEEVENTF_VIRTUALDESK: u32 = 0x4000;
const MOUSEEVENTF_ABSOLUTE: u32 = 0x8000;
const XBUTTON1: u32 = 1;
const XBUTTON2: u32 = 2;

// Win32 INPUT with the native C ABI. ULONG_PTR is pointer-sized, including on
// 64-bit Windows where LONG and DWORD remain 32-bit.
#[repr(C)]
#[derive(Clone, Copy)]
struct MouseInput {
    dx: i32,
    dy: i32,
    mouse_data: u32,
    flags: u32,
    time: u32,
    extra_info: usize,
}

#[repr(C)]
#[derive(Clone, Copy)]
struct KeyboardInput {
    vk: u16,
    scan: u16,
    flags: u32,
    time: u32,
    extra_info: usize,
}

#[repr(C)]
#[derive(Clone, Copy)]
struct HardwareInput {
    message: u32,
    param_low: u16,
    param_high: u16,
}

#[repr(C)]
union InputData {
    mouse: MouseInput,
    keyboard: KeyboardInput,
    hardware: HardwareInput,
}

#[repr(C)]
struct Input {
    kind: u32,
    data: InputData,
}

#[cfg(target_pointer_width = "32")]
const _: () = assert!(size_of::<Input>() == 28);
#[cfg(target_pointer_width = "64")]
const _: () = assert!(size_of::<Input>() == 40);

#[cfg(windows)]
#[link(name = "user32")]
extern "system" {
    #[link_name = "SendInput"]
    fn send_input(count: u32, inputs: *mut Input, input_size: i32) -> u32;
    #[link_name = "OpenInputDesktop"]
    fn open_input_desktop(flags: u32, inherit: i32, desired_access: u32) -> isize;
    #[link_name = "SetThreadDesktop"]
    fn set_thread_desktop(desktop: isize) -> i32;
    #[link_name = "CloseDesktop"]
    fn close_desktop(desktop: isize) -> i32;
    #[link_name = "GetUserObjectInformationW"]
    fn get_user_object_information_w(
        object: isize,
        index: i32,
        info: *mut u16,
        length: u32,
        length_needed: *mut u32,
    ) -> i32;
}

#[cfg(windows)]
#[link(name = "kernel32")]
extern "system" {
    #[link_name = "SetLastError"]
    fn set_last_error(code: u32);
}

/// Synthetic input could not be fully inserted into the Windows input stream.
#[derive(Debug)]
pub struct SendInputError {
    pub expected: u32,
    pub inserted: u32,
    pub os_error: Option<std::io::Error>,
}

impl std::fmt::Display for SendInputError {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        write!(
            f,
            "SendInput inserted {} of {} events",
            self.inserted, self.expected
        )?;
        if let Some(error) = &self.os_error {
            write!(f, ": {error}")?;
        }
        Ok(())
    }
}

impl std::error::Error for SendInputError {
    fn source(&self) -> Option<&(dyn std::error::Error + 'static)> {
        self.os_error.as_ref().map(|error| error as _)
    }
}

#[cfg(windows)]
/// An input injector for the Windows session running the host agent.
#[derive(Debug, Default)]
pub struct SendInputInjector {
    follow_desktop: bool,
    attached_desktop: String,
    attached_handle: isize,
    last_desktop_check: Option<Instant>,
}

#[cfg(windows)]
impl SendInputInjector {
    /// Constructs the adapter without sending input or changing system settings.
    pub const fn new() -> Self {
        Self::with_follow_desktop(false)
    }

    /// Constructs an adapter that follows active input desktop switches (such as
    /// between `Default` and `Winlogon` when running as SYSTEM with UIAccess).
    pub const fn new_following_desktop() -> Self {
        Self::with_follow_desktop(true)
    }

    /// Constructs an adapter with configurable active input desktop tracking.
    pub const fn with_follow_desktop(follow_desktop: bool) -> Self {
        Self {
            follow_desktop,
            attached_desktop: String::new(),
            attached_handle: 0,
            last_desktop_check: None,
        }
    }

    /// Synchronizes the current thread's desktop with the active input desktop
    /// when desktop following is enabled. Returns `true` if the thread attached
    /// or switched desktops.
    pub fn sync_input_desktop(&mut self, force: bool) -> bool {
        if !self.follow_desktop {
            return false;
        }
        let now = Instant::now();
        if is_desktop_check_throttled(self.last_desktop_check, now, force) {
            return false;
        }
        self.last_desktop_check = Some(now);

        // SAFETY: OpenInputDesktop takes plain Win32 flags and returns a desktop
        // handle or 0 on failure.
        let desktop = unsafe { open_input_desktop(0, 0, DESKTOP_ALL_ACCESS) };
        if desktop == 0 {
            return false;
        }

        let name = read_desktop_name(desktop).unwrap_or_default();
        if !should_attach_desktop(&self.attached_desktop, &name, force) {
            // SAFETY: `desktop` is a freshly opened handle not attached to any thread.
            unsafe {
                close_desktop(desktop);
            }
            return false;
        }

        // SAFETY: `desktop` is a valid HDESK handle with DESKTOP_ALL_ACCESS.
        let attached = unsafe { set_thread_desktop(desktop) } != 0;
        if !attached {
            // SAFETY: SetThreadDesktop failed, so `desktop` is not in use and must be closed.
            unsafe {
                close_desktop(desktop);
            }
            return false;
        }

        let previous = std::mem::replace(&mut self.attached_handle, desktop);
        if previous != 0 && previous != desktop {
            // SAFETY: The thread is now attached to `desktop`, so closing the
            // previous desktop handle releases our reference cleanly.
            unsafe {
                close_desktop(previous);
            }
        }
        self.attached_desktop = name;
        true
    }

    fn submit_inputs(&mut self, inputs: &mut [Input]) -> Result<(), SendInputError> {
        let follow = self.follow_desktop;
        submit_with_desktop_retry(
            inputs,
            follow,
            |force| self.sync_input_desktop(force),
            submit,
        )
    }
}

#[cfg(windows)]
impl Drop for SendInputInjector {
    fn drop(&mut self) {
        if self.attached_handle != 0 {
            // SAFETY: `attached_handle` was opened by this injector via OpenInputDesktop.
            unsafe {
                close_desktop(self.attached_handle);
            }
            self.attached_handle = 0;
        }
    }
}

#[cfg(windows)]
impl InputInjector for SendInputInjector {
    type Error = SendInputError;

    fn temporarily_blocked(&self, error: &SendInputError) -> bool {
        is_temporarily_blocked(error)
    }

    fn key(&mut self, code: KeyCode, down: bool) -> Result<(), Self::Error> {
        self.submit_inputs(&mut [key_event(code, down)])
    }

    fn text(&mut self, text: TextPayload) -> Result<(), Self::Error> {
        submit_text(text, |inputs| self.submit_inputs(inputs))
    }

    fn button(&mut self, button: MouseButton, down: bool) -> Result<(), Self::Error> {
        self.submit_inputs(&mut [button_event(button, down)])
    }

    fn move_relative(&mut self, dx: i32, dy: i32) -> Result<(), Self::Error> {
        if let Some(input) = relative_event(dx, dy) {
            self.submit_inputs(&mut [input])?;
        }
        Ok(())
    }

    fn position_absolute(&mut self, x: u16, y: u16) -> Result<(), Self::Error> {
        self.submit_inputs(&mut [absolute_event(x, y)])
    }

    fn position_button(
        &mut self,
        x: u16,
        y: u16,
        button: MouseButton,
        down: bool,
    ) -> Result<(), Self::Error> {
        // Keep the move and click adjacent in the Windows input stream. If
        // only the first event was inserted, the button state is unchanged.
        self.submit_inputs(&mut [absolute_event(x, y), button_event(button, down)])
    }

    fn wheel(&mut self, dx: i32, dy: i32) -> Result<(), Self::Error> {
        match wheel_events(dx, dy) {
            // Move both axes in one call while keeping distinct mouseData fields.
            [Some(h), Some(v)] => self.submit_inputs(&mut [h, v]),
            [Some(input), None] | [None, Some(input)] => self.submit_inputs(&mut [input]),
            [None, None] => Ok(()),
        }
    }
}

fn is_temporarily_blocked(error: &SendInputError) -> bool {
    // UIPI can reject SendInput with no extended error. A protected
    // desktop can also deny the operation during a desktop transition.
    error.inserted == 0
        && matches!(
            error
                .os_error
                .as_ref()
                .and_then(std::io::Error::raw_os_error),
            None | Some(5 | 1314)
        )
}

fn is_desktop_check_throttled(last_check: Option<Instant>, now: Instant, force: bool) -> bool {
    !force
        && last_check
            .is_some_and(|last| now.saturating_duration_since(last) < DESKTOP_CHECK_INTERVAL)
}

fn desktop_names_equal(a: &str, b: &str) -> bool {
    a.eq_ignore_ascii_case(b)
}

fn should_attach_desktop(attached: &str, active: &str, force: bool) -> bool {
    !desktop_names_equal(attached, active) || (force && attached.is_empty())
}

fn decode_utf16_name(buf: &[u16], byte_len: u32) -> String {
    let unit_len = (byte_len as usize / size_of::<u16>()).min(buf.len());
    let slice = &buf[..unit_len];
    let end = slice.iter().position(|&u| u == 0).unwrap_or(slice.len());
    String::from_utf16_lossy(&slice[..end])
}

fn submit_with_desktop_retry<S, F>(
    inputs: &mut [Input],
    follow_desktop: bool,
    mut sync_desktop: S,
    mut send: F,
) -> Result<(), SendInputError>
where
    S: FnMut(bool) -> bool,
    F: FnMut(&mut [Input]) -> Result<(), SendInputError>,
{
    if follow_desktop {
        sync_desktop(false);
    }
    match send(inputs) {
        Ok(()) => Ok(()),
        Err(err) if follow_desktop && is_temporarily_blocked(&err) => {
            if sync_desktop(true) {
                send(inputs)
            } else {
                Err(err)
            }
        }
        Err(err) => Err(err),
    }
}

#[cfg(windows)]
fn read_desktop_name(desktop: isize) -> Option<String> {
    let mut stack_buf = [0u16; 256];
    let mut needed_bytes = 0u32;
    let buf_bytes = (stack_buf.len() * size_of::<u16>()) as u32;
    // SAFETY: `desktop` is a valid HDESK handle, `stack_buf` is writable for
    // `buf_bytes` bytes, and `needed_bytes` is a valid out pointer.
    let ok = unsafe {
        get_user_object_information_w(
            desktop,
            UOI_NAME,
            stack_buf.as_mut_ptr(),
            buf_bytes,
            &mut needed_bytes,
        )
    };
    if ok != 0 {
        return Some(decode_utf16_name(&stack_buf, needed_bytes));
    }

    const MAX_DESKTOP_NAME_BYTES: u32 = 64 * 1024;
    if needed_bytes <= buf_bytes || needed_bytes > MAX_DESKTOP_NAME_BYTES {
        return None;
    }

    let unit_cap = (needed_bytes as usize + size_of::<u16>() - 1) / size_of::<u16>();
    let mut heap_buf = vec![0u16; unit_cap];
    let heap_bytes = (heap_buf.len() * size_of::<u16>()) as u32;
    let mut written_bytes = 0u32;
    // SAFETY: `heap_buf` is writable for `heap_bytes` bytes, and `written_bytes`
    // is a valid out pointer.
    let ok = unsafe {
        get_user_object_information_w(
            desktop,
            UOI_NAME,
            heap_buf.as_mut_ptr(),
            heap_bytes,
            &mut written_bytes,
        )
    };
    (ok != 0).then(|| decode_utf16_name(&heap_buf, written_bytes))
}

#[cfg(windows)]
fn submit(inputs: &mut [Input]) -> Result<(), SendInputError> {
    // The largest batch is two events per UTF-16 code unit in a text frame.
    let expected = inputs.len() as u32;
    // SAFETY: the structures are repr(C) Win32 INPUTs, with union fields
    // initialized according to kind. The array lives through the synchronous
    // call. Last-error storage is local to this thread.
    let inserted = unsafe {
        set_last_error(0);
        send_input(expected, inputs.as_mut_ptr(), size_of::<Input>() as i32)
    };
    if inserted == expected {
        return Ok(());
    }
    // UIPI and other restrictions may fail without a Windows error code.
    let error = std::io::Error::last_os_error();
    Err(SendInputError {
        expected,
        inserted,
        os_error: (error.raw_os_error() != Some(0)).then_some(error),
    })
}

fn submit_text(
    text: TextPayload,
    mut send: impl FnMut(&mut [Input]) -> Result<(), SendInputError>,
) -> Result<(), SendInputError> {
    let mut inputs: Vec<_> = text
        .as_str()
        .encode_utf16()
        .flat_map(|unit| [unicode_event(unit, true), unicode_event(unit, false)])
        .collect();
    if let Err(error) = send(&mut inputs) {
        // SendInput inserts events serially. An odd partial count means one
        // code unit was pressed but its release was not inserted.
        if error.inserted % 2 == 1 {
            if let Some(unit) = text
                .as_str()
                .encode_utf16()
                .nth(error.inserted as usize / 2)
            {
                let _ = send(&mut [unicode_event(unit, false)]);
            }
        }
        return Err(error);
    }
    Ok(())
}

fn unicode_event(unit: u16, down: bool) -> Input {
    let release = if down { 0 } else { KEYEVENTF_KEYUP };
    // KEYEVENTF_UNICODE requires wVk=0 and uses one UTF-16 code unit in wScan.
    keyboard_event(0, unit, KEYEVENTF_UNICODE | release)
}

fn key_event(code: KeyCode, down: bool) -> Input {
    let release = if down { 0 } else { KEYEVENTF_KEYUP };
    let (vk, scan, flags) = match scan_code(code) {
        Some(scan) => (
            0,
            scan & 0xFF,
            KEYEVENTF_SCANCODE
                | release
                | if scan & 0xFF00 == 0xE000 {
                    KEYEVENTF_EXTENDEDKEY
                } else {
                    0
                },
        ),
        // Pause's E1 sequence cannot be described by KEYEVENTF_EXTENDEDKEY
        // (which only indicates E0). Request the logical key instead.
        None => (VK_PAUSE, 0, release),
    };
    keyboard_event(vk, scan, flags)
}

fn keyboard_event(vk: u16, scan: u16, flags: u32) -> Input {
    Input {
        kind: INPUT_KEYBOARD,
        data: InputData {
            keyboard: KeyboardInput {
                vk,
                scan,
                flags,
                time: 0,
                extra_info: 0,
            },
        },
    }
}

fn mouse_event(flags: u32, dx: i32, dy: i32, mouse_data: u32) -> Input {
    Input {
        kind: INPUT_MOUSE,
        data: InputData {
            mouse: MouseInput {
                dx,
                dy,
                mouse_data,
                flags,
                time: 0,
                extra_info: 0,
            },
        },
    }
}

fn button_event(button: MouseButton, down: bool) -> Input {
    let (press, release, data) = match button {
        MouseButton::Left => (MOUSEEVENTF_LEFTDOWN, MOUSEEVENTF_LEFTUP, 0),
        MouseButton::Middle => (MOUSEEVENTF_MIDDLEDOWN, MOUSEEVENTF_MIDDLEUP, 0),
        MouseButton::Right => (MOUSEEVENTF_RIGHTDOWN, MOUSEEVENTF_RIGHTUP, 0),
        MouseButton::Back => (MOUSEEVENTF_XDOWN, MOUSEEVENTF_XUP, XBUTTON1),
        MouseButton::Forward => (MOUSEEVENTF_XDOWN, MOUSEEVENTF_XUP, XBUTTON2),
    };
    mouse_event(if down { press } else { release }, 0, 0, data)
}

fn relative_event(dx: i32, dy: i32) -> Option<Input> {
    // Without ABSOLUTE, dx/dy are deltas. Leave Windows' WM_MOUSEMOVE
    // coalescing enabled so high-rate motion does not flood the target queue.
    (dx != 0 || dy != 0).then(|| mouse_event(MOUSEEVENTF_MOVE, dx, dy, 0))
}

fn absolute_event(x: u16, y: u16) -> Input {
    mouse_event(
        MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK,
        i32::from(x),
        i32::from(y),
        0,
    )
}

fn wheel_events(dx: i32, dy: i32) -> [Option<Input>; 2] {
    [
        (dx != 0).then(|| mouse_event(MOUSEEVENTF_HWHEEL, 0, 0, dx as u32)),
        (dy != 0).then(|| mouse_event(MOUSEEVENTF_WHEEL, 0, 0, dy as u32)),
    ]
}

fn scan_code(code: KeyCode) -> Option<u16> {
    use KeyCode::*;
    // Windows Scan 1 make codes (low byte plus E0 prefix where needed):
    // https://learn.microsoft.com/windows/win32/inputdev/about-keyboard-input
    Some(match code {
        KeyA => 0x1E,
        KeyB => 0x30,
        KeyC => 0x2E,
        KeyD => 0x20,
        KeyE => 0x12,
        KeyF => 0x21,
        KeyG => 0x22,
        KeyH => 0x23,
        KeyI => 0x17,
        KeyJ => 0x24,
        KeyK => 0x25,
        KeyL => 0x26,
        KeyM => 0x32,
        KeyN => 0x31,
        KeyO => 0x18,
        KeyP => 0x19,
        KeyQ => 0x10,
        KeyR => 0x13,
        KeyS => 0x1F,
        KeyT => 0x14,
        KeyU => 0x16,
        KeyV => 0x2F,
        KeyW => 0x11,
        KeyX => 0x2D,
        KeyY => 0x15,
        KeyZ => 0x2C,
        Digit0 => 0x0B,
        Digit1 => 0x02,
        Digit2 => 0x03,
        Digit3 => 0x04,
        Digit4 => 0x05,
        Digit5 => 0x06,
        Digit6 => 0x07,
        Digit7 => 0x08,
        Digit8 => 0x09,
        Digit9 => 0x0A,
        F1 => 0x3B,
        F2 => 0x3C,
        F3 => 0x3D,
        F4 => 0x3E,
        F5 => 0x3F,
        F6 => 0x40,
        F7 => 0x41,
        F8 => 0x42,
        F9 => 0x43,
        F10 => 0x44,
        F11 => 0x57,
        F12 => 0x58,
        F13 => 0x64,
        F14 => 0x65,
        F15 => 0x66,
        F16 => 0x67,
        F17 => 0x68,
        F18 => 0x69,
        F19 => 0x6A,
        F20 => 0x6B,
        F21 => 0x6C,
        F22 => 0x6D,
        F23 => 0x6E,
        F24 => 0x76,
        Escape => 0x01,
        Backspace => 0x0E,
        Tab => 0x0F,
        Enter => 0x1C,
        Space => 0x39,
        CapsLock => 0x3A,
        ShiftLeft => 0x2A,
        ShiftRight => 0x36,
        ControlLeft => 0x1D,
        ControlRight => 0xE01D,
        AltLeft => 0x38,
        AltRight => 0xE038,
        MetaLeft => 0xE05B,
        MetaRight => 0xE05C,
        ContextMenu => 0xE05D,
        Insert => 0xE052,
        Delete => 0xE053,
        Home => 0xE047,
        End => 0xE04F,
        PageUp => 0xE049,
        PageDown => 0xE051,
        ArrowLeft => 0xE04B,
        ArrowRight => 0xE04D,
        ArrowUp => 0xE048,
        ArrowDown => 0xE050,
        Backquote => 0x29,
        Minus => 0x0C,
        Equal => 0x0D,
        BracketLeft => 0x1A,
        BracketRight => 0x1B,
        Backslash => 0x2B,
        Semicolon => 0x27,
        Quote => 0x28,
        Comma => 0x33,
        Period => 0x34,
        Slash => 0x35,
        IntlBackslash => 0x56,
        IntlRo => 0x73,
        IntlYen => 0x7D,
        // 0x45 is the make code that SendInput maps to VK_NUMLOCK. The
        // E0 45 code some applications see from real keyboards is a legacy
        // message representation, not what we submit to SendInput.
        NumLock => 0x45,
        ScrollLock => 0x46,
        PrintScreen => 0xE037,
        Pause => return None,
        Numpad0 => 0x52,
        Numpad1 => 0x4F,
        Numpad2 => 0x50,
        Numpad3 => 0x51,
        Numpad4 => 0x4B,
        Numpad5 => 0x4C,
        Numpad6 => 0x4D,
        Numpad7 => 0x47,
        Numpad8 => 0x48,
        Numpad9 => 0x49,
        NumpadAdd => 0x4E,
        NumpadSubtract => 0x4A,
        NumpadMultiply => 0x37,
        NumpadDivide => 0xE035,
        NumpadDecimal => 0x53,
        NumpadEnter => 0xE01C,
        NumpadEqual => 0x59,
        NumpadComma => 0x7E,
    })
}

#[cfg(test)]
mod tests {
    use super::*;

    fn keyboard(input: Input) -> KeyboardInput {
        assert_eq!(input.kind, INPUT_KEYBOARD);
        // SAFETY: these INPUTs are constructed by key_event using this field.
        unsafe { input.data.keyboard }
    }

    fn mouse(input: Input) -> MouseInput {
        assert_eq!(input.kind, INPUT_MOUSE);
        // SAFETY: these INPUTs are constructed by mouse_event using this field.
        unsafe { input.data.mouse }
    }

    fn keyboard_fields(inputs: &[Input]) -> Vec<(u16, u16, u32)> {
        inputs
            .iter()
            .map(|input| {
                assert_eq!(input.kind, INPUT_KEYBOARD);
                // SAFETY: submit_text only builds keyboard input.
                let key = unsafe { input.data.keyboard };
                (key.vk, key.scan, key.flags)
            })
            .collect()
    }

    #[test]
    fn committed_text_batches_unicode_down_and_up_for_each_utf16_unit() {
        let mut calls = Vec::new();
        submit_text(TextPayload::new("中🙂").unwrap(), |inputs| {
            calls.push(keyboard_fields(inputs));
            Ok(())
        })
        .unwrap();
        assert_eq!(
            calls,
            [vec![
                (0, 0x4E2D, 0x04),
                (0, 0x4E2D, 0x06),
                (0, 0xD83D, 0x04),
                (0, 0xD83D, 0x06),
                (0, 0xDE42, 0x04),
                (0, 0xDE42, 0x06),
            ]]
        );
    }

    #[test]
    fn partial_unicode_injection_releases_the_last_down_and_reports_failure() {
        let mut calls = Vec::new();
        let error = submit_text(TextPayload::new("中🙂").unwrap(), |inputs| {
            calls.push(keyboard_fields(inputs));
            if calls.len() == 1 {
                return Err(SendInputError {
                    expected: 6,
                    inserted: 3,
                    os_error: None,
                });
            }
            Ok(())
        })
        .unwrap_err();
        assert_eq!((error.expected, error.inserted), (6, 3));
        assert_eq!(calls.len(), 2);
        assert_eq!(calls[1], [(0, 0xD83D, 0x06)]);
    }

    #[test]
    fn modifiers_and_keypad_preserve_physical_location() {
        let plain = keyboard(key_event(KeyCode::Enter, true));
        let numpad = keyboard(key_event(KeyCode::NumpadEnter, false));
        let left_ctrl = keyboard(key_event(KeyCode::ControlLeft, true));
        let right_ctrl = keyboard(key_event(KeyCode::ControlRight, true));
        let right_shift = keyboard(key_event(KeyCode::ShiftRight, false));

        assert_eq!((plain.scan, plain.flags), (0x1C, 0x08));
        assert_eq!((numpad.scan, numpad.flags), (0x1C, 0x0B));
        assert_eq!((left_ctrl.scan, left_ctrl.flags), (0x1D, 0x08));
        assert_eq!((right_ctrl.scan, right_ctrl.flags), (0x1D, 0x09));
        assert_eq!((right_shift.scan, right_shift.flags), (0x36, 0x0A));
    }

    #[test]
    fn special_keys_do_not_collide_with_keypad() {
        let print = keyboard(key_event(KeyCode::PrintScreen, true));
        let multiply = keyboard(key_event(KeyCode::NumpadMultiply, true));
        let pause = keyboard(key_event(KeyCode::Pause, false));
        assert_eq!((print.scan, print.flags), (0x37, 0x09));
        assert_eq!((multiply.scan, multiply.flags), (0x37, 0x08));
        assert_eq!((pause.vk, pause.scan, pause.flags), (0x13, 0, 0x02));
    }

    #[test]
    fn motion_preserves_signed_relative_deltas() {
        let relative = mouse(relative_event(12, -4).unwrap());
        assert_eq!((relative.dx, relative.dy, relative.flags), (12, -4, 1));
        assert!(relative_event(0, 0).is_none());
    }

    #[test]
    fn absolute_position_uses_the_full_virtual_desktop_range() {
        let absolute = mouse(absolute_event(0, u16::MAX));
        assert_eq!((absolute.dx, absolute.dy), (0, 65535));
        assert_eq!(absolute.flags, 0xC001);
    }

    #[test]
    fn wheel_and_extra_buttons_use_their_own_data() {
        let [horizontal, vertical] = wheel_events(-120, 240);
        let horizontal = mouse(horizontal.unwrap());
        let vertical = mouse(vertical.unwrap());
        assert_eq!(
            (horizontal.flags, horizontal.mouse_data as i32),
            (0x1000, -120)
        );
        assert_eq!((vertical.flags, vertical.mouse_data as i32), (0x0800, 240));
        let back = mouse(button_event(MouseButton::Back, true));
        let forward = mouse(button_event(MouseButton::Forward, false));
        assert_eq!((back.flags, back.mouse_data), (0x0080, 1));
        assert_eq!((forward.flags, forward.mouse_data), (0x0100, 2));
    }

    #[test]
    fn utf16_desktop_name_decoding_handles_nul_termination_and_edge_cases() {
        let winlogon: Vec<u16> = "Winlogon\0garbage".encode_utf16().collect();
        assert_eq!(decode_utf16_name(&winlogon, 18), "Winlogon");

        let default_exact: Vec<u16> = "Default".encode_utf16().collect();
        assert_eq!(
            decode_utf16_name(&default_exact, (default_exact.len() * 2) as u32),
            "Default"
        );

        let unicode: Vec<u16> = "桌面\0".encode_utf16().collect();
        assert_eq!(
            decode_utf16_name(&unicode, (unicode.len() * 2) as u32),
            "桌面"
        );

        // Oversized byte length clamps to buffer length; odd byte length truncates cleanly.
        assert_eq!(decode_utf16_name(&default_exact, 999), "Default");
        assert_eq!(decode_utf16_name(&default_exact, 3), "D");
        assert_eq!(decode_utf16_name(&[], 0), "");

        // Unpaired surrogate decodes lossily without panicking.
        assert_eq!(decode_utf16_name(&[0xD800, 0], 4), "\u{FFFD}");
    }

    #[test]
    fn desktop_name_comparison_and_attach_policy_are_case_insensitive() {
        assert!(desktop_names_equal("Default", "default"));
        assert!(desktop_names_equal("Winlogon", "WINLOGON"));
        assert!(!desktop_names_equal("Default", "Winlogon"));

        // First attach always triggers when active desktop has a name.
        assert!(should_attach_desktop("", "Default", false));
        // Same desktop (case-insensitive) skips redundant SetThreadDesktop.
        assert!(!should_attach_desktop("Default", "default", false));
        assert!(!should_attach_desktop("Default", "DEFAULT", true));
        // Switch between desktops attaches regardless of force.
        assert!(should_attach_desktop("Default", "Winlogon", false));
        assert!(should_attach_desktop("Winlogon", "default", false));
        // Forced resync attaches even if attached_desktop is still empty and name query returned "".
        assert!(!should_attach_desktop("", "", false));
        assert!(should_attach_desktop("", "", true));
    }

    #[test]
    fn desktop_check_throttle_respects_interval_and_force() {
        let base = Instant::now();
        assert!(!is_desktop_check_throttled(None, base, false));
        assert!(is_desktop_check_throttled(
            Some(base),
            base + Duration::from_millis(99),
            false
        ));
        assert!(!is_desktop_check_throttled(
            Some(base),
            base + Duration::from_millis(100),
            false
        ));
        assert!(!is_desktop_check_throttled(
            Some(base),
            base + Duration::from_millis(10),
            true
        ));
    }

    #[test]
    fn submit_with_desktop_retry_follows_and_retries_once_on_blocked() {
        let mut inputs = [key_event(KeyCode::KeyA, true)];

        // Disabled follow_desktop never syncs or retries.
        let mut syncs = Vec::new();
        let mut sends = 0;
        let err = submit_with_desktop_retry(
            &mut inputs,
            false,
            |force| {
                syncs.push(force);
                true
            },
            |_| {
                sends += 1;
                Err(SendInputError {
                    expected: 1,
                    inserted: 0,
                    os_error: None,
                })
            },
        )
        .unwrap_err();
        assert_eq!((err.expected, err.inserted), (1, 0));
        assert!(syncs.is_empty());
        assert_eq!(sends, 1);

        // Enabled follow_desktop syncs before submit, force-syncs on blocked error, and retries once.
        let mut syncs = Vec::new();
        let mut sends = 0;
        submit_with_desktop_retry(
            &mut inputs,
            true,
            |force| {
                syncs.push(force);
                force
            },
            |_| {
                sends += 1;
                if sends == 1 {
                    Err(SendInputError {
                        expected: 1,
                        inserted: 0,
                        os_error: Some(std::io::Error::from_raw_os_error(5)),
                    })
                } else {
                    Ok(())
                }
            },
        )
        .unwrap();
        assert_eq!(syncs, [false, true]);
        assert_eq!(sends, 2);

        // If forced sync did not switch desktops, do not retry.
        let mut syncs = Vec::new();
        let mut sends = 0;
        let _ = submit_with_desktop_retry(
            &mut inputs,
            true,
            |force| {
                syncs.push(force);
                false
            },
            |_| {
                sends += 1;
                Err(SendInputError {
                    expected: 1,
                    inserted: 0,
                    os_error: None,
                })
            },
        )
        .unwrap_err();
        assert_eq!(syncs, [false, true]);
        assert_eq!(sends, 1);

        // Partial insertion is never treated as temporarily_blocked and must not retry.
        let mut syncs = Vec::new();
        let mut sends = 0;
        let _ = submit_with_desktop_retry(
            &mut inputs,
            true,
            |force| {
                syncs.push(force);
                true
            },
            |_| {
                sends += 1;
                Err(SendInputError {
                    expected: 2,
                    inserted: 1,
                    os_error: Some(std::io::Error::from_raw_os_error(5)),
                })
            },
        )
        .unwrap_err();
        assert_eq!(syncs, [false]);
        assert_eq!(sends, 1);
    }

    #[cfg(windows)]
    #[test]
    fn injector_constructors_set_follow_desktop_and_disabled_sync_is_noop() {
        let mut default_injector = SendInputInjector::new();
        assert!(!default_injector.follow_desktop);
        assert!(default_injector.attached_desktop.is_empty());
        assert_eq!(default_injector.attached_handle, 0);
        assert!(default_injector.last_desktop_check.is_none());
        assert!(!default_injector.sync_input_desktop(false));
        assert!(!default_injector.sync_input_desktop(true));
        assert!(default_injector.last_desktop_check.is_none());

        let derived_default = SendInputInjector::default();
        assert!(!derived_default.follow_desktop);

        let following = SendInputInjector::new_following_desktop();
        assert!(following.follow_desktop);
        assert!(following.attached_desktop.is_empty());
        assert_eq!(following.attached_handle, 0);
        assert!(following.last_desktop_check.is_none());
    }
}
