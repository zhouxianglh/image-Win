//! 无界面自检：--selftest 运行核心逻辑断言，写日志到 %TMP%\ImageBrowserTauri_selftest.log。

use crate::{imaging, organizer, phash, similar};
use std::fs;
use std::io::Write;
use std::path::Path;
use std::sync::atomic::AtomicBool;
use std::time::SystemTime;

struct Ctx {
    log: Vec<String>,
    failed: bool,
}

impl Ctx {
    fn check(&mut self, name: &str, ok: bool) {
        if ok {
            self.log.push(format!("OK   {name}"));
        } else {
            self.log.push(format!("FAIL {name}"));
            self.failed = true;
        }
    }
}

fn gradient(w: u32, h: u32, seed: u8) -> image::DynamicImage {
    let mut img = image::RgbImage::new(w, h);
    for (x, y, p) in img.enumerate_pixels_mut() {
        *p = image::Rgb([
            ((x * 255 / w.max(1)) as u8).wrapping_add(seed),
            ((y * 255 / h.max(1)) as u8).wrapping_add(seed.wrapping_mul(3)),
            (((x + y) * 255 / (w + h).max(1)) as u8).wrapping_add(seed.wrapping_mul(7)),
        ]);
    }
    image::DynamicImage::ImageRgb8(img)
}

/// 本地时间 → SystemTime
fn local_time(y: i32, mo: u32, d: u32, h: u32, mi: u32) -> SystemTime {
    use chrono::TimeZone;
    let dt = chrono::Local
        .with_ymd_and_hms(y, mo, d, h, mi, 0)
        .single()
        .expect("valid time");
    dt.into()
}

fn set_times(path: &Path, t: SystemTime) {
    #[cfg(windows)]
    use std::os::windows::fs::FileTimesExt;
    let f = fs::OpenOptions::new().write(true).open(path).expect("open for times");
    let times = fs::FileTimes::new().set_modified(t);
    #[cfg(windows)]
    let times = times.set_created(t);
    f.set_times(times).expect("set times");
}

