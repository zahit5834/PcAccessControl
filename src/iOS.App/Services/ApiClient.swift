import CryptoKit
import Foundation
import UIKit

enum ApiError: LocalizedError {
    case invalidUrl
    case unauthorized
    case serverError(Int, String)

    var errorDescription: String? {
        switch self {
        case .invalidUrl: return "Geçersiz sunucu adresi."
        case .unauthorized: return "Oturum süresi doldu veya yetkisiz erişim."
        case .serverError(_, let message): return message
        }
    }
}

private struct ErrorEnvelope: Decodable {
    let error: String?
}

private actor RefreshCoordinator {
    private var inFlightTask: Task<Void, Error>?

    func run(_ operation: @escaping () async throws -> Void) async throws {
        if let existing = inFlightTask {
            try await existing.value
            return
        }
        let task = Task { try await operation() }
        inFlightTask = task
        defer { inFlightTask = nil }
        try await task.value
    }
}

final class ApiClient {
    static let shared = ApiClient()
    private let keychain = KeychainService.shared
    private let session: URLSession
    private let refreshCoordinator = RefreshCoordinator()

    private init() {
        let cfg = URLSessionConfiguration.default
        cfg.timeoutIntervalForRequest = 15
        cfg.timeoutIntervalForResource = 30
        self.session = URLSession(configuration: cfg)
    }

    var baseUrl: String {
        keychain.read("serverUrl") ?? AppConfig.defaultServerUrl
    }

    var apiKey: String {
        keychain.read("apiKey") ?? AppConfig.defaultApiKey
    }

    var deviceIdentifier: String {
        if let existing = keychain.read("deviceIdentifier"), !existing.isEmpty {
            return existing
        }
        let id = UIDevice.current.identifierForVendor?.uuidString ?? UUID().uuidString
        keychain.save(id, for: "deviceIdentifier")
        return id
    }

    func pair(serverUrl: String, apiKey: String, inviteCode: String, displayName: String) async throws -> PairAdminResponse {
        let trimmedBase = serverUrl.trimmingCharacters(in: CharacterSet(charactersIn: "/ "))
        keychain.save(trimmedBase, for: "serverUrl")
        keychain.save(apiKey.trimmingCharacters(in: .whitespacesAndNewlines), for: "apiKey")

        let payload = PairAdminRequest(
            inviteCode: inviteCode.trimmingCharacters(in: .whitespacesAndNewlines),
            displayName: displayName.trimmingCharacters(in: .whitespacesAndNewlines),
            deviceIdentifier: deviceIdentifier,
            apnsDeviceToken: keychain.read("apnsToken")
        )

        let resp: PairAdminResponse = try await send(
            method: "POST",
            pathAndQuery: "/api/auth/pair",
            body: payload,
            requiresBearer: false,
            signRequest: false
        )

        keychain.save(resp.accessToken, for: "accessToken")
        keychain.save(resp.refreshToken, for: "refreshToken")
        keychain.save(resp.signingSecret, for: "signingSecret")
        keychain.save(resp.adminId.uuidString, for: "adminId")
        keychain.save(resp.displayName, for: "adminDisplayName")
        return resp
    }

    func refreshSession() async throws {
        try await refreshCoordinator.run { [weak self] in
            guard let self else { return }
            guard let refreshToken = self.keychain.read("refreshToken") else {
                throw ApiError.unauthorized
            }

            let resp: RefreshTokenResponse = try await self.send(
                method: "POST",
                pathAndQuery: "/api/auth/refresh",
                body: RefreshTokenRequest(refreshToken: refreshToken, deviceIdentifier: self.deviceIdentifier),
                requiresBearer: false,
                signRequest: false,
                retryOnUnauthorized: false
            )

            self.keychain.save(resp.accessToken, for: "accessToken")
            self.keychain.save(resp.refreshToken, for: "refreshToken")
            self.keychain.save(resp.displayName, for: "adminDisplayName")
        }
    }

    func updateApnsToken(_ token: String) async throws {
        keychain.save(token, for: "apnsToken")
        guard keychain.read("accessToken") != nil else { return }
        let _: [String: Bool] = try await send(
            method: "POST",
            pathAndQuery: "/api/auth/apns-token",
            body: UpdateApnsTokenRequest(apnsDeviceToken: token)
        )
    }

    func fetchPcStatus(pcId: String = AppConfig.defaultPcId) async throws -> PcStatusDto {
        try await send(method: "GET", pathAndQuery: "/api/pc/\(pcId)/status")
    }

