#![cfg(windows)]

use std::ffi::c_void;
use std::io::Write;
use std::ptr;
use std::time::{Duration, Instant};

use crate::winapi_com::*;
use crate::{fit_even_dimensions, AnnexBFormatter, CaptureArgs, EncoderMode};

const NV12_RING_SIZE: usize = 4;

fn hr_err(step: &str, hr: HRESULT) -> String {
    format!("{step} failed: HRESULT 0x{:08X}", hr as u32)
}

// ============================================================================
// COM vtable helpers (indices verified against Windows SDK 10.0.26100.0)
// ============================================================================

unsafe fn dxgi_factory_enum_adapters1(factory: &ComPtr, idx: u32) -> Result<ComPtr, HRESULT> {
    let f: extern "system" fn(*mut c_void, u32, *mut *mut c_void) -> HRESULT =
        std::mem::transmute(*factory.vtable().add(12));
    let mut out = ptr::null_mut();
    let hr = f(factory.as_ptr(), idx, &mut out);
    if succeeded(hr) && !out.is_null() {
        Ok(ComPtr::from_raw(out).unwrap())
    } else {
        Err(hr)
    }
}

unsafe fn dxgi_adapter_enum_outputs(adapter: &ComPtr, idx: u32) -> Result<ComPtr, HRESULT> {
    let f: extern "system" fn(*mut c_void, u32, *mut *mut c_void) -> HRESULT =
        std::mem::transmute(*adapter.vtable().add(7));
    let mut out = ptr::null_mut();
    let hr = f(adapter.as_ptr(), idx, &mut out);
    if succeeded(hr) && !out.is_null() {
        Ok(ComPtr::from_raw(out).unwrap())
    } else {
        Err(hr)
    }
}

unsafe fn dxgi_output_get_desc(output: &ComPtr) -> Result<DXGI_OUTPUT_DESC, HRESULT> {
    let f: extern "system" fn(*mut c_void, *mut DXGI_OUTPUT_DESC) -> HRESULT =
        std::mem::transmute(*output.vtable().add(7));
    let mut desc: DXGI_OUTPUT_DESC = std::mem::zeroed();
    let hr = f(output.as_ptr(), &mut desc);
    if succeeded(hr) { Ok(desc) } else { Err(hr) }
}

unsafe fn dxgi_output1_duplicate(output1: &ComPtr, device: &ComPtr) -> Result<ComPtr, HRESULT> {
    let f: extern "system" fn(*mut c_void, *mut c_void, *mut *mut c_void) -> HRESULT =
        std::mem::transmute(*output1.vtable().add(22));
    let mut out = ptr::null_mut();
    let hr = f(output1.as_ptr(), device.as_ptr(), &mut out);
    if succeeded(hr) && !out.is_null() {
        Ok(ComPtr::from_raw(out).unwrap())
    } else {
        Err(hr)
    }
}

unsafe fn dxgi_dupl_acquire(
    dupl: &ComPtr,
    timeout_ms: u32,
) -> Result<(DXGI_OUTDUPL_FRAME_INFO, ComPtr), HRESULT> {
    let f: extern "system" fn(
        *mut c_void,
        u32,
        *mut DXGI_OUTDUPL_FRAME_INFO,
        *mut *mut c_void,
    ) -> HRESULT = std::mem::transmute(*dupl.vtable().add(8));
    let mut info = DXGI_OUTDUPL_FRAME_INFO::default();
    let mut resource = ptr::null_mut();
    let hr = f(dupl.as_ptr(), timeout_ms, &mut info, &mut resource);
    if succeeded(hr) && !resource.is_null() {
        Ok((info, ComPtr::from_raw(resource).unwrap()))
    } else {
        Err(hr)
    }
}

unsafe fn dxgi_dupl_release_frame(dupl: &ComPtr) {
    let f: extern "system" fn(*mut c_void) -> HRESULT =
        std::mem::transmute(*dupl.vtable().add(14));
    let _ = f(dupl.as_ptr());
}

unsafe fn dxgi_surface1_get_dc(surface: &ComPtr, discard: bool) -> Result<HDC, HRESULT> {
    let f: extern "system" fn(*mut c_void, BOOL, *mut HDC) -> HRESULT =
        std::mem::transmute(*surface.vtable().add(11));
    let mut hdc = ptr::null_mut();
    let hr = f(surface.as_ptr(), if discard { 1 } else { 0 }, &mut hdc);
    if succeeded(hr) && !hdc.is_null() { Ok(hdc) } else { Err(hr) }
}

unsafe fn dxgi_surface1_release_dc(surface: &ComPtr) {
    let f: extern "system" fn(*mut c_void, *const RECT) -> HRESULT =
        std::mem::transmute(*surface.vtable().add(12));
    let _ = f(surface.as_ptr(), ptr::null());
}

unsafe fn d3d11_set_multithread_protected(mt: &ComPtr, enable: bool) {
    let f: extern "system" fn(*mut c_void, BOOL) -> BOOL =
        std::mem::transmute(*mt.vtable().add(5));
    let _ = f(mt.as_ptr(), if enable { 1 } else { 0 });
}

unsafe fn d3d11_create_texture2d(
    device: &ComPtr,
    desc: &D3D11_TEXTURE2D_DESC,
) -> Result<ComPtr, HRESULT> {
    let f: extern "system" fn(
        *mut c_void,
        *const D3D11_TEXTURE2D_DESC,
        *const c_void,
        *mut *mut c_void,
    ) -> HRESULT = std::mem::transmute(*device.vtable().add(5));
    let mut out = ptr::null_mut();
    let hr = f(device.as_ptr(), desc, ptr::null(), &mut out);
    if succeeded(hr) && !out.is_null() {
        Ok(ComPtr::from_raw(out).unwrap())
    } else {
        Err(hr)
    }
}

unsafe fn d3d11_ctx_copy_resource(ctx: &ComPtr, dst: &ComPtr, src: &ComPtr) {
    let f: extern "system" fn(*mut c_void, *mut c_void, *mut c_void) =
        std::mem::transmute(*ctx.vtable().add(47));
    f(ctx.as_ptr(), dst.as_ptr(), src.as_ptr());
}

unsafe fn d3d11_ctx_flush(ctx: &ComPtr) {
    let f: extern "system" fn(*mut c_void) = std::mem::transmute(*ctx.vtable().add(111));
    f(ctx.as_ptr());
}

unsafe fn d3d11_ctx_map(
    ctx: &ComPtr,
    res: &ComPtr,
    map_type: u32,
) -> Result<D3D11_MAPPED_SUBRESOURCE, HRESULT> {
    let f: extern "system" fn(
        *mut c_void,
        *mut c_void,
        u32,
        u32,
        u32,
        *mut D3D11_MAPPED_SUBRESOURCE,
    ) -> HRESULT = std::mem::transmute(*ctx.vtable().add(14));
    let mut mapped = D3D11_MAPPED_SUBRESOURCE::default();
    let hr = f(ctx.as_ptr(), res.as_ptr(), 0, map_type, 0, &mut mapped);
    if succeeded(hr) { Ok(mapped) } else { Err(hr) }
}

unsafe fn d3d11_ctx_unmap(ctx: &ComPtr, res: &ComPtr) {
    let f: extern "system" fn(*mut c_void, *mut c_void, u32) =
        std::mem::transmute(*ctx.vtable().add(15));
    f(ctx.as_ptr(), res.as_ptr(), 0);
}

unsafe fn d3d11_video_create_enumerator(
    vdev: &ComPtr,
    desc: &D3D11_VIDEO_PROCESSOR_CONTENT_DESC,
) -> Result<ComPtr, HRESULT> {
    let f: extern "system" fn(
        *mut c_void,
        *const D3D11_VIDEO_PROCESSOR_CONTENT_DESC,
        *mut *mut c_void,
    ) -> HRESULT = std::mem::transmute(*vdev.vtable().add(10));
    let mut out = ptr::null_mut();
    let hr = f(vdev.as_ptr(), desc, &mut out);
    if succeeded(hr) && !out.is_null() {
        Ok(ComPtr::from_raw(out).unwrap())
    } else {
        Err(hr)
    }
}

unsafe fn d3d11_video_create_processor(
    vdev: &ComPtr,
    enumerator: &ComPtr,
) -> Result<ComPtr, HRESULT> {
    let f: extern "system" fn(*mut c_void, *mut c_void, u32, *mut *mut c_void) -> HRESULT =
        std::mem::transmute(*vdev.vtable().add(4));
    let mut out = ptr::null_mut();
    let hr = f(vdev.as_ptr(), enumerator.as_ptr(), 0, &mut out);
    if succeeded(hr) && !out.is_null() {
        Ok(ComPtr::from_raw(out).unwrap())
    } else {
        Err(hr)
    }
}

unsafe fn d3d11_video_create_input_view(
    vdev: &ComPtr,
    tex: &ComPtr,
    enumerator: &ComPtr,
    desc: &D3D11_VIDEO_PROCESSOR_INPUT_VIEW_DESC,
) -> Result<ComPtr, HRESULT> {
    let f: extern "system" fn(
        *mut c_void,
        *mut c_void,
        *mut c_void,
        *const D3D11_VIDEO_PROCESSOR_INPUT_VIEW_DESC,
        *mut *mut c_void,
    ) -> HRESULT = std::mem::transmute(*vdev.vtable().add(8));
    let mut out = ptr::null_mut();
    let hr = f(vdev.as_ptr(), tex.as_ptr(), enumerator.as_ptr(), desc, &mut out);
    if succeeded(hr) && !out.is_null() {
        Ok(ComPtr::from_raw(out).unwrap())
    } else {
        Err(hr)
    }
}

unsafe fn d3d11_video_create_output_view(
    vdev: &ComPtr,
    tex: &ComPtr,
    enumerator: &ComPtr,
    desc: &D3D11_VIDEO_PROCESSOR_OUTPUT_VIEW_DESC,
) -> Result<ComPtr, HRESULT> {
    let f: extern "system" fn(
        *mut c_void,
        *mut c_void,
        *mut c_void,
        *const D3D11_VIDEO_PROCESSOR_OUTPUT_VIEW_DESC,
        *mut *mut c_void,
    ) -> HRESULT = std::mem::transmute(*vdev.vtable().add(9));
    let mut out = ptr::null_mut();
    let hr = f(vdev.as_ptr(), tex.as_ptr(), enumerator.as_ptr(), desc, &mut out);
    if succeeded(hr) && !out.is_null() {
        Ok(ComPtr::from_raw(out).unwrap())
    } else {
        Err(hr)
    }
}

