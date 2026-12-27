import Foundation
import SwiftUI

@MainActor
final class ControlViewModel: ObservableObject {
    @Published var isPaired: Bool = false
    @Published var isBiometricUnlocked: Bool = false
    @Published var isSignalRConnected: Bool = false
    @Published var isLoading: Bool = false

    @Published var pcStatus: PcStatusDto?
    @Published var pendingRequests: [AccessRequestDto] = []
    @Published var rules: [ScheduleRuleDto] = []
    @Published var auditLogs: [AuditLogDto] = []
    @Published var admins: [AdminSummaryDto] = []
    @Published var maxAdmins: Int = 5

    @Published var bannerMessage: String?
    @Published var errorMessage: String?

    private let api = ApiClient.shared
    private let signalR = SignalRClient()
    private var countdownTimer: Timer?

    init() {
        isPaired = KeychainService.shared.read("refreshToken") != nil
        setupSignalRCallbacks()
        startLocalCountdownTimer()
    }

    var currentAdminName: String {
        KeychainService.shared.read("adminDisplayName") ?? "Yönetici"
    }

    private func setupSignalRCallbacks() {
        signalR.onConnectionChanged = { [weak self] connected in
            self?.isSignalRConnected = connected
        }

        signalR.onPcStatusUpdated = { [weak self] status in
            self?.pcStatus = status
        }

        signalR.onPendingRequestCreated = { [weak self] req in
            guard let self else { return }
            if !self.pendingRequests.contains(where: { $0.id == req.id }) {
                self.pendingRequests.insert(req, at: 0)
            }
            self.bannerMessage = "\(req.windowsUserName): \(req.type.displayTitle)"
        }

        signalR.onRequestResolved = { [weak self] resolved in
            guard let self else { return }
            self.pendingRequests.removeAll { $0.id == resolved.id }
            if let resolver = resolved.resolvedByAdminName {
                self.bannerMessage = "\(resolver) talebi sonuçlandırdı: \(resolved.status.displayTitle)"
            }
        }

        signalR.onRuleViolationAlert = { [weak self] alert in
            self?.bannerMessage = "Kural İhlali (\(alert.windowsUserName)): \(alert.reason)"
        }

        signalR.onRulesUpdated = { [weak self] updated in
            self?.rules = updated
        }

        signalR.onAuditLogCreated = { [weak self] log in
            guard let self else { return }
            if !self.auditLogs.contains(where: { $0.id == log.id }) {
                self.auditLogs.insert(log, at: 0)
            }
        }
    }

    private func startLocalCountdownTimer() {
        countdownTimer?.invalidate()
        countdownTimer = Timer.scheduledTimer(withTimeInterval: 1, repeats: true) { [weak self] _ in
            Task { @MainActor in
                guard let self, var status = self.pcStatus, status.isOnline else { return }
                if status.currentState == .activeApproved && !status.unlimitedMode && status.remainingSeconds > 0 {
                    status.remainingSeconds -= 1
                    self.pcStatus = status
                } else if status.currentState == .shuttingDown, let grace = status.graceSecondsRemaining, grace > 0 {
                    status.graceSecondsRemaining = grace - 1
                    self.pcStatus = status
                }
            }
        }
    }

    func unlockWithBiometrics() async {
        let ok = await BiometricAuthService.shared.authenticate()
        if ok {
            isBiometricUnlocked = true
            await startSessionAndSync()
        }
    }

    func pair(serverUrl: String, apiKey: String, inviteCode: String, displayName: String) async {
        isLoading = true
        errorMessage = nil
        defer { isLoading = false }

        do {
            _ = try await api.pair(serverUrl: serverUrl, apiKey: apiKey, inviteCode: inviteCode, displayName: displayName)
            isPaired = true
            isBiometricUnlocked = true
            await startSessionAndSync()
        } catch {
            errorMessage = error.localizedDescription
        }
    }

    func startSessionAndSync() async {
        guard isPaired else { return }
        signalR.connect()
        await refreshAll()
    }

