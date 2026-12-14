//! 自定义协议：
//! - thumb://localhost/<size>/<编码后的完整路径>  → JPEG 缩略图（内存缓存）
//! - img://localhost/<编码后的完整路径>          → 原图字节流（TIFF 转码 PNG）

use percent_encoding::percent_decode_str;
use std::collections::HashMap;
use std::path::PathBuf;
use std::sync::{Mutex, OnceLock};
use tauri::http::{Response, StatusCode};

type CacheKey = (String, i64, u32);

fn cache() -> &'static Mutex<HashMap<CacheKey, Vec<u8>>> {
    static C: OnceLock<Mutex<HashMap<CacheKey, Vec<u8>>>> = OnceLock::new();
    C.get_or_init(|| Mutex::new(HashMap::new()))
}

/// 缩略图解码并发限制（避免大图并发解码导致内存尖峰）。
fn thumb_pool() -> &'static rayon::ThreadPool {
    static P: OnceLock<rayon::ThreadPool> = OnceLock::new();
    P.get_or_init(|| {
        rayon::ThreadPoolBuilder::new()
            .num_threads(4)
            .thread_name(|i| format!("thumb-{i}"))
            .build()
            .expect("thumb pool")
    })
}

fn decoded_path(uri: &tauri::http::Uri) -> Option<String> {
    let raw = uri.path().trim_start_matches('/');
    let s = percent_decode_str(raw).decode_utf8().ok()?.to_string();
    if s.is_empty() {
        None
    } else {
        Some(s)
    }
}

fn ok_response(mime: &str, body: Vec<u8>) -> Response<Vec<u8>> {
    Response::builder()
        .status(StatusCode::OK)
        .header("Content-Type", mime)
        .header("Access-Control-Allow-Origin", "*")
        .header("Cache-Control", "no-store")
        .body(body)
        .unwrap()
}

fn not_found() -> Response<Vec<u8>> {
    Response::builder()
        .status(StatusCode::NOT_FOUND)
        .body(Vec::new())
        .unwrap()
}

pub fn thumb_handler<R: tauri::Runtime>(
    _ctx: tauri::UriSchemeContext<'_, R>,
    request: tauri::http::Request<Vec<u8>>,
    responder: tauri::UriSchemeResponder,
) {
    let Some(decoded) = decoded_path(request.uri()) else {
        responder.respond(not_found());
        return;
    };
    // "<size>/<path>"
    let Some((size_str, path_str)) = decoded.split_once('/') else {
        responder.respond(not_found());
        return;
    };
    let size: u32 = size_str.parse().unwrap_or(128).clamp(16, 576);
    let path = PathBuf::from(path_str);

    let mtime = std::fs::metadata(&path)
        .and_then(|m| m.modified())
        .ok()
        .and_then(|t| t.duration_since(std::time::UNIX_EPOCH).ok())
        .map(|d| d.as_millis() as i64)
        .unwrap_or(0);
    let key: CacheKey = (path_str.to_string(), mtime, size);

    if let Ok(c) = cache().lock() {
        if let Some(bytes) = c.get(&key) {
            responder.respond(ok_response("image/jpeg", bytes.clone()));
            return;
        }
    }

    tauri::async_runtime::spawn_blocking(move || {
        let result = thumb_pool().install(|| crate::imaging::thumbnail_jpeg(&path, size));
        match result {
            Ok(bytes) => {
                if let Ok(mut c) = cache().lock() {
                    if c.len() > 3000 {
                        c.clear();
                    }
                    c.insert(key, bytes.clone());
                }
                responder.respond(ok_response("image/jpeg", bytes));
            }
            Err(_) => responder.respond(not_found()),
        }
    });
}

pub fn img_handler<R: tauri::Runtime>(
    _ctx: tauri::UriSchemeContext<'_, R>,
    request: tauri::http::Request<Vec<u8>>,
    responder: tauri::UriSchemeResponder,
) {
    let Some(decoded) = decoded_path(request.uri()) else {
        responder.respond(not_found());
        return;
    };
    let path = PathBuf::from(decoded);
    tauri::async_runtime::spawn_blocking(move || {
        let Ok(bytes) = std::fs::read(&path) else {
            responder.respond(not_found());
            return;
        };
        // 以文件内容为准识别格式（扩展名可能与真实格式不符）
        let (mime, needs_transcode) = crate::imaging::sniff(&bytes)
            .unwrap_or((crate::imaging::mime_for(&path), false));
        if needs_transcode {
            // 浏览器无法显示 TIFF：转码为 PNG
            match image::load_from_memory(&bytes) {
                Ok(img) => {
                    let mut out = Vec::new();
                    if img
                        .write_to(&mut std::io::Cursor::new(&mut out), image::ImageFormat::Png)
                        .is_ok()
                    {
                        responder.respond(ok_response("image/png", out));
                    } else {
                        responder.respond(not_found());
                    }
                }
                Err(_) => responder.respond(not_found()),
            }
            return;
        }
        responder.respond(ok_response(mime, bytes));
    });
}