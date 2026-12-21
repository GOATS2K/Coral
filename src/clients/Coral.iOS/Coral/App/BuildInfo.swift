import Foundation

typealias ServerVersion = Components.Schemas.ServerVersionDto

/// Settings › About: a build's version, its build number, its commit and the commit's date, as
/// "1.2.19 (805) · 4e4eeea · 16 Dec 2026". The app's comes from its Info.plist, where the "Coral build info" build
/// step writes them from VERSION and git (scripts/build-info.sh). A build without git has the version alone; the
/// server's has no build number.
struct BuildInfo: Equatable {
    let version: String
    var build: String? = nil
    var commit: String? = nil
    var date: Date? = nil

    static let main = BuildInfo(info: Bundle.main.infoDictionary ?? [:])

    /// From an Info.plist: `CoralVersion`, `CoralBuild`, `CoralCommit`, `CoralCommitDate` (ISO 8601). With no `CoralVersion`
    /// (a build that skipped the step), the bundle's short version.
    init(info: [String: Any]) {
        func value(_ key: String) -> String? { (info[key] as? String).flatMap { $0.isEmpty ? nil : $0 } }
        version = value("CoralVersion") ?? value("CFBundleShortVersionString") ?? "?"
        build = value("CoralBuild")
        commit = value("CoralCommit")
        date = value("CoralCommitDate").flatMap { try? Date($0, strategy: .iso8601) }
    }

    init(version: String, commit: String? = nil, date: Date? = nil) {
        self.version = version
        self.commit = commit
        self.date = date
    }

    init(_ server: ServerVersion) {
        self.init(version: server.version, commit: server.commit, date: server.date)
    }
}

/// The version with its build number, the short commit and the date; missing parts drop out.
func versionText(_ b: BuildInfo, timeZone: TimeZone = .current) -> String {
    [b.build.map { "\(b.version) (\($0))" } ?? b.version, b.commit.map { String($0.prefix(7)) }, b.date.map { versionDate($0, timeZone: timeZone) }]
        .compactMap { $0 }.filter { !$0.isEmpty }.joined(separator: " · ")
}

/// "16 Dec 2026": the day in the given time zone, an English short month on every locale (as web and desktop).
func versionDate(_ date: Date, timeZone: TimeZone = .current) -> String {
    let f = DateFormatter()
    f.locale = Locale(identifier: "en_US_POSIX")
    f.timeZone = timeZone
    f.dateFormat = "d MMM yyyy"
    return f.string(from: date)
}

/// The About Server row: the server's version, or why it can't be read. Unreachable: "Offline". A server older than
/// GET /api/Version answers 404: "Older version". Anything else: "Unknown".
func serverVersionText(_ result: Result<ServerVersion, APIError>, timeZone: TimeZone = .current) -> String {
    switch result {
    case .success(let v): versionText(BuildInfo(v), timeZone: timeZone)
    case .failure(let e) where e.isNetwork: "Offline"
    case .failure(.notFound): "Older version"
    case .failure: "Unknown"
    }
}
