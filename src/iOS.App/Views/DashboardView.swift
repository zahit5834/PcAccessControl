import SwiftUI

struct DashboardView: View {
    @EnvironmentObject private var vm: ControlViewModel
    @State private var editingRequest: AccessRequestDto?
    @State private var showSetTimeSheet = false
    @State private var showShutdownConfirm = false

    var body: some View {
        NavigationStack {
            ScrollView {
                VStack(spacing: 16) {
                    if let banner = vm.bannerMessage {
                        HStack {
                            Image(systemName: "bell.badge.fill").foregroundStyle(.blue)
                            Text(banner).font(.footnote)
                            Spacer()
                            Button { vm.bannerMessage = nil } label: {
                                Image(systemName: "xmark")
                            }
                        }
                        .padding(12)
                        .background(Color.blue.opacity(0.15))
                        .clipShape(RoundedRectangle(cornerRadius: 12))
                    }

                    if let err = vm.errorMessage {
                        Text(err)
                            .font(.footnote)
                            .foregroundStyle(.red)
                            .frame(maxWidth: .infinity, alignment: .leading)
                            .padding(12)
                            .background(Color.red.opacity(0.12))
                            .clipShape(RoundedRectangle(cornerRadius: 12))
                    }

                    statusCard
                    unlimitedModeCard
                    pendingRequestsSection
                    quickActionsSection
                }
                .padding()
            }
            .navigationTitle("PC Kontrol")
            .toolbar {
                ToolbarItem(placement: .topBarLeading) {
                    HStack(spacing: 6) {
                        Circle()
                            .fill(vm.isSignalRConnected ? Color.green : Color.orange)
                            .frame(width: 8, height: 8)
                        Text(vm.isSignalRConnected ? "Canlı" : "Bağlanıyor")
                            .font(.caption)
                            .foregroundStyle(.secondary)
                    }
                }
                ToolbarItem(placement: .topBarTrailing) {
                    Button {
                        Task { await vm.refreshAll() }
                    } label: {
                        Image(systemName: "arrow.clockwise")
                    }
                }
            }
            .refreshable {
                await vm.refreshAll()
            }
            .sheet(item: $editingRequest) { req in
                EditDurationApprovalSheet(request: req) { mins, note in
                    await vm.approveRequest(req, minutes: mins, note: note)
                }
            }
            .sheet(isPresented: $showSetTimeSheet) {
                ManualSetTimeSheet(initialMinutes: max(0, (vm.pcStatus?.remainingSeconds ?? 0) / 60)) { mins, note in
                    await vm.setRemainingTime(minutes: mins, note: note)
                }
            }
            .confirmationDialog("Bilgisayarı Kapat", isPresented: $showShutdownConfirm) {
                Button("15 Saniye İçinde Kapat", role: .destructive) {
                    Task { await vm.forceShutdown() }
                }
                Button("İptal", role: .cancel) {}
            } message: {
                Text("Bilgisayar 15 saniye içinde kapatılacaktır.")
            }
        }
    }

