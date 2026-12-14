//! 文件关联：把本程序注册为图片查看器候选（HKCU，无需管理员）。
//! 同时写入 RegisteredApplications Capabilities，使其出现在「设置 → 默认应用」列表。

use winreg::enums::HKEY_CURRENT_USER;
use winreg::RegKey;

const PROG_ID: &str = "ImageBrowser.Image";
const APP_NAME: &str = "图片浏览器";
const EXTS: &[&str] = &[
    ".png", ".jpg", ".jpeg", ".jfif", ".bmp", ".gif", ".tif", ".tiff", ".webp", ".ico",
];

pub fn register() -> Result<(), String> {
    let exe = std::env::current_exe().map_err(|e| e.to_string())?;
    let exe = exe.to_string_lossy().to_string();
    let hkcu = RegKey::predef(HKEY_CURRENT_USER);

    // ProgID
    let (prog, _) = hkcu
        .create_subkey(format!("Software\\Classes\\{PROG_ID}"))
        .map_err(|e| e.to_string())?;
    prog.set_value("", &format!("{APP_NAME} 图片")).map_err(|e| e.to_string())?;
    prog.set_value("FriendlyAppName", &APP_NAME).map_err(|e| e.to_string())?;
    let (icon, _) = prog.create_subkey("DefaultIcon").map_err(|e| e.to_string())?;
    icon.set_value("", &format!("\"{exe}\",0")).map_err(|e| e.to_string())?;
    let (open, _) = prog
        .create_subkey("shell\\open\\command")
        .map_err(|e| e.to_string())?;
    open.set_value("", &format!("\"{exe}\" \"%1\"")).map_err(|e| e.to_string())?;

    // 各扩展名 OpenWithProgids
    for ext in EXTS {
        let (k, _) = hkcu
            .create_subkey(format!("Software\\Classes\\{ext}\\OpenWithProgids"))
            .map_err(|e| e.to_string())?;
        k.set_value(PROG_ID, &"").map_err(|e| e.to_string())?;
    }

    // Capabilities：让程序出现在「默认应用」候选列表
    let (cap, _) = hkcu
        .create_subkey("Software\\ImageBrowser\\Capabilities")
        .map_err(|e| e.to_string())?;
    cap.set_value("ApplicationName", &APP_NAME).map_err(|e| e.to_string())?;
    cap.set_value(
        "ApplicationDescription",
        &"浏览、压缩/转换、相似图片查找与文件整理",
    )
    .map_err(|e| e.to_string())?;
    let (fa, _) = cap.create_subkey("FileAssociations").map_err(|e| e.to_string())?;
    for ext in EXTS {
        fa.set_value(ext, &PROG_ID).map_err(|e| e.to_string())?;
    }
    let (ra, _) = hkcu
        .create_subkey("Software\\RegisteredApplications")
        .map_err(|e| e.to_string())?;
    ra.set_value("ImageBrowser", &"Software\\ImageBrowser\\Capabilities")
        .map_err(|e| e.to_string())?;

    Ok(())
}

pub fn open_default_apps_settings() {
    let _ = std::process::Command::new("explorer.exe")
        .arg("ms-settings:defaultapps")
        .spawn();
}