(function (global) {
  "use strict";

  const STORAGE_KEYS = {
    serverUrl: "pcaccess.serverUrl",
    pcId: "pcaccess.pcId",
    apiKey: "pcaccess.apiKey",
    accessToken: "pcaccess.accessToken",
    refreshToken: "pcaccess.refreshToken",
    signingSecret: "pcaccess.signingSecret",
    adminId: "pcaccess.adminId",
    adminDisplayName: "pcaccess.adminDisplayName",
    deviceIdentifier: "pcaccess.deviceIdentifier"
  };

  function generateDeviceId() {
    if (typeof crypto !== "undefined" && typeof crypto.randomUUID === "function") {
      return `web-${crypto.randomUUID()}`;
    }
    const rand = Math.random().toString(16).slice(2) + Date.now().toString(16);
    return `web-${rand}`;
  }

  const ApiClient = {
    maxAdmins: 5,
    get serverUrl() {
      const stored = localStorage.getItem(STORAGE_KEYS.serverUrl);
      if (stored) return stored.replace(/\/+$/, "");
      return window.location.origin.replace(/\/+$/, "");
    },
    get pcId() {
      return localStorage.getItem(STORAGE_KEYS.pcId) || "ev-oyun-pc";
    },
    get apiKey() {
      return localStorage.getItem(STORAGE_KEYS.apiKey) || "";
    },
    get accessToken() {
      return localStorage.getItem(STORAGE_KEYS.accessToken) || "";
    },
    get refreshToken() {
      return localStorage.getItem(STORAGE_KEYS.refreshToken) || "";
    },
    get signingSecret() {
      return localStorage.getItem(STORAGE_KEYS.signingSecret) || "";
    },
    get adminId() {
      return localStorage.getItem(STORAGE_KEYS.adminId) || "";
    },
    get adminDisplayName() {
      return localStorage.getItem(STORAGE_KEYS.adminDisplayName) || "Yönetici";
    },
    get deviceIdentifier() {
      let id = localStorage.getItem(STORAGE_KEYS.deviceIdentifier);
      if (!id) {
        id = generateDeviceId();
        localStorage.setItem(STORAGE_KEYS.deviceIdentifier, id);
      }
      return id;
    },
    isPaired() {
      return Boolean(this.refreshToken && this.apiKey);
    },
    clearSession() {
      Object.keys(STORAGE_KEYS).forEach((k) => {
        if (k !== "deviceIdentifier") {
          localStorage.removeItem(STORAGE_KEYS[k]);
        }
      });
    },

    async pair({ serverUrl, pcId, apiKey, inviteCode, displayName }) {
      const cleanBase = serverUrl.trim().replace(/\/+$/, "");
      const cleanKey = apiKey.trim();
      const cleanPcId = (pcId || "ev-oyun-pc").trim();

      localStorage.setItem(STORAGE_KEYS.serverUrl, cleanBase);
      localStorage.setItem(STORAGE_KEYS.pcId, cleanPcId);
      localStorage.setItem(STORAGE_KEYS.apiKey, cleanKey);

      const resp = await this.request("POST", "/api/auth/pair", {
        inviteCode: inviteCode.trim(),
        displayName: displayName.trim(),
        deviceIdentifier: this.deviceIdentifier
      }, { requiresBearer: false, signRequest: false, retryOn401: false });

      localStorage.setItem(STORAGE_KEYS.accessToken, resp.accessToken);
      localStorage.setItem(STORAGE_KEYS.refreshToken, resp.refreshToken);
      localStorage.setItem(STORAGE_KEYS.signingSecret, resp.signingSecret);
      localStorage.setItem(STORAGE_KEYS.adminId, resp.adminId);
      localStorage.setItem(STORAGE_KEYS.adminDisplayName, resp.displayName);
      return resp;
    },

    _refreshPromise: null,

    async refreshSession() {
      if (!this.refreshToken) throw new Error("Oturum bilgisi bulunamadı.");
      if (this._refreshPromise) {
        return this._refreshPromise;
      }

      this._refreshPromise = (async () => {
        try {
          const resp = await this.request("POST", "/api/auth/refresh", {
            refreshToken: this.refreshToken,
            deviceIdentifier: this.deviceIdentifier
          }, { requiresBearer: false, signRequest: false, retryOn401: false });

          localStorage.setItem(STORAGE_KEYS.accessToken, resp.accessToken);
          localStorage.setItem(STORAGE_KEYS.refreshToken, resp.refreshToken);
          localStorage.setItem(STORAGE_KEYS.adminDisplayName, resp.displayName);
          return resp;
        } finally {
          this._refreshPromise = null;
        }
      })();

      return this._refreshPromise;
    },

    async request(method, pathAndQuery, bodyObj = undefined, opts = {}) {
      const {
        requiresBearer = true,
        signRequest = true,
        retryOn401 = true
      } = opts;

      const url = this.serverUrl + pathAndQuery;
      const headers = {
        "Accept": "application/json",
        "X-Api-Key": this.apiKey
      };

      let bodyStr = "";
      if (bodyObj !== undefined && bodyObj !== null) {
        bodyStr = JSON.stringify(bodyObj);
        headers["Content-Type"] = "application/json";
      }

      const usedAccessToken = requiresBearer ? this.accessToken : "";
      if (usedAccessToken) {
        headers["Authorization"] = `Bearer ${usedAccessToken}`;
      }

      if (signRequest && this.signingSecret) {
        const ts = Math.floor(Date.now() / 1000);
        headers["X-Timestamp"] = String(ts);
        headers["X-Signature"] = global.PcHmac.signRequest(
          this.signingSecret,
          method,
          pathAndQuery,
          ts,
          bodyStr
        );
      }

      const fetchOpts = { method, headers };
      if (bodyStr) fetchOpts.body = bodyStr;

      const res = await fetch(url, fetchOpts);

      if (res.status === 401 && requiresBearer && retryOn401 && this.refreshToken) {
        // If another parallel request already refreshed the token while this one was in flight, retry with it.
        if (!this.accessToken || this.accessToken === usedAccessToken) {
          await this.refreshSession();
        }
        return this.request(method, pathAndQuery, bodyObj, {
          requiresBearer,
          signRequest,
          retryOn401: false
        });
      }

      if (res.status === 204) return null;

      const maxAdminsHeader = res.headers.get("X-Max-Admins");
      if (maxAdminsHeader !== null) {
        const parsed = parseInt(maxAdminsHeader, 10);
        if (!Number.isNaN(parsed)) {
          this.maxAdmins = parsed;
        }
      }

      const text = await res.text();
      let data = null;
      if (text) {
        try {
          data = JSON.parse(text);
        } catch {
          data = { raw: text };
        }
      }

      if (!res.ok) {
        const errMsg = (data && data.error) ? data.error : `HTTP ${res.status}`;
        const err = new Error(errMsg);
        err.status = res.status;
        err.data = data;
        throw err;
      }

      return data;
    },

    getPcStatus() {
      return this.request("GET", `/api/pc/${encodeURIComponent(this.pcId)}/status`);
    },
    getPendingRequests() {
      return this.request("GET", `/api/requests/pending?pcId=${encodeURIComponent(this.pcId)}`);
    },
    getRules() {
      return this.request("GET", `/api/pc/${encodeURIComponent(this.pcId)}/rules`);
    },
    updateRules(rules) {
      return this.request("PUT", `/api/pc/${encodeURIComponent(this.pcId)}/rules`, { rules });
    },
    setUnlimitedMode(enabled, note = null) {
      return this.request("POST", `/api/pc/${encodeURIComponent(this.pcId)}/unlimited-mode`, { enabled, note });
    },
    adjustTime(deltaMinutes, note = null) {
      return this.request("POST", `/api/pc/${encodeURIComponent(this.pcId)}/adjust-time`, { deltaMinutes, note });
    },
    setRemainingTime(minutes, note = null) {
      return this.request("POST", `/api/pc/${encodeURIComponent(this.pcId)}/set-time`, { minutes, note });
    },
    forceLock(reason = null) {
      return this.request("POST", `/api/pc/${encodeURIComponent(this.pcId)}/lock`, { reason });
    },
    forceShutdown(reason = null) {
      return this.request("POST", `/api/pc/${encodeURIComponent(this.pcId)}/shutdown`, { reason });
    },
    approveRequest(id, approvedMinutes = null, note = null) {
      return this.request("POST", `/api/requests/${encodeURIComponent(id)}/approve`, { approvedMinutes, note });
    },
    denyRequest(id, note = null) {
      return this.request("POST", `/api/requests/${encodeURIComponent(id)}/deny`, { note });
    },
    getAuditLogs(limit = 100) {
      return this.request("GET", `/api/audit-logs?pcId=${encodeURIComponent(this.pcId)}&limit=${limit}`);
    },
    getAdmins() {
      return this.request("GET", "/api/auth/admins");
    },
    createInvite(label = "Yeni Yönetici", expiresInMinutes = 60) {
      return this.request("POST", "/api/auth/invite", { label, expiresInMinutes });
    },
    revokeAdmin(id) {
      return this.request("DELETE", `/api/auth/admins/${encodeURIComponent(id)}`);
    }
  };

  global.ApiClient = ApiClient;
})(window);
