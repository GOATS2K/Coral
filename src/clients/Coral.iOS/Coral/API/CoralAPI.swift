import Foundation
import HTTPTypes
import OpenAPIRuntime
import OpenAPIURLSession
import Security
import Synchronization
import UIKit

enum APIError: LocalizedError, Equatable {
    case unreachable
    case unauthorized
    case server(String)
    /// A 404: the thing asked for isn't there (track radio: nothing similar yet). Same text as `.server`.
    case notFound(String)
    /// A 403: the server refuses this request (local sign-in turned off, or this address isn't trusted).
    case forbidden(String)
    /// A 400 or 409: the server refuses what was sent, and would again.
    case refused(String)
    case needsSetup
    /// The server didn't answer within the request's time limit (`withTimeout`, or the session's own limits).
    case timedOut

    /// The request failed on the way (no answer, or no answer in time), not on the server.
    var isNetwork: Bool { self == .unreachable || self == .timedOut }

    var errorDescription: String? {
        switch self {
        case .unreachable: "Couldn’t reach the server. Check the address and that Coral is running."
        case .timedOut: "The server took too long to answer."
        case .unauthorized: "Username or password is incorrect"
        case .server(let m), .notFound(let m), .forbidden(let m), .refused(let m): m
        case .needsSetup: "This server isn’t set up yet. Finish setting it up in a browser."
        }
    }
}

/// Talks to Coral's REST API with the JWT a native client gets from /api/auth/login.
///
/// The endpoints and models are generated from the backend's OpenAPI spec (Coral/API/Generated, regenerated with
/// scripts/generate-client.sh). This file adds what the spec can't describe: the bearer token, signing out on 401,
/// turning failures into `APIError`, and the URLs the app builds itself.
final class CoralAPI: Sendable {
    let base: URL
    private let client: Client
    private let tokens: Tokens
    /// Called after every successful request: real traffic proves the server is reachable.
    private let onReachable: @Sendable () -> Void
    /// Called when a request fails on the way (no network, no answer, or none in time): counts toward offline.
    private let onUnreachable: @Sendable () -> Void

    /// `refreshToken` keeps a native session alive: when the 1-hour access token lapses, the next request's 401 is
    /// answered by one call to /api/auth/refresh and a retry. Only a failed refresh (the session was signed out)
    /// signs the app out. `onTokens` stores each new pair; `onUnauthorized` gets the name of the call that got the 401.
    /// A `transport` (tests give a fake) sends everything, the refresh too. Without one, requests use `Self.transport`
    /// and the refresh uses `signInTransport`.
    init(base: URL, token: String, refreshToken: String?, onTokens: @escaping @Sendable (String, String) -> Void,
         onUnauthorized: @escaping @Sendable (String) -> Void, onReachable: @escaping @Sendable () -> Void = {},
         onUnreachable: @escaping @Sendable () -> Void = {}, transport: (any ClientTransport)? = nil) {
        self.base = base
        self.onReachable = onReachable
        self.onUnreachable = onUnreachable
        let tokens = Tokens(access: token, refresh: refreshToken)
        self.tokens = tokens
        let refresher = Refresher(base: base, tokens: tokens, transport: transport ?? Self.signInTransport, onTokens: onTokens)
        client = Self.client(base, Session(tokens: tokens, refresher: refresher, onUnauthorized: onUnauthorized),
                             transport: transport ?? Self.transport)
    }

    /// A server address as typed: "saturn", "100.80.166.36:5031", "https://coral.example.com", "[::1]:5031".
    /// nil for anything else: spaces, other schemes, characters a host can't have, a bad
    /// port. URL(string:) would percent-encode "ht!tp:/bad server" into a URL that only fails as unreachable.
    static func normalize(_ server: String) -> URL? {
        var s = server.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !s.isEmpty, !s.contains(where: \.isWhitespace) else { return nil }
        if !s.contains("://") { s = "http://" + s }
        while s.hasSuffix("/"), !s.hasSuffix("://") { s.removeLast() }
        guard let url = URL(string: s, encodingInvalidCharacters: false),
              let scheme = url.scheme?.lowercased(), scheme == "http" || scheme == "https",
              let host = url.host(percentEncoded: false), validHost(host) else { return nil }
        if let p = url.port, !(1...65535).contains(p) { return nil }
        return url
    }