unsafe fn d3d11_vctx_set_output_target_rect(vctx: &ComPtr, vp: &ComPtr, rect: &RECT) {
    let f: extern "system" fn(*mut c_void, *mut c_void, BOOL, *const RECT) =
        std::mem::transmute(*vctx.vtable().add(13));
    f(vctx.as_ptr(), vp.as_ptr(), 1, rect);
}

unsafe fn d3d11_vctx_set_stream_frame_format(vctx: &ComPtr, vp: &ComPtr, fmt: u32) {
    let f: extern "system" fn(*mut c_void, *mut c_void, u32, u32) =
        std::mem::transmute(*vctx.vtable().add(27));
    f(vctx.as_ptr(), vp.as_ptr(), 0, fmt);
}

unsafe fn d3d11_vctx_set_stream_source_rect(vctx: &ComPtr, vp: &ComPtr, rect: &RECT) {
    let f: extern "system" fn(*mut c_void, *mut c_void, u32, BOOL, *const RECT) =
        std::mem::transmute(*vctx.vtable().add(30));
    f(vctx.as_ptr(), vp.as_ptr(), 0, 1, rect);
}

unsafe fn d3d11_vctx_set_stream_dest_rect(vctx: &ComPtr, vp: &ComPtr, rect: &RECT) {
    let f: extern "system" fn(*mut c_void, *mut c_void, u32, BOOL, *const RECT) =
        std::mem::transmute(*vctx.vtable().add(31));
    f(vctx.as_ptr(), vp.as_ptr(), 0, 1, rect);
}

unsafe fn d3d11_vctx_set_stream_auto_proc(vctx: &ComPtr, vp: &ComPtr, enable: bool) {
    let f: extern "system" fn(*mut c_void, *mut c_void, u32, BOOL) =
        std::mem::transmute(*vctx.vtable().add(37));
    f(vctx.as_ptr(), vp.as_ptr(), 0, if enable { 1 } else { 0 });
}

unsafe fn d3d11_vctx_blt(
    vctx: &ComPtr,
    vp: &ComPtr,
    out_view: &ComPtr,
    frame_idx: u32,
    stream: &D3D11_VIDEO_PROCESSOR_STREAM,
) -> HRESULT {
    let f: extern "system" fn(
        *mut c_void,
        *mut c_void,
        *mut c_void,
        u32,
        u32,
        *const D3D11_VIDEO_PROCESSOR_STREAM,
    ) -> HRESULT = std::mem::transmute(*vctx.vtable().add(53));
    f(vctx.as_ptr(), vp.as_ptr(), out_view.as_ptr(), frame_idx, 1, stream)
}

// IMFAttributes helpers (shared by IMFMediaType, IMFAttributes, IMFSample, IMFActivate)
unsafe fn mf_attr_get_u32(attrs: &ComPtr, key: &GUID) -> Result<u32, HRESULT> {
    let f: extern "system" fn(*mut c_void, *const GUID, *mut u32) -> HRESULT =
        std::mem::transmute(*attrs.vtable().add(7));
    let mut v = 0u32;
    let hr = f(attrs.as_ptr(), key, &mut v);
    if succeeded(hr) { Ok(v) } else { Err(hr) }
}

unsafe fn mf_attr_set_u32(attrs: &ComPtr, key: &GUID, val: u32) -> HRESULT {
    let f: extern "system" fn(*mut c_void, *const GUID, u32) -> HRESULT =
        std::mem::transmute(*attrs.vtable().add(21));
    f(attrs.as_ptr(), key, val)
}

unsafe fn mf_attr_set_u64(attrs: &ComPtr, key: &GUID, val: u64) -> HRESULT {
    let f: extern "system" fn(*mut c_void, *const GUID, u64) -> HRESULT =
        std::mem::transmute(*attrs.vtable().add(22));
    f(attrs.as_ptr(), key, val)
}

unsafe fn mf_attr_set_guid(attrs: &ComPtr, key: &GUID, val: &GUID) -> HRESULT {
    let f: extern "system" fn(*mut c_void, *const GUID, *const GUID) -> HRESULT =
        std::mem::transmute(*attrs.vtable().add(24));
    f(attrs.as_ptr(), key, val)
}

unsafe fn mf_activate_object(activate: &ComPtr, iid: &GUID) -> Result<ComPtr, HRESULT> {
    let f: extern "system" fn(*mut c_void, *const GUID, *mut *mut c_void) -> HRESULT =
        std::mem::transmute(*activate.vtable().add(33));
    let mut out = ptr::null_mut();
    let hr = f(activate.as_ptr(), iid, &mut out);
    if succeeded(hr) && !out.is_null() {
        Ok(ComPtr::from_raw(out).unwrap())
    } else {
        Err(hr)
    }
}

unsafe fn mf_dxgi_mgr_reset_device(mgr: &ComPtr, dev: &ComPtr, token: u32) -> HRESULT {
    let f: extern "system" fn(*mut c_void, *mut c_void, u32) -> HRESULT =
        std::mem::transmute(*mgr.vtable().add(7));
    f(mgr.as_ptr(), dev.as_ptr(), token)
}

unsafe fn mft_get_stream_ids(mft: &ComPtr) -> (u32, u32) {
    let f: extern "system" fn(*mut c_void, u32, *mut u32, u32, *mut u32) -> HRESULT =
        std::mem::transmute(*mft.vtable().add(5));
    let mut in_id = 0u32;
    let mut out_id = 0u32;
    let hr = f(mft.as_ptr(), 1, &mut in_id, 1, &mut out_id);
    if succeeded(hr) { (in_id, out_id) } else { (0, 0) }
}

unsafe fn mft_get_output_stream_info(
    mft: &ComPtr,
    out_id: u32,
) -> Result<MFT_OUTPUT_STREAM_INFO, HRESULT> {
    let f: extern "system" fn(*mut c_void, u32, *mut MFT_OUTPUT_STREAM_INFO) -> HRESULT =
        std::mem::transmute(*mft.vtable().add(7));
    let mut info = MFT_OUTPUT_STREAM_INFO::default();
    let hr = f(mft.as_ptr(), out_id, &mut info);
    if succeeded(hr) { Ok(info) } else { Err(hr) }
}

unsafe fn mft_get_attributes(mft: &ComPtr) -> Result<ComPtr, HRESULT> {
    let f: extern "system" fn(*mut c_void, *mut *mut c_void) -> HRESULT =
        std::mem::transmute(*mft.vtable().add(8));
    let mut out = ptr::null_mut();
    let hr = f(mft.as_ptr(), &mut out);
    if succeeded(hr) && !out.is_null() {
        Ok(ComPtr::from_raw(out).unwrap())
    } else {
        Err(hr)
    }
}

unsafe fn mft_get_output_available_type(
    mft: &ComPtr,
    out_id: u32,
    idx: u32,
) -> Result<ComPtr, HRESULT> {
    let f: extern "system" fn(*mut c_void, u32, u32, *mut *mut c_void) -> HRESULT =
        std::mem::transmute(*mft.vtable().add(14));
    let mut out = ptr::null_mut();
    let hr = f(mft.as_ptr(), out_id, idx, &mut out);
    if succeeded(hr) && !out.is_null() {
        Ok(ComPtr::from_raw(out).unwrap())
    } else {
        Err(hr)
    }
}

unsafe fn mft_set_input_type(mft: &ComPtr, in_id: u32, mt: &ComPtr) -> HRESULT {
    let f: extern "system" fn(*mut c_void, u32, *mut c_void, u32) -> HRESULT =
        std::mem::transmute(*mft.vtable().add(15));
    f(mft.as_ptr(), in_id, mt.as_ptr(), 0)
}

unsafe fn mft_set_output_type(mft: &ComPtr, out_id: u32, mt: &ComPtr) -> HRESULT {
    let f: extern "system" fn(*mut c_void, u32, *mut c_void, u32) -> HRESULT =
        std::mem::transmute(*mft.vtable().add(16));
    f(mft.as_ptr(), out_id, mt.as_ptr(), 0)
}

unsafe fn mft_process_message(mft: &ComPtr, msg: u32, param: usize) -> HRESULT {
    let f: extern "system" fn(*mut c_void, u32, usize) -> HRESULT =
        std::mem::transmute(*mft.vtable().add(23));
    f(mft.as_ptr(), msg, param)
}

unsafe fn mft_process_input(mft: &ComPtr, in_id: u32, sample: &ComPtr) -> HRESULT {
    let f: extern "system" fn(*mut c_void, u32, *mut c_void, u32) -> HRESULT =
        std::mem::transmute(*mft.vtable().add(24));
    f(mft.as_ptr(), in_id, sample.as_ptr(), 0)
}

unsafe fn mft_process_output(
    mft: &ComPtr,
    buf: &mut MFT_OUTPUT_DATA_BUFFER,
    status: &mut u32,
) -> HRESULT {
    let f: extern "system" fn(
        *mut c_void,
        u32,
        u32,
        *mut MFT_OUTPUT_DATA_BUFFER,
        *mut u32,
    ) -> HRESULT = std::mem::transmute(*mft.vtable().add(25));
    f(mft.as_ptr(), 0, 1, buf, status)
}

unsafe fn mf_event_gen_get_event(gen: &ComPtr, flags: u32) -> Result<ComPtr, HRESULT> {
    let f: extern "system" fn(*mut c_void, u32, *mut *mut c_void) -> HRESULT =
        std::mem::transmute(*gen.vtable().add(3));
    let mut out = ptr::null_mut();
    let hr = f(gen.as_ptr(), flags, &mut out);
    if succeeded(hr) && !out.is_null() {
        Ok(ComPtr::from_raw(out).unwrap())
    } else {
        Err(hr)
    }
}

unsafe fn mf_event_get_type(ev: &ComPtr) -> Result<u32, HRESULT> {
    let f: extern "system" fn(*mut c_void, *mut u32) -> HRESULT =
        std::mem::transmute(*ev.vtable().add(33));
    let mut ty = 0u32;
    let hr = f(ev.as_ptr(), &mut ty);
    if succeeded(hr) { Ok(ty) } else { Err(hr) }
}

unsafe fn mf_sample_set_time(sample: &ComPtr, hns: i64) -> HRESULT {
    let f: extern "system" fn(*mut c_void, i64) -> HRESULT =
        std::mem::transmute(*sample.vtable().add(36));
    f(sample.as_ptr(), hns)
}

