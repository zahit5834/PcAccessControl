# PcAccessControl iOS Uygulaması (SwiftUI)

## Gereksinimler
- Xcode 15+ (iOS 16.0+)
- Opsiyonel: `xcodegen` (`brew install xcodegen`)

## Kurulum
```bash
cd src/iOS.App
xcodegen generate
open PcAccessControl.xcodeproj
```

Alternatif olarak Xcode içinde yeni bir SwiftUI iOS App projesi açıp `App/`, `Models/`, `Services/`, `ViewModels/`, `Views/`, `Info.plist` ve `PcAccessControl.entitlements` dosyalarını projeye ekleyebilirsiniz.

## Ağ / ATS Ayarı
`Info.plist` içinde `156.233.71.74` için `NSTemporaryExceptionAllowsInsecureHTTPLoads = true` yapılandırılmıştır (`http://156.233.71.74:5858` ve `ws://156.233.71.74:5858/hubs/control` bağlantıları için).
