//! Tauri 命令层：全部重活在线程池执行，不阻塞 UI；关闭窗口即整进程退出，无后台驻留。

use crate::{assoc, imaging, organizer, similar};
use serde::Serialize;
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicBool, AtomicU64, Ordering};
use std::sync::Mutex;
use tauri::{AppHandle, Emitter};

/// 启动时通过命令行传入的图片文件（双击打开）。
pub struct StartupFile(pub Mutex<Option<String>>);

static ESTIMATE_SEQ: AtomicU64 = AtomicU64::new(0);
static BATCH_CANCEL: AtomicBool = AtomicBool::new(false);
static SIMILAR_CANCEL: AtomicBool = AtomicBool::new(false);

const IMAGE_EXTS: &[&str] = &[
    ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff", ".ico", ".jfif", ".webp",
];

#[derive(Debug, Clone, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct ImageEntry {
    pub path: String,
    pub name: String,
    pub size: u64,
    /// Unix 毫秒
    pub mtime: i64,
    pub ctime: i64,
    pub ext: String,
}

fn to_ms(t: std::time::SystemTime) -> i64 {
    t.duration_since(std::time::UNIX_EPOCH)
        .map(|d| d.as_millis() as i64)
        .unwrap_or(0)
}

fn collect_images(dir: &Path, recursive: bool, out: &mut Vec<ImageEntry>) {
    let Ok(entries) = std::fs::read_dir(dir) else { return };
    for e in entries.flatten() {
        let p = e.path();
        let Ok(meta) = e.metadata() else { continue };
        if meta.is_dir() {
            if recursive {
                collect_images(&p, true, out);
            }
            continue;
        }
        let ext = p
            .extension()
            .and_then(|s| s.to_str())
            .map(|s| format!(".{}", s.to_ascii_lowercase()))
            .unwrap_or_default();
        if !IMAGE_EXTS.iter().any(|x| *x == ext) {
            continue;
        }
        out.push(ImageEntry {
            path: p.to_string_lossy().to_string(),
            name: e.file_name().to_string_lossy().to_string(),
            size: meta.len(),
            mtime: meta.modified().map(to_ms).unwrap_or(0),
            ctime: meta.created().map(to_ms).unwrap_or(0),
            ext,
        });
    }
}

#[tauri::command]
pub async fn list_folder(dir: String, recursive: bool) -> Result<Vec<ImageEntry>, String> {
    tauri::async_runtime::spawn_blocking(move || {
        let p = PathBuf::from(&dir);
        if !p.is_dir() {
            return Err(format!("目录不存在：{dir}"));
        }
        let mut out = Vec::new();
        collect_images(&p, recursive, &mut out);
        Ok(out)
    })
    .await
    .map_err(|e| e.to_string())?
}

#[derive(Serialize)]
pub struct ImageInfo {
    pub width: u32,
    pub height: u32,
    pub size: u64,
}

#[tauri::command]
pub async fn get_image_info(path: String) -> Result<ImageInfo, String> {
    tauri::async_runtime::spawn_blocking(move || {
        let p = PathBuf::from(&path);
        let (width, height) = imaging::dimensions(&p)?;
        let size = std::fs::metadata(&p).map(|m| m.len()).unwrap_or(0);
        Ok(ImageInfo { width, height, size })
    })
    .await
    .map_err(|e| e.to_string())?
}

// ---------- 压缩 / 转换 ----------

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
pub struct EstimateResult {
    pub out_bytes: u64,
    pub orig_bytes: u64,
    pub done: u32,
    pub fail: u32,
    pub canceled: bool,
    pub job_id: u64,
}