unsafe fn mf_sample_set_duration(sample: &ComPtr, hns: i64) -> HRESULT {
    let f: extern "system" fn(*mut c_void, i64) -> HRESULT =
        std::mem::transmute(*sample.vtable().add(38));
    f(sample.as_ptr(), hns)
}

unsafe fn mf_sample_convert_contiguous(sample: &ComPtr) -> Result<ComPtr, HRESULT> {
    let f: extern "system" fn(*mut c_void, *mut *mut c_void) -> HRESULT =
        std::mem::transmute(*sample.vtable().add(41));
    let mut out = ptr::null_mut();
    let hr = f(sample.as_ptr(), &mut out);
    if succeeded(hr) && !out.is_null() {
        Ok(ComPtr::from_raw(out).unwrap())
    } else {
        Err(hr)
    }
}

unsafe fn mf_sample_add_buffer(sample: &ComPtr, buf: &ComPtr) -> HRESULT {
    let f: extern "system" fn(*mut c_void, *mut c_void) -> HRESULT =
        std::mem::transmute(*sample.vtable().add(42));
    f(sample.as_ptr(), buf.as_ptr())
}

unsafe fn mf_buffer_lock(buf: &ComPtr) -> Result<(*mut u8, u32, u32), HRESULT> {
    let f: extern "system" fn(*mut c_void, *mut *mut u8, *mut u32, *mut u32) -> HRESULT =
        std::mem::transmute(*buf.vtable().add(3));
    let mut data = ptr::null_mut();
    let mut max_len = 0u32;
    let mut cur_len = 0u32;
    let hr = f(buf.as_ptr(), &mut data, &mut max_len, &mut cur_len);
    if succeeded(hr) && !data.is_null() {
        Ok((data, max_len, cur_len))
    } else {
        Err(hr)
    }
}

unsafe fn mf_buffer_unlock(buf: &ComPtr) {
    let f: extern "system" fn(*mut c_void) -> HRESULT =
        std::mem::transmute(*buf.vtable().add(4));
    let _ = f(buf.as_ptr());
}

unsafe fn mf_buffer_set_current_length(buf: &ComPtr, len: u32) -> HRESULT {
    let f: extern "system" fn(*mut c_void, u32) -> HRESULT =
        std::mem::transmute(*buf.vtable().add(6));
    f(buf.as_ptr(), len)
}

unsafe fn codec_api_set_value(api: &ComPtr, guid: &GUID, val: &VARIANT) -> HRESULT {
    let f: extern "system" fn(*mut c_void, *const GUID, *const VARIANT) -> HRESULT =
        std::mem::transmute(*api.vtable().add(9));
    f(api.as_ptr(), guid, val)
}

// ============================================================================
// RAII Guards
// ============================================================================

struct ComRuntime {
    mf_started: bool,
    co_inited: bool,
    mf_shutdown: FnMFShutdown,
}

impl ComRuntime {
    fn init(libs: &DynLibs) -> Result<Self, String> {
        let co_hr = unsafe { CoInitializeEx(ptr::null_mut(), COINIT_MULTITHREADED) };
        let co_inited = succeeded(co_hr);
        let mf_hr = unsafe { (libs.mf_startup)(MF_VERSION, MFSTARTUP_LITE) };
        if !succeeded(mf_hr) {
            if co_inited {
                unsafe { CoUninitialize() };
            }
            return Err(hr_err("MFStartup", mf_hr));
        }
        Ok(Self {
            mf_started: true,
            co_inited,
            mf_shutdown: libs.mf_shutdown,
        })
    }
}

impl Drop for ComRuntime {
    fn drop(&mut self) {
        if self.mf_started {
            unsafe { (self.mf_shutdown)() };
        }
        if self.co_inited {
            unsafe { CoUninitialize() };
        }
    }
}

struct TimerPeriodGuard;

impl TimerPeriodGuard {
    fn new() -> Self {
        unsafe { timeBeginPeriod(1) };
        Self
    }
}

impl Drop for TimerPeriodGuard {
    fn drop(&mut self) {
        unsafe { timeEndPeriod(1) };
    }
}

// ============================================================================
// Primary Display Discovery + D3D11 Device
// ============================================================================

struct PrimaryDisplay {
    adapter: Option<ComPtr>,
    output1: Option<ComPtr>,
    rect: RECT,
    width: u32,
    height: u32,
}

fn find_primary_display(libs: &DynLibs, test_pattern: bool, max_w: u32, max_h: u32) -> Result<PrimaryDisplay, String> {
    if test_pattern {
        return Ok(PrimaryDisplay {
            adapter: None,
            output1: None,
            rect: RECT { left: 0, top: 0, right: max_w as i32, bottom: max_h as i32 },
            width: max_w,
            height: max_h,
        });
    }

    let mut factory_raw = ptr::null_mut();
    let hr = unsafe { (libs.create_dxgi_factory1)(&IID_IDXGIFACTORY1, &mut factory_raw) };
    if !succeeded(hr) || factory_raw.is_null() {
        return Err(hr_err("CreateDXGIFactory1", hr));
    }
    let factory = unsafe { ComPtr::from_raw(factory_raw).unwrap() };

    let mut fallback_attached: Option<PrimaryDisplay> = None;
    for a_idx in 0..16 {
        let adapter = match unsafe { dxgi_factory_enum_adapters1(&factory, a_idx) } {
            Ok(a) => a,
            Err(DXGI_ERROR_NOT_FOUND) => break,
            Err(_) => continue,
        };
        for o_idx in 0..16 {
            let output = match unsafe { dxgi_adapter_enum_outputs(&adapter, o_idx) } {
                Ok(o) => o,
                Err(DXGI_ERROR_NOT_FOUND) => break,
                Err(_) => continue,
            };
            let desc = match unsafe { dxgi_output_get_desc(&output) } {
                Ok(d) => d,
                Err(_) => continue,
            };
            if desc.attached_to_desktop == 0 {
                continue;
            }
            let r = desc.desktop_coordinates;
            let w = (r.right - r.left).max(0) as u32;
            let h = (r.bottom - r.top).max(0) as u32;
            if w == 0 || h == 0 {
                continue;
            }
            let output1 = unsafe { output.query_interface(&IID_IDXGIOUTPUT1).ok() };
            let is_primary = r.left <= 0 && r.right > 0 && r.top <= 0 && r.bottom > 0;
            if is_primary {
                return Ok(PrimaryDisplay {
                    adapter: Some(adapter),
                    output1,
                    rect: r,
                    width: w,
                    height: h,
                });
            }
            if fallback_attached.is_none() {
                // Re-enumerate the same adapter so we own an independent reference.
                if let Ok(a_copy) = unsafe { dxgi_factory_enum_adapters1(&factory, a_idx) } {
                    fallback_attached = Some(PrimaryDisplay {
                        adapter: Some(a_copy),
                        output1,
                        rect: r,
                        width: w,
                        height: h,
                    });
                }
            }
        }
    }

    if let Some(fb) = fallback_attached {
        return Ok(fb);
    }

    // Headless or Winlogon without DXGI output: use GDI primary metrics.
    let gdi_w = unsafe { GetSystemMetrics(SM_CXSCREEN) }.max(0) as u32;
    let gdi_h = unsafe { GetSystemMetrics(SM_CYSCREEN) }.max(0) as u32;
    if gdi_w == 0 || gdi_h == 0 {
        return Err("cannot determine primary monitor dimensions".into());
    }
    Ok(PrimaryDisplay {
        adapter: None,
        output1: None,
        rect: RECT { left: 0, top: 0, right: gdi_w as i32, bottom: gdi_h as i32 },
        width: gdi_w,
        height: gdi_h,
    })
}

fn create_d3d11_device(
    libs: &DynLibs,
    adapter: Option<&ComPtr>,
) -> Result<(ComPtr, ComPtr), String> {
    let levels = [D3D_FEATURE_LEVEL_11_1, D3D_FEATURE_LEVEL_11_0];
    let flags_list = [
        D3D11_CREATE_DEVICE_BGRA_SUPPORT | D3D11_CREATE_DEVICE_VIDEO_SUPPORT,
        D3D11_CREATE_DEVICE_BGRA_SUPPORT,
    ];
    let attempts: Vec<(*mut c_void, u32)> = match adapter {
        Some(a) => vec![
            (a.as_ptr(), D3D_DRIVER_TYPE_UNKNOWN),
            (ptr::null_mut(), D3D_DRIVER_TYPE_HARDWARE),
        ],
        None => vec![
            (ptr::null_mut(), D3D_DRIVER_TYPE_HARDWARE),
            (ptr::null_mut(), D3D_DRIVER_TYPE_WARP),
        ],
    };

    let mut last_hr = -1;
    for (ad_ptr, drv_type) in attempts {
        for &flags in &flags_list {
            let mut dev_raw = ptr::null_mut();
            let mut ctx_raw = ptr::null_mut();
            let mut actual_level = 0u32;
            let hr = unsafe {
                (libs.d3d11_create_device)(
                    ad_ptr,
                    drv_type,
                    ptr::null_mut(),
                    flags,
                    levels.as_ptr(),
                    levels.len() as u32,
                    D3D11_SDK_VERSION,
                    &mut dev_raw,
                    &mut actual_level,
                    &mut ctx_raw,
                )
            };
            if succeeded(hr) && !dev_raw.is_null() && !ctx_raw.is_null() {
                let dev = unsafe { ComPtr::from_raw(dev_raw).unwrap() };
                let ctx = unsafe { ComPtr::from_raw(ctx_raw).unwrap() };
                if let Ok(mt) = unsafe { dev.query_interface(&IID_ID3D11MULTITHREAD) } {
                    unsafe { d3d11_set_multithread_protected(&mt, true) };
                }
                return Ok((dev, ctx));
            }
            last_hr = hr;
        }
    }
    Err(hr_err("D3D11CreateDevice", last_hr))
}

// ============================================================================
// GPU BGRA -> NV12 Scaler (ID3D11VideoProcessor)
// ============================================================================

struct GpuScaler {
    vctx: ComPtr,
    processor: ComPtr,
    input_view: ComPtr,
    nv12_textures: Vec<ComPtr>,
    nv12_views: Vec<ComPtr>,
    staging_nv12: Option<ComPtr>,
    out_w: u32,
    out_h: u32,
}

