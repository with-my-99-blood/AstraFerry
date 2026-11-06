//! Version 1 of the transport-independent remote input wire protocol.

use std::{error::Error, fmt, str};

pub const PROTOCOL_VERSION: u8 = 1;
pub const MAX_PACKET_LEN: usize = 18;
pub const MAX_TEXT_LEN: usize = MAX_PACKET_LEN - 2;
pub const MAX_DELTA: i32 = 32_767;

const MAX_KEY_CODE_LEN: usize = 14;
const RESET: u8 = 1;
const KEY: u8 = 2;
const BUTTON: u8 = 3;
const MOVE: u8 = 4;
const WHEEL: u8 = 5;
const POSITION: u8 = 6;
const POINTER_BUTTON: u8 = 7;
const TEXT: u8 = 8;

macro_rules! key_codes {
    ($($code:ident),+ $(,)?) => {
        /// A supported physical key, named after the corresponding DOM `KeyboardEvent.code`.
        #[derive(Clone, Copy, Debug, Eq, Hash, Ord, PartialEq, PartialOrd)]
        pub enum KeyCode {
            $($code),+
        }

        impl KeyCode {
            pub const ALL: &'static [Self] = &[$(Self::$code),+];

            pub fn from_dom_code(code: &str) -> Option<Self> {
                match code {
                    $(stringify!($code) => Some(Self::$code),)+
                    _ => None,
                }
            }

            pub const fn as_dom_code(self) -> &'static str {
                match self {
                    $(Self::$code => stringify!($code),)+
                }
            }
        }
    };
}

key_codes!(
    KeyA,
    KeyB,
    KeyC,
    KeyD,
    KeyE,
    KeyF,
    KeyG,
    KeyH,
    KeyI,
    KeyJ,
    KeyK,
    KeyL,
    KeyM,
    KeyN,
    KeyO,
    KeyP,
    KeyQ,
    KeyR,
    KeyS,
    KeyT,
    KeyU,
    KeyV,
    KeyW,
    KeyX,
    KeyY,
    KeyZ,
    Digit0,
    Digit1,
    Digit2,
    Digit3,
    Digit4,
    Digit5,
    Digit6,
    Digit7,
    Digit8,
    Digit9,
    F1,
    F2,
    F3,
    F4,
    F5,
    F6,
    F7,
    F8,
    F9,
    F10,
    F11,
    F12,
    F13,
    F14,
    F15,
    F16,
    F17,
    F18,
    F19,
    F20,
    F21,
    F22,
    F23,
    F24,
    Escape,
    Backspace,
    Tab,
    Enter,
    Space,
    CapsLock,
    ShiftLeft,
    ShiftRight,
    ControlLeft,
    ControlRight,
    AltLeft,
    AltRight,
    MetaLeft,
    MetaRight,
    ContextMenu,
    Insert,
    Delete,
    Home,
    End,
    PageUp,
    PageDown,
    ArrowLeft,
    ArrowRight,
    ArrowUp,
    ArrowDown,
    Backquote,
    Minus,
    Equal,
    BracketLeft,
    BracketRight,
    Backslash,
    Semicolon,
    Quote,
    Comma,
    Period,
    Slash,
    IntlBackslash,
    IntlRo,
    IntlYen,
    NumLock,
    ScrollLock,
    PrintScreen,
    Pause,
    Numpad0,
    Numpad1,
    Numpad2,
    Numpad3,
    Numpad4,
    Numpad5,
    Numpad6,
    Numpad7,
    Numpad8,
    Numpad9,
    NumpadAdd,
    NumpadSubtract,
    NumpadMultiply,
    NumpadDivide,
    NumpadDecimal,
    NumpadEnter,
    NumpadEqual,
    NumpadComma,
);

/// Button identities use the DOM `MouseEvent.button` numbering.
#[derive(Clone, Copy, Debug, Eq, Hash, Ord, PartialEq, PartialOrd)]
#[repr(u8)]
pub enum MouseButton {
    Left = 0,
    Middle = 1,
    Right = 2,
    Back = 3,
    Forward = 4,
}

impl MouseButton {
    pub const fn from_dom_button(id: u8) -> Option<Self> {
        match id {
            0 => Some(Self::Left),
            1 => Some(Self::Middle),
            2 => Some(Self::Right),
            3 => Some(Self::Back),
            4 => Some(Self::Forward),
            _ => None,
        }
    }

