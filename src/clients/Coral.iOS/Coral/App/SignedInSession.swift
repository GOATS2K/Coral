import Foundation
import OpenAPIRuntime

/// One signed-in session: its id, and what its `CoralAPI` may do to the app. A request can answer long after its
/// session ended (a play reported with the old token, a token refresh), so every callback first checks that its
/// session is still the one signed in. `AppModel` holds the current one.
@MainActor
final class SignedInSession {
    nonisolated let id = UUID()
    private weak var app: AppModel?

    init(app: AppModel) { self.app = app }

    /// The session's client.
    func api(_ url: URL, token: String, refreshToken: String?, transport: any ClientTransport) -> CoralAPI {
        CoralAPI(base: url, token: token, refreshToken: refreshToken,
                 onTokens: { access, refresh in
                     self.ifCurrent { _ in Keychain.set(access, for: "token"); Keychain.set(refresh, for: "refreshToken") }
                 },
                 onUnauthorized: { operation in
                     self.ifCurrent {
                         AuthLog.add(Self.logLine(operation, current: true))
                         $0.sessionEnded()
                     } otherwise: {
                         AuthLog.add(Self.logLine(operation, current: false))
                     }
                 },
                 onReachable: { self.ifCurrent { $0.reachability.reachable() } },
                 onUnreachable: { self.ifCurrent { $0.reachability.requestFailed() } },
                 transport: transport)
    }

    /// The `AuthLog` line for a 401.
    nonisolated static func logLine(_ operation: String, current: Bool) -> String {
        "401 on \(operation): " + (current ? "signing out" : "old session, ignored")
    }

    /// Runs `work` on the main actor when this session is still the one signed in.
    nonisolated private func ifCurrent(_ work: @escaping @MainActor (AppModel) -> Void, otherwise: @escaping @MainActor () -> Void = {}) {
        Task { @MainActor in
            if let app, app.session?.id == id { work(app) } else { otherwise() }
        }
    }
}

/// Whose downloads are on the phone. A 401 leaves them there, so the next sign-in compares the account with the last.
enum DownloadsOwner {
    /// Whether the account that signs in is another one than the last. By the server's user id. An app updated from
    /// a version that saved none compares the username. With neither saved there is nothing to compare: false.
    static func isOther(savedId: String?, savedName: String?, id: String, name: String) -> Bool {
        if let savedId { return savedId.lowercased() != id.lowercased() }
        guard let savedName, !savedName.isEmpty else { return false }
        return savedName != name
    }
}
