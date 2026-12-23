use remote_input_core::{
    InputInjector, InputSession, KeyCode, Lane, MouseButton, Outcome, Packet, SessionError,
    TextPayload,
};

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
enum Event {
    Key(KeyCode, bool),
    Text(TextPayload),
    Button(MouseButton, bool),
    Move(i32, i32),
    Position(u16, u16),
    PointerButton(u16, u16, MouseButton, bool),
    Wheel(i32, i32),
}

#[derive(Default)]
struct Recorder {
    attempts: Vec<Event>,
    fail_once: Option<Event>,
    can_resume: bool,
}

impl Recorder {
    fn record(&mut self, event: Event) -> Result<(), Event> {
        self.attempts.push(event);
        if self.fail_once == Some(event) {
            self.fail_once = None;
            Err(event)
        } else {
            Ok(())
        }
    }
}

impl InputInjector for Recorder {
    type Error = Event;

    fn temporarily_blocked(&self, _error: &Self::Error) -> bool {
        self.can_resume
    }

    fn key(&mut self, code: KeyCode, down: bool) -> Result<(), Self::Error> {
        self.record(Event::Key(code, down))
    }

    fn text(&mut self, text: TextPayload) -> Result<(), Self::Error> {
        self.record(Event::Text(text))
    }

    fn button(&mut self, button: MouseButton, down: bool) -> Result<(), Self::Error> {
        self.record(Event::Button(button, down))
    }

    fn move_relative(&mut self, dx: i32, dy: i32) -> Result<(), Self::Error> {
        self.record(Event::Move(dx, dy))
    }

    fn position_absolute(&mut self, x: u16, y: u16) -> Result<(), Self::Error> {
        self.record(Event::Position(x, y))
    }

    fn position_button(
        &mut self,
        x: u16,
        y: u16,
        button: MouseButton,
        down: bool,
    ) -> Result<(), Self::Error> {
        self.record(Event::PointerButton(x, y, button, down))
    }

    fn wheel(&mut self, dx: i32, dy: i32) -> Result<(), Self::Error> {
        self.record(Event::Wheel(dx, dy))
    }
}

fn key(code: KeyCode, down: bool) -> Packet {
    Packet::Key { code, down }
}

fn button(button: MouseButton, down: bool) -> Packet {
    Packet::Button { button, down }
}

fn motion(epoch: u32, seq: u32, dx: i32, dy: i32) -> Packet {
    Packet::Move { epoch, seq, dx, dy }
}

fn apply(session: &mut InputSession<Recorder>, packet: Packet) -> Outcome {
    session.handle(packet.lane(), packet).unwrap()
}

fn start(injector: Recorder) -> InputSession<Recorder> {
    let mut session = InputSession::new(injector);
    apply(&mut session, Packet::Reset { epoch: 1 });
    session
}

#[test]
fn temporarily_blocked_input_waits_for_a_fresh_epoch_and_releases_held_keys() {
    let mut session = start(Recorder {
        fail_once: Some(Event::Move(2, 3)),
        can_resume: true,
        ..Recorder::default()
    });
    apply(&mut session, key(KeyCode::KeyW, true));
    assert_eq!(
        session.handle(Lane::Motion, motion(1, 0, 2, 3)),
        Err(SessionError::InputBlocked(Event::Move(2, 3)))
    );
    assert_eq!(
        apply(&mut session, key(KeyCode::KeyW, false)),
        Outcome::Ignored
    );
    assert_eq!(
        apply(&mut session, Packet::Reset { epoch: 1 }),
        Outcome::Ignored
    );
    assert_eq!(session.injector().attempts.len(), 2);

    assert_eq!(
        apply(&mut session, Packet::Reset { epoch: 2 }),
        Outcome::Applied
    );
    assert_eq!(apply(&mut session, motion(1, 1, 3, 4)), Outcome::Ignored);
    apply(&mut session, key(KeyCode::KeyA, true));
    session.disconnect().unwrap();
    assert_eq!(
        session.injector().attempts,
        [
            Event::Key(KeyCode::KeyW, true),
            Event::Move(2, 3),
            Event::Key(KeyCode::KeyW, false),
            Event::Key(KeyCode::KeyA, true),
            Event::Key(KeyCode::KeyA, false),
        ]
    );
}

