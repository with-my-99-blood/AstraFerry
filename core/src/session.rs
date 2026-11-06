use crate::{KeyCode, Lane, MouseButton, Packet, ProtocolError, TextPayload};
use std::fmt;

/// Backend for one interactive desktop. An error from a key or button operation
/// must mean the requested transition was not injected, so it can be retried.
pub trait InputInjector {
    type Error;

    /// True only when the OS refused the whole operation and input may resume
    /// after a fresh Reset. Any partially applied operation is a fatal error.
    fn temporarily_blocked(&self, _error: &Self::Error) -> bool {
        false
    }

    fn key(&mut self, code: KeyCode, down: bool) -> Result<(), Self::Error>;
    /// Inject committed text without changing any tracked physical key state.
    fn text(&mut self, text: TextPayload) -> Result<(), Self::Error>;
    fn button(&mut self, button: MouseButton, down: bool) -> Result<(), Self::Error>;
    fn move_relative(&mut self, dx: i32, dy: i32) -> Result<(), Self::Error>;
    fn position_absolute(&mut self, x: u16, y: u16) -> Result<(), Self::Error>;
    fn position_button(
        &mut self,
        x: u16,
        y: u16,
        button: MouseButton,
        down: bool,
    ) -> Result<(), Self::Error> {
        self.position_absolute(x, y)?;
        self.button(button, down)
    }
    fn wheel(&mut self, dx: i32, dy: i32) -> Result<(), Self::Error>;
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Outcome {
    Applied,
    Ignored,
}

#[derive(Debug, PartialEq, Eq)]
pub enum SessionError<E> {
    Protocol(ProtocolError),
    WrongLane { expected: Lane, actual: Lane },
    AwaitingReset,
    Closed,
    InputBlocked(E),
    Injection(E),
}

impl<E: fmt::Display> fmt::Display for SessionError<E> {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            Self::Protocol(e) => write!(f, "{e}"),
            Self::WrongLane { expected, actual } => {
                write!(f, "expected {expected:?} lane, got {actual:?}")
            }
            Self::AwaitingReset => f.write_str("initial reset required"),
            Self::Closed => f.write_str("input session is closed"),
            Self::InputBlocked(e) => write!(f, "input temporarily blocked: {e}"),
            Self::Injection(e) => write!(f, "input injection failed: {e}"),
        }
    }
}

impl<E: std::error::Error + 'static> std::error::Error for SessionError<E> {
    fn source(&self) -> Option<&(dyn std::error::Error + 'static)> {
        match self {
            Self::Protocol(e) => Some(e),
            Self::InputBlocked(e) | Self::Injection(e) => Some(e),
            _ => None,
        }
    }
}

#[derive(Clone, Copy, PartialEq, Eq)]
enum Held {
    Key(KeyCode),
    Button(MouseButton),
}

impl Held {
    fn inject<I: InputInjector>(self, injector: &mut I, down: bool) -> Result<(), I::Error> {
        match self {
            Self::Key(code) => injector.key(code, down),
            Self::Button(button) => injector.button(button, down),
        }
    }
}

#[derive(Clone, Copy)]
struct MotionWindow {
    highest: u32,
    seen: u64,
}

impl MotionWindow {
    fn accept(window: Option<Self>, seq: u32) -> Option<Self> {
        let Some(window) = window else {
            return Some(Self {
                highest: seq,
                seen: 1,
            });
        };
        if seq > window.highest {
            return Some(Self {
                highest: seq,
                seen: window.seen.checked_shl(seq - window.highest).unwrap_or(0) | 1,
            });
        }
        let bit = 1_u64.checked_shl(window.highest - seq)?;
        if window.seen & bit != 0 {
            return None;
        }
        Some(Self {
            seen: window.seen | bit,
            ..window
        })
    }
}

/// Feed both lanes through one owner, preserving order on the control lane.
/// Create only after authorization, and keep at most one owner per desktop.
pub struct InputSession<I: InputInjector> {
    injector: I,
    held: Vec<Held>,
    epoch: u32,
    motion: Option<MotionWindow>,
    // A position supersedes older movement, including relative deltas.
    motion_floor: Option<u32>,
    needs_reset: bool,
    closed: bool,
}

impl<I: InputInjector> InputSession<I> {
    pub fn new(injector: I) -> Self {
        Self {
            injector,
            held: Vec::new(),
            epoch: 0,
            motion: None,
            motion_floor: None,
            needs_reset: false,
            closed: false,
        }
    }

    pub fn injector(&self) -> &I {
        &self.injector
    }

    pub fn receive(&mut self, lane: Lane, bytes: &[u8]) -> Result<Outcome, SessionError<I::Error>> {
        if self.closed {
            return Err(SessionError::Closed);
        }
        self.handle(lane, Packet::decode(bytes).map_err(SessionError::Protocol)?)
    }

