import AVFoundation
import AVKit
import SwiftUI

/// What More options opens: the track menu anchored under the button, over a dimmed blur.
struct MoreOptionsMenu: View {
    @Environment(AppModel.self) private var app
    @Environment(Player.self) private var player
    @Environment(Accent.self) private var accent
    @Environment(\.dynamicTypeSize) private var typeSize
    @Binding var open: Bool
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
                    FittedScroll { VStack(spacing: 0) {
                        // The same items, order and glyphs as the track menu, less what Now playing has elsewhere
                        // (Play next; the heart is in the title row).
                        row("text.line.last.and.arrowtriangle.forward", "Add to queue") {
                            close()
                            let id = player.enqueue(t)
                            app.nav.queueNotice = QueueNotice(artwork: app.catalog.artwork(t.album.id), text: "Added to queue", undo: id)
                        }
                        Theme.line.frame(height: 1)
                        row("dot.radiowaves.left.and.right", "Start radio") { close(); app.startRadio(t, player: player) }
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
                        // The album glyph: the Albums tab's icon, as in the track menu.
                        row(Image("menu-albums"), "Go to album", detail: t.album.name) {
                            close(); app.nav.nowPlayingOpen = false; app.nav.path.append(Route.album(t.album.id))
                        }
                        if app.tracklists.has(t.id) {
                            Theme.line.frame(height: 1)
                            row("waveform", "Go to tracklist") { close(); app.tracklists.open(t.id) }
                        } else if app.tracklists.canMake(t) {
                            Theme.line.frame(height: 1)
                            row("sparkles", "Make a tracklist") { close(); app.tracklists.make([t.id]) }
                        }
                        groupGap
                        // Names the output and its curve.
                        row("slider.horizontal.3", "Equalizer", detail: player.equalizer.currentCurve.map { "\($0.name) · \($0.summary)" }) {
                            close(); onEqualizer()
                        }
                        // Never Various Artists; with nobody else credited the menu ends at Equalizer.
                        let credited = t.creditedArtists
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
                    } }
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
            .padding(.trailing, 16).padding(.bottom, 8)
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
                LargeTextRow(spacing: 12) {
                    Text(label).font(.callout).oneLine().layoutPriority(1)
                } trailing: {
                    if let detail {
                        Text(detail).font(.subheadline).foregroundStyle(accent.secondary).oneLine()
                            .frame(maxWidth: typeSize.isAccessibilitySize ? .infinity : 180, alignment: typeSize.isAccessibilitySize ? .leading : .trailing)
                    }
                }
            }
            .padding(.horizontal, 16)
            .padding(.vertical, 6).frame(minHeight: 46)
            .contentShape(Rectangle())
        }
        .buttonStyle(RowStyle())
    }

    private func close() { withAnimation(.easeOut(duration: 0.2)) { open = false } }

}
