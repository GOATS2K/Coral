import XCTest
@testable import Coral

/// Settings › Music folders: each folder's scan line, the same words as Coral.Web and Desktop.
final class FolderScanTests: XCTestCase {
    private let gb = Locale(identifier: "en_GB")
    private typealias D = MusicFoldersDesign

    private func line(_ f: MusicFolder) -> String? { FolderScanState(f).text(locale: gb) }

    func testQueuedScanWaits() {
        let f = D.folder("/music", pending: D.scan(.waiting))
        XCTAssertEqual(line(f), "Waiting to scan")
        XCTAssertEqual(FolderScanState(f).fraction, 0)
        XCTAssertTrue(FolderScanState.scanning(f))
    }

    func testHeldFolderWaits() {
        let f = D.folder("/music", held: true)
        XCTAssertEqual(line(f), "Waiting to scan")
        XCTAssertTrue(FolderScanState(f).busy)
        XCTAssertFalse(FolderScanState.scanning(f))
    }

    func testListingBeforeTheFirstFile() {
        XCTAssertEqual(line(D.folder("/music", pending: D.scan(.listing))), "Scanning")
    }

    func testListingCountsFilesFound() {
        let f = D.folder("/music", pending: D.scan(.listing, found: 12_400))
        XCTAssertEqual(line(f), "Scanning · 12,400 files found")
        XCTAssertEqual(FolderScanState(f).fraction, 0)
    }

    func testReadingShowsDoneOfTotal() {
        let f = D.folder("/music", scan: D.scan(.reading, done: 840, total: 1_350))
        XCTAssertEqual(line(f), "Scanning · 840 of 1,350")
        XCTAssertEqual(FolderScanState(f).fraction!, 840.0 / 1_350, accuracy: 0.0001)
    }

    /// A rescan that finds nothing new reads tracks with no total: "Scanning", as on Coral.Web (#447's QA).
    func testReadingWithNoTotalSaysScanning() {
        let f = D.folder("/music", scan: D.scan(.reading, done: 0, total: 0))
        XCTAssertEqual(line(f), "Scanning")
        XCTAssertEqual(FolderScanState(f).fraction, 0)
    }

    func testNoScanIsIdle() {
        let f = D.folder("/music")
        XCTAssertEqual(FolderScanState(f), .idle)
        XCTAssertNil(line(f))
        XCTAssertNil(FolderScanState(f).fraction)
        XCTAssertFalse(FolderScanState(f).busy)
    }

    func testCompletedOrFailedScanIsIdle() {
        var done = D.scan(.reading, done: 10, total: 10)
        done.completedAt = .now
        var failed = D.scan(.listing, found: 3)
        failed.isFailed = true
        XCTAssertEqual(FolderScanState(D.folder("/music", scan: done)), .idle)
        XCTAssertEqual(FolderScanState(D.folder("/music", pending: failed)), .idle)
    }

    /// A server from before the scan states sends no pendingScan, scanHeld, phase, filesFound or trigger, and its
    /// scan only once the files are counted. The list still decodes, and the counted scan reads as before.
    func testOlderServersAnswerDecodes() throws {
        let json = """
        [{"id":"a","path":"/music","trackCount":596,"lastScan":"2026-12-23T17:51:02Z","scan":null,"gpuOffer":null},
         {"id":"b","path":"/more","trackCount":0,"lastScan":"0001-01-01T00:00:00Z","gpuOffer":null,
          "scan":{"requestId":"r","libraryId":"b","libraryName":"more","expectedTracks":1350,"tracksAdded":800,
                  "tracksUpdated":40,"tracksDeleted":0,"tracksSkipped":0,"embeddingsCompleted":0,
                  "startedAt":"2026-12-23T17:51:02Z","completedAt":null,"isFailed":false}}]
        """
        let decoder = JSONDecoder()
        decoder.dateDecodingStrategy = .iso8601
        let folders = try decoder.decode([MusicFolder].self, from: Data(json.utf8))
        XCTAssertEqual(FolderScanState(folders[0]), .idle)
        XCTAssertEqual(line(folders[1]), "Scanning · 840 of 1,350")
    }

    // MARK: The scans of all folders (a library tab with no albums)

    private func line(_ scans: [Components.Schemas.ScanJobProgress], held: Bool = false) -> String? {
        FolderScanState(scans, held: held).text(locale: gb)
    }

    func testTheLineIsAboutTheFolderThatIsFurthest() {
        let waiting = D.scan(.waiting), listing = D.scan(.listing, found: 12_400), reading = D.scan(.reading, done: 3_240, total: 8_300)
        XCTAssertEqual(line([waiting]), "Waiting to scan")
        XCTAssertEqual(line([waiting, listing]), "Scanning · 12,400 files found")
        XCTAssertEqual(line([waiting, listing, reading]), "Scanning · 3,240 of 8,300")
    }

    func testAnalysingIsNoScan() {
        let analysing = D.scan(.analysing, done: 596, total: 596)
        XCTAssertEqual(FolderScanState([analysing], held: false), .idle)
        XCTAssertEqual(line([analysing, D.scan(.waiting)]), "Waiting to scan")
    }

    func testAHeldFolderCountsAsAScan() {
        XCTAssertEqual(line([], held: true), "Waiting to scan")
        XCTAssertFalse(FolderScanState([], held: false).busy)
    }
}
