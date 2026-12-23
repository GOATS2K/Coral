import SwiftUI

// MARK: Previews

#if DEBUG

/// Music folders' rows with fake folders, one per scan state (FolderScanState).
enum MusicFoldersDesign {
    static let checked = Date(timeIntervalSinceNow: -2 * 3600)

    static func scan(_ phase: Components.Schemas.ScanPhase?, found: Int32 = 0, done: Int32 = 0, total: Int32 = 0) -> Components.Schemas.ScanJobProgress {
        .init(requestId: "r", libraryId: "l", libraryName: "Music", expectedTracks: total, tracksAdded: done, tracksUpdated: 0,
              tracksDeleted: 0, tracksSkipped: 0, embeddingsCompleted: 0, filesFound: found, trigger: .libraryAdded,
              phase: phase, startedAt: .now, isFailed: false)
    }

    static func folder(_ path: String, scan: Components.Schemas.ScanJobProgress? = nil, pending: Components.Schemas.ScanJobProgress? = nil,
                       held: Bool = false, lastScan: Date = checked) -> MusicFolder {
        .init(id: path, path: path, trackCount: 0, lastScan: lastScan, scan: scan, pendingScan: pending, scanHeld: held)
    }

    /// Every state, top to bottom: checked, waiting, held, listing before the first file, listing, reading.
    static let folders: [MusicFolder] = [
        folder("/music"),
        folder("/Volumes/Music/Vinyl rips", pending: scan(.waiting), lastScan: .distantPast),
        folder("/Volumes/Music/Live sets", held: true, lastScan: .distantPast),
        folder("/Volumes/Music/Soundtracks", pending: scan(.listing), lastScan: .distantPast),
        folder("/Volumes/Music/Library", pending: scan(.listing, found: 12_400), lastScan: .distantPast),
        folder("/Volumes/Music/Downloads", scan: scan(.reading, done: 840, total: 1_350)),
    ]

    /// The page's first card with the fake folders.
    struct Board: View {
        var body: some View {
            NavigationStack {
                SettingsPage {
                    SettingsCard {
                        ForEach(folders, id: \.id) { FolderRow(folder: $0) }
                    } footer: { "Folders on the server with your music. Coral adds new files from them." }
                }
                .navigationTitle("Music folders")
            }
            .environment(Accent())
        }
    }
}

#Preview("Scan states") { MusicFoldersDesign.Board().preferredColorScheme(.dark) }
#Preview("Scan states, light") { MusicFoldersDesign.Board().preferredColorScheme(.light) }
#endif
