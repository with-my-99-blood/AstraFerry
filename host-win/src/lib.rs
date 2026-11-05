//! Windows input adapter for an interactive desktop session.
//!
//! `SendInput` submits synthetic input to Windows. It does not emulate a
//! physical HID device, bypass integrity restrictions, or capture the cursor.
//! Games that require input from a physical device may ignore these events.
//! Pause requests `VK_PAUSE` because the physical E1 sequence cannot be
//! expressed with the `KEYEVENTF_EXTENDEDKEY` flag. Applications observing
//! hardware scan codes may also distinguish synthetic NumLock from physical
//! NumLock. Text produced by physical key codes follows the host layout.

#![deny(unsafe_op_in_unsafe_fn)]

#[cfg(any(windows, test))]
mod native;

#[cfg(windows)]
pub use native::{SendInputError, SendInputInjector};
