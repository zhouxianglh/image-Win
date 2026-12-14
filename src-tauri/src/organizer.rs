//! 文件整理：按文件字节哈希（SHA-256）去重，统一重命名为 YYYYMMDDHH-四位流水号.后缀。
//! 规则与旧版一致：
//! - 排除隐藏文件、符号链接/联接、.lnk/.url 链接文件；
//! - 已符合命名格式的文件不处理，但 .jfif/.webp 仍需改后缀为 .jpg（仅改后缀，不转码）；
//! - 时间前缀取「创建时间 / 最后修改时间」中较早者（本地时区）；
//! - 目标名与目录内任何现存名（含子目录）冲突时顺延流水号，绝不覆盖。

use serde::{Deserialize, Serialize};
use sha2::{Digest, Sha256};
use std::collections::{HashMap, HashSet};
use std::fs;
use std::io::Read;
use std::path::{Path, PathBuf};
use std::time::SystemTime;

const FILE_ATTRIBUTE_HIDDEN: u32 = 0x2;
const FILE_ATTRIBUTE_REPARSE_POINT: u32 = 0x400;

/// 仅把后缀改为 jpg、不做转码的扩展名。
fn is_rename_to_jpg(ext: &str) -> bool {
    ext.eq_ignore_ascii_case(".webp") || ext.eq_ignore_ascii_case(".jfif")
}

/// 是否符合 YYYYMMDDHH-四位流水号.后缀
fn conforming_name(name: &str) -> bool {
    let b = name.as_bytes();
    if b.len() < 16 {
        return false;
    }
    b[..10].iter().all(u8::is_ascii_digit)
        && b[10] == b'-'
        && b[11..15].iter().all(u8::is_ascii_digit)
        && b[15] == b'.'
}

fn ext_of(path: &Path) -> String {
    match path.extension().and_then(|e| e.to_str()) {
        Some(e) => format!(".{}", e.to_ascii_lowercase()),
        None => String::new(),
    }
}

/// 该文件是否参与整理。
pub fn should_process(path: &Path) -> bool {
    let Ok(meta) = fs::symlink_metadata(path) else { return false };
    #[cfg(windows)]
    {
        use std::os::windows::fs::MetadataExt;
        let attrs = meta.file_attributes();
        if attrs & FILE_ATTRIBUTE_HIDDEN != 0 || attrs & FILE_ATTRIBUTE_REPARSE_POINT != 0 {
            return false;
        }
    }
    let ext = ext_of(path);
    if ext == ".lnk" || ext == ".url" {
        return false;
    }
    let name = path.file_name().and_then(|n| n.to_str()).unwrap_or("");
    if conforming_name(name) {
        return is_rename_to_jpg(&ext);
    }
    true
}

/// 创建 / 修改时间取较早者。
fn earliest_time(path: &Path) -> SystemTime {
    match fs::metadata(path) {
        Ok(m) => {
            let created = m.created().unwrap_or(SystemTime::UNIX_EPOCH);
            let modified = m.modified().unwrap_or(SystemTime::UNIX_EPOCH);
            created.min(modified)
        }
        Err(_) => SystemTime::UNIX_EPOCH,
    }
}

fn time_prefix(t: SystemTime) -> String {
    let dt: chrono::DateTime<chrono::Local> = t.into();
    dt.format("%Y%m%d%H").to_string()
}

