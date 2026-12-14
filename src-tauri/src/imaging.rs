//! 图像解码、缩略图、缩放与编码。全部基于 image crate，无平台绑定。

use image::{DynamicImage, ImageFormat};
use std::io::Cursor;
use std::path::Path;

/// 完整解码图片。按文件内容识别格式（扩展名可能与真实格式不符）。
pub fn decode(path: &Path) -> Result<DynamicImage, String> {
    let bytes = std::fs::read(path).map_err(|e| format!("无法读取 {}: {e}", path.display()))?;
    image::load_from_memory(&bytes).map_err(|e| format!("无法解码 {}: {e}", path.display()))
}

/// 仅读取尺寸（按内容识别格式，不解码像素）。
pub fn dimensions(path: &Path) -> Result<(u32, u32), String> {
    let bytes = std::fs::read(path).map_err(|e| format!("无法读取: {e}"))?;
    image::ImageReader::new(Cursor::new(bytes))
        .with_guessed_format()
        .map_err(|e| format!("无法识别格式: {e}"))?
        .into_dimensions()
        .map_err(|e| format!("无法读取尺寸: {e}"))
}

/// 把带 alpha 的图像压平到指定底色（JPEG 等不支持透明时使用）。
pub fn flatten(img: &DynamicImage, bg: [u8; 3]) -> DynamicImage {
    let rgba = img.to_rgba8();
    let (w, h) = rgba.dimensions();
    let mut rgb = image::RgbImage::new(w, h);
    for (x, y, p) in rgba.enumerate_pixels() {
        let a = p[3] as u32;
        let mix = |c: u8, b: u8| ((c as u32 * a + b as u32 * (255 - a)) / 255) as u8;
        rgb.put_pixel(x, y, image::Rgb([mix(p[0], bg[0]), mix(p[1], bg[1]), mix(p[2], bg[2])]));
    }
    DynamicImage::ImageRgb8(rgb)
}

/// 生成保持纵横比、不超过 size×size 的 JPEG 缩略图（透明部分压平为白色）。
pub fn thumbnail_jpeg(path: &Path, size: u32) -> Result<Vec<u8>, String> {
    let img = decode(path)?;
    let img = img.resize(size, size, image::imageops::FilterType::Triangle);
    let rgb = flatten(&img, [255, 255, 255]);
    let mut out = Vec::new();
    let enc = image::codecs::jpeg::JpegEncoder::new_with_quality(&mut out, 82);
    rgb.write_with_encoder(enc).map_err(|e| e.to_string())?;
    Ok(out)
}

/// 若最长边超过 max_edge 则等比缩小（max_edge == 0 表示不缩放）。
pub fn apply_max_edge(img: DynamicImage, max_edge: u32) -> DynamicImage {
    if max_edge == 0 {
        return img;
    }
    let (w, h) = (img.width(), img.height());
    if w.max(h) <= max_edge {
        return img;
    }
    img.resize(max_edge, max_edge, image::imageops::FilterType::Lanczos3)
}

/// 把 "keep" / 扩展名解析为输出格式。
pub fn resolve_format(format: &str, source_path: &Path) -> ImageFormat {
    let f = if format.eq_ignore_ascii_case("keep") {
        source_path
            .extension()
            .and_then(|e| e.to_str())
            .unwrap_or("png")
            .to_ascii_lowercase()
    } else {
        format.trim_start_matches('.').to_ascii_lowercase()
    };
    match f.as_str() {
        "jpg" | "jpeg" | "jfif" => ImageFormat::Jpeg,
        "png" => ImageFormat::Png,
        "webp" => ImageFormat::WebP,
        "bmp" => ImageFormat::Bmp,
        "gif" => ImageFormat::Gif,
        "tif" | "tiff" => ImageFormat::Tiff,
        "ico" => ImageFormat::Ico,
        _ => ImageFormat::Png,
    }
}

/// 输出扩展名（keep 时保留原扩展名；jfif 归一为 jpg）。
pub fn resolve_ext(format: &str, source_path: &Path) -> String {
    if format.eq_ignore_ascii_case("keep") {
        let e = source_path
            .extension()
            .and_then(|e| e.to_str())
            .unwrap_or("png")
            .to_ascii_lowercase();
        return if e == "jfif" { ".jpg".into() } else { format!(".{e}") };
    }
    format!(".{}", format.trim_start_matches('.').to_ascii_lowercase())
}

