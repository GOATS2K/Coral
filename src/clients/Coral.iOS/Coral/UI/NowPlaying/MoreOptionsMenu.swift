import AVFoundation
import AVKit
import SwiftUI

/// What More options opens: the track menu anchored under the button, over a dimmed blur.
struct MoreOptionsMenu: View {
    @Environment(AppModel.self) private var app
    @Environment(Player.self) private var player
    @Environment(Accent.self) private var accent
    @Binding var open: Bool
    let onFindSimilar: () -> Void
    let onEqualizer: () -> Void

    var body: some View {
        let item = player.current
        ZStack(alignment: .topTrailing) {
            Rectangle().fill(.ultraThinMaterial).overlay(Color(red: 6 / 255, green: 8 / 255, blue: 11 / 255).opacity(0.42))
                .environment(\.colorScheme, .dark)
                .ignoresSafeArea()
                .onTapGesture { close() }
                .accessibilityLabel("Close options")
                .accessibilityAddTraits(.isButton)
            VStack(alignment: .trailing, spacing: 8) {
                // Where the bar's ··· sits (8pt from the edge), over the scrim.
                Button { close() } label: {
                    Image(systemName: "ellipsis").font(.system(size: 19, weight: .medium)).foregroundStyle(Theme.onArt)
                        .frame(width: 44, height: 44)
                }
                .buttonStyle(IconButtonStyle()).accessibilityLabel("Close options")
                .padding(.trailing, -8)
                if let t = item?.track {
                    VStack(spacing: 0) {
                        row("sparkles", "Find similar tracks") { close(); onFindSimilar() }
                        Theme.line.frame(height: 1)
                        row("text.line.last.and.arrowtriangle.forward", "Add to queue") { close(); player.enqueue(t) }
                        Theme.line.frame(height: 1)
                        // The Add to playlist sheet for the playing track.
                        row("text.badge.plus", "Add to playlist") { close(); app.nav.addToPlaylist = t }
                        Theme.line.frame(height: 1)
                        // Downloaded: this track only, as the track menu.
                        if app.downloads.local(t.id) == nil {
                            row(Image(systemName: "arrow.down.to.line"), "Download") {
                                close()
                                if app.explainOfflineDownload() { return }
                                if let q = app.settings.downloadQuality.query {
                                    app.downloads.download(track: t, artwork: app.catalog.artwork(t.album.id), quality: q)
                                } else { app.nav.downloadTrack = t }
                            }
                            .opacity(app.reachability.offline ? 0.4 : 1)
                            .accessibilityValue(app.reachability.offline ? "Unavailable offline" : "")
                        } else {
                            row(Image("download-slash"), "Remove download") { close(); app.downloads.removeTrack(t.id) }
                        }
                        groupGap
                        row("pianokeys", "Track details") { close(); app.nav.trackDetails = t }
                        groupGap
                        row("smallcircle.filled.circle", "Go to album", detail: t.album.name) {
                            close(); app.nav.nowPlayingOpen = false; app.nav.path.append(Route.album(t.album.id))
                        }
                        groupGap
                        // Names the output and its curve.
                        row("slider.horizontal.3", "Equalizer", detail: player.equalizer.currentCurve.map { "\($0.name) · \($0.summary)" }) {
                            close(); onEqualizer()
                        }
                        // Never Various Artists; with nobody else credited the menu ends at Equalizer.
                        let credited = Self.ordered(t.artists).filter { $0.name != variousArtists }
                        if !credited.isEmpty {
                            groupGap
                            Text("Artists").font(.footnote).foregroundStyle(accent.secondary)
                                .frame(maxWidth: .infinity, alignment: .leading).padding(.horizontal, 16).padding(.top, 10).padding(.bottom, 2)
                            ForEach(credited) { a in
                                row("person", a.name, detail: a.role.rawValue) {
                                    close(); app.nav.nowPlayingOpen = false; app.nav.path.append(Route.artist(a.id, a.name))
                                }
                            }
                        }
                    }
                    .frame(width: 300)
                    .background {
                        RoundedRectangle(cornerRadius: 16, style: .continuous).fill(.ultraThinMaterial)
                            .overlay(RoundedRectangle(cornerRadius: 16, style: .continuous).fill(Color(UIColor(hex: 0x1E242C)).opacity(0.72)))
                            .overlay(RoundedRectangle(cornerRadius: 16, style: .continuous).strokeBorder(Color.white.opacity(0.08)))
                            .shadow(color: .black.opacity(0.45), radius: 30, y: 24)
                    }
                    .clipShape(RoundedRectangle(cornerRadius: 16, style: .continuous))
                    .accessibilityElement(children: .contain)
                    .accessibilityLabel("Track options")
                }
            }
            .padding(.trailing, 16)
            .foregroundStyle(Color(UIColor(hex: 0xEEF2F6)))
            .environment(\.colorScheme, .dark)
        }
        .transition(.opacity)
    }

    private var groupGap: some View { Color.black.opacity(0.22).frame(height: 8) }

    private func row(_ symbol: String, _ label: String, detail: String? = nil, action: @escaping () -> Void) -> some View {
        row(Image(systemName: symbol), label, detail: detail, action: action)
    }

    private func row(_ icon: Image, _ label: String, detail: String? = nil, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            HStack(spacing: 12) {
                icon.font(.system(size: 17)).frame(width: 20)
                Text(label).font(.callout).lineLimit(1).layoutPriority(1)
                Spacer(minLength: 8)
                if let detail { Text(detail).font(.subheadline).foregroundStyle(accent.secondary).lineLimit(1).frame(maxWidth: 180, alignment: .trailing) }
            }
            .padding(.horizontal, 16)
            .padding(.vertical, 6).frame(minHeight: 46)
            .contentShape(Rectangle())
        }
        .buttonStyle(RowStyle())
    }

    private func close() { withAnimation(.easeOut(duration: 0.2)) { open = false } }

    /// Main artists first, then guests, then remixers.
    static func ordered(_ artists: [TrackArtist]) -> [TrackArtist] {
        let rank = { (r: ArtistRole) -> Int in switch r { case .main: 0; case .guest: 1; case .remixer: 2 } }
        return artists.enumerated().sorted { (rank($0.element.role), $0.offset) < (rank($1.element.role), $1.offset) }.map(\.element)
    }
}