    func fetchPendingRequests(pcId: String = AppConfig.defaultPcId) async throws -> [AccessRequestDto] {
        try await send(method: "GET", pathAndQuery: "/api/requests/pending?pcId=\(pcId)")
    }

    func fetchRules(pcId: String = AppConfig.defaultPcId) async throws -> [ScheduleRuleDto] {
        try await send(method: "GET", pathAndQuery: "/api/pc/\(pcId)/rules")
    }

    func updateRules(pcId: String = AppConfig.defaultPcId, rules: [ScheduleRuleDto]) async throws -> [ScheduleRuleDto] {
        try await send(method: "PUT", pathAndQuery: "/api/pc/\(pcId)/rules", body: UpdateScheduleRulesRequest(rules: rules))
    }

    func setUnlimitedMode(pcId: String = AppConfig.defaultPcId, enabled: Bool, note: String? = nil) async throws -> PcStatusDto {
        try await send(method: "POST", pathAndQuery: "/api/pc/\(pcId)/unlimited-mode", body: SetUnlimitedModeRequest(enabled: enabled, note: note))
    }

    func adjustTime(pcId: String = AppConfig.defaultPcId, deltaMinutes: Int, note: String? = nil) async throws -> PcStatusDto {
        try await send(method: "POST", pathAndQuery: "/api/pc/\(pcId)/adjust-time", body: AdjustTimeRequest(deltaMinutes: deltaMinutes, note: note))
    }

    func setRemainingTime(pcId: String = AppConfig.defaultPcId, minutes: Int, note: String? = nil) async throws -> PcStatusDto {
        try await send(method: "POST", pathAndQuery: "/api/pc/\(pcId)/set-time", body: SetRemainingTimeRequest(minutes: minutes, note: note))
    }

    func forceLock(pcId: String = AppConfig.defaultPcId, reason: String? = nil) async throws {
        let _: [String: Bool] = try await send(method: "POST", pathAndQuery: "/api/pc/\(pcId)/lock", body: ForceActionRequest(reason: reason))
    }

    func forceShutdown(pcId: String = AppConfig.defaultPcId, reason: String? = nil) async throws {
        let _: [String: Bool] = try await send(method: "POST", pathAndQuery: "/api/pc/\(pcId)/shutdown", body: ForceActionRequest(reason: reason))
    }

    func approveRequest(id: UUID, approvedMinutes: Int?, note: String? = nil) async throws -> AccessRequestDto {
        try await send(method: "POST", pathAndQuery: "/api/requests/\(id.uuidString)/approve", body: ApproveRequestDto(approvedMinutes: approvedMinutes, note: note))
    }

    func denyRequest(id: UUID, note: String? = nil) async throws -> AccessRequestDto {
        try await send(method: "POST", pathAndQuery: "/api/requests/\(id.uuidString)/deny", body: DenyRequestDto(note: note))
    }

    func fetchAuditLogs(pcId: String = AppConfig.defaultPcId, limit: Int = 100) async throws -> [AuditLogDto] {
        try await send(method: "GET", pathAndQuery: "/api/audit-logs?pcId=\(pcId)&limit=\(limit)")
    }

    func fetchAdmins() async throws -> [AdminSummaryDto] {
        try await send(method: "GET", pathAndQuery: "/api/auth/admins")
    }

    func fetchAdminsWithLimit() async throws -> (admins: [AdminSummaryDto], maxAdmins: Int) {
        let (data, http) = try await performRequest(
            method: "GET",
            pathAndQuery: "/api/auth/admins",
            bodyData: nil,
            requiresBearer: true,
            signRequest: true,
            retryOnUnauthorized: true
        )
        let admins = try JsonCoding.decoder.decode([AdminSummaryDto].self, from: data)
        let maxAdmins = Int(http.value(forHTTPHeaderField: "X-Max-Admins") ?? "") ?? 5
        return (admins, maxAdmins)
    }

    func createInvite(label: String? = nil, expiresInMinutes: Int = 60) async throws -> CreateInviteResponse {
        try await send(method: "POST", pathAndQuery: "/api/auth/invite", body: CreateInviteRequest(label: label, expiresInMinutes: expiresInMinutes))
    }

    func revokeAdmin(id: UUID) async throws {
        try await sendVoid(method: "DELETE", pathAndQuery: "/api/auth/admins/\(id.uuidString)")
    }

