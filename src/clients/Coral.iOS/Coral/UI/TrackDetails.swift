import SwiftUI

// A track's analysis on iOS (task 321): key, BPM, mood, valence and energy, as Coral.Web shows them (#194, #195,
// #196). A phone shows them only in Track details, from the "Track details" menu item; rows and Now playing show
// none, except on the Tracks page while it filters or sorts by them. Track details shows both notations, the chosen first. Design: the views draw from the values
// they are given. AppModel.trackDetails presents the sheet (CoralApp).

// MARK: Track details

/// The Track details sheet, from every track menu and Now playing's More options: the track, Key and BPM, Mood, then
/// File.
struct TrackDetailsSheet: View {
    @Environment(\.dismiss) private var dismiss
    @Environment(AppModel.self) private var app
    let track: Track
    let artwork: URL?
    /// The size, MD5, filename and folder: asked for when the sheet opens. Nil offline and when the server can't answer.
    @State var info: Components.Schemas.TrackFileInfoDto?

    var body: some View {
        VStack(spacing: 0) {
            SheetBar(title: "Track details", margin: 10) {} trailing: {
                Button { dismiss() } label: {
                    Image(systemName: "xmark").font(.system(size: 14, weight: .semibold)).foregroundStyle(Theme.fg)
                        .frame(width: 30, height: 30)
                        .background(Circle().fill(SettingsColor.tile))
                        .frame(width: 44, height: 44).contentShape(Rectangle())
                }
                .buttonStyle(PressStyle())
                .accessibilityLabel("Close")
            }
            ScrollView {
                VStack(alignment: .leading, spacing: 24) {
                    head
                    let estimated = track.key != nil && track.keyEstimated || track.roundedBpm != nil && track.bpmEstimated
                    SettingsCard(content: {
                        DetailRow(title: "Key", value: track.keyDetail(app.settings.keyNotation))
                        DetailRow(title: "BPM", value: track.bpmDetail, last: true)
                    }, footer: estimated ? { "≈ Estimated by Coral." } : nil)
                    SettingsSection("Mood") {
                        let scores = track.moodScores
                        if scores.isEmpty {
                            Text("Not analysed yet.").font(.subheadline).foregroundStyle(SettingsColor.value).padding(.horizontal, 16)
                        } else {
                            SettingsCard {
                                ForEach(Array(scores.enumerated()), id: \.element) { i, s in
                                    MoodRow(score: s, last: i == scores.count - 1)
                                }
                            }
                        }
                    }
                    let file = TrackFile.rows(track.format, info)
                    if !file.isEmpty {
                        SettingsSection("File") {
                            SettingsCard {
                                ForEach(file, id: \.label) { r in
                                    DetailRow(title: r.label, value: r.value, below: r.below, last: r == file.last)
                                }
                            }
                        }
                    }
                }
                .padding(.horizontal, 16).padding(.top, 12).padding(.bottom, 32)
            }
        }
        .foregroundStyle(Theme.fg)
        .task {
            guard info == nil, !app.reachability.offline, let api = app.api else { return }
            do {
                info = try await api.run { try await $0.trackFileInfo(path: .init(trackId: track.id)).ok.body.json }
            } catch {
                if !Task.isCancelled { Log.library.warning("track file info: \(error.localizedDescription, privacy: .public)") }
            }
        }
        .presentationDetents([.large])
        .presentationBackground(SheetColor.card)
        .presentationDragIndicator(.visible)
    }

    /// A 48pt cover, the title and the artists, as a More like this row.
    private var head: some View {
        HStack(spacing: 12) {
            Cover(url: artwork, radius: 8).frame(width: 48, height: 48)
            VStack(alignment: .leading, spacing: 1) {
                Text(track.title).font(.headline).lineLimit(1)
                Text(track.artistLine).font(.subheadline).foregroundStyle(SettingsColor.value).lineLimit(1)
            }
            Spacer(minLength: 0)
        }
        .accessibilityElement(children: .combine)
    }
}

/// A 52pt row: the label, then the value in the value colour with monospaced digits. A long value (`below`) goes
/// under the label at every text size and wraps, so all of it shows.
private struct DetailRow: View {
    let title: String
    let value: String
    var below = false
    var last = false
    var body: some View {
        VStack(spacing: 0) {
            Group {
                if below {
                    VStack(alignment: .leading, spacing: 2) { label; valueText }
                        .padding(.vertical, 4)
                        .frame(maxWidth: .infinity, alignment: .leading)
                } else {
                    LargeTextRow { label } trailing: { valueText.oneLine() }
                }
            }
            .padding(.horizontal, 16).padding(.vertical, 6).frame(minHeight: 52)
            .accessibilityElement(children: .combine)
            if !last { SettingsSeparator(inset: 16) }
        }
    }

    private var label: some View { Text(title).font(.body) }

