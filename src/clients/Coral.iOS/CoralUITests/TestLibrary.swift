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

/// Reads the test server's library with a token (CORAL_TEST_DEBUG_TOKEN or CORAL_TEST_TOKEN), or by signing in with
/// CORAL_TEST_USER and CORAL_TEST_PASSWORD. Results are kept for the whole run: the library doesn't change.
enum TestLibrary {
    private static var cachedAlbum: LibraryAlbum?
    private static var cachedRadioTrack: String?
    private static var cachedToken: String?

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

    /// Whether the library has an artist with this name.
    static func hasArtist(_ artist: String, _ env: [String: String]) throws -> Bool {
        let albums = try get("/api/albums/all", env) as? [[String: Any]] ?? []
        return albums.contains { ($0["artists"] as? [[String: Any]] ?? []).contains { $0["name"] as? String == artist } }
    }

    /// Whether the library has an album with this name.
    static func hasAlbum(_ name: String, _ env: [String: String]) throws -> Bool {
        let albums = try get("/api/albums/all", env) as? [[String: Any]] ?? []
        return albums.contains { $0["name"] as? String == name }
    }

    /// Skips unless the library has every one of these albums (fixtures only some scratch libraries have).
    static func requireAlbums(_ names: [String], _ env: [String: String]) throws {
        for name in names where try !hasAlbum(name, env) { throw XCTSkip("Needs the album \(name), which this library doesn't have.") }
    }

    private static func token(_ server: URL, _ env: [String: String]) throws -> String {
        if let t = env["CORAL_TEST_DEBUG_TOKEN"] ?? env["CORAL_TEST_TOKEN"], !t.isEmpty { return t }
        if let cachedToken { return cachedToken }
        guard let password = env["CORAL_TEST_PASSWORD"] else { throw XCTSkip(needsServer) }
        let body: [String: Any] = ["username": env["CORAL_TEST_USER"] ?? "tester", "password": password,
                                   "device": ["name": "UI tests library", "type": "Native", "os": "iOS"]]
        var request = URLRequest(url: server.appending(path: "api/auth/login"))
        request.httpMethod = "POST"
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.httpBody = try JSONSerialization.data(withJSONObject: body)
        guard let token = (try send(request) as? [String: Any])?["accessToken"] as? String else { throw XCTSkip(needsServer) }
        cachedToken = token
        return token
    }

    private static func get(_ path: String, _ env: [String: String]) throws -> Any {
        guard let s = env["CORAL_TEST_SERVER"], let server = URL(string: s) else { throw XCTSkip(needsServer) }
        var request = URLRequest(url: server.appending(path: String(path.dropFirst())))
        request.setValue("Bearer \(try token(server, env))", forHTTPHeaderField: "Authorization")
        return try send(request)
    }

    private static func send(_ request: URLRequest) throws -> Any {
        var request = request
        request.timeoutInterval = 60
        let done = DispatchSemaphore(value: 0)
        var result: Result<Any, Error> = .failure(URLError(.unknown))
        URLSession.shared.dataTask(with: request) { data, response, error in
            defer { done.signal() }
            if let error { result = .failure(error); return }
            let status = (response as? HTTPURLResponse)?.statusCode ?? 0
            guard status == 200, let data else {
                result = .failure(NSError(domain: "TestLibrary", code: status,
                                          userInfo: [NSLocalizedDescriptionKey: "\(request.url?.path ?? "") answered \(status)"]))
                return
            }
            result = Result { try JSONSerialization.jsonObject(with: data) }
        }.resume()
        done.wait()
        return try result.get()
    }
}

extension CoralUITests {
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
