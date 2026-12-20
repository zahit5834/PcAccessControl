import SwiftUI

struct MainTabView: View {
    @EnvironmentObject private var vm: ControlViewModel

    var body: some View {
        TabView {
            DashboardView()
                .tabItem {
                    Label("Kontrol", systemImage: "desktopcomputer")
                }
                .badge(vm.pendingRequests.count)

            ScheduleRulesView()
                .tabItem {
                    Label("Kurallar", systemImage: "calendar.badge.clock")
                }

            AuditLogsView()
                .tabItem {
                    Label("Geçmiş", systemImage: "list.bullet.rectangle")
                }

            SettingsView()
                .tabItem {
                    Label("Ayarlar", systemImage: "gearshape")
                }
        }
    }
}
