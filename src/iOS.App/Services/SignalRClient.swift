import Foundation

private struct NegotiateResponse: Decodable {
    let connectionToken: String?
    let connectionId: String?
}

private struct SignalRInvocationEnvelope: Decodable {
    let type: Int
    let target: String?
}

final class SignalRClient {
    private let recordSeparator = "\u{1e}"
    private var webSocketTask: URLSessionWebSocketTask?
    private var isRunning = false
    private var pingTimer: Timer?

    var onConnectionChanged: ((Bool) -> Void)?
    var onPcStatusUpdated: ((PcStatusDto) -> Void)?
    var onPendingRequestCreated: ((AccessRequestDto) -> Void)?
    var onRequestResolved: ((AccessRequestDto) -> Void)?
    var onRuleViolationAlert: ((RuleViolationAlertDto) -> Void)?
    var onRulesUpdated: (([ScheduleRuleDto]) -> Void)?
    var onAuditLogCreated: ((AuditLogDto) -> Void)?

    func connect() {
        guard !isRunning else { return }
        isRunning = true
        Task { await connectLoop() }
    }

    func disconnect() {
        isRunning = false
        pingTimer?.invalidate()
        pingTimer = nil
        webSocketTask?.cancel(with: .goingAway, reason: nil)
        webSocketTask = nil
        DispatchQueue.main.async {
            self.onConnectionChanged?(false)
        }
    }

    private func connectLoop() async {
        var backoffSeconds: UInt64 = 2
        while isRunning {
            do {
                try await startSocketSession()
                backoffSeconds = 2
                try await receiveLoop()
            } catch {
                DispatchQueue.main.async {
                    self.onConnectionChanged?(false)
                }
                if !isRunning { break }
                try? await Task.sleep(nanoseconds: backoffSeconds * 1_000_000_000)
                backoffSeconds = min(backoffSeconds * 2, 30)
            }
        }
    }

    private func startSocketSession() async throws {
        let keychain = KeychainService.shared
        guard let token = keychain.read("accessToken") else {
            throw ApiError.unauthorized
        }

        let baseUrl = (keychain.read("serverUrl") ?? AppConfig.defaultServerUrl)
            .trimmingCharacters(in: CharacterSet(charactersIn: "/ "))
        let apiKey = keychain.read("apiKey") ?? AppConfig.defaultApiKey

        // 1. SignalR Negotiate
        guard let negUrl = URL(string: "\(baseUrl)/hubs/control/negotiate?negotiateVersion=1") else {
            throw ApiError.invalidUrl
        }

        var negReq = URLRequest(url: negUrl)
        negReq.httpMethod = "POST"
        negReq.setValue(apiKey, forHTTPHeaderField: "X-Api-Key")
        negReq.setValue("Bearer \(token)", forHTTPHeaderField: "Authorization")

        let (negData, negResp) = try await URLSession.shared.data(for: negReq)
        if let http = negResp as? HTTPURLResponse, http.statusCode == 401 {
            try await ApiClient.shared.refreshSession()
            throw ApiError.unauthorized
        }

        let neg = try JSONDecoder().decode(NegotiateResponse.self, from: negData)
        let connId = neg.connectionToken ?? neg.connectionId ?? ""

        // 2. WebSocket Connect
        let wsBase = baseUrl
            .replacingOccurrences(of: "https://", with: "wss://")
            .replacingOccurrences(of: "http://", with: "ws://")

        var comps = URLComponents(string: "\(wsBase)/hubs/control")!
        comps.queryItems = [
            URLQueryItem(name: "id", value: connId),
            URLQueryItem(name: "access_token", value: token),
            URLQueryItem(name: "api_key", value: apiKey)
        ]

        var wsReq = URLRequest(url: comps.url!)
        wsReq.setValue(apiKey, forHTTPHeaderField: "X-Api-Key")
        wsReq.setValue("Bearer \(token)", forHTTPHeaderField: "Authorization")

        let task = URLSession.shared.webSocketTask(with: wsReq)
        self.webSocketTask = task
        task.resume()

        // 3. SignalR JSON Hub Protocol handshake
        let handshake = #"{"protocol":"json","version":1}"# + recordSeparator
        try await task.send(.string(handshake))

        DispatchQueue.main.async {
            self.onConnectionChanged?(true)
            self.startPingTimer()
        }
    }

    private func startPingTimer() {
        pingTimer?.invalidate()
        pingTimer = Timer.scheduledTimer(withTimeInterval: 15, repeats: true) { [weak self] _ in
            guard let self, let task = self.webSocketTask else { return }
            let ping = #"{"type":6}"# + self.recordSeparator
            task.send(.string(ping)) { _ in }
        }
    }

    private func receiveLoop() async throws {
        guard let task = webSocketTask else { return }
        while isRunning {
            let message = try await task.receive()
            switch message {
            case .string(let text):
                let frames = text.components(separatedBy: recordSeparator).filter { !$0.isEmpty }
                for frame in frames {
                    handleFrame(frame)
                }
            case .data(let data):
                if let text = String(data: data, encoding: .utf8) {
                    let frames = text.components(separatedBy: recordSeparator).filter { !$0.isEmpty }
                    for frame in frames {
                        handleFrame(frame)
                    }
                }
            @unknown default:
                break
            }
        }
    }

    private func handleFrame(_ frame: String) {
        guard let data = frame.data(using: .utf8),
              let header = try? JSONDecoder().decode(SignalRInvocationEnvelope.self, from: data),
              header.type == 1,
              let target = header.target else {
            return
        }

        switch target {
        case "PcStatusUpdated":
            if let dto: PcStatusDto = decodeFirstArg(from: data) {
                DispatchQueue.main.async { self.onPcStatusUpdated?(dto) }
            }
        case "PendingRequestCreated":
            if let dto: AccessRequestDto = decodeFirstArg(from: data) {
                DispatchQueue.main.async { self.onPendingRequestCreated?(dto) }
            }
        case "RequestResolved":
            if let dto: AccessRequestDto = decodeFirstArg(from: data) {
                DispatchQueue.main.async { self.onRequestResolved?(dto) }
            }
        case "RuleViolationAlert":
            if let dto: RuleViolationAlertDto = decodeFirstArg(from: data) {
                DispatchQueue.main.async { self.onRuleViolationAlert?(dto) }
            }
        case "RulesUpdated":
            if let dto: [ScheduleRuleDto] = decodeFirstArg(from: data) {
                DispatchQueue.main.async { self.onRulesUpdated?(dto) }
            }
        case "AuditLogCreated":
            if let dto: AuditLogDto = decodeFirstArg(from: data) {
                DispatchQueue.main.async { self.onAuditLogCreated?(dto) }
            }
        default:
            break
        }
    }

    private func decodeFirstArg<T: Decodable>(from frameData: Data) -> T? {
        guard let rawJson = try? JSONSerialization.jsonObject(with: frameData) as? [String: Any],
              let args = rawJson["arguments"] as? [Any],
              let first = args.first,
              let firstData = try? JSONSerialization.data(withJSONObject: first) else {
            return nil
        }
        return try? JsonCoding.decoder.decode(T.self, from: firstData)
    }
}