/// 实时估算：新的 job_id 会使旧估算尽快作废。
#[tauri::command]
pub async fn estimate_batch(
    paths: Vec<String>,
    format: String,
    quality: u8,
    max_edge: u32,
    job_id: u64,
) -> Result<EstimateResult, String> {
    ESTIMATE_SEQ.store(job_id, Ordering::SeqCst);
    tauri::async_runtime::spawn_blocking(move || {
        let mut r = EstimateResult {
            out_bytes: 0,
            orig_bytes: 0,
            done: 0,
            fail: 0,
            canceled: false,
            job_id,
        };
        for p in &paths {
            if ESTIMATE_SEQ.load(Ordering::SeqCst) != job_id {
                r.canceled = true;
                return Ok(r);
            }
            let path = Path::new(p);
            r.orig_bytes += std::fs::metadata(path).map(|m| m.len()).unwrap_or(0);
            let work = (|| -> Result<u64, String> {
                let img = imaging::decode(path)?;
                let img = imaging::apply_max_edge(img, max_edge);
                let fmt = imaging::resolve_format(&format, path);
                imaging::encoded_size(&img, fmt, quality)
            })();
            match work {
                Ok(n) => {
                    r.out_bytes += n;
                    r.done += 1;
                }
                Err(_) => r.fail += 1,
            }
        }
        Ok(r)
    })
    .await
    .map_err(|e| e.to_string())?
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
pub struct BatchResult {
    pub done: u32,
    pub fail: u32,
    pub canceled: bool,
}

#[derive(Clone, Serialize)]
struct Progress {
    done: usize,
    total: usize,
}

#[tauri::command]
pub async fn run_batch(
    app: AppHandle,
    paths: Vec<String>,
    out_dir: String,
    format: String,
    quality: u8,
    max_edge: u32,
) -> Result<BatchResult, String> {
    BATCH_CANCEL.store(false, Ordering::SeqCst);
    std::fs::create_dir_all(&out_dir).map_err(|e| format!("无法创建输出目录: {e}"))?;
    tauri::async_runtime::spawn_blocking(move || {
        let total = paths.len();
        let mut r = BatchResult { done: 0, fail: 0, canceled: false };
        for (i, p) in paths.iter().enumerate() {
            if BATCH_CANCEL.load(Ordering::SeqCst) {
                r.canceled = true;
                break;
            }
            let src = Path::new(p);
            let work = (|| -> Result<(), String> {
                let img = imaging::decode(src)?;
                let img = imaging::apply_max_edge(img, max_edge);
                let fmt = imaging::resolve_format(&format, src);
                let bytes = imaging::encode(&img, fmt, quality)?;
                let ext = imaging::resolve_ext(&format, src);
                let stem = src.file_stem().and_then(|s| s.to_str()).unwrap_or("image");
                let mut out = Path::new(&out_dir).join(format!("{stem}{ext}"));
                if out.to_string_lossy().eq_ignore_ascii_case(p) {
                    out = Path::new(&out_dir).join(format!("{stem}_out{ext}"));
                }
                std::fs::write(&out, bytes).map_err(|e| e.to_string())
            })();
            match work {
                Ok(_) => r.done += 1,
                Err(_) => r.fail += 1,
            }
            let _ = app.emit("batch-progress", Progress { done: i + 1, total });
        }
        Ok(r)
    })
    .await
    .map_err(|e| e.to_string())?
}

#[tauri::command]
pub fn cancel_batch() {
    BATCH_CANCEL.store(true, Ordering::SeqCst);
}

// ---------- 相似图片 ----------

#[tauri::command]
pub async fn find_similar(
    app: AppHandle,
    paths: Vec<String>,
    threshold: u32,
) -> Result<Option<Vec<similar::SimilarGroup>>, String> {
    SIMILAR_CANCEL.store(false, Ordering::SeqCst);
    tauri::async_runtime::spawn_blocking(move || {
        let hashes = similar::compute_hashes(&paths, &SIMILAR_CANCEL, |d, t| {
            let _ = app.emit("similar-progress", Progress { done: d, total: t });
        });
        let Some(hashes) = hashes else { return Ok(None) };
        Ok(similar::group(&paths, &hashes, threshold, &SIMILAR_CANCEL))
    })
    .await
    .map_err(|e| e.to_string())?
}

#[tauri::command]
pub fn cancel_similar() {
    SIMILAR_CANCEL.store(true, Ordering::SeqCst);
}

// ---------- 文件整理 ----------

#[tauri::command]
pub async fn organize_scan(dir: String) -> Result<Vec<organizer::OrganizeItem>, String> {
    tauri::async_runtime::spawn_blocking(move || organizer::scan(Path::new(&dir)))
        .await
        .map_err(|e| e.to_string())?
}

#[tauri::command]
pub async fn organize_execute(
    items: Vec<organizer::OrganizeExecItem>,
) -> Result<organizer::OrganizeResult, String> {
    tauri::async_runtime::spawn_blocking(move || organizer::execute(&items))
        .await
        .map_err(|e| e.to_string())
}

// ---------- 通用 ----------

#[derive(Serialize)]
pub struct DeleteResult {
    pub ok: u32,
    pub fail: u32,
}

/// 删除（移入回收站）。
#[tauri::command]
pub async fn delete_files(paths: Vec<String>) -> Result<DeleteResult, String> {
    tauri::async_runtime::spawn_blocking(move || {
        let mut r = DeleteResult { ok: 0, fail: 0 };
        for p in &paths {
            match trash::delete(Path::new(p)) {
                Ok(_) => r.ok += 1,
                Err(_) => r.fail += 1,
            }
        }
        Ok(r)
    })
    .await
    .map_err(|e| e.to_string())?
}

/// 在资源管理器中定位文件。
#[tauri::command]
pub fn reveal_in_explorer(path: String) -> Result<(), String> {
    std::process::Command::new("explorer.exe")
        .arg(format!("/select,\"{path}\""))
        .spawn()
        .map_err(|e| e.to_string())?;
    Ok(())
}

/// 原生文件夹选择框。
#[tauri::command]
pub async fn pick_folder(initial: Option<String>) -> Result<Option<String>, String> {
    tauri::async_runtime::spawn_blocking(move || {
        let mut dlg = rfd::FileDialog::new().set_title("选择文件夹");
        if let Some(dir) = initial {
            if !dir.is_empty() && Path::new(&dir).is_dir() {
                dlg = dlg.set_directory(dir);
            }
        }
        Ok(dlg.pick_folder().map(|p| p.to_string_lossy().to_string()))
    })
    .await
    .map_err(|e| e.to_string())?
}

#[tauri::command]
pub fn register_association() -> Result<(), String> {
    assoc::register()
}

#[tauri::command]
pub fn open_default_apps_settings() {
    assoc::open_default_apps_settings();
}

/// 取启动文件（只取一次）。
#[tauri::command]
pub fn take_startup_file(state: tauri::State<'_, StartupFile>) -> Option<String> {
    state.0.lock().ok()?.take()
}