pub fn run() -> i32 {
    let mut ctx = Ctx { log: Vec::new(), failed: false };
    let dir = std::env::temp_dir().join(format!("imgbrowser_selftest_{}", std::process::id()));
    let _ = fs::remove_dir_all(&dir);
    fs::create_dir_all(&dir).unwrap();

    // ---------- 图像基础 ----------
    let a = dir.join("a.jpg");
    gradient(64, 64, 10).save(&a).unwrap();
    let big = dir.join("a_big.png");
    gradient(64, 64, 10).resize_exact(128, 128, image::imageops::FilterType::Lanczos3).save(&big).unwrap();
    let b = dir.join("b.png");
    gradient(64, 64, 200).save(&b).unwrap();

    let dims = imaging::dimensions(&a).unwrap();
    ctx.check("dimensions 64x64", dims == (64, 64));

    let thumb = imaging::thumbnail_jpeg(&big, 288).unwrap();
    let timg = image::load_from_memory(&thumb).unwrap();
    ctx.check("thumbnail <= 288", timg.width() <= 288 && timg.height() <= 288);

    let img = imaging::decode(&a).unwrap();
    let jpg = imaging::encode(&img, image::ImageFormat::Jpeg, 80).unwrap();
    let png = imaging::encode(&img, image::ImageFormat::Png, 80).unwrap();
    ctx.check("jpeg encode works", !jpg.is_empty() && image::load_from_memory(&jpg).is_ok());
    ctx.check("png encode works", !png.is_empty());
    let webp = imaging::encode(&img, image::ImageFormat::WebP, 80).unwrap();
    ctx.check("webp lossless roundtrip", image::load_from_memory(&webp).is_ok());
    let resized = imaging::apply_max_edge(img.clone(), 32);
    ctx.check("max edge 32", resized.width() <= 32 && resized.height() <= 32);

    // ---------- 扩展名与真实格式不符（.png 实为 WebP） ----------
    let fake = dir.join("fake.png");
    fs::write(&fake, imaging::encode(&gradient(40, 60, 5), image::ImageFormat::WebP, 80).unwrap()).unwrap();
    ctx.check("mislabeled webp dimensions", imaging::dimensions(&fake).unwrap() == (40, 60));
    ctx.check("mislabeled webp decode", imaging::decode(&fake).is_ok());
    ctx.check("mislabeled webp thumbnail", imaging::thumbnail_jpeg(&fake, 128).is_ok());
    let fake_bytes = fs::read(&fake).unwrap();
    ctx.check("sniff webp magic", imaging::sniff(&fake_bytes) == Some(("image/webp", false)));

    // ---------- 感知哈希 ----------
    let ha = phash::compute_phash(&a).unwrap();
    let hbig = phash::compute_phash(&big).unwrap();
    let hb = phash::compute_phash(&b).unwrap();
    ctx.check("phash same content dist<=5", phash::hamming(ha, hbig) <= 5);
    ctx.check("phash different dist>10", phash::hamming(ha, hb) > 10);

    // ---------- 相似分组 ----------
    let paths = vec![
        a.to_string_lossy().to_string(),
        big.to_string_lossy().to_string(),
        b.to_string_lossy().to_string(),
    ];
    let cancel = AtomicBool::new(false);
    let hashes = similar::compute_hashes(&paths, &cancel, |_, _| {}).unwrap();
    let groups = similar::group(&paths, &hashes, 5, &cancel).unwrap();
    ctx.check("similar 1 group", groups.len() == 1);
    if let Some(g) = groups.first() {
        ctx.check("similar group size 2", g.entries.len() == 2);
        let keeper = g.entries.iter().find(|e| e.is_keep);
        ctx.check(
            "keeper is highest resolution",
            keeper.map(|k| k.width == 128).unwrap_or(false),
        );
    }

    // ---------- 文件整理 ----------
    let org = dir.join("org");
    fs::create_dir_all(&org).unwrap();
    let fa = org.join("a.jpg");
    gradient(48, 48, 1).save(&fa).unwrap();
    set_times(&fa, local_time(2022, 1, 2, 3, 4));
    let fb = org.join("b.jpg");
    fs::copy(&fa, &fb).unwrap(); // 字节级重复
    set_times(&fb, local_time(2022, 1, 2, 3, 4));
    let fc = org.join("c.png");
    gradient(48, 48, 90).save(&fc).unwrap();
    set_times(&fc, local_time(2022, 3, 4, 5, 6));
    let fd = org.join("d.jfif");
    gradient(48, 48, 150).save(&fd).unwrap();
    set_times(&fd, local_time(2022, 4, 5, 6, 7));
    let fe = org.join("2026042408-0001.jfif"); // 已符合格式但 jfif → 仍需改后缀
    gradient(48, 48, 180).save(&fe).unwrap();
    set_times(&fe, local_time(2022, 5, 6, 7, 9));
    let fw = org.join("photo.webp");
    imaging::encode(&gradient(48, 48, 220), image::ImageFormat::WebP, 80)
        .map(|bytes| fs::write(&fw, bytes).unwrap())
        .unwrap();
    set_times(&fw, local_time(2022, 6, 7, 8, 9));
    let conform = org.join("2022010101-0001.jpg"); // 已符合且 jpg → 不处理
    gradient(32, 32, 33).save(&conform).unwrap();
    let lnk = org.join("shortcut.lnk");
    fs::write(&lnk, b"not a real link").unwrap();

    let items = organizer::scan(&org).unwrap();
    ctx.check("organize lists 6 items", items.len() == 6);
    ctx.check("conforming jpg excluded", !items.iter().any(|i| i.name == "2022010101-0001.jpg"));
    ctx.check("lnk excluded", !items.iter().any(|i| i.name == "shortcut.lnk"));
    let dup = items.iter().filter(|i| i.status == "duplicate").count();
    ctx.check("1 duplicate (b.jpg)", dup == 1 && items.iter().any(|i| i.name == "b.jpg" && i.status == "duplicate"));
    let get_new = |name: &str| {
        items.iter().find(|i| i.name == name).and_then(|i| i.new_name.clone()).unwrap_or_default()
    };
    ctx.check("a.jpg -> 2022010203-0001.jpg", get_new("a.jpg") == "2022010203-0001.jpg");
    ctx.check("c.png -> 2022030405-0002.png", get_new("c.png") == "2022030405-0002.png");
    ctx.check("d.jfif -> 2022040506-0003.jpg", get_new("d.jfif") == "2022040506-0003.jpg");
    ctx.check(
        "conforming jfif listed & renamed",
        get_new("2026042408-0001.jfif") == "2022050607-0004.jpg",
    );
    ctx.check("webp -> jpg ext only", get_new("photo.webp") == "2022060708-0005.jpg");

    // 跳过 photo.webp 执行
    let exec: Vec<organizer::OrganizeExecItem> = items
        .iter()
        .map(|i| organizer::OrganizeExecItem {
            path: i.path.clone(),
            status: i.status.clone(),
            new_name: i.new_name.clone(),
            skip: i.name == "photo.webp",
        })
        .collect();
    let r = organizer::execute(&exec);
    ctx.check("execute deleted=1", r.deleted == 1);
    ctx.check("execute renamed=4", r.renamed == 4);
    ctx.check("execute failed=0", r.failed == 0);
    ctx.check("b.jpg removed", !fb.exists());
    ctx.check("renamed a exists", org.join("2022010203-0001.jpg").exists());
    ctx.check("jfif renamed to jpg", org.join("2022050607-0004.jpg").exists());
    ctx.check("skipped webp untouched", fw.exists() && !org.join("2022060708-0005.jpg").exists());
    // webp 内容未转码：重命名后仍可按 webp 解码
    let renamed_webp = org.join("renamed.webp");
    fs::rename(&fw, &renamed_webp).unwrap();
    ctx.check("webp bytes unchanged", image::load_from_memory(&fs::read(&renamed_webp).unwrap()).is_ok());

    // 重名顺延：目标名已被占用
    let org2 = dir.join("org2");
    fs::create_dir_all(&org2).unwrap();
    let fx = org2.join("x.jpg");
    gradient(24, 24, 77).save(&fx).unwrap();
    set_times(&fx, local_time(2022, 1, 2, 3, 4));
    let occupied = org2.join("2022010203-0001.jpg");
    gradient(16, 16, 55).save(&occupied).unwrap();
    let items2 = organizer::scan(&org2).unwrap();
    let nx = items2.iter().find(|i| i.name == "x.jpg").and_then(|i| i.new_name.clone());
    ctx.check("collision -> seq bumped", nx.as_deref() == Some("2022010203-0002.jpg"));

    // ---------- 收尾 ----------
    let _ = fs::remove_dir_all(&dir);
    let verdict = if ctx.failed { "SELFTEST FAILED" } else { "SELFTEST OK" };
    ctx.log.push(verdict.into());
    let log_path = std::env::temp_dir().join("ImageBrowserTauri_selftest.log");
    if let Ok(mut f) = fs::File::create(&log_path) {
        let _ = f.write_all(ctx.log.join("\n").as_bytes());
    }
    for line in &ctx.log {
        println!("{line}");
    }
    if ctx.failed { 1 } else { 0 }
}