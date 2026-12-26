use std::io::BufWriter;
use std::process::ExitCode;

use remote_input_capture::parse_args;

fn main() -> ExitCode {
    let args = match parse_args(std::env::args().skip(1)) {
        Ok(a) => a,
        Err(err) => {
            eprintln!("remote-input-capture: {err}");
            return ExitCode::from(2);
        }
    };

    #[cfg(windows)]
    {
        unsafe {
            let _ = remote_input_capture::winapi_com::SetDefaultDllDirectories(
                remote_input_capture::winapi_com::LOAD_LIBRARY_SEARCH_SYSTEM32,
            );
        }
        let stdout = std::io::stdout();
        let mut writer = BufWriter::with_capacity(256 * 1024, stdout.lock());
        match remote_input_capture::gpu_pipeline::run_capture(&args, &mut writer) {
            Ok(()) => ExitCode::SUCCESS,
            Err(err) => {
                eprintln!("remote-input-capture: {err}");
                ExitCode::from(1)
            }
        }
    }

    #[cfg(not(windows))]
    {
        let _ = args;
        eprintln!("remote-input-capture requires Windows");
        ExitCode::from(1)
    }
}
