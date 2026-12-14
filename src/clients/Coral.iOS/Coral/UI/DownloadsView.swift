import SwiftUI

/// What "New downloads" (R21RemoveAll's settings) is set to: ask each time, or always one quality.
enum DownloadQuality: String, CaseIterable {
    case ask = "Ask", original = "Original quality", aac320 = "AAC 320 kbps"
    var query: String? { switch self { case .ask: nil; case .original: "original"; case .aac320: "aac:320" } }
}

enum DownloadFormat {
    static let lossless: Set<String> = ["flac", "alac", "wav", "aiff", "ape", "wavpack", "pcm"]

    /// R21DownloadQuality's format line: "FLAC • 24-bit / 44.1kHz", "AAC • 44.1kHz", "FLAC • Mixed" when the tracks
    /// differ, "Mixed" across codecs; nil when any track's codec is unknown.
    static func line(_ tracks: [Track]) -> String? {
        let formats = tracks.map(\.format)
        guard !formats.isEmpty, formats.allSatisfy({ $0.codec != nil }) else { return nil }
        let codecs = Set(formats.compactMap { $0.codec?.lowercased() })
        guard codecs.count == 1, let codec = codecs.first else { return "Mixed" }
        let name = codec.uppercased()
        let rates = Set(formats.map(\.sampleRate))
        let rate = rates.count == 1 ? khz(Int(rates.first!)) : nil
        if lossless.contains(codec) {
            let depths = Set(formats.map(\.bitDepth))
            guard let rate, depths.count == 1, let depth = depths.first ?? nil else { return "\(name) • Mixed" }
            return "\(name) • \(depth)-bit / \(rate)"
        }
        guard let rate else { return "\(name) • Mixed" }
        // R62DownloadLossy: lossy files show their bitrate too.
        let rates2 = Set(formats.map(\.bitrate))
        if rates2.count == 1, let kbps = rates2.first, kbps > 0 { return "\(name) • \(kbps) kbps / \(rate)" }
        return "\(name) • \(rate)"
    }

    private static func khz(_ hz: Int) -> String {
        let k = Double(hz) / 1000
        return k.rounded() == k ? "\(Int(k))kHz" : String(format: "%.1fkHz", k)
    }

    static func hasLossless(_ tracks: [Track]) -> Bool { tracks.contains { lossless.contains($0.format.codec?.lowercased() ?? "") } }

    /// The size estimate from each track's bitrate and length.
    static func originalBytes(_ tracks: [Track]) -> Int64 {
        tracks.reduce(Int64(0)) { sum, t in sum + bytes(kbps: Int64(t.format.bitrate), t) }
    }

    private static func bytes(kbps: Int64, _ t: Track) -> Int64 { kbps * 125 * Int64(t.durationInSeconds) }

    /// AAC 320 for lossless tracks; lossy tracks download as they are (never lossy to lossy).
    static func aacBytes(_ tracks: [Track]) -> Int64 {
        tracks.reduce(Int64(0)) { sum, t in
            let lossless = lossless.contains(t.format.codec?.lowercased() ?? "")
            return sum + bytes(kbps: lossless ? 320 : Int64(t.format.bitrate), t)
        }
    }

    static var freeBytes: Int64? {
        let home = URL(fileURLWithPath: NSHomeDirectory())
        return (try? home.resourceValues(forKeys: [.volumeAvailableCapacityForImportantUsageKey]))?.volumeAvailableCapacityForImportantUsage
    }
}