    private var statusCard: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                VStack(alignment: .leading, spacing: 4) {
                    Text(vm.pcStatus?.machineName ?? "EV-OYUN-PC")
                        .font(.headline)
                    Text(vm.pcStatus?.currentState.displayTitle ?? "Durum alınıyor...")
                        .font(.subheadline)
                        .foregroundStyle(.secondary)
                }
                Spacer()
                Text(vm.pcStatus?.isOnline == true ? "ÇEVRİMİÇİ" : "ÇEVRİMDIŞI")
                    .font(.caption.bold())
                    .padding(.horizontal, 10)
                    .padding(.vertical, 5)
                    .background(vm.pcStatus?.isOnline == true ? Color.green.opacity(0.2) : Color.gray.opacity(0.25))
                    .foregroundStyle(vm.pcStatus?.isOnline == true ? .green : .secondary)
                    .clipShape(Capsule())
            }

            Divider()

            HStack {
                VStack(alignment: .leading, spacing: 4) {
                    Text("Aktif Kullanıcı")
                        .font(.caption)
                        .foregroundStyle(.secondary)
                    Text(vm.pcStatus?.activeWindowsUser ?? "-")
                        .font(.subheadline.weight(.semibold))
                }
                Spacer()
                VStack(alignment: .trailing, spacing: 4) {
                    Text(vm.pcStatus?.unlimitedMode == true ? "Mod" : "Kalan Süre")
                        .font(.caption)
                        .foregroundStyle(.secondary)
                    Text(formattedRemainingTime)
                        .font(.title2.monospacedDigit().bold())
                        .foregroundStyle(vm.pcStatus?.unlimitedMode == true ? .green : .cyan)
                }
            }

            if let msg = vm.pcStatus?.ruleStatusMessage {
                Text(msg)
                    .font(.caption)
                    .foregroundStyle(.secondary)
            }
        }
        .padding()
        .background(Color(.secondarySystemBackground))
        .clipShape(RoundedRectangle(cornerRadius: 16))
    }

    private var unlimitedModeCard: some View {
        let isUnlimited = vm.pcStatus?.unlimitedMode ?? false
        return VStack(alignment: .leading, spacing: 8) {
            Toggle(isOn: Binding(
                get: { isUnlimited },
                set: { val in
                    Task { await vm.toggleUnlimitedMode(val) }
                }
            )) {
                VStack(alignment: .leading, spacing: 4) {
                    Text("Ben Oynuyorum (Süresiz Mod)")
                        .font(.headline)
                    Text("Açıkken kilit, mobil onay ve zaman sınırları devre dışı kalır.")
                        .font(.caption)
                        .foregroundStyle(.secondary)
                }
            }
            .tint(.green)

            if let byAdmin = vm.pcStatus?.unlimitedModeByAdminName, isUnlimited {
                Text("Aktif eden: \(byAdmin)")
                    .font(.caption2)
                    .foregroundStyle(.green)
            }
        }
        .padding()
        .background(isUnlimited ? Color.green.opacity(0.14) : Color(.secondarySystemBackground))
        .clipShape(RoundedRectangle(cornerRadius: 16))
    }

    private var pendingRequestsSection: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text("Bekleyen Talepler (\(vm.pendingRequests.count))")
                .font(.headline)

            if vm.pendingRequests.isEmpty {
                Text("Şu anda bekleyen onay veya süre talebi yok.")
                    .font(.subheadline)
                    .foregroundStyle(.secondary)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .padding()
                    .background(Color(.secondarySystemBackground))
                    .clipShape(RoundedRectangle(cornerRadius: 14))
            } else {
                ForEach(vm.pendingRequests) { req in
                    VStack(alignment: .leading, spacing: 10) {
                        HStack {
                            Text(req.type.displayTitle)
                                .font(.subheadline.bold())
                                .foregroundStyle(.orange)
                            Spacer()
                            Text("\(req.requestedMinutes) dk")
                                .font(.subheadline.bold())
                        }

                        Text("Kullanıcı: \(req.windowsUserName)")
                            .font(.subheadline)

                        if let note = req.userNote, !note.isEmpty {
                            Text("Not: \(note)")
                                .font(.caption)
                                .foregroundStyle(.secondary)
                        }

                        HStack(spacing: 8) {
                            Button {
                                Task { await vm.approveRequest(req) }
                            } label: {
                                Text("Onayla")
                                    .frame(maxWidth: .infinity)
                            }
                            .buttonStyle(.borderedProminent)
                            .tint(.green)

                            Button {
                                editingRequest = req
                            } label: {
                                Text("Düzenle")
                                    .frame(maxWidth: .infinity)
                            }
                            .buttonStyle(.bordered)

                            Button(role: .destructive) {
                                Task { await vm.denyRequest(req) }
                            } label: {
                                Text("Reddet")
                                    .frame(maxWidth: .infinity)
                            }
                            .buttonStyle(.borderedProminent)
                            .tint(.red)
                        }
                    }
                    .padding()
                    .background(Color(.secondarySystemBackground))
                    .clipShape(RoundedRectangle(cornerRadius: 14))
                }
            }
        }
    }

    private var quickActionsSection: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text("Hızlı Uzaktan Kontroller")
                .font(.headline)

            HStack(spacing: 10) {
                Button {
                    Task { await vm.adjustTime(deltaMinutes: 15) }
                } label: {
                    Label("+15 dk", systemImage: "plus.circle")
                        .frame(maxWidth: .infinity)
                }
                .buttonStyle(.bordered)

                Button {
                    Task { await vm.adjustTime(deltaMinutes: 30) }
                } label: {
                    Label("+30 dk", systemImage: "plus.circle.fill")
                        .frame(maxWidth: .infinity)
                }
                .buttonStyle(.bordered)
            }

            Button {
                showSetTimeSheet = true
            } label: {
                Label("Kalan Süreyi Elle Ayarla", systemImage: "clock.badge.checkmark")
                    .frame(maxWidth: .infinity)
            }
            .buttonStyle(.borderedProminent)
            .tint(.blue)

            HStack(spacing: 10) {
                Button {
                    Task { await vm.forceLock() }
                } label: {
                    Label("Kilitle", systemImage: "lock.fill")
                        .frame(maxWidth: .infinity)
                }
                .buttonStyle(.borderedProminent)
                .tint(.orange)

                Button(role: .destructive) {
                    showShutdownConfirm = true
                } label: {
                    Label("Kapat", systemImage: "power")
                        .frame(maxWidth: .infinity)
                }
                .buttonStyle(.borderedProminent)
                .tint(.red)
            }
        }
        .padding()
        .background(Color(.secondarySystemBackground))
        .clipShape(RoundedRectangle(cornerRadius: 16))
    }

    private var formattedRemainingTime: String {
        guard let st = vm.pcStatus else { return "--:--:--" }
        if st.unlimitedMode { return "SÜRESİZ" }
        if st.currentState == .shuttingDown { return "\(st.graceSecondsRemaining ?? 0) sn" }
        let sec = max(0, st.remainingSeconds)
        let h = sec / 3600
        let m = (sec % 3600) / 60
        let s = sec % 60
        return String(format: "%02d:%02d:%02d", h, m, s)
    }
}