    /// A hostname (letters, digits and hyphens in dot-separated labels), an IPv4 address, or an IPv6 literal.
    private static func validHost(_ h: String) -> Bool {
        if h.contains(":") { return h.count >= 2 && h.allSatisfy { $0.isHexDigit || ":.%".contains($0) } }
        let labels = h.split(separator: ".", omittingEmptySubsequences: false)
        guard h.count <= 253 else { return false }
        return labels.allSatisfy { l in
            !l.isEmpty && l.count <= 63 && !l.hasPrefix("-") && !l.hasSuffix("-")
                && l.allSatisfy { ($0.isASCII && ($0.isLetter || $0.isNumber)) || $0 == "-" }
        }
    }

    /// Signs in as a native device: the server returns a bearer token instead of setting a cookie.
    static func login(server: URL, username: String, password: String, deviceId: String?) async throws -> LoginResponse {
        let client = client(server, Session(tokens: nil, refresher: nil, onUnauthorized: nil), transport: signInTransport)
        let status = try await run(client) { try await $0.getStatus().ok.body.json }
        if status.requiresSetup { throw APIError.needsSetup }
        let device = Components.Schemas.DeviceInfo(name: await MainActor.run { UIDevice.current.name }, _type: .native, os: .iOS)
        let body = Components.Schemas.LoginRequest(username: username, password: password, device: device, deviceId: deviceId)
        return try await run(client) { try await $0.login(body: .json(body)).ok.body.json }
    }

    /// Whether this server lets this device sign in without a password (it's on the local network or Tailscale and
    /// the server allows it). False when the server can't be reached.
    static func localSignInAvailable(server: URL) async -> Bool {
        let client = client(server, Session(tokens: nil, refresher: nil, onUnauthorized: nil))
        let status = try? await run(client) { try await $0.getStatus().ok.body.json }
        return status.map { !$0.requiresSetup && $0.localSignInAvailable } ?? false
    }

    /// Signs in as the server's owner without a password, like the web and desktop clients do on the local network.
    static func localLogin(server: URL, deviceId: String?) async throws -> LoginResponse {
        let client = client(server, Session(tokens: nil, refresher: nil, onUnauthorized: nil), transport: signInTransport)
        let device = Components.Schemas.DeviceInfo(name: await MainActor.run { UIDevice.current.name }, _type: .native, os: .iOS)
        let body = Components.Schemas.LocalLoginRequest(device: device, deviceId: deviceId)
        return try await run(client) { try await $0.localLogin(body: .json(body)).ok.body.json }
    }

    /// The offline check's limit: a dead or trickling link counts as down after this long (two probes, 2 s apart).
    static let probeTimeout: Double = 4
    /// A page's first load (album, playlist, Tracks): after this long the page keeps what's on the phone.
    static let firstLoadTimeout: Double = 4

    /// For the offline check: asks /api/status with this client's own session (a real API path, not the server
    /// root), for at most `probeTimeout`. nil when the server answered at all; the cause otherwise (`URLError`,
    /// or `APIError.timedOut`).
    func probe() async -> (any Error)? {
        let client = client
        do {
            _ = try await withTimeout(Self.probeTimeout) { try await client.getStatus() }
            return nil
        } catch {
            return (error as? ClientError)?.underlyingError ?? error
        }
    }