/// R21DownloadQuality: the album's name, "8 tracks · 38.6 GB free", Original quality (format line, size) and
/// AAC 320 kbps ("About 92 MB"), then Download.
struct DownloadSheet: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    @Environment(\.dismiss) private var dismiss
    let title: String
    /// The tracks, for sizes; nil when the server works them out (an artist).
    let tracks: [Track]?
    let start: (String) -> Void
    @State private var choice = "original"

    init(album: Album, tracks: [Track]) {
        title = album.name; self.tracks = tracks
        start = { _ in }
        self.album = album
    }
    init(title: String, tracks: [Track]?, start: @escaping (String) -> Void) {
        self.title = title; self.tracks = tracks; self.start = start; album = nil
    }
    private let album: Album?

    var body: some View {
        VStack(spacing: 0) {
            Text(title).font(.title3.weight(.bold)).lineLimit(1).padding(.horizontal, 20)
                .accessibilityAddTraits(.isHeader)
            Text([tracks.map { plural($0.count, "track") }, DownloadFormat.freeBytes.map { "\(byteSize($0)) free" }].compactMap { $0 }.joined(separator: " · "))
                .font(.subheadline).foregroundStyle(accent.secondary).padding(.top, 4)
            VStack(spacing: 8) {
                option("original", title: "Original quality", detail: tracks.flatMap(DownloadFormat.line), size: tracks.map { byteSize(DownloadFormat.originalBytes($0)) })
                if showsAAC {
                    // Lossy files stay as they are (never lossy to lossy): AAC only re-encodes the lossless ones.
                    option("aac:320", title: "AAC 320 kbps", detail: tracks == nil ? "Lossless files only" : nil,
                           size: tracks.map { "About \(byteSize(DownloadFormat.aacBytes($0)))" })
                }
            }
            .padding(.top, 16)
            .accessibilityElement(children: .contain)
            .accessibilityLabel("Quality")
            if !showsAAC {
                // R62DownloadLossy: only Original quality, and why.
                Text("This \(album == nil && tracks?.count == 1 ? "track" : "album") is already compressed, so Coral downloads it as it is.")
                    .font(.footnote).foregroundStyle(accent.secondary)
                    .frame(maxWidth: .infinity, alignment: .leading).fixedSize(horizontal: false, vertical: true)
                    .padding(.top, 10).padding(.horizontal, 4)
            }
            Button {
                if let album, let tracks { app.downloads.download(album: album, tracks: tracks, quality: choice) } else { start(choice) }
                dismiss()
            } label: {
                HStack(spacing: 8) { Image(systemName: "arrow.down.to.line").font(.system(size: 16, weight: .semibold)); Text("Download") }
                    .font(.headline).foregroundStyle(Theme.onCoral)
                    .frame(maxWidth: .infinity).padding(.vertical, 6).frame(minHeight: 50)
                    .background(Capsule().fill(accent.coral))
            }
            .buttonStyle(PressStyle())
            .padding(.top, 16)
            .accessibilityLabel("Download \(title)")
            .accessibilityIdentifier("download-confirm")
        }
        .padding(.horizontal, 16).padding(.top, 16).padding(.bottom, 20)
        // R21DownloadQuality: one card, which iOS floats 8pt from the screen's edges, with the grabber.
        .presentationDetents([.height(showsAAC ? 352 : 306)])
        .presentationBackground(SheetColor.card)
        .presentationDragIndicator(.visible)
    }

    private var showsAAC: Bool { tracks.map(DownloadFormat.hasLossless) ?? true }

    private func option(_ value: String, title: String, detail: String?, size: String?) -> some View {
        let on = choice == value
        return Button { choice = value } label: {
            HStack(spacing: 12) {
                VStack(alignment: .leading, spacing: 1) {
                    Text(title).font(.headline)
                    if let detail { Text(detail).font(.subheadline).foregroundStyle(accent.secondary) }
                }
                Spacer(minLength: 8)
                if let size { Text(size).font(.body).monospacedDigit() }
            }
            .foregroundStyle(Theme.fg)
            .padding(.horizontal, 16).padding(.vertical, 6).frame(minHeight: detail == nil ? 50 : 70)
            .background(RoundedRectangle(cornerRadius: 16, style: .continuous).fill(Theme.fg.opacity(on ? 0.12 : 0.06)))
            .overlay(RoundedRectangle(cornerRadius: 16, style: .continuous).strokeBorder(on ? accent.coral : Theme.fg.opacity(0.1), lineWidth: on ? 2 : 1))
            .contentShape(Rectangle())
        }
        .buttonStyle(PressStyle())
        .accessibilityAddTraits(on ? .isSelected : [])
    }
}

