import SwiftUI

struct BiometricLockView: View {
    @EnvironmentObject private var vm: ControlViewModel

    var body: some View {
        VStack(spacing: 24) {
            Spacer()
            Image(systemName: "faceid")
                .font(.system(size: 64))
                .foregroundStyle(.blue)

            Text("PC Erişim Kontrolü")
                .font(.title2.bold())

            Text("Merhaba \(vm.currentAdminName), devam etmek için Face ID veya cihaz parolası ile doğrulayın.")
                .font(.subheadline)
                .foregroundStyle(.secondary)
                .multilineTextAlignment(.center)
                .padding(.horizontal, 32)

            Button {
                Task { await vm.unlockWithBiometrics() }
            } label: {
                Label("Face ID ile Giriş Yap", systemImage: "lock.open.fill")
                    .font(.headline)
                    .frame(maxWidth: .infinity)
                    .padding()
                    .background(Color.blue)
                    .foregroundStyle(.white)
                    .clipShape(RoundedRectangle(cornerRadius: 14))
            }
            .padding(.horizontal, 32)

            Spacer()
        }
        .task {
            await vm.unlockWithBiometrics()
        }
    }
}
