import XCTest

/// What the tests play, read from the test server's library: the server differs per machine (kiruna's `coral`
/// service has real music, scripts/ci-server.sh has tones), so the tests take an album from the library instead of a
/// fixed title. CORAL_TEST_ALBUM and CORAL_TEST_ARTIST still win when set (CI sets the album).
///
/// Only tests that can play any album use this. A test that needs exact content (a missing file, an artist with every
/// release type, a track with no radio) has its own variables and never takes them from here.
struct LibraryAlbum {
    let name: String
    let artist: String
    let tracks: [LibraryTrack]
    /// The title of the track at `index`, if the album has one there.
    func track(_ index: Int) -> String? { tracks.indices.contains(index) ? tracks[index].title : nil }
}

struct LibraryTrack {
    let id: String
    let title: String
}

/// Reads the test server's library with a session token (sessionToken). Results are kept for the whole run: the library
/// doesn't change.
@MainActor
enum TestLibrary {
    private static var cachedAlbum: LibraryAlbum?
    private static var cachedRadioTrack: String?
    private static var cachedSession: (session: PasswordSession, made: Date)?

    static let needsServer = "Needs a server and a token: CORAL_TEST_SERVER and CORAL_TEST_DEBUG_TOKEN."

    /// The album the tests play: CORAL_TEST_ALBUM when set, else the first album with at least three tracks (some tests
    /// open the third track's menu) and one artist, preferring plain names, which type reliably.
    static func album(_ env: [String: String]) throws -> LibraryAlbum {
        if let cachedAlbum { return cachedAlbum }
        let albums = try get("/api/albums/all", env) as? [[String: Any]] ?? []
        func name(_ a: [String: Any]) -> String { a["name"] as? String ?? "" }
        func artists(_ a: [String: Any]) -> [String] { (a["artists"] as? [[String: Any]] ?? []).compactMap { $0["name"] as? String } }
        let candidates: [[String: Any]]
        if let wanted = env["CORAL_TEST_ALBUM"] {
            candidates = albums.filter { name($0) == wanted }
            guard !candidates.isEmpty else { throw XCTSkip("No album named \(wanted) in this library.") }
        } else {
            func plain(_ s: String) -> Bool { !s.isEmpty && s.allSatisfy { $0.isASCII && ($0.isLetter || $0.isNumber || $0 == " ") } }
            let single = albums.filter { artists($0).count == 1 && artists($0)[0] != "Various Artists" }
                .sorted { name($0).localizedStandardCompare(name($1)) == .orderedAscending }
            candidates = single.filter { plain(name($0)) && plain(artists($0)[0]) } + single.filter { !(plain(name($0)) && plain(artists($0)[0])) }
        }
        for summary in candidates.prefix(40) {
            guard let id = summary["id"] as? String,
                  let detail = try get("/api/albums/\(id)", env) as? [String: Any] else { continue }
            let tracks = (detail["tracks"] as? [[String: Any]] ?? [])
                .sorted { ($0["sortIndex"] as? Int ?? 0) < ($1["sortIndex"] as? Int ?? 0) }
                .compactMap { t -> LibraryTrack? in
                    guard let id = t["id"] as? String, let title = t["title"] as? String else { return nil }
                    return LibraryTrack(id: id, title: title)
                }
            // A named album is used as it is; a picked one needs three tracks.
            guard env["CORAL_TEST_ALBUM"] != nil || tracks.count >= 3 else { continue }
            let found = LibraryAlbum(name: name(summary), artist: artists(summary).first ?? "", tracks: tracks)
            print("TestLibrary: playing \(found.name) by \(found.artist), \(tracks.count) tracks")
            cachedAlbum = found
            return found
        }
        throw XCTSkip("No album with three tracks in this library.")
    }

    /// Every album's name.
    static func albumNames(_ env: [String: String]) throws -> [String] {
        (try get("/api/albums/all", env) as? [[String: Any]] ?? []).compactMap { $0["name"] as? String }
    }

    /// The titles of the tracks with `text` in their title, album or an artist's name: what Find in tracks finds.
    static func trackTitles(with text: String, _ env: [String: String]) throws -> [String] {
        (try get("/api/tracks", env) as? [[String: Any]] ?? []).filter { t in
            let album = (t["album"] as? [String: Any])?["name"] as? String ?? ""
            let artists = (t["artists"] as? [[String: Any]] ?? []).compactMap { $0["name"] as? String }
            return ([t["title"] as? String ?? "", album] + artists).contains { $0.localizedStandardContains(text) }
        }.compactMap { $0["title"] as? String }
    }

