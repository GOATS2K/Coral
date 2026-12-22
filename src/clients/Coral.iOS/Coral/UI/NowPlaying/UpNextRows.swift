import AVFoundation
import AVKit
import SwiftUI

/// Queue row: 13pt number column, single-line 16pt title, 13pt duration; 58pt with an artist line.
struct QueueRow: View {
    @Environment(Accent.self) private var accent
    @Environment(Player.self) private var player
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    let number: Int
    let title: String
    let subtitle: String?
    let duration: Int
    let playing: Bool
    let played: Bool
    let action: () -> Void

    /// 0 upcoming, 1 played, 2 playing.
    private var state: Int { playing ? 2 : played ? 1 : 0 }
    /// The states the fade shows, set together when the state changes; `shown` nil until the first change.
    @State private var old: Int?
    @State private var shown: Int?
    @State private var changedAt = Date.distantPast
    @State private var fading = false

    var body: some View {
        Button(action: action) {
            // When a row's state changes, the old state fades out over 0–180 ms while the new fades
            // in over 60–240 ms, both ease-in-out, so Up next never goes blank. Reduce Motion: 200 ms crossfade.
            // Computed from the time of the change, so a row that was offscreen (More like this taps
            // happen scrolled down) draws its resting state instead of a fade frozen at its start.
            TimelineView(.animation(paused: !fading)) { ctx in
                let t = ctx.date.timeIntervalSince(changedAt)
                let o = reduceMotion ? Fade.curve(1 - t / 0.2) : 1 - Fade.curve(t / 0.18)
                let n = reduceMotion ? Fade.curve(t / 0.2) : Fade.curve((t - 0.06) / 0.18)
                ZStack {
                    if let old, o > 0 { content(old).opacity(o).accessibilityHidden(true) }
                    content(shown ?? state).opacity(n)
                }
            }
            .overlay(alignment: .bottom) { Theme.line.frame(height: 1) }
        }
        .onChange(of: state) { prev, new in
            old = prev; shown = new; changedAt = Date(); fading = true
            Task { try? await Task.sleep(for: .milliseconds(300)); if Date().timeIntervalSince(changedAt) >= 0.3 { fading = false; old = nil } }
        }
        .buttonStyle(RowStyle())
        .accessibilityLabel("\(title)\(subtitle.map { ", \($0)" } ?? "")")
        .accessibilityAddTraits(playing ? .isSelected : [])
    }

    private func content(_ state: Int) -> some View {
        HStack(spacing: 14) {
            Group {
                if state == 2 { EqBars(paused: player.paused) } else { Text("\(number)").font(.footnote).foregroundStyle(accent.secondary) }
            }
            .frame(width: 20, alignment: .trailing)
            VStack(alignment: .leading, spacing: 1) {
                Text(title).font(.callout.weight(state == 2 ? .semibold : .regular)).lineLimit(1)
                if let subtitle { Text(subtitle).font(.footnote).foregroundStyle(accent.secondary).lineLimit(1) }
            }
            Spacer(minLength: 0)
            Text(fmt(Double(duration))).font(.footnote).monospacedDigit().foregroundStyle(accent.secondary)
        }
        .foregroundStyle(state == 2 ? accent.litText : state == 1 ? accent.secondary : Theme.fg)
        .padding(.vertical, 6).frame(minHeight: subtitle == nil ? 46 : 58)
    }
}

/// More like this row: 64pt, 48pt art, 17pt title, 15pt "artist · album", inset hairline.
/// The ∞ Autoplay switch beside More like this. Lit when on; dimmed and disabled while repeat is on.
struct AutoplayButton: View {
    @Environment(Player.self) private var player
    @Environment(Accent.self) private var accent

    var body: some View {
        let on = player.autoplay && player.repeatMode == .off
        Button { player.autoplay.toggle() } label: {
            Image(systemName: "infinity").font(.system(size: 17, weight: .semibold))
                // The cover's accent on the same tinted circle as active shuffle and repeat, not a fixed coral.
                .foregroundStyle(on ? accent.lit : accent.secondary)
                .frame(width: 36, height: 36)
                .background(ModeCircle(on: on, size: 36))
                .frame(width: 44, height: 44).contentShape(Rectangle())
        }
        .buttonStyle(PressStyle())
        // The 36pt circle's edge sits on the 16pt margin (its 44pt hit area overhangs by 4).
        .padding(.trailing, -4).padding(.vertical, -4)
        .disabled(player.repeatMode != .off)
        .opacity(player.repeatMode != .off ? 0.35 : 1)
        .accessibilityLabel("Autoplay")
        .accessibilityValue(player.autoplay ? "On" : "Off")
        .accessibilityAddTraits(player.autoplay ? .isSelected : [])
    }
}