    pub const fn as_dom_button(self) -> u8 {
        self as u8
    }
}

#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub enum Lane {
    /// Reliable and ordered. Carries held state transitions, wheel, text and resets.
    Control,
    /// Unordered with no retransmissions. Carries transient pointer motion.
    Motion,
}

/// A bounded chunk of committed UTF-8 text. Control characters are sent as
/// physical key events instead.
#[derive(Clone, Copy, Eq, PartialEq)]
pub struct TextPayload {
    bytes: [u8; MAX_TEXT_LEN],
    len: u8,
}

impl TextPayload {
    pub fn new(text: &str) -> Result<Self, ProtocolError> {
        if !(1..=MAX_TEXT_LEN).contains(&text.len()) {
            return Err(ProtocolError::InvalidLength {
                opcode: TEXT,
                length: text.len().saturating_add(2),
            });
        }
        if text.chars().any(char::is_control) {
            return Err(ProtocolError::TextControlCharacter);
        }
        let mut bytes = [0; MAX_TEXT_LEN];
        bytes[..text.len()].copy_from_slice(text.as_bytes());
        Ok(Self {
            bytes,
            len: text.len() as u8,
        })
    }

    pub fn as_str(&self) -> &str {
        str::from_utf8(&self.bytes[..usize::from(self.len)]).expect("validated UTF-8 text payload")
    }
}

impl fmt::Debug for TextPayload {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        f.debug_struct("TextPayload")
            .field("byte_len", &self.len)
            .finish_non_exhaustive()
    }
}

#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub enum Packet {
    Reset {
        epoch: u32,
    },
    Key {
        code: KeyCode,
        down: bool,
    },
    Button {
        button: MouseButton,
        down: bool,
    },
    /// Relative movement in counts; positive x is right and positive y is down.
    Move {
        epoch: u32,
        seq: u32,
        dx: i32,
        dy: i32,
    },
    /// 120 units per detent; positive x is right and positive y is up.
    Wheel {
        dx: i32,
        dy: i32,
    },
    /// Absolute position normalized across the captured desktop.
    Position {
        epoch: u32,
        seq: u32,
        x: u16,
        y: u16,
    },
    /// Position and button transition applied together on the reliable lane.
    PointerButton {
        epoch: u32,
        seq: u32,
        x: u16,
        y: u16,
        button: MouseButton,
        down: bool,
    },
    /// Text already committed by the controller's system keyboard or IME.
    Text {
        text: TextPayload,
    },
}

#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub enum ProtocolError {
    MissingHeader,
    PacketTooLong(usize),
    UnsupportedVersion(u8),
    UnknownOpcode(u8),
    InvalidLength { opcode: u8, length: usize },
    InvalidState(u8),
    UnknownKeyCode,
    UnknownMouseButton(u8),
    DeltaOutOfRange { dx: i32, dy: i32 },
    InvalidTextUtf8,
    TextControlCharacter,
}

impl fmt::Display for ProtocolError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match *self {
            Self::MissingHeader => f.write_str("missing input packet header"),
            Self::PacketTooLong(len) => write!(f, "input packet is too long ({len} bytes)"),
            Self::UnsupportedVersion(version) => write!(f, "unsupported input version {version}"),
            Self::UnknownOpcode(opcode) => write!(f, "unknown input opcode {opcode}"),
            Self::InvalidLength { opcode, length } => {
                write!(
                    f,
                    "invalid input packet length {length} for opcode {opcode}"
                )
            }
            Self::InvalidState(state) => write!(f, "invalid key or button state {state}"),
            Self::UnknownKeyCode => f.write_str("unsupported physical key code"),
            Self::UnknownMouseButton(button) => write!(f, "unknown mouse button {button}"),
            Self::DeltaOutOfRange { dx, dy } => {
                write!(f, "input delta ({dx}, {dy}) exceeds ±{MAX_DELTA}")
            }
            Self::InvalidTextUtf8 => f.write_str("invalid UTF-8 text payload"),
            Self::TextControlCharacter => f.write_str("control character in text payload"),
        }
    }
}

impl Error for ProtocolError {}

impl Packet {
    pub const fn lane(&self) -> Lane {
        match self {
            Self::Move { .. } | Self::Position { .. } => Lane::Motion,
            _ => Lane::Control,
        }
    }