impl GpuScaler {
    fn new(
        device: &ComPtr,
        ctx: &ComPtr,
        composite_bgra: &ComPtr,
        src_w: u32,
        src_h: u32,
        out_w: u32,
        out_h: u32,
        fps: u32,
        need_staging: bool,
    ) -> Result<Self, String> {
        let vdev = unsafe { device.query_interface(&IID_ID3D11VIDEODEVICE) }
            .map_err(|hr| hr_err("QueryInterface(ID3D11VideoDevice)", hr))?;
        let vctx = unsafe { ctx.query_interface(&IID_ID3D11VIDEOCONTEXT) }
            .map_err(|hr| hr_err("QueryInterface(ID3D11VideoContext)", hr))?;

        let content_desc = D3D11_VIDEO_PROCESSOR_CONTENT_DESC {
            input_frame_format: D3D11_VIDEO_FRAME_FORMAT_PROGRESSIVE,
            input_frame_rate: DXGI_RATIONAL { numerator: fps, denominator: 1 },
            input_width: src_w,
            input_height: src_h,
            output_frame_rate: DXGI_RATIONAL { numerator: fps, denominator: 1 },
            output_width: out_w,
            output_height: out_h,
            usage: D3D11_VIDEO_USAGE_PLAYBACK_NORMAL,
        };
        let enumerator = unsafe { d3d11_video_create_enumerator(&vdev, &content_desc) }
            .map_err(|hr| hr_err("CreateVideoProcessorEnumerator", hr))?;
        let processor = unsafe { d3d11_video_create_processor(&vdev, &enumerator) }
            .map_err(|hr| hr_err("CreateVideoProcessor", hr))?;

        let in_desc = D3D11_VIDEO_PROCESSOR_INPUT_VIEW_DESC {
            four_cc: 0,
            view_dimension: D3D11_VPIV_DIMENSION_TEXTURE2D,
            mip_slice: 0,
            array_slice: 0,
        };
        let input_view = unsafe {
            d3d11_video_create_input_view(&vdev, composite_bgra, &enumerator, &in_desc)
        }
        .map_err(|hr| hr_err("CreateVideoProcessorInputView", hr))?;

        let mut nv12_textures = Vec::with_capacity(NV12_RING_SIZE);
        let mut nv12_views = Vec::with_capacity(NV12_RING_SIZE);
        let tex_desc = D3D11_TEXTURE2D_DESC {
            width: out_w,
            height: out_h,
            mip_levels: 1,
            array_size: 1,
            format: DXGI_FORMAT_NV12,
            sample_desc: DXGI_SAMPLE_DESC { count: 1, quality: 0 },
            usage: D3D11_USAGE_DEFAULT,
            bind_flags: D3D11_BIND_RENDER_TARGET | D3D11_BIND_SHADER_RESOURCE,
            cpu_access_flags: 0,
            misc_flags: 0,
        };
        let out_view_desc = D3D11_VIDEO_PROCESSOR_OUTPUT_VIEW_DESC {
            view_dimension: D3D11_VPOV_DIMENSION_TEXTURE2D,
            mip_slice: 0,
            first_array_slice: 0,
            array_size: 1,
        };
        for _ in 0..NV12_RING_SIZE {
            let tex = unsafe { d3d11_create_texture2d(device, &tex_desc) }
                .map_err(|hr| hr_err("CreateTexture2D(NV12)", hr))?;
            let view = unsafe {
                d3d11_video_create_output_view(&vdev, &tex, &enumerator, &out_view_desc)
            }
            .map_err(|hr| hr_err("CreateVideoProcessorOutputView", hr))?;
            nv12_textures.push(tex);
            nv12_views.push(view);
        }

        let staging_nv12 = if need_staging {
            let st_desc = D3D11_TEXTURE2D_DESC {
                width: out_w,
                height: out_h,
                mip_levels: 1,
                array_size: 1,
                format: DXGI_FORMAT_NV12,
                sample_desc: DXGI_SAMPLE_DESC { count: 1, quality: 0 },
                usage: D3D11_USAGE_STAGING,
                bind_flags: 0,
                cpu_access_flags: D3D11_CPU_ACCESS_READ,
                misc_flags: 0,
            };
            Some(
                unsafe { d3d11_create_texture2d(device, &st_desc) }
                    .map_err(|hr| hr_err("CreateTexture2D(NV12 staging)", hr))?,
            )
        } else {
            None
        };

        let src_rect = RECT { left: 0, top: 0, right: src_w as i32, bottom: src_h as i32 };
        let dst_rect = RECT { left: 0, top: 0, right: out_w as i32, bottom: out_h as i32 };
        unsafe {
            d3d11_vctx_set_stream_frame_format(&vctx, &processor, D3D11_VIDEO_FRAME_FORMAT_PROGRESSIVE);
            d3d11_vctx_set_stream_auto_proc(&vctx, &processor, false);
            d3d11_vctx_set_stream_source_rect(&vctx, &processor, &src_rect);
            d3d11_vctx_set_stream_dest_rect(&vctx, &processor, &dst_rect);
            d3d11_vctx_set_output_target_rect(&vctx, &processor, &dst_rect);
        }

        Ok(Self {
            vctx,
            processor,
            input_view,
            nv12_textures,
            nv12_views,
            staging_nv12,
            out_w,
            out_h,
        })
    }

    fn ensure_staging(&mut self, device: &ComPtr) -> Result<(), String> {
        if self.staging_nv12.is_some() {
            return Ok(());
        }
        let st_desc = D3D11_TEXTURE2D_DESC {
            width: self.out_w,
            height: self.out_h,
            mip_levels: 1,
            array_size: 1,
            format: DXGI_FORMAT_NV12,
            sample_desc: DXGI_SAMPLE_DESC { count: 1, quality: 0 },
            usage: D3D11_USAGE_STAGING,
            bind_flags: 0,
            cpu_access_flags: D3D11_CPU_ACCESS_READ,
            misc_flags: 0,
        };
        self.staging_nv12 = Some(
            unsafe { d3d11_create_texture2d(device, &st_desc) }
                .map_err(|hr| hr_err("CreateTexture2D(NV12 staging)", hr))?,
        );
        Ok(())
    }

    fn blit_to_ring(&self, slot: usize, frame_idx: u32) -> Result<&ComPtr, String> {
        let mut stream = D3D11_VIDEO_PROCESSOR_STREAM::default();
        stream.enable = 1;
        stream.p_input_surface = self.input_view.as_ptr();
        let hr = unsafe {
            d3d11_vctx_blt(&self.vctx, &self.processor, &self.nv12_views[slot], frame_idx, &stream)
        };
        if !succeeded(hr) {
            return Err(hr_err("VideoProcessorBlt", hr));
        }
        Ok(&self.nv12_textures[slot])
    }

    fn copy_nv12_to_buffer(&self, ctx: &ComPtr, slot: usize, dst: &mut [u8]) -> Result<(), String> {
        let staging = self.staging_nv12.as_ref().ok_or("NV12 staging texture missing")?;
        unsafe {
            d3d11_ctx_copy_resource(ctx, staging, &self.nv12_textures[slot]);
            let mapped = d3d11_ctx_map(ctx, staging, D3D11_MAP_READ)
                .map_err(|hr| hr_err("Map(NV12 staging)", hr))?;
            let w = self.out_w as usize;
            let h = self.out_h as usize;
            let pitch = mapped.row_pitch as usize;
            if mapped.p_data.is_null() || pitch < w || dst.len() < w * h * 3 / 2 {
                d3d11_ctx_unmap(ctx, staging);
                return Err("NV12 mapped surface pitch or buffer size invalid".into());
            }
            let src_base = mapped.p_data as *const u8;
            // Y plane: h rows of w bytes
            for row in 0..h {
                ptr::copy_nonoverlapping(src_base.add(row * pitch), dst.as_mut_ptr().add(row * w), w);
            }
            // UV plane: h/2 rows of w bytes (interleaved U/V)
            let uv_src = src_base.add(h * pitch);
            let uv_dst = dst.as_mut_ptr().add(h * w);
            for row in 0..(h / 2) {
                ptr::copy_nonoverlapping(uv_src.add(row * pitch), uv_dst.add(row * w), w);
            }
            d3d11_ctx_unmap(ctx, staging);
        }
        Ok(())
    }
}

// ============================================================================
// Frame Source (DXGI Desktop Duplication / GDI->D3D11 / Test Pattern)
// ============================================================================

enum SourceKind {
    Dxgi {
        dupl: ComPtr,
        capture_tex: ComPtr,
        has_frame: bool,
    },
    Gdi,
    TestPattern {
        dynamic_tex: ComPtr,
    },
}

struct FrameSource {
    kind: SourceKind,
    composite_tex: ComPtr,
    composite_surface1: ComPtr,
    rect: RECT,
    src_w: u32,
    src_h: u32,
    draw_mouse: bool,
    output1: Option<ComPtr>,
    device: ComPtr,
    ctx: ComPtr,
    frame_counter: u64,
    cached_cursor: HICON,
    cached_hot_x: i32,
    cached_hot_y: i32,
}

