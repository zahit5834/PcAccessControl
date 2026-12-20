import UIKit
import UserNotifications

final class AppDelegate: NSObject, UIApplicationDelegate, UNUserNotificationCenterDelegate {
    func application(
        _ application: UIApplication,
        didFinishLaunchingWithOptions launchOptions: [UIApplication.LaunchOptionsKey: Any]? = nil
    ) -> Bool {
        let center = UNUserNotificationCenter.current()
        center.delegate = self
        registerNotificationCategories(center)

        center.requestAuthorization(options: [.alert, .sound, .badge]) { granted, _ in
            guard granted else { return }
            DispatchQueue.main.async {
                application.registerForRemoteNotifications()
            }
        }
        return true
    }

    private func registerNotificationCategories(_ center: UNUserNotificationCenter) {
        let approveAction = UNNotificationAction(identifier: "APPROVE_ACTION", title: "Onayla", options: [.authenticationRequired])
        let denyAction = UNNotificationAction(identifier: "DENY_ACTION", title: "Reddet", options: [.destructive, .authenticationRequired])

        let loginCategory = UNNotificationCategory(
            identifier: "LOGIN_APPROVAL",
            actions: [approveAction, denyAction],
            intentIdentifiers: []
        )

        let extCategory = UNNotificationCategory(
            identifier: "TIME_EXTENSION",
            actions: [approveAction, denyAction],
            intentIdentifiers: []
        )

        let ruleCategory = UNNotificationCategory(
            identifier: "RULE_VIOLATION",
            actions: [],
            intentIdentifiers: []
        )

        center.setNotificationCategories([loginCategory, extCategory, ruleCategory])
    }

    func application(_ application: UIApplication, didRegisterForRemoteNotificationsWithDeviceToken deviceToken: Data) {
        let token = deviceToken.map { String(format: "%02.2hhx", $0) }.joined()
        Task {
            try? await ApiClient.shared.updateApnsToken(token)
        }
    }

    func userNotificationCenter(
        _ center: UNUserNotificationCenter,
        willPresent notification: UNNotification
    ) async -> UNNotificationPresentationOptions {
        [.banner, .sound, .badge]
    }

    func userNotificationCenter(
        _ center: UNUserNotificationCenter,
        didReceive response: UNNotificationResponse
    ) async {
        let userInfo = response.notification.request.content.userInfo
        guard let reqIdStr = userInfo["requestId"] as? String,
              let reqId = UUID(uuidString: reqIdStr) else {
            return
        }

        if response.actionIdentifier == "APPROVE_ACTION" {
            _ = try? await ApiClient.shared.approveRequest(id: reqId, approvedMinutes: nil, note: "Bildirimden onaylandı")
        } else if response.actionIdentifier == "DENY_ACTION" {
            _ = try? await ApiClient.shared.denyRequest(id: reqId, note: "Bildirimden reddedildi")
        }
    }
}
