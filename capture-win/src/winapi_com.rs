#![allow(non_camel_case_types, non_snake_case, dead_code)]

use std::ffi::c_void;
use std::ptr;

pub type HRESULT = i32;
pub type BOOL = i32;
pub type HANDLE = *mut c_void;
pub type HMODULE = *mut c_void;
pub type HDC = *mut c_void;
pub type HICON = *mut c_void;
pub type HBITMAP = *mut c_void;
pub type HMONITOR = *mut c_void;
pub type HWND = *mut c_void;

pub const S_OK: HRESULT = 0;
pub const S_FALSE: HRESULT = 1;
pub const E_NOINTERFACE: HRESULT = 0x80004002u32 as i32;
pub const DXGI_ERROR_NOT_FOUND: HRESULT = 0x887A0002u32 as i32;
pub const DXGI_ERROR_ACCESS_LOST: HRESULT = 0x887A0026u32 as i32;
pub const DXGI_ERROR_WAIT_TIMEOUT: HRESULT = 0x887A0027u32 as i32;
pub const MF_E_NO_EVENTS_AVAILABLE: HRESULT = 0xC00D3E80u32 as i32;
pub const MF_E_TRANSFORM_STREAM_CHANGE: HRESULT = 0xC00D6D61u32 as i32;
pub const MF_E_TRANSFORM_NEED_MORE_INPUT: HRESULT = 0xC00D6D72u32 as i32;

pub const COINIT_MULTITHREADED: u32 = 0x0;
pub const MF_VERSION: u32 = 0x0002_0070;
pub const MFSTARTUP_LITE: u32 = 0x1;

pub const D3D_DRIVER_TYPE_UNKNOWN: u32 = 0;
pub const D3D_DRIVER_TYPE_HARDWARE: u32 = 1;
pub const D3D_DRIVER_TYPE_WARP: u32 = 5;
pub const D3D11_SDK_VERSION: u32 = 7;
pub const D3D11_CREATE_DEVICE_BGRA_SUPPORT: u32 = 0x20;
pub const D3D11_CREATE_DEVICE_VIDEO_SUPPORT: u32 = 0x800;
pub const D3D_FEATURE_LEVEL_11_1: u32 = 0xb100;
pub const D3D_FEATURE_LEVEL_11_0: u32 = 0xb000;

pub const DXGI_FORMAT_B8G8R8A8_UNORM: u32 = 87;
pub const DXGI_FORMAT_NV12: u32 = 103;
pub const D3D11_USAGE_DEFAULT: u32 = 0;
pub const D3D11_USAGE_DYNAMIC: u32 = 2;
pub const D3D11_USAGE_STAGING: u32 = 3;
pub const D3D11_BIND_SHADER_RESOURCE: u32 = 0x8;
pub const D3D11_BIND_RENDER_TARGET: u32 = 0x20;
pub const D3D11_CPU_ACCESS_WRITE: u32 = 0x10000;
pub const D3D11_CPU_ACCESS_READ: u32 = 0x20000;
pub const D3D11_RESOURCE_MISC_GDI_COMPATIBLE: u32 = 0x200;
pub const D3D11_MAP_READ: u32 = 1;
pub const D3D11_MAP_WRITE_DISCARD: u32 = 4;

pub const D3D11_VIDEO_FRAME_FORMAT_PROGRESSIVE: u32 = 0;
pub const D3D11_VIDEO_USAGE_PLAYBACK_NORMAL: u32 = 0;
pub const D3D11_VPIV_DIMENSION_TEXTURE2D: u32 = 1;
pub const D3D11_VPOV_DIMENSION_TEXTURE2D: u32 = 1;

pub const MFT_ENUM_FLAG_SYNCMFT: u32 = 0x00000001;
pub const MFT_ENUM_FLAG_ASYNCMFT: u32 = 0x00000002;
pub const MFT_ENUM_FLAG_HARDWARE: u32 = 0x00000004;
pub const MFT_ENUM_FLAG_SORTANDFILTER: u32 = 0x00000040;