impl FrameSource {
    fn new(
        display: PrimaryDisplay,
        device: ComPtr,
        ctx: ComPtr,
        args: &CaptureArgs,
    ) -> Result<Self, String> {
        let src_w = display.width;
        let src_h = display.height;
        let comp_desc = D3D11_TEXTURE2D_DESC {
            width: src_w,
            height: src_h,
            mip_levels: 1,
            array_size: 1,
            format: DXGI_FORMAT_B8G8R8A8_UNORM,
            sample_desc: DXGI_SAMPLE_DESC { count: 1, quality: 0 },
            usage: D3D11_USAGE_DEFAULT,
            bind_flags: D3D11_BIND_RENDER_TARGET | D3D11_BIND_SHADER_RESOURCE,
            cpu_access_flags: 0,
            misc_flags: D3D11_RESOURCE_MISC_GDI_COMPATIBLE,
        };
        let composite_tex = unsafe { d3d11_create_texture2d(&device, &comp_desc) }
            .map_err(|hr| hr_err("CreateTexture2D(composite BGRA)", hr))?;
        let composite_surface1 = unsafe { composite_tex.query_interface(&IID_IDXGISURFACE1) }
            .map_err(|hr| hr_err("QueryInterface(IDXGISurface1)", hr))?;

        let kind = if args.test_pattern {
            let dyn_desc = D3D11_TEXTURE2D_DESC {
                width: src_w,
                height: src_h,
                mip_levels: 1,
                array_size: 1,
                format: DXGI_FORMAT_B8G8R8A8_UNORM,
                sample_desc: DXGI_SAMPLE_DESC { count: 1, quality: 0 },
                usage: D3D11_USAGE_DYNAMIC,
                bind_flags: D3D11_BIND_SHADER_RESOURCE,
                cpu_access_flags: D3D11_CPU_ACCESS_WRITE,
                misc_flags: 0,
            };
            let dynamic_tex = unsafe { d3d11_create_texture2d(&device, &dyn_desc) }
                .map_err(|hr| hr_err("CreateTexture2D(test pattern)", hr))?;
            SourceKind::TestPattern { dynamic_tex }
        } else if !args.prefer_gdi {
            if let Some(ref o1) = display.output1 {
                match unsafe { dxgi_output1_duplicate(o1, &device) } {
                    Ok(dupl) => {
                        let cap_desc = D3D11_TEXTURE2D_DESC {
                            width: src_w,
                            height: src_h,
                            mip_levels: 1,
                            array_size: 1,
                            format: DXGI_FORMAT_B8G8R8A8_UNORM,
                            sample_desc: DXGI_SAMPLE_DESC { count: 1, quality: 0 },
                            usage: D3D11_USAGE_DEFAULT,
                            bind_flags: D3D11_BIND_SHADER_RESOURCE,
                            cpu_access_flags: 0,
                            misc_flags: 0,
                        };
                        let capture_tex = unsafe { d3d11_create_texture2d(&device, &cap_desc) }
                            .map_err(|hr| hr_err("CreateTexture2D(DXGI capture)", hr))?;
                        SourceKind::Dxgi { dupl, capture_tex, has_frame: false }
                    }
                    Err(hr) => {
                        eprintln!(
                            "native-capture: DuplicateOutput unavailable (0x{:08X}), falling back to GDI->D3D11",
                            hr as u32
                        );
                        SourceKind::Gdi
                    }
                }
            } else {
                SourceKind::Gdi
            }
        } else {
            SourceKind::Gdi
        };

        Ok(Self {
            kind,
            composite_tex,
            composite_surface1,
            rect: display.rect,
            src_w,
            src_h,
            draw_mouse: args.draw_mouse,
            output1: display.output1,
            device,
            ctx,
            frame_counter: 0,
            cached_cursor: ptr::null_mut(),
            cached_hot_x: 0,
            cached_hot_y: 0,
        })
    }

    fn backend_label(&self) -> &'static str {
        match self.kind {
            SourceKind::Dxgi { .. } => "dxgi",
            SourceKind::Gdi => "gdi-d3d11",
            SourceKind::TestPattern { .. } => "test-pattern",
        }
    }

    /// Captures the next frame into `composite_tex`. Returns `Ok(true)` if a frame
    /// is ready in `composite_tex`, or `Ok(false)` on idle timeout before first frame.
    fn acquire_next(&mut self, timeout_ms: u32) -> Result<bool, String> {
        self.frame_counter += 1;
        match &mut self.kind {
            SourceKind::TestPattern { dynamic_tex } => {
                unsafe {
                    let mapped = d3d11_ctx_map(&self.ctx, dynamic_tex, D3D11_MAP_WRITE_DISCARD)
                        .map_err(|hr| hr_err("Map(test pattern)", hr))?;
                    if mapped.p_data.is_null() || (mapped.row_pitch as usize) < (self.src_w as usize) * 4 {
                        d3d11_ctx_unmap(&self.ctx, dynamic_tex);
                        return Err("mapped test pattern surface pitch invalid".into());
                    }
                    render_test_pattern(
                        mapped.p_data as *mut u8,
                        self.src_w,
                        self.src_h,
                        mapped.row_pitch,
                        self.frame_counter,
                    );
                    d3d11_ctx_unmap(&self.ctx, dynamic_tex);
                    d3d11_ctx_copy_resource(&self.ctx, &self.composite_tex, dynamic_tex);
                }
                Ok(true)
            }
            SourceKind::Gdi => {
                self.capture_gdi()?;
                Ok(true)
            }
            SourceKind::Dxgi { dupl, capture_tex, has_frame } => {
                let acquired = unsafe { dxgi_dupl_acquire(dupl, timeout_ms) };
                match acquired {
                    Ok((_info, desktop_res)) => {
                        let desktop_tex = unsafe { desktop_res.query_interface(&IID_ID3D11TEXTURE2D) }
                            .map_err(|hr| hr_err("QueryInterface(DXGI desktop texture)", hr))?;
                        unsafe {
                            d3d11_ctx_copy_resource(&self.ctx, capture_tex, &desktop_tex);
                            drop(desktop_tex);
                            drop(desktop_res);
                            dxgi_dupl_release_frame(dupl);
                            d3d11_ctx_copy_resource(&self.ctx, &self.composite_tex, capture_tex);
                        }
                        *has_frame = true;
                        if self.draw_mouse {
                            self.draw_cursor_overlay();
                        }
                        Ok(true)
                    }
                    Err(DXGI_ERROR_WAIT_TIMEOUT) => {
                        if *has_frame {
                            unsafe {
                                d3d11_ctx_copy_resource(&self.ctx, &self.composite_tex, capture_tex);
                            }
                            if self.draw_mouse {
                                self.draw_cursor_overlay();
                            }
                            Ok(true)
                        } else {
                            // Seed initial frame via GDI if screen is completely static on startup.
                            self.capture_gdi()?;
                            Ok(true)
                        }
                    }
                    Err(DXGI_ERROR_ACCESS_LOST) => {
                        // Desktop switched (e.g. UAC/lock/mode change). Re-check display size:
                        // if dimensions changed, exit cleanly so lan-host re-reads primary mode.
                        if let Some(ref o1) = self.output1 {
                            if let Ok(desc) = unsafe { dxgi_output_get_desc(o1) } {
                                let w = (desc.desktop_coordinates.right - desc.desktop_coordinates.left).max(0) as u32;
                                let h = (desc.desktop_coordinates.bottom - desc.desktop_coordinates.top).max(0) as u32;
                                if w != self.src_w || h != self.src_h {
                                    return Err("desktop resolution changed".into());
                                }
                            }
                            if let Ok(new_dupl) = unsafe { dxgi_output1_duplicate(o1, &self.device) } {
                                *dupl = new_dupl;
                                return Ok(*has_frame);
                            }
                        }
                        // Fallback to GDI->D3D11 instead of terminating stream unnecessarily.
                        self.kind = SourceKind::Gdi;
                        self.capture_gdi()?;
                        Ok(true)
                    }
                    Err(hr) => Err(hr_err("AcquireNextFrame", hr)),
                }
            }
        }
    }

    fn capture_gdi(&self) -> Result<(), String> {
        unsafe {
            let screen_dc = GetDC(ptr::null_mut());
            if screen_dc.is_null() {
                return Err("GetDC(NULL) failed".into());
            }
            let dst_dc = match dxgi_surface1_get_dc(&self.composite_surface1, true) {
                Ok(dc) => dc,
                Err(hr) => {
                    ReleaseDC(ptr::null_mut(), screen_dc);
                    return Err(hr_err("IDXGISurface1::GetDC", hr));
                }
            };
            let ok = BitBlt(
                dst_dc,
                0,
                0,
                self.src_w as i32,
                self.src_h as i32,
                screen_dc,
                self.rect.left,
                self.rect.top,
                SRCCOPY,
            );
            if ok != 0 && self.draw_mouse {
                draw_cursor_on_dc(dst_dc, &self.rect);
            }
            dxgi_surface1_release_dc(&self.composite_surface1);
            ReleaseDC(ptr::null_mut(), screen_dc);
            if ok == 0 {
                return Err("GDI BitBlt failed".into());
            }
        }
        Ok(())
    }

    fn draw_cursor_overlay(&mut self) {
        unsafe {
            let mut ci = CURSORINFO {
                cb_size: std::mem::size_of::<CURSORINFO>() as u32,
                flags: 0,
                h_cursor: ptr::null_mut(),
                pt_screen_pos: POINT::default(),
            };
            if GetCursorInfo(&mut ci) == 0 || (ci.flags & CURSOR_SHOWING) == 0 || ci.h_cursor.is_null() {
                return;
            }
            if ci.pt_screen_pos.x < self.rect.left
                || ci.pt_screen_pos.x >= self.rect.right
                || ci.pt_screen_pos.y < self.rect.top
                || ci.pt_screen_pos.y >= self.rect.bottom
            {
                return;
            }
            if ci.h_cursor != self.cached_cursor {
                let mut hot_x = 0i32;
                let mut hot_y = 0i32;
                let mut icon_info = ICONINFO {
                    f_icon: 0,
                    x_hotspot: 0,
                    y_hotspot: 0,
                    hbm_mask: ptr::null_mut(),
                    hbm_color: ptr::null_mut(),
                };
                if GetIconInfo(ci.h_cursor, &mut icon_info) != 0 {
                    hot_x = icon_info.x_hotspot as i32;
                    hot_y = icon_info.y_hotspot as i32;
                    if !icon_info.hbm_mask.is_null() {
                        DeleteObject(icon_info.hbm_mask);
                    }
                    if !icon_info.hbm_color.is_null() {
                        DeleteObject(icon_info.hbm_color);
                    }
                }
                self.cached_cursor = ci.h_cursor;
                self.cached_hot_x = hot_x;
                self.cached_hot_y = hot_y;
            }
            if let Ok(dst_dc) = dxgi_surface1_get_dc(&self.composite_surface1, false) {
                let x = ci.pt_screen_pos.x - self.rect.left - self.cached_hot_x;
                let y = ci.pt_screen_pos.y - self.rect.top - self.cached_hot_y;
                let _ = DrawIconEx(dst_dc, x, y, ci.h_cursor, 0, 0, 0, ptr::null_mut(), DI_NORMAL);
                dxgi_surface1_release_dc(&self.composite_surface1);
            }
        }
    }
}

unsafe fn draw_cursor_on_dc(dst_dc: HDC, rect: &RECT) {
    let mut ci = CURSORINFO {
        cb_size: std::mem::size_of::<CURSORINFO>() as u32,
        flags: 0,
        h_cursor: ptr::null_mut(),
        pt_screen_pos: POINT::default(),
    };
    if GetCursorInfo(&mut ci) != 0 && (ci.flags & CURSOR_SHOWING) != 0 && !ci.h_cursor.is_null() {
        draw_cursor_with_info(dst_dc, rect, &ci);
    }
}