#[test]
fn a_reset_that_cannot_release_input_can_be_retried_without_replaying_releases() {
    let blocked_release = Event::Key(KeyCode::KeyW, false);
    let mut session = start(Recorder {
        fail_once: Some(blocked_release),
        can_resume: true,
        ..Recorder::default()
    });
    apply(&mut session, key(KeyCode::KeyW, true));
    apply(&mut session, button(MouseButton::Left, true));
    let reset = Packet::Reset { epoch: 2 };
    assert_eq!(
        session.handle(Lane::Control, reset),
        Err(SessionError::InputBlocked(blocked_release))
    );
    assert_eq!(
        apply(&mut session, key(KeyCode::KeyA, true)),
        Outcome::Ignored
    );
    assert_eq!(apply(&mut session, reset), Outcome::Applied);
    assert_eq!(
        session.injector().attempts,
        [
            Event::Key(KeyCode::KeyW, true),
            Event::Button(MouseButton::Left, true),
            Event::Button(MouseButton::Left, false),
            blocked_release,
            blocked_release,
        ]
    );
}

#[test]
fn committed_text_repeats_and_preserves_held_key_state() {
    let text = TextPayload::new("你好🙂").unwrap();
    let packet = Packet::Text { text };
    let mut session = InputSession::new(Recorder::default());
    assert_eq!(
        session.handle(Lane::Control, packet),
        Err(SessionError::AwaitingReset)
    );
    apply(&mut session, Packet::Reset { epoch: 1 });
    assert!(matches!(
        session.handle(Lane::Motion, packet),
        Err(SessionError::WrongLane {
            expected: Lane::Control,
            actual: Lane::Motion,
        })
    ));
    apply(&mut session, key(KeyCode::KeyW, true));
    assert_eq!(apply(&mut session, packet), Outcome::Applied);
    assert_eq!(apply(&mut session, packet), Outcome::Applied);
    session.disconnect().unwrap();
    assert_eq!(
        session.injector().attempts,
        [
            Event::Key(KeyCode::KeyW, true),
            Event::Text(text),
            Event::Text(text),
            Event::Key(KeyCode::KeyW, false),
        ]
    );
}

#[test]
fn held_keys_and_mouse_buttons_do_not_block_look_or_scroll() {
    use KeyCode::{KeyW, ShiftLeft};
    use MouseButton::Right;

    let mut session = start(Recorder::default());
    assert_eq!(apply(&mut session, key(ShiftLeft, true)), Outcome::Applied);
    assert_eq!(apply(&mut session, key(KeyW, true)), Outcome::Applied);
    assert_eq!(apply(&mut session, key(KeyW, true)), Outcome::Ignored);
    assert_eq!(apply(&mut session, button(Right, true)), Outcome::Applied);
    assert_eq!(apply(&mut session, button(Right, true)), Outcome::Ignored);
    assert_eq!(apply(&mut session, motion(1, 0, 12, -4)), Outcome::Applied);
    assert_eq!(
        apply(&mut session, Packet::Wheel { dx: 120, dy: -120 }),
        Outcome::Applied
    );
    assert_eq!(apply(&mut session, key(KeyW, false)), Outcome::Applied);
    assert_eq!(apply(&mut session, motion(1, 1, -3, 5)), Outcome::Applied);
    assert_eq!(apply(&mut session, button(Right, false)), Outcome::Applied);
    assert_eq!(apply(&mut session, key(ShiftLeft, false)), Outcome::Applied);
    assert_eq!(apply(&mut session, key(KeyW, false)), Outcome::Ignored);

    session.disconnect().unwrap();
    assert_eq!(
        session.injector().attempts,
        [
            Event::Key(ShiftLeft, true),
            Event::Key(KeyW, true),
            Event::Button(Right, true),
            Event::Move(12, -4),
            Event::Wheel(120, -120),
            Event::Key(KeyW, false),
            Event::Move(-3, 5),
            Event::Button(Right, false),
            Event::Key(ShiftLeft, false),
        ]
    );
}