/// The album/playlist page's download circle (R21AlbumMenuDownload, R21AlbumDownloading, R21PlaylistDownloaded):
/// a glass ↓ to start, a progress ring with a stop square while downloading, a filled accent ↓ once on the phone.
struct DownloadCircle: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    @Environment(\.colorScheme) private var scheme
    let name: String
    let item: Downloads.Item?
    let start: () -> Void
    @State private var confirm = false

    var body: some View {
        let light = scheme == .light
        let p = item.map { app.downloads.progress($0) }
        Button {
            // R82AlbumOffline: a new download needs the server; the circle dims and a tap says why.
            if item == nil { if !app.explainOfflineDownload() { start() } } else { confirm = true }
        } label: {
            ZStack {
                if let p, p.complete {
                    Circle().fill(accent.pageCoral)
                    Image(systemName: "arrow.down.to.line").font(.system(size: 17, weight: .semibold)).foregroundStyle(light ? .white : Theme.onCoral)
                } else if let p {
                    Circle().fill(PagePill.fill(light))
                    Circle().stroke(Theme.fg.opacity(0.18), lineWidth: 2.5).padding(9)
                    Circle().trim(from: 0, to: max(0.03, p.fraction)).stroke(accent.pageCoral, style: StrokeStyle(lineWidth: 2.5, lineCap: .round))
                        .rotationEffect(.degrees(-90)).padding(9)
                    RoundedRectangle(cornerRadius: 1.5).fill(accent.pageCoral).frame(width: 8, height: 8)
                } else {
                    Circle().fill(PagePill.fill(light))
                    Circle().strokeBorder(PagePill.sheen(light), lineWidth: 1)
                    Image(systemName: "arrow.down.to.line").font(.system(size: 17, weight: .medium)).foregroundStyle(Theme.fg)
                }
            }
            .frame(width: 44, height: 44)
        }
        .buttonStyle(PressStyle())
        .opacity(app.offline && item == nil ? 0.4 : 1)
        .accessibilityLabel(label(p))
        .confirmationDialog(p?.complete == true ? "Remove \(name) from this iPhone?" : "Stop downloading \(name)?",
                            isPresented: $confirm, titleVisibility: .visible) {
            Button(p?.complete == true ? "Remove download" : "Stop download", role: .destructive) { if let item { app.downloads.remove(item) } }
            Button("Cancel", role: .cancel) {}
        }
    }

    private func label(_ p: Downloads.Progress?) -> String {
        guard let p else { return "Download \(name)" }
        if p.complete { return "Downloaded. Remove \(name) from this iPhone" }
        return "Downloading \(name), \(Int(p.fraction * 100)) percent. Stop"
    }
}

/// A track row's state: ↓ once on the phone, a small ring while it downloads.
struct TrackDownloadMark: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    let trackId: String
    let item: Downloads.Item?
    /// R90: a page showing what's on the phone (its load failed) marks every downloaded row, as offline.
    var always = false

    var body: some View {
        // R82AlbumOffline: offline, every downloaded row is marked, however it was downloaded.
        if item != nil || app.offline || always {
            if app.downloads.local(trackId) != nil {
                Image(systemName: "arrow.down.to.line").font(.system(size: 12, weight: .semibold)).foregroundStyle(accent.secondary)
                    .accessibilityLabel("Downloaded")
            } else if app.downloads.written[trackId] != nil {
                Spinner(diameter: 12, line: 1.8).accessibilityLabel("Downloading")
            }
        }
    }
}

/// R21Downloads / R21RemoveAll / R29DownloadsLight: storage, what's downloading, what's on the phone, and the
/// download settings.
struct DownloadsPage: View {
    @Environment(\.dynamicTypeSize) private var typeSize
    @Environment(\.colorScheme) private var scheme
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    @State private var confirmAll = false

