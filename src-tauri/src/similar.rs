//! 相似图片查找：并行计算 pHash，用并查集把汉明距离 ≤ 阈值的图片聚组。

use crate::phash;
use rayon::prelude::*;
use serde::Serialize;
use std::path::Path;
use std::sync::atomic::{AtomicBool, AtomicUsize, Ordering};

#[derive(Debug, Clone, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct SimilarEntry {
    pub path: String,
    pub name: String,
    pub size: u64,
    pub width: u32,
    pub height: u32,
    pub is_keep: bool,
}

#[derive(Debug, Clone, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct SimilarGroup {
    pub entries: Vec<SimilarEntry>,
    pub max_distance: u32,
}

/// 计算全部哈希（并行，可取消），progress(done, total) 每完成若干张回调一次。
pub fn compute_hashes(
    paths: &[String],
    cancel: &AtomicBool,
    progress: impl Fn(usize, usize) + Sync,
) -> Option<Vec<Option<u64>>> {
    let n = paths.len();
    let done = AtomicUsize::new(0);
    let hashes: Vec<Option<u64>> = paths
        .par_iter()
        .map(|p| {
            if cancel.load(Ordering::Relaxed) {
                return None;
            }
            let h = phash::compute_phash(Path::new(p)).ok();
            let d = done.fetch_add(1, Ordering::Relaxed) + 1;
            if d % 5 == 0 || d == n {
                progress(d, n);
            }
            h
        })
        .collect();
    if cancel.load(Ordering::Relaxed) {
        return None;
    }
    Some(hashes)
}

/// 聚组并生成结果。默认保留每组分辨率最高的一张。
pub fn group(
    paths: &[String],
    hashes: &[Option<u64>],
    threshold: u32,
    cancel: &AtomicBool,
) -> Option<Vec<SimilarGroup>> {
    // 只对成功计算哈希的项聚组
    let idx: Vec<usize> = (0..paths.len()).filter(|&i| hashes[i].is_some()).collect();
    let n = idx.len();
    let mut parent: Vec<usize> = (0..n).collect();

    fn find(parent: &mut Vec<usize>, mut x: usize) -> usize {
        while parent[x] != x {
            parent[x] = parent[parent[x]];
            x = parent[x];
        }
        x
    }

    for a in 0..n {
        if cancel.load(Ordering::Relaxed) {
            return None;
        }
        for b in (a + 1)..n {
            let ra = find(&mut parent, a);
            let rb = find(&mut parent, b);
            if ra == rb {
                continue;
            }
            let ha = hashes[idx[a]].unwrap();
            let hb = hashes[idx[b]].unwrap();
            if phash::hamming(ha, hb) <= threshold {
                parent[rb] = ra;
            }
        }
    }

    let mut map: std::collections::HashMap<usize, Vec<usize>> = std::collections::HashMap::new();
    for a in 0..n {
        let r = find(&mut parent, a);
        map.entry(r).or_default().push(idx[a]);
    }

    let mut groups: Vec<SimilarGroup> = Vec::new();
    for members in map.values() {
        if members.len() < 2 {
            continue;
        }
        let mut max_dist = 0u32;
        for i in 0..members.len() {
            for j in (i + 1)..members.len() {
                let d = phash::hamming(hashes[members[i]].unwrap(), hashes[members[j]].unwrap());
                max_dist = max_dist.max(d);
            }
        }

        let mut entries: Vec<SimilarEntry> = members
            .iter()
            .map(|&i| {
                let p = Path::new(&paths[i]);
                let (w, h) = crate::imaging::dimensions(p).unwrap_or((0, 0));
                SimilarEntry {
                    path: paths[i].clone(),
                    name: p.file_name().and_then(|s| s.to_str()).unwrap_or("").to_string(),
                    size: std::fs::metadata(p).map(|m| m.len()).unwrap_or(0),
                    width: w,
                    height: h,
                    is_keep: false,
                }
            })
            .collect();

        // 分辨率最高者默认保留（取第一个达到最大像素数的）
        let max_pixels = entries.iter().map(|e| e.width as u64 * e.height as u64).max().unwrap_or(0);
        let mut assigned = false;
        for e in &mut entries {
            let px = e.width as u64 * e.height as u64;
            if !assigned && (max_pixels == 0 || px == max_pixels) {
                e.is_keep = true;
                assigned = true;
            }
        }
        groups.push(SimilarGroup { entries, max_distance: max_dist });
    }

    groups.sort_by(|a, b| b.entries.len().cmp(&a.entries.len()));
    Some(groups)
}