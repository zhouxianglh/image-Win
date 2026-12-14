#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

mod assoc;
mod commands;
mod imaging;
mod organizer;
mod phash;
mod protocols;
mod selftest;
mod similar;

use std::sync::Mutex;

fn main() {
    let args: Vec<String> = std::env::args().collect();
    if args.iter().any(|a| a == "--selftest") {
        std::process::exit(selftest::run());
    }

    // 双击图片启动：第一个非选项参数视为图片路径
    let startup = args
        .iter()
        .skip(1)
        .find(|a| !a.starts_with("--"))
        .filter(|a| std::path::Path::new(a).is_file())
        .cloned();

    tauri::Builder::default()
        .manage(commands::StartupFile(Mutex::new(startup)))
        .register_asynchronous_uri_scheme_protocol("thumb", protocols::thumb_handler)
        .register_asynchronous_uri_scheme_protocol("img", protocols::img_handler)
        .invoke_handler(tauri::generate_handler![
            commands::list_folder,
            commands::get_image_info,
            commands::estimate_batch,
            commands::run_batch,
            commands::cancel_batch,
            commands::find_similar,
            commands::cancel_similar,
            commands::organize_scan,
            commands::organize_execute,
            commands::delete_files,
            commands::reveal_in_explorer,
            commands::pick_folder,
            commands::register_association,
            commands::open_default_apps_settings,
            commands::take_startup_file,
        ])
        .build(tauri::generate_context!())
        .expect("构建 Tauri 应用失败")
        .run(|_app, event| {
            // 关闭即完全退出：不留任何后台任务
            if let tauri::RunEvent::ExitRequested { .. } = event {
                std::process::exit(0);
            }
        });
}