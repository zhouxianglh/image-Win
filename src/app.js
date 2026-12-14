/* 图片浏览器 - 主逻辑（Tauri 2 全局 API，无框架） */
"use strict";

const invoke = window.__TAURI__.core.invoke;
const convertFileSrc = window.__TAURI__.core.convertFileSrc;
const listen = window.__TAURI__.event.listen;

const $ = (id) => document.getElementById(id);
const collator = new Intl.Collator("zh-CN", { numeric: true, sensitivity: "base" });

const S = {
  folder: "",
  items: [],
  flat: [],            // 当前排序（含分组展开）后的条目顺序
  sel: new Set(),      // 选中 path 集合
  anchor: null,        // shift 锚点
  primary: null,       // 预览对象
  view: "big",
  sortKey: "name",
  sortAsc: true,
  group: "",
  recursive: false,
  thumbSize: 128,
};

// ---------- 工具 ----------
function formatBytes(n) {
  if (n < 1024) return n + " B";
  const kb = n / 1024;
  if (kb < 1024) return kb.toFixed(1) + " KB";
  const mb = kb / 1024;
  if (mb < 1024) return mb.toFixed(1) + " MB";
  return (mb / 1024).toFixed(2) + " GB";
}
function formatTime(ms) {
  if (!ms) return "";
  const d = new Date(ms);
  const p = (x) => String(x).padStart(2, "0");
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())} ${p(d.getHours())}:${p(d.getMinutes())}`;
}
function dirName(p) { return p.replace(/[\\/][^\\/]*$/, ""); }
function thumbUrl(path, cssSize) {
  const px = Math.min(576, Math.max(16, Math.ceil(cssSize * (window.devicePixelRatio || 1))));
  return convertFileSrc(px + "/" + path, "thumb");
}
function imgUrl(path) { return convertFileSrc(path, "img"); }
function setStatus(msg) { $("statusMsg").textContent = msg || ""; }
function selectedItems() { return S.items.filter((it) => S.sel.has(it.path)); }

function groupOf(it) {
  if (S.group === "type") return it.ext ? it.ext.slice(1).toUpperCase() : "(无扩展名)";
  if (S.group === "date") return formatTime(it.mtime).slice(0, 10) || "未知日期";
  if (S.group === "size") {
    if (it.size < 100 * 1024) return "小于 100 KB";
    if (it.size < 1024 * 1024) return "100 KB - 1 MB";
    if (it.size < 10 * 1024 * 1024) return "1 MB - 10 MB";
    return "大于 10 MB";
  }
  return "";
}
const SIZE_GROUP_ORDER = ["小于 100 KB", "100 KB - 1 MB", "1 MB - 10 MB", "大于 10 MB"];

function sortedItems() {
  const arr = [...S.items];
  const dir = S.sortAsc ? 1 : -1;
  arr.sort((a, b) => {
    let r = 0;
    switch (S.sortKey) {
      case "mtime": r = a.mtime - b.mtime; break;
      case "ctime": r = a.ctime - b.ctime; break;
      case "size": r = a.size - b.size; break;
      default: r = collator.compare(a.name, b.name);
    }
    return r * dir || collator.compare(a.name, b.name);
  });
  return arr;
}

// ---------- 缩略图懒加载 ----------
let observer = null;
function setupObserver() {
  if (observer) observer.disconnect();
  observer = new IntersectionObserver(
    (entries) => {
      for (const en of entries) {
        if (en.isIntersecting) {
          const img = en.target;
          if (img.dataset.src) {
            img.src = img.dataset.src;
            delete img.dataset.src;
          }
          observer.unobserve(img);
        }
      }
    },
    { root: $("listWrap"), rootMargin: "400px" }
  );
}
function lazyImg(cssSize, path) {
  const img = document.createElement("img");
  img.alt = "";
  img.draggable = false;
  img.dataset.src = thumbUrl(path, cssSize);
  img.onerror = () => { img.style.visibility = "hidden"; };
  observer.observe(img);
  return img;
}

// ---------- 列表渲染 ----------
function makeCard(it) {
  const el = document.createElement("div");
  el.className = "card";
  el.dataset.path = it.path;
  el.style.width = S.thumbSize + 16 + "px";
  const box = document.createElement("div");
  box.className = "thumb-box";
  box.style.width = S.thumbSize + "px";
  box.style.height = S.thumbSize + "px";
  box.appendChild(lazyImg(S.thumbSize, it.path));
  const name = document.createElement("div");
  name.className = "name";
  name.textContent = it.name;
  name.title = it.path;
  el.append(box, name);
  return el;
}
function makeSmall(it) {
  const el = document.createElement("div");
  el.className = "row-small";
  el.dataset.path = it.path;
  el.appendChild(lazyImg(24, it.path));
  const name = document.createElement("div");
  name.className = "name";
  name.textContent = it.name;
  name.title = it.path;
  el.appendChild(name);
  return el;
}

function render() {
  setupObserver();
  const list = $("imageList");
  list.innerHTML = "";
  const arr = sortedItems();
  S.flat = [];

  const groups = new Map();
  if (S.group) {
    for (const it of arr) {
      const g = groupOf(it);
      if (!groups.has(g)) groups.set(g, []);
      groups.get(g).push(it);
    }
  }

  if (S.view === "detail") {
    const table = document.createElement("table");
    table.className = "detail-table";
    const thead = document.createElement("thead");
    const hr = document.createElement("tr");
    const cols = [
      ["名称", "name", "38%"],
      ["大小", "size", "11%"],
      ["修改时间", "mtime", "17%"],
      ["路径", null, "34%"],
    ];
    for (const [label, key, w] of cols) {
      const th = document.createElement("th");
      th.style.width = w;
      th.textContent = label + (S.sortKey === key ? (S.sortAsc ? " ▲" : " ▼") : "");
      if (key) {
        th.onclick = () => {
          if (S.sortKey === key) S.sortAsc = !S.sortAsc;
          else { S.sortKey = key; S.sortAsc = true; }
          savePrefs(); render();
        };
      }
      hr.appendChild(th);
    }
    thead.appendChild(hr);
    table.appendChild(thead);
    const tbody = document.createElement("tbody");

    const addRow = (it) => {
      S.flat.push(it);
      const tr = document.createElement("tr");
      tr.className = "item";
      tr.dataset.path = it.path;
      const tdName = document.createElement("td");
      const cell = document.createElement("div");
      cell.className = "cell-name";
      cell.appendChild(lazyImg(20, it.path));
      const sp = document.createElement("span");
      sp.textContent = it.name;
      cell.appendChild(sp);
      tdName.appendChild(cell);
      const tdSize = document.createElement("td");
      tdSize.className = "dim";
      tdSize.textContent = formatBytes(it.size);
      const tdTime = document.createElement("td");
      tdTime.className = "dim";
      tdTime.textContent = formatTime(it.mtime);
      const tdPath = document.createElement("td");
      tdPath.className = "dim";
      tdPath.textContent = it.path;
      tdPath.title = it.path;
      tr.append(tdName, tdSize, tdTime, tdPath);
      tbody.appendChild(tr);
    };

    if (S.group) {
      for (const [g, items] of groups) {
        const tr = document.createElement("tr");
        const td = document.createElement("td");
        td.colSpan = 4;
        td.innerHTML = `<div class="group-head" style="position:static;margin:0;border:none;background:transparent">${g}（${items.length}）</div>`;
        tr.appendChild(td);
        tbody.appendChild(tr);
        items.forEach(addRow);
      }
    } else {
      arr.forEach(addRow);
    }
    table.appendChild(tbody);
    list.appendChild(table);
  } else {
    const mk = S.view === "big" ? makeCard : makeSmall;
    const cls = S.view === "big" ? "grid-big" : "grid-small";
    if (S.group) {
      const wrap = document.createElement("div");
      wrap.style.padding = "0 8px 8px";
      for (const [g, items] of groups) {
        const block = document.createElement("div");
        block.className = "group-block";
        const head = document.createElement("div");
        head.className = "group-head";
        head.textContent = `${g}（${items.length}）`;
        const inner = document.createElement("div");
        inner.className = "grid-inner " + cls;
        inner.style.padding = "0";
        for (const it of items) { S.flat.push(it); inner.appendChild(mk(it)); }
        block.append(head, inner);
        wrap.appendChild(block);
      }
      list.appendChild(wrap);
    } else {
      const grid = document.createElement("div");
      grid.className = cls;
      for (const it of arr) { S.flat.push(it); grid.appendChild(mk(it)); }
      list.appendChild(grid);
    }
  }

  if (S.flat.length === 0) {
    const tip = document.createElement("div");
    tip.className = "empty-tip";
    tip.textContent = S.folder ? "该文件夹没有可识别的图片" : "点击「打开文件夹」开始浏览";
    list.appendChild(tip);
  }

  $("sizeBar").style.display = S.view === "big" ? "flex" : "none";
  $("countLabel").textContent = S.folder ? `· ${S.items.length} 张` : "";
  $("viewBig").classList.toggle("active", S.view === "big");
  $("viewSmall").classList.toggle("active", S.view === "small");
  $("viewDetail").classList.toggle("active", S.view === "detail");
  updateSelUI();
}

function updateSelUI() {
  for (const el of document.querySelectorAll("#imageList [data-path]")) {
    el.classList.toggle("selected", S.sel.has(el.dataset.path));
  }
  const n = S.sel.size;
  $("statusLeft").textContent = S.folder
    ? `共 ${S.items.length} 张图片${n ? ` · 已选 ${n} 张` : ""}`
    : "就绪";
}

// ---------- 选择 ----------
function setPrimary(it, scroll) {
  S.primary = it ? it.path : null;
  if (it) {
    loadPreview(it);
    if (scroll) {
      const el = document.querySelector(`#imageList [data-path="${CSS.escape(it.path)}"]`);
      if (el) el.scrollIntoView({ block: "nearest" });
    }
  } else {
    clearPreview();
  }
}