pub const MFT_MESSAGE_COMMAND_FLUSH: u32 = 0x0;
pub const MFT_MESSAGE_COMMAND_DRAIN: u32 = 0x1;
pub const MFT_MESSAGE_SET_D3D_MANAGER: u32 = 0x2;
pub const MFT_MESSAGE_NOTIFY_BEGIN_STREAMING: u32 = 0x10000000;
pub const MFT_MESSAGE_NOTIFY_END_STREAMING: u32 = 0x10000001;
pub const MFT_MESSAGE_NOTIFY_END_OF_STREAM: u32 = 0x10000002;
pub const MFT_MESSAGE_NOTIFY_START_OF_STREAM: u32 = 0x10000003;

pub const MFT_OUTPUT_STREAM_PROVIDES_SAMPLES: u32 = 0x100;
pub const MFT_OUTPUT_STREAM_CAN_PROVIDE_SAMPLES: u32 = 0x200;
pub const MFT_OUTPUT_DATA_BUFFER_FORMAT_CHANGE: u32 = 0x100;

pub const ME_ERROR: u32 = 1;
pub const ME_TRANSFORM_NEED_INPUT: u32 = 601;
pub const ME_TRANSFORM_HAVE_OUTPUT: u32 = 602;
pub const ME_TRANSFORM_DRAIN_COMPLETE: u32 = 603;

pub const MF_VIDEO_INTERLACE_PROGRESSIVE: u32 = 2;
pub const E_AVENC_H264_PROFILE_BASE: u32 = 66;
pub const E_AVENC_RATE_CONTROL_CBR: u32 = 0;

pub const CURSOR_SHOWING: u32 = 0x00000001;
pub const DI_NORMAL: u32 = 0x0003;
pub const SRCCOPY: u32 = 0x00CC0020;

pub const VT_UI4: u16 = 19;
pub const VT_BOOL: u16 = 11;
pub const VARIANT_TRUE: i16 = -1;
pub const VARIANT_FALSE: i16 = 0;

#[repr(C)]
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct GUID {
    pub data1: u32,
    pub data2: u16,
    pub data3: u16,
    pub data4: [u8; 8],
}

impl GUID {
    pub const fn new(data1: u32, data2: u16, data3: u16, data4: [u8; 8]) -> Self {
        Self { data1, data2, data3, data4 }
    }
}

// SDK-verified Interface IDs (Windows SDK 10.0.26100.0)
pub const IID_IDXGIFACTORY1: GUID = GUID::new(0x770aae78, 0xf26f, 0x4dba, [0xa8, 0x29, 0x25, 0x3c, 0x83, 0xd1, 0xb3, 0x87]);
pub const IID_IDXGIADAPTER1: GUID = GUID::new(0x29038f61, 0x3839, 0x4626, [0x91, 0xfd, 0x08, 0x68, 0x79, 0x01, 0x1a, 0x05]);
pub const IID_IDXGIOUTPUT1: GUID = GUID::new(0x00cddea8, 0x939b, 0x4b83, [0xa3, 0x40, 0xa6, 0x85, 0x22, 0x66, 0x66, 0xcc]);
pub const IID_IDXGISURFACE1: GUID = GUID::new(0x4ae63092, 0x6327, 0x4c1b, [0x80, 0xae, 0xbf, 0xe1, 0x2e, 0xa3, 0x2b, 0x86]);
pub const IID_ID3D11TEXTURE2D: GUID = GUID::new(0x6f15aaf2, 0xd208, 0x4e89, [0x9a, 0xb4, 0x48, 0x95, 0x35, 0xd3, 0x4f, 0x9c]);
pub const IID_ID3D11VIDEODEVICE: GUID = GUID::new(0x10ec4d5b, 0x975a, 0x4689, [0xb9, 0xe4, 0xd0, 0xaa, 0xc3, 0x0f, 0xe3, 0x33]);
pub const IID_ID3D11VIDEOCONTEXT: GUID = GUID::new(0x61f21c45, 0x3c0e, 0x4a74, [0x9c, 0xea, 0x67, 0x10, 0x0d, 0x9a, 0xd5, 0xe4]);
pub const IID_ID3D11MULTITHREAD: GUID = GUID::new(0x9b7e4e00, 0x342c, 0x4106, [0xa1, 0x9f, 0x4f, 0x27, 0x04, 0xf6, 0x89, 0xf0]);
pub const IID_IMFTRANSFORM: GUID = GUID::new(0xbf94c121, 0x5b05, 0x4e6f, [0x80, 0x00, 0xba, 0x59, 0x89, 0x61, 0x41, 0x4d]);
pub const IID_IMFMEDIAEVENTGENERATOR: GUID = GUID::new(0x2cd0bd52, 0xbcd5, 0x4b89, [0xb6, 0x2c, 0xea, 0xdc, 0x0c, 0x03, 0x1e, 0x7d]);
pub const IID_ICODECAPI: GUID = GUID::new(0x901db4c7, 0x31ce, 0x41a2, [0x85, 0xdc, 0x8f, 0xa0, 0xbf, 0x41, 0xb8, 0xda]);