    var body: some View {
        @Bindable var app = app
        let d = app.downloads
        SettingsPage {
            storage(d)
            if !d.downloading.isEmpty {
                SettingsSection("Downloading") {
                    SettingsCard {
                        ForEach(d.downloading) { i in downloadingRow(i, last: i.id == d.downloading.last?.id) }
                    }
                }
            }
            if !d.done.isEmpty {
                SettingsSection("On this iPhone") {
                    SettingsCard {
                        ForEach(d.done) { i in
                            doneRow(i, last: i.id == d.done.last?.id)
                                .modifier(SwipeToRemove(enabled: true, queue: false) { d.remove(i) })
                        }
                    }
                }
            }
            SettingsCard {
                Menu {
                    Picker("New downloads", selection: $app.downloadQuality) {
                        ForEach(DownloadQuality.allCases, id: \.self) { Text($0.rawValue).tag($0) }
                    }
                } label: {
                    HStack {
                        let value = Text(app.downloadQuality == .ask ? "Ask" : app.downloadQuality.rawValue).font(.body).foregroundStyle(SettingsColor.value)
                        // Larger Text (HIG): the value goes under the title at accessibility sizes, as in Settings.
                        if typeSize.isAccessibilitySize {
                            VStack(alignment: .leading, spacing: 2) { Text("New downloads").font(.body).foregroundStyle(Theme.fg); value }
                            Spacer(minLength: 8)
                        } else {
                            Text("New downloads").font(.body).foregroundStyle(Theme.fg)
                            Spacer()
                            value
                        }
                        Chevron()
                    }
                    .padding(.leading, 16).padding(.trailing, 14).padding(.vertical, 6).frame(minHeight: 52).contentShape(Rectangle())
                }
                SettingsSeparator(inset: 16)
                Toggle(isOn: $app.downloadOnMobile) { Text("Download on mobile data").font(.body) }
                    .tint(accent.coral)
                    .padding(.leading, 16).padding(.trailing, 14).padding(.vertical, 6).frame(minHeight: 52)
            } footer: { "Ask lets you choose Original quality or AAC each time. Downloads keep playing when you’re offline." }
            if !d.items.isEmpty {
                SettingsCard {
                    Button { confirmAll = true } label: {
                        Text("Remove all downloads").font(.body).foregroundStyle(accent.coral)
                            .frame(maxWidth: .infinity).padding(.vertical, 6).frame(minHeight: 52).contentShape(Rectangle())
                    }
                    .buttonStyle(RowStyle())
                }
            }
        }
        .navigationTitle("Downloads")
        .plainBack("Settings")
        .bottomActionSheet(isPresented: $confirmAll, message: "Frees \(byteSize(d.bytesOnDisk)) on this iPhone.",
                           action: "Remove all downloads") { d.removeAll() }
    }

    private func storage(_ d: Downloads) -> some View {
        let coral = d.bytesOnDisk
        let free = DownloadFormat.freeBytes ?? 0
        let total = (try? URL(fileURLWithPath: NSHomeDirectory()).resourceValues(forKeys: [.volumeTotalCapacityKey]).volumeTotalCapacity).flatMap { $0 }.map(Int64.init) ?? (coral + free)
        let other = max(0, total - coral - free)
        return VStack(alignment: .leading, spacing: 0) {
            // Larger Text: these stack when they don't fit side by side.
            ViewThatFits(in: .horizontal) {
                HStack(alignment: .firstTextBaseline, spacing: 8) {
                    Text(byteSize(coral)).font(.title.weight(.bold)).monospacedDigit()
                    Text("on this iPhone").font(.subheadline).foregroundStyle(accent.secondary)
                }
                VStack(alignment: .leading, spacing: 2) {
                    Text(byteSize(coral)).font(.title.weight(.bold)).monospacedDigit()
                    Text("on this iPhone").font(.subheadline).foregroundStyle(accent.secondary)
                }
            }
            GeometryReader { g in
                let w = g.size.width
                HStack(spacing: 2) {
                    // Nothing downloaded: no Coral segment at all.
                    if coral > 0 { accent.coral.frame(width: max(4, w * CGFloat(coral) / CGFloat(max(1, total)))) }
                    StorageColor.other.frame(width: w * CGFloat(other) / CGFloat(max(1, total)))
                    Spacer(minLength: 0)
                }
                .background(StorageColor.free)
                .clipShape(Capsule())
            }
            .frame(height: 12).padding(.top, 12)
            ViewThatFits(in: .horizontal) {
                HStack(spacing: 16) { legends(coral, other, free) }
                VStack(alignment: .leading, spacing: 6) { legends(coral, other, free) }
            }
            .padding(.top, 10)
        }
        .padding(16)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(RoundedRectangle(cornerRadius: 16, style: .continuous).fill(SettingsColor.card))
        .overlay(RoundedRectangle(cornerRadius: 16, style: .continuous).strokeBorder(SettingsColor.ring, lineWidth: 1))
        .accessibilityElement(children: .combine)
    }