    /// "zxx" (no language) stops iOS from adding hyphens that aren't in the filename where a line breaks.
    private var valueText: some View {
        Text(value).font(.body).monospacedDigit().foregroundStyle(SettingsColor.value)
            .typesettingLanguage(.init(languageCode: .init("zxx")))
    }
}

/// A mood: the label, a 96pt meter (6pt, the track colour, the accent for the value) and the percent.
private struct MoodRow: View {
    @Environment(Accent.self) private var accent
    let score: MoodScore
    var last = false
    var body: some View {
        VStack(spacing: 0) {
            LargeTextRow(spacing: 12) {
                Text(score.label).font(.body)
            } trailing: { HStack(spacing: 12) {
                Capsule().fill(Theme.track).frame(width: 96, height: 6)
                    .overlay(alignment: .leading) {
                        Capsule().fill(accent.coral).frame(width: max(6, 96 * CGFloat(score.percent) / 100), height: 6)
                            .opacity(score.percent == 0 ? 0 : 1)
                    }
                    .accessibilityHidden(true)
                Text("\(score.percent)%").font(.body).monospacedDigit().foregroundStyle(SettingsColor.value)
                    .frame(minWidth: 44, alignment: .trailing)
            } }
            .padding(.horizontal, 16).padding(.vertical, 6).frame(minHeight: 52)
            .accessibilityElement(children: .ignore)
            .accessibilityLabel(score.label)
            .accessibilityValue("\(score.percent) percent")
            if !last { SettingsSeparator(inset: 16) }
        }
    }
}

// MARK: Design

#if DEBUG
/// The design's cases. The #Previews below use them, and so does the launch argument `-design-track-details <n>`,
/// which shows case n full screen on the simulator for screenshots.
enum TrackDetailsDesign {
    enum Screen { case details, nowPlaying(menu: Bool?) }
    struct Case {
        let title: String
        let screen: Screen
        var track: Track = TrackDetailsDesign.full
        var info: Components.Schemas.TrackFileInfoDto?
        var scheme = ColorScheme.dark
    }

    static func track(_ title: String, key: Components.Schemas.TrackKeyDto? = nil, bpm: Double? = nil, bpmSource: Components.Schemas.BpmSource? = nil,
                      mood: Components.Schemas.TrackMoodDto? = nil, valence: Float? = nil, energy: Float? = nil,
                      format: Components.Schemas.AudioFormatDto = flac) -> Track {
        Track(id: "t1", title: title, durationInSeconds: 300, trackNumber: 1, discNumber: 1, sortIndex: 0,
              album: .init(id: "a1", name: "Night Signals"), artists: [.init(id: "r1", name: "Lenzman", favorited: false, role: .main)],
              genres: [], favorited: false, format: format,
              key: key, mood: mood, bpm: bpm, bpmSource: bpmSource, valence: valence, energy: energy)
    }

    /// A tag key and BPM, the moods, valence and energy.
    static let full = track("Open Water", key: .init(camelot: "8A", name: "A minor", source: .tag), bpm: 174, bpmSource: .tag,
                            mood: .init(aggressive: 0.12, relaxed: 0.68, happy: 0.42), valence: 5.4, energy: 6.1)
    /// Coral estimated the key and the BPM; moods without valence and energy.
    static let estimated = track("Low Tide", key: .init(camelot: "3B", name: "Db major", source: .estimated), bpm: 172.4, bpmSource: .estimated,
                                 mood: .init(aggressive: 0.05, relaxed: 0.81, happy: 0.66))
    /// A key, no BPM and no mood.
    static let keyOnly = track("Paper Lanterns", key: .init(camelot: "11B", name: "A major", source: .tag))
    /// No key, no BPM, no mood: not analysed yet.
    static let bare = track("Untitled Sketch")

    static let flac = Components.Schemas.AudioFormatDto(codec: "flac", bitDepth: 16, sampleRate: 44100, bitrate: 847, channels: 2)
    /// What the server adds for a FLAC file. The folder is for admins.
    static let user = Components.Schemas.TrackFileInfoDto(fileName: "01 - Lenzman - Open Water.flac", sizeInBytes: 18_105_402,
                                                          audioMd5: "C894CA45C00960F537DC31FADA12B486")
    static let admin = Components.Schemas.TrackFileInfoDto(fileName: user.fileName, sizeInBytes: user.sizeInBytes, audioMd5: user.audioMd5,
                                                           folder: "/music/2019 - Night Signals")
    /// An AAC file with a filename as long as the longest in the test library.
    static let aac = track("Open Water", format: .init(codec: "aac", sampleRate: 44100, bitrate: 139, channels: 2))
    static let longName = Components.Schemas.TrackFileInfoDto(
        fileName: "01 - Lenzman - Open Water (feat. Riya, Total Science & Fox) [The Vanguard Project Extended Remix].m4a",
        sizeInBytes: 5_379_946, folder: "/music/2019 - Night Signals")
    static let noSpaces = Components.Schemas.TrackFileInfoDto(fileName: "01_lenzman_open_water_extended_international_remix.flac",
                                                              sizeInBytes: 18_105_402, audioMd5: "C894CA45C00960F537DC31FADA12B486")

