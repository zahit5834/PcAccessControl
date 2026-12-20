import SwiftUI

struct PairingView: View {
    @EnvironmentObject private var vm: ControlViewModel

    @State private var serverUrl = AppConfig.defaultServerUrl
    @State private var apiKey = AppConfig.defaultApiKey
    @State private var inviteCode = "EBV-2026-INIT"
    @State private var displayName = "Ben"
    @State private var showScanner = false

    var body: some View {
        NavigationStack {
            Form {
                Section("Sunucu Bağlantısı") {
                    TextField("Sunucu Adresi", text: $serverUrl)
                        .keyboardType(.URL)
                        .textInputAutocapitalization(.never)
                        .autocorrectionDisabled()

                    SecureField("Cihaz API Key (X-Api-Key)", text: $apiKey)
                        .textInputAutocapitalization(.never)
                        .autocorrectionDisabled()
                }

                Section("Yönetici Eşleştirme") {
                    TextField("Yönetici Adı (Örn: Ben veya Abim)", text: $displayName)
                    HStack {
                        TextField("Davet Kodu", text: $inviteCode)
                            .textInputAutocapitalization(.characters)
                            .autocorrectionDisabled()
                        Button {
                            showScanner = true
                        } label: {
                            Image(systemName: "qrcode.viewfinder")
                        }
                    }
                }

                if let err = vm.errorMessage {
                    Section {
                        Text(err).foregroundStyle(.red)
                    }
                }

                Section {
                    Button {
                        Task {
                            await vm.pair(serverUrl: serverUrl, apiKey: apiKey, inviteCode: inviteCode, displayName: displayName)
                        }
                    } label: {
                        HStack {
                            Spacer()
                            if vm.isLoading {
                                ProgressView()
                            } else {
                                Text("Cihazı Eşleştir ve Face ID ile Bağlan")
                                    .fontWeight(.semibold)
                            }
                            Spacer()
                        }
                    }
                    .disabled(vm.isLoading || inviteCode.isEmpty || displayName.isEmpty)
                }
            }
            .navigationTitle("İlk Kurulum")
            .sheet(isPresented: $showScanner) {
                QrScannerView { payload in
                    parseQrPayload(payload)
                    showScanner = false
                }
            }
        }
    }

    private func parseQrPayload(_ raw: String) {
        if let data = raw.data(using: .utf8),
           let dict = try? JSONSerialization.jsonObject(with: data) as? [String: String] {
            if let s = dict["serverUrl"] { serverUrl = s }
            if let k = dict["apiKey"] { apiKey = k }
            if let c = dict["inviteCode"] { inviteCode = c }
        } else {
            inviteCode = raw
        }
    }
}