struct SimilarRow: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    let track: Track
    var playing = false
    /// Reports where the row's cover is, so the player can keep a tapped row still.
    var moved: (CGRect) -> Void = { _ in }
    /// Gets the cover's frame in the player, for a More like this tap's flight.
    let action: (CGRect) -> Void
    @Environment(Player.self) private var player
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var coverRect: CGRect = .zero
    /// The bars and accent title fade in over 200 ms, cubic-bezier(.2,.8,.2,1), once the copy has landed.
    private var fadeIn: Animation { reduceMotion ? .easeOut(duration: 0.2) : .timingCurve(0.2, 0.8, 0.2, 1, duration: 0.2).delay(0.45) }
    /// The row that was playing lets go at once, with a 120 ms fade-out (it used the 450 ms delay too).
    private var fadeOut: Animation { reduceMotion ? .easeInOut(duration: 0.2) : .easeIn(duration: 0.12) }

    var body: some View {
        HStack(spacing: 4) {
        Button { action(coverRect) } label: {
            HStack(spacing: 12) {
                // Tracks from the API carry no album artwork (SimpleTrackAlbumDto); take it from the library, like QueueRow.
                Cover(url: app.api?.url(app.catalog.artwork(track.album.id)?.small), radius: 8).frame(width: 48, height: 48)
                    .onGeometryChange(for: CGRect.self) { $0.frame(in: .named("np")) } action: { coverRect = $0; moved($0) }
                    .overlay {
                        // The bars fade in over 200 ms once the flying cover has landed.
                        if playing { ArtPlayingBars(radius: 8).transition(.asymmetric(insertion: .opacity.animation(fadeIn), removal: .opacity.animation(fadeOut))) }
                    }
                VStack(alignment: .leading, spacing: 0) {
                    // The autoplayed track that's playing, in the accent like the other lists.
                    Text(track.title).font(.body.weight(playing ? .semibold : .regular)).lineLimit(1)
                        .foregroundStyle(playing ? accent.playingText : Theme.fg)
                        // Only the colour and weight animate; the row's layout never does.
                        .animation(playing ? fadeIn : fadeOut, value: playing)
                    // The artist only.
                    Text(track.artistLine).font(.subheadline).foregroundStyle(accent.secondary).lineLimit(1)
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .leading)
            }
            .padding(.vertical, 6).frame(minHeight: 64)
        }
        .buttonStyle(RowStyle())
        .accessibilityAddTraits(playing ? .isSelected : [])
        // "<title>, <artist>, Playing", like the playing Up next row.
        .accessibilityLabel("\(track.title), \(track.artistLine)\(playing ? ", Playing" : "")\(RatedMark.spoken(app.ratings.rating(track.id, player.rateContext(forRecommendation: track))))")
        .accessibilityIdentifier("similar-row")
            RatedMark(trackId: track.id, context: player.rateContext(forRecommendation: track))
            // The track menu on a recommendation: Play next and Add to queue move it into the queue.
            Menu {
                TrackMenuItems(track: track, rate: player.rateContext(forRecommendation: track))
            } label: {
                Image(systemName: "ellipsis").font(.body.weight(.medium)).foregroundStyle(playing ? accent.playingDots : accent.secondary)
                    .frame(minWidth: 44, minHeight: 44).contentShape(Rectangle())
            }
            .tint(Theme.fg)
            .padding(.trailing, -10)
            .accessibilityLabel("More options for \(track.title)")
        }
        // The hairline runs under the text and the ···, from the art's edge.
        .overlay(alignment: .bottom) { Theme.edge.opacity(1.6).frame(height: 0.5).padding(.leading, 60) }
    }
}

/// A 2pt ring that spins around the play button while a track loads.
struct LoadingRing: View {
    @Environment(Accent.self) private var accent
    @State private var spin = false
    var body: some View {
        ZStack {
            Circle().stroke(Theme.track, lineWidth: 2)
            Circle().trim(from: 0, to: 0.25).stroke(accent.coral, style: StrokeStyle(lineWidth: 2, lineCap: .round))
                .rotationEffect(.degrees(spin ? 360 : 0))
        }
        .frame(width: 68, height: 68)
        .onAppear { withAnimation(.linear(duration: 1).repeatForever(autoreverses: false)) { spin = true } }
        .accessibilityHidden(true)
    }
}

/// 3pt progress line under the compact header.
struct ProgressLine: View {
    @Environment(Player.self) private var player
    @Environment(Accent.self) private var accent
    var shownId: UUID? = nil
    var body: some View {
        GeometryReader { g in
            ZStack(alignment: .leading) {
                Capsule().fill(Theme.track)
                Capsule().fill(accent.coral).frame(width: g.size.width * CGFloat(min(1, player.position / max(player.duration, 1))))
                    // A new track sends it back to 0 in 200 ms, cubic-bezier(.2,.8,.2,1).
                    .animation(.timingCurve(0.2, 0.8, 0.2, 1, duration: 0.2), value: shownId)
            }
        }
        .frame(height: 3)
        .accessibilityElement()
        .accessibilityLabel("Progress")
        .accessibilityValue("\(fmt(player.position)) of \(fmt(player.duration))")
    }
}