function onItemClick(e, it) {
  const path = it.path;
  if (e.shiftKey && S.anchor) {
    const ia = S.flat.findIndex((x) => x.path === S.anchor);
    const ib = S.flat.findIndex((x) => x.path === path);
    if (ia >= 0 && ib >= 0) {
      if (!e.ctrlKey) S.sel.clear();
      const [lo, hi] = ia < ib ? [ia, ib] : [ib, ia];
      for (let i = lo; i <= hi; i++) S.sel.add(S.flat[i].path);
    }
  } else if (e.ctrlKey || e.metaKey) {
    if (S.sel.has(path)) S.sel.delete(path);
    else S.sel.add(path);
    S.anchor = path;
  } else {
    S.sel.clear();
    S.sel.add(path);
    S.anchor = path;
  }
  setPrimary(it, false);
  updateSelUI();
}

// ---------- 预览（缩放 + 拖拽） ----------
function attachZoom(container, img, label) {
  let scale = 1, tx = 0, ty = 0;
  let dragging = false, lx = 0, ly = 0;
  const apply = () => {
    img.style.transform = `translate(${tx}px, ${ty}px) scale(${scale})`;
    if (label) {
      label.style.display = img.style.display === "none" ? "none" : "block";
      label.textContent = Math.round(scale * 100) + "%";
    }
  };
  container.addEventListener("wheel", (e) => {
    if (img.style.display === "none") return;
    e.preventDefault();
    const rect = container.getBoundingClientRect();
    const cx = e.clientX - rect.left - rect.width / 2;
    const cy = e.clientY - rect.top - rect.height / 2;
    const old = scale;
    scale = Math.min(8, Math.max(0.25, scale * Math.exp(-e.deltaY * 0.0015)));
    const k = scale / old;
    tx = cx - (cx - tx) * k;
    ty = cy - (cy - ty) * k;
    apply();
  }, { passive: false });
  container.addEventListener("mousedown", (e) => {
    if (e.button !== 0 || img.style.display === "none") return;
    dragging = true; lx = e.clientX; ly = e.clientY;
    container.classList.add("dragging");
    e.preventDefault();
  });
  window.addEventListener("mousemove", (e) => {
    if (!dragging) return;
    tx += e.clientX - lx; ty += e.clientY - ly;
    lx = e.clientX; ly = e.clientY;
    apply();
  });
  window.addEventListener("mouseup", () => {
    dragging = false;
    container.classList.remove("dragging");
  });
  return {
    reset() { scale = 1; tx = 0; ty = 0; apply(); },
  };
}