fn compute_hash(path: &Path) -> Result<String, String> {
    let mut f = fs::File::open(path).map_err(|e| e.to_string())?;
    let mut hasher = Sha256::new();
    let mut buf = vec![0u8; 1024 * 1024];
    loop {
        let n = f.read(&mut buf).map_err(|e| e.to_string())?;
        if n == 0 {
            break;
        }
        hasher.update(&buf[..n]);
    }
    Ok(format!("{:x}", hasher.finalize()))
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct OrganizeItem {
    pub path: String,
    pub name: String,
    pub size: u64,
    /// "rename" | "duplicate"
    pub status: String,
    pub new_name: Option<String>,
    pub is_image: bool,
}

const IMAGE_EXTS: &[&str] = &[
    ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff", ".ico", ".jfif", ".webp",
];

pub fn is_image_ext(ext: &str) -> bool {
    IMAGE_EXTS.iter().any(|e| e.eq_ignore_ascii_case(ext))
}

/// 扫描目录（仅当前层），返回全部参与整理的项（含待删除重复项与待重命名项）。
pub fn scan(dir: &Path) -> Result<Vec<OrganizeItem>, String> {
    let entries = fs::read_dir(dir).map_err(|e| format!("无法读取目录: {e}"))?;
    let mut files: Vec<PathBuf> = Vec::new();
    let mut reserved: HashSet<String> = HashSet::new();
    for e in entries.flatten() {
        let p = e.path();
        let name = e.file_name().to_string_lossy().to_string();
        reserved.insert(name.to_ascii_lowercase());
        if p.is_file() && should_process(&p) {
            files.push(p);
        }
    }

    // 按哈希分组
    let mut groups: HashMap<String, Vec<OrganizeItem>> = HashMap::new();
    for f in &files {
        let Ok(hash) = compute_hash(f) else { continue }; // 无法读取的跳过
        let size = fs::metadata(f).map(|m| m.len()).unwrap_or(0);
        let ext = ext_of(f);
        let item = OrganizeItem {
            path: f.to_string_lossy().to_string(),
            name: f.file_name().and_then(|n| n.to_str()).unwrap_or("").to_string(),
            size,
            status: String::new(),
            new_name: None,
            is_image: is_image_ext(&ext),
        };
        groups.entry(hash).or_default().push(item);
    }

    // 每组保留文件名排序第一个，其余标记删除；keeper 统一分配新名
    let mut keepers: Vec<(String, SystemTime)> = Vec::new(); // (path, earliest)
    for list in groups.values_mut() {
        list.sort_by(|a, b| a.name.to_ascii_lowercase().cmp(&b.name.to_ascii_lowercase()));
        for (j, it) in list.iter_mut().enumerate() {
            if j == 0 {
                it.status = "rename".into();
                keepers.push((it.path.clone(), earliest_time(Path::new(&it.path))));
            } else {
                it.status = "duplicate".into();
            }
        }
    }

    // 时间早者优先，其次按文件名；流水号全局递增并避开一切现存名
    keepers.sort_by(|a, b| {
        a.1.cmp(&b.1)
            .then_with(|| a.0.to_ascii_lowercase().cmp(&b.0.to_ascii_lowercase()))
    });
    let mut new_names: HashMap<String, String> = HashMap::new();
    let mut seq: u32 = 1;
    for (path, t) in &keepers {
        let p = Path::new(path);
        let mut ext = ext_of(p);
        if is_rename_to_jpg(&ext) {
            ext = ".jpg".into();
        }
        let prefix = time_prefix(*t);
        let name = loop {
            let candidate = format!("{prefix}-{seq:04}{ext}");
            seq += 1;
            if !reserved.contains(&candidate.to_ascii_lowercase()) {
                break candidate;
            }
        };
        reserved.insert(name.to_ascii_lowercase());
        new_names.insert(path.clone(), name);
    }

    // 回填新名；按原始文件名排序输出，便于浏览
    let mut all: Vec<OrganizeItem> = groups.into_values().flatten().collect();
    for it in &mut all {
        if let Some(n) = new_names.get(&it.path) {
            it.new_name = Some(n.clone());
        }
    }
    all.sort_by(|a, b| a.name.to_ascii_lowercase().cmp(&b.name.to_ascii_lowercase()));
    Ok(all)
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct OrganizeExecItem {
    pub path: String,
    pub status: String,
    pub new_name: Option<String>,
    pub skip: bool,
}

#[derive(Debug, Default, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct OrganizeResult {
    pub deleted: u32,
    pub renamed: u32,
    pub failed: u32,
}

/// 兜底：目标名已存在时向后找可用名（stem_1、stem_2…），绝不覆盖。
fn find_free_name(dir: &Path, desired: &str) -> PathBuf {
    let p = Path::new(desired);
    let stem = p.file_stem().and_then(|s| s.to_str()).unwrap_or("file");
    let ext = p.extension().and_then(|s| s.to_str()).unwrap_or("");
    for i in 1..100000 {
        let name = if ext.is_empty() {
            format!("{stem}_{i}")
        } else {
            format!("{stem}_{i}.{ext}")
        };
        let candidate = dir.join(&name);
        if !candidate.exists() {
            return candidate;
        }
    }
    dir.join(desired)
}

pub fn execute(items: &[OrganizeExecItem]) -> OrganizeResult {
    let mut r = OrganizeResult::default();
    for it in items {
        if it.skip {
            continue;
        }
        let src = Path::new(&it.path);
        if it.status == "duplicate" {
            match trash::delete(src) {
                Ok(_) => r.deleted += 1,
                Err(_) => r.failed += 1,
            }
        } else if let Some(new_name) = &it.new_name {
            let dir = src.parent().unwrap_or(Path::new("."));
            let mut target = dir.join(new_name);
            if target.to_string_lossy().eq_ignore_ascii_case(&it.path) {
                continue; // 名字没变
            }
            if target.exists() {
                target = find_free_name(dir, new_name);
            }
            match fs::rename(src, &target) {
                Ok(_) => r.renamed += 1,
                Err(_) => r.failed += 1,
            }
        }
    }
    r
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn conforming() {
        assert!(conforming_name("2026121113-0001.jpg"));
        assert!(conforming_name("2026121113-0001.jfif"));
        assert!(!conforming_name("2026121113-001.jpg"));
        assert!(!conforming_name("photo.jpg"));
        assert!(!conforming_name("2026121113_0001.jpg"));
    }

    #[test]
    fn rename_exts() {
        assert!(is_rename_to_jpg(".webp"));
        assert!(is_rename_to_jpg(".JFIF"));
        assert!(!is_rename_to_jpg(".png"));
    }
}