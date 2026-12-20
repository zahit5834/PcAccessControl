(function (global) {
  "use strict";

  const RECORD_SEP = "\x1e";

  class SignalRWebClient {
    constructor(apiClient) {
      this.api = apiClient;
      this.ws = null;
      this.running = false;
      this.pingTimer = null;
      this.reconnectTimer = null;
      this.backoffMs = 2000;
      this.handlers = {
        onConnectionChanged: () => {},
        onPcStatusUpdated: () => {},
        onPendingRequestCreated: () => {},
        onRequestResolved: () => {},
        onRuleViolationAlert: () => {},
        onRulesUpdated: () => {},
        onAuditLogCreated: () => {}
      };
    }

    on(eventName, fn) {
      if (eventName in this.handlers) {
        this.handlers[eventName] = fn;
      }
    }

    connect() {
      if (this.running) return;
      this.running = true;
      this.backoffMs = 2000;
      this._connectOnce();
    }

    disconnect() {
      this.running = false;
      clearInterval(this.pingTimer);
      this.pingTimer = null;
      clearTimeout(this.reconnectTimer);
      this.reconnectTimer = null;
      if (this.ws) {
        try { this.ws.close(1000, "disconnect"); } catch {}
        this.ws = null;
      }
      this.handlers.onConnectionChanged(false);
    }

    async _connectOnce() {
      if (!this.running || !this.api.accessToken) return;

      try {
        const negUrl = `${this.api.serverUrl}/hubs/control/negotiate?negotiateVersion=1`;
        let negRes = await fetch(negUrl, {
          method: "POST",
          headers: {
            "X-Api-Key": this.api.apiKey,
            "Authorization": `Bearer ${this.api.accessToken}`
          }
        });

        if (negRes.status === 401 && this.api.refreshToken) {
          await this.api.refreshSession();
          negRes = await fetch(negUrl, {
            method: "POST",
            headers: {
              "X-Api-Key": this.api.apiKey,
              "Authorization": `Bearer ${this.api.accessToken}`
            }
          });
        }

        if (!negRes.ok) {
          throw new Error(`Negotiate failed: HTTP ${negRes.status}`);
        }

        const negData = await negRes.json();
        const connId = negData.connectionToken || negData.connectionId || "";
        const wsBase = this.api.serverUrl
          .replace(/^https:\/\//i, "wss://")
          .replace(/^http:\/\//i, "ws://");

        const qs = new URLSearchParams({
          id: connId,
          access_token: this.api.accessToken,
          api_key: this.api.apiKey
        });

        const ws = new WebSocket(`${wsBase}/hubs/control?${qs.toString()}`);
        this.ws = ws;

        ws.onopen = () => {
          const handshake = JSON.stringify({ protocol: "json", version: 1 }) + RECORD_SEP;
          ws.send(handshake);
          this.backoffMs = 2000;
          this.handlers.onConnectionChanged(true);
          this._startPing();
        };

        ws.onmessage = (evt) => {
          if (typeof evt.data !== "string") return;
          const frames = evt.data.split(RECORD_SEP).filter(Boolean);
          for (const frame of frames) {
            this._handleFrame(frame);
          }
        };

        ws.onclose = () => {
          clearInterval(this.pingTimer);
          this.pingTimer = null;
          this.handlers.onConnectionChanged(false);
          if (this.running) this._scheduleReconnect();
        };

        ws.onerror = () => {
          try { ws.close(); } catch {}
        };
      } catch {
        this.handlers.onConnectionChanged(false);
        if (this.running) this._scheduleReconnect();
      }
    }

    _startPing() {
      clearInterval(this.pingTimer);
      this.pingTimer = setInterval(() => {
        if (this.ws && this.ws.readyState === WebSocket.OPEN) {
          this.ws.send(JSON.stringify({ type: 6 }) + RECORD_SEP);
        }
      }, 15000);
    }

    _scheduleReconnect() {
      clearTimeout(this.reconnectTimer);
      const wait = this.backoffMs;
      this.backoffMs = Math.min(this.backoffMs * 2, 30000);
      this.reconnectTimer = setTimeout(() => this._connectOnce(), wait);
    }

    _handleFrame(frame) {
      let msg;
      try {
        msg = JSON.parse(frame);
      } catch {
        return;
      }

      // SignalR invocation frame
      if (msg.type !== 1 || !msg.target) return;
      const arg = Array.isArray(msg.arguments) ? msg.arguments[0] : undefined;

      switch (msg.target) {
        case "PcStatusUpdated":
          this.handlers.onPcStatusUpdated(arg);
          break;
        case "PendingRequestCreated":
          this.handlers.onPendingRequestCreated(arg);
          break;
        case "RequestResolved":
          this.handlers.onRequestResolved(arg);
          break;
        case "RuleViolationAlert":
          this.handlers.onRuleViolationAlert(arg);
          break;
        case "RulesUpdated":
          this.handlers.onRulesUpdated(arg);
          break;
        case "AuditLogCreated":
          this.handlers.onAuditLogCreated(arg);
          break;
        default:
          break;
      }
    }
  }

  global.SignalRWebClient = SignalRWebClient;
})(window);
