import SwiftUI

@main
struct PcAccessControlApp: App {
    @UIApplicationDelegateAdaptor(AppDelegate.self) var appDelegate
    @StateObject private var vm = ControlViewModel()
    @Environment(\.scenePhase) private var scenePhase

    var body: some Scene {
        WindowGroup {
            Group {
                if !vm.isPaired {
                    PairingView()
                } else if !vm.isBiometricUnlocked {
                    BiometricLockView()
                } else {
                    MainTabView()
                }
            }
            .environmentObject(vm)
            .preferredColorScheme(.dark)
            .onChange(of: scenePhase) { newPhase in
                if newPhase == .background && vm.isPaired {
                    vm.isBiometricUnlocked = false
                }
            }
        }
    }
}
