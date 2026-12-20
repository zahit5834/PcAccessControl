# Ebeveyn / Kardeş Bilgisayar Kullanım ve Erişim Kontrol Sistemi (`PcAccessControl`)

Windows 11 işletim sistemli bilgisayarda iki farklı Windows kullanıcısının (`BrowserUser` ve `MainUser`) erişimini, günlük kullanım sürelerini, anlık onay akışını ve otomatik kapatma kurallarını iki yöneticili iOS uygulaması üzerinden gerçek zamanlı yöneten sistem.

## Klasör Yapısı

```text
PcAccessControl/
├── src/
│   ├── Shared.Contracts/    # Ortak DTO, enum, SignalR sabitleri, IPC ve HMAC imzalama
│   ├── Backend.Api/         # ASP.NET Core 8 Web API (0.0.0.0:5858), SignalR Hub, EF Core, APNs
│   ├── Windows.Service/     # LocalSystem Windows Servisi (oturum takibi, zamanlayıcı, shutdown, watchdog)
│   ├── Windows.TrayApp/     # WPF System Tray uygulaması (Toast bildirimleri, Süre Talep Et, Tam Ekran Kilit)
│   ├── Windows.Installer/   # Yönetici kurulum aracı (Servis, ACL, BrowserUser, Chrome-only izolasyon)
│   └── iOS.App/             # SwiftUI iOS uygulaması (Face ID, Keychain, ATS, SignalR, APNs)
├── scripts/                 # PowerShell kurulum, BrowserUser ve Chrome-only izolasyon scriptleri
├── tests/Backend.Tests/     # xUnit + SignalR entegrasyon testleri
├── docs/API.md              # REST & SignalR dokümantasyonu
└── docker-compose.yml       # PostgreSQL + Backend (5858:5858)
```

---

## 1. Sunucu Kurulumu (`http://156.233.71.74:5858`)

### Hızlı Kurulum (Otomatik Rastgele Anahtarlı `.env`)
1. Sunucuda `5858/tcp` portunu açın (`sudo ufw allow 5858/tcp`).
2. Aşağıdaki komutla `.env` dosyasını güçlü rastgele anahtarlarla oluşturup Docker Compose'u başlatın:
   ```bash
   bash scripts/setup-server.sh --up
   ```
   Script; `API_KEY`, `BOOTSTRAP_INVITE_CODE`, `DEFAULT_AGENT_SECRET` ve hazır Windows `Install.ps1` komutunu ekrana yazdırır. *(Mevcut `.env` dosyasını sıfırlayıp yeniden üretmek için `--force` ekleyin.)*

### Manuel Kurulum
1. `.env.example` dosyasını `.env` olarak kopyalayıp `API_KEY`, `JWT_SIGNING_KEY`, `DEFAULT_AGENT_SECRET` ve isterseniz `APNS_*` değerlerini doldurun.
2. Sunucuda `5858/tcp` portunu açın (`ufw allow 5858/tcp`).
3. Docker Compose ile başlatın:
   ```bash
   docker compose up -d --build
   ```
4. Sağlık kontrolü:
   ```bash
   curl http://156.233.71.74:5858/health
   ```

---

## 1.5. Web Yönetim Paneli (`http://156.233.71.74:5858/`)

iOS uygulaması hazır olana kadar (veya ek olarak) tüm kontroller doğrudan Backend üzerinden sunulan responsive **Web Admin Panel** ile yapılabilir — ek port veya container gerekmez:

- Tarayıcıdan `http://156.233.71.74:5858/` adresini açın.
- İlk açılışta `X-Api-Key`, Yönetici Adı (`Ben` / `Abim`) ve Davet Kodu (`EBV-2026-INIT` veya diğer yöneticinin ürettiği kod) ile eşleştirin.
- **iPhone Safari PWA:** Safari'de *Paylaş → Ana Ekrana Ekle* diyerek uygulama gibi kullanabilirsiniz.
- **HTTP Güvenlik Notu:** `crypto.subtle` yalnızca HTTPS'te çalıştığı için panel `wwwroot/js/hmac.js` içinde saf JavaScript HMAC-SHA256 imzalaması kullanır ve SignalR WebSocket üzerinden anlık güncellenir.
- **Özellikler:** Canlı durum ve geri sayım, **Ben Oynuyorum (Süresiz Mod)** toggle, bekleyen talepleri onaylama / süreyi düzenleyip onaylama / reddetme, hızlı `+15 / +30 / -15 dk`, Kilitle, Kapat, 7 günlük kurallar, aranabilir işlem geçmişi ve 2. yönetici davet kodu üretimi.

---

## 2. Windows 11 Client, Servis ve Chrome-Only İzolasyon Kurulumu

Yönetici (Administrator) PowerShell oturumunda:

```powershell
cd "C:\PC Kontrol\PcAccessControl\scripts"
.\Install.ps1 `
  -ServerUrl "http://156.233.71.74:5858" `
  -ApiKey "ENV_DOSYASINDAKI_API_KEY" `
  -PcId "ev-oyun-pc" `
  -AgentSecret "ENV_DOSYASINDAKI_DEFAULT_AGENT_SECRET" `
  -MainUser "MainUser" `
  -BrowserUser "BrowserUser"
```

İsteğe bağlı olarak `BrowserUser` için `explorer.exe` yerine doğrudan Chrome kabuğu atamak isterseniz `-KioskShell` parametresini ekleyin.

### Neler Yapılandırılır?
- `BrowserUser` yerel standart hesabı şifresiz oluşturulur.
- `AppLocker` (`AppIDSvc`) + `Registry RestrictRun` (`chrome.exe`) + `DisableCMD` + `DisableTaskMgr` ile `BrowserUser` yalnızca Google Chrome çalıştırabilir.
- `PcAccessControlService` `LocalSystem` yetkisiyle kurulur; standart kullanıcıların servisi durdurmasını engelleyen `sc sdset` ACL, otomatik `sc failure` recovery ve dakikada bir çalışan `PcAccessControlWatchdog` zamanlanmış görevi eklenir.
- `MainUser` oturum açtığında aktif bir *"Ben Oynuyorum (Süresiz Mod)"* yoksa ekran kilitlenir ve iki yöneticiye onay bildirimi gider.
- Süre bitimine 30 dk, 15 dk ve 5 dk kala Windows 11 Toast uyarısı; süre dolduğunda 60 saniyelik kayıt süresi sonrası `shutdown /s /f /t 0` çalıştırılır.

---

## 3. iOS Mobil Uygulaması (`src/iOS.App`)

1. Mac üzerinde Xcode 15+ ile açmak için:
   ```bash
   cd src/iOS.App
   xcodegen generate
   open PcAccessControl.xcodeproj
   ```
2. `Info.plist` içinde `156.233.71.74` için `NSExceptionDomains` -> `NSTemporaryExceptionAllowsInsecureHTTPLoads = YES` tanımlıdır.
3. İlk yönetici (ör. **Ben**) başlangıç davet kodu (`EBV-2026-INIT`) ile eşleşir; ardından **Ayarlar -> İkinci Yönetici İçin Davet Kodu Oluştur** ile üretilen QR/kod üzerinden ikinci yönetici (**Abim**) eşleşir.
4. Sonraki tüm açılışlarda **Face ID / Touch ID** + **Keychain** üzerindeki Refresh Token ile şifresiz giriş yapılır.
