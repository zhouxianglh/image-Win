//! 感知哈希（pHash：32×32 DCT 取左上 8×8 低频，与中位数比较），与旧版算法一致。

use std::path::Path;
use std::sync::OnceLock;

/// 预计算 cos(π(2x+1)u / 64) 表。
fn cos_table() -> &'static [f64] {
    static T: OnceLock<Vec<f64>> = OnceLock::new();
    T.get_or_init(|| {
        let mut t = vec![0.0; 32 * 32];
        for u in 0..32 {
            for x in 0..32 {
                t[u * 32 + x] =
                    (std::f64::consts::PI * (2 * x + 1) as f64 * u as f64 / 64.0).cos();
            }
        }
        t
    })
}

/// 计算 pHash（63 位有效，存入 u64）。
pub fn compute_phash(path: &Path) -> Result<u64, String> {
    let img = crate::imaging::decode(path)?;
    // 先限制解码规模再精确缩放到 32×32 灰度
    let small = img.resize(96, 96, image::imageops::FilterType::Triangle);
    let gray = small.resize_exact(32, 32, image::imageops::FilterType::Triangle).to_luma8();

    let t = cos_table();
    // 可分离二维 DCT-II（无需归一化，只与中位数比较）
    let mut tmp = [0.0f64; 32 * 32];
    for y in 0..32 {
        for u in 0..32 {
            let mut sum = 0.0;
            for x in 0..32 {
                sum += gray.get_pixel(x as u32, y as u32)[0] as f64 * t[u * 32 + x];
            }
            tmp[y * 32 + u] = sum;
        }
    }
    let mut dct = [0.0f64; 32 * 32];
    for v in 0..32 {
        for x in 0..32 {
            let mut sum = 0.0;
            for y in 0..32 {
                sum += tmp[y * 32 + x] * t[v * 32 + y];
            }
            dct[v * 32 + x] = sum;
        }
    }

    // 左上 8×8（去掉 DC），与其余 63 个系数的中位数比较
    let mut coeffs = [0.0f64; 64];
    let mut i = 0;
    for r in 0..8 {
        for c in 0..8 {
            coeffs[i] = dct[r * 32 + c];
            i += 1;
        }
    }
    let mut rest = coeffs[1..].to_vec();
    rest.sort_by(|a, b| a.partial_cmp(b).unwrap());
    let median = (rest[30] + rest[31]) / 2.0;

    let mut hash = 0u64;
    for k in 1..64 {
        if coeffs[k] > median {
            hash |= 1u64 << (k - 1);
        }
    }
    Ok(hash)
}

pub fn hamming(a: u64, b: u64) -> u32 {
    (a ^ b).count_ones()
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn hamming_basic() {
        assert_eq!(hamming(0, 0), 0);
        assert_eq!(hamming(0b1011, 0b0001), 2);
        assert_eq!(hamming(u64::MAX, 0), 64);
    }
}