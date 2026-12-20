import SwiftUI

struct AuditLogsView: View {
    @EnvironmentObject private var vm: ControlViewModel

    var body: some View {
        NavigationStack {
            List(vm.auditLogs) { log in
                VStack(alignment: .leading, spacing: 4) {
                    HStack {
                        Text(log.action)
                            .font(.subheadline.bold())
                        Spacer()
                        Text(log.timestampUtc, style: .time)
                            .font(.caption2)
                            .foregroundStyle(.secondary)
                    }
                    Text(log.details)
                        .font(.caption)
                        .foregroundStyle(.secondary)
                    Text("İşlemi Yapan: \(log.actorName)")
                        .font(.caption2)
                        .foregroundStyle(.blue)
                }
                .padding(.vertical, 4)
            }
            .navigationTitle("İşlem Geçmişi")
            .refreshable {
                await vm.refreshAll()
            }
        }
    }
}