    /// A track with similar tracks on other albums: CORAL_TEST_RADIO_TRACK when set, else the first of the album's
    /// tracks whose radio has more than the seed.
    static func radioTrack(_ env: [String: String]) throws -> String {
        if let seed = env["CORAL_TEST_RADIO_TRACK"] { return seed }
        if let cachedRadioTrack { return cachedRadioTrack }
        for track in try album(env).tracks {
            if let radio = try? get("/api/tracks/\(track.id)/radio", env) as? [Any], radio.count > 1 {
                cachedRadioTrack = track.title
                return track.title
            }
        }
        throw XCTSkip("No track with a radio on this album. Set CORAL_TEST_RADIO_TRACK.")
    }

    /// Whether the library has an album with this name.
    static func hasAlbum(_ album: String, _ env: [String: String]) throws -> Bool {
        let albums = try get("/api/albums/all", env) as? [[String: Any]] ?? []
        return albums.contains { $0["name"] as? String == album }
    }

    /// Skips unless the library has these albums: exact content that only some test libraries have.
    static func requireAlbums(_ names: [String], _ env: [String: String]) throws {
        for name in names where try !hasAlbum(name, env) { throw XCTSkip("Needs the album \(name), which this library doesn't have.") }
    }

    /// Whether the library has an artist with this name.
    static func hasArtist(_ artist: String, _ env: [String: String]) throws -> Bool {
        let albums = try get("/api/albums/all", env) as? [[String: Any]] ?? []
        return albums.contains { ($0["artists"] as? [[String: Any]] ?? []).contains { $0["name"] as? String == artist } }
    }

    /// A track to start Tracks from, and its Camelot key: another track in its key and at its BPM is in the library.
    static func trackToMix(_ env: [String: String]) throws -> (title: String, key: String) {
        let tracks = (try get("/api/tracks", env) as? [[String: Any]] ?? []).compactMap { t -> (title: String, key: String, bpm: Double)? in
            guard let title = t["title"] as? String, let key = (t["key"] as? [String: Any])?["camelot"] as? String, let bpm = t["bpm"] as? Double,
                  title.count > 5, title.allSatisfy({ $0.isASCII && ($0.isLetter || $0 == " ") }) else { return nil }
            return (title, key, bpm)
        }
        guard let t = tracks.first(where: { a in tracks.contains { $0.title != a.title && $0.key == a.key && abs($0.bpm - a.bpm) < 1 } }) else {
            throw XCTSkip("No two tracks with the same key and BPM in this library.")
        }
        return (t.title, t.key)
    }

    /// A session token for the app (CoralUITestCase starts it signed in with it) and for these API calls. With
    /// CORAL_TEST_PASSWORD it is the access token of passwordSession. Without one, CORAL_TEST_DEBUG_TOKEN or
    /// CORAL_TEST_TOKEN (the password-less test server, scripts/test-server.sh). Nil with neither, or when the server
    /// can't be reached.
    static func sessionToken(_ env: [String: String]) -> String? {
        if env["CORAL_TEST_PASSWORD"] != nil { return passwordSession(env)?.access }
        return (env["CORAL_TEST_DEBUG_TOKEN"] ?? env["CORAL_TEST_TOKEN"]).flatMap { $0.isEmpty ? nil : $0 }
    }

    /// Another user of the test server, made through the API: the name and the password. Skips when the token's user may
    /// not add users.
    static func secondUser(_ env: [String: String]) throws -> (user: String, password: String) {
        let user = "second-\(Int.random(in: 1000...9999))", password = "second-password"
        guard let s = env["CORAL_TEST_SERVER"], let server = URL(string: s), let token = sessionToken(env) else { throw XCTSkip(needsServer) }
        var request = URLRequest(url: server.appending(path: "api/users"))
        request.httpMethod = "POST"
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.setValue("Bearer \(token)", forHTTPHeaderField: "Authorization")
        request.httpBody = try JSONSerialization.data(withJSONObject: ["username": user, "password": password, "role": "User"])
        // 201: made.
        guard (TestHTTP.send(request).response as? HTTPURLResponse)?.statusCode == 201 else { throw XCTSkip("Couldn't add a second user to this server.") }
        return (user, password)
    }