/// 编码到内存。quality 仅对 JPEG 生效。
pub fn encode(img: &DynamicImage, fmt: ImageFormat, quality: u8) -> Result<Vec<u8>, String> {
    let mut out = Vec::new();
    let q = quality.clamp(1, 100);
    match fmt {
        ImageFormat::Jpeg => {
            let flat = flatten(img, [255, 255, 255]);
            let enc = image::codecs::jpeg::JpegEncoder::new_with_quality(&mut out, q);
            flat.write_with_encoder(enc).map_err(|e| e.to_string())?;
        }
        ImageFormat::Png => {
            img.write_to(&mut Cursor::new(&mut out), ImageFormat::Png)
                .map_err(|e| e.to_string())?;
        }
        ImageFormat::WebP => {
            // image crate 的 WebP 编码器为无损模式
            let rgba = img.to_rgba8();
            let enc = image::codecs::webp::WebPEncoder::new_lossless(&mut out);
            enc.encode(rgba.as_raw(), rgba.width(), rgba.height(), image::ExtendedColorType::Rgba8)
                .map_err(|e| e.to_string())?;
        }
        ImageFormat::Bmp => {
            let flat = flatten(img, [255, 255, 255]);
            flat.write_to(&mut Cursor::new(&mut out), ImageFormat::Bmp)
                .map_err(|e| e.to_string())?;
        }
        other => {
            img.write_to(&mut Cursor::new(&mut out), other)
                .map_err(|e| e.to_string())?;
        }
    }
    Ok(out)
}

/// 估算编码后的字节数（不写盘）。
pub fn encoded_size(img: &DynamicImage, fmt: ImageFormat, quality: u8) -> Result<u64, String> {
    Ok(encode(img, fmt, quality)?.len() as u64)
}

/// 按扩展名给出 MIME 类型（img 协议兜底用）。
pub fn mime_for(path: &Path) -> &'static str {
    let e = path
        .extension()
        .and_then(|e| e.to_str())
        .unwrap_or("")
        .to_ascii_lowercase();
    match e.as_str() {
        "jpg" | "jpeg" | "jfif" => "image/jpeg",
        "png" => "image/png",
        "gif" => "image/gif",
        "webp" => "image/webp",
        "bmp" => "image/bmp",
        "ico" => "image/x-icon",
        "tif" | "tiff" => "image/png", // 浏览器不支持 TIFF，协议层转码为 PNG
        "avif" => "image/avif",
        _ => "application/octet-stream",
    }
}

/// 按文件头识别真实格式，返回 (MIME, 是否浏览器无法直接显示需转码)。
/// 扩展名可能与内容不符（如 .png 实为 WebP），必须以内容为准。
pub fn sniff(bytes: &[u8]) -> Option<(&'static str, bool)> {
    if bytes.len() < 12 {
        return None;
    }
    if bytes.starts_with(&[0x89, b'P', b'N', b'G', 0x0D, 0x0A, 0x1A, 0x0A]) {
        return Some(("image/png", false));
    }
    if bytes.starts_with(&[0xFF, 0xD8, 0xFF]) {
        return Some(("image/jpeg", false));
    }
    if bytes.starts_with(b"GIF87a") || bytes.starts_with(b"GIF89a") {
        return Some(("image/gif", false));
    }
    if &bytes[0..4] == b"RIFF" && &bytes[8..12] == b"WEBP" {
        return Some(("image/webp", false));
    }
    if bytes.starts_with(b"BM") {
        return Some(("image/bmp", false));
    }
    if bytes.starts_with(&[0x00, 0x00, 0x01, 0x00]) {
        return Some(("image/x-icon", false));
    }
    if bytes.starts_with(&[0x49, 0x49, 0x2A, 0x00]) || bytes.starts_with(&[0x4D, 0x4D, 0x00, 0x2A]) {
        return Some(("image/tiff", true)); // 需转码 PNG
    }
    None
}