    /// Calls the generated client, e.g. `try await api.run { try await $0.allAlbums().ok.body.json }`.
    /// Every failure comes out as an `APIError`; a 401 has already signed the app out. With `timeout`, a call that
    /// hasn't finished by then is cancelled and throws `APIError.timedOut`. A failure on the way (no network, no
    /// answer in time) is reported to `onUnreachable`; a cancelled call (the page went away) is not.
    /// With `report: false` a network failure isn't passed to `onUnreachable`: the caller counts it once for a
    /// page that makes several calls together (Favourites).
    /// `nonisolated(nonsending)`: the call starts on the caller's actor, so `call` is never sent to another one. The
    /// generated client's own functions are plain `nonisolated async`, so the request and the decoding still run
    /// off the main thread (CoralAPITests).
    nonisolated(nonsending) func run<T>(report: Bool = true, _ call: (Client) async throws -> T) async throws -> T {
        do {
            let result = try await Self.run(client, call)
            onReachable()
            return result
        } catch let e as APIError {
            if report, e.isNetwork, !Task.isCancelled { onUnreachable() }
            throw e
        }
    }

    /// `run` with a time limit in seconds (a page's first load passes `firstLoadTimeout`).
    func run<T: Sendable>(timeout: Double, _ call: @escaping @Sendable (Client) async throws -> T) async throws -> T {
        let client = client
        do {
            let result = try await withTimeout(timeout) { try await Self.run(client, call) }
            onReachable()
            return result
        } catch let e as APIError {
            if e.isNetwork, !Task.isCancelled { onUnreachable() }
            throw e
        }
    }

    nonisolated(nonsending) fileprivate static func run<T>(_ client: Client, _ call: (Client) async throws -> T) async throws -> T {
        do { return try await call(client) } catch { throw appError(error) }
    }

    /// The generated client wraps everything in `ClientError`; the cause is its underlying error.
    private static func appError(_ error: any Error) -> APIError {
        let cause = (error as? ClientError)?.underlyingError ?? error
        switch cause {
        case let e as APIError: return e
        case let e as URLError: return e.code == .timedOut ? .timedOut : .unreachable
        default:
            Log.network.error("\((error as? ClientError)?.operationID ?? "request", privacy: .public) failed: \(String(describing: cause), privacy: .public)")
            return .server("Coral couldn’t read the server’s answer. Update the app and the server.")
        }
    }

    fileprivate static func client(_ base: URL, _ session: Session, transport: any ClientTransport = transport) -> Client {
        Client(serverURL: base, configuration: .init(dateTranscoder: ServerDates()), transport: transport, middlewares: [session])
    }

    /// 15 s without a byte fails a request; 60 s is the most any request may take. (The resource limit was the
    /// 7-day default, so a link that trickles bytes never failed and pages spun for good.) Pages don't wait this
    /// long: their first load has its own 4 s limit (`firstLoadTimeout`) and shows what's on the phone meanwhile.
    static let transport: URLSessionTransport = {
        let config = URLSessionConfiguration.default
        config.timeoutIntervalForRequest = 15
        config.timeoutIntervalForResource = 60
        return URLSessionTransport(configuration: .init(session: URLSession(configuration: config)))
    }()

    /// Signing in and refreshing the session: 60 s without a byte, no total. A server that has just started is busy
    /// scanning its library and can take 20 s or more to answer; failing then leaves the user on the sign-in screen,
    /// and a failed refresh signs them out. Sign-in is waited on with its own progress, and neither blocks a page.
    fileprivate static let signInTransport: URLSessionTransport = {
        let config = URLSessionConfiguration.default
        config.timeoutIntervalForRequest = 60
        return URLSessionTransport(configuration: .init(session: URLSession(configuration: config)))
    }()

