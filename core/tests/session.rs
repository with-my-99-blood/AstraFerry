use remote_input_core::{
    InputInjector, InputSession, KeyCode, Lane, MouseButton, Outcome, Packet, SessionError,
};

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
enum Event {
    Key(KeyCode, bool),
    Button(MouseButton, bool),
    Move(i32, i32),
    Wheel(i32, i32),
}

#[derive(Default)]
struct Recorder {
    attempts: Vec<Event>,
    fail_once: Option<Event>,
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

    fn key(&mut self, code: KeyCode, down: bool) -> Result<(), Self::Error> {
        self.record(Event::Key(code, down))
    }

    fn button(&mut self, button: MouseButton, down: bool) -> Result<(), Self::Error> {
        self.record(Event::Button(button, down))
    }

    fn move_relative(&mut self, dx: i32, dy: i32) -> Result<(), Self::Error> {
        self.record(Event::Move(dx, dy))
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