    pub fn handle(
        &mut self,
        lane: Lane,
        packet: Packet,
    ) -> Result<Outcome, SessionError<I::Error>> {
        if self.closed {
            return Err(SessionError::Closed);
        }
        let expected = packet.lane();
        if lane != expected {
            return Err(SessionError::WrongLane {
                expected,
                actual: lane,
            });
        }
        packet.validate().map_err(SessionError::Protocol)?;
        if self.needs_reset && !matches!(packet, Packet::Reset { epoch } if epoch > self.epoch) {
            return Ok(Outcome::Ignored);
        }
        match packet {
            Packet::Reset { epoch } => {
                if epoch <= self.epoch {
                    return Ok(Outcome::Ignored);
                }
                if let Err(error) = self.release_held() {
                    if self.injector.temporarily_blocked(&error) {
                        self.needs_reset = true;
                        return Err(SessionError::InputBlocked(error));
                    }
                    self.closed = true;
                    return Err(SessionError::Injection(error));
                }
                self.epoch = epoch;
                self.motion = None;
                self.motion_floor = None;
                self.needs_reset = false;
                Ok(Outcome::Applied)
            }
            Packet::Move { epoch, seq, dx, dy } => {
                if self.epoch == 0
                    || epoch != self.epoch
                    || self.motion_floor.is_some_and(|floor| seq <= floor)
                {
                    return Ok(Outcome::Ignored);
                }
                let Some(window) = MotionWindow::accept(self.motion, seq) else {
                    return Ok(Outcome::Ignored);
                };
                if dx != 0 || dy != 0 {
                    let result = self.injector.move_relative(dx, dy);
                    self.check_injection(result)?;
                }
                self.motion = Some(window);
                Ok(Outcome::Applied)
            }
            Packet::Position { epoch, seq, x, y } => {
                if self.epoch == 0
                    || epoch != self.epoch
                    || self.motion_floor.is_some_and(|floor| seq <= floor)
                    || self.motion.is_some_and(|window| seq <= window.highest)
                {
                    return Ok(Outcome::Ignored);
                }
                let result = self.injector.position_absolute(x, y);
                self.check_injection(result)?;
                self.motion_floor = Some(seq);
                Ok(Outcome::Applied)
            }
            _ if self.epoch == 0 => Err(SessionError::AwaitingReset),
            Packet::Key { code, down } => {
                self.transition(Held::Key(code), down, |injector| injector.key(code, down))
            }
            Packet::Text { text } => {
                let result = self.injector.text(text);
                self.check_injection(result)?;
                Ok(Outcome::Applied)
            }
            Packet::Button { button, down } => {
                self.transition(Held::Button(button), down, |injector| {
                    injector.button(button, down)
                })
            }
            Packet::PointerButton {
                epoch,
                seq,
                x,
                y,
                button,
                down,
            } => {
                if epoch != self.epoch {
                    return Ok(Outcome::Ignored);
                }
                // Control ordering defines the button state. A newer position may
                // arrive first, but the transition still belongs at its anchor.
                let outcome = self.transition(Held::Button(button), down, |injector| {
                    injector.position_button(x, y, button, down)
                })?;
                if outcome == Outcome::Applied {
                    self.motion_floor = Some(self.motion_floor.map_or(seq, |floor| floor.max(seq)));
                }
                Ok(outcome)
            }
            Packet::Wheel { dx, dy } => {
                if dx == 0 && dy == 0 {
                    return Ok(Outcome::Ignored);
                }
                let result = self.injector.wheel(dx, dy);
                self.check_injection(result)?;
                Ok(Outcome::Applied)
            }
        }
    }

    /// Stop accepting input and try to release all held keys and buttons.
    /// Call again on error; successfully released inputs won't be retried.
    pub fn disconnect(&mut self) -> Result<(), I::Error> {
        self.closed = true;
        self.release_held()
    }

    fn transition(
        &mut self,
        held: Held,
        down: bool,
        inject: impl FnOnce(&mut I) -> Result<(), I::Error>,
    ) -> Result<Outcome, SessionError<I::Error>> {
        let index = self.held.iter().position(|item| *item == held);
        if index.is_some() == down {
            return Ok(Outcome::Ignored);
        }
        let result = inject(&mut self.injector);
        self.check_injection(result)?;
        if let Some(index) = index {
            self.held.remove(index);
        } else {
            self.held.push(held);
        }
        Ok(Outcome::Applied)
    }

    fn check_injection(
        &mut self,
        result: Result<(), I::Error>,
    ) -> Result<(), SessionError<I::Error>> {
        result.map_err(|error| {
            if self.injector.temporarily_blocked(&error) {
                self.needs_reset = true;
                return SessionError::InputBlocked(error);
            }
            // Keep any failed releases for an explicit retry by the owner.
            let _ = self.disconnect();
            SessionError::Injection(error)
        })
    }

    fn release_held(&mut self) -> Result<(), I::Error> {
        let mut first_error = None;
        for index in (0..self.held.len()).rev() {
            match self.held[index].inject(&mut self.injector, false) {
                Ok(()) => {
                    self.held.remove(index);
                }
                Err(e) if first_error.is_none() => first_error = Some(e),
                Err(_) => {}
            }
        }
        first_error.map_or(Ok(()), Err)
    }
}

impl<I: InputInjector> Drop for InputSession<I> {
    fn drop(&mut self) {
        let _ = self.disconnect();
    }
}