const mainZoom = attachZoom($("canvas"), $("previewImg"), $("zoomLabel"));

async function loadPreview(it) {
  const img = $("previewImg");
  mainZoom.reset();
  img.style.display = "block";
  $("emptyHint").style.display = "none";
  img.src = imgUrl(it.path);
  $("infoText").textContent = `${it.name}    ${formatBytes(it.size)}    ${it.path}`;
  $("infoText").title = it.path;
  try {
    const info = await invoke("get_image_info", { path: it.path });
    if (S.primary === it.path) {
      $("infoText").textContent = `${it.name}    ${info.width} × ${info.height}    ${formatBytes(it.size)}    ${it.path}`;
    }
  } catch (_) { /* 尺寸读取失败不影响预览 */ }
}
function clearPreview() {
  $("previewImg").style.display = "none";
  $("previewImg").removeAttribute("src");
  $("emptyHint").style.display = "block";
  $("zoomLabel").style.display = "none";
  $("infoText").textContent = "请选择图片（Ctrl/Shift 可多选）";
}
$("previewImg").addEventListener("error", () => {
  if ($("previewImg").style.display !== "none") {
    $("infoText").textContent = "无法加载图片";
  }
});

$("bgToggle").onclick = () => {
  const light = $("canvas").classList.toggle("light");
  $("bgToggle").textContent = light ? "黑色背景" : "白色背景";
};