    func refreshAll() async {
        isLoading = true
        defer { isLoading = false }
        do {
            async let st = api.fetchPcStatus()
            async let reqs = api.fetchPendingRequests()
            async let rls = api.fetchRules()
            async let logs = api.fetchAuditLogs()
            async let admsResult = api.fetchAdminsWithLimit()

            pcStatus = try await st
            pendingRequests = try await reqs
            rules = try await rls
            auditLogs = try await logs
            (admins, maxAdmins) = try await admsResult
            errorMessage = nil
        } catch {
            errorMessage = error.localizedDescription
        }
    }

    func toggleUnlimitedMode(_ enabled: Bool) async {
        do {
            pcStatus = try await api.setUnlimitedMode(enabled: enabled)
            bannerMessage = enabled ? "Ben Oynuyorum (Süresiz Mod) açıldı." : "Normal kontrol kurallarına dönüldü."
        } catch {
            errorMessage = error.localizedDescription
        }
    }

    func adjustTime(deltaMinutes: Int) async {
        do {
            pcStatus = try await api.adjustTime(deltaMinutes: deltaMinutes)
            bannerMessage = deltaMinutes > 0 ? "+\(deltaMinutes) dk eklendi." : "\(deltaMinutes) dk düşüldü."
        } catch {
            errorMessage = error.localizedDescription
        }
    }

    func setRemainingTime(minutes: Int, note: String? = nil) async {
        do {
            pcStatus = try await api.setRemainingTime(minutes: minutes, note: note)
            bannerMessage = "Kalan süre \(minutes) dk olarak ayarlandı."
        } catch {
            errorMessage = error.localizedDescription
        }
    }

    func approveRequest(_ req: AccessRequestDto, minutes: Int? = nil, note: String? = nil) async {
        do {
            let resolved = try await api.approveRequest(id: req.id, approvedMinutes: minutes, note: note)
            pendingRequests.removeAll { $0.id == resolved.id }
            bannerMessage = "Talep onaylandı (\(resolved.approvedMinutes ?? resolved.RequestedMinutesFallback) dk)."
        } catch {
            errorMessage = error.localizedDescription
            await refreshAll()
        }
    }

    func denyRequest(_ req: AccessRequestDto, note: String? = nil) async {
        do {
            let resolved = try await api.denyRequest(id: req.id, note: note)
            pendingRequests.removeAll { $0.id == resolved.id }
            bannerMessage = "Talep reddedildi."
        } catch {
            errorMessage = error.localizedDescription
            await refreshAll()
        }
    }

    func saveRules(_ updated: [ScheduleRuleDto]) async {
        do {
            rules = try await api.updateRules(rules: updated)
            bannerMessage = "Haftalık kurallar kaydedildi."
        } catch {
            errorMessage = error.localizedDescription
        }
    }

    func forceLock() async {
        do {
            try await api.forceLock()
            bannerMessage = "Kilit komutu gönderildi."
        } catch {
            errorMessage = error.localizedDescription
        }
    }

    func forceShutdown() async {
        do {
            try await api.forceShutdown()
            bannerMessage = "Kapatma komutu gönderildi."
        } catch {
            errorMessage = error.localizedDescription
        }
    }

    func createInvite() async -> CreateInviteResponse? {
        do {
            return try await api.createInvite(label: "İkinci Yönetici", expiresInMinutes: 60)
        } catch {
            errorMessage = error.localizedDescription
            return nil
        }
    }

    func revokeAdmin(_ admin: AdminSummaryDto) async {
        do {
            try await api.revokeAdmin(id: admin.id)
            admins.removeAll { $0.id == admin.id }
        } catch {
            errorMessage = error.localizedDescription
        }
    }

    func unpairThisDevice() {
        signalR.disconnect()
        KeychainService.shared.clearAll()
        isPaired = false
        isBiometricUnlocked = false
        pcStatus = nil
        pendingRequests = []
        rules = []
        auditLogs = []
        admins = []
    }
}

private extension AccessRequestDto {
    var RequestedMinutesFallback: Int { requestedMinutes }
}
