use std::fmt;

#[cfg(windows)]
pub mod gpu_pipeline;
#[cfg(windows)]
pub mod winapi_com;

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum EncoderMode {
    Auto,
    Hardware,
    Software,
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct CaptureArgs {
    pub max_width: u32,
    pub max_height: u32,
    pub fps: u32,
    pub bitrate_kbps: u32,
    pub level: u8,
    pub mode: EncoderMode,
    pub test_pattern: bool,
    pub max_frames: u64,
    pub draw_mouse: bool,
    pub prefer_gdi: bool,
}

impl Default for CaptureArgs {
    fn default() -> Self {
        Self {
            max_width: 1280,
            max_height: 720,
            fps: 60,
            bitrate_kbps: 5000,
            level: 32,
            mode: EncoderMode::Auto,
            test_pattern: false,
            max_frames: 0,
            draw_mouse: true,
            prefer_gdi: false,
        }
    }
}

#[derive(Debug, PartialEq, Eq)]
pub struct ArgError(pub String);

impl fmt::Display for ArgError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        f.write_str(&self.0)
    }
}

impl std::error::Error for ArgError {}

pub fn parse_args<I, S>(iter: I) -> Result<CaptureArgs, ArgError>
where
    I: IntoIterator<Item = S>,
    S: AsRef<str>,
{
    let mut args = CaptureArgs::default();
    let mut it = iter.into_iter();
    while let Some(raw) = it.next() {
        let flag = raw.as_ref();
        match flag {
            "--width" => {
                let v = next_u32(&mut it, flag)?;
                if !(320..=3840).contains(&v) || v % 2 != 0 {
                    return Err(ArgError("--width must be an even integer in 320..=3840".into()));
                }
                args.max_width = v;
            }
            "--height" => {
                let v = next_u32(&mut it, flag)?;
                if !(180..=2160).contains(&v) || v % 2 != 0 {
                    return Err(ArgError("--height must be an even integer in 180..=2160".into()));
                }
                args.max_height = v;
            }
            "--fps" => {
                let v = next_u32(&mut it, flag)?;
                if !(1..=120).contains(&v) {
                    return Err(ArgError("--fps must be in 1..=120".into()));
                }
                args.fps = v;
            }
            "--bitrate" => {
                let v = next_u32(&mut it, flag)?;
                if !(100..=40_000).contains(&v) {
                    return Err(ArgError("--bitrate must be in 100..=40000".into()));
                }
                args.bitrate_kbps = v;
            }
            "--level" => {
                let v = next_u32(&mut it, flag)?;
                if !matches!(v, 31 | 32 | 40 | 41 | 42 | 50 | 51 | 52) {
                    return Err(ArgError("--level must be one of 31,32,40,41,42,50,51,52".into()));
                }
                args.level = v as u8;
            }
            "--mode" => {
                let raw_mode = it
                    .next()
                    .ok_or_else(|| ArgError("missing value for --mode".into()))?;
                args.mode = match raw_mode.as_ref() {
                    "auto" => EncoderMode::Auto,
                    "hardware" => EncoderMode::Hardware,
                    "software" => EncoderMode::Software,
                    other => {
                        return Err(ArgError(format!(
                            "invalid --mode '{other}'; expected auto, hardware, or software"
                        )))
                    }
                };
            }
            "--frames" => {
                let raw_val = it
                    .next()
                    .ok_or_else(|| ArgError("missing value for --frames".into()))?;
                args.max_frames = raw_val
                    .as_ref()
                    .parse::<u64>()
                    .map_err(|_| ArgError("invalid integer for --frames".into()))?;
            }
            "--test-pattern" => args.test_pattern = true,
            "--no-cursor" => args.draw_mouse = false,
            "--prefer-gdi" => args.prefer_gdi = true,
            other => return Err(ArgError(format!("unknown argument: {other}"))),
        }
    }
    Ok(args)
}

fn next_u32<I, S>(it: &mut I, flag: &str) -> Result<u32, ArgError>
where
    I: Iterator<Item = S>,
    S: AsRef<str>,
{
    let val = it
        .next()
        .ok_or_else(|| ArgError(format!("missing value for {flag}")))?;
    val.as_ref()
        .parse::<u32>()
        .map_err(|_| ArgError(format!("invalid integer for {flag}")))
}

/// Preserves source aspect ratio inside (max_w, max_h) without upscaling,
/// rounding both dimensions down to even pixel counts for NV12 / H.264 4:2:0.
pub fn fit_even_dimensions(src_w: u32, src_h: u32, max_w: u32, max_h: u32) -> (u32, u32) {
    if src_w == 0 || src_h == 0 || max_w < 2 || max_h < 2 {
        return (2, 2);
    }
    let (mut w, mut h) = if src_w <= max_w && src_h <= max_h {
        (src_w, src_h)
    } else {
        let lhs = (src_w as u64) * (max_h as u64);
        let rhs = (max_w as u64) * (src_h as u64);
        if lhs >= rhs {
            let scaled_h = ((src_h as u64) * (max_w as u64) / (src_w as u64)) as u32;
            (max_w, scaled_h)
        } else {
            let scaled_w = ((src_w as u64) * (max_h as u64) / (src_h as u64)) as u32;
            (scaled_w, max_h)
        }
    };
    w &= !1;
    h &= !1;
    (w.max(2), h.max(2))
}