// Media Foundation GUIDs (um/mfapi.h, um/mftransform.h)
pub const MFT_CATEGORY_VIDEO_ENCODER: GUID = GUID::new(0xf79eac7d, 0xe545, 0x4387, [0xbd, 0xee, 0xd6, 0x47, 0xd7, 0xbd, 0xe4, 0x2a]);
pub const MF_MEDIA_TYPE_VIDEO: GUID = GUID::new(0x73646976, 0x0000, 0x0010, [0x80, 0x00, 0x00, 0xaa, 0x00, 0x38, 0x9b, 0x71]);
// DEFINE_MEDIATYPE_GUID(name, format): {format, 0x0000, 0x0010, {0x80,0x00,0x00,0xAA,0x00,0x38,0x9B,0x71}}
pub const MF_VIDEO_FORMAT_NV12: GUID = GUID::new(0x3231564e, 0x0000, 0x0010, [0x80, 0x00, 0x00, 0xaa, 0x00, 0x38, 0x9b, 0x71]);
pub const MF_VIDEO_FORMAT_H264: GUID = GUID::new(0x34363248, 0x0000, 0x0010, [0x80, 0x00, 0x00, 0xaa, 0x00, 0x38, 0x9b, 0x71]);
pub const MF_MT_MAJOR_TYPE: GUID = GUID::new(0x48eba18e, 0xf8c9, 0x4687, [0xbf, 0x11, 0x0a, 0x74, 0xc9, 0xf9, 0x6a, 0x8f]);
pub const MF_MT_SUBTYPE: GUID = GUID::new(0xf7e34c9a, 0x42e8, 0x4714, [0xb7, 0x4b, 0xcb, 0x29, 0xd7, 0x2c, 0x35, 0xe5]);
pub const MF_MT_FRAME_SIZE: GUID = GUID::new(0x1652c33d, 0xd6b2, 0x4012, [0xb8, 0x34, 0x72, 0x03, 0x08, 0x49, 0xa3, 0x7d]);
pub const MF_MT_FRAME_RATE: GUID = GUID::new(0xc459a2e8, 0x3d2c, 0x4e44, [0xb1, 0x32, 0xfe, 0xe5, 0x15, 0x6c, 0x7b, 0xb0]);
pub const MF_MT_PIXEL_ASPECT_RATIO: GUID = GUID::new(0xc6376a1e, 0x8d0a, 0x4027, [0xbe, 0x45, 0x6d, 0x9a, 0x0a, 0xd3, 0x9b, 0xb6]);
pub const MF_MT_INTERLACE_MODE: GUID = GUID::new(0xe2724bb8, 0xe676, 0x4806, [0xb4, 0xb2, 0xa8, 0xd6, 0xef, 0xb4, 0x4c, 0xcd]);
pub const MF_MT_AVG_BITRATE: GUID = GUID::new(0x20332624, 0xfb0d, 0x4d9e, [0xbd, 0x0d, 0xcb, 0xf6, 0x78, 0x6c, 0x10, 0x2e]);
pub const MF_MT_MPEG2_PROFILE: GUID = GUID::new(0xad76a80b, 0x2d5c, 0x4e0b, [0xb3, 0x75, 0x64, 0xe5, 0x20, 0x13, 0x70, 0x36]);
pub const MF_MT_MPEG2_LEVEL: GUID = GUID::new(0x96f66574, 0x11c5, 0x4015, [0x86, 0x66, 0xbf, 0xf5, 0x16, 0x43, 0x6d, 0xa7]);
pub const MF_TRANSFORM_ASYNC: GUID = GUID::new(0xf81a699a, 0x649a, 0x497d, [0x8c, 0x73, 0x29, 0xf8, 0xfe, 0xd6, 0xad, 0x7a]);
pub const MF_TRANSFORM_ASYNC_UNLOCK: GUID = GUID::new(0xe5666d6b, 0x3422, 0x4eb6, [0xa4, 0x21, 0xda, 0x7d, 0xb1, 0xf8, 0xe2, 0x07]);