private struct EditDurationApprovalSheet: View {
    let request: AccessRequestDto
    let onApprove: (Int, String?) async -> Void

    @Environment(\.dismiss) private var dismiss
    @State private var minutes: Int
    @State private var note = ""

    init(request: AccessRequestDto, onApprove: @escaping (Int, String?) async -> Void) {
        self.request = request
        self.onApprove = onApprove
        _minutes = State(initialValue: request.requestedMinutes)
    }

    var body: some View {
        NavigationStack {
            Form {
                Section("Talep Detayı") {
                    Text("Kullanıcı: \(request.windowsUserName)")
                    Text("Talep Edilen: \(request.requestedMinutes) dk")
                }

                Section("Onaylanacak Süre") {
                    Stepper("\(minutes) dakika", value: $minutes, in: 5...360, step: 5)
                    TextField("Yönetici Notu (isteğe bağlı)", text: $note)
                }
            }
            .navigationTitle("Süreyi Düzenle & Onayla")
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("İptal") { dismiss() }
                }
                ToolbarItem(placement: .confirmationAction) {
                    Button("Onayla") {
                        Task {
                            await onApprove(minutes, note.isEmpty ? nil : note)
                            dismiss()
                        }
                    }
                }
            }
        }
    }
}

private struct ManualSetTimeSheet: View {
    let onSave: (Int, String?) async -> Void

    @Environment(\.dismiss) private var dismiss
    @State private var minutesText: String
    @State private var note = ""

    init(initialMinutes: Int, onSave: @escaping (Int, String?) async -> Void) {
        self.onSave = onSave
        _minutesText = State(initialValue: String(initialMinutes))
    }

    var body: some View {
        NavigationStack {
            Form {
                Section("Yeni Kalan Süre") {
                    TextField("Dakika (0 - 720)", text: $minutesText)
                        .keyboardType(.numberPad)
                    TextField("Not (isteğe bağlı)", text: $note)
                }
            }
            .navigationTitle("Süreyi Elle Ayarla")
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("İptal") { dismiss() }
                }
                ToolbarItem(placement: .confirmationAction) {
                    Button("Kaydet") {
                        if let mins = Int(minutesText.trimmingCharacters(in: .whitespaces)), (0...720).contains(mins) {
                            Task {
                                await onSave(mins, note.isEmpty ? nil : note)
                                dismiss()
                            }
                        }
                    }
                }
            }
        }
    }
}