// ---------- 文件夹加载 ----------
async function loadFolder(dir, selectPath) {
  if (!dir) return;
  S.folder = dir;
  $("folderBox").value = dir;
  localStorage.setItem("ib.folder", dir);
  setStatus("加载中…");
  try {
    const items = await invoke("list_folder", { dir, recursive: S.recursive });
    S.items = items;
    S.sel.clear();
    S.anchor = null;
    S.primary = null;
    render();
    clearPreview();
    setStatus(items.length ? "" : "该文件夹没有可识别的图片");
    if (selectPath) {
      const it = items.find((x) => x.path.toLowerCase() === selectPath.toLowerCase());
      if (it) {
        S.sel.add(it.path);
        S.anchor = it.path;
        setPrimary(it, true);
        updateSelUI();
      }
    }
  } catch (err) {
    S.items = [];
    render();
    setStatus(String(err));
  }
}

async function refreshFolder() {
  if (!S.folder) return;
  const keep = new Set(S.sel);
  const primary = S.primary;
  await loadFolder(S.folder);
  for (const it of S.items) if (keep.has(it.path)) S.sel.add(it.path);
  const p = S.items.find((x) => x.path === primary);
  if (p) setPrimary(p, true);
  updateSelUI();
}

// ---------- 删除 ----------
async function deleteSelected() {
  const targets = selectedItems();
  if (!targets.length) {
    await Dlg.alert("请先选择要删除的图片。");
    return;
  }
  const ok = await Dlg.confirm(`确定将 ${targets.length} 个文件移入回收站吗？`, true);
  if (!ok) return;
  try {
    const r = await invoke("delete_files", { paths: targets.map((x) => x.path) });
    setStatus(`已移入回收站 ${r.ok} 个，失败 ${r.fail} 个`);
  } catch (err) {
    setStatus("删除失败：" + err);
  }
  await refreshFolder();
}