unsafe fn draw_cursor_with_info(dst_dc: HDC, rect: &RECT, ci: &CURSORINFO) {
    let mut hot_x = 0i32;
    let mut hot_y = 0i32;
    let mut icon_info = ICONINFO {
        f_icon: 0,
        x_hotspot: 0,
        y_hotspot: 0,
        hbm_mask: ptr::null_mut(),
        hbm_color: ptr::null_mut(),
    };
    if GetIconInfo(ci.h_cursor, &mut icon_info) != 0 {
        hot_x = icon_info.x_hotspot as i32;
        hot_y = icon_info.y_hotspot as i32;
        if !icon_info.hbm_mask.is_null() {
            DeleteObject(icon_info.hbm_mask);
        }
        if !icon_info.hbm_color.is_null() {
            DeleteObject(icon_info.hbm_color);
        }
    }
    let x = ci.pt_screen_pos.x - rect.left - hot_x;
    let y = ci.pt_screen_pos.y - rect.top - hot_y;
    let _ = DrawIconEx(dst_dc, x, y, ci.h_cursor, 0, 0, 0, ptr::null_mut(), DI_NORMAL);
}

fn render_test_pattern(buf: *mut u8, w: u32, h: u32, pitch: u32, frame: u64) {
    let shift = ((frame * 13) % (w.max(1) as u64)) as u32;
    let bar_w = (w / 8).max(1);
    let colors: [[u8; 4]; 8] = [
        [235, 235, 235, 255],
        [16, 235, 235, 255],
        [235, 235, 16, 255],
        [16, 235, 16, 255],
        [235, 16, 235, 255],
        [16, 16, 235, 255],
        [235, 16, 16, 255],
        [24, 32, 48, 255],
    ];
    let box_x = shift % w.max(1);
    let box_y = ((frame * 7) % (h.max(1) as u64)) as u32;
    for y in 0..h {
        let row_ptr = unsafe { buf.add((y * pitch) as usize) };
        let in_box_y = y >= box_y && y < box_y.saturating_add(48);
        for x in 0..w {
            let color = if in_box_y && x >= box_x && x < box_x.saturating_add(48) {
                [250, 227, 100, 255]
            } else {
                let idx = (((x + shift) / bar_w) as usize) % colors.len();
                colors[idx]
            };
            unsafe {
                let px = row_ptr.add((x * 4) as usize);
                ptr::copy_nonoverlapping(color.as_ptr(), px, 4);
            }
        }
    }
}

// ============================================================================
// Media Foundation H.264 MFT Encoder (Hardware Zero-Copy / Software Fallback)
// ============================================================================

struct MfH264Encoder {
    mft: ComPtr,
    event_gen: Option<ComPtr>,
    _dxgi_mgr: Option<ComPtr>,
    in_id: u32,
    out_id: u32,
    is_async: bool,
    zero_copy_d3d11: bool,
    provides_samples: bool,
    output_buf_size: u32,
    pending_need_input: u32,
    hardware: bool,
    nv12_scratch: Vec<u8>,
}

impl MfH264Encoder {
    fn new(
        libs: &DynLibs,
        device: &ComPtr,
        width: u32,
        height: u32,
        fps: u32,
        bitrate_kbps: u32,
        level: u8,
        mode: EncoderMode,
    ) -> Result<Self, String> {
        let try_hw = matches!(mode, EncoderMode::Auto | EncoderMode::Hardware);
        let try_sw = matches!(mode, EncoderMode::Auto | EncoderMode::Software);

        let mut last_err = String::from("no compatible Media Foundation H.264 encoder found");
        if try_hw {
            match Self::try_open_class(libs, Some(device), width, height, fps, bitrate_kbps, level, true) {
                Ok(enc) => return Ok(enc),
                Err(err) => {
                    last_err = err;
                    if !try_sw {
                        return Err(last_err);
                    }
                }
            }
        }
        if try_sw {
            match Self::try_open_class(libs, None, width, height, fps, bitrate_kbps, level, false) {
                Ok(enc) => return Ok(enc),
                Err(err) => return Err(err),
            }
        }
        Err(last_err)
    }

    fn try_open_class(
        libs: &DynLibs,
        device: Option<&ComPtr>,
        width: u32,
        height: u32,
        fps: u32,
        bitrate_kbps: u32,
        level: u8,
        hardware: bool,
    ) -> Result<Self, String> {
        let in_info = MFT_REGISTER_TYPE_INFO {
            guid_major_type: MF_MEDIA_TYPE_VIDEO,
            guid_subtype: MF_VIDEO_FORMAT_NV12,
        };
        let out_info = MFT_REGISTER_TYPE_INFO {
            guid_major_type: MF_MEDIA_TYPE_VIDEO,
            guid_subtype: MF_VIDEO_FORMAT_H264,
        };
        let flags = if hardware {
            MFT_ENUM_FLAG_HARDWARE | MFT_ENUM_FLAG_SORTANDFILTER
        } else {
            MFT_ENUM_FLAG_SYNCMFT | MFT_ENUM_FLAG_ASYNCMFT | MFT_ENUM_FLAG_SORTANDFILTER
        };

        let mut pp_activate: *mut *mut c_void = ptr::null_mut();
        let mut count = 0u32;
        let hr = unsafe {
            (libs.mft_enum_ex)(
                MFT_CATEGORY_VIDEO_ENCODER,
                flags,
                &in_info,
                &out_info,
                &mut pp_activate,
                &mut count,
            )
        };
        if !succeeded(hr) || count == 0 || pp_activate.is_null() {
            return Err(format!(
                "MFTEnumEx(hw={hardware}) returned count={count} hr=0x{:08X}",
                hr as u32
            ));
        }

        let mut activates = Vec::with_capacity(count as usize);
        unsafe {
            for i in 0..(count as usize) {
                if let Some(act) = ComPtr::from_raw(*pp_activate.add(i)) {
                    activates.push(act);
                }
            }
            CoTaskMemFree(pp_activate as *mut c_void);
        }

        let mut last_err = format!("no usable MFT among {count} candidates (hw={hardware})");
        for act in &activates {
            match Self::configure_candidate(libs, act, device, width, height, fps, bitrate_kbps, level, hardware) {
                Ok(enc) => return Ok(enc),
                Err(err) => last_err = err,
            }
        }
        Err(last_err)
    }

    fn configure_candidate(
        libs: &DynLibs,
        activate: &ComPtr,
        device: Option<&ComPtr>,
        width: u32,
        height: u32,
        fps: u32,
        bitrate_kbps: u32,
        level: u8,
        hardware: bool,
    ) -> Result<Self, String> {
        let mft = unsafe { mf_activate_object(activate, &IID_IMFTRANSFORM) }
            .map_err(|hr| hr_err("IMFActivate::ActivateObject", hr))?;

        let mut is_async = false;
        if let Ok(attrs) = unsafe { mft_get_attributes(&mft) } {
            if let Ok(v) = unsafe { mf_attr_get_u32(&attrs, &MF_TRANSFORM_ASYNC) } {
                if v != 0 {
                    is_async = true;
                    let hr = unsafe { mf_attr_set_u32(&attrs, &MF_TRANSFORM_ASYNC_UNLOCK, 1) };
                    if !succeeded(hr) {
                        return Err(hr_err("MF_TRANSFORM_ASYNC_UNLOCK", hr));
                    }
                }
            }
        }

        let mut dxgi_mgr: Option<ComPtr> = None;
        let mut zero_copy_d3d11 = false;
        if hardware {
            if let Some(dev) = device {
                let mut reset_token = 0u32;
                let mut mgr_raw = ptr::null_mut();
                let hr = unsafe { (libs.mf_create_dxgi_device_manager)(&mut reset_token, &mut mgr_raw) };
                if succeeded(hr) && !mgr_raw.is_null() {
                    let mgr = unsafe { ComPtr::from_raw(mgr_raw).unwrap() };
                    let reset_hr = unsafe { mf_dxgi_mgr_reset_device(&mgr, dev, reset_token) };
                    if succeeded(reset_hr) {
                        let set_hr = unsafe {
                            mft_process_message(&mft, MFT_MESSAGE_SET_D3D_MANAGER, mgr.as_ptr() as usize)
                        };
                        if succeeded(set_hr) {
                            zero_copy_d3d11 = true;
                            dxgi_mgr = Some(mgr);
                        }
                    }
                }
            }
        }

        let (in_id, out_id) = unsafe { mft_get_stream_ids(&mft) };

        // Configure ICodecAPI low-latency CBR Constrained Baseline properties before setting media types.
        if let Ok(codec_api) = unsafe { mft.query_interface(&IID_ICODECAPI) } {
            let bps = bitrate_kbps.saturating_mul(1000);
            unsafe {
                let _ = codec_api_set_value(&codec_api, &CODECAPI_AVENC_COMMON_RATE_CONTROL_MODE, &VARIANT::from_u32(E_AVENC_RATE_CONTROL_CBR));
                let _ = codec_api_set_value(&codec_api, &CODECAPI_AVENC_COMMON_MEAN_BITRATE, &VARIANT::from_u32(bps));
                let _ = codec_api_set_value(&codec_api, &CODECAPI_AVENC_COMMON_MAX_BITRATE, &VARIANT::from_u32(bps));
                let _ = codec_api_set_value(&codec_api, &CODECAPI_AVENC_COMMON_BUFFER_SIZE, &VARIANT::from_u32((bps / 8).max(32_768)));
                let _ = codec_api_set_value(&codec_api, &CODECAPI_AV_LOW_LATENCY_MODE, &VARIANT::from_bool(true));
                let _ = codec_api_set_value(&codec_api, &CODECAPI_AVENC_COMMON_REALTIME, &VARIANT::from_bool(true));
                let _ = codec_api_set_value(&codec_api, &CODECAPI_AVENC_MPV_GOP_SIZE, &VARIANT::from_u32(fps));
                let _ = codec_api_set_value(&codec_api, &CODECAPI_AVENC_MPV_DEFAULT_B_PICTURE_COUNT, &VARIANT::from_u32(0));
                let _ = codec_api_set_value(&codec_api, &CODECAPI_AVENC_H264_CABAC_ENABLE, &VARIANT::from_bool(false));
            }
        }

        // 1. Output MediaType (H.264 Baseline, requested level)
        let out_mt = create_media_type(libs)?;
        unsafe {
            let _ = mf_attr_set_guid(&out_mt, &MF_MT_MAJOR_TYPE, &MF_MEDIA_TYPE_VIDEO);
            let _ = mf_attr_set_guid(&out_mt, &MF_MT_SUBTYPE, &MF_VIDEO_FORMAT_H264);
            let _ = mf_attr_set_u32(&out_mt, &MF_MT_AVG_BITRATE, bitrate_kbps.saturating_mul(1000));
            let _ = mf_attr_set_u32(&out_mt, &MF_MT_INTERLACE_MODE, MF_VIDEO_INTERLACE_PROGRESSIVE);
            let _ = mf_attr_set_u64(&out_mt, &MF_MT_FRAME_SIZE, pack_u64(width, height));
            let _ = mf_attr_set_u64(&out_mt, &MF_MT_FRAME_RATE, pack_u64(fps, 1));
            let _ = mf_attr_set_u64(&out_mt, &MF_MT_PIXEL_ASPECT_RATIO, pack_u64(1, 1));
            let _ = mf_attr_set_u32(&out_mt, &MF_MT_MPEG2_PROFILE, E_AVENC_H264_PROFILE_BASE);
            let _ = mf_attr_set_u32(&out_mt, &MF_MT_MPEG2_LEVEL, level as u32);
        }
        let hr_out = unsafe { mft_set_output_type(&mft, out_id, &out_mt) };
        if !succeeded(hr_out) {
            return Err(hr_err("SetOutputType(H264)", hr_out));
        }

        // 2. Input MediaType (NV12)
        let in_mt = create_media_type(libs)?;
        unsafe {
            let _ = mf_attr_set_guid(&in_mt, &MF_MT_MAJOR_TYPE, &MF_MEDIA_TYPE_VIDEO);
            let _ = mf_attr_set_guid(&in_mt, &MF_MT_SUBTYPE, &MF_VIDEO_FORMAT_NV12);
            let _ = mf_attr_set_u32(&in_mt, &MF_MT_INTERLACE_MODE, MF_VIDEO_INTERLACE_PROGRESSIVE);
            let _ = mf_attr_set_u64(&in_mt, &MF_MT_FRAME_SIZE, pack_u64(width, height));
            let _ = mf_attr_set_u64(&in_mt, &MF_MT_FRAME_RATE, pack_u64(fps, 1));
            let _ = mf_attr_set_u64(&in_mt, &MF_MT_PIXEL_ASPECT_RATIO, pack_u64(1, 1));
        }
        let hr_in = unsafe { mft_set_input_type(&mft, in_id, &in_mt) };
        if !succeeded(hr_in) {
            return Err(hr_err("SetInputType(NV12)", hr_in));
        }

        let stream_info = unsafe { mft_get_output_stream_info(&mft, out_id) }
            .map_err(|hr| hr_err("GetOutputStreamInfo", hr))?;
        let provides_samples = (stream_info.dw_flags
            & (MFT_OUTPUT_STREAM_PROVIDES_SAMPLES | MFT_OUTPUT_STREAM_CAN_PROVIDE_SAMPLES))
            != 0;
        let output_buf_size = stream_info.cb_size.max(width * height);

        let event_gen = if is_async {
            Some(
                unsafe { mft.query_interface(&IID_IMFMEDIAEVENTGENERATOR) }
                    .map_err(|hr| hr_err("QueryInterface(IMFMediaEventGenerator)", hr))?,
            )
        } else {
            None
        };

        unsafe {
            let _ = mft_process_message(&mft, MFT_MESSAGE_NOTIFY_BEGIN_STREAMING, 0);
            let _ = mft_process_message(&mft, MFT_MESSAGE_NOTIFY_START_OF_STREAM, 0);
        }

        let nv12_len = (width as usize) * (height as usize) * 3 / 2;
        Ok(Self {
            mft,
            event_gen,
            _dxgi_mgr: dxgi_mgr,
            in_id,
            out_id,
            is_async,
            zero_copy_d3d11,
            provides_samples,
            output_buf_size,
            pending_need_input: 0,
            hardware,
            nv12_scratch: if zero_copy_d3d11 { Vec::new() } else { vec![0u8; nv12_len] },
        })
    }

