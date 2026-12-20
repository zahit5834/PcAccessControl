# PcAccessControl API & SignalR Dokümantasyonu

- **Base URL:** `http://156.233.71.74:5858`
- **SignalR Hub:** `http://156.233.71.74:5858/hubs/control`
- **Swagger UI:** `http://156.233.71.74:5858/swagger`

## 1. Güvenlik Başlıkları (HTTPS Olmayan HTTP/WS Bağlantı Güvenliği)

1. **`X-Api-Key`:** `/health` ve `/swagger` dışındaki tüm endpoint'lerde zorunludur. SignalR WebSocket bağlantılarında header veya `?api_key=` query parametresi ile gönderilir.
2. **`Authorization: Bearer <JWT>`:** Eşleştirme (`/api/auth/pair`, `/api/auth/refresh`, `/api/auth/agent/token`) dışındaki tüm endpoint'lerde zorunludur. SignalR için `?access_token=` desteklenir.
3. **HMAC-SHA256 İsteğe Bağlı / Zorunlu İmza (`X-Timestamp`, `X-Signature`):**
   - `Security:EnforceHmacSignature = true` iken eşleşmiş Admin ve Agent isteklerinde zorunludur.
   - Kanonik metin:
     ```text
     {HTTP_METHOD}\n{PATH_AND_QUERY}\n{UNIX_TIMESTAMP_SECONDS}\n{LOWERCASE_SHA256_HEX_OF_BODY}
     ```
   - `X-Signature`: Yukarıdaki metnin kullanıcıya/PC'ye özel `SigningSecret` ile HMAC-SHA256 lowercase hex imzası.

## 2. REST API Endpoint'leri

### Auth & Çoklu Admin
- `POST /api/auth/pair` — Davet kodu ile iOS yönetici cihazını eşleştirir (Maksimum 2 aktif admin). AccessToken, RefreshToken ve SigningSecret döner.
- `POST /api/auth/refresh` — Refresh token rotasyonu yaparak yeni AccessToken verir (Face ID sonrası şifresiz otomatik giriş).
- `POST /api/auth/invite` (`Admin`) — 2. yönetici (Abim) için tek kullanımlık davet kodu üretir.
- `POST /api/auth/apns-token` (`Admin`) — iOS APNs device token günceller.
- `GET /api/auth/admins` (`Admin`) — Kayıtlı yöneticileri listeler.
- `DELETE /api/auth/admins/{id}` (`Admin`) — Diğer yöneticinin erişimini iptal eder.
- `POST /api/auth/agent/token` (`Agent`) — Windows Service için JWT üretir.

### PC Durumu, Süresiz Mod & Kurallar (`Admin`)
- `GET /api/pc` — Kayıtlı PC'lerin durumunu listeler.
- `GET /api/pc/{pcId}/status` — Tek PC için anlık durum, kalan süre, kural durumu.
- `POST /api/pc/{pcId}/unlimited-mode` — `"Ben Oynuyorum (Süresiz Mod)"` aç/kapat.
- `POST /api/pc/{pcId}/adjust-time` — Kalan süreye dakika ekle/çıkar (`DeltaMinutes`).
- `POST /api/pc/{pcId}/lock` — Bilgisayarı uzaktan kilitle.
- `POST /api/pc/{pcId}/shutdown` — Bilgisayarı uzaktan kapat (15 sn grace sonrası).
- `GET /api/pc/{pcId}/rules` — 7 günlük kural listesini döner.
- `PUT /api/pc/{pcId}/rules` — Haftalık kuralları günceller ve Windows Agent'a anlık push eder.

### Talepler & Denetim Kayıtları (`Admin`)
- `GET /api/requests/pending?pcId=` — Bekleyen onay ve süre talepleri.
- `GET /api/requests/recent?pcId=&limit=50` — Son talepler.
- `POST /api/requests/{id}/approve` — Talebi onaylar (`approvedMinutes` gönderilirse süreyi değiştirerek onaylar -> `ApprovedModified`). İkinci bir admin aynı talebe işlem yapmaya çalışırsa `409 Conflict` döner.
- `POST /api/requests/{id}/deny` — Talebi reddeder.
- `GET /api/audit-logs?pcId=&limit=100` — Hangi yöneticinin / sistemin ne zaman işlem yaptığını döner.

## 3. SignalR Hub (`/hubs/control`)

### Agent -> Server
- `ReportAgentState(AgentHeartbeatDto)`
- `RequestLoginApproval(LoginApprovalRequestDto)`
- `RequestTimeExtension(TimeExtensionRequestDto)`
- `NotifyShutdownInitiated(string windowsUserName, string reason)`

### Server -> Agent (`pc:{pcId}` grubu)
- `GrantSession(SessionGrantCommand)`
- `AddTime(SessionGrantCommand)`
- `DenySession(SessionDenyCommand)`
- `AdjustTime(AdjustTimeCommand)`
- `SetUnlimitedMode(UnlimitedModeCommand)`
- `RulesUpdated(List<ScheduleRuleDto>)`
- `ForceLock(string reason)`
- `ForceShutdown(string reason)`

### Server -> Admins (`admins` grubu)
- `PcStatusUpdated(PcStatusDto)`
- `PendingRequestCreated(AccessRequestDto)`
- `RequestResolved(AccessRequestDto)`
- `RuleViolationAlert(RuleViolationAlertDto)`
- `RulesUpdated(List<ScheduleRuleDto>)`
- `AuditLogCreated(AuditLogDto)`

## 4. APNs Push Bildirim Kategorileri
- `LOGIN_APPROVAL` — Oturum Açma Onayı Bekleniyor (`requestId`, `pcId`, `type: "LoginApproval"`).
- `TIME_EXTENSION` — Süre Uzatma Talebi (`requestId`, `pcId`, `type: "TimeExtension"`).
- `RULE_VIOLATION` — Kural Dışı Giriş Engellendi (`pcId`, `type: "RuleViolation"`).
