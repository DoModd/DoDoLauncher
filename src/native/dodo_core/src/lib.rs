use sha2::{Digest, Sha256};
use std::ffi::{CStr, CString};
use std::fs;
use std::os::raw::{c_char, c_int};
use std::path::Path;

#[no_mangle]
pub extern "C" fn dodo_core_version() -> *const c_char {
    static V: [u8; 6] = *b"1.1.1\0";
    V.as_ptr() as *const c_char
}

// --- Hashing helpers ---

#[no_mangle]
pub extern "C" fn dodo_core_sha256_file(path: *const c_char, out_hex: *mut c_char) -> c_int {
    if path.is_null() || out_hex.is_null() {
        return -1;
    }
    let p = unsafe { CStr::from_ptr(path) };
    let path_str = match p.to_str() {
        Ok(s) => s,
        Err(_) => return -2,
    };
    let bytes = match fs::read(path_str) {
        Ok(b) => b,
        Err(_) => return -3,
    };
    let mut h = Sha256::new();
    h.update(&bytes);
    let hex = hex_encode(h.finalize().as_slice());
    unsafe {
        let dst = std::slice::from_raw_parts_mut(out_hex as *mut u8, 65);
        dst[..64].copy_from_slice(hex.as_bytes());
        dst[64] = 0;
    }
    0
}

fn hex_encode(bytes: &[u8]) -> String {
    const HEX: &[u8] = b"0123456789abcdef";
    let mut s = String::with_capacity(bytes.len() * 2);
    for &b in bytes {
        s.push(HEX[(b >> 4) as usize] as char);
        s.push(HEX[(b & 0x0f) as usize] as char);
    }
    s
}

// --- MD5 helper ---

#[no_mangle]
pub extern "C" fn dodo_core_md5_file(path: *const c_char, out_hex: *mut c_char) -> c_int {
    if path.is_null() || out_hex.is_null() {
        return -1;
    }
    let p = unsafe { CStr::from_ptr(path) };
    let path_str = match p.to_str() {
        Ok(s) => s,
        Err(_) => return -2,
    };
    let bytes = match fs::read(path_str) {
        Ok(b) => b,
        Err(_) => return -3,
    };
    let digest = md5::compute(&bytes);
    let hex = hex_encode(&digest.0);
    unsafe {
        let dst = std::slice::from_raw_parts_mut(out_hex as *mut u8, 33);
        dst[..32].copy_from_slice(hex.as_bytes());
        dst[32] = 0;
    }
    0
}

// --- Directory scanning ---

#[no_mangle]
pub extern "C" fn dodo_core_count_files(root: *const c_char) -> i64 {
    if root.is_null() {
        return -1;
    }
    let p = unsafe { CStr::from_ptr(root) };
    let root_str = match p.to_str() {
        Ok(s) => s,
        Err(_) => return -2,
    };
    let mut count: i64 = 0;
    for entry in walkdir::WalkDir::new(root_str).into_iter().flatten() {
        if entry.file_type().is_file() {
            count += 1;
        }
    }
    count
}

#[no_mangle]
pub extern "C" fn dodo_core_scan_files_json(root: *const c_char) -> *mut c_char {
    if root.is_null() {
        return std::ptr::null_mut();
    }
    let p = unsafe { CStr::from_ptr(root) };
    let root_str = match p.to_str() {
        Ok(s) => s,
        Err(_) => return std::ptr::null_mut(),
    };
    let mut files: Vec<String> = Vec::new();
    for entry in walkdir::WalkDir::new(root_str).into_iter().flatten() {
        if entry.file_type().is_file() {
            if let Some(s) = entry.path().to_str() {
                files.push(s.to_string());
            }
        }
    }
    let json = match serde_json::to_string(&files) {
        Ok(j) => j,
        Err(_) => return std::ptr::null_mut(),
    };
    match CString::new(json) {
        Ok(c) => c.into_raw(),
        Err(_) => std::ptr::null_mut(),
    }
}

#[no_mangle]
pub extern "C" fn dodo_core_free_string(s: *mut c_char) {
    if !s.is_null() {
        unsafe {
            let _ = CString::from_raw(s);
        }
    }
}

// --- Utility: file size ---

#[no_mangle]
pub extern "C" fn dodo_core_file_size(path: *const c_char) -> i64 {
    if path.is_null() {
        return -1;
    }
    let p = unsafe { CStr::from_ptr(path) };
    let path_str = match p.to_str() {
        Ok(s) => s,
        Err(_) => return -2,
    };
    match fs::metadata(path_str) {
        Ok(m) => m.len() as i64,
        Err(_) => -3,
    }
}

#[no_mangle]
pub extern "C" fn dodo_core_path_exists(path: *const c_char) -> c_int {
    if path.is_null() {
        return 0;
    }
    let p = unsafe { CStr::from_ptr(path) };
    let path_str = match p.to_str() {
        Ok(s) => s,
        Err(_) => return 0,
    };
    if Path::new(path_str).exists() { 1 } else { 0 }
}