pub const MAX_ACCESS_UNIT_BYTES: usize = 4 * 1024 * 1024;
pub const MAX_RAW_SAMPLE_BYTES: usize = 16 * 1024 * 1024;

/// Normalizes H.264 Annex-B samples from Media Foundation MFTs so every access
/// unit starts with a single AUD (`00 00 00 01 09 10`) and every IDR frame is
/// preceded by SPS + PPS parameter sets, matching `lan-host/internal/capture/h264.go`.
#[derive(Default)]
pub struct AnnexBFormatter {
    sps: Vec<u8>,
    pps: Vec<u8>,
}

impl AnnexBFormatter {
    pub fn format_access_unit(&mut self, raw: &[u8], out: &mut Vec<u8>) -> bool {
        out.clear();
        if raw.is_empty() || raw.len() > MAX_RAW_SAMPLE_BYTES {
            return false;
        }
        let nals = split_annex_b_nals(raw);
        if nals.is_empty() {
            return false;
        }
        let mut has_picture = false;
        let mut has_idr = false;
        let mut has_sps = false;
        let mut has_pps = false;

        for nal in &nals {
            if nal.is_empty() || (nal[0] & 0x80) != 0 {
                continue;
            }
            match nal[0] & 31 {
                7 => {
                    if nal.len() <= 4096 {
                        self.sps.clear();
                        self.sps.extend_from_slice(nal);
                        has_sps = true;
                    }
                }
                8 => {
                    if nal.len() <= 4096 {
                        self.pps.clear();
                        self.pps.extend_from_slice(nal);
                        has_pps = true;
                    }
                }
                5 => {
                    has_idr = true;
                    has_picture = true;
                }
                1 => {
                    has_picture = true;
                }
                _ => {}
            }
        }
        if !has_picture {
            return false;
        }

        // Canonical single AUD per Access Unit (primary_pic_type = 0/all).
        out.extend_from_slice(&[0, 0, 0, 1, 9, 0x10]);

        if has_idr && (!has_sps || !has_pps) && !self.sps.is_empty() && !self.pps.is_empty() {
            if !has_sps {
                if out.len().saturating_add(4 + self.sps.len()) > MAX_ACCESS_UNIT_BYTES {
                    out.clear();
                    return false;
                }
                out.extend_from_slice(&[0, 0, 0, 1]);
                out.extend_from_slice(&self.sps);
            }
            if !has_pps {
                if out.len().saturating_add(4 + self.pps.len()) > MAX_ACCESS_UNIT_BYTES {
                    out.clear();
                    return false;
                }
                out.extend_from_slice(&[0, 0, 0, 1]);
                out.extend_from_slice(&self.pps);
            }
        }

        for nal in nals {
            if nal.is_empty() || (nal[0] & 0x80) != 0 {
                continue;
            }
            let kind = nal[0] & 31;
            // Drop any MFT-emitted AUDs (we already emitted one) and unsupported NAL types.
            if !matches!(kind, 1 | 5 | 6 | 7 | 8 | 10 | 11 | 12) {
                continue;
            }
            if out.len().saturating_add(4 + nal.len()) > MAX_ACCESS_UNIT_BYTES {
                out.clear();
                return false;
            }
            out.extend_from_slice(&[0, 0, 0, 1]);
            out.extend_from_slice(nal);
        }
        true
    }
}