#[test]
fn input_requires_reset_and_must_use_the_correct_lane() {
    let mut session = InputSession::new(Recorder::default());
    assert!(matches!(
        session.handle(Lane::Control, key(KeyCode::KeyW, true)),
        Err(SessionError::AwaitingReset)
    ));
    assert_eq!(apply(&mut session, motion(1, 0, 1, 1)), Outcome::Ignored);

    let reset = Packet::Reset { epoch: 1 }.encode().unwrap();
    assert!(matches!(
        session.receive(Lane::Motion, &reset),
        Err(SessionError::WrongLane {
            expected: Lane::Control,
            actual: Lane::Motion,
        })
    ));
    session.receive(Lane::Control, &reset).unwrap();
    assert!(matches!(
        session.handle(Lane::Motion, key(KeyCode::KeyW, true)),
        Err(SessionError::WrongLane {
            expected: Lane::Control,
            actual: Lane::Motion,
        })
    ));
    assert!(matches!(
        session.handle(Lane::Control, motion(1, 0, 1, 1)),
        Err(SessionError::WrongLane {
            expected: Lane::Motion,
            actual: Lane::Control,
        })
    ));
    assert!(session.injector().attempts.is_empty());
}

#[test]
fn unordered_motion_applies_once_within_the_replay_window() {
    let mut session = start(Recorder::default());
    assert_eq!(apply(&mut session, motion(1, 64, 5, -1)), Outcome::Applied);
    assert_eq!(apply(&mut session, motion(1, 1, 2, 3)), Outcome::Applied);
    assert_eq!(apply(&mut session, motion(1, 64, 5, -1)), Outcome::Ignored);
    assert_eq!(apply(&mut session, motion(1, 1, 2, 3)), Outcome::Ignored);
    assert_eq!(apply(&mut session, motion(1, 0, 4, 4)), Outcome::Ignored);
    assert_eq!(apply(&mut session, motion(1, 130, 7, 1)), Outcome::Applied);
    assert_eq!(apply(&mut session, motion(1, 66, 6, 6)), Outcome::Ignored);
    assert_eq!(apply(&mut session, motion(1, 67, 4, -4)), Outcome::Applied);
    assert_eq!(
        session.injector().attempts,
        [
            Event::Move(5, -1),
            Event::Move(2, 3),
            Event::Move(7, 1),
            Event::Move(4, -4),
        ]
    );
}

#[test]
fn a_new_epoch_releases_held_inputs_and_isolates_late_motion() {
    use KeyCode::{KeyW, ShiftLeft};
    use MouseButton::Left;

    let mut session = start(Recorder::default());
    apply(&mut session, key(ShiftLeft, true));
    apply(&mut session, key(KeyW, true));
    apply(&mut session, button(Left, true));
    apply(&mut session, motion(1, 30, 6, -2));
    assert_eq!(apply(&mut session, motion(2, 0, 1, 1)), Outcome::Ignored);
    assert_eq!(
        apply(&mut session, Packet::Reset { epoch: 1 }),
        Outcome::Ignored
    );
    assert_eq!(
        apply(&mut session, Packet::Reset { epoch: 2 }),
        Outcome::Applied
    );
    assert_eq!(apply(&mut session, motion(1, 31, 1, 1)), Outcome::Ignored);
    assert_eq!(apply(&mut session, motion(2, 0, 4, 1)), Outcome::Applied);
    assert_eq!(
        apply(&mut session, Packet::Reset { epoch: 1 }),
        Outcome::Ignored
    );
    assert_eq!(apply(&mut session, key(KeyW, false)), Outcome::Ignored);
    assert_eq!(
        session.injector().attempts,
        [
            Event::Key(ShiftLeft, true),
            Event::Key(KeyW, true),
            Event::Button(Left, true),
            Event::Move(6, -2),
            Event::Button(Left, false),
            Event::Key(KeyW, false),
            Event::Key(ShiftLeft, false),
            Event::Move(4, 1),
        ]
    );
}