    @ViewBuilder private func legends(_ coral: Int64, _ other: Int64, _ free: Int64) -> some View {
        legend(accent.coral, "Coral \(byteSize(coral))")
        legend(StorageColor.other, "Other \(byteSize(other))")
        legend(StorageColor.free, "Free \(byteSize(free))")
    }

    private func legend(_ c: Color, _ s: String) -> some View {
        HStack(spacing: 6) { Circle().fill(c).frame(width: 10, height: 10); Text(s).lineLimit(1).fixedSize() }
            .font(.footnote).foregroundStyle(accent.secondary).monospacedDigit()
    }

    private func art(_ i: Downloads.Item) -> some View {
        Cover(url: app.api?.url(i.artwork?.small ?? i.artwork?.medium), radius: 8).frame(width: 48, height: 48)
    }

    @ViewBuilder private func downloadingRow(_ i: Downloads.Item, last: Bool) -> some View {
        let d = app.downloads
        let p = d.progress(i)
        let active = i.entries.contains { d.written[$0.track.id] != nil }
        VStack(spacing: 0) {
            HStack(spacing: 12) {
                art(i)
                VStack(alignment: .leading, spacing: 1) {
                    Text(i.title).font(.body).lineLimit(1)
                    Text(status(i, p, active: active)).font(.subheadline).foregroundStyle(accent.secondary).lineLimit(1)
                }
                Spacer(minLength: 8)
                if d.failed.contains(i.id) || p.failed > 0 {
                    Button("Retry") { d.retry(i) }.font(.body).foregroundStyle(accent.coral).padding(8)
                        .accessibilityLabel("Retry \(i.title)")
                } else {
                    Button { d.remove(i) } label: {
                        if active {
                            // A 44pt glass circle with the progress ring and a stop square.
                            // R21Downloads: a 44pt glass circle, a 3pt ring 1.5pt in, and a 5.5pt stop square.
                            ZStack {
                                Circle().fill(PagePill.glass(scheme == .light))
                                Circle().strokeBorder(PagePill.glassEdge(scheme == .light), lineWidth: 1)
                                Circle().stroke(StorageColor.ringTrack, lineWidth: 3).padding(3)
                                Circle().trim(from: 0, to: p.fraction).stroke(accent.coral, style: StrokeStyle(lineWidth: 3, lineCap: .round))
                                    .rotationEffect(.degrees(-90)).padding(3)
                                RoundedRectangle(cornerRadius: 1.1).fill(Theme.fg).frame(width: 5.5, height: 5.5)
                            }
                            .frame(width: 44, height: 44)
                        } else {
                            Image(systemName: "xmark").font(.system(size: 20, weight: .regular))
                                .foregroundStyle(SettingsColor.value).frame(width: 44, height: 44)
                        }
                    }
                    .accessibilityLabel(active ? "Downloading \(i.title), \(Int(p.fraction * 100)) percent. Stop" : "Cancel \(i.title)")
                }
            }
            .padding(.top, active ? 12 : 0).padding(.trailing, active ? 12 : 6)
            .frame(minHeight: active ? nil : 64)
            if active {
                HStack {
                    Text("\(p.done) / \(p.total) downloaded\(d.speed > 0 ? " • \(byteSize(Int64(d.speed)))/s" : "")")
                    Spacer()
                    if d.speed > 0, p.bytesTotal > p.bytesDone { Text(downloadTimeLeft(Double(p.bytesTotal - p.bytesDone) / d.speed)) }
                }
                .font(.footnote).monospacedDigit().foregroundStyle(accent.secondary)
                .padding(.trailing, 16).padding(.top, 10)
                ScanBar(fraction: p.fraction, height: 4).padding(.top, 6).padding(.bottom, 14).padding(.trailing, 16)
            }
        }
        .padding(.leading, 16)
        // The line starts at the text, as in the list below.
        .overlay(alignment: .bottom) { if !last { SettingsColor.line.frame(height: 0.5).padding(.leading, active ? -16 : 76) } }
    }

    private func status(_ i: Downloads.Item, _ p: Downloads.Progress, active: Bool) -> String {
        if app.downloads.failed.contains(i.id) { return "Couldn’t reach the server" }
        if p.failed > 0 { return "Couldn’t prepare \(plural(p.failed, "track"))" }
        // An artist or a playlist has no artist line: its kind instead of an empty line.
        if active { return i.artistLine.isEmpty ? i.kind : i.artistLine }
        if p.preparing > 0 { return "Preparing · \(p.total - p.preparing) of \(p.total) ready" }
        if i.jobId == nil { return "Preparing" }
        if app.onMobile && !app.downloadOnMobile { return "Waiting for Wi-Fi" }
        return "Waiting · \(byteSize(app.downloads.size(i)))"
    }