// CodecAPI GUIDs (um/codecapi.h)
pub const CODECAPI_AVENC_COMMON_RATE_CONTROL_MODE: GUID = GUID::new(0x1c0608e9, 0x370c, 0x4710, [0x8a, 0x58, 0xcb, 0x61, 0x81, 0xc4, 0x24, 0x23]);
pub const CODECAPI_AVENC_COMMON_MEAN_BITRATE: GUID = GUID::new(0xf7222374, 0x2144, 0x4815, [0xb5, 0x50, 0xa3, 0x7f, 0x8e, 0x12, 0xee, 0x52]);
pub const CODECAPI_AVENC_COMMON_MAX_BITRATE: GUID = GUID::new(0x9651eae4, 0x39b9, 0x4ebf, [0x85, 0xef, 0xd7, 0xf4, 0x44, 0xec, 0x74, 0x65]);
pub const CODECAPI_AVENC_COMMON_BUFFER_SIZE: GUID = GUID::new(0x0db96574, 0xb6a4, 0x4c8b, [0x81, 0x06, 0x37, 0x73, 0xde, 0x03, 0x10, 0xcd]);
pub const CODECAPI_AV_LOW_LATENCY_MODE: GUID = GUID::new(0x9c27891a, 0xed7a, 0x40e1, [0x88, 0xe8, 0xb2, 0x27, 0x27, 0xa0, 0x24, 0xee]);
pub const CODECAPI_AVENC_COMMON_REALTIME: GUID = GUID::new(0x143a0ff6, 0xa131, 0x43da, [0xb8, 0x1e, 0x98, 0xfb, 0xb8, 0xec, 0x37, 0x8e]);
pub const CODECAPI_AVENC_MPV_GOP_SIZE: GUID = GUID::new(0x95f31b26, 0x95a4, 0x41aa, [0x93, 0x03, 0x24, 0x6a, 0x7f, 0xc6, 0xee, 0xf1]);
pub const CODECAPI_AVENC_MPV_DEFAULT_B_PICTURE_COUNT: GUID = GUID::new(0x8d390aac, 0xdc5c, 0x4200, [0xb5, 0x7f, 0x81, 0x4d, 0x04, 0xba, 0xba, 0xb2]);
pub const CODECAPI_AVENC_H264_CABAC_ENABLE: GUID = GUID::new(0xee6cad62, 0xd305, 0x4248, [0xa5, 0x0e, 0xe1, 0xb2, 0x55, 0xf7, 0xca, 0xf8]);