#[test]
fn a_click_keeps_its_anchor_when_motion_arrives_out_of_order() {
    use MouseButton::Left;

    let mut session = start(Recorder::default());
    let position = |seq, x, y| Packet::Position {
        epoch: 1,
        seq,
        x,
        y,
    };
    let click = |seq, x, y, down| Packet::PointerButton {
        epoch: 1,
        seq,
        x,
        y,
        button: Left,
        down,
    };

    // Drag motion can arrive before the reliable button-down.
    assert_eq!(apply(&mut session, position(3, 300, 300)), Outcome::Applied);
    assert_eq!(
        apply(&mut session, click(1, 100, 100, true)),
        Outcome::Applied
    );
    assert_eq!(apply(&mut session, position(2, 200, 200)), Outcome::Ignored);
    assert_eq!(apply(&mut session, motion(1, 2, 1, 1)), Outcome::Ignored);
    assert_eq!(apply(&mut session, position(4, 400, 400)), Outcome::Applied);
    assert_eq!(
        apply(&mut session, click(6, 600, 600, false)),
        Outcome::Applied
    );
    // A delayed drag packet cannot move the pointer back after the release.
    assert_eq!(apply(&mut session, position(5, 500, 500)), Outcome::Ignored);

    apply(&mut session, click(7, 700, 700, true));
    apply(&mut session, Packet::Reset { epoch: 2 });
    assert_eq!(
        apply(&mut session, click(8, 800, 800, true)),
        Outcome::Ignored
    );
    assert_eq!(
        apply(
            &mut session,
            Packet::Position {
                epoch: 2,
                seq: 0,
                x: 0,
                y: u16::MAX,
            }
        ),
        Outcome::Applied
    );
    assert_eq!(
        session.injector().attempts,
        [
            Event::Position(300, 300),
            Event::PointerButton(100, 100, Left, true),
            Event::Position(400, 400),
            Event::PointerButton(600, 600, Left, false),
            Event::PointerButton(700, 700, Left, true),
            Event::Button(Left, false),
            Event::Position(0, u16::MAX),
        ]
    );
}

#[test]
fn disconnect_releases_other_inputs_even_if_one_release_fails() {
    use KeyCode::{AltRight, KeyW};
    use MouseButton::Left;

    let failed_release = Event::Key(KeyW, false);
    let mut session = start(Recorder {
        fail_once: Some(failed_release),
        ..Recorder::default()
    });
    apply(&mut session, key(AltRight, true));
    apply(&mut session, key(KeyW, true));
    apply(&mut session, button(Left, true));

    assert_eq!(session.disconnect(), Err(failed_release));
    assert!(matches!(
        session.handle(Lane::Control, Packet::Reset { epoch: 2 }),
        Err(SessionError::Closed)
    ));
    session.disconnect().unwrap();
    session.disconnect().unwrap();
    assert_eq!(
        session.injector().attempts,
        [
            Event::Key(AltRight, true),
            Event::Key(KeyW, true),
            Event::Button(Left, true),
            Event::Button(Left, false),
            failed_release,
            Event::Key(AltRight, false),
            failed_release,
        ]
    );
}

#[test]
fn failed_motion_injection_closes_the_session_and_releases_held_inputs() {
    let failed_move = Event::Move(3, -2);
    let mut session = start(Recorder {
        fail_once: Some(failed_move),
        ..Recorder::default()
    });
    apply(&mut session, key(KeyCode::KeyW, true));
    apply(&mut session, button(MouseButton::Right, true));

    assert!(matches!(
        session.handle(Lane::Motion, motion(1, 0, 3, -2)),
        Err(SessionError::Injection(event)) if event == failed_move
    ));
    assert!(matches!(
        session.handle(Lane::Motion, motion(1, 1, 1, 1)),
        Err(SessionError::Closed)
    ));
    session.disconnect().unwrap();
    assert_eq!(
        session.injector().attempts,
        [
            Event::Key(KeyCode::KeyW, true),
            Event::Button(MouseButton::Right, true),
            failed_move,
            Event::Button(MouseButton::Right, false),
            Event::Key(KeyCode::KeyW, false),
        ]
    );
}

#[test]
fn sequence_exhaustion_recovers_cleanly_on_next_epoch_reset() {
    let mut session = start(Recorder::default());
    assert_eq!(
        apply(&mut session, motion(1, u32::MAX - 1, 4, -2)),
        Outcome::Applied
    );
    assert_eq!(
        apply(&mut session, motion(1, u32::MAX, -1, 3)),
        Outcome::Applied
    );
    assert_eq!(
        apply(&mut session, motion(1, u32::MAX, -1, 3)),
        Outcome::Ignored
    );
    assert_eq!(
        apply(&mut session, Packet::Reset { epoch: 2 }),
        Outcome::Applied
    );
    assert_eq!(apply(&mut session, motion(2, 0, 5, 6)), Outcome::Applied);
    assert_eq!(
        session.injector().attempts,
        [
            Event::Move(4, -2),
            Event::Move(-1, 3),
            Event::Move(5, 6),
        ]
    );
}
