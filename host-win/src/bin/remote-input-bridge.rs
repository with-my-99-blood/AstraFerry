//! Private stdio link from the LAN host to the Windows input session.

use remote_input_core::{
    InputInjector, InputSession, KeyCode, Lane, MouseButton, Outcome, SessionError, TextPayload,
    MAX_PACKET_LEN,
};
use std::{
    convert::Infallible,
    error::Error,
    ffi::OsStr,
    io::{self, Read, Write},
    process::ExitCode,
    thread,
    time::Duration,
};

const USAGE: &str = "usage: remote-input-bridge [--dry-run] [--follow-desktop]";

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
struct BridgeOptions {
    dry_run: bool,
    follow_desktop: bool,
}

fn parse_args<I, S>(args: I) -> Result<BridgeOptions, &'static str>
where
    I: IntoIterator<Item = S>,
    S: AsRef<OsStr>,
{
    let mut options = BridgeOptions {
        dry_run: false,
        follow_desktop: false,
    };
    for arg in args {
        let arg = arg.as_ref();
        if arg == "--dry-run" {
            if options.dry_run {
                return Err(USAGE);
            }
            options.dry_run = true;
        } else if arg == "--follow-desktop" {
            if options.follow_desktop {
                return Err(USAGE);
            }
            options.follow_desktop = true;
        } else {
            return Err(USAGE);
        }
    }
    Ok(options)
}

fn main() -> ExitCode {
    if let Err(error) = start() {
        eprintln!("input bridge: {error}");
        return ExitCode::FAILURE;
    }
    ExitCode::SUCCESS
}

fn start() -> Result<(), Box<dyn Error>> {
    let options = parse_args(std::env::args_os().skip(1))?;
    if options.dry_run {
        return run(TraceInjector);
    }
    #[cfg(windows)]
    {
        let injector = if options.follow_desktop {
            remote_input_win::SendInputInjector::new_following_desktop()
        } else {
            remote_input_win::SendInputInjector::new()
        };
        run(injector)
    }
    #[cfg(not(windows))]
    {
        let _ = options.follow_desktop;
        Err("live input requires Windows; use --dry-run to test".into())
    }
}

fn run<I>(injector: I) -> Result<(), Box<dyn Error>>
where
    I: InputInjector,
    I::Error: Error + 'static,
{
    let mut session = InputSession::new(injector);
    let result = forward_frames(&mut session, io::stdin().lock(), io::stdout().lock());

    // Retry an OS-denied release as the desktop returns. Stay within the
    // parent's five-second shutdown deadline.
    let mut release = session.disconnect();
    for _ in 0..40 {
        if !matches!(&release, Err(error) if session.injector().temporarily_blocked(error)) {
            break;
        }
        thread::sleep(Duration::from_millis(100));
        release = session.disconnect();
    }
    if let Err(error) = release {
        eprintln!("input bridge: could not release all held input: {error}");
        return Err(error.into());
    }
    result
}

fn forward_frames<I>(
    session: &mut InputSession<I>,
    mut reader: impl Read,
    mut writer: impl Write,
) -> Result<(), Box<dyn Error>>
where
    I: InputInjector,
    I::Error: Error + 'static,
{
    let mut packet = [0; MAX_PACKET_LEN];
    loop {
        let mut header = [0; 2];
        match reader.read(&mut header[..1]) {
            Ok(0) => return Ok(()),
            Ok(_) => {}
            Err(error) if error.kind() == io::ErrorKind::Interrupted => continue,
            Err(error) => return Err(error.into()),
        }
        reader.read_exact(&mut header[1..])?;
        let [lane, len] = header;
        let len = usize::from(len);
        if !(2..=MAX_PACKET_LEN).contains(&len) {
            status(&mut writer, 2)?;
            return Err("invalid bridge frame length".into());
        }
        reader.read_exact(&mut packet[..len])?;
        let lane = match lane {
            0 => Lane::Control,
            1 => Lane::Motion,
            _ => {
                status(&mut writer, 2)?;
                continue;
            }
        };

        match session.receive(lane, &packet[..len]) {
            Ok(Outcome::Applied) => status(&mut writer, 0)?,
            Ok(Outcome::Ignored) => status(&mut writer, 1)?,
            Err(SessionError::InputBlocked(_)) => status(&mut writer, 4)?,
            Err(error @ (SessionError::Closed | SessionError::Injection(_))) => {
                status(&mut writer, 3)?;
                return Err(error.into());
            }
            Err(_) => status(&mut writer, 2)?,
        }
    }
}

fn status(writer: &mut impl Write, value: u8) -> io::Result<()> {
    writer.write_all(&[value])?;
    writer.flush()
}

struct TraceInjector;

impl InputInjector for TraceInjector {
    type Error = Infallible;

    fn key(&mut self, code: KeyCode, down: bool) -> Result<(), Self::Error> {
        eprintln!("dry-run key {} {down}", code.as_dom_code());
        Ok(())
    }

    fn text(&mut self, text: TextPayload) -> Result<(), Self::Error> {
        eprintln!("dry-run text {:?}", text.as_str());
        Ok(())
    }

    fn button(&mut self, button: MouseButton, down: bool) -> Result<(), Self::Error> {
        eprintln!("dry-run button {button:?} {down}");
        Ok(())
    }

    fn move_relative(&mut self, dx: i32, dy: i32) -> Result<(), Self::Error> {
        eprintln!("dry-run move {dx} {dy}");
        Ok(())
    }

    fn position_absolute(&mut self, x: u16, y: u16) -> Result<(), Self::Error> {
        eprintln!("dry-run position {x} {y}");
        Ok(())
    }

    fn position_button(
        &mut self,
        x: u16,
        y: u16,
        button: MouseButton,
        down: bool,
    ) -> Result<(), Self::Error> {
        eprintln!("dry-run pointer-button {x} {y} {button:?} {down}");
        Ok(())
    }

    fn wheel(&mut self, dx: i32, dy: i32) -> Result<(), Self::Error> {
        eprintln!("dry-run wheel {dx} {dy}");
        Ok(())
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn parse_args_supports_default_dry_run_and_follow_desktop_flags() {
        assert_eq!(
            parse_args::<[&str; 0], _>([]),
            Ok(BridgeOptions {
                dry_run: false,
                follow_desktop: false,
            })
        );
        assert_eq!(
            parse_args(["--follow-desktop"]),
            Ok(BridgeOptions {
                dry_run: false,
                follow_desktop: true,
            })
        );
        assert_eq!(
            parse_args(["--dry-run"]),
            Ok(BridgeOptions {
                dry_run: true,
                follow_desktop: false,
            })
        );
        assert_eq!(
            parse_args(["--dry-run", "--follow-desktop"]),
            Ok(BridgeOptions {
                dry_run: true,
                follow_desktop: true,
            })
        );
        assert_eq!(
            parse_args(["--follow-desktop", "--dry-run"]),
            Ok(BridgeOptions {
                dry_run: true,
                follow_desktop: true,
            })
        );
    }

    #[test]
    fn parse_args_rejects_unknown_and_duplicate_flags() {
        assert!(parse_args(["--unknown"]).is_err());
        assert!(parse_args(["--dry-run", "--dry-run"]).is_err());
        assert!(parse_args(["--follow-desktop", "--follow-desktop"]).is_err());
        assert!(parse_args(["--dry-run", "--follow-desktop", "extra"]).is_err());
    }
}
