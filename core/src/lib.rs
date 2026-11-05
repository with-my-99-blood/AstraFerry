#![forbid(unsafe_code)]
//! Platform-neutral input protocol and state for a single controller session.

mod protocol;
mod session;

pub use protocol::*;
pub use session::{InputInjector, InputSession, Outcome, SessionError};
