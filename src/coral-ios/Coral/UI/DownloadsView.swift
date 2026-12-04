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
    let album: Album
    let tracks: [Track]
    @State private var choice = "original"

    var body: some View {
        VStack(spacing: 0) {
            Text(album.name).font(.system(size: 20, weight: .semibold)).lineLimit(1).padding(.horizontal, 20)
                .accessibilityAddTraits(.isHeader)
            Text([plural(tracks.count, "track"), DownloadFormat.freeBytes.map { "\(byteSize($0)) free" }].compactMap { $0 }.joined(separator: " · "))
                .font(.system(size: 15)).foregroundStyle(accent.secondary).padding(.top, 4)
            VStack(spacing: 10) {
                option("original", title: "Original quality", detail: DownloadFormat.line(tracks), size: byteSize(DownloadFormat.originalBytes(tracks)))
                if DownloadFormat.hasLossless(tracks) {
                    option("aac:320", title: "AAC 320 kbps", detail: nil, size: "About \(byteSize(DownloadFormat.aacBytes(tracks)))")
                }
            }
            .padding(.top, 18)
            .accessibilityElement(children: .contain)
            .accessibilityLabel("Quality")
            Button {
                app.downloads.download(album: album, tracks: tracks, quality: choice)
                dismiss()
            } label: {
                HStack(spacing: 8) { Image(systemName: "arrow.down").font(.system(size: 16, weight: .semibold)); Text("Download") }
                    .font(.system(size: 17, weight: .semibold)).foregroundStyle(Theme.onCoral)
                    .frame(maxWidth: .infinity).frame(height: 52)
                    .background(Capsule().fill(accent.coral))
            }
            .buttonStyle(PressStyle())
            .padding(.top, 16)
            .accessibilityLabel("Download \(album.name)")
            .accessibilityIdentifier("download-confirm")
        }
        .padding(.horizontal, 16).padding(.top, 28).padding(.bottom, 8)
        .presentationDetents([.height(DownloadFormat.hasLossless(tracks) ? 340 : 270)])
        .presentationDragIndicator(.visible)
    }

    private func option(_ value: String, title: String, detail: String?, size: String) -> some View {
        let on = choice == value
        return Button { choice = value } label: {
            HStack(spacing: 12) {
                VStack(alignment: .leading, spacing: 1) {
                    Text(title).font(.system(size: 17, weight: .semibold))
                    if let detail { Text(detail).font(.system(size: 15)).foregroundStyle(accent.secondary) }
                }
                Spacer(minLength: 8)
                Text(size).font(.system(size: 17)).monospacedDigit()
            }
            .foregroundStyle(Theme.fg)
            .padding(.horizontal, 16).frame(height: detail == nil ? 52 : 64)
            .background(RoundedRectangle(cornerRadius: 14, style: .continuous).fill(Theme.fg.opacity(0.06)))
            .overlay(RoundedRectangle(cornerRadius: 14, style: .continuous).strokeBorder(on ? accent.coral : Theme.fg.opacity(0.1), lineWidth: on ? 2 : 1))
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
            if item == nil { start() } else { confirm = true }
        } label: {
            ZStack {
                if let p, p.complete {
                    Circle().fill(accent.pageCoral)
                    Image(systemName: "arrow.down").font(.system(size: 17, weight: .semibold)).foregroundStyle(light ? .white : Theme.onCoral)
                } else if let p {
                    Circle().fill(PagePill.fill(light))
                    Circle().stroke(Theme.fg.opacity(0.18), lineWidth: 2.5).padding(9)
                    Circle().trim(from: 0, to: max(0.03, p.fraction)).stroke(accent.pageCoral, style: StrokeStyle(lineWidth: 2.5, lineCap: .round))
                        .rotationEffect(.degrees(-90)).padding(9)
                    RoundedRectangle(cornerRadius: 1.5).fill(accent.pageCoral).frame(width: 8, height: 8)
                } else {
                    Circle().fill(PagePill.fill(light))
                    Circle().strokeBorder(PagePill.sheen(light), lineWidth: 1)
                    Image(systemName: "arrow.down").font(.system(size: 17, weight: .medium)).foregroundStyle(Theme.fg)
                }
            }
            .frame(width: 44, height: 44)
        }
        .buttonStyle(PressStyle())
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

    var body: some View {
        if let item, let e = item.entries.first(where: { $0.track.id == trackId }) {
            if app.downloads.isOnDisk(e) {
                Image(systemName: "arrow.down").font(.system(size: 12, weight: .semibold)).foregroundStyle(accent.secondary)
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
                        Text("New downloads").font(.system(size: 17)).foregroundStyle(Theme.fg)
                        Spacer()
                        Text(app.downloadQuality == .ask ? "Ask" : app.downloadQuality.rawValue).font(.system(size: 17)).foregroundStyle(accent.secondary)
                        Chevron()
                    }
                    .padding(.leading, 16).padding(.trailing, 14).frame(height: 52).contentShape(Rectangle())
                }
                SettingsSeparator(inset: 16)
                Toggle(isOn: $app.downloadOnMobile) { Text("Download on mobile data").font(.system(size: 17)) }
                    .tint(accent.coral)
                    .padding(.leading, 16).padding(.trailing, 14).frame(height: 52)
            } footer: { "Ask lets you choose Original quality or AAC each time. Downloads keep playing when you’re offline." }
            if !d.items.isEmpty {
                SettingsCard {
                    Button { confirmAll = true } label: {
                        Text("Remove all downloads").font(.system(size: 17)).foregroundStyle(accent.coral)
                            .frame(maxWidth: .infinity).frame(height: 52).contentShape(Rectangle())
                    }
                    .buttonStyle(RowStyle())
                }
            }
        }
        .navigationTitle("Downloads")
        .plainBack("Settings")
        .confirmationDialog("Remove all downloads", isPresented: $confirmAll, titleVisibility: .hidden) {
            Button("Remove all downloads", role: .destructive) { d.removeAll() }
            Button("Cancel", role: .cancel) {}
        } message: {
            Text("Frees \(byteSize(d.bytesOnDisk)) on this iPhone. Your music stays on the server.")
        }
    }

    private func storage(_ d: Downloads) -> some View {
        let coral = d.bytesOnDisk
        let free = DownloadFormat.freeBytes ?? 0
        let total = (try? URL(fileURLWithPath: NSHomeDirectory()).resourceValues(forKeys: [.volumeTotalCapacityKey]).volumeTotalCapacity).flatMap { $0 }.map(Int64.init) ?? (coral + free)
        let other = max(0, total - coral - free)
        return VStack(alignment: .leading, spacing: 0) {
            HStack(alignment: .firstTextBaseline, spacing: 6) {
                Text(byteSize(coral)).font(.system(size: 28, weight: .bold)).monospacedDigit()
                Text("on this iPhone").font(.system(size: 15)).foregroundStyle(accent.secondary)
            }
            GeometryReader { g in
                let w = g.size.width
                HStack(spacing: 0) {
                    accent.coral.frame(width: max(4, w * CGFloat(coral) / CGFloat(max(1, total))))
                    Theme.fg.opacity(0.55).frame(width: w * CGFloat(other) / CGFloat(max(1, total)))
                    Spacer(minLength: 0)
                }
                .background(Theme.fg.opacity(0.14))
                .clipShape(Capsule())
            }
            .frame(height: 8).padding(.top, 12)
            HStack(spacing: 14) {
                legend(accent.coral, "Coral \(byteSize(coral))")
                legend(Theme.fg.opacity(0.55), "Other \(byteSize(other))")
                legend(Theme.fg.opacity(0.14), "Free \(byteSize(free))")
            }
            .padding(.top, 10)
        }
        .padding(16)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(RoundedRectangle(cornerRadius: 16, style: .continuous).fill(SettingsColor.card))
        .overlay(RoundedRectangle(cornerRadius: 16, style: .continuous).strokeBorder(SettingsColor.ring, lineWidth: 1))
        .accessibilityElement(children: .combine)
    }

    private func legend(_ c: Color, _ s: String) -> some View {
        HStack(spacing: 5) { Circle().fill(c).frame(width: 7, height: 7); Text(s) }
            .font(.system(size: 12)).foregroundStyle(accent.secondary).monospacedDigit()
    }

    private func art(_ i: Downloads.Item) -> some View {
        Cover(url: app.api?.url(i.artwork?.small ?? i.artwork?.medium), radius: 6).frame(width: 44, height: 44)
    }

    @ViewBuilder private func downloadingRow(_ i: Downloads.Item, last: Bool) -> some View {
        let d = app.downloads
        let p = d.progress(i)
        let active = i.entries.contains { d.written[$0.track.id] != nil }
        VStack(spacing: 0) {
            HStack(spacing: 12) {
                art(i)
                VStack(alignment: .leading, spacing: 1) {
                    Text(i.title).font(.system(size: 17)).lineLimit(1)
                    Text(status(i, p, active: active)).font(.system(size: 15)).foregroundStyle(accent.secondary).lineLimit(1)
                }
                Spacer(minLength: 8)
                if d.failed.contains(i.id) || p.failed > 0 {
                    Button("Retry") { d.retry(i) }.font(.system(size: 17)).foregroundStyle(accent.coral)
                        .accessibilityLabel("Retry \(i.title)")
                } else {
                    Button { d.remove(i) } label: {
                        Image(systemName: active ? "stop.circle" : "xmark").font(.system(size: active ? 26 : 15, weight: .medium))
                            .foregroundStyle(active ? accent.coral : accent.secondary).frame(width: 44, height: 44)
                    }
                    .accessibilityLabel(active ? "Downloading \(i.title), \(Int(p.fraction * 100)) percent. Stop" : "Cancel \(i.title)")
                }
            }
            .padding(.vertical, 10)
            if active {
                HStack {
                    Text("\(p.done) / \(p.total) downloaded\(d.speed > 0 ? " • \(byteSize(Int64(d.speed)))/s" : "")")
                    Spacer()
                    if d.speed > 0, p.bytesTotal > p.bytesDone { Text(timeLeft(Double(p.bytesTotal - p.bytesDone) / d.speed)) }
                }
                .font(.system(size: 13)).monospacedDigit().foregroundStyle(accent.secondary)
                ScanBar(fraction: p.fraction, height: 4).padding(.top, 8).padding(.bottom, 12)
            }
        }
        .padding(.leading, 16).padding(.trailing, 8)
        .overlay(alignment: .bottom) { if !last { SettingsColor.line.frame(height: 0.5) } }
    }

    private func status(_ i: Downloads.Item, _ p: Downloads.Progress, active: Bool) -> String {
        if app.downloads.failed.contains(i.id) { return "Couldn’t reach the server" }
        if p.failed > 0 { return "Couldn’t prepare \(plural(p.failed, "track"))" }
        if active { return i.artistLine }
        if p.preparing > 0 { return "Preparing · \(p.total - p.preparing) of \(p.total) ready" }
        if i.jobId == nil { return "Preparing" }
        if app.onMobile && !app.downloadOnMobile { return "Waiting for Wi-Fi" }
        return "Waiting · \(byteSize(app.downloads.size(i)))"
    }

    private func doneRow(_ i: Downloads.Item, last: Bool) -> some View {
        HStack(spacing: 12) {
            art(i)
            VStack(alignment: .leading, spacing: 1) {
                Text(i.title).font(.system(size: 17)).lineLimit(1)
                Text("\(i.kind) · \(plural(i.entries.count, "track"))").font(.system(size: 15)).foregroundStyle(accent.secondary).lineLimit(1)
            }
            Spacer(minLength: 8)
            Text(byteSize(app.downloads.size(i))).font(.system(size: 15)).monospacedDigit().foregroundStyle(accent.secondary)
        }
        .padding(.leading, 16).padding(.trailing, 16).frame(height: 64)
        .background(SettingsColor.cardOpaque)
        .overlay(alignment: .bottom) { if !last { SettingsColor.line.frame(height: 0.5).padding(.leading, 72) } }
        .accessibilityElement(children: .combine)
    }

    private func timeLeft(_ s: Double) -> String {
        if s < 60 { return "\(Int(s.rounded())) s left" }
        if s < 3600 { return "\(Int((s / 60).rounded())) min left" }
        return String(format: "%.0f h left", s / 3600)
    }
}