    private func doneRow(_ i: Downloads.Item, last: Bool) -> some View {
        HStack(spacing: 12) {
            art(i)
            let size = Text(byteSize(app.downloads.size(i))).font(.subheadline).monospacedDigit().foregroundStyle(SettingsColor.value)
            VStack(alignment: .leading, spacing: 1) {
                Text(i.title).font(.body).lineLimit(typeSize.isAccessibilitySize ? 2 : 1)
                Text("\(i.kind) · \(plural(i.entries.count, "track"))").font(.subheadline).foregroundStyle(accent.secondary).lineLimit(1)
                // Larger Text: the size drops below the title instead of squeezing it.
                if typeSize.isAccessibilitySize { size }
            }
            Spacer(minLength: 8)
            if !typeSize.isAccessibilitySize { size }
        }
        .padding(.leading, 16).padding(.trailing, 16).padding(.vertical, 6).frame(minHeight: 64)
        .background(SettingsColor.cardOpaque)
        .overlay(alignment: .bottom) { if !last { SettingsColor.line.frame(height: 0.5).padding(.leading, 76) } }
        .accessibilityElement(children: .combine)
    }

}

/// R21Downloads' storage bar: Other is white .42 on dark, ink .42 on light.
enum StorageColor {
    /// Free space: white .12 on dark, ink .084 on light.
    static let free = Color(UIColor { $0.userInterfaceStyle == .light ? UIColor(hex: 0x111821, alpha: 0.084) : .white.withAlphaComponent(0.12) })
    /// The stop button's ring track: white .18 on dark, ink .126 on light.
    static let ringTrack = Color(UIColor { $0.userInterfaceStyle == .light ? UIColor(hex: 0x111821, alpha: 0.126) : .white.withAlphaComponent(0.18) })
    static let other = Color(UIColor { $0.userInterfaceStyle == .light ? UIColor(hex: 0x111821, alpha: 0.42) : .white.withAlphaComponent(0.42) })
}

/// The quality sheet's card: #1A1F26 on dark (R21DownloadQuality); the light ground on light.
enum SheetColor {
    static let card = Color(UIColor { $0.userInterfaceStyle == .light ? UIColor(hex: 0xECF1F6) : UIColor(hex: 0x1A1F26) })
}

/// R22LiveInApp: while something downloads, a glass pill at the top of the library pages with the progress ring
/// and the speed; it opens Settings › Downloads.
struct DownloadPill: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    @Environment(\.colorScheme) private var scheme

    var body: some View {
        let d = app.downloads
        if let cur = d.queue.first, cur.entries.contains(where: { d.written[$0.track.id] != nil }) {
            let p = d.progress(cur)
            Button { app.settingsOpensDownloads = true; app.accountOpen = true } label: {
                HStack(spacing: 5) {
                    // Dark as R22LiveInApp (track white .22, text #C9D0D8); light: ink .126 and the cover-tinted secondary.
                    DownloadRing(fraction: p.fraction, track: scheme == .light ? StorageColor.ringTrack : DownloadInk.track, glyph: Theme.fg)
                    if d.speed > 0 { Text(downloadSpeed(d.speed)).monospacedDigit() }
                }
                .font(.footnote.weight(.semibold)).foregroundStyle(scheme == .light ? accent.secondary : DownloadInk.dim)
                .padding(.leading, 4).padding(.trailing, 10).frame(minHeight: 28)
                .background(Capsule().fill(.ultraThinMaterial))
                .overlay(Capsule().strokeBorder(PagePill.glassEdge(scheme == .light), lineWidth: 1))
                .frame(height: 44).contentShape(Rectangle())
            }
            .buttonStyle(PressStyle())
            .accessibilityLabel("Downloading \(p.done) of \(p.total) tracks" + (d.speed > 0 ? ", \(downloadSpeed(d.speed))" : ""))
            .accessibilityHint("Open downloads")
            .transition(.opacity)
        }
    }
}