#[repr(C)]
#[derive(Clone, Copy, Default)]
pub struct RECT {
    pub left: i32,
    pub top: i32,
    pub right: i32,
    pub bottom: i32,
}

#[repr(C)]
#[derive(Clone, Copy, Default)]
pub struct POINT {
    pub x: i32,
    pub y: i32,
}

#[repr(C)]
#[derive(Clone, Copy, Default)]
pub struct DXGI_RATIONAL {
    pub numerator: u32,
    pub denominator: u32,
}

#[repr(C)]
#[derive(Clone, Copy, Default)]
pub struct DXGI_SAMPLE_DESC {
    pub count: u32,
    pub quality: u32,
}

#[repr(C)]
#[derive(Clone, Copy)]
pub struct DXGI_OUTPUT_DESC {
    pub device_name: [u16; 32],
    pub desktop_coordinates: RECT,
    pub attached_to_desktop: BOOL,
    pub rotation: u32,
    pub monitor: HMONITOR,
}

#[repr(C)]
#[derive(Clone, Copy, Default)]
pub struct DXGI_OUTDUPL_POINTER_POSITION {
    pub position: POINT,
    pub visible: BOOL,
}

#[repr(C)]
#[derive(Clone, Copy, Default)]
pub struct DXGI_OUTDUPL_FRAME_INFO {
    pub last_present_time: i64,
    pub last_mouse_update_time: i64,
    pub accumulated_frames: u32,
    pub rects_coalesced: BOOL,
    pub protected_content_masked_out: BOOL,
    pub pointer_position: DXGI_OUTDUPL_POINTER_POSITION,
    pub total_metadata_buffer_size: u32,
    pub pointer_shape_buffer_size: u32,
}

#[repr(C)]
#[derive(Clone, Copy, Default)]
pub struct D3D11_TEXTURE2D_DESC {
    pub width: u32,
    pub height: u32,
    pub mip_levels: u32,
    pub array_size: u32,
    pub format: u32,
    pub sample_desc: DXGI_SAMPLE_DESC,
    pub usage: u32,
    pub bind_flags: u32,
    pub cpu_access_flags: u32,
    pub misc_flags: u32,
}

#[repr(C)]
#[derive(Clone, Copy, Default)]
pub struct D3D11_MAPPED_SUBRESOURCE {
    pub p_data: *mut c_void,
    pub row_pitch: u32,
    pub depth_pitch: u32,
}

#[repr(C)]
#[derive(Clone, Copy, Default)]
pub struct D3D11_VIDEO_PROCESSOR_CONTENT_DESC {
    pub input_frame_format: u32,
    pub input_frame_rate: DXGI_RATIONAL,
    pub input_width: u32,
    pub input_height: u32,
    pub output_frame_rate: DXGI_RATIONAL,
    pub output_width: u32,
    pub output_height: u32,
    pub usage: u32,
}

#[repr(C)]
#[derive(Clone, Copy, Default)]
pub struct D3D11_VIDEO_PROCESSOR_INPUT_VIEW_DESC {
    pub four_cc: u32,
    pub view_dimension: u32,
    pub mip_slice: u32,
    pub array_slice: u32,
}

#[repr(C)]
#[derive(Clone, Copy, Default)]
pub struct D3D11_VIDEO_PROCESSOR_OUTPUT_VIEW_DESC {
    pub view_dimension: u32,
    pub mip_slice: u32,
    pub first_array_slice: u32,
    pub array_size: u32,
}

#[repr(C)]
#[derive(Clone, Copy)]
pub struct D3D11_VIDEO_PROCESSOR_STREAM {
    pub enable: BOOL,
    pub output_index: u32,
    pub input_frame_or_field: u32,
    pub past_frames: u32,
    pub future_frames: u32,
    pub pp_past_surfaces: *mut *mut c_void,
    pub p_input_surface: *mut c_void,
    pub pp_future_surfaces: *mut *mut c_void,
    pub pp_past_surfaces_right: *mut *mut c_void,
    pub p_input_surface_right: *mut c_void,
    pub pp_future_surfaces_right: *mut *mut c_void,
}

