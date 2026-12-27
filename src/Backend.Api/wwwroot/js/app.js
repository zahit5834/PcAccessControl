(function () {
  "use strict";

  const SESSION_STATE_TITLES = {
    0: "Çevrimdışı",
    1: "Boşta / Giriş Yok",
    2: "Tarayıcı Modu (Chrome)",
    3: "Oturum Onayı Bekleniyor",
    4: "Oturum Aktif",
    5: "Ben Oynuyorum (Süresiz)",
    6: "Kapanıyor",
    7: "Kilitli",
    8: "Erişim Reddedildi"
  };

  const REQUEST_TYPE_TITLES = {
    0: "Oturum Açma Onayı",
    1: "Ek Süre Talebi"
  };

  const REQUEST_STATUS_TITLES = {
    0: "Bekliyor",
    1: "Onaylandı",
    2: "Düzenlenip Onaylandı",
    3: "Reddedildi",
    4: "Süresi Doldu",
    5: "Kural Gereği Engellendi"
  };

  const DAY_NAMES = {
    0: "Pazar",
    1: "Pazartesi",
    2: "Salı",
    3: "Çarşamba",
    4: "Perşembe",
    5: "Cuma",
    6: "Cumartesi"
  };

  const TAB_TITLES = {
    dashboard: "Kontrol Paneli",
    rules: "Haftalık Kurallar",
    logs: "İşlem Geçmişi",
    settings: "Ayarlar"
  };

  const state = {
    activeTab: "dashboard",
    isSignalRConnected: false,
    pcStatus: null,
    pendingRequests: [],
    rules: [],
    draftRules: [],
    auditLogs: [],
    admins: [],
    logFilter: "",
    editingRequest: null,
    soundEnabled: localStorage.getItem("pcaccess.sound") !== "false"
  };

  const signalR = new window.SignalRWebClient(window.ApiClient);
  let countdownInterval = null;

  function $(id) {
    return document.getElementById(id);
  }

  function escapeHtml(val) {
    return String(val ?? "")
      .replace(/&/g, "&amp;")
      .replace(/</g, "&lt;")
      .replace(/>/g, "&gt;")
      .replace(/"/g, "&quot;")
      .replace(/'/g, "&#39;");
  }

  function formatDuration(sec) {
    const s = Math.max(0, Math.floor(sec || 0));
    const h = Math.floor(s / 3600);
    const m = Math.floor((s % 3600) / 60);
    const rem = s % 60;
    return [h, m, rem].map((v) => String(v).padStart(2, "0")).join(":");
  }

  function formatTime(iso) {
    if (!iso) return "-";
    try {
      const d = new Date(iso);
      return d.toLocaleString("tr-TR", {
        day: "2-digit",
        month: "2-digit",
        hour: "2-digit",
        minute: "2-digit",
        second: "2-digit"
      });
    } catch {
      return String(iso);
    }
  }

  function showToast(message, type = "info") {
    const container = $("toast-container");
    const el = document.createElement("div");
    el.className = `toast toast-${type}`;
    el.textContent = message;
    container.appendChild(el);
    setTimeout(() => {
      el.remove();
    }, 4500);
  }

  function playAlertChime() {
    if (!state.soundEnabled) return;
    try {
      const AudioCtx = window.AudioContext || window.webkitAudioContext;
      if (!AudioCtx) return;
      const ctx = new AudioCtx();
      const osc = ctx.createOscillator();
      const gain = ctx.createGain();
      osc.type = "sine";
      osc.frequency.setValueAtTime(660, ctx.currentTime);
      osc.frequency.setValueAtTime(880, ctx.currentTime + 0.14);
      gain.gain.setValueAtTime(0.08, ctx.currentTime);
      gain.gain.exponentialRampToValueAtTime(0.001, ctx.currentTime + 0.45);
      osc.connect(gain);
      gain.connect(ctx.destination);
      osc.start();
      osc.stop(ctx.currentTime + 0.46);
    } catch {
      // Ignore browser autoplay restrictions
    }
  }

  function setGlobalError(msg) {
    const box = $("global-error");
    if (!msg) {
      box.classList.add("hidden");
      box.textContent = "";
    } else {
      box.textContent = msg;
      box.classList.remove("hidden");
    }
  }

  function switchTab(tab) {
    state.activeTab = tab;
    $("page-title").textContent = TAB_TITLES[tab] || "Kontrol Paneli";

    document.querySelectorAll(".tab-panel").forEach((p) => p.classList.remove("active"));
    const panel = $(`tab-${tab}`);
    if (panel) panel.classList.add("active");

    document.querySelectorAll(".nav-item, .bottom-nav-item").forEach((btn) => {
      btn.classList.toggle("active", btn.dataset.tab === tab);
    });
  }

  function renderConnectionStatus() {
    const ok = state.isSignalRConnected;
    const dotClass = ok ? "dot dot-ok" : "dot dot-warn";
    const label = ok ? "Canlı (SignalR)" : "Bağlanıyor...";
    const shortLabel = ok ? "Canlı" : "Bağlanıyor";

    $("sidebar-conn-dot").className = dotClass;
    $("sidebar-conn-text").textContent = label;
    $("topbar-conn-dot").className = dotClass;
    $("topbar-conn-text").textContent = shortLabel;
    $("settings-signalr-state").textContent = ok ? "Bağlı (Gerçek Zamanlı)" : "Yeniden bağlanıyor...";
  }

  function renderPcStatus() {
    const st = state.pcStatus;
    if (!st) return;

    $("pc-machine-name").textContent = st.machineName || "EV-OYUN-PC";
    $("pc-state-title").textContent = SESSION_STATE_TITLES[st.currentState] || "Bilinmiyor";

    const onlineBadge = $("pc-online-badge");
    if (st.isOnline) {
      onlineBadge.textContent = "ÇEVRİMİÇİ";
      onlineBadge.className = "pill pill-green";
    } else {
      onlineBadge.textContent = "ÇEVRİMDIŞI";
      onlineBadge.className = "pill pill-gray";
    }

    const caption = $("countdown-caption");
    const display = $("countdown-display");
    display.className = "countdown-value";

    if (st.unlimitedMode) {
      caption.textContent = "MOD";
      display.textContent = "SÜRESİZ";
      display.classList.add("unlimited");
    } else if (st.currentState === 6) {
      caption.textContent = "KAPATMA GERİ SAYIMI";
      display.textContent = `${st.graceSecondsRemaining ?? 0} sn`;
      display.classList.add("danger");
    } else {
      caption.textContent = "KALAN SÜRE";
      display.textContent = formatDuration(st.remainingSeconds);
      if (st.remainingSeconds > 0 && st.remainingSeconds <= 300 && st.currentState === 4) {
        display.classList.add("warning");
      }
    }

    $("pc-active-user").textContent = st.activeWindowsUser || "-";
    $("pc-today-used").textContent = `${st.todayUsedMinutes ?? 0} dk`;
    $("pc-rule-badge").textContent = st.ruleAllowsNow ? "İzinli" : "Kapalı";
    $("pc-rule-badge").style.color = st.ruleAllowsNow ? "var(--success)" : "var(--warning)";
    $("pc-rule-message").textContent = st.ruleStatusMessage || "";

    const toggle = $("unlimited-toggle");
    if (toggle.checked !== Boolean(st.unlimitedMode)) {
      toggle.checked = Boolean(st.unlimitedMode);
    }

    const unlimCard = $("unlimited-card");
    const unlimMeta = $("unlimited-meta");
    unlimCard.classList.toggle("is-on", Boolean(st.unlimitedMode));
    if (st.unlimitedMode && st.unlimitedModeByAdminName) {
      unlimMeta.textContent = `Aktif eden: ${st.unlimitedModeByAdminName}`;
      unlimMeta.classList.remove("hidden");
    } else {
      unlimMeta.classList.add("hidden");
    }
  }

  function renderPendingRequests() {
    const count = state.pendingRequests.length;
    $("pending-count-pill").textContent = String(count);

    const sideBadge = $("sidebar-badge");
    const mobBadge = $("mobile-badge");
    if (count > 0) {
      sideBadge.textContent = String(count);
      sideBadge.classList.remove("hidden");
      mobBadge.textContent = String(count);
      mobBadge.classList.remove("hidden");
    } else {
      sideBadge.classList.add("hidden");
      mobBadge.classList.add("hidden");
    }

    const container = $("pending-list");
    if (count === 0) {
      container.innerHTML = `<div class="empty-state">Şu anda bekleyen onay veya süre talebi yok.</div>`;
      return;
    }

    container.innerHTML = state.pendingRequests
      .map((req) => {
        const typeLabel = REQUEST_TYPE_TITLES[req.type] || "Talep";
        const noteHtml = req.userNote
          ? `<div class="request-note"><strong>Not:</strong> ${escapeHtml(req.userNote)}</div>`
          : "";
        return `
          <div class="request-card" data-req-id="${escapeHtml(req.id)}">
            <div class="request-top">
              <span class="request-type">${escapeHtml(typeLabel)}</span>
              <span class="request-mins">${escapeHtml(req.requestedMinutes)} dk</span>
            </div>
            <div>
              <strong>Kullanıcı:</strong> ${escapeHtml(req.windowsUserName)}
              <div class="muted-sm">${escapeHtml(formatTime(req.createdAtUtc))}</div>
            </div>
            ${noteHtml}
            <div class="actions-grid">
              <button class="btn btn-success btn-sm" data-action="approve" data-id="${escapeHtml(req.id)}" type="button">Onayla</button>
              <button class="btn btn-secondary btn-sm" data-action="edit" data-id="${escapeHtml(req.id)}" type="button">Düzenle</button>
              <button class="btn btn-danger btn-sm" data-action="deny" data-id="${escapeHtml(req.id)}" type="button">Reddet</button>
            </div>
          </div>
        `;
      })
      .join("");
  }

  function orderRulesMondayFirst(rules) {
    return [...rules].sort((a, b) => {
      const av = a.dayOfWeek === 0 ? 7 : a.dayOfWeek;
      const bv = b.dayOfWeek === 0 ? 7 : b.dayOfWeek;
      return av - bv;
    });
  }

  function renderRules() {
    const container = $("rules-list");
    if (state.draftRules.length === 0) {
      container.innerHTML = `<div class="empty-state">Kural bulunamadı.</div>`;
      return;
    }

    container.innerHTML = state.draftRules
      .map((rule, idx) => {
        const dayName = DAY_NAMES[rule.dayOfWeek] || `Gün ${rule.dayOfWeek}`;
        return `
          <div class="rule-card ${rule.isAllowed ? "is-allowed" : ""}" data-rule-idx="${idx}">
            <div class="rule-card-head">
              <span class="rule-day">${escapeHtml(dayName)}</span>
              <label class="switch switch-sm" aria-label="${escapeHtml(dayName)} izinli">
                <input type="checkbox" data-rule-field="isAllowed" data-idx="${idx}" ${rule.isAllowed ? "checked" : ""} />
                <span class="slider"></span>
              </label>
            </div>
            <div class="rule-fields ${rule.isAllowed ? "" : "hidden"}">
              <div class="field">
                <label>Günlük Kota (dakika)</label>
                <input type="number" min="0" max="1440" step="15" value="${escapeHtml(rule.dailyLimitMinutes)}" data-rule-field="dailyLimitMinutes" data-idx="${idx}" />
              </div>
              <div class="rule-time-row">
                <div class="field">
                  <label>Başlangıç</label>
                  <input type="time" value="${escapeHtml(rule.allowedStartTime)}" data-rule-field="allowedStartTime" data-idx="${idx}" />
                </div>
                <div class="field">
                  <label>Bitiş</label>
                  <input type="time" value="${escapeHtml(rule.allowedEndTime)}" data-rule-field="allowedEndTime" data-idx="${idx}" />
                </div>
              </div>
              <label class="checkbox-row">
                <input type="checkbox" data-rule-field="requireApprovalOnLogin" data-idx="${idx}" ${rule.requireApprovalOnLogin ? "checked" : ""} />
                <span>Girişte onay iste</span>
              </label>
            </div>
          </div>
        `;
      })
      .join("");
  }

  function renderLogs() {
    const filter = state.logFilter.trim().toLowerCase();
    const filtered = !filter
      ? state.auditLogs
      : state.auditLogs.filter((l) =>
          `${l.actorName} ${l.action} ${l.details}`.toLowerCase().includes(filter)
        );

    const container = $("logs-list");
    if (filtered.length === 0) {
      container.innerHTML = `<div class="empty-state" style="border:none;">Kayıt bulunamadı.</div>`;
      return;
    }

    container.innerHTML = filtered
      .map(
        (log) => `
          <div class="log-row">
            <div class="log-top">
              <span class="log-action">${escapeHtml(log.action)}</span>
              <span class="log-time">${escapeHtml(formatTime(log.timestampUtc))}</span>
            </div>
            <div class="log-details">${escapeHtml(log.details)}</div>
            <div class="log-actor">İşlemi Yapan: ${escapeHtml(log.actorName)}</div>
          </div>
        `
      )
      .join("");
  }

  function renderSettings() {
    $("sidebar-admin-name").textContent = window.ApiClient.adminDisplayName;
    $("settings-server-url").textContent = window.ApiClient.serverUrl;
    $("settings-pc-id").textContent = window.ApiClient.pcId;
    $("settings-admin-name").textContent = window.ApiClient.adminDisplayName;
    $("sound-toggle").checked = state.soundEnabled;

    const activeCount = state.admins.filter((a) => a.isActive).length;
    const maxAdmins = typeof window.ApiClient.maxAdmins === "number" ? window.ApiClient.maxAdmins : 5;
    $("create-invite-btn").disabled = maxAdmins > 0 && activeCount >= maxAdmins;
    const limitDesc = $("admins-limit-desc");
    if (limitDesc) {
      limitDesc.textContent = maxAdmins > 0
        ? `Sistem en fazla ${maxAdmins} aktif yönetici cihazını destekler (${activeCount}/${maxAdmins}).`
        : `Sistem sınırsız aktif yönetici cihazını destekler (${activeCount} aktif).`;
    }

    const list = $("admins-list");
    if (state.admins.length === 0) {
      list.innerHTML = `<div class="muted-sm">Yönetici listesi boş.</div>`;
      return;
    }

    const myId = window.ApiClient.adminId;
    list.innerHTML = state.admins
      .map((a) => {
        const isMe = myId && a.id.toLowerCase() === myId.toLowerCase();
        const statusPill = a.isActive
          ? `<span class="pill pill-green">Aktif</span>`
          : `<span class="pill pill-gray">İptal</span>`;
        const revokeBtn =
          a.isActive && !isMe
            ? `<button class="btn btn-danger btn-sm" data-revoke-id="${escapeHtml(a.id)}" type="button">Kaldır</button>`
            : "";
        return `
          <div class="admin-row">
            <div>
              <div class="admin-name">${escapeHtml(a.displayName)} ${isMe ? "(Bu Cihaz)" : ""}</div>
              <div class="admin-sub">${escapeHtml(a.deviceIdentifier)} • Son görülme: ${escapeHtml(formatTime(a.lastSeenAtUtc))}</div>
            </div>
            <div style="display:flex;align-items:center;gap:8px;">
              ${statusPill}
              ${revokeBtn}
            </div>
          </div>
        `;
      })
      .join("");
  }

  function openEditModal(req) {
    state.editingRequest = req;
    $("edit-modal-summary").textContent = `${req.windowsUserName} • ${REQUEST_TYPE_TITLES[req.type] || "Talep"} (Talep edilen: ${req.requestedMinutes} dk)`;
    $("edit-minutes-input").value = String(req.requestedMinutes || 30);
    $("edit-note-input").value = "";
    $("edit-modal").classList.remove("hidden");
  }

  function closeEditModal() {
    state.editingRequest = null;
    $("edit-modal").classList.add("hidden");
  }

  function openShutdownModal() {
    $("shutdown-modal").classList.remove("hidden");
  }

  function closeShutdownModal() {
    $("shutdown-modal").classList.add("hidden");
  }

  async function refreshAll() {
    try {
      setGlobalError("");
      const [status, pending, rules, logs, admins] = await Promise.all([
        window.ApiClient.getPcStatus(),
        window.ApiClient.getPendingRequests(),
        window.ApiClient.getRules(),
        window.ApiClient.getAuditLogs(100),
        window.ApiClient.getAdmins()
      ]);

      state.pcStatus = status;
      state.pendingRequests = Array.isArray(pending) ? pending : [];
      state.rules = Array.isArray(rules) ? rules : [];
      state.draftRules = orderRulesMondayFirst(state.rules.map((r) => ({ ...r })));
      state.auditLogs = Array.isArray(logs) ? logs : [];
      state.admins = Array.isArray(admins) ? admins : [];

      renderPcStatus();
      renderPendingRequests();
      renderRules();
      renderLogs();
      renderSettings();
    } catch (err) {
      setGlobalError(err.message || "Veriler alınamadı.");
      if (err.status === 401) {
        showToast("Oturum geçersiz; lütfen tekrar eşleştirin.", "error");
      }
    }
  }

  function setupSignalR() {
    signalR.on("onConnectionChanged", (connected) => {
      state.isSignalRConnected = connected;
      renderConnectionStatus();
    });

    signalR.on("onPcStatusUpdated", (dto) => {
      state.pcStatus = dto;
      renderPcStatus();
    });

    signalR.on("onPendingRequestCreated", (req) => {
      if (!req) return;
      if (!state.pendingRequests.some((r) => r.id === req.id)) {
        state.pendingRequests.unshift(req);
      }
      renderPendingRequests();
      playAlertChime();
      showToast(`${req.windowsUserName}: ${REQUEST_TYPE_TITLES[req.type] || "Yeni talep"} (${req.requestedMinutes} dk)`, "warning");
    });

    signalR.on("onRequestResolved", (resolved) => {
      if (!resolved) return;
      state.pendingRequests = state.pendingRequests.filter((r) => r.id !== resolved.id);
      renderPendingRequests();
      const statusText = REQUEST_STATUS_TITLES[resolved.status] || "Sonuçlandı";
      showToast(`${resolved.resolvedByAdminName || "Yönetici"}: ${statusText}`, "success");
    });

    signalR.on("onRuleViolationAlert", (alert) => {
      if (!alert) return;
      playAlertChime();
      showToast(`Kural İhlali (${alert.windowsUserName}): ${alert.reason}`, "error");
    });

    signalR.on("onRulesUpdated", (rules) => {
      if (!Array.isArray(rules)) return;
      state.rules = rules;
      state.draftRules = orderRulesMondayFirst(rules.map((r) => ({ ...r })));
      renderRules();
    });

    signalR.on("onAuditLogCreated", (log) => {
      if (!log) return;
      if (!state.auditLogs.some((l) => l.id === log.id)) {
        state.auditLogs.unshift(log);
      }
      renderLogs();
    });
  }

  function startCountdownLoop() {
    clearInterval(countdownInterval);
    countdownInterval = setInterval(() => {
      const st = state.pcStatus;
      if (!st || !st.isOnline) return;
      if (st.currentState === 4 && !st.unlimitedMode && st.remainingSeconds > 0) {
        st.remainingSeconds -= 1;
        renderPcStatus();
      } else if (st.currentState === 6 && typeof st.graceSecondsRemaining === "number" && st.graceSecondsRemaining > 0) {
        st.graceSecondsRemaining -= 1;
        renderPcStatus();
      }
    }, 1000);
  }

  function showPairingView() {
    signalR.disconnect();
    $("app-shell").classList.add("hidden");
    $("pairing-view").classList.remove("hidden");
    $("pair-server-url").value = window.ApiClient.serverUrl;
    $("pair-pc-id").value = window.ApiClient.pcId;
    $("pair-api-key").value = window.ApiClient.apiKey;
  }

  async function enterAppShell() {
    $("pairing-view").classList.add("hidden");
    $("app-shell").classList.remove("hidden");
    renderConnectionStatus();
    renderSettings();
    signalR.connect();
    startCountdownLoop();
    await refreshAll();
  }

  function bindEvents() {
    // Pairing form
    $("pairing-form").addEventListener("submit", async (e) => {
      e.preventDefault();
      const errBox = $("pair-error");
      const btn = $("pair-submit-btn");
      errBox.classList.add("hidden");
      btn.disabled = true;
      btn.textContent = "Bağlanıyor...";

      try {
        await window.ApiClient.pair({
          serverUrl: $("pair-server-url").value,
          pcId: $("pair-pc-id").value,
          apiKey: $("pair-api-key").value,
          displayName: $("pair-display-name").value,
          inviteCode: $("pair-invite-code").value
        });
        showToast("Yönetici cihazı başarıyla eşleştirildi.", "success");
        await enterAppShell();
      } catch (err) {
        errBox.textContent = err.message || "Eşleştirme başarısız oldu.";
        errBox.classList.remove("hidden");
      } finally {
        btn.disabled = false;
        btn.textContent = "Eşleştir ve Bağlan";
      }
    });

    // Tab navigation
    document.querySelectorAll("[data-tab]").forEach((btn) => {
      btn.addEventListener("click", () => switchTab(btn.dataset.tab));
    });

    // Refresh
    $("refresh-btn").addEventListener("click", () => refreshAll());

    // Unlimited mode toggle
    $("unlimited-toggle").addEventListener("change", async (e) => {
      const enabled = e.target.checked;
      try {
        state.pcStatus = await window.ApiClient.setUnlimitedMode(enabled);
        renderPcStatus();
        showToast(
          enabled ? "Ben Oynuyorum (Süresiz Mod) açıldı." : "Normal kontrol kurallarına dönüldü.",
          "success"
        );
      } catch (err) {
        e.target.checked = !enabled;
        showToast(err.message || "İşlem başarısız.", "error");
      }
    });

    // Adjust time quick buttons
    document.querySelectorAll("[data-adjust]").forEach((btn) => {
      btn.addEventListener("click", async () => {
        const delta = parseInt(btn.dataset.adjust, 10);
        try {
          state.pcStatus = await window.ApiClient.adjustTime(delta);
          renderPcStatus();
          showToast(delta > 0 ? `+${delta} dk eklendi.` : `${delta} dk düşüldü.`, "success");
        } catch (err) {
          showToast(err.message || "Süre güncellenemedi.", "error");
        }
      });
    });

    // Manual exact remaining time override
    async function submitManualTime() {
      const input = $("set-time-input");
      const raw = input.value.trim();
      const mins = parseInt(raw, 10);
      if (raw === "" || isNaN(mins) || mins < 0 || mins > 720) {
        showToast("Lütfen 0 ile 720 arasında bir dakika girin.", "error");
        return;
      }
      if (mins === 0 && !confirm("Kalan süre 0 dakika olarak ayarlanırsa bilgisayar 60 saniye içinde kapanır. Devam edilsin mi?")) {
        return;
      }
      const btn = $("set-time-btn");
      btn.disabled = true;
      try {
        state.pcStatus = await window.ApiClient.setRemainingTime(mins);
        renderPcStatus();
        input.value = "";
        showToast(`Kalan süre ${mins} dk olarak ayarlandı.`, "success");
      } catch (err) {
        showToast(err.message || "Süre ayarlanamadı.", "error");
      } finally {
        btn.disabled = false;
      }
    }
    $("set-time-btn").addEventListener("click", submitManualTime);
    $("set-time-input").addEventListener("keydown", (e) => {
      if (e.key === "Enter") {
        e.preventDefault();
        submitManualTime();
      }
    });

    // Force lock & shutdown
    $("force-lock-btn").addEventListener("click", async () => {
      try {
        await window.ApiClient.forceLock();
        showToast("Kilitleme komutu gönderildi.", "warning");
      } catch (err) {
        showToast(err.message || "Kilit komutu başarısız.", "error");
      }
    });

    $("force-shutdown-btn").addEventListener("click", openShutdownModal);
    $("shutdown-modal-close").addEventListener("click", closeShutdownModal);
    $("shutdown-modal-cancel").addEventListener("click", closeShutdownModal);
    $("shutdown-modal-confirm").addEventListener("click", async () => {
      closeShutdownModal();
      try {
        await window.ApiClient.forceShutdown();
        showToast("Kapatma komutu gönderildi.", "warning");
      } catch (err) {
        showToast(err.message || "Kapatma komutu başarısız.", "error");
      }
    });

    // Pending request actions (event delegation)
    $("pending-list").addEventListener("click", async (e) => {
      const btn = e.target.closest("button[data-action]");
      if (!btn) return;
      const id = btn.dataset.id;
      const action = btn.dataset.action;
      const req = state.pendingRequests.find((r) => r.id === id);
      if (!req) return;

      if (action === "edit") {
        openEditModal(req);
        return;
      }

      btn.disabled = true;
      try {
        if (action === "approve") {
          const resolved = await window.ApiClient.approveRequest(id);
          state.pendingRequests = state.pendingRequests.filter((r) => r.id !== resolved.id);
          renderPendingRequests();
          showToast(`Talep onaylandı (${resolved.approvedMinutes ?? req.requestedMinutes} dk).`, "success");
        } else if (action === "deny") {
          const resolved = await window.ApiClient.denyRequest(id);
          state.pendingRequests = state.pendingRequests.filter((r) => r.id !== resolved.id);
          renderPendingRequests();
          showToast("Talep reddedildi.", "warning");
        }
      } catch (err) {
        showToast(err.message || "İşlem başarısız.", "error");
        await refreshAll();
      }
    });

    // Edit duration modal
    $("edit-modal-close").addEventListener("click", closeEditModal);
    $("edit-modal-cancel").addEventListener("click", closeEditModal);
    document.querySelectorAll("[data-chip]").forEach((chip) => {
      chip.addEventListener("click", () => {
        $("edit-minutes-input").value = chip.dataset.chip;
      });
    });
    $("edit-modal-confirm").addEventListener("click", async () => {
      const req = state.editingRequest;
      if (!req) return;
      const mins = parseInt($("edit-minutes-input").value, 10);
      if (isNaN(mins) || mins < 1 || mins > 720) {
        showToast("Lütfen 1 ile 720 arasında bir süre girin.", "error");
        return;
      }
      const note = $("edit-note-input").value.trim() || null;
      closeEditModal();
      try {
        const resolved = await window.ApiClient.approveRequest(req.id, mins, note);
        state.pendingRequests = state.pendingRequests.filter((r) => r.id !== resolved.id);
        renderPendingRequests();
        showToast(`Süre düzenlenip onaylandı (${mins} dk).`, "success");
      } catch (err) {
        showToast(err.message || "Onaylama başarısız.", "error");
        await refreshAll();
      }
    });

    // Rules editor changes
    $("rules-list").addEventListener("change", (e) => {
      const el = e.target;
      const field = el.dataset.ruleField;
      const idx = parseInt(el.dataset.idx, 10);
      if (!field || isNaN(idx) || !state.draftRules[idx]) return;

      if (field === "isAllowed" || field === "requireApprovalOnLogin") {
        state.draftRules[idx][field] = el.checked;
        if (field === "isAllowed") renderRules();
      } else if (field === "dailyLimitMinutes") {
        state.draftRules[idx][field] = Math.max(0, Math.min(1440, parseInt(el.value, 10) || 0));
      } else {
        state.draftRules[idx][field] = el.value;
      }
    });

    $("save-rules-btn").addEventListener("click", async () => {
      const btn = $("save-rules-btn");
      btn.disabled = true;
      try {
        const updated = await window.ApiClient.updateRules(state.draftRules);
        state.rules = updated;
        state.draftRules = orderRulesMondayFirst(updated.map((r) => ({ ...r })));
        renderRules();
        showToast("Haftalık kurallar kaydedildi.", "success");
      } catch (err) {
        showToast(err.message || "Kurallar kaydedilemedi.", "error");
      } finally {
        btn.disabled = false;
      }
    });

    // Audit log filter
    $("log-filter-input").addEventListener("input", (e) => {
      state.logFilter = e.target.value;
      renderLogs();
    });

    // Settings actions
    $("create-invite-btn").addEventListener("click", async () => {
      try {
        const invite = await window.ApiClient.createInvite("Yeni Yönetici", 60);
        $("invite-code-text").textContent = invite.code;
        $("invite-expiry-text").textContent = `Son geçerlilik: ${formatTime(invite.expiresAtUtc)}`;
        $("invite-result-box").classList.remove("hidden");
        showToast("Yeni davet kodu oluşturuldu.", "success");
      } catch (err) {
        showToast(err.message || "Davet kodu oluşturulamadı.", "error");
      }
    });

    $("copy-invite-btn").addEventListener("click", async () => {
      const code = $("invite-code-text").textContent;
      try {
        await navigator.clipboard.writeText(code);
        showToast("Davet kodu kopyalandı.", "success");
      } catch {
        showToast("Kopyalama başarısız; kodu elle seçebilirsiniz.", "warning");
      }
    });

    $("admins-list").addEventListener("click", async (e) => {
      const btn = e.target.closest("button[data-revoke-id]");
      if (!btn) return;
      const id = btn.dataset.revokeId;
      try {
        await window.ApiClient.revokeAdmin(id);
        state.admins = await window.ApiClient.getAdmins();
        renderSettings();
        showToast("Yönetici yetkisi kaldırıldı.", "success");
      } catch (err) {
        showToast(err.message || "Yönetici kaldırılamadı.", "error");
      }
    });

    $("sound-toggle").addEventListener("change", (e) => {
      state.soundEnabled = e.target.checked;
      localStorage.setItem("pcaccess.sound", String(state.soundEnabled));
    });

    $("logout-btn").addEventListener("click", () => {
      window.ApiClient.clearSession();
      state.pcStatus = null;
      state.pendingRequests = [];
      state.rules = [];
      state.draftRules = [];
      state.auditLogs = [];
      state.admins = [];
      showPairingView();
    });
  }

  function init() {
    setupSignalR();
    bindEvents();

    document.addEventListener("visibilitychange", () => {
      if (document.visibilityState === "visible" && window.ApiClient.isPaired()) {
        if (!state.isSignalRConnected) {
          signalR.disconnect();
          signalR.connect();
        }
        refreshAll();
      }
    });

    if (window.ApiClient.isPaired()) {
      enterAppShell();
    } else {
      showPairingView();
    }
  }

  if (document.readyState === "loading") {
    document.addEventListener("DOMContentLoaded", init);
  } else {
    init();
  }
})();