    static let cases: [Case] = [
        Case(title: "details-dark", screen: .details),
        Case(title: "details-light", screen: .details, scheme: .light),
        Case(title: "details-estimated-dark", screen: .details, track: estimated),
        Case(title: "details-estimated-light", screen: .details, track: estimated, scheme: .light),
        Case(title: "details-no-bpm-no-mood-dark", screen: .details, track: keyOnly),
        Case(title: "details-nothing-dark", screen: .details, track: bare),
        Case(title: "details-nothing-light", screen: .details, track: bare, scheme: .light),
        Case(title: "moreoptions-before-dark", screen: .nowPlaying(menu: false)),
        Case(title: "moreoptions-dark", screen: .nowPlaying(menu: true)),
        Case(title: "moreoptions-light", screen: .nowPlaying(menu: true), scheme: .light),
        Case(title: "nowplaying-estimated-dark", screen: .nowPlaying(menu: nil), track: estimated),
        Case(title: "nowplaying-no-key-dark", screen: .nowPlaying(menu: nil), track: track("Glasshouse", bpm: 128, bpmSource: .tag)),
        Case(title: "nowplaying-light", screen: .nowPlaying(menu: nil), scheme: .light),
        Case(title: "details-file-dark", screen: .details, info: admin),
    ]

    /// The view for the launch argument, or nil without it.
    @MainActor static var launched: AnyView? {
        let args = CommandLine.arguments
        guard let i = args.firstIndex(of: "-design-track-details"), i + 1 < args.count,
              let n = Int(args[i + 1]), cases.indices.contains(n) else { return nil }
        return AnyView(DesignHost(c: cases[n]))
    }

    struct DesignHost: View {
        let c: Case
        @State private var app = AppModel()
        @State private var accent = Accent()
        var body: some View {
            content.environment(app).environment(accent).preferredColorScheme(c.scheme)
        }

        @ViewBuilder private var content: some View {
            switch c.screen {
            case .details:
                Theme.ground.ignoresSafeArea()
                    .sheet(isPresented: .constant(true)) { TrackDetailsSheet(track: c.track, artwork: nil, info: c.info) }
            case .nowPlaying(let menu):
                NowPlayingDesign(track: c.track)
                    .overlay { if let menu { MoreOptionsDesign(trackDetails: menu) } }
            }
        }
    }

    /// Now playing's More options as drawn (`MoreOptionsMenu`): Track details is its own group after Download.
    struct MoreOptionsDesign: View {
        @Environment(Accent.self) private var accent
        let trackDetails: Bool
        var body: some View {
            ZStack(alignment: .topTrailing) {
                Rectangle().fill(.ultraThinMaterial).overlay(Color(red: 6 / 255, green: 8 / 255, blue: 11 / 255).opacity(0.42))
                    .ignoresSafeArea()
                VStack(alignment: .trailing, spacing: 8) {
                    Image(systemName: "ellipsis").font(.system(size: 19, weight: .medium)).foregroundStyle(Theme.onArt)
                        .frame(width: 44, height: 44)
                        .background(Circle().fill(Color(red: 10 / 255, green: 12 / 255, blue: 16 / 255).opacity(0.55)))
                    VStack(spacing: 0) {
                        row("text.line.last.and.arrowtriangle.forward", "Add to queue")
                        Theme.line.frame(height: 1)
                        row("text.badge.plus", "Add to playlist")
                        Theme.line.frame(height: 1)
                        row("arrow.down.to.line", "Download")
                        if trackDetails {
                            gap
                            row("pianokeys", "Track details")
                        }
                        gap
                        row("smallcircle.filled.circle", "Go to album", detail: "Night Signals")
                        gap
                        row("slider.horizontal.3", "Equalizer", detail: "iPhone Speaker · Flat")
                        gap
                        Text("Artists").font(.footnote).foregroundStyle(accent.secondary)
                            .frame(maxWidth: .infinity, alignment: .leading).padding(.horizontal, 16).padding(.top, 10).padding(.bottom, 2)
                        row("person", "Lenzman", detail: "Main")
                    }
                    .frame(width: 300)
                    .background {
                        RoundedRectangle(cornerRadius: 16, style: .continuous).fill(.ultraThinMaterial)
                            .overlay(RoundedRectangle(cornerRadius: 16, style: .continuous).fill(Color(UIColor(hex: 0x1E242C)).opacity(0.72)))
                            .overlay(RoundedRectangle(cornerRadius: 16, style: .continuous).strokeBorder(Color.white.opacity(0.08)))
                            .shadow(color: .black.opacity(0.45), radius: 30, y: 24)
                    }
                    .clipShape(RoundedRectangle(cornerRadius: 16, style: .continuous))
                }
                .padding(.trailing, 16)
                .foregroundStyle(Color(UIColor(hex: 0xEEF2F6)))
            }
            .environment(\.colorScheme, .dark)
        }