    /// Validate a packet built by the caller without sending it through the codec.
    pub fn validate(&self) -> Result<(), ProtocolError> {
        if let Self::Move { dx, dy, .. } | Self::Wheel { dx, dy } = *self {
            let bounds = -MAX_DELTA..=MAX_DELTA;
            if !bounds.contains(&dx) || !bounds.contains(&dy) {
                return Err(ProtocolError::DeltaOutOfRange { dx, dy });
            }
        }
        Ok(())
    }

    /// Encode exactly one binary message for the packet's lane.
    pub fn encode(&self) -> Result<Vec<u8>, ProtocolError> {
        self.validate()?;
        let mut bytes = Vec::with_capacity(MAX_PACKET_LEN);
        bytes.push(PROTOCOL_VERSION);
        match *self {
            Self::Reset { epoch } => {
                bytes.push(RESET);
                bytes.extend_from_slice(&epoch.to_le_bytes());
            }
            Self::Key { code, down } => {
                bytes.extend_from_slice(&[KEY, u8::from(down)]);
                bytes.extend_from_slice(code.as_dom_code().as_bytes());
            }
            Self::Button { button, down } => {
                bytes.extend_from_slice(&[BUTTON, button.as_dom_button(), u8::from(down)]);
            }
            Self::Move { epoch, seq, dx, dy } => {
                bytes.push(MOVE);
                bytes.extend_from_slice(&epoch.to_le_bytes());
                bytes.extend_from_slice(&seq.to_le_bytes());
                bytes.extend_from_slice(&dx.to_le_bytes());
                bytes.extend_from_slice(&dy.to_le_bytes());
            }
            Self::Wheel { dx, dy } => {
                bytes.push(WHEEL);
                bytes.extend_from_slice(&dx.to_le_bytes());
                bytes.extend_from_slice(&dy.to_le_bytes());
            }
            Self::Position { epoch, seq, x, y } => {
                bytes.push(POSITION);
                write_position(&mut bytes, epoch, seq, x, y);
            }
            Self::PointerButton {
                epoch,
                seq,
                x,
                y,
                button,
                down,
            } => {
                bytes.push(POINTER_BUTTON);
                write_position(&mut bytes, epoch, seq, x, y);
                bytes.extend_from_slice(&[button.as_dom_button(), u8::from(down)]);
            }
            Self::Text { text } => {
                bytes.push(TEXT);
                bytes.extend_from_slice(text.as_str().as_bytes());
            }
        }
        Ok(bytes)
    }

    /// Decode a single complete binary message. Trailing or truncated fields are invalid.
    pub fn decode(bytes: &[u8]) -> Result<Self, ProtocolError> {
        if bytes.len() > MAX_PACKET_LEN {
            return Err(ProtocolError::PacketTooLong(bytes.len()));
        }
        let [version, opcode, body @ ..] = bytes else {
            return Err(ProtocolError::MissingHeader);
        };
        if *version != PROTOCOL_VERSION {
            return Err(ProtocolError::UnsupportedVersion(*version));
        }
        let invalid_length = ProtocolError::InvalidLength {
            opcode: *opcode,
            length: bytes.len(),
        };
        let packet = match *opcode {
            RESET => {
                let [a, b, c, d] = body else {
                    return Err(invalid_length);
                };
                Self::Reset {
                    epoch: u32::from_le_bytes([*a, *b, *c, *d]),
                }
            }
            KEY => {
                let [state, code @ ..] = body else {
                    return Err(invalid_length);
                };
                if code.is_empty() || code.len() > MAX_KEY_CODE_LEN {
                    return Err(invalid_length);
                }
                let down = decode_state(*state)?;
                let code = str::from_utf8(code)
                    .ok()
                    .and_then(KeyCode::from_dom_code)
                    .ok_or(ProtocolError::UnknownKeyCode)?;
                Self::Key { code, down }
            }
            BUTTON => {
                let [button, state] = body else {
                    return Err(invalid_length);
                };
                let button = MouseButton::from_dom_button(*button)
                    .ok_or(ProtocolError::UnknownMouseButton(*button))?;
                Self::Button {
                    button,
                    down: decode_state(*state)?,
                }
            }
            MOVE => {
                let words = read_words::<4>(body).ok_or(invalid_length)?;
                Self::Move {
                    epoch: u32::from_le_bytes(words[0]),
                    seq: u32::from_le_bytes(words[1]),
                    dx: i32::from_le_bytes(words[2]),
                    dy: i32::from_le_bytes(words[3]),
                }
            }
            WHEEL => {
                let words = read_words::<2>(body).ok_or(invalid_length)?;
                Self::Wheel {
                    dx: i32::from_le_bytes(words[0]),
                    dy: i32::from_le_bytes(words[1]),
                }
            }
            POSITION => {
                let (epoch, seq, x, y) = read_position(body).ok_or(invalid_length)?;
                Self::Position { epoch, seq, x, y }
            }
            POINTER_BUTTON => {
                let [position @ .., button, state] = body else {
                    return Err(invalid_length);
                };
                let (epoch, seq, x, y) = read_position(position).ok_or(invalid_length)?;
                let button = MouseButton::from_dom_button(*button)
                    .ok_or(ProtocolError::UnknownMouseButton(*button))?;
                Self::PointerButton {
                    epoch,
                    seq,
                    x,
                    y,
                    button,
                    down: decode_state(*state)?,
                }
            }
            TEXT => {
                let text = str::from_utf8(body).map_err(|_| ProtocolError::InvalidTextUtf8)?;
                Self::Text {
                    text: TextPayload::new(text)?,
                }
            }
            other => return Err(ProtocolError::UnknownOpcode(other)),
        };
        packet.validate()?;
        Ok(packet)
    }
}

