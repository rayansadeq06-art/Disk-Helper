(() => {
  const state = {
    report: null,
    activeDrive: "all",
    checkedSafeIds: new Set(),
    selectedReviewPaths: new Map(), // categoryId -> Set<path>
    activeCategoryId: null,
    gallerySort: "size-desc",
    lightboxItem: null,
    thumbCache: new Map(),
    durationCache: new Map(),
    pendingThumbs: new Set()
  };

  const els = {
    splash: document.getElementById("splash"),
    app: document.getElementById("app"),
    titlebar: document.getElementById("titlebar"),
    scanDot: document.getElementById("scan-dot"),
    scanStatusText: document.getElementById("scan-status-text"),
    driveSelect: document.getElementById("drive-select"),
    rescanBtn: document.getElementById("rescan-btn"),
    winMin: document.getElementById("win-min"),
    winMax: document.getElementById("win-max"),
    winMaxIcon: document.getElementById("win-max-icon"),
    winClose: document.getElementById("win-close"),

    overviewView: document.getElementById("overview-view"),
    galleryView: document.getElementById("gallery-view"),

    driveTitle: document.getElementById("drive-title"),
    driveTotal: document.getElementById("drive-total"),
    donutUsed: document.getElementById("donut-used"),
    donutReclaim: document.getElementById("donut-reclaim"),
    donutPercent: document.getElementById("donut-percent"),
    legendUsed: document.getElementById("legend-used"),
    legendFree: document.getElementById("legend-free"),
    legendReclaim: document.getElementById("legend-reclaim"),
    otherDrives: document.getElementById("other-drives"),

    heroSize: document.getElementById("hero-size"),
    heroSub: document.getElementById("hero-sub"),
    applyBtn: document.getElementById("apply-btn"),
    brainNote: document.getElementById("brain-note"),

    safeList: document.getElementById("safe-list"),
    reviewList: document.getElementById("review-list"),

    galleryBackBtn: document.getElementById("gallery-back-btn"),
    galleryTitle: document.getElementById("gallery-title"),
    gallerySubtitle: document.getElementById("gallery-subtitle"),
    gallerySort: document.getElementById("gallery-sort"),
    selectOlderBtn: document.getElementById("select-older-btn"),
    clearCatBtn: document.getElementById("clear-cat-btn"),
    addFolderBtn: document.getElementById("add-folder-btn"),
    emptyAddFolderBtn: document.getElementById("empty-add-folder-btn"),
    galleryGrid: document.getElementById("gallery-grid"),
    galleryEmpty: document.getElementById("gallery-empty"),
    galleryEmptyText: document.getElementById("gallery-empty-text"),
    gallerySelectedSummary: document.getElementById("gallery-selected-summary"),
    galleryConfirmBtn: document.getElementById("gallery-confirm-btn"),
    galleryDeleteBtn: document.getElementById("gallery-delete-btn"),

    lightbox: document.getElementById("lightbox"),
    lightboxName: document.getElementById("lightbox-name"),
    lightboxDetails: document.getElementById("lightbox-details"),
    lightboxBody: document.getElementById("lightbox-body"),
    lightboxClose: document.getElementById("lightbox-close"),
    lightboxToggleSelect: document.getElementById("lightbox-toggle-select"),

    confirmModal: document.getElementById("confirm-modal"),
    confirmBreakdown: document.getElementById("confirm-breakdown"),
    confirmTotalSize: document.getElementById("confirm-total-size"),
    confirmCancel: document.getElementById("confirm-cancel"),
    confirmProceed: document.getElementById("confirm-proceed"),

    progressModal: document.getElementById("progress-modal"),
    progressTitle: document.getElementById("progress-title"),
    progressStatus: document.getElementById("progress-status"),
    progressBar: document.getElementById("progress-bar"),
    progressSummary: document.getElementById("progress-summary"),
    progressDone: document.getElementById("progress-done")
  };

  const DONUT_CIRCUMFERENCE = 2 * Math.PI * 84;
  const CHECK_ICON = `<svg width="12" height="12" viewBox="0 0 12 12" fill="none"><path d="M2.5 6.2L4.9 8.6L9.5 3.6" stroke="#ffffff" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"/></svg>`;
  const CHEVRON_ICON = `<svg class="scan-row-chevron" width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.75" stroke-linecap="round" stroke-linejoin="round"><polyline points="9 18 15 12 9 6"/></svg>`;

  function send(type, payload = {}, id = null) {
    if (window.chrome && window.chrome.webview) {
      window.chrome.webview.postMessage({ type, id, payload });
    }
  }

  function formatBytes(bytes) {
    if (!Number.isFinite(bytes) || bytes <= 0) return "0 B";
    const units = ["B", "KB", "MB", "GB", "TB"];
    let value = bytes;
    let idx = 0;
    while (value >= 1024 && idx < units.length - 1) {
      value /= 1024;
      idx++;
    }
    return idx === 0 ? `${Math.round(value)} B` : `${value.toFixed(value >= 100 ? 0 : 1)} ${units[idx]}`;
  }

  function formatDuration(seconds) {
    if (!Number.isFinite(seconds) || seconds <= 0) return "";
    const total = Math.round(seconds);
    const hrs = Math.floor(total / 3600);
    const mins = Math.floor((total % 3600) / 60);
    const secs = total % 60;
    if (hrs > 0) {
      return `${hrs}:${String(mins).padStart(2, "0")}:${String(secs).padStart(2, "0")}`;
    }
    return `${mins}:${String(secs).padStart(2, "0")}`;
  }

  function formatDate(iso) {
    try {
      const d = new Date(iso);
      return d.toLocaleDateString(undefined, { month: "short", day: "numeric", year: "numeric" });
    } catch {
      return "";
    }
  }

  function toMediaUrl(filePath) {
    if (!filePath || filePath.length < 3) return "";
    const drive = filePath[0].toLowerCase();
    const rest = filePath.slice(3).replace(/\\/g, "/").split("/").map(encodeURIComponent).join("/");
    return `https://media-${drive}.diskhelper/${rest}`;
  }

  function startSplashSequence() {
    const video = document.getElementById("splash-video");
    let finished = false;
    let rafId = null;

    const finishSplash = () => {
      if (finished) return;
      finished = true;
      if (rafId !== null) cancelAnimationFrame(rafId);
      if (video) {
        video.pause();
      }
      els.splash.classList.add("fade-out");
      els.app.classList.add("visible");
      setTimeout(() => {
        els.splash.style.display = "none";
      }, 520);
    };

    if (video) {
      // Stop cleanly well before the second clip begins (no 0.2s bleed)
      let cutoff = 4.35;
      video.playbackRate = 1.65; // Plays the full 1st cycle in ~2.6s

      video.addEventListener("loadedmetadata", () => {
        if (Number.isFinite(video.duration) && video.duration > 2) {
          cutoff = Math.max(1.5, video.duration / 2 - 0.55);
        }
      });

      const watchFrame = () => {
        if (finished) return;
        if (video.currentTime >= cutoff) {
          finishSplash();
          return;
        }
        rafId = requestAnimationFrame(watchFrame);
      };

      video.addEventListener("ended", finishSplash);
      video.addEventListener("error", finishSplash);
      const playPromise = video.play();
      if (playPromise && typeof playPromise.catch === "function") {
        playPromise.catch(() => finishSplash());
      }
      rafId = requestAnimationFrame(watchFrame);
    }

    // Safety fallback so splash always completes cleanly in ~3s
    setTimeout(finishSplash, 3400);
  }

  function initWindowChrome() {
    els.winMin.addEventListener("click", () => send("window.minimize"));
    els.winMax.addEventListener("click", () => send("window.toggleMaximize"));
    els.winClose.addEventListener("click", () => send("window.close"));

    const dragArea = els.titlebar.querySelector("[data-drag='true']");
    if (dragArea) {
      dragArea.addEventListener("mousedown", (e) => {
        if (e.button === 0 && e.detail === 1) {
          send("window.drag");
        }
      });
      dragArea.addEventListener("dblclick", () => send("window.toggleMaximize"));
    }
  }

  function updateMaximizeIcon(isMax) {
    els.winMaxIcon.innerHTML = isMax
      ? `<rect x="3" y="1.5" width="7.5" height="7.5" stroke="currentColor" stroke-width="1.15"/><path d="M1.5 3.5V10.5H8.5" stroke="currentColor" stroke-width="1.15"/>`
      : `<rect x="1.5" y="1.5" width="9" height="9" stroke="currentColor" stroke-width="1.2"/>`;
  }

  function handleScanStarted() {
    els.scanDot.classList.remove("ready");
    els.scanStatusText.textContent = "Scanning";
    els.rescanBtn.disabled = true;
  }

  function handleScanCompleted(report) {
    state.report = report;
    els.scanDot.classList.add("ready");
    els.scanStatusText.textContent = "Scan complete";
    els.rescanBtn.disabled = false;

    // Initialize default checked safe categories on first scan
    if (state.checkedSafeIds.size === 0) {
      for (const cat of report.categories) {
        if (cat.tier === "safe" && cat.defaultChecked && cat.totalBytes > 0) {
          state.checkedSafeIds.add(cat.id);
        }
      }
    } else {
      // Prune categories that now have 0 bytes
      for (const id of [...state.checkedSafeIds]) {
        const cat = report.categories.find((c) => c.id === id);
        if (!cat || cat.totalBytes <= 0) state.checkedSafeIds.delete(id);
      }
    }

    // Prune review selections that no longer exist
    for (const [catId, pathSet] of state.selectedReviewPaths.entries()) {
      const cat = report.categories.find((c) => c.id === catId);
      if (!cat) {
        state.selectedReviewPaths.delete(catId);
        continue;
      }
      const existing = new Set(cat.items.map((i) => i.path));
      for (const p of [...pathSet]) {
        if (!existing.has(p)) pathSet.delete(p);
      }
    }

    populateDriveSelect(report.drives);
    renderOverview();

    if (state.activeCategoryId) {
      renderGallery(state.activeCategoryId);
    }
  }

  function populateDriveSelect(drives) {
    const prev = state.activeDrive;
    els.driveSelect.innerHTML = `<option value="all">All drives</option>`;
    for (const d of drives) {
      const opt = document.createElement("option");
      opt.value = d.name;
      opt.textContent = d.label;
      els.driveSelect.appendChild(opt);
    }
    if ([...els.driveSelect.options].some((o) => o.value === prev)) {
      els.driveSelect.value = prev;
    } else {
      state.activeDrive = "all";
      els.driveSelect.value = "all";
    }
  }

  function getSelectedSummary() {
    if (!state.report) return { totalBytes: 0, safeIds: [], filePaths: [], breakdown: [] };

    let totalBytes = 0;
    const safeIds = [];
    const filePaths = [];
    const breakdown = [];

    for (const cat of state.report.categories) {
      if (cat.tier === "safe" && state.checkedSafeIds.has(cat.id) && cat.totalBytes > 0) {
        totalBytes += cat.totalBytes;
        safeIds.push(cat.id);
        breakdown.push({ title: cat.title, sizeBytes: cat.totalBytes, count: cat.itemCount });
      }
      if (cat.tier === "review") {
        const set = state.selectedReviewPaths.get(cat.id);
        if (set && set.size > 0) {
          let subBytes = 0;
          for (const item of cat.items) {
            if (set.has(item.path)) {
              subBytes += item.SizeBytes ?? item.sizeBytes;
              filePaths.push(item.path);
            }
          }
          if (subBytes > 0) {
            totalBytes += subBytes;
            breakdown.push({ title: `${cat.title} (${set.size})`, sizeBytes: subBytes, count: set.size });
          }
        }
      }
    }

    return { totalBytes, safeIds, filePaths, breakdown };
  }

  function renderOverview() {
    if (!state.report) return;
    const drives = state.report.drives;
    const summary = getSelectedSummary();

    // Drive donut calculation
    let total = 0;
    let free = 0;
    let used = 0;

    if (state.activeDrive === "all") {
      for (const d of drives) {
        total += d.totalBytes;
        free += d.freeBytes;
        used += d.usedBytes;
      }
      els.driveTitle.textContent = "All drives";
    } else {
      const target = drives.find((d) => d.name.toLowerCase() === state.activeDrive.toLowerCase());
      if (target) {
        total = target.totalBytes;
        free = target.freeBytes;
        used = target.usedBytes;
        els.driveTitle.textContent = target.label;
      }
    }

    const freePct = total > 0 ? Math.round((free / total) * 100) : 0;
    const usedPct = total > 0 ? Math.round((used / total) * 100) : 0;
    const usedLen = total > 0 ? (used / total) * DONUT_CIRCUMFERENCE : 0;
    const reclaimLen = total > 0 ? Math.min(usedLen, (summary.totalBytes / total) * DONUT_CIRCUMFERENCE) : 0;

    els.driveTotal.textContent = total > 0 ? `${formatBytes(total)} total` : "No drives found";
    els.donutPercent.textContent = `${freePct}%`;
    els.legendUsed.textContent = `${usedPct}% · ${formatBytes(used)}`;
    els.legendFree.textContent = `${freePct}% · ${formatBytes(free)}`;
    els.legendReclaim.textContent = formatBytes(summary.totalBytes);

    els.donutUsed.setAttribute("stroke-dasharray", `${usedLen} ${DONUT_CIRCUMFERENCE}`);
    els.donutUsed.setAttribute("stroke-dashoffset", "0");

    const reclaimStartOffset = -(usedLen - reclaimLen);
    els.donutReclaim.setAttribute("stroke-dasharray", `${reclaimLen} ${DONUT_CIRCUMFERENCE}`);
    els.donutReclaim.setAttribute("stroke-dashoffset", `${reclaimStartOffset}`);

    // Drive quick-switch chips
    els.otherDrives.innerHTML = "";
    const allChip = document.createElement("button");
    allChip.className = `drive-chip ${state.activeDrive === "all" ? "active" : ""}`;
    allChip.textContent = "All";
    allChip.addEventListener("click", () => switchDrive("all"));
    els.otherDrives.appendChild(allChip);

    for (const d of drives) {
      const chip = document.createElement("button");
      chip.className = `drive-chip ${state.activeDrive.toLowerCase() === d.name.toLowerCase() ? "active" : ""}`;
      chip.textContent = `${d.name} · ${formatBytes(d.freeBytes)} free`;
      chip.addEventListener("click", () => switchDrive(d.name));
      els.otherDrives.appendChild(chip);
    }

    // Hero section
    els.heroSize.textContent = formatBytes(summary.totalBytes);
    els.heroSub.textContent = summary.totalBytes > 0
      ? "selected to permanently remove"
      : "select items from the list to recover space";
    els.applyBtn.disabled = summary.totalBytes <= 0;

    if (state.report.notes && state.report.notes.length > 0) {
      els.brainNote.textContent = state.report.notes[0];
      els.brainNote.classList.remove("hidden");
    } else {
      els.brainNote.classList.add("hidden");
    }

    // Safe & Review lists
    els.safeList.innerHTML = "";
    els.reviewList.innerHTML = "";

    for (const cat of state.report.categories) {
      if (cat.tier === "safe") {
        els.safeList.appendChild(createSafeRow(cat));
      } else {
        els.reviewList.appendChild(createReviewRow(cat));
      }
    }
  }

  function createSafeRow(cat) {
    const isChecked = state.checkedSafeIds.has(cat.id);
    const row = document.createElement("div");
    row.className = "scan-row";
    row.innerHTML = `
      <span class="scan-checkbox ${isChecked ? "checked" : ""}">${CHECK_ICON}</span>
      <div class="scan-row-body">
        <div class="scan-row-title">${escapeHtml(cat.title)}</div>
        <div class="scan-row-sub">${escapeHtml(cat.subtitle)}</div>
      </div>
      <span class="scan-row-size tabular">${formatBytes(cat.totalBytes)}</span>
    `;
    row.addEventListener("click", () => {
      if (cat.totalBytes <= 0) return;
      if (state.checkedSafeIds.has(cat.id)) {
        state.checkedSafeIds.delete(cat.id);
      } else {
        state.checkedSafeIds.add(cat.id);
      }
      renderOverview();
    });
    return row;
  }

  function createReviewRow(cat) {
    const selectedSet = state.selectedReviewPaths.get(cat.id);
    const selectedCount = selectedSet ? selectedSet.size : 0;
    let sub = cat.subtitle;
    if (selectedCount > 0) {
      sub = `${selectedCount} selected for cleanup`;
    }

    const row = document.createElement("div");
    row.className = "scan-row";
    row.innerHTML = `
      <div class="scan-row-body">
        <div class="scan-row-title">${escapeHtml(cat.title)}</div>
        <div class="scan-row-sub">${escapeHtml(sub)}</div>
      </div>
      <span class="scan-row-size tabular">${formatBytes(cat.totalBytes)}</span>
      ${CHEVRON_ICON}
    `;
    row.addEventListener("click", () => openGallery(cat.id));
    return row;
  }

  function switchDrive(drive) {
    state.activeDrive = drive;
    els.driveSelect.value = drive;
    send("app.scan", { drive });
  }

  function openGallery(categoryId) {
    state.activeCategoryId = categoryId;
    els.overviewView.classList.remove("active");
    els.galleryView.classList.add("active");
    renderGallery(categoryId);
  }

  function closeGallery() {
    state.activeCategoryId = null;
    els.galleryView.classList.remove("active");
    els.overviewView.classList.add("active");
    renderOverview();
  }

  let thumbObserver = null;

  function ensureThumbObserver() {
    if (thumbObserver) {
      thumbObserver.disconnect();
    }
    thumbObserver = new IntersectionObserver(
      (entries) => {
        for (const entry of entries) {
          if (entry.isIntersecting) {
            const cover = entry.target;
            const path = cover.dataset.thumbPath;
            if (path) {
              requestThumb(path);
              thumbObserver.unobserve(cover);
            }
          }
        }
      },
      { root: els.galleryGrid, rootMargin: "200px 0px" }
    );
    return thumbObserver;
  }

  function renderGallery(categoryId) {
    if (!state.report) return;
    const cat = state.report.categories.find((c) => c.id === categoryId);
    if (!cat) return;

    els.galleryTitle.textContent = cat.title;
    els.gallerySubtitle.textContent = cat.activePaths && cat.activePaths.length > 0
      ? `${cat.itemCount} items · ${formatBytes(cat.totalBytes)}`
      : "No matching folder detected yet";

    els.addFolderBtn.classList.toggle("hidden", !cat.customPathsAllowed);
    els.emptyAddFolderBtn.classList.toggle("hidden", !cat.customPathsAllowed);

    if (!state.selectedReviewPaths.has(cat.id)) {
      state.selectedReviewPaths.set(cat.id, new Set());
    }
    const selectedSet = state.selectedReviewPaths.get(cat.id);

    const items = [...cat.items];
    if (state.gallerySort === "size-desc") {
      items.sort((a, b) => b.sizeBytes - a.sizeBytes);
    } else if (state.gallerySort === "date-asc") {
      items.sort((a, b) => new Date(a.lastModifiedUtc) - new Date(b.lastModifiedUtc));
    } else {
      items.sort((a, b) => new Date(b.lastModifiedUtc) - new Date(a.lastModifiedUtc));
    }

    els.galleryGrid.innerHTML = "";
    const observer = ensureThumbObserver();

    if (items.length === 0) {
      els.galleryGrid.classList.add("hidden");
      els.galleryEmpty.classList.remove("hidden");
      els.galleryEmptyText.textContent = cat.customPathsAllowed
        ? `No ${cat.title.toLowerCase()} found automatically. You can add a folder to scan.`
        : "No files found in this category.";
    } else {
      els.galleryGrid.classList.remove("hidden");
      els.galleryEmpty.classList.add("hidden");

      for (const item of items) {
        const isSelected = selectedSet.has(item.path);
        const card = document.createElement("div");
        card.className = `media-card ${isSelected ? "selected" : ""}`;

        const cover = document.createElement("div");
        cover.className = "media-cover";

        const cachedThumb = state.thumbCache.get(item.path);
        if (cachedThumb) {
          const img = document.createElement("img");
          img.src = cachedThumb;
          img.alt = item.name;
          cover.appendChild(img);
        } else {
          const ph = document.createElement("div");
          ph.className = "media-placeholder";
          ph.textContent = item.mediaType === "video" ? "Video preview" : item.mediaType === "image" ? "Image preview" : "File";
          cover.appendChild(ph);
          cover.dataset.thumbPath = item.path;
          observer.observe(cover);
        }

        const badge = document.createElement("span");
        badge.className = "media-type-badge tabular";
        badge.dataset.badgePath = item.path;
        if (item.mediaType === "image") {
          badge.textContent = "Photo";
        } else if (item.mediaType === "video") {
          const dur = state.durationCache.get(item.path) ?? item.durationSeconds;
          badge.textContent = dur ? formatDuration(dur) : "Video";
        } else {
          badge.textContent = "File";
        }
        cover.appendChild(badge);

        const check = document.createElement("button");
        check.type = "button";
        check.className = `media-check-overlay ${isSelected ? "checked" : ""}`;
        check.innerHTML = isSelected ? CHECK_ICON : "";
        check.title = isSelected ? "Remove from cleanup" : "Select for cleanup";
        check.addEventListener("click", (e) => {
          e.stopPropagation();
          toggleItemSelection(cat.id, item.path);
        });
        cover.appendChild(check);

        cover.addEventListener("click", () => openLightbox(item, cat.id));

        const info = document.createElement("div");
        info.className = "media-info";
        info.innerHTML = `
          <div class="media-name" title="${escapeHtml(item.path)}">${escapeHtml(item.name)}</div>
          <div class="media-meta">
            <span>${formatDate(item.lastModifiedUtc)}</span>
            <span class="tabular">${formatBytes(item.sizeBytes)}</span>
          </div>
        `;

        card.appendChild(cover);
        card.appendChild(info);
        els.galleryGrid.appendChild(card);
      }
    }

    updateGalleryFooter(cat);
  }

  function requestThumb(filePath) {
    if (state.thumbCache.has(filePath) || state.pendingThumbs.has(filePath)) return;
    state.pendingThumbs.add(filePath);
    send("app.getThumbnail", { path: filePath, size: 320 });
  }

  function handleThumbnailResult(payload) {
    const { path, dataUrl, durationSeconds } = payload;
    state.pendingThumbs.delete(path);

    if (Number.isFinite(durationSeconds) && durationSeconds > 0) {
      state.durationCache.set(path, durationSeconds);
      const formatted = formatDuration(durationSeconds);
      const badges = els.galleryGrid.querySelectorAll(".media-type-badge");
      for (const b of badges) {
        if (b.dataset.badgePath === path && formatted) {
          b.textContent = formatted;
        }
      }
    }

    if (!dataUrl) return;
    state.thumbCache.set(path, dataUrl);

    const covers = els.galleryGrid.querySelectorAll(".media-cover");
    for (const cover of covers) {
      if (cover.dataset.thumbPath === path) {
        const ph = cover.querySelector(".media-placeholder");
        if (ph) ph.remove();
        const img = document.createElement("img");
        img.src = dataUrl;
        img.alt = "";
        cover.prepend(img);
        delete cover.dataset.thumbPath;
      }
    }
  }

  function toggleItemSelection(categoryId, filePath) {
    if (!state.selectedReviewPaths.has(categoryId)) {
      state.selectedReviewPaths.set(categoryId, new Set());
    }
    const set = state.selectedReviewPaths.get(categoryId);
    if (set.has(filePath)) {
      set.delete(filePath);
    } else {
      set.add(filePath);
    }
    renderGallery(categoryId);
  }

  function updateGalleryFooter(cat) {
    const set = state.selectedReviewPaths.get(cat.id) || new Set();
    let bytes = 0;
    for (const item of cat.items) {
      if (set.has(item.path)) bytes += item.sizeBytes;
    }
    els.gallerySelectedSummary.textContent = `${set.size} ${set.size === 1 ? "file" : "files"} selected · ${formatBytes(bytes)}`;
    els.galleryDeleteBtn.disabled = set.size === 0;
  }

  function openLightbox(item, categoryId) {
    state.lightboxItem = { item, categoryId };
    els.lightboxName.textContent = item.name;
    els.lightboxDetails.textContent = `${formatBytes(item.sizeBytes)} · ${formatDate(item.lastModifiedUtc)}`;
    els.lightboxBody.innerHTML = "";

    const mediaUrl = toMediaUrl(item.path);
    if (item.mediaType === "video") {
      const video = document.createElement("video");
      video.src = mediaUrl;
      video.controls = true;
      video.autoplay = true;
      els.lightboxBody.appendChild(video);
    } else if (item.mediaType === "image") {
      const img = document.createElement("img");
      img.src = mediaUrl;
      img.alt = item.name;
      els.lightboxBody.appendChild(img);
    } else {
      const text = document.createElement("div");
      text.className = "muted";
      text.textContent = item.path;
      els.lightboxBody.appendChild(text);
    }

    syncLightboxButton();
    els.lightbox.classList.remove("hidden");
  }

  function syncLightboxButton() {
    if (!state.lightboxItem) return;
    const { item, categoryId } = state.lightboxItem;
    const set = state.selectedReviewPaths.get(categoryId) || new Set();
    const isSelected = set.has(item.path);
    els.lightboxToggleSelect.textContent = isSelected ? "Keep this file" : "Mark for cleanup";
  }

  function closeLightbox() {
    const video = els.lightboxBody.querySelector("video");
    if (video) {
      video.pause();
      video.src = "";
    }
    els.lightbox.classList.add("hidden");
    state.lightboxItem = null;
  }

  function openConfirmModal(customCategoryOnly = null) {
    let breakdown = [];
    let totalBytes = 0;
    let payload = { safeCacheCategoryIds: [], selectedFilePaths: [], emptyRecycleBin: false };

    if (customCategoryOnly) {
      const cat = state.report?.categories.find((c) => c.id === customCategoryOnly);
      const set = state.selectedReviewPaths.get(customCategoryOnly);
      if (!cat || !set || set.size === 0) return;

      let subBytes = 0;
      for (const item of cat.items) {
        if (set.has(item.path)) {
          subBytes += item.sizeBytes;
          payload.selectedFilePaths.push(item.path);
        }
      }
      totalBytes = subBytes;
      breakdown.push({ title: `${cat.title} (${set.size})`, sizeBytes: subBytes });
    } else {
      const summary = getSelectedSummary();
      if (summary.totalBytes <= 0) return;
      breakdown = summary.breakdown;
      totalBytes = summary.totalBytes;
      payload = {
        safeCacheCategoryIds: summary.safeIds,
        selectedFilePaths: summary.filePaths,
        emptyRecycleBin: summary.safeIds.includes("recycle-bin")
      };
    }

    els.confirmBreakdown.innerHTML = "";
    for (const row of breakdown) {
      const div = document.createElement("div");
      div.className = "confirm-row";
      div.innerHTML = `<span>${escapeHtml(row.title)}</span><span class="tabular">${formatBytes(row.sizeBytes)}</span>`;
      els.confirmBreakdown.appendChild(div);
    }
    els.confirmTotalSize.textContent = formatBytes(totalBytes);
    els.confirmProceed.onclick = () => {
      els.confirmModal.classList.add("hidden");
      showProgressModal();
      send("app.cleanup", payload);
    };
    els.confirmModal.classList.remove("hidden");
  }

  function showProgressModal() {
    els.progressTitle.textContent = "Cleaning up";
    els.progressStatus.textContent = "Starting permanent cleanup";
    els.progressBar.style.width = "4%";
    els.progressSummary.classList.add("hidden");
    els.progressSummary.innerHTML = "";
    els.progressDone.classList.add("hidden");
    els.progressModal.classList.remove("hidden");
  }

  function handleCleanupProgress(p) {
    els.progressBar.style.width = `${p.percent}%`;
    els.progressStatus.textContent = p.status || "Deleting selected files";
  }

  function handleCleanupCompleted(result) {
    els.progressTitle.textContent = "Cleanup complete";
    els.progressBar.style.width = "100%";
    els.progressStatus.textContent = `Freed ${formatBytes(result.freedBytes)} permanently.`;

    const lines = [`Deleted ${result.deletedCount.toLocaleString()} items.`];
    if (result.skippedCount > 0) {
      lines.push(`Skipped ${result.skippedCount.toLocaleString()} locked files (${formatBytes(result.skippedBytes)}).`);
    }
    for (const note of result.notes || []) {
      lines.push(note);
    }

    els.progressSummary.innerHTML = lines.map((l) => `<div>${escapeHtml(l)}</div>`).join("");
    els.progressSummary.classList.remove("hidden");
    els.progressDone.classList.remove("hidden");

    // Clear selections that were deleted
    if (state.activeCategoryId) {
      state.selectedReviewPaths.set(state.activeCategoryId, new Set());
    } else {
      state.selectedReviewPaths.clear();
    }
  }

  function escapeHtml(str) {
    return String(str ?? "")
      .replace(/&/g, "&amp;")
      .replace(/</g, "&lt;")
      .replace(/>/g, "&gt;")
      .replace(/"/g, "&quot;");
  }

  // Event wiring
  els.driveSelect.addEventListener("change", () => switchDrive(els.driveSelect.value));
  els.rescanBtn.addEventListener("click", () => send("app.scan", { drive: state.activeDrive }));
  els.applyBtn.addEventListener("click", () => openConfirmModal(null));

  els.galleryBackBtn.addEventListener("click", closeGallery);
  els.galleryConfirmBtn.addEventListener("click", closeGallery);
  els.galleryDeleteBtn.addEventListener("click", () => openConfirmModal(state.activeCategoryId));
  els.gallerySort.addEventListener("change", () => {
    state.gallerySort = els.gallerySort.value;
    if (state.activeCategoryId) renderGallery(state.activeCategoryId);
  });

  els.selectOlderBtn.addEventListener("click", () => {
    if (!state.report || !state.activeCategoryId) return;
    const cat = state.report.categories.find((c) => c.id === state.activeCategoryId);
    if (!cat) return;
    const cutoff = Date.now() - 30 * 24 * 60 * 60 * 1000;
    const set = state.selectedReviewPaths.get(cat.id) || new Set();
    for (const item of cat.items) {
      if (new Date(item.lastModifiedUtc).getTime() <= cutoff) {
        set.add(item.path);
      }
    }
    state.selectedReviewPaths.set(cat.id, set);
    renderGallery(cat.id);
  });

  els.clearCatBtn.addEventListener("click", () => {
    if (!state.activeCategoryId) return;
    state.selectedReviewPaths.set(state.activeCategoryId, new Set());
    renderGallery(state.activeCategoryId);
  });

  els.addFolderBtn.addEventListener("click", () => {
    if (state.activeCategoryId) send("app.addCustomFolder", { categoryId: state.activeCategoryId });
  });
  els.emptyAddFolderBtn.addEventListener("click", () => {
    if (state.activeCategoryId) send("app.addCustomFolder", { categoryId: state.activeCategoryId });
  });

  els.lightboxClose.addEventListener("click", closeLightbox);
  els.lightbox.addEventListener("click", (e) => {
    if (e.target === els.lightbox) closeLightbox();
  });
  els.lightboxToggleSelect.addEventListener("click", () => {
    if (!state.lightboxItem) return;
    toggleItemSelection(state.lightboxItem.categoryId, state.lightboxItem.item.path);
    syncLightboxButton();
  });

  els.confirmCancel.addEventListener("click", () => els.confirmModal.classList.add("hidden"));
  els.confirmModal.addEventListener("click", (e) => {
    if (e.target === els.confirmModal) els.confirmModal.classList.add("hidden");
  });

  els.progressDone.addEventListener("click", () => {
    els.progressModal.classList.add("hidden");
    if (state.activeCategoryId) {
      renderGallery(state.activeCategoryId);
    } else {
      renderOverview();
    }
  });

  document.addEventListener("keydown", (e) => {
    if (e.key === "Escape") {
      if (!els.lightbox.classList.contains("hidden")) closeLightbox();
      else if (!els.confirmModal.classList.contains("hidden")) els.confirmModal.classList.add("hidden");
    }
  });

  // WebView2 bridge listener
  if (window.chrome && window.chrome.webview) {
    window.chrome.webview.addEventListener("message", (event) => {
      const msg = event.data;
      if (!msg || !msg.type) return;

      switch (msg.type) {
        case "window.state":
          updateMaximizeIcon(!!msg.payload.maximized);
          break;
        case "scan.started":
          handleScanStarted();
          break;
        case "scan.completed":
          handleScanCompleted(msg.payload);
          break;
        case "thumbnail.result":
          handleThumbnailResult(msg.payload);
          break;
        case "cleanup.progress":
          handleCleanupProgress(msg.payload);
          break;
        case "cleanup.completed":
          handleCleanupCompleted(msg.payload);
          break;
      }
    });
  }

  initWindowChrome();
  startSplashSequence();
  send("app.ready");
})();