impl Default for D3D11_VIDEO_PROCESSOR_STREAM {
    fn default() -> Self {
        Self {
            enable: 0,
            output_index: 0,
            input_frame_or_field: 0,
            past_frames: 0,
            future_frames: 0,
            pp_past_surfaces: ptr::null_mut(),
            p_input_surface: ptr::null_mut(),
            pp_future_surfaces: ptr::null_mut(),
            pp_past_surfaces_right: ptr::null_mut(),
            p_input_surface_right: ptr::null_mut(),
            pp_future_surfaces_right: ptr::null_mut(),
        }
    }
}

#[repr(C)]
#[derive(Clone, Copy)]
pub struct MFT_REGISTER_TYPE_INFO {
    pub guid_major_type: GUID,
    pub guid_subtype: GUID,
}

#[repr(C)]
#[derive(Clone, Copy, Default)]
pub struct MFT_OUTPUT_STREAM_INFO {
    pub dw_flags: u32,
    pub cb_size: u32,
    pub cb_alignment: u32,
}

#[repr(C)]
#[derive(Clone, Copy)]
pub struct MFT_OUTPUT_DATA_BUFFER {
    pub dw_stream_id: u32,
    pub p_sample: *mut c_void,
    pub dw_status: u32,
    pub p_events: *mut c_void,
}

impl Default for MFT_OUTPUT_DATA_BUFFER {
    fn default() -> Self {
        Self {
            dw_stream_id: 0,
            p_sample: ptr::null_mut(),
            dw_status: 0,
            p_events: ptr::null_mut(),
        }
    }
}

/// 24-byte x64 VARIANT layout (`vt` + 6 bytes padding + 8-byte union + 8-byte tail).
#[repr(C)]
#[derive(Clone, Copy)]
pub struct VARIANT {
    pub vt: u16,
    pub w_reserved1: u16,
    pub w_reserved2: u16,
    pub w_reserved3: u16,
    pub data: u64,
    pub pad: u64,
}

impl VARIANT {
    pub fn from_u32(val: u32) -> Self {
        Self { vt: VT_UI4, w_reserved1: 0, w_reserved2: 0, w_reserved3: 0, data: val as u64, pad: 0 }
    }
    pub fn from_bool(val: bool) -> Self {
        let bits = if val { VARIANT_TRUE as u16 } else { VARIANT_FALSE as u16 };
        Self { vt: VT_BOOL, w_reserved1: 0, w_reserved2: 0, w_reserved3: 0, data: bits as u64, pad: 0 }
    }
}

#[repr(C)]
#[derive(Clone, Copy)]
pub struct CURSORINFO {
    pub cb_size: u32,
    pub flags: u32,
    pub h_cursor: HICON,
    pub pt_screen_pos: POINT,
}

#[repr(C)]
#[derive(Clone, Copy)]
pub struct ICONINFO {
    pub f_icon: BOOL,
    pub x_hotspot: u32,
    pub y_hotspot: u32,
    pub hbm_mask: HBITMAP,
    pub hbm_color: HBITMAP,
}

/// Owned COM interface pointer with automatic `IUnknown::Release` on drop.
pub struct ComPtr(*mut c_void);

impl ComPtr {
    pub unsafe fn from_raw(ptr: *mut c_void) -> Option<Self> {
        if ptr.is_null() { None } else { Some(Self(ptr)) }
    }

    pub fn as_ptr(&self) -> *mut c_void {
        self.0
    }

    #[inline]
    pub unsafe fn vtable(&self) -> *const *const c_void {
        *(self.0 as *const *const *const c_void)
    }