// ---------- 菜单系统 ----------
let openPopups = [];
function closeMenus() {
  for (const p of openPopups) p.remove();
  openPopups = [];
  document.querySelectorAll("#menubar .menu-item.open").forEach((m) => m.classList.remove("open"));
}
function buildMenu(entries, x, y) {
  const pop = document.createElement("div");
  pop.className = "menu-popup";
  for (const en of entries) {
    if (en.sep) {
      const s = document.createElement("div");
      s.className = "msep";
      pop.appendChild(s);
      continue;
    }
    const mi = document.createElement("div");
    mi.className = "mi" + (en.disabled ? " disabled" : "");
    if (en.checked) {
      const c = document.createElement("span");
      c.className = "check";
      c.textContent = "✓";
      mi.appendChild(c);
    }
    mi.appendChild(document.createTextNode(en.label));
    if (en.sub) {
      const a = document.createElement("span");
      a.className = "arrow";
      a.textContent = "▶";
      mi.appendChild(a);
      let subPop = null;
      mi.addEventListener("mouseenter", () => {
        // 关掉更深层
        while (openPopups.length > openPopups.indexOf(pop) + 1) {
          openPopups.pop().remove();
        }
        const r = mi.getBoundingClientRect();
        subPop = buildMenu(en.sub, r.right - 4, r.top - 4);
      });
    } else {
      mi.addEventListener("mouseenter", () => {
        while (openPopups.length > openPopups.indexOf(pop) + 1) {
          openPopups.pop().remove();
        }
      });
      mi.addEventListener("click", (e) => {
        e.stopPropagation();
        closeMenus();
        if (en.action) en.action();
      });
    }
    pop.appendChild(mi);
  }
  document.body.appendChild(pop);
  // 边界修正
  const rect = pop.getBoundingClientRect();
  if (x + rect.width > innerWidth) x = Math.max(4, innerWidth - rect.width - 4);
  if (y + rect.height > innerHeight) y = Math.max(4, innerHeight - rect.height - 4);
  pop.style.left = x + "px";
  pop.style.top = y + "px";
  openPopups.push(pop);
  return pop;
}
document.addEventListener("mousedown", (e) => {
  if (!e.target.closest(".menu-popup") && !e.target.closest("#menubar")) closeMenus();
});
document.addEventListener("keydown", (e) => { if (e.key === "Escape") closeMenus(); });
window.addEventListener("blur", closeMenus);

function sortMenuEntries() {
  const key = (k, label) => ({
    label, checked: S.sortKey === k,
    action: () => { S.sortKey = k; savePrefs(); render(); },
  });
  return [
    key("name", "名称"), key("mtime", "修改时间"), key("ctime", "创建时间"), key("size", "大小"),
    { sep: true },
    { label: "升序", checked: S.sortAsc, action: () => { S.sortAsc = true; savePrefs(); render(); } },
    { label: "降序", checked: !S.sortAsc, action: () => { S.sortAsc = false; savePrefs(); render(); } },
  ];
}
function groupMenuEntries() {
  const g = (v, label) => ({
    label, checked: S.group === v,
    action: () => { S.group = v; savePrefs(); render(); },
  });
  return [g("", "无"), g("type", "类型"), g("date", "日期"), g("size", "大小")];
}
function viewMenuEntries() {
  const v = (mode, label) => ({
    label, checked: S.view === mode,
    action: () => { S.view = mode; savePrefs(); render(); },
  });
  return [v("big", "大图标"), v("small", "小图标"), v("detail", "详细")];
}

const MENUS = {
  file: () => [
    { label: "打开文件夹…", action: openFolder },
    { label: "刷新", disabled: !S.folder, action: refreshFolder },
    { sep: true },
    { label: "包含子文件夹", checked: S.recursive, action: () => { S.recursive = !S.recursive; $("recursiveBox").checked = S.recursive; savePrefs(); refreshFolder(); } },
    { sep: true },
    { label: "设置系统默认…", action: setAssociation },
    { sep: true },
    { label: "退出", action: () => window.__TAURI__.window.getCurrentWindow().close() },
  ],
  view: () => [
    ...viewMenuEntries(),
    { sep: true },
    { label: "排序方式", sub: sortMenuEntries() },
    { label: "分组依据", sub: groupMenuEntries() },
  ],
  tools: () => [
    { label: "压缩/转换…", action: () => Dlg.batch() },
    { label: "查找相似图片…", action: () => Dlg.similar() },
    { label: "文件整理…", action: () => Dlg.organize() },
  ],
  help: () => [{ label: "关于", action: () => Dlg.about() }],
};

