import Foundation

/// Whose data is on the phone (downloads, listening history), and what is still to be done with it: small settings
/// that outlive a session and a launch. A 401 leaves the data for the same account, so the next sign-in compares the
/// account with the last. `AppModel` asks it at sign-in and sign-out.
@MainActor
struct PhoneAccount {
    private static let idKey = "userId", rowsAndFilesKey = "deleteDownloads", filesKey = "deleteDownloadFiles"
    private static let clearKey = "clearHistory", missingKey = "historyMissing"
    private let defaults: UserDefaults
    init(defaults: UserDefaults) { self.defaults = defaults }

    /// The server's id of the account the data belongs to.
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

    /// What is left of deleting every download. A launch that finds it finishes the delete first.
    enum Deleting { case rowsAndFiles, files }
    /// `files`: the list is gone already, and the rows there now are new downloads.
    var deleting: Deleting? {
        defaults.bool(forKey: Self.rowsAndFilesKey) ? .rowsAndFiles : defaults.bool(forKey: Self.filesKey) ? .files : nil
    }
    func mark(deleting: Deleting?) {
        set(Self.filesKey, deleting == .files)
        set(Self.rowsAndFilesKey, deleting == .rowsAndFiles)
    }

    /// Set while the listening history is being cleared: a launch that finds it clears first.
    var clearingHistory: Bool { defaults.bool(forKey: Self.clearKey) }
    func mark(clearingHistory: Bool) { set(Self.clearKey, clearingHistory) }

    /// Set while the phone doesn't have the account's history from the server yet (`ListeningRestore`).
    var historyMissing: Bool { defaults.bool(forKey: Self.missingKey) }
    func mark(historyMissing: Bool) { set(Self.missingKey, historyMissing) }

    private func set(_ key: String, _ on: Bool) {
        if on { defaults.set(true, forKey: key) } else { defaults.removeObject(forKey: key) }
    }
}