    pub unsafe fn query_interface(&self, iid: &GUID) -> Result<ComPtr, HRESULT> {
        let f: extern "system" fn(*mut c_void, *const GUID, *mut *mut c_void) -> HRESULT =
            std::mem::transmute(*self.vtable().add(0));
        let mut out: *mut c_void = ptr::null_mut();
        let hr = f(self.0, iid, &mut out);
        if hr >= 0 && !out.is_null() {
            Ok(ComPtr(out))
        } else {
            Err(if hr < 0 { hr } else { E_NOINTERFACE })
        }
    }
}

impl Drop for ComPtr {
    fn drop(&mut self) {
        if !self.0.is_null() {
            unsafe {
                let release: extern "system" fn(*mut c_void) -> u32 =
                    std::mem::transmute(*self.vtable().add(2));
                release(self.0);
            }
            self.0 = ptr::null_mut();
        }
    }
}

pub fn succeeded(hr: HRESULT) -> bool {
    hr >= 0
}

pub fn pack_u64(hi: u32, lo: u32) -> u64 {
    ((hi as u64) << 32) | (lo as u64)
}

pub const LOAD_LIBRARY_SEARCH_SYSTEM32: u32 = 0x0000_0800;

#[link(name = "kernel32")]
extern "system" {
    pub fn LoadLibraryExW(name: *const u16, file: HANDLE, flags: u32) -> HMODULE;
    pub fn SetDefaultDllDirectories(directory_flags: u32) -> BOOL;
    pub fn GetProcAddress(module: HMODULE, proc_name: *const u8) -> *const c_void;
}

#[link(name = "ole32")]
extern "system" {
    pub fn CoInitializeEx(reserved: *mut c_void, coinit: u32) -> HRESULT;
    pub fn CoUninitialize();
    pub fn CoTaskMemFree(pv: *mut c_void);
}

#[link(name = "user32")]
extern "system" {
    pub fn GetDC(hwnd: HWND) -> HDC;
    pub fn ReleaseDC(hwnd: HWND, hdc: HDC) -> i32;
    pub fn GetCursorInfo(pci: *mut CURSORINFO) -> BOOL;
    pub fn GetIconInfo(hicon: HICON, piconinfo: *mut ICONINFO) -> BOOL;
    pub fn DrawIconEx(
        hdc: HDC,
        x_left: i32,
        y_top: i32,
        h_icon: HICON,
        cx_width: i32,
        cy_width: i32,
        istep_if_ani_cur: u32,
        hbr_flicker_free_draw: *mut c_void,
        di_flags: u32,
    ) -> BOOL;
    pub fn GetSystemMetrics(index: i32) -> i32;
    pub fn SetProcessDpiAwarenessContext(value: isize) -> BOOL;
}

#[link(name = "gdi32")]
extern "system" {
    pub fn BitBlt(
        hdc: HDC,
        x: i32,
        y: i32,
        cx: i32,
        cy: i32,
        hdc_src: HDC,
        x1: i32,
        y1: i32,
        rop: u32,
    ) -> BOOL;
    pub fn DeleteObject(ho: *mut c_void) -> BOOL;
}

#[link(name = "winmm")]
extern "system" {
    pub fn timeBeginPeriod(u_period: u32) -> u32;
    pub fn timeEndPeriod(u_period: u32) -> u32;
}

pub const SM_CXSCREEN: i32 = 0;
pub const SM_CYSCREEN: i32 = 1;
pub const DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2: isize = -4;