    /// The WebSocket address of a hub: "playback" or "library". Native clients sign in with the access token in the query string.
    func hubURL(_ hub: String) -> URL? {
        guard var c = URLComponents(url: base, resolvingAgainstBaseURL: false) else { return nil }
        c.scheme = c.scheme == "https" ? "wss" : "ws"
        c.path = (c.path.hasSuffix("/") ? String(c.path.dropLast()) : c.path) + "/hubs/\(hub)"
        c.queryItems = [URLQueryItem(name: "access_token", value: tokens.access)]
        return c.url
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

/// Adds the bearer token, and turns any non-2xx answer into an `APIError` before the generated code sees it, so
/// callers only ever decode successful responses. With `onUnauthorized` set, a 401 signs the app out.
private struct Session: ClientMiddleware {
    let tokens: Tokens?
    let refresher: Refresher?
    let onUnauthorized: (@Sendable (String) -> Void)?

    /// Calls that never retry through a refresh: the refresh itself, and signing in or out.
    private static let noRefresh: Set<String> = ["Refresh", "Login", "Logout", "Register"]

    func intercept(
        _ request: HTTPRequest, body: HTTPBody?, baseURL: URL, operationID: String,
        next: @Sendable (HTTPRequest, HTTPBody?, URL) async throws -> (HTTPResponse, HTTPBody?)
    ) async throws -> (HTTPResponse, HTTPBody?) {
        var request = request
        let sent = tokens?.access
        if let sent { request.headerFields[.authorization] = "Bearer \(sent)" }
        var (response, responseBody) = try await next(request, body, baseURL)
        // The access token lapsed (or another request already replaced it): refresh once, then replay the request.
        if response.status.code == 401, let refresher, !Self.noRefresh.contains(operationID),
           body?.iterationBehavior != .single, let fresh = await refresher.refresh(after: sent) {
            request.headerFields[.authorization] = "Bearer \(fresh)"
            (response, responseBody) = try await next(request, body, baseURL)
        }
        if response.status.code == 401 {
            onUnauthorized?(operationID)
            throw APIError.unauthorized
        }
        guard response.status.kind == .successful else {
            let message = await Self.message(responseBody) ?? "The server answered with an error (\(response.status.code))."
            switch response.status.code {
            case 404: throw APIError.notFound(message)
            case 403: throw APIError.forbidden(message)
            case 400, 409: throw APIError.refused(message)
            default: throw APIError.server(message)
            }
        }
        return (response, responseBody)
    }

    /// Most endpoints answer errors with `ApiError` ({"error": ...}); a few (StreamController) still send {"message": ...}.
    private static func message(_ body: HTTPBody?) async -> String? {
        guard let body, let data = try? await Data(collecting: body, upTo: 64 * 1024) else { return nil }
        if let e = try? JSONDecoder().decode(Components.Schemas.ApiError.self, from: data) { return e.error }
        return (try? JSONDecoder().decode(LegacyError.self, from: data))?.message
    }

    private struct LegacyError: Decodable { let message: String }
}

/// The server writes `DateTime`s without an offset ("2025-12-07T04:04:20.840402"), which strict ISO 8601 rejects.
/// They are UTC, so read them as such; dates that carry an offset parse as they are.
private struct ServerDates: DateTranscoder {
    func encode(_ date: Date) throws -> String { date.formatted(.iso8601) }

    func decode(_ string: String) throws -> Date {
        let style = Date.ISO8601FormatStyle(includingFractionalSeconds: true)
        if let date = try? style.parse(string) { return date }
        return try style.parse(string + "Z")
    }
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
        Log.auth.info("\(s, privacy: .public)")
        DeviceLog.add(s, to: "authLog")
    }
}

/// Playback failures (UserDefaults "playLog"): the track, the URL without its signature, and mpv's or the
/// server's error, so a track that wouldn't play can be traced on the server afterwards.
enum PlayLog {
    static func add(_ s: String) {
        Log.player.info("\(s, privacy: .public)")
        DeviceLog.add(s, to: "playLog")
    }

    /// A link without its query string (the signature and expiry).
    static func strip(_ url: URL) -> String {
        url.isFileURL ? "file:" + url.lastPathComponent : (url.host() ?? "") + url.path()
    }

