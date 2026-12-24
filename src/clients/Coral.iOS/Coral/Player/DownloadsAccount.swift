import Foundation

/// Whose downloads are on the phone, and whether they are being deleted: two small settings that outlive a session and
/// a launch. A 401 leaves the downloads for the same account, so the next sign-in compares the account with the last.
/// Part of `Downloads`.
@MainActor
struct DownloadsAccount {
    private static let idKey = "userId", markKey = "deleteDownloads"
    private let defaults: UserDefaults
    init(defaults: UserDefaults) { self.defaults = defaults }

    /// The server's id of the account the downloads belong to.
    var userId: String? { defaults.string(forKey: Self.idKey) }
    func save(_ id: String) { defaults.set(id, forKey: Self.idKey) }
    func forget() { defaults.removeObject(forKey: Self.idKey) }

    /// Whether the account that signs in is another one than the last. By the server's user id. An app updated from
    /// a version that saved none compares the username. With neither saved there is nothing to compare: false.
    func isOther(id: String, name: String, lastName: String?) -> Bool {
        if let userId { return userId.lowercased() != id.lowercased() }
        guard let lastName, !lastName.isEmpty else { return false }
        return lastName != name
    }

    /// Set while everything is being deleted: a launch that finds it finishes the delete first.
    var deleting: Bool { defaults.bool(forKey: Self.markKey) }
    func mark(deleting: Bool) {
        if deleting { defaults.set(true, forKey: Self.markKey) } else { defaults.removeObject(forKey: Self.markKey) }
    }
}
