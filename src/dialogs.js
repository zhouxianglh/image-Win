/* 对话框：压缩/转换、相似图片、文件整理、确认/提示 */
"use strict";

const Dlg = (() => {
  const A = window.App;
  const { invoke, listen, $ } = A;

  function el(tag, cls, text) {
    const e = document.createElement(tag);
    if (cls) e.className = cls;
    if (text !== undefined) e.textContent = text;
    return e;
  }

  /** 创建对话框骨架 */
  function open({ title, width, onClose }) {
    const overlay = el("div", "overlay");
    const dlg = el("div", "dialog");
    if (width) dlg.style.width = width;
    const head = el("div", "dlg-title");
    head.appendChild(el("span", "", title));
    const closeBtn = el("button", "dlg-close", "✕");
    head.appendChild(closeBtn);
    const body = el("div", "dlg-body");
    const foot = el("div", "dlg-foot");
    dlg.append(head, body, foot);
    overlay.appendChild(dlg);
    $("modalRoot").appendChild(overlay);
    const api = {
      overlay, dlg, body, foot,
      close() {
        overlay.remove();
        document.removeEventListener("keydown", onKey);
        if (onClose) onClose();
      },
    };
    closeBtn.onclick = api.close;
    const onKey = (e) => { if (e.key === "Escape") api.close(); };
    document.addEventListener("keydown", onKey);
    return api;
  }

  function alert(msg, title = "提示") {
    return new Promise((resolve) => {
      const d = open({ title, width: "420px", onClose: () => resolve() });
      const p = el("div", "", msg);
      p.style.whiteSpace = "pre-wrap";
      p.style.lineHeight = "1.7";
      d.body.appendChild(p);
      const ok = el("button", "primary", "确定");
      ok.style.marginLeft = "auto";
      ok.onclick = d.close;
      d.foot.appendChild(ok);
      ok.focus();
    });
  }

  function confirm(msg, danger = false, title = "确认") {
    return new Promise((resolve) => {
      let result = false;
      const d = open({
        title, width: "440px",
        onClose: () => resolve(result),
      });
      const p = el("div", "", msg);
      p.style.whiteSpace = "pre-wrap";
      p.style.lineHeight = "1.7";
      d.body.appendChild(p);
      const spacer = el("div");
      spacer.style.flex = "1";
      const cancel = el("button", "", "取消");
      const ok = el("button", danger ? "primary danger" : "primary", "确定");
      cancel.onclick = d.close;
      ok.onclick = () => { result = true; d.close(); };
      d.foot.append(spacer, cancel, ok);
      ok.focus();
    });
  }

  // ================= 压缩 / 转换 =================
  function batch() {
    if (!A.S.items.length) { alert("当前没有图片，请先打开一个图片文件夹。"); return; }
    const selected = A.selectedItems();
    const d = open({
      title: "压缩 / 转换", width: "560px",
      onClose: () => {
        estJob++;                      // 作废进行中的估算
        if (running) invoke("cancel_batch");
        if (unlisten) unlisten();
      },
    });

    let estJob = 0, estTimer = null, running = false, unlisten = null;

    // 范围
    const rowScope = el("div", "form-row");
    rowScope.appendChild(el("label", "", "处理范围"));
    const rSel = el("input"); rSel.type = "radio"; rSel.name = "bscope"; rSel.value = "sel";
    const rAll = el("input"); rAll.type = "radio"; rAll.name = "bscope"; rAll.value = "all";
    const lSel = el("label", "opt-label"); lSel.append(rSel, document.createTextNode(` 仅选中图片（${selected.length}）`));
    const lAll = el("label", "opt-label"); lAll.append(rAll, document.createTextNode(` 全部图片（${A.S.items.length}）`));
    if (selected.length) rSel.checked = true; else { rAll.checked = true; rSel.disabled = true; }
    rowScope.append(lSel, lAll);

    // 格式
    const rowFmt = el("div", "form-row");
    rowFmt.appendChild(el("label", "", "输出格式"));
    const fmt = el("select");
    for (const [v, label] of [["keep", "保持原格式"], ["jpg", "JPG"], ["png", "PNG"], ["webp", "WebP（无损）"], ["bmp", "BMP"]]) {
      const o = el("option", "", label); o.value = v; fmt.appendChild(o);
    }
    fmt.classList.add("grow");
    rowFmt.appendChild(fmt);

    // 质量
    const rowQ = el("div", "form-row");
    rowQ.appendChild(el("label", "", "JPG 质量"));
    const q = el("input"); q.type = "range"; q.min = 10; q.max = 100; q.value = 80; q.classList.add("grow");
    const qv = el("span", "", "80"); qv.style.width = "28px"; qv.style.textAlign = "right";
    rowQ.append(q, qv);

    // 最长边
    const rowEdge = el("div", "form-row");
    rowEdge.appendChild(el("label", "", "最长边"));
    const edge = el("input"); edge.type = "number"; edge.min = 0; edge.value = 0; edge.style.width = "90px";
    rowEdge.append(edge, el("span", "hint", "像素；0 = 不缩放"));

    // 输出目录
    const rowOut = el("div", "form-row");
    rowOut.appendChild(el("label", "", "输出目录"));
    const out = el("input"); out.type = "text"; out.classList.add("grow");
    out.value = A.S.folder + "\\输出";
    const browse = el("button", "", "浏览…");
    browse.onclick = async () => {
      const dir = await invoke("pick_folder", { initial: out.value || A.S.folder });
      if (dir) { out.value = dir; }
    };
    rowOut.append(out, browse);

    const estimate = el("div", "estimate-line", "估算中…");
    const progRow = el("div", "form-row");
    const track = el("div", "progress-track");
    const fill = el("div", "progress-fill");
    track.appendChild(fill);
    const progText = el("span", "", ""); progText.style.minWidth = "70px"; progText.style.textAlign = "right";
    progRow.append(track, progText);
    progRow.style.marginBottom = "0";

    d.body.append(rowScope, rowFmt, rowQ, rowEdge, rowOut, estimate, progRow);

    const spacer = el("div"); spacer.style.flex = "1";
    const start = el("button", "primary", "开始处理");
    const cancel = el("button", "", "取消"); cancel.disabled = true;
    const close = el("button", "", "关闭"); close.onclick = d.close;
    d.foot.append(spacer, start, cancel, close);

    const targets = () => (rSel.checked && selected.length ? selected : A.S.items);
    const params = () => ({
      paths: targets().map((x) => x.path),
      format: fmt.value,
      quality: parseInt(q.value, 10),
      maxEdge: Math.max(0, parseInt(edge.value, 10) || 0),
    });

    function scheduleEstimate() {
      clearTimeout(estTimer);
      estTimer = setTimeout(runEstimate, 300);
    }
    async function runEstimate() {
      const job = ++estJob;
      const p = params();
      if (!p.paths.length) { estimate.textContent = "无可处理图片"; return; }
      estimate.textContent = "估算中…";
      try {
        const r = await invoke("estimate_batch", { ...p, jobId: job });
        if (job !== estJob || r.canceled) return;
        if (!r.done) { estimate.textContent = "估算失败：没有可处理的图片。"; return; }
        const save = r.origBytes > 0 ? Math.round((1 - r.outBytes / r.origBytes) * 100) : 0;
        const extra = r.fail ? `（${r.fail} 张无法读取）` : "";
        estimate.textContent = `预计输出约 ${A.formatBytes(r.outBytes)}（${r.done} 张），原图共 ${A.formatBytes(r.origBytes)}，约节省 ${save}%${extra}`;
      } catch (err) {
        if (job === estJob) estimate.textContent = "估算失败：" + err;
      }
    }

    rSel.onchange = scheduleEstimate;
    rAll.onchange = scheduleEstimate;
    fmt.onchange = scheduleEstimate;
    q.oninput = () => { qv.textContent = q.value; scheduleEstimate(); };
    edge.oninput = scheduleEstimate;
    scheduleEstimate();

    start.onclick = async () => {
      const p = params();
      if (!p.paths.length) { alert("没有要处理的图片。"); return; }
      if (!out.value.trim()) { alert("请选择输出目录。"); return; }
      running = true;
      start.disabled = true; cancel.disabled = false;
      fill.style.width = "0";
      progText.textContent = `0 / ${p.paths.length}`;
      unlisten = await listen("batch-progress", (e) => {
        const { done, total } = e.payload;
        fill.style.width = (done / total * 100) + "%";
        progText.textContent = `${done} / ${total}`;
      });
      try {
        const r = await invoke("run_batch", { ...p, outDir: out.value.trim() });
        progText.textContent = r.canceled ? "已取消" : `完成 ${r.done}，失败 ${r.fail}`;
        if (!r.canceled) alert(`处理完成：成功 ${r.done} 个，失败 ${r.fail} 个。\n输出目录：${out.value.trim()}`, "完成");
      } catch (err) {
        alert("处理失败：" + err);
      } finally {
        running = false;
        start.disabled = false; cancel.disabled = true;
        if (unlisten) { unlisten(); unlisten = null; }
      }
    };
    cancel.onclick = () => invoke("cancel_batch");
  }

  // ================= 相似图片 =================
  function similar() {
    if (A.S.items.length < 2) { alert("至少需要 2 张图片才能查找相似图片。"); return; }
    const d = open({
      title: "查找相似图片", width: "880px",
      onClose: () => {
        invoke("cancel_similar");
        if (unlisten) unlisten();
        if (deletedAny) A.refreshFolder();
      },
    });
    d.dlg.style.height = "86vh";
    d.body.style.display = "flex";
    d.body.style.flexDirection = "column";
    d.body.style.flex = "1";
    d.body.style.minHeight = "0";

    let groups = [], active = -1, unlisten = null, deletedAny = false, analyzing = false;

    // 工具行
    const bar = el("div", "form-row");
    bar.appendChild(el("label", "", "相似度阈值"));
    const th = el("input"); th.type = "range"; th.min = 0; th.max = 16; th.value = 5; th.style.width = "140px";
    const thv = el("span", "", "5"); thv.style.width = "20px";
    th.oninput = () => { thv.textContent = th.value; };
    const analyze = el("button", "primary", "开始分析");
    const cancelBtn = el("button", "", "取消"); cancelBtn.disabled = true;
    const progText = el("span", "hint", "汉明距离 ≤ 阈值视为相似");
    bar.append(th, thv, analyze, cancelBtn, progText);
    bar.style.marginBottom = "8px";

    const progTrack = el("div", "progress-track");
    const progFill = el("div", "progress-fill");
    progTrack.appendChild(progFill);
    progTrack.style.marginBottom = "8px";
    progTrack.style.flex = "none";

    // 主体
    const body = el("div", "sim-body");
    const groupList = el("div", "sim-groups");
    const right = el("div", "sim-right");
    const entriesWrap = el("div", "sim-entries");
    const preview = el("div", "sim-preview");
    const pimg = el("img"); pimg.style.display = "none"; pimg.draggable = false;
    preview.appendChild(pimg);
    right.append(entriesWrap, preview);
    body.append(groupList, right);
    d.body.append(bar, progTrack, body);

    const zoom = A.attachZoom(preview, pimg, null);

    // 底部按钮
    const spacer = el("div"); spacer.style.flex = "1";
    const delGroup = el("button", "danger", "删除本组未保留");
    const delAll = el("button", "danger", "删除全部未保留");
    const ignore = el("button", "", "忽略此组");
    const close = el("button", "", "关闭"); close.onclick = d.close;
    d.foot.append(spacer, delGroup, delAll, ignore, close);
    delGroup.disabled = delAll.disabled = ignore.disabled = true;

    function renderGroups() {
      groupList.innerHTML = "";
      groups.forEach((g, i) => {
        const gi = el("div", "sim-group-item" + (i === active ? " active" : ""),
          `第 ${i + 1} 组 · ${g.entries.length} 张 · 最大距离 ${g.maxDistance}`);
        gi.onclick = () => { active = i; renderGroups(); renderEntries(); };
        gi.oncontextmenu = (e) => {
          e.preventDefault();
          active = i; renderGroups(); renderEntries();
          // 简易右键菜单：忽略此组
          const pop = el("div", "menu-popup");
          const mi = el("div", "mi", "忽略此组");
          mi.style.paddingLeft = "14px";
          mi.onclick = () => { pop.remove(); ignoreGroup(); };
          pop.appendChild(mi);
          document.body.appendChild(pop);
          pop.style.left = Math.min(e.clientX, innerWidth - 160) + "px";
          pop.style.top = Math.min(e.clientY, innerHeight - 60) + "px";
          const off = (ev) => { if (!pop.contains(ev.target)) { pop.remove(); document.removeEventListener("mousedown", off); } };
          setTimeout(() => document.addEventListener("mousedown", off), 0);
        };
        groupList.appendChild(gi);
      });
      if (!groups.length) groupList.appendChild(el("div", "empty-tip", "暂无分组"));
      const has = groups.length > 0;
      delAll.disabled = !has;
      delGroup.disabled = ignore.disabled = active < 0;
    }

    function renderEntries() {
      entriesWrap.innerHTML = "";
      pimg.style.display = "none";
      if (active < 0 || !groups[active]) return;
      const g = groups[active];
      const table = el("table", "sim-table");
      table.innerHTML = `<thead><tr>
        <th style="width:44px">保留</th><th style="width:52px">预览</th>
        <th style="width:26%">名称</th><th style="width:90px">分辨率</th>
        <th style="width:80px">大小</th><th>路径</th></tr></thead>`;
      const tbody = el("tbody");
      g.entries.forEach((en) => {
        const tr = el("tr", "item");
        const tdKeep = el("td");
        const chk = el("input"); chk.type = "checkbox"; chk.checked = en.isKeep;
        chk.onclick = (e) => { e.stopPropagation(); en.isKeep = chk.checked; };
        tdKeep.appendChild(chk);
        const tdImg = el("td");
        const img = el("img"); img.src = A.thumbUrl(en.path, 40); img.draggable = false;
        img.onerror = () => { img.style.visibility = "hidden"; };
        tdImg.appendChild(img);
        const tdName = el("td", "", en.name); tdName.title = en.name;
        const tdRes = el("td", "", en.width ? `${en.width} × ${en.height}` : "未知");
        const tdSize = el("td", "", A.formatBytes(en.size));
        const tdPath = el("td", "", en.path); tdPath.title = en.path;
        tr.append(tdKeep, tdImg, tdName, tdRes, tdSize, tdPath);
        tr.onclick = () => {
          tbody.querySelectorAll("tr").forEach((x) => x.classList.remove("active"));
          tr.classList.add("active");
          zoom.reset();
          pimg.style.display = "block";
          pimg.src = A.imgUrl(en.path);
        };
        tr.ondblclick = () => invoke("reveal_in_explorer", { path: en.path }).catch(() => {});
        tbody.appendChild(tr);
      });
      table.appendChild(tbody);
      entriesWrap.appendChild(table);
    }

    function ignoreGroup() {
      if (active < 0) return;
      groups.splice(active, 1);
      active = groups.length ? Math.min(active, groups.length - 1) : -1;
      renderGroups(); renderEntries();
      progText.textContent = groups.length ? `剩余 ${groups.length} 组` : "未发现相似图片（或已全部忽略）";
    }

    async function deleteEntries(list) {
      if (!list.length) { alert("没有要删除的重复项（勾选「保留」的图片不会被删除）。"); return; }
      const ok = await confirm(`确定将 ${list.length} 个文件移入回收站吗？`, true, "删除");
      if (!ok) return;
      const r = await invoke("delete_files", { paths: list.map((x) => x.path) });
      deletedAny = true;
      const gone = new Set(list.map((x) => x.path));
      for (const g of groups) g.entries = g.entries.filter((e) => !gone.has(e.path));
      groups = groups.filter((g) => g.entries.length >= 2);
      active = groups.length ? Math.min(Math.max(active, 0), groups.length - 1) : -1;
      renderGroups(); renderEntries();
      progText.textContent = `已移入回收站 ${r.ok} 个，失败 ${r.fail} 个`;
    }

    delGroup.onclick = () => { if (groups[active]) deleteEntries(groups[active].entries.filter((e) => !e.isKeep)); };
    delAll.onclick = () => deleteEntries(groups.flatMap((g) => g.entries.filter((e) => !e.isKeep)));
    ignore.onclick = ignoreGroup;

    analyze.onclick = async () => {
      analyzing = true;
      analyze.disabled = true; cancelBtn.disabled = false;
      groups = []; active = -1;
      renderGroups(); renderEntries();
      progFill.style.width = "0";
      progText.textContent = "正在计算感知哈希…";
      unlisten = await listen("similar-progress", (e) => {
        const { done, total } = e.payload;
        progFill.style.width = (done / total * 100) + "%";
        progText.textContent = `计算感知哈希 ${done} / ${total}`;
      });
      try {
        const res = await invoke("find_similar", {
          paths: A.S.items.map((x) => x.path),
          threshold: parseInt(th.value, 10),
        });
        if (res === null) {
          progText.textContent = "已取消";
        } else {
          groups = res;
          active = groups.length ? 0 : -1;
          renderGroups(); renderEntries();
          progText.textContent = groups.length ? `发现 ${groups.length} 组相似图片` : "未发现相似图片";
        }
      } catch (err) {
        progText.textContent = "分析失败：" + err;
      } finally {
        analyzing = false;
        analyze.disabled = false; cancelBtn.disabled = true;
        if (unlisten) { unlisten(); unlisten = null; }
      }
    };
    cancelBtn.onclick = () => invoke("cancel_similar");
    renderGroups();
  }

  // ================= 文件整理 =================
  function organize() {
    const d = open({ title: "文件整理", width: "860px" });
    let items = [], scannedDir = "";

    const rowDir = el("div", "form-row");
    rowDir.appendChild(el("label", "", "目录"));
    const dir = el("input"); dir.type = "text"; dir.classList.add("grow");
    dir.value = A.S.folder || "";
    const browse = el("button", "", "浏览…");
    const scan = el("button", "primary", "扫描");
    browse.onclick = async () => {
      const p = await invoke("pick_folder", { initial: dir.value || null });
      if (p) dir.value = p;
    };
    rowDir.append(dir, browse, scan);

    const hint = el("div", "hint",
      "规则：按文件字节哈希去重（重复项移入回收站）；统一重命名为 YYYYMMDDHH-四位流水号.后缀，时间取创建/修改时间中较早者；" +
      "webp / jfif 仅改后缀为 jpg（不转码，已符合命名格式的也会列出）；隐藏文件、链接文件不处理；勾选「跳过」的项不做任何处理。");
    hint.style.marginBottom = "10px";

    const wrap = el("div", "org-table-wrap");
    wrap.appendChild(el("div", "empty-tip", "选择目录后点击「扫描」"));
    const summary = el("div", "estimate-line", "");

    d.body.append(rowDir, hint, wrap, summary);

    const spacer = el("div"); spacer.style.flex = "1";
    const exec = el("button", "primary", "执行整理"); exec.disabled = true;
    const close = el("button", "", "关闭");
    close.onclick = () => { d.close(); };
    d.foot.append(spacer, exec, close);

    function renderTable() {
      wrap.innerHTML = "";
      if (!items.length) {
        wrap.appendChild(el("div", "empty-tip", "没有需要处理的文件"));
        summary.textContent = "";
        exec.disabled = true;
        return;
      }
      const table = el("table", "org-table");
      table.innerHTML = `<thead><tr>
        <th style="width:44px">跳过</th><th style="width:44px">预览</th>
        <th style="width:26%">原文件名</th><th style="width:110px">状态</th>
        <th style="width:26%">新文件名</th><th style="width:80px">大小</th></tr></thead>`;
      const tbody = el("tbody");
      for (const it of items) {
        const tr = el("tr");
        if (it.skip) tr.classList.add("skipped");
        const tdSkip = el("td");
        const chk = el("input"); chk.type = "checkbox"; chk.checked = !!it.skip;
        chk.onchange = () => { it.skip = chk.checked; tr.classList.toggle("skipped", it.skip); updateSummary(); };
        tdSkip.appendChild(chk);
        const tdImg = el("td");
        if (it.isImage) {
          const img = el("img"); img.src = A.thumbUrl(it.path, 32); img.draggable = false;
          img.onerror = () => { img.style.visibility = "hidden"; };
          tdImg.appendChild(img);
        }
        const tdName = el("td", "", it.name); tdName.title = it.path;
        const dup = it.status === "duplicate";
        const tdStatus = el("td", dup ? "st-dup" : "st-ren", dup ? "删除（重复）" : "重命名");
        const tdNew = el("td", "", it.newName || "—");
        const tdSize = el("td", "", A.formatBytes(it.size));
        tr.append(tdSkip, tdImg, tdName, tdStatus, tdNew, tdSize);
        tr.ondblclick = () => invoke("reveal_in_explorer", { path: it.path }).catch(() => {});
        tbody.appendChild(tr);
      }
      table.appendChild(tbody);
      wrap.appendChild(table);
      updateSummary();
      exec.disabled = false;
    }

    function updateSummary() {
      const act = items.filter((x) => !x.skip);
      const del = act.filter((x) => x.status === "duplicate").length;
      const ren = act.filter((x) => x.status === "rename" && x.newName).length;
      const skipped = items.length - act.length;
      summary.textContent = `共 ${items.length} 项 · 待重命名 ${ren} · 待删除重复 ${del}${skipped ? ` · 跳过 ${skipped}` : ""}`;
    }

    scan.onclick = async () => {
      if (!dir.value.trim()) { alert("请选择目录。"); return; }
      scan.disabled = true;
      summary.textContent = "扫描中（计算字节哈希）…";
      try {
        items = await invoke("organize_scan", { dir: dir.value.trim() });
        scannedDir = dir.value.trim();
        renderTable();
      } catch (err) {
        summary.textContent = "";
        alert("扫描失败：" + err);
      } finally {
        scan.disabled = false;
      }
    };

    exec.onclick = async () => {
      const act = items.filter((x) => !x.skip);
      const del = act.filter((x) => x.status === "duplicate").length;
      const ren = act.filter((x) => x.status === "rename" && x.newName).length;
      const ok = await confirm(`将删除 ${del} 个重复项（移入回收站），重命名 ${ren} 个文件。\n目录：${scannedDir}\n\n确定执行？`, true, "执行整理");
      if (!ok) return;
      exec.disabled = true;
      try {
        const r = await invoke("organize_execute", {
          items: items.map((x) => ({ path: x.path, status: x.status, newName: x.newName, skip: !!x.skip })),
        });
        summary.textContent = `完成：删除 ${r.deleted}，重命名 ${r.renamed}，失败 ${r.failed}`;
        await alert(`整理完成：删除 ${r.deleted} 个，重命名 ${r.renamed} 个，失败 ${r.failed} 个。`, "完成");
        items = await invoke("organize_scan", { dir: scannedDir });
        renderTable();
        if (scannedDir.toLowerCase() === A.S.folder.toLowerCase()) A.refreshFolder();
      } catch (err) {
        alert("执行失败：" + err);
      } finally {
        exec.disabled = false;
      }
    };
  }

  function about() {
    alert("图片浏览器 2.0（Tauri 2 + Rust）\n\n浏览 · 压缩/转换 · 相似图片查找 · 文件整理\n运行于 Windows 10/11 x64\n图标：b-peach", "关于");
  }

  return { open, alert, confirm, batch, similar, organize, about };
})();

window.Dlg = Dlg;