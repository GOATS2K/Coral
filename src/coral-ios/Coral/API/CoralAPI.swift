import Foundation
import Security
import UIKit

enum APIError: LocalizedError {
    case unreachable
    case unauthorized
    case server(String)
    case needsSetup

    var errorDescription: String? {
        switch self {
        case .unreachable: "Couldn’t reach the server. Check the address and that Coral is running."
        case .unauthorized: "Wrong username or password."
        case .server(let m): m
        case .needsSetup: "This server hasn’t been set up yet. Finish setup in Coral on the web first."
        }
    }
}

/// Talks to Coral's REST API with the JWT a native client gets from /api/auth/login.
final class CoralAPI: Sendable {
    let base: URL
    let token: String
    /// Called when the server rejects the token, so the app can return to sign in.
    let onUnauthorized: @Sendable () -> Void

    init(base: URL, token: String, onUnauthorized: @escaping @Sendable () -> Void) {
        self.base = base
        self.token = token
        self.onUnauthorized = onUnauthorized
    }

    static let decoder = JSONDecoder()

    static func normalize(_ server: String) -> URL? {
        var s = server.trimmingCharacters(in: .whitespacesAndNewlines)
        while s.hasSuffix("/") { s.removeLast() }
        if !s.contains("://") { s = "http://" + s }
        guard let url = URL(string: s), url.host != nil else { return nil }
        return url
    }

    /// Signs in as a native device: the server returns a bearer token instead of setting a cookie.
    static func login(server: URL, username: String, password: String, deviceId: UUID?) async throws -> LoginResponse {
        let status: AuthStatus
        do {
            status = try await send(URLRequest(url: server.appending(path: "api/auth/status")))
        } catch let e as APIError { throw e } catch { throw APIError.unreachable }
        if status.requiresSetup { throw APIError.needsSetup }

        var req = URLRequest(url: server.appending(path: "api/auth/login"))
        req.httpMethod = "POST"
        req.setValue("application/json", forHTTPHeaderField: "content-type")
        var body: [String: Any] = [
            "username": username, "password": password,
            "device": ["name": await MainActor.run { UIDevice.current.name }, "type": "Native", "os": "iOS"],
        ]
        if let deviceId { body["deviceId"] = deviceId.uuidString }
        req.httpBody = try JSONSerialization.data(withJSONObject: body)
        return try await send(req)
    }

    private static func send<T: Decodable>(_ req: URLRequest) async throws -> T {
        let data = try await sendRaw(req)
        do { return try decoder.decode(T.self, from: data) } catch {
            console("decode \(T.self) failed: \(error)")
            throw APIError.server("The server sent something this app doesn’t understand.")
        }
    }

    private static func sendRaw(_ req: URLRequest) async throws -> Data {
        var req = req
        req.timeoutInterval = 15
        let (data, resp): (Data, URLResponse)
        do { (data, resp) = try await URLSession.shared.data(for: req) } catch { throw APIError.unreachable }
        let code = (resp as? HTTPURLResponse)?.statusCode ?? 0
        if code == 401 { throw APIError.unauthorized }
        guard (200..<300).contains(code) else {
            let msg = (try? decoder.decode(ApiError.self, from: data))?.message
            throw APIError.server(msg ?? "The server answered with an error (\(code)).")
        }
        return data
    }

    func get<T: Decodable>(_ path: String, query: [String: String] = [:]) async throws -> T {
        let data = try await request(path, method: "GET", query: query)
        do { return try Self.decoder.decode(T.self, from: data) } catch {
            console("decode \(T.self) from \(path) failed: \(error)")
            throw APIError.server("The server sent something this app doesn’t understand.")
        }
    }

    /// Fire-and-forget POST, optionally with a JSON body; the response body is ignored.
    func post(_ path: String, json: (any Encodable)? = nil) async {
        let body = json.flatMap { try? JSONEncoder().encode($0) }
        _ = try? await request(path, method: "POST", body: body)
    }

    /// A body-less call whose outcome matters (favourites); true when the server accepted it.
    @discardableResult
    func call(_ path: String, method: String) async -> Bool {
        (try? await request(path, method: method)) != nil
    }

    private func request(_ path: String, method: String, query: [String: String] = [:], body: Data? = nil) async throws -> Data {
        var comps = URLComponents(url: base.appending(path: path), resolvingAgainstBaseURL: false)!
        if !query.isEmpty { comps.queryItems = query.map { URLQueryItem(name: $0.key, value: $0.value) } }
        var req = URLRequest(url: comps.url!)
        req.httpMethod = method
        req.setValue("Bearer \(token)", forHTTPHeaderField: "Authorization")
        if let body {
            req.httpBody = body
            req.setValue("application/json", forHTTPHeaderField: "Content-Type")
        }
        do {
            return try await Self.sendRaw(req)
        } catch APIError.unauthorized {
            AuthLog.add("401 on \(method) \(path): signing out")
            onUnauthorized()
            throw APIError.unauthorized
        }
    }

    /// Artwork paths come back relative (/api/artwork/...); the artwork endpoint needs no token.
    func url(_ relative: String?) -> URL? {
        guard let relative, !relative.isEmpty else { return nil }
        return URL(string: relative, relativeTo: base)?.absoluteURL
    }

    /// The server builds stream links from the host it was reached on. Re-root them on the configured
    /// server so they also work behind a reverse proxy that rewrites the scheme.
    func rebase(_ link: String) -> URL? {
        guard let u = URLComponents(string: link) else { return nil }
        var c = URLComponents(url: base, resolvingAgainstBaseURL: false)!
        c.path = (c.path == "/" ? "" : c.path) + u.path
        c.percentEncodedQuery = u.percentEncodedQuery
        return c.url
    }
}

func console(_ s: String) {
    #if DEBUG
    print("[Coral] \(s)")
    #endif
}

/// The bearer token lives in the keychain; everything else about the session is in UserDefaults.
enum Keychain {
    private static let service = "app.coral.ios"

    static func set(_ value: String?, for key: String) {
        let q: [String: Any] = [kSecClass as String: kSecClassGenericPassword, kSecAttrService as String: service, kSecAttrAccount as String: key]
        let del = SecItemDelete(q as CFDictionary)
        guard let value else { return AuthLog.add("keychain delete \(key): \(del)") }
        var add = q
        add[kSecValueData as String] = Data(value.utf8)
        add[kSecAttrAccessible as String] = kSecAttrAccessibleAfterFirstUnlock
        let status = SecItemAdd(add as CFDictionary, nil)
        AuthLog.add("keychain add \(key): \(status)")
    }

    static func get(_ key: String) -> String? {
        let q: [String: Any] = [kSecClass as String: kSecClassGenericPassword, kSecAttrService as String: service, kSecAttrAccount as String: key, kSecReturnData as String: true]
        var out: AnyObject?
        let status = SecItemCopyMatching(q as CFDictionary, &out)
        AuthLog.add("keychain get \(key): \(status)")
        guard status == errSecSuccess, let d = out as? Data else { return nil }
        return String(data: d, encoding: .utf8)
    }
}

/// A short log of sign-in events (keychain results, 401s, sign-outs), kept in UserDefaults so it can be read off
/// a device. Diagnostics for "the app forgets my session"; the last 40 entries.
enum AuthLog {
    static func add(_ s: String) {
        var log = UserDefaults.standard.stringArray(forKey: "authLog") ?? []
        log.append("\(Date().formatted(.iso8601)) \(s)")
        UserDefaults.standard.set(Array(log.suffix(40)), forKey: "authLog")
    }
}
