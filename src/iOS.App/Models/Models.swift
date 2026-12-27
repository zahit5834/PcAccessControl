import Foundation

enum SessionState: Int, Codable {
    case offline = 0
    case idle = 1
    case browserOnly = 2
    case pendingApproval = 3
    case activeApproved = 4
    case unlimitedMode = 5
    case shuttingDown = 6
    case locked = 7
    case denied = 8

    var displayTitle: String {
        switch self {
        case .offline: return "Çevrimdışı"
        case .idle: return "Boşta / Giriş Yok"
        case .browserOnly: return "Tarayıcı Modu (Chrome)"
        case .pendingApproval: return "Oturum Onayı Bekleniyor"
        case .activeApproved: return "Oturum Aktif"
        case .unlimitedMode: return "Ben Oynuyorum (Süresiz)"
        case .shuttingDown: return "Kapanıyor (60 sn)"
        case .locked: return "Kilitli"
        case .denied: return "Erişim Reddedildi"
        }
    }
}

enum AccessRequestType: Int, Codable {
    case loginApproval = 0
    case timeExtension = 1

    var displayTitle: String {
        switch self {
        case .loginApproval: return "Oturum Açma Onayı"
        case .timeExtension: return "Ek Süre Talebi"
        }
    }
}

enum AccessRequestStatus: Int, Codable {
    case pending = 0
    case approved = 1
    case approvedModified = 2
    case denied = 3
    case expired = 4
    case autoBlockedByRule = 5

    var displayTitle: String {
        switch self {
        case .pending: return "Bekliyor"
        case .approved: return "Onaylandı"
        case .approvedModified: return "Düzenlenip Onaylandı"
        case .denied: return "Reddedildi"
        case .expired: return "Süresi Doldu"
        case .autoBlockedByRule: return "Kural Gereği Engellendi"
        }
    }
}

enum ActorType: Int, Codable {
    case admin = 0
    case agent = 1
    case system = 2
}

struct PairAdminRequest: Codable {
    let inviteCode: String
    let displayName: String
    let deviceIdentifier: String
    let apnsDeviceToken: String?
}

struct PairAdminResponse: Codable {
    let adminId: UUID
    let displayName: String
    let accessToken: String
    let refreshToken: String
    let signingSecret: String
    let expiresAtUtc: Date
}

struct RefreshTokenRequest: Codable {
    let refreshToken: String
    let deviceIdentifier: String
}

struct RefreshTokenResponse: Codable {
    let adminId: UUID
    let displayName: String
    let accessToken: String
    let refreshToken: String
    let expiresAtUtc: Date
}

struct CreateInviteRequest: Codable {
    let label: String?
    let expiresInMinutes: Int
}

struct CreateInviteResponse: Codable {
    let code: String
    let expiresAtUtc: Date
}

struct UpdateApnsTokenRequest: Codable {
    let apnsDeviceToken: String
}

struct AdminSummaryDto: Codable, Identifiable {
    let id: UUID
    let displayName: String
    let deviceIdentifier: String
    let hasApnsToken: Bool
    let isActive: Bool
    let pairedAtUtc: Date
    let lastSeenAtUtc: Date?
}

struct PcStatusDto: Codable, Identifiable {
    var id: String { pcId }
    let pcId: String
    let machineName: String
    let isOnline: Bool
    let currentState: SessionState
    let activeWindowsUser: String?
    var remainingSeconds: Int
    var graceSecondsRemaining: Int?
    let unlimitedMode: Bool
    let unlimitedModeByAdminName: String?
    let unlimitedModeChangedAtUtc: Date?
    let lastHeartbeatAtUtc: Date?
    let todayUsedMinutes: Int
    let ruleAllowsNow: Bool
    let ruleStatusMessage: String?
}

struct SetUnlimitedModeRequest: Codable {
    let enabled: Bool
    let note: String?
}

struct AdjustTimeRequest: Codable {
    let deltaMinutes: Int
    let note: String?
}

struct SetRemainingTimeRequest: Codable {
    let minutes: Int
    let note: String?
}

struct ForceActionRequest: Codable {
    let reason: String?
}

struct ScheduleRuleDto: Codable, Identifiable {
    var id: Int { dayOfWeek }
    let dayOfWeek: Int
    var isAllowed: Bool
    var allowedStartTime: String
    var allowedEndTime: String
    var dailyLimitMinutes: Int
    var requireApprovalOnLogin: Bool

    var turkishDayName: String {
        switch dayOfWeek {
        case 0: return "Pazar"
        case 1: return "Pazartesi"
        case 2: return "Salı"
        case 3: return "Çarşamba"
        case 4: return "Perşembe"
        case 5: return "Cuma"
        case 6: return "Cumartesi"
        default: return "Gün \(dayOfWeek)"
        }
    }
}

struct UpdateScheduleRulesRequest: Codable {
    let rules: [ScheduleRuleDto]
}

struct AccessRequestDto: Codable, Identifiable {
    let id: UUID
    let pcId: String
    let type: AccessRequestType
    let status: AccessRequestStatus
    let windowsUserName: String
    let requestedMinutes: Int
    let approvedMinutes: Int?
    let userNote: String?
    let resolvedByAdminId: UUID?
    let resolvedByAdminName: String?
    let adminNote: String?
    let createdAtUtc: Date
    let resolvedAtUtc: Date?
}

struct ApproveRequestDto: Codable {
    let approvedMinutes: Int?
    let note: String?
}

struct DenyRequestDto: Codable {
    let note: String?
}

struct RuleViolationAlertDto: Codable {
    let pcId: String
    let windowsUserName: String
    let reason: String
    let occurredAtUtc: Date
}

struct AuditLogDto: Codable, Identifiable {
    let id: UUID
    let pcId: String
    let actorType: ActorType
    let actorName: String
    let action: String
    let details: String
    let timestampUtc: Date
}

enum JsonCoding {
    static let decoder: JSONDecoder = {
        let decoder = JSONDecoder()
        decoder.dateDecodingStrategy = .custom { decoder in
            let container = try decoder.singleValueContainer()
            let str = try container.decode(String.self)

            let f1 = ISO8601DateFormatter()
            f1.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
            if let d = f1.date(from: str) { return d }

            let f2 = ISO8601DateFormatter()
            f2.formatOptions = [.withInternetDateTime]
            if let d = f2.date(from: str) { return d }

            throw DecodingError.dataCorruptedError(in: container, debugDescription: "Invalid ISO8601 date: \(str)")
        }
        return decoder
    }()

    static let encoder: JSONEncoder = {
        let encoder = JSONEncoder()
        encoder.dateEncodingStrategy = .iso8601
        return encoder
    }()
}
