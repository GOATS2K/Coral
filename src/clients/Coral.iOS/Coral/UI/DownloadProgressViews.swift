import SwiftUI

// The views that draw a download's progress. Only these read `Downloads.transfer` (bytes and speed, a few times a
// second), so a running download redraws them and nothing else.

/// While something downloads, a glass pill at the top of the library pages with the progress ring
/// and the speed; it opens Settings › Downloads.
struct DownloadPill: View {
    @Environment(AppModel.self) private var app

    var body: some View {
        let d = app.downloads
        // The item and whether it's active change once per file; DownloadPillLabel redraws per tick.
        if let cur = d.queue.first, d.isActive(cur) {
            DownloadPillLabel(item: cur).transition(.opacity)
        }
    }
}

private struct DownloadPillLabel: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    @Environment(\.colorScheme) private var scheme
    let item: Downloads.Item

    var body: some View {
        let p = app.downloads.progress(item)
        let speed = app.downloads.transfer?.speed ?? 0
        Button { app.nav.settingsOpensDownloads = true; app.nav.accountOpen = true } label: {
            HStack(spacing: 5) {
                // Dark: track white .22, text #C9D0D8; light: ink .126 and the cover-tinted secondary.
                DownloadRing(fraction: p.fraction, track: scheme == .light ? StorageColor.ringTrack : DownloadInk.track, glyph: Theme.fg)
                if speed > 0 { Text(downloadSpeed(speed)).monospacedDigit() }
            }
            .font(.footnote.weight(.semibold)).foregroundStyle(scheme == .light ? accent.secondary : DownloadInk.dim)
            .padding(.leading, 4).padding(.trailing, 10).frame(minHeight: 28)
            .background(Capsule().fill(.ultraThinMaterial))
            .overlay(Capsule().strokeBorder(PagePill.glassEdge(scheme == .light), lineWidth: 1))
            .frame(height: 44).contentShape(Rectangle())
        }
        .buttonStyle(PressStyle())
        .accessibilityLabel("Downloading \(p.done) of \(p.total) tracks" + (speed > 0 ? ", \(downloadSpeed(speed))" : ""))
        .accessibilityHint("Open downloads")
    }
}

/// An item's cover in the Downloads page's lists.
struct DownloadArt: View {
    @Environment(AppModel.self) private var app
    let item: Downloads.Item

    var body: some View {
        Cover(url: app.api?.url(item.artwork?.small ?? item.artwork?.medium), radius: 8).frame(width: 48, height: 48)
    }
}

/// A row in the Downloads page's Downloading list. It gets plain values; its ring, its line of numbers and its bar
/// are DownloadingRing and DownloadingProgress, which read the bytes.
struct DownloadingRow: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    let item: Downloads.Item
    let last: Bool
    /// Its file is downloading now.
    let active: Bool
    let status: String
    /// It failed: Retry in place of Stop.
    let retry: Bool

    var body: some View {
        let i = item
        VStack(spacing: 0) {
            HStack(spacing: 12) {
                DownloadArt(item: i)
                VStack(alignment: .leading, spacing: 1) {
                    Text(i.title).font(.body).lineLimit(1)
                    Text(status).font(.subheadline).foregroundStyle(accent.secondary).lineLimit(1)
                }
                Spacer(minLength: 8)
                if retry {
                    Button("Retry") { app.downloads.retry(i) }.font(.body).foregroundStyle(accent.coral).padding(8)
                        .accessibilityLabel("Retry \(i.title)")
                } else {
                    Button { app.downloads.remove(i) } label: {
                        if active {
                            DownloadingRing(item: i)
                        } else {
                            Image(systemName: "xmark").font(.system(size: 20, weight: .regular))
                                .foregroundStyle(SettingsColor.value).frame(width: 44, height: 44)
                                .accessibilityLabel("Cancel \(i.title)")
                        }
                    }
                }
            }
            .padding(.top, active ? 12 : 0).padding(.trailing, active ? 12 : 6)
            .frame(minHeight: active ? nil : 64)
            if active { DownloadingProgress(item: i) }
        }
        .padding(.leading, 16)
        // The line starts at the text, as in the list below.
        .overlay(alignment: .bottom) { if !last { SettingsColor.line.frame(height: 0.5).padding(.leading, active ? -16 : 76) } }
    }
}