// Dynamically resolved D3D11 / DXGI / MFPlat entry points (zero extra .lib files).
pub type FnCreateDXGIFactory1 = unsafe extern "system" fn(*const GUID, *mut *mut c_void) -> HRESULT;
pub type FnD3D11CreateDevice = unsafe extern "system" fn(
    *mut c_void,
    u32,
    HMODULE,
    u32,
    *const u32,
    u32,
    u32,
    *mut *mut c_void,
    *mut u32,
    *mut *mut c_void,
) -> HRESULT;
pub type FnMFStartup = unsafe extern "system" fn(u32, u32) -> HRESULT;
pub type FnMFShutdown = unsafe extern "system" fn() -> HRESULT;
pub type FnMFTEnumEx = unsafe extern "system" fn(
    GUID,
    u32,
    *const MFT_REGISTER_TYPE_INFO,
    *const MFT_REGISTER_TYPE_INFO,
    *mut *mut *mut c_void,
    *mut u32,
) -> HRESULT;
pub type FnMFCreateMediaType = unsafe extern "system" fn(*mut *mut c_void) -> HRESULT;
pub type FnMFCreateSample = unsafe extern "system" fn(*mut *mut c_void) -> HRESULT;
pub type FnMFCreateMemoryBuffer = unsafe extern "system" fn(u32, *mut *mut c_void) -> HRESULT;
pub type FnMFCreateDXGIDeviceManager = unsafe extern "system" fn(*mut u32, *mut *mut c_void) -> HRESULT;
pub type FnMFCreateDXGISurfaceBuffer =
    unsafe extern "system" fn(*const GUID, *mut c_void, u32, BOOL, *mut *mut c_void) -> HRESULT;

pub struct DynLibs {
    pub create_dxgi_factory1: FnCreateDXGIFactory1,
    pub d3d11_create_device: FnD3D11CreateDevice,
    pub mf_startup: FnMFStartup,
    pub mf_shutdown: FnMFShutdown,
    pub mft_enum_ex: FnMFTEnumEx,
    pub mf_create_media_type: FnMFCreateMediaType,
    pub mf_create_sample: FnMFCreateSample,
    pub mf_create_memory_buffer: FnMFCreateMemoryBuffer,
    pub mf_create_dxgi_device_manager: FnMFCreateDXGIDeviceManager,
    pub mf_create_dxgi_surface_buffer: FnMFCreateDXGISurfaceBuffer,
}

fn load_dll(name: &str) -> Result<HMODULE, String> {
    let wide: Vec<u16> = name.encode_utf16().chain(std::iter::once(0)).collect();
    let h = unsafe { LoadLibraryExW(wide.as_ptr(), ptr::null_mut(), LOAD_LIBRARY_SEARCH_SYSTEM32) };
    if h.is_null() {
        Err(format!("LoadLibraryExW({name}, SYSTEM32) failed"))
    } else {
        Ok(h)
    }
}

unsafe fn load_sym<T>(module: HMODULE, sym: &[u8]) -> Result<T, String> {
    let p = GetProcAddress(module, sym.as_ptr());
    if p.is_null() {
        let label = String::from_utf8_lossy(&sym[..sym.len().saturating_sub(1)]);
        Err(format!("GetProcAddress({label}) failed"))
    } else {
        Ok(std::mem::transmute_copy(&p))
    }
}

impl DynLibs {
    pub fn load() -> Result<Self, String> {
        let dxgi = load_dll("dxgi.dll")?;
        let d3d11 = load_dll("d3d11.dll")?;
        let mfplat = load_dll("mfplat.dll")?;
        unsafe {
            Ok(Self {
                create_dxgi_factory1: load_sym(dxgi, b"CreateDXGIFactory1\0")?,
                d3d11_create_device: load_sym(d3d11, b"D3D11CreateDevice\0")?,
                mf_startup: load_sym(mfplat, b"MFStartup\0")?,
                mf_shutdown: load_sym(mfplat, b"MFShutdown\0")?,
                mft_enum_ex: load_sym(mfplat, b"MFTEnumEx\0")?,
                mf_create_media_type: load_sym(mfplat, b"MFCreateMediaType\0")?,
                mf_create_sample: load_sym(mfplat, b"MFCreateSample\0")?,
                mf_create_memory_buffer: load_sym(mfplat, b"MFCreateMemoryBuffer\0")?,
                mf_create_dxgi_device_manager: load_sym(mfplat, b"MFCreateDXGIDeviceManager\0")?,
                mf_create_dxgi_surface_buffer: load_sym(mfplat, b"MFCreateDXGISurfaceBuffer\0")?,
            })
        }
    }
}