    /// The tests' session as CORAL_TEST_USER, made through the API: its access and refresh token. Nil without
    /// CORAL_TEST_SERVER and CORAL_TEST_PASSWORD.
    ///
    /// Every test uses this one session, so the server sees one device. A test ends by closing the app while it plays, and
    /// a second device that starts soon after shows "UI tests went offline" with Play here over the page. Xcode starts a
    /// new runner after a failed test, so the refresh token is kept in the runner's defaults: it gives the same device a
    /// new access token. That also renews it after 30 minutes (access tokens last an hour, a full run can last longer);
    /// the older one keeps working.
    static func passwordSession(_ env: [String: String]) -> PasswordSession? {
        if let cachedSession, Date().timeIntervalSince(cachedSession.made) < 30 * 60 { return cachedSession.session }
        guard let s = env["CORAL_TEST_SERVER"], let server = URL(string: s), let password = env["CORAL_TEST_PASSWORD"] else { return nil }
        let user = env["CORAL_TEST_USER"] ?? "tester"
        func post(_ path: String, _ body: [String: Any]) -> PasswordSession? {
            var request = URLRequest(url: server.appending(path: path))
            request.httpMethod = "POST"
            request.setValue("application/json", forHTTPHeaderField: "Content-Type")
            request.httpBody = try? JSONSerialization.data(withJSONObject: body)
            guard let res = try? send(request) as? [String: Any], let access = res["accessToken"] as? String,
                  let refresh = res["refreshToken"] as? String else { return nil }
            return PasswordSession(user: user, access: access, refresh: refresh)
        }
        let key = "refreshToken \(s) \(user)"
        // No saved session, or one the server doesn't know (a new test server on the same port): sign in.
        let session = UserDefaults.standard.string(forKey: key).flatMap { post("api/auth/refresh", ["refreshToken": $0]) }
            ?? post("api/auth/login", ["username": user, "password": password,
                                       "device": ["name": "UI tests", "type": "Native", "os": "iOS"]])
        guard let session else { return nil }
        UserDefaults.standard.set(session.refresh, forKey: key)
        cachedSession = (session, Date())
        return session
    }

    struct PasswordSession {
        let user: String
        let access: String
        let refresh: String
    }

    static func get(_ path: String, _ env: [String: String]) throws -> Any {
        guard let s = env["CORAL_TEST_SERVER"], let server = URL(string: s) else { throw XCTSkip(needsServer) }
        var request = URLRequest(url: server.appending(path: String(path.dropFirst())))
        guard let token = sessionToken(env) else { throw XCTSkip(needsServer) }
        request.setValue("Bearer \(token)", forHTTPHeaderField: "Authorization")
        return try send(request)
    }

    private static func send(_ request: URLRequest) throws -> Any {
        var request = request
        request.timeoutInterval = 60
        let reply = TestHTTP.send(request)
        if let error = reply.error { throw error }
        let status = (reply.response as? HTTPURLResponse)?.statusCode ?? 0
        guard status == 200, let data = reply.data else {
            throw NSError(domain: "TestLibrary", code: status,
                          userInfo: [NSLocalizedDescriptionKey: "\(request.url?.path ?? "") answered \(status)"])
        }
        return try JSONSerialization.jsonObject(with: data)
    }
}

/// A request that blocks until its answer. A semaphore, not an XCTest expectation: some callers run inside
/// XCTWaiter's predicate.
enum TestHTTP {
    struct Reply: Sendable {
        var data: Data?
        var response: URLResponse?
        var error: (any Error)?
    }

    static func send(_ request: URLRequest) -> Reply {
        let box = ReplyBox()
        let done = DispatchSemaphore(value: 0)
        URLSession.shared.dataTask(with: request) { data, response, error in
            box.reply = Reply(data: data, response: response, error: error)
            done.signal()
        }.resume()
        done.wait()
        return box.reply
    }

    // @unchecked Sendable: written once by the data task's handler before `signal()`, read only after `wait()`, and
    // the semaphore orders the two.
    private final class ReplyBox: @unchecked Sendable {
        var reply = Reply(error: URLError(.unknown))
    }
}

extension CoralUITestCase {
    /// The album to play (see TestLibrary.album). Skips when there is no server to read it from.
    /// Not named test…: XCTest would run it as a test.
    func albumToPlay() throws -> String {
        if let name = env["CORAL_TEST_ALBUM"] { return name }
        return try TestLibrary.album(env).name
    }

    /// The album's artist: CORAL_TEST_ARTIST when set, else the library's artist for the album.
    func albumArtist() throws -> String {
        if let artist = env["CORAL_TEST_ARTIST"] { return artist }
        return try TestLibrary.album(env).artist
    }
}