document.querySelectorAll("#menubar .menu-item").forEach((m) => {
  m.addEventListener("mousedown", (e) => {
    e.preventDefault();
    const wasOpen = m.classList.contains("open");
    closeMenus();
    if (!wasOpen) {
      m.classList.add("open");
      const r = m.getBoundingClientRect();
      buildMenu(MENUS[m.dataset.menu](), r.left, r.bottom + 2);
    }
  });
  m.addEventListener("mouseenter", () => {
    if (openPopups.length && !m.classList.contains("open")) {
      closeMenus();
      m.classList.add("open");
      const r = m.getBoundingClientRect();
      buildMenu(MENUS[m.dataset.menu](), r.left, r.bottom + 2);
    }
  });
});

// ---------- 列表事件 ----------
const listWrap = $("listWrap");
listWrap.addEventListener("mousedown", (e) => {
  if (e.button !== 0) return;
  const el = e.target.closest("[data-path]");
  if (!el) {
    if (!e.ctrlKey && !e.shiftKey) {
      S.sel.clear();
      updateSelUI();
    }
    return;
  }
  const it = S.items.find((x) => x.path === el.dataset.path);
  if (it) onItemClick(e, it);
  listWrap.focus({ preventScroll: true });
});
listWrap.addEventListener("dblclick", (e) => {
  const el = e.target.closest("[data-path]");
  if (el) invoke("reveal_in_explorer", { path: el.dataset.path }).catch(() => {});
});
listWrap.addEventListener("contextmenu", (e) => {
  e.preventDefault();
  const el = e.target.closest("[data-path]");
  let it = null;
  if (el) {
    it = S.items.find((x) => x.path === el.dataset.path);
    if (it && !S.sel.has(it.path)) {
      S.sel.clear();
      S.sel.add(it.path);
      S.anchor = it.path;
      setPrimary(it, false);
      updateSelUI();
    }
  }
  const entries = [];
  if (it) {
    entries.push(
      { label: "在资源管理器中显示", action: () => invoke("reveal_in_explorer", { path: it.path }).catch(() => {}) },
      { label: `删除（回收站）${S.sel.size > 1 ? ` ${S.sel.size} 项` : ""}`, action: deleteSelected },
      { sep: true }
    );
  } else {
    entries.push({ label: "刷新", disabled: !S.folder, action: refreshFolder }, { sep: true });
  }
  entries.push(
    { label: "全选", disabled: !S.items.length, action: () => { S.sel = new Set(S.items.map((x) => x.path)); updateSelUI(); } },
    { sep: true },
    { label: "视图", sub: viewMenuEntries() },
    { label: "排序方式", sub: sortMenuEntries() },
    { label: "分组依据", sub: groupMenuEntries() }
  );
  buildMenu(entries, e.clientX, e.clientY);
});
listWrap.addEventListener("keydown", (e) => {
  if (e.key === "Delete") { e.preventDefault(); deleteSelected(); return; }
  if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === "a") {
    e.preventDefault();
    S.sel = new Set(S.items.map((x) => x.path));
    updateSelUI();
    return;
  }
  const nav = { ArrowLeft: -1, ArrowRight: 1, ArrowUp: -1, ArrowDown: 1 };
  if (!(e.key in nav) || !S.flat.length) return;
  e.preventDefault();
  let idx = S.flat.findIndex((x) => x.path === S.primary);
  if (idx < 0) idx = 0;
  else {
    // 大图标按行距移动上下
    let step = nav[e.key];
    if (S.view === "big" && (e.key === "ArrowUp" || e.key === "ArrowDown")) {
      const first = document.querySelector("#imageList .card");
      if (first) {
        const perRow = Math.max(1, Math.floor($("listWrap").clientWidth / (first.offsetWidth + 6)));
        step *= perRow;
      }
    }
    idx = Math.min(S.flat.length - 1, Math.max(0, idx + step));
  }
  const it = S.flat[idx];
  if (!e.shiftKey) S.sel.clear();
  S.sel.add(it.path);
  S.anchor = S.anchor || it.path;
  setPrimary(it, true);
  updateSelUI();
});