pub fn split_annex_b_nals(data: &[u8]) -> Vec<&[u8]> {
    let mut starts = Vec::new();
    let mut i = 0;
    while i + 3 <= data.len() {
        if data[i] == 0 && data[i + 1] == 0 {
            if data[i + 2] == 1 {
                starts.push((i, i + 3));
                i += 3;
                continue;
            } else if i + 4 <= data.len() && data[i + 2] == 0 && data[i + 3] == 1 {
                starts.push((i, i + 4));
                i += 4;
                continue;
            }
        }
        i += 1;
    }
    let mut out = Vec::with_capacity(starts.len());
    for idx in 0..starts.len() {
        let payload_start = starts[idx].1;
        let payload_end = if idx + 1 < starts.len() {
            starts[idx + 1].0
        } else {
            data.len()
        };
        let mut slice = &data[payload_start..payload_end];
        while slice.last() == Some(&0) {
            slice = &slice[..slice.len() - 1];
        }
        if !slice.is_empty() {
            out.push(slice);
        }
    }
    out
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn fit_even_dimensions_preserves_aspect_without_upscaling() {
        assert_eq!(fit_even_dimensions(2560, 1600, 1280, 720), (1152, 720));
        assert_eq!(fit_even_dimensions(2560, 1600, 1920, 1080), (1728, 1080));
        assert_eq!(fit_even_dimensions(1920, 1080, 1280, 720), (1280, 720));
        assert_eq!(fit_even_dimensions(1024, 768, 1920, 1080), (1024, 768));
        assert_eq!(fit_even_dimensions(1366, 768, 1280, 720), (1280, 718));
        assert_eq!(fit_even_dimensions(1080, 1920, 1280, 720), (404, 720));
    }

    #[test]
    fn parse_args_validates_bounds() {
        let parsed = parse_args([
            "--width", "2560",
            "--height", "1440",
            "--fps", "120",
            "--bitrate", "30000",
            "--level", "52",
            "--mode", "hardware",
            "--test-pattern",
            "--frames", "12",
            "--no-cursor",
            "--prefer-gdi",
        ])
        .expect("valid args");
        assert_eq!(parsed.max_width, 2560);
        assert_eq!(parsed.max_height, 1440);
        assert_eq!(parsed.fps, 120);
        assert_eq!(parsed.bitrate_kbps, 30000);
        assert_eq!(parsed.level, 52);
        assert_eq!(parsed.mode, EncoderMode::Hardware);
        assert!(parsed.test_pattern);
        assert_eq!(parsed.max_frames, 12);
        assert!(!parsed.draw_mouse);
        assert!(parsed.prefer_gdi);

        assert!(parse_args(["--width", "1281"]).is_err());
        assert!(parse_args(["--width", "3842"]).is_err());
        assert!(parse_args(["--fps", "0"]).is_err());
        assert!(parse_args(["--fps", "121"]).is_err());
        assert!(parse_args(["--bitrate", "40001"]).is_err());
        assert!(parse_args(["--mode", "invalid"]).is_err());
        assert!(parse_args(["--unknown"]).is_err());
    }

    #[test]
    fn annex_b_formatter_dedups_aud_and_repeats_sps_pps_on_idr() {
        let mut fmt = AnnexBFormatter::default();
        let mut out = Vec::new();

        // First IDR includes duplicate AUD + SPS + PPS + IDR.
        let frame1 = [
            0, 0, 0, 1, 9, 0x10,
            0, 0, 1, 9, 0x30,
            0, 0, 0, 1, 0x67, 0x42, 0xc0, 0x20,
            0, 0, 0, 1, 0x68, 0xce, 0x3c, 0x80,
            0, 0, 1, 0x65, 0x88, 0x84,
        ];
        assert!(fmt.format_access_unit(&frame1, &mut out));
        let nals1 = split_annex_b_nals(&out);
        let kinds1: Vec<u8> = nals1.iter().map(|n| n[0] & 31).collect();
        assert_eq!(kinds1, vec![9, 7, 8, 5]);

        // Second IDR omits SPS/PPS: formatter must inject cached SPS/PPS before IDR.
        let frame2 = [0, 0, 0, 1, 0x65, 0x99, 0xaa];
        assert!(fmt.format_access_unit(&frame2, &mut out));
        let nals2 = split_annex_b_nals(&out);
        let kinds2: Vec<u8> = nals2.iter().map(|n| n[0] & 31).collect();
        assert_eq!(kinds2, vec![9, 7, 8, 5]);

        // P-frame gets single AUD + slice.
        let frame3 = [0, 0, 1, 0x41, 0x11, 0x22];
        assert!(fmt.format_access_unit(&frame3, &mut out));
        let nals3 = split_annex_b_nals(&out);
        let kinds3: Vec<u8> = nals3.iter().map(|n| n[0] & 31).collect();
        assert_eq!(kinds3, vec![9, 1]);

        // Non-picture metadata-only sample is skipped.
        let meta_only = [0, 0, 0, 1, 0x67, 0x42, 0xc0, 0x20];
        assert!(!fmt.format_access_unit(&meta_only, &mut out));

        // Oversized access unit is rejected cleanly without unbounded growth.
        let mut oversized = vec![0xAAu8; MAX_ACCESS_UNIT_BYTES + 16];
        oversized[..5].copy_from_slice(&[0, 0, 0, 1, 0x41]);
        assert!(!fmt.format_access_unit(&oversized, &mut out));
        assert!(out.is_empty());

        // Oversized raw sample is rejected before scanning NALs.
        let mut oversized_raw = vec![0xAAu8; MAX_RAW_SAMPLE_BYTES + 1];
        oversized_raw[..5].copy_from_slice(&[0, 0, 0, 1, 0x41]);
        assert!(!fmt.format_access_unit(&oversized_raw, &mut out));
        assert!(out.is_empty());
    }
}
