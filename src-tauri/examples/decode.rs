//! 临时诊断：cargo run --example decode -- <图片路径>
fn main() {
    let path = std::env::args().nth(1).expect("usage: decode <path>");
    let p = std::path::Path::new(&path);
    println!("exists: {}", p.exists());
    match image::image_dimensions(p) {
        Ok((w, h)) => println!("dimensions: {w}x{h}"),
        Err(e) => println!("dimensions ERR: {e}"),
    }
    match image::open(p) {
        Ok(img) => println!("decode OK: {}x{} {:?}", img.width(), img.height(), img.color()),
        Err(e) => println!("decode ERR: {e}"),
    }
    let bytes = std::fs::read(p).unwrap();
    println!("magic: {:02X?}", &bytes[..12.min(bytes.len())]);
    match image::load_from_memory(&bytes) {
        Ok(_) => println!("load_from_memory OK"),
        Err(e) => println!("load_from_memory ERR: {e}"),
    }
}