        private var gap: some View { Color.black.opacity(0.22).frame(height: 8) }

        private func row(_ symbol: String, _ label: String, detail: String? = nil) -> some View {
            HStack(spacing: 12) {
                Image(systemName: symbol).font(.system(size: 17)).frame(width: 20)
                Text(label).font(.callout).lineLimit(1).layoutPriority(1)
                Spacer(minLength: 8)
                if let detail { Text(detail).font(.subheadline).foregroundStyle(accent.secondary).lineLimit(1).frame(maxWidth: 180, alignment: .trailing) }
            }
            .padding(.horizontal, 16).padding(.vertical, 6).frame(minHeight: 46)
        }
    }

    /// Now playing's panel as drawn, unchanged by this task: the cover, title and artist, the seek bar and times,
    /// and the controls.
    struct NowPlayingDesign: View {
        @Environment(Accent.self) private var accent
        let track: Track
        var body: some View {
            GeometryReader { g in
                VStack(alignment: .leading, spacing: 0) {
                    NoCover(shape: AnyShape(Rectangle())).frame(width: g.size.width, height: g.size.width)
                    VStack(alignment: .leading, spacing: 0) {
                        HStack(alignment: .top) {
                            VStack(alignment: .leading, spacing: 1) {
                                Text(track.title).font(.title.weight(.bold)).tracking(-0.52)
                                Text(track.artistLine).font(.callout).foregroundStyle(accent.secondary)
                            }
                            Spacer()
                            Image(systemName: "heart").font(.system(size: 22)).frame(width: 44, height: 44).padding(.top, -6).padding(.trailing, -10)
                        }
                        VStack(spacing: 4) {
                            ZStack(alignment: .leading) {
                                Capsule().fill(Theme.track).frame(height: 6)
                                Capsule().fill(accent.coral).frame(width: (g.size.width - 32) * 0.3, height: 6)
                                Circle().fill(accent.coral).frame(width: 16, height: 16).offset(x: (g.size.width - 32) * 0.3 - 8)
                            }
                            .frame(height: 22)
                            HStack {
                                Text("1:30")
                                Spacer()
                                Text("-3:30")
                            }
                            .font(.footnote).monospacedDigit().opacity(0.8)
                        }
                        .padding(.top, 16)
                        HStack {
                            Image(systemName: "shuffle").font(.system(size: 20)).foregroundStyle(accent.secondary).frame(width: 44, height: 44)
                            Spacer()
                            Image(systemName: "backward.end.fill").font(.system(size: 25)).frame(width: 48, height: 48)
                            Spacer()
                            Image(systemName: "pause.fill").font(.system(size: 26)).foregroundStyle(Theme.onCoral)
                                .frame(width: 58, height: 58).background(Circle().fill(accent.coral))
                            Spacer()
                            Image(systemName: "forward.end.fill").font(.system(size: 25)).frame(width: 48, height: 48)
                            Spacer()
                            Image(systemName: "repeat").font(.system(size: 20)).foregroundStyle(accent.secondary).frame(width: 44, height: 44)
                        }
                        .padding(.top, 10)
                    }
                    .padding(.horizontal, 16).padding(.top, 22)
                    Spacer()
                }
            }
            .ignoresSafeArea(edges: .top)
            .foregroundStyle(Theme.fg)
            .background(Theme.ground.ignoresSafeArea())
        }
    }
}

#Preview("Track details") { TrackDetailsDesign.DesignHost(c: TrackDetailsDesign.cases[0]) }
#Preview("Track details light") { TrackDetailsDesign.DesignHost(c: TrackDetailsDesign.cases[1]) }
#Preview("Estimated") { TrackDetailsDesign.DesignHost(c: TrackDetailsDesign.cases[2]) }
#Preview("No BPM, no mood") { TrackDetailsDesign.DesignHost(c: TrackDetailsDesign.cases[4]) }
#Preview("Not analysed") { TrackDetailsDesign.DesignHost(c: TrackDetailsDesign.cases[5]) }
#Preview("File") { TrackDetailsDesign.DesignHost(c: TrackDetailsDesign.cases[13]) }
#Preview("More options") { TrackDetailsDesign.DesignHost(c: TrackDetailsDesign.cases[8]) }
#Preview("More options light") { TrackDetailsDesign.DesignHost(c: TrackDetailsDesign.cases[9]) }
#endif