    fn label(&self) -> &'static str {
        if self.hardware && self.zero_copy_d3d11 {
            "mf-hw-d3d11-zerocopy"
        } else if self.hardware {
            "mf-hw-mem"
        } else {
            "mf-sw"
        }
    }

    fn create_input_sample(
        &mut self,
        libs: &DynLibs,
        ctx: &ComPtr,
        scaler: &GpuScaler,
        slot: usize,
        sample_time_hns: i64,
        sample_dur_hns: i64,
    ) -> Result<ComPtr, String> {
        let sample = create_sample(libs)?;
        let buffer = if self.zero_copy_d3d11 {
            let mut buf_raw = ptr::null_mut();
            let hr = unsafe {
                (libs.mf_create_dxgi_surface_buffer)(
                    &IID_ID3D11TEXTURE2D,
                    scaler.nv12_textures[slot].as_ptr(),
                    0,
                    0,
                    &mut buf_raw,
                )
            };
            if !succeeded(hr) || buf_raw.is_null() {
                return Err(hr_err("MFCreateDXGISurfaceBuffer", hr));
            }
            unsafe { ComPtr::from_raw(buf_raw).unwrap() }
        } else {
            scaler.copy_nv12_to_buffer(ctx, slot, &mut self.nv12_scratch)?;
            let buf = create_memory_buffer(libs, self.nv12_scratch.len() as u32)?;
            unsafe {
                let (dst_ptr, max_len, _) =
                    mf_buffer_lock(&buf).map_err(|hr| hr_err("IMFMediaBuffer::Lock", hr))?;
                if (max_len as usize) < self.nv12_scratch.len() {
                    mf_buffer_unlock(&buf);
                    return Err("MF memory buffer smaller than NV12 frame".into());
                }
                ptr::copy_nonoverlapping(self.nv12_scratch.as_ptr(), dst_ptr, self.nv12_scratch.len());
                mf_buffer_unlock(&buf);
                let hr = mf_buffer_set_current_length(&buf, self.nv12_scratch.len() as u32);
                if !succeeded(hr) {
                    return Err(hr_err("IMFMediaBuffer::SetCurrentLength", hr));
                }
            }
            buf
        };

        unsafe {
            let hr = mf_sample_add_buffer(&sample, &buffer);
            if !succeeded(hr) {
                return Err(hr_err("IMFSample::AddBuffer", hr));
            }
            let _ = mf_sample_set_time(&sample, sample_time_hns);
            let _ = mf_sample_set_duration(&sample, sample_dur_hns);
        }
        Ok(sample)
    }

    fn encode_frame<F>(
        &mut self,
        libs: &DynLibs,
        ctx: &ComPtr,
        scaler: &GpuScaler,
        slot: usize,
        sample_time_hns: i64,
        sample_dur_hns: i64,
        mut on_packet: F,
    ) -> Result<(), String>
    where
        F: FnMut(&[u8]) -> Result<(), String>,
    {
        if self.is_async {
            // Wait until the Async MFT requests input, draining any output events first.
            if self.event_gen.is_none() {
                return Err("async MFT missing event generator".into());
            }
            while self.pending_need_input == 0 {
                let ev = {
                    let gen = self.event_gen.as_ref().unwrap();
                    unsafe { mf_event_gen_get_event(gen, 0) }
                        .map_err(|hr| hr_err("IMFMediaEventGenerator::GetEvent", hr))?
                };
                let ty = unsafe { mf_event_get_type(&ev) }
                    .map_err(|hr| hr_err("IMFMediaEvent::GetType", hr))?;
                match ty {
                    ME_TRANSFORM_NEED_INPUT => self.pending_need_input += 1,
                    ME_TRANSFORM_HAVE_OUTPUT => self.pull_output(libs, &mut on_packet)?,
                    ME_ERROR => return Err("Async MFT reported MEError".into()),
                    _ => {}
                }
            }
            self.pending_need_input -= 1;
            let sample = self.create_input_sample(libs, ctx, scaler, slot, sample_time_hns, sample_dur_hns)?;
            if self.zero_copy_d3d11 {
                unsafe { d3d11_ctx_flush(ctx) };
            }
            let hr = unsafe { mft_process_input(&self.mft, self.in_id, &sample) };
            if !succeeded(hr) {
                return Err(hr_err("ProcessInput(async)", hr));
            }
            // Non-blocking drain of any immediately ready outputs (lowest latency).
            self.drain_async_nonblocking(libs, &mut on_packet)?;
        } else {
            let sample = self.create_input_sample(libs, ctx, scaler, slot, sample_time_hns, sample_dur_hns)?;
            let hr = unsafe { mft_process_input(&self.mft, self.in_id, &sample) };
            if !succeeded(hr) {
                return Err(hr_err("ProcessInput(sync)", hr));
            }
            loop {
                match self.pull_output_once(libs, &mut on_packet)? {
                    PullState::Produced => continue,
                    PullState::NeedMoreInput => break,
                }
            }
        }
        Ok(())
    }

    fn drain_async_nonblocking<F>(&mut self, libs: &DynLibs, on_packet: &mut F) -> Result<(), String>
    where
        F: FnMut(&[u8]) -> Result<(), String>,
    {
        const MF_EVENT_FLAG_NO_WAIT: u32 = 1;
        if self.event_gen.is_none() {
            return Ok(());
        }
        loop {
            let ev = {
                let gen = self.event_gen.as_ref().unwrap();
                match unsafe { mf_event_gen_get_event(gen, MF_EVENT_FLAG_NO_WAIT) } {
                    Ok(e) => e,
                    Err(MF_E_NO_EVENTS_AVAILABLE) => break,
                    Err(hr) => return Err(hr_err("GetEvent(NO_WAIT)", hr)),
                }
            };
            let ty = unsafe { mf_event_get_type(&ev) }
                .map_err(|hr| hr_err("IMFMediaEvent::GetType", hr))?;
            match ty {
                ME_TRANSFORM_NEED_INPUT => self.pending_need_input += 1,
                ME_TRANSFORM_HAVE_OUTPUT => self.pull_output(libs, on_packet)?,
                ME_ERROR => return Err("Async MFT reported MEError".into()),
                _ => {}
            }
        }
        Ok(())
    }

    fn drain_remaining<F>(&mut self, libs: &DynLibs, mut on_packet: F) -> Result<(), String>
    where
        F: FnMut(&[u8]) -> Result<(), String>,
    {
        unsafe {
            let _ = mft_process_message(&self.mft, MFT_MESSAGE_NOTIFY_END_OF_STREAM, 0);
            let _ = mft_process_message(&self.mft, MFT_MESSAGE_COMMAND_DRAIN, 0);
        }
        if self.is_async {
            if self.event_gen.is_none() {
                return Ok(());
            }
            for _ in 0..64 {
                let ev = {
                    let gen = self.event_gen.as_ref().unwrap();
                    match unsafe { mf_event_gen_get_event(gen, 0) } {
                        Ok(e) => e,
                        Err(_) => break,
                    }
                };
                let ty = match unsafe { mf_event_get_type(&ev) } {
                    Ok(t) => t,
                    Err(_) => break,
                };
                match ty {
                    ME_TRANSFORM_HAVE_OUTPUT => self.pull_output(libs, &mut on_packet)?,
                    ME_TRANSFORM_DRAIN_COMPLETE | ME_ERROR => break,
                    _ => {}
                }
            }
        } else {
            for _ in 0..64 {
                match self.pull_output_once(libs, &mut on_packet)? {
                    PullState::Produced => continue,
                    PullState::NeedMoreInput => break,
                }
            }
        }
        Ok(())
    }

    fn pull_output<F>(&mut self, libs: &DynLibs, on_packet: &mut F) -> Result<(), String>
    where
        F: FnMut(&[u8]) -> Result<(), String>,
    {
        let _ = self.pull_output_once(libs, on_packet)?;
        Ok(())
    }

    fn pull_output_once<F>(&mut self, libs: &DynLibs, on_packet: &mut F) -> Result<PullState, String>
    where
        F: FnMut(&[u8]) -> Result<(), String>,
    {
        let owned_sample = if self.provides_samples {
            None
        } else {
            let s = create_sample(libs)?;
            let b = create_memory_buffer(libs, self.output_buf_size)?;
            let hr = unsafe { mf_sample_add_buffer(&s, &b) };
            if !succeeded(hr) {
                return Err(hr_err("IMFSample::AddBuffer(output)", hr));
            }
            Some(s)
        };

        let mut out_buf = MFT_OUTPUT_DATA_BUFFER {
            dw_stream_id: self.out_id,
            p_sample: owned_sample.as_ref().map_or(ptr::null_mut(), |s| s.as_ptr()),
            dw_status: 0,
            p_events: ptr::null_mut(),
        };
        let mut status = 0u32;
        let hr = unsafe { mft_process_output(&self.mft, &mut out_buf, &mut status) };

        if !out_buf.p_events.is_null() {
            let _ = unsafe { ComPtr::from_raw(out_buf.p_events) };
        }

        if hr == MF_E_TRANSFORM_NEED_MORE_INPUT {
            return Ok(PullState::NeedMoreInput);
        }
        if hr == MF_E_TRANSFORM_STREAM_CHANGE || (out_buf.dw_status & MFT_OUTPUT_DATA_BUFFER_FORMAT_CHANGE) != 0 {
            if let Ok(new_mt) = unsafe { mft_get_output_available_type(&self.mft, self.out_id, 0) } {
                let _ = unsafe { mft_set_output_type(&self.mft, self.out_id, &new_mt) };
                if let Ok(info) = unsafe { mft_get_output_stream_info(&self.mft, self.out_id) } {
                    self.output_buf_size = info.cb_size.max(self.output_buf_size);
                }
            }
            return Ok(PullState::Produced);
        }
        if !succeeded(hr) {
            return Err(hr_err("ProcessOutput", hr));
        }

        // If the MFT allocated p_sample itself, take ownership so it's Released on drop.
        let mft_sample = if self.provides_samples {
            unsafe { ComPtr::from_raw(out_buf.p_sample) }
        } else {
            None
        };
        let sample_ref = mft_sample.as_ref().or(owned_sample.as_ref());
        if let Some(sample) = sample_ref {
            let buf = unsafe { mf_sample_convert_contiguous(sample) }
                .map_err(|e| hr_err("ConvertToContiguousBuffer", e))?;
            unsafe {
                let (data_ptr, _max_len, cur_len) =
                    mf_buffer_lock(&buf).map_err(|e| hr_err("IMFMediaBuffer::Lock(out)", e))?;
                let res = if cur_len > 0 && (cur_len as usize) <= crate::MAX_RAW_SAMPLE_BYTES {
                    let bytes = std::slice::from_raw_parts(data_ptr, cur_len as usize);
                    on_packet(bytes)
                } else if cur_len > 0 {
                    Err("encoded sample exceeded safety bound".into())
                } else {
                    Ok(())
                };
                mf_buffer_unlock(&buf);
                res?;
            }
        }
        Ok(PullState::Produced)
    }
}