fn write_position(bytes: &mut Vec<u8>, epoch: u32, seq: u32, x: u16, y: u16) {
    bytes.extend_from_slice(&epoch.to_le_bytes());
    bytes.extend_from_slice(&seq.to_le_bytes());
    bytes.extend_from_slice(&x.to_le_bytes());
    bytes.extend_from_slice(&y.to_le_bytes());
}

fn read_position(bytes: &[u8]) -> Option<(u32, u32, u16, u16)> {
    let [epoch, seq, [x0, x1, y0, y1]] = read_words::<3>(bytes)?;
    Some((
        u32::from_le_bytes(epoch),
        u32::from_le_bytes(seq),
        u16::from_le_bytes([x0, x1]),
        u16::from_le_bytes([y0, y1]),
    ))
}

fn decode_state(byte: u8) -> Result<bool, ProtocolError> {
    match byte {
        0 => Ok(false),
        1 => Ok(true),
        _ => Err(ProtocolError::InvalidState(byte)),
    }
}

fn read_words<const N: usize>(bytes: &[u8]) -> Option<[[u8; 4]; N]> {
    if bytes.len() != N * 4 {
        return None;
    }
    let mut words = [[0; 4]; N];
    for (word, chunk) in words.iter_mut().zip(bytes.chunks_exact(4)) {
        word.copy_from_slice(chunk);
    }
    Some(words)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn wire_fixtures_match_both_directions_and_lanes() {
        let fixtures: [(Packet, Lane, &[u8]); 8] = [
            (
                Packet::Reset { epoch: 0x0102_0304 },
                Lane::Control,
                &[1, 1, 4, 3, 2, 1],
            ),
            (
                Packet::Key {
                    code: KeyCode::KeyW,
                    down: true,
                },
                Lane::Control,
                b"\x01\x02\x01KeyW",
            ),
            (
                Packet::Button {
                    button: MouseButton::Right,
                    down: false,
                },
                Lane::Control,
                &[1, 3, 2, 0],
            ),
            (
                Packet::Move {
                    epoch: 7,
                    seq: 257,
                    dx: 12,
                    dy: -4,
                },
                Lane::Motion,
                &[
                    1, 4, 7, 0, 0, 0, 1, 1, 0, 0, 12, 0, 0, 0, 252, 255, 255, 255,
                ],
            ),
            (
                Packet::Wheel { dx: 120, dy: -120 },
                Lane::Control,
                &[1, 5, 120, 0, 0, 0, 136, 255, 255, 255],
            ),
            (
                Packet::Position {
                    epoch: 7,
                    seq: 259,
                    x: 0x1234,
                    y: u16::MAX,
                },
                Lane::Motion,
                &[1, 6, 7, 0, 0, 0, 3, 1, 0, 0, 0x34, 0x12, 0xFF, 0xFF],
            ),
            (
                Packet::PointerButton {
                    epoch: 7,
                    seq: 260,
                    x: 0,
                    y: 0x5678,
                    button: MouseButton::Right,
                    down: true,
                },
                Lane::Control,
                &[1, 7, 7, 0, 0, 0, 4, 1, 0, 0, 0, 0, 0x78, 0x56, 2, 1],
            ),
            (
                Packet::Text {
                    text: TextPayload::new("中🙂").unwrap(),
                },
                Lane::Control,
                b"\x01\x08\xe4\xb8\xad\xf0\x9f\x99\x82",
            ),
        ];
        for (packet, lane, bytes) in fixtures {
            assert_eq!(packet.encode().unwrap().as_slice(), bytes);
            assert_eq!(Packet::decode(bytes), Ok(packet));
            assert_eq!(packet.lane(), lane);
        }
    }

    #[test]
    fn text_requires_bounded_valid_utf8_without_control_characters() {
        use ProtocolError::*;
        let full = Packet::Text {
            text: TextPayload::new("🙂🙂🙂🙂").unwrap(),
        };
        assert_eq!(full.encode().unwrap().len(), MAX_PACKET_LEN);
        assert_eq!(Packet::decode(&full.encode().unwrap()), Ok(full));
        assert_eq!(
            TextPayload::new("🙂🙂🙂🙂!"),
            Err(InvalidLength {
                opcode: TEXT,
                length: 19,
            })
        );
        assert_eq!(
            Packet::decode(&[1, TEXT]),
            Err(InvalidLength {
                opcode: TEXT,
                length: 2,
            })
        );
        assert_eq!(Packet::decode(&[1, TEXT, 0xf0, 0x9f]), Err(InvalidTextUtf8));
        for payload in ["\0", "\n", "\t", "\u{007f}", "\u{0085}"] {
            let mut frame = vec![1, TEXT];
            frame.extend_from_slice(payload.as_bytes());
            assert_eq!(Packet::decode(&frame), Err(TextControlCharacter));
        }
    }

    #[test]
    fn decoder_rejects_bad_frames() {
        use ProtocolError::*;
        assert_eq!(Packet::decode(&[1]), Err(MissingHeader));
        assert_eq!(Packet::decode(&[0; 19]), Err(PacketTooLong(19)));
        assert_eq!(Packet::decode(&[2, 1]), Err(UnsupportedVersion(2)));
        assert_eq!(Packet::decode(&[1, 255]), Err(UnknownOpcode(255)));
        assert_eq!(
            Packet::decode(&[1, 1, 0, 0, 0]),
            Err(InvalidLength {
                opcode: 1,
                length: 5
            })
        );
        assert_eq!(
            Packet::decode(&[1, 1, 0, 0, 0, 0, 0]),
            Err(InvalidLength {
                opcode: 1,
                length: 7
            })
        );
        assert_eq!(Packet::decode(&[1, 3, 5, 0]), Err(UnknownMouseButton(5)));
        assert_eq!(Packet::decode(b"\x01\x02\x02KeyW"), Err(InvalidState(2)));
        assert_eq!(Packet::decode(b"\x01\x02\x01keyW"), Err(UnknownKeyCode));
        assert_eq!(Packet::decode(b"\x01\x02\x01\xff"), Err(UnknownKeyCode));
        assert_eq!(
            Packet::decode(&[1, 5, 0, 128, 0, 0, 0, 0, 0, 0]),
            Err(DeltaOutOfRange { dx: 32_768, dy: 0 })
        );
        let mut click = [0; 16];
        click[0..2].copy_from_slice(&[1, 7]);
        assert_eq!(
            Packet::decode(&click[..15]),
            Err(InvalidLength {
                opcode: 7,
                length: 15
            })
        );
        click[15] = 2;
        assert_eq!(Packet::decode(&click), Err(InvalidState(2)));
    }

    #[test]
    fn signed_delta_bounds_apply_to_both_event_types() {
        let motion = Packet::Move {
            epoch: 1,
            seq: 0,
            dx: -MAX_DELTA,
            dy: MAX_DELTA,
        };
        assert_eq!(Packet::decode(&motion.encode().unwrap()), Ok(motion));
        let wheel = Packet::Wheel {
            dx: 0,
            dy: i32::MIN,
        };
        assert_eq!(
            wheel.encode(),
            Err(ProtocolError::DeltaOutOfRange {
                dx: 0,
                dy: i32::MIN
            })
        );
    }

    #[test]
    fn every_key_name_fits_the_wire_limit() {
        for &code in KeyCode::ALL {
            let packet = Packet::Key { code, down: false };
            assert_eq!(Packet::decode(&packet.encode().unwrap()), Ok(packet));
        }
    }
}