/// The downloading row's stop button: a 44pt glass circle, a 3pt ring 1.5pt in, and a 5.5pt stop square.
struct DownloadingRing: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    @Environment(\.colorScheme) private var scheme
    let item: Downloads.Item

    var body: some View {
        let p = app.downloads.progress(item)
        ZStack {
            Circle().fill(PagePill.glass(scheme == .light))
            Circle().strokeBorder(PagePill.glassEdge(scheme == .light), lineWidth: 1)
            Circle().stroke(StorageColor.ringTrack, lineWidth: 3).padding(3)
            Circle().trim(from: 0, to: p.fraction).stroke(accent.coral, style: StrokeStyle(lineWidth: 3, lineCap: .round))
                .rotationEffect(.degrees(-90)).padding(3)
            RoundedRectangle(cornerRadius: 1.1).fill(Theme.fg).frame(width: 5.5, height: 5.5)
        }
        .frame(width: 44, height: 44)
        .accessibilityElement()
        .accessibilityLabel("Downloading \(item.title), \(Int(p.fraction * 100)) percent. Stop")
    }
}

/// The downloading row's numbers and bar: "3 / 12 downloaded • 4.2 MB/s", the time left, and the progress bar.
struct DownloadingProgress: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    let item: Downloads.Item

    var body: some View {
        let p = app.downloads.progress(item)
        let speed = app.downloads.transfer?.speed ?? 0
        HStack {
            Text("\(p.done) / \(p.total) downloaded\(speed > 0 ? " • \(byteSize(Int64(speed)))/s" : "")")
            Spacer()
            if speed > 0, p.bytesTotal > p.bytesDone { Text(downloadTimeLeft(Double(p.bytesTotal - p.bytesDone) / speed)) }
        }
        .font(.footnote).monospacedDigit().foregroundStyle(accent.secondary)
        .padding(.trailing, 16).padding(.top, 10)
        ScanBar(fraction: p.fraction, height: 4).padding(.top, 6).padding(.bottom, 14).padding(.trailing, 16)
    }
}

#if DEBUG
/// Fake downloads for the previews and the shot cases: no files, no server.
enum DownloadProgressDesign {
    struct Case {
        let name: String
        /// How many of the item's 12 tracks are on the phone.
        let done: Int
        /// Bytes of the file downloading now (0: the server holds it while it transcodes).
        let bytes: Int64
        let speed: Double
    }

    static let cases = [
        Case(name: "downloading", done: 3, bytes: 4_200_000, speed: 4_200_000),
        Case(name: "waiting", done: 0, bytes: 0, speed: 0),
        Case(name: "last-track", done: 11, bytes: 9_000_000, speed: 6_800_000),
    ]

    static func track(_ n: Int) -> Track {
        Track(id: "design-track-\(n)", title: "Track \(n)", durationInSeconds: 240, trackNumber: Int32(n), discNumber: 1,
              sortIndex: Int32(n - 1), album: .init(id: "design-album", name: "A Little While Longer"),
              artists: [.init(id: "design-artist", name: "Lenzman", favorited: false, role: .main)], genres: [], favorited: false,
              format: .init(sampleRate: 44100, bitrate: 1000))
    }

    static func item(_ c: Case) -> Downloads.Item {
        Downloads.Item(scope: .album, scopeId: "design-album", title: "A Little While Longer", kind: "Album",
                       artistLine: "Lenzman", artwork: nil, quality: "original", jobId: "design-job",
                       // No links: the real runner fetches only entries with a link, so it leaves this state alone.
                       entries: (1...12).map { Downloads.Entry(track: track($0), container: "flac", size: 30_000_000, status: "Ready") },
                       added: .now)
    }

    /// An app whose downloads are in the case's state.
    @MainActor static func app(_ c: Case) -> AppModel {
        let app = AppModel()
        let i = item(c)
        app.downloads.design(items: [i], onDisk: Set(i.entries.prefix(c.done).map(\.track.id)),
                             downloading: i.entries[c.done].track.id, transfer: Transfer(bytes: c.bytes, speed: c.speed))
        return app
    }