enum PullState {
    Produced,
    NeedMoreInput,
}

fn create_media_type(libs: &DynLibs) -> Result<ComPtr, String> {
    let mut raw = ptr::null_mut();
    let hr = unsafe { (libs.mf_create_media_type)(&mut raw) };
    if succeeded(hr) && !raw.is_null() {
        Ok(unsafe { ComPtr::from_raw(raw).unwrap() })
    } else {
        Err(hr_err("MFCreateMediaType", hr))
    }
}

fn create_sample(libs: &DynLibs) -> Result<ComPtr, String> {
    let mut raw = ptr::null_mut();
    let hr = unsafe { (libs.mf_create_sample)(&mut raw) };
    if succeeded(hr) && !raw.is_null() {
        Ok(unsafe { ComPtr::from_raw(raw).unwrap() })
    } else {
        Err(hr_err("MFCreateSample", hr))
    }
}

fn create_memory_buffer(libs: &DynLibs, size: u32) -> Result<ComPtr, String> {
    let mut raw = ptr::null_mut();
    let hr = unsafe { (libs.mf_create_memory_buffer)(size, &mut raw) };
    if succeeded(hr) && !raw.is_null() {
        Ok(unsafe { ComPtr::from_raw(raw).unwrap() })
    } else {
        Err(hr_err("MFCreateMemoryBuffer", hr))
    }
}

// ============================================================================
// Main Streaming Pipeline Entry Point
// ============================================================================

pub fn run_capture<W: Write>(args: &CaptureArgs, writer: &mut W) -> Result<(), String> {
    unsafe {
        let _ = SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
    }
    let _timer_guard = TimerPeriodGuard::new();
    let libs = DynLibs::load()?;
    let _rt = ComRuntime::init(&libs)?;

    let display = find_primary_display(&libs, args.test_pattern, args.max_width, args.max_height)?;
    let (out_w, out_h) = fit_even_dimensions(display.width, display.height, args.max_width, args.max_height);
    let (device, ctx) = create_d3d11_device(&libs, display.adapter.as_ref())?;

    // Order locals so drop order is strictly: encoder -> scaler -> source (device/ctx) -> MFShutdown.
    let mut source = FrameSource::new(display, device, ctx, args)?;
    let mut scaler = GpuScaler::new(
        &source.device,
        &source.ctx,
        &source.composite_tex,
        source.src_w,
        source.src_h,
        out_w,
        out_h,
        args.fps,
        false,
    )?;
    let mut encoder = MfH264Encoder::new(
        &libs,
        &source.device,
        out_w,
        out_h,
        args.fps,
        args.bitrate_kbps,
        args.level,
        args.mode,
    )?;
    if !encoder.zero_copy_d3d11 {
        scaler.ensure_staging(&source.device)?;
    }

    eprintln!(
        "native-capture: source={} {}x{} -> {}x{} @ {}fps {}kbps encoder={}",
        source.backend_label(),
        source.src_w,
        source.src_h,
        out_w,
        out_h,
        args.fps,
        args.bitrate_kbps,
        encoder.label()
    );

    let frame_period = Duration::from_nanos(1_000_000_000u64 / (args.fps as u64));
    let sample_dur_hns = (10_000_000u64 / (args.fps as u64)) as i64;
    let start_time = Instant::now();
    let mut next_tick = start_time;

    let mut formatter = AnnexBFormatter::default();
    let mut formatted_au = Vec::with_capacity(256 * 1024);
    let mut emitted_frames = 0u64;
    let mut submitted_frames = 0u64;
    let mut pipe_closed = false;

    loop {
        if args.max_frames > 0 && emitted_frames >= args.max_frames {
            break;
        }
        // In bounded --frames mode, submit a small extra pipeline cushion if encoder buffers 1-2 frames.
        if args.max_frames > 0 && submitted_frames >= args.max_frames + 8 {
            break;
        }

        let now = Instant::now();
        let wait_ms = if next_tick > now {
            let rem = next_tick - now;
            if args.test_pattern {
                std::thread::sleep(rem);
                0
            } else {
                rem.as_millis().min(50) as u32
            }
        } else {
            0
        };

        let ready = source.acquire_next(wait_ms)?;
        if !ready {
            continue;
        }

        let slot = (submitted_frames as usize) % NV12_RING_SIZE;
        scaler.blit_to_ring(slot, submitted_frames as u32)?;

        let elapsed_hns = if args.test_pattern {
            (submitted_frames as i64) * sample_dur_hns
        } else {
            (Instant::now().duration_since(start_time).as_nanos() / 100) as i64
        };

        let res = encoder.encode_frame(
            &libs,
            &source.ctx,
            &scaler,
            slot,
            elapsed_hns,
            sample_dur_hns,
            |raw| {
                if args.max_frames > 0 && emitted_frames >= args.max_frames {
                    return Ok(());
                }
                if formatter.format_access_unit(raw, &mut formatted_au) {
                    if let Err(err) = writer.write_all(&formatted_au).and_then(|_| writer.flush()) {
                        if err.kind() == std::io::ErrorKind::BrokenPipe {
                            pipe_closed = true;
                            return Ok(());
                        }
                        return Err(format!("write Annex-B output: {err}"));
                    }
                    emitted_frames += 1;
                }
                Ok(())
            },
        );
        res?;
        if pipe_closed {
            return Ok(());
        }

        submitted_frames += 1;
        next_tick += frame_period;
        let after = Instant::now();
        if next_tick + frame_period * 2 < after {
            next_tick = after;
        }

        // If bounded --frames mode has submitted enough frames, drain buffered frames cleanly.
        if args.max_frames > 0 && emitted_frames < args.max_frames && submitted_frames == args.max_frames {
            encoder.drain_remaining(&libs, |raw| {
                if emitted_frames >= args.max_frames {
                    return Ok(());
                }
                if formatter.format_access_unit(raw, &mut formatted_au) {
                    if let Err(err) = writer.write_all(&formatted_au).and_then(|_| writer.flush()) {
                        if err.kind() == std::io::ErrorKind::BrokenPipe {
                            pipe_closed = true;
                            return Ok(());
                        }
                        return Err(format!("write Annex-B output: {err}"));
                    }
                    emitted_frames += 1;
                }
                Ok(())
            })?;
            break;
        }
    }

    Ok(())
}
