import CoreImage.CIFilterBuiltins
import SwiftUI

struct SettingsView: View {
    @EnvironmentObject private var vm: ControlViewModel
    @State private var generatedInvite: CreateInviteResponse?
    @State private var showInviteSheet = false

    var body: some View {
        let activeAdminCount = vm.admins.filter({ $0.isActive }).count
        let sectionTitle = vm.maxAdmins > 0
            ? "Yönetici Cihazları (\(activeAdminCount)/\(vm.maxAdmins))"
            : "Yönetici Cihazları (\(activeAdminCount))"

        NavigationStack {
            List {
                Section(sectionTitle) {
                    ForEach(vm.admins) { admin in
                        HStack {
                            VStack(alignment: .leading, spacing: 2) {
                                Text(admin.displayName)
                                    .font(.subheadline.bold())
                                Text(admin.hasApnsToken ? "Push Bildirimi Aktif" : "Push Token Bekleniyor")
                                    .font(.caption)
                                    .foregroundStyle(.secondary)
                            }
                            Spacer()
                            if admin.isActive {
                                Text("Aktif").font(.caption).foregroundStyle(.green)
                            }
                        }
                    }

                    if vm.maxAdmins <= 0 || activeAdminCount < vm.maxAdmins {
                        Button("Yeni Yönetici İçin Davet Kodu Oluştur") {
                            Task {
                                generatedInvite = await vm.createInvite()
                                if generatedInvite != nil {
                                    showInviteSheet = true
                                }
                            }
                        }
                    }
                }

                Section("Sunucu Bilgileri") {
                    LabeledContent("Backend", value: ApiClient.shared.baseUrl)
                    LabeledContent("Aktif Admin", value: vm.currentAdminName)
                    LabeledContent("SignalR", value: vm.isSignalRConnected ? "Bağlı" : "Bağlı Değil")
                }

                Section {
                    Button("Bu Cihazın Eşleşmesini Kaldır", role: .destructive) {
                        vm.unpairThisDevice()
                    }
                }
            }
            .navigationTitle("Ayarlar")
            .sheet(isPresented: $showInviteSheet) {
                if let invite = generatedInvite {
                    InviteQrSheet(invite: invite)
                }
            }
        }
    }
}

private struct InviteQrSheet: View {
    let invite: CreateInviteResponse
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        NavigationStack {
            VStack(spacing: 20) {
                Text("Diğer yönetici iPhone uygulamasında bu QR kodu tarayabilir veya davet kodunu girebilir:")
                    .font(.subheadline)
                    .multilineTextAlignment(.center)
                    .padding(.horizontal)

                if let img = generateQrImage() {
                    Image(uiImage: img)
                        .interpolation(.none)
                        .resizable()
                        .scaledToFit()
                        .frame(width: 220, height: 220)
                        .padding()
                        .background(Color.white)
                        .clipShape(RoundedRectangle(cornerRadius: 16))
                }

                Text(invite.code)
                    .font(.title.monospaced().bold())
                    .textSelection(.enabled)

                Text("Geçerlilik: \(invite.expiresAtUtc.formatted(date: .omitted, time: .shortened))")
                    .font(.caption)
                    .foregroundStyle(.secondary)

                Spacer()
            }
            .padding()
            .navigationTitle("Yönetici Daveti")
            .toolbar {
                ToolbarItem(placement: .confirmationAction) {
                    Button("Kapat") { dismiss() }
                }
            }
        }
    }

    private func generateQrImage() -> UIImage? {
        let payload: [String: String] = [
            "serverUrl": ApiClient.shared.baseUrl,
            "apiKey": ApiClient.shared.apiKey,
            "inviteCode": invite.code
        ]
        guard let data = try? JSONSerialization.data(withJSONObject: payload),
              let filter = CIFilter(name: "CIQRCodeGenerator") else {
            return nil
        }
        filter.setValue(data, forKey: "inputMessage")
        filter.setValue("M", forKey: "inputCorrectionLevel")
        guard let output = filter.outputImage else { return nil }
        let scaled = output.transformed(by: CGAffineTransform(scaleX: 8, y: 8))
        let ctx = CIContext()
        guard let cg = ctx.createCGImage(scaled, from: scaled.extent) else { return nil }
        return UIImage(cgImage: cg)
    }
}