// ---------- 选项栏 ----------
async function openFolder() {
  const dir = await invoke("pick_folder", { initial: S.folder || null });
  if (dir) loadFolder(dir);
}
$("btnOpen").onclick = openFolder;
$("btnRefresh").onclick = refreshFolder;
$("folderBox").addEventListener("keydown", (e) => {
  if (e.key === "Enter" && $("folderBox").value.trim()) loadFolder($("folderBox").value.trim());
});
$("recursiveBox").addEventListener("change", () => {
  S.recursive = $("recursiveBox").checked;
  savePrefs();
  refreshFolder();
});
$("viewBig").onclick = () => { S.view = "big"; savePrefs(); render(); };
$("viewSmall").onclick = () => { S.view = "small"; savePrefs(); render(); };
$("viewDetail").onclick = () => { S.view = "detail"; savePrefs(); render(); };
$("btnDelete").onclick = deleteSelected;
$("btnBatch").onclick = () => Dlg.batch();
$("btnSimilar").onclick = () => Dlg.similar();
$("btnOrganize").onclick = () => Dlg.organize();
$("btnAssoc").onclick = setAssociation;

let sizeTimer = null;
$("sizeSlider").addEventListener("input", () => {
  S.thumbSize = parseInt($("sizeSlider").value, 10);
  $("sizeVal").textContent = S.thumbSize;
  clearTimeout(sizeTimer);
  sizeTimer = setTimeout(() => { savePrefs(); render(); }, 120);
});

async function setAssociation() {
  try {
    await invoke("register_association");
    const ok = await Dlg.confirm(
      "已注册为图片浏览器候选。\n\nWindows 10/11 出于安全限制，最后一步需要手动完成：\n在随后打开的「默认应用」设置里，把图片格式（如 PNG/JPG）的默认程序选为「图片浏览器」。\n\n现在打开设置？"
    );
    if (ok) invoke("open_default_apps_settings");
  } catch (err) {
    await Dlg.alert("注册失败：" + err);
  }
}

// ---------- 分隔条 ----------
(() => {
  const sp = $("splitter");
  let dragging = false;
  sp.addEventListener("mousedown", (e) => { dragging = true; e.preventDefault(); });
  window.addEventListener("mousemove", (e) => {
    if (!dragging) return;
    const main = $("main").getBoundingClientRect();
    const pct = Math.min(75, Math.max(20, ((e.clientX - main.left) / main.width) * 100));
    $("leftPanel").style.width = pct + "%";
  });
  window.addEventListener("mouseup", () => {
    if (dragging) localStorage.setItem("ib.leftW", $("leftPanel").style.width);
    dragging = false;
  });
})();

// ---------- 偏好 ----------
function savePrefs() {
  localStorage.setItem("ib.prefs", JSON.stringify({
    view: S.view, sortKey: S.sortKey, sortAsc: S.sortAsc,
    group: S.group, recursive: S.recursive, thumbSize: S.thumbSize,
  }));
}
function loadPrefs() {
  try {
    const p = JSON.parse(localStorage.getItem("ib.prefs") || "{}");
    if (p.view) S.view = p.view;
    if (p.sortKey) S.sortKey = p.sortKey;
    if (typeof p.sortAsc === "boolean") S.sortAsc = p.sortAsc;
    if (typeof p.group === "string") S.group = p.group;
    if (typeof p.recursive === "boolean") S.recursive = p.recursive;
    if (p.thumbSize) S.thumbSize = Math.min(288, Math.max(64, p.thumbSize));
  } catch (_) {}
  $("recursiveBox").checked = S.recursive;
  $("sizeSlider").value = S.thumbSize;
  $("sizeVal").textContent = S.thumbSize;
  const w = localStorage.getItem("ib.leftW");
  if (w) $("leftPanel").style.width = w;
}

// ---------- 启动 ----------
(async function init() {
  loadPrefs();
  render();
  try {
    const startup = await invoke("take_startup_file");
    if (startup) {
      await loadFolder(dirName(startup), startup);
      return;
    }
  } catch (_) {}
  const last = localStorage.getItem("ib.folder");
  if (last) loadFolder(last);
})();

// 供 dialogs.js 使用
window.App = {
  S, invoke, convertFileSrc, listen, $,
  loadFolder, refreshFolder, render, updateSelUI,
  formatBytes, formatTime, thumbUrl, imgUrl, attachZoom,
  selectedItems, setStatus, dirName,
};