    /// A queue of three, newest first as the app keeps them: one waiting, one the server couldn't fully prepare,
    /// and the one downloading (the oldest). Titles from the coral service's test library.
    @MainActor static func queueApp() -> AppModel {
        let app = AppModel()
        let downloading = item(cases[0])
        func other(_ id: String, _ title: String, _ artist: String, first: Int, failed: Int) -> Downloads.Item {
            var i = downloading
            i.scopeId = id; i.title = title; i.artistLine = artist
            i.entries = (1...10).map { n in
                Downloads.Entry(track: track(first + n), container: "flac", size: 30_000_000,
                                status: n <= failed ? "Failed" : "Ready")
            }
            return i
        }
        let items = [other("design-waiting", "Musique Concrete", "Calibre", first: 100, failed: 0),
                     other("design-failed", "Liquid Swords", "GZA", first: 200, failed: 2),
                     downloading]
        app.downloads.design(items: items, onDisk: Set(downloading.entries.prefix(3).map(\.track.id)),
                             downloading: downloading.entries[3].track.id, transfer: Transfer(bytes: 4_200_000, speed: 4_200_000))
        return app
    }

    /// Settings › Downloads: one album downloading, two on the phone, and the storage bar. Titles from the coral
    /// service's test library.
    @MainActor static func pageApp() -> AppModel {
        let app = AppModel()
        let downloading = item(cases[0])
        func done(_ id: String, _ title: String, _ artist: String, first: Int, count: Int) -> Downloads.Item {
            var i = downloading
            i.scopeId = id; i.title = title; i.artistLine = artist
            i.entries = (1...count).map { Downloads.Entry(track: track(first + $0), container: "flac", size: 30_000_000, status: "Ready") }
            return i
        }
        let items = [done("design-calibre", "Musique Concrete", "Calibre", first: 100, count: 14),
                     done("design-gza", "Liquid Swords", "GZA", first: 200, count: 12),
                     downloading]
        let onDisk = Set(items.dropLast().flatMap(\.entries).map(\.track.id) + downloading.entries.prefix(3).map(\.track.id))
        app.downloads.design(items: items, onDisk: onDisk, downloading: downloading.entries[3].track.id,
                             transfer: Transfer(bytes: 4_200_000, speed: 4_200_000))
        app.downloads.designVolume(free: 38_600_000_000, total: 128_000_000_000)
        return app
    }

    /// Settings › Downloads as the app draws it.
    struct PageBoard: View {
        var body: some View {
            NavigationStack { DownloadsPage() }.environment(DownloadProgressDesign.pageApp())
        }
    }

    /// The pill and the Downloading list built as the Downloads page builds them.
    struct QueueBoard: View {
        var body: some View {
            let app = DownloadProgressDesign.queueApp()
            let d = app.downloads
            VStack(alignment: .leading, spacing: 24) {
                HStack { Text("Albums").font(.largeTitle.bold()); Spacer(); DownloadPill() }
                SettingsSection("Downloading") {
                    SettingsCard {
                        ForEach(d.downloading) { i in
                            let c = d.counts(i), active = d.isActive(i)
                            DownloadingRow(item: i, last: i.id == d.downloading.last?.id, active: active,
                                           status: downloadStatus(app, i, c, active: active), retry: d.failed.contains(i.id) || c.failed > 0)
                        }
                    }
                }
                Spacer()
            }
            .padding(16)
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
            .background(Theme.ground.ignoresSafeArea())
            .environment(app)
        }
    }

    /// The pill as on a library page, and the Downloading list as in Settings › Downloads.
    struct Board: View {
        let c: Case
        var body: some View {
            let app = DownloadProgressDesign.app(c)
            let i = app.downloads.items[0]
            VStack(alignment: .leading, spacing: 24) {
                HStack { Text("Albums").font(.largeTitle.bold()); Spacer(); DownloadPill() }
                SettingsSection("Downloading") {
                    SettingsCard {
                        DownloadingRow(item: i, last: true, active: app.downloads.isActive(i),
                                       status: i.artistLine, retry: false)
                    }
                }
                Spacer()
            }
            .padding(16)
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
            .background(Theme.ground.ignoresSafeArea())
            .environment(app)
        }
    }
}

#Preview("Downloading") { DownloadProgressDesign.Board(c: DownloadProgressDesign.cases[0]).environment(Accent()) }
#Preview("Waiting for the server") { DownloadProgressDesign.Board(c: DownloadProgressDesign.cases[1]).environment(Accent()) }
#Preview("Last track") { DownloadProgressDesign.Board(c: DownloadProgressDesign.cases[2]).environment(Accent()) }
#Preview("Queue") { DownloadProgressDesign.QueueBoard().environment(Accent()) }
#Preview("Downloads page") { DownloadProgressDesign.PageBoard().environment(Accent()) }
#Preview("Downloading, light") { DownloadProgressDesign.Board(c: DownloadProgressDesign.cases[0]).environment(Accent()).preferredColorScheme(.light) }
#endif