    /// Free text (mpv's messages) with the query string cut from every http(s) link in it.
    static func redact(_ text: String) -> String {
        text.replacing(/(https?:\/\/[^\s?]*)\?\S*/) { $0.output.1 + "?…" }
    }
}

/// A short rolling log kept on the device; read it with `xcrun devicectl device copy from … app.coral.ios.plist`.
enum DeviceLog {
    static func add(_ s: String, to key: String) {
        var log = UserDefaults.standard.stringArray(forKey: key) ?? []
        log.append("\(Date().formatted(.iso8601)) \(s)")
        UserDefaults.standard.set(Array(log.suffix(60)), forKey: key)
    }
}

/// The session's current pair. Read on every request, replaced by a refresh.
final class Tokens: Sendable {
    private struct Pair { var access: String; var refresh: String? }
    private let pair: Mutex<Pair>
    init(access: String, refresh: String?) { pair = Mutex(Pair(access: access, refresh: refresh)) }
    var access: String { pair.withLock { $0.access } }
    var refresh: String? { pair.withLock { $0.refresh } }
    func set(_ access: String, _ refresh: String) { pair.withLock { $0 = Pair(access: access, refresh: refresh) } }
}

/// One refresh at a time: requests that hit a 401 together share it.
actor Refresher {
    private let base: URL
    private let tokens: Tokens
    private let transport: any ClientTransport
    private let onTokens: @Sendable (String, String) -> Void
    private var running: Task<String?, Never>?

    init(base: URL, tokens: Tokens, transport: any ClientTransport, onTokens: @escaping @Sendable (String, String) -> Void) {
        self.base = base; self.tokens = tokens; self.transport = transport; self.onTokens = onTokens
    }

    /// A working access token, or nil when the session has ended. `sent` is the token the failed request carried:
    /// if it has already been replaced, the new one is returned without another refresh.
    func refresh(after sent: String?) async -> String? {
        if let sent, tokens.access != sent { return tokens.access }
        if let running { return await running.value }
        guard let refreshToken = tokens.refresh else { return nil }
        let task = Task<String?, Never> { [base, tokens, transport, onTokens] in
            let client = CoralAPI.client(base, Session(tokens: nil, refresher: nil, onUnauthorized: nil), transport: transport)
            guard let r = try? await CoralAPI.run(client, { try await $0.refresh(body: .json(.init(refreshToken: refreshToken))).ok.body.json })
            else {
                AuthLog.add("refresh failed")
                return nil
            }
            tokens.set(r.accessToken, r.refreshToken)
            onTokens(r.accessToken, r.refreshToken)
            AuthLog.add("refreshed")
            return r.accessToken
        }
        running = task
        let result = await task.value
        running = nil
        return result
    }
}

/// Runs `operation`, but for at most `seconds`: past that it is cancelled and `APIError.timedOut` is thrown.
/// The operation is cancelled too when the caller is (a page that went away).
func withTimeout<T: Sendable>(_ seconds: Double, _ operation: @escaping @Sendable () async throws -> T) async throws -> T {
    try await withThrowingTaskGroup(of: T.self) { group in
        group.addTask { try await operation() }
        group.addTask {
            try await Task.sleep(for: .seconds(seconds))
            throw APIError.timedOut
        }
        defer { group.cancelAll() }
        guard let first = try await group.next() else { throw APIError.timedOut }
        return first
    }
}

/// URLSession settings for the app's own transfers outside the API client: a request fails after `idle` seconds
/// without a byte, and after `total` seconds in all (nil: no total, for downloads of whole albums).
enum NetworkLimits {
    static func session(idle: Double = 15, total: Double? = 60, configure: (URLSessionConfiguration) -> Void = { _ in }) -> URLSession {
        let c = URLSessionConfiguration.default
        c.timeoutIntervalForRequest = idle
        if let total { c.timeoutIntervalForResource = total }
        configure(c)
        return URLSession(configuration: c)
    }
    /// The Live Activity's cover: small, so 15 s of silence or 60 s in all.
    static let shared = session()
    /// Prefetch (Load ahead): whole audio files, often Original quality, on the slow links it exists for. 15 s of
    /// silence fails it; no total, since a large lossless track can rightly take minutes.
    static let prefetch = session(idle: 15, total: nil)
    // Downloads use the background session (DownloadSession), so they go on while Coral is suspended.
}