    private func send<TResponse: Decodable>(
        method: String,
        pathAndQuery: String,
        requiresBearer: Bool = true,
        signRequest: Bool = true,
        retryOnUnauthorized: Bool = true
    ) async throws -> TResponse {
        let (data, _) = try await performRequest(
            method: method,
            pathAndQuery: pathAndQuery,
            bodyData: nil,
            requiresBearer: requiresBearer,
            signRequest: signRequest,
            retryOnUnauthorized: retryOnUnauthorized
        )
        return try JsonCoding.decoder.decode(TResponse.self, from: data)
    }

    private func send<TBody: Encodable, TResponse: Decodable>(
        method: String,
        pathAndQuery: String,
        body: TBody,
        requiresBearer: Bool = true,
        signRequest: Bool = true,
        retryOnUnauthorized: Bool = true
    ) async throws -> TResponse {
        let bodyData = try JsonCoding.encoder.encode(body)
        let (data, _) = try await performRequest(
            method: method,
            pathAndQuery: pathAndQuery,
            bodyData: bodyData,
            requiresBearer: requiresBearer,
            signRequest: signRequest,
            retryOnUnauthorized: retryOnUnauthorized
        )
        return try JsonCoding.decoder.decode(TResponse.self, from: data)
    }

    private func sendVoid(method: String, pathAndQuery: String) async throws {
        _ = try await performRequest(
            method: method,
            pathAndQuery: pathAndQuery,
            bodyData: nil,
            requiresBearer: true,
            signRequest: true,
            retryOnUnauthorized: true
        )
    }

    private func performRequest(
        method: String,
        pathAndQuery: String,
        bodyData: Data?,
        requiresBearer: Bool,
        signRequest: Bool,
        retryOnUnauthorized: Bool
    ) async throws -> (Data, HTTPURLResponse) {
        guard let url = URL(string: baseUrl + pathAndQuery) else {
            throw ApiError.invalidUrl
        }

        var req = URLRequest(url: url)
        req.httpMethod = method
        req.setValue(apiKey, forHTTPHeaderField: "X-Api-Key")
        req.setValue("application/json", forHTTPHeaderField: "Accept")

        if let bodyData {
            req.httpBody = bodyData
            req.setValue("application/json", forHTTPHeaderField: "Content-Type")
        }

        let usedAccessToken = requiresBearer ? keychain.read("accessToken") : nil
        if let usedAccessToken {
            req.setValue("Bearer \(usedAccessToken)", forHTTPHeaderField: "Authorization")
        }

        if signRequest, let secret = keychain.read("signingSecret") {
            let ts = Int64(Date().timeIntervalSince1970)
            let sig = computeHmacHex(secret: secret, method: method, pathAndQuery: pathAndQuery, timestamp: ts, bodyData: bodyData)
            req.setValue(String(ts), forHTTPHeaderField: "X-Timestamp")
            req.setValue(sig, forHTTPHeaderField: "X-Signature")
        }

        let (data, response) = try await session.data(for: req)
        guard let http = response as? HTTPURLResponse else {
            throw ApiError.serverError(0, "Geçersiz sunucu yanıtı.")
        }

        if http.statusCode == 401 && requiresBearer && retryOnUnauthorized {
            let currentToken = keychain.read("accessToken")
            if currentToken == nil || currentToken == usedAccessToken {
                try await refreshSession()
            }
            return try await performRequest(
                method: method,
                pathAndQuery: pathAndQuery,
                bodyData: bodyData,
                requiresBearer: requiresBearer,
                signRequest: signRequest,
                retryOnUnauthorized: false
            )
        }

        guard (200..<300).contains(http.statusCode) else {
            let errMsg = (try? JSONDecoder().decode(ErrorEnvelope.self, from: data))?.error
                ?? String(data: data, encoding: .utf8)
                ?? "HTTP \(http.statusCode)"
            throw ApiError.serverError(http.statusCode, errMsg)
        }

        return (data, http)
    }

    private func computeHmacHex(secret: String, method: String, pathAndQuery: String, timestamp: Int64, bodyData: Data?) -> String {
        let bodyDigest = SHA256.hash(data: bodyData ?? Data())
        let bodyHex = bodyDigest.map { String(format: "%02x", $0) }.joined()
        let canonical = "\(method.uppercased())\n\(pathAndQuery)\n\(timestamp)\n\(bodyHex)"
        let key = SymmetricKey(data: Data(secret.utf8))
        let mac = HMAC<SHA256>.authenticationCode(for: Data(canonical.utf8), using: key)
        return mac.map { String(format: "%02x", $0) }.joined()
    }
}
