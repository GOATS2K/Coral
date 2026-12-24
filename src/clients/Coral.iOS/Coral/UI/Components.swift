import SwiftUI

struct AlbumCard: View {
    @Environment(AppModel.self) private var app
    let album: Album
    var width: CGFloat? = nil
    var subtitle: String? = nil
    /// Library pages tint the caption with the cover (`.card i`: hsl(h 16% 82%) / hsl(h 18% 30%)); the hub keeps it neutral.
    var tinted = false
    @Environment(Accent.self) private var accent

    var body: some View {
        Button { app.nav.path.append(Route.album(album.id)) } label: {
            VStack(alignment: .leading, spacing: 0) {
                Cover(url: app.api?.url(album.artworks?.medium), radius: 12, cardShadow: true)
                    .padding(.bottom, 8)
                Text(album.name).font(.subheadline.weight(.semibold)).lineLimit(1)
                Group {
                    if let subtitle { LeadYear(text: subtitle) } else {
                        // "Artist · Year": a long artist truncates and the year stays whole.
                        LeadYear(text: [album.artistLine, album.releaseYear > 0 ? String(album.releaseYear) : ""].filter { !$0.isEmpty }.joined(separator: " · "))
                    }
                }
                .font(.footnote).foregroundStyle(tinted ? accent.secondary : Theme.dim)
            }
            .frame(width: width, alignment: .leading)
        }
        .buttonStyle(PressStyle())
        .accessibilityLabel("\(album.name) by \(album.artistLine)")
        .greyed(app.greyed(album: album.id))
    }
}

/// "Lead · 2020" on one line: the lead truncates and " · 2020" stays whole.
struct LeadYear: View {
    let text: String
    var body: some View {
        if let r = text.range(of: " · ", options: .backwards), text[r.upperBound...].allSatisfy(\.isNumber) {
            HStack(spacing: 0) {
                Text(text[..<r.lowerBound]).lineLimit(1)
                Text(text[r.lowerBound...]).lineLimit(1).fixedSize()
            }
        } else {
            Text(text).lineLimit(1)
        }
    }
}

/// Section header: title with a dim qualifier.
struct SectionTitle: View {
    let title: String
    var detail: String? = nil
    /// HIG metrics (the hub): Title 2 (22/28 bold), 15pt detail, 12pt gap.
    var hig = false
    var body: some View {
        HStack(alignment: .firstTextBaseline) {
            Text(title).font(hig ? .title2.weight(.bold) : .title3.weight(.semibold)).tracking(-0.2)
            Spacer()
            if let detail { Text(detail).font(.system(size: hig ? 15 : 14)).foregroundStyle(Theme.dim) }
        }
        .padding(.bottom, hig ? 12 : 16)
    }
}

/// Horizontal rail of album cards that runs to the screen edges.
struct AlbumRail: View {
    let albums: [Album]
    var small = false
    /// The page's side margin, which the rail bleeds past. The hub uses HIG metrics:
    /// 16pt margins, 12pt gaps, 171pt large cards.
    var margin: CGFloat = 24
    var tinted = false
    var subtitle: ((Album) -> String)? = nil
    var body: some View {
        let hig = margin == 16
        ScrollView(.horizontal, showsIndicators: false) {
            LazyHStack(alignment: .top, spacing: hig ? 12 : 18) {
                ForEach(albums) { a in AlbumCard(album: a, width: small ? 132 : (hig ? 171 : 168), subtitle: subtitle?(a), tinted: tinted) }
            }
            .scrollTargetLayout()
            .padding(.horizontal, margin)
            // Room for the cards' shadows, which the scroll view would otherwise clip to a hard edge.
            .padding(.vertical, 20)
        }
        .scrollTargetBehavior(.viewAligned)
        .padding(.horizontal, -margin)
        .padding(.vertical, -20)
    }
}

struct ArtistRow: View {
    @Environment(AppModel.self) private var app
    let id: String
    let name: Text
    let plainName: String
    let detail: String?

    var body: some View {
        Button { app.nav.path.append(Route.artist(id, plainName)) } label: {
            HStack(spacing: 14) {
                Cover(url: app.api?.url(app.catalog.artistCover(id)?.small), circle: true).frame(width: 52, height: 52)
                VStack(alignment: .leading, spacing: 1) {
                    name.font(.headline).lineLimit(1)
                    if let detail { Text(detail).font(.footnote).foregroundStyle(Theme.dim) }
                }
                Spacer(minLength: 0)
            }
            .frame(minHeight: 72)
            .overlay(alignment: .bottom) { Theme.line.frame(height: 1) }
        }
        .buttonStyle(RowStyle())
    }
}

/// A track with its own cover (search results, playlists).
struct CoverTrackRow: View {
    @Environment(AppModel.self) private var app
    @Environment(Player.self) private var player
    @Environment(Accent.self) private var accent
    let track: Track
    var title: Text? = nil
    var detail: Text? = nil
    var showDuration = false
    let action: () -> Void

    var body: some View {
        let on = player.current?.track.id == track.id
        Button(action: action) {
            HStack(spacing: 14) {
                Cover(url: app.api?.url(app.catalog.artwork(track.album.id)?.small), radius: 10).frame(width: 46, height: 46)
                    .overlay { if on { ArtPlayingBars(radius: 10) } }
                VStack(alignment: .leading, spacing: 1) {
                    (title ?? Text(track.title)).font(.callout.weight(.semibold)).lineLimit(1)
                        .foregroundStyle(on ? accent.playingText : Theme.fg)
                    (detail ?? Text("\(track.artistLine) · \(track.album.name)")).font(.footnote).foregroundStyle(Theme.dim).lineLimit(1)
                }
                Spacer(minLength: 0)
                if showDuration {
                    Text(fmt(Double(track.durationInSeconds))).font(.footnote).monospacedDigit().foregroundStyle(Theme.dim)
                }
            }
            .frame(minHeight: 62)
            .overlay(alignment: .bottom) { Theme.line.frame(height: 1) }
        }
        .buttonStyle(RowStyle())
    }
}

/// A numbered track row (album sleeve, up next). The playing track shows equaliser bars instead of its number.
struct NumberedRow: View {
    @Environment(Player.self) private var player
    @Environment(Accent.self) private var accent
    let number: Int
    let title: String
    let subtitle: String?
    let duration: Int?
    let playing: Bool
    var played = false
    var compact = false
    let action: () -> Void

    var body: some View {
        Button(action: action) {
            HStack(spacing: 14) {
                Group {
                    if playing { EqBars(paused: player.paused) } else { Text("\(number)") }
                }
                .font(.caption).monospacedDigit().foregroundStyle(Theme.dim)
                .frame(width: 20, alignment: .trailing)
                VStack(alignment: .leading, spacing: 1) {
                    Text(title).font(.callout.weight(playing ? .semibold : .regular))
                        .foregroundStyle(playing ? accent.litText : Theme.fg)
                    if let subtitle { Text(subtitle).font(.footnote).foregroundStyle(Theme.dim) }
                }
                .frame(maxWidth: .infinity, alignment: .leading)
                .multilineTextAlignment(.leading)
                if let duration {
                    Text(fmt(Double(duration))).font(.footnote).monospacedDigit().foregroundStyle(Theme.dim)
                }
            }
            .padding(.vertical, 6)
            .frame(minHeight: compact ? 46 : 54)
            .overlay(alignment: .bottom) { Theme.line.frame(height: 1) }
            .opacity(played ? 0.45 : 1)
        }
        .buttonStyle(RowStyle())
    }
}

/// Track change text: when `value` changes, the old content fades out (120 ms, ease-in), then the new fades in
/// (180 ms, ease-out). `lift` moves the old up and brings the new in from below (the compact bar).
/// Reduce Motion: a 200 ms crossfade. Runs on keyframes, which keep their own clock: withAnimation here
/// completed at once (traced: "out done" 11 ms after the change), so the new title snapped in.
struct SwapFade<Value: Equatable, Content: View>: View {
    let value: Value
    var lift: CGFloat = 0
    @ViewBuilder let content: (Value) -> Content
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    /// What was showing before the last change, and what it changed to, set together with the time of the change.
    @State private var previous: Value?
    @State private var current: Value?
    @State private var changedAt = Date.distantPast
    @State private var fading = false

    var body: some View {
        let value = current ?? self.value
        let lift = reduceMotion ? 0 : self.lift
        // Computed from the time of the change, so a view that wasn't being drawn shows its resting state.
        TimelineView(.animation(paused: !fading)) { ctx in
            let t = ctx.date.timeIntervalSince(changedAt)
            if reduceMotion {
                // Reduce Motion: a 200 ms crossfade, old and new overlapping.
                let x = min(1, max(0, t / 0.2)), cross = x * x * (3 - 2 * x)
                ZStack(alignment: .topLeading) {
                    if let previous, cross < 1 { content(previous).opacity(1 - cross).accessibilityHidden(true) }
                    content(value).opacity(cross)
                }
            } else if t < 0.12, let previous {
                // Out: 120 ms ease-in, lifting by `lift`.
                let x = t / 0.12, e = x * x
                content(previous).opacity(1 - e).offset(y: -lift * e)
            } else {
                // In: 180 ms ease-out, from `lift` below.
                let x = min(1, max(0, (t - 0.12) / 0.18)), e = 1 - (1 - x) * (1 - x)
                content(value).opacity(e).offset(y: lift * (1 - e))
            }
        }
        .onChange(of: self.value) { old, new in
            previous = old; current = new; changedAt = Date(); fading = true
            Task { try? await Task.sleep(for: .milliseconds(350)); if Date().timeIntervalSince(changedAt) >= 0.35 { fading = false } }
        }
    }
}

/// A 270° arc in a 20pt box (15pt across, 1.83pt line, round cap, 90%), in the text colour, turning once a second.
struct ArcSpinner: View {
    @State private var turning = false
    var body: some View {
        // Radius 9 and stroke 2.2 on a 24 grid, drawn at 20pt: a 15pt arc with a 1.83pt line.
        Circle().trim(from: 0, to: 0.75)
            .stroke(style: StrokeStyle(lineWidth: 1.83, lineCap: .round))
            .frame(width: 15, height: 15)
            .opacity(0.9)
            .frame(width: 20, height: 20)
            .rotationEffect(.degrees(turning ? 360 : 0))
            .animation(.linear(duration: 1).repeatForever(autoreverses: false), value: turning)
            .onAppear { turning = true }
            .accessibilityHidden(true)
    }
}

/// "Show more" under More like this. Centred, 44pt, at least 132 wide, glass; while
/// the next tracks load it shows a spinner and "Loading", at the same size, and can't be pressed.
struct ShowMorePill: View {
    @Environment(\.colorScheme) private var scheme
    var loading = false
    let action: () -> Void
    var body: some View {
        let light = scheme == .light
        Button(action: action) {
            HStack(spacing: 8) {
                if loading { ArcSpinner() }
                Text(loading ? "Loading" : "Show more").font(.headline)
            }
            .foregroundStyle(light ? Color(UIColor(hex: 0x111821)) : Color(UIColor(hex: 0xEEF2F6)))
            .padding(.horizontal, 22).frame(minWidth: 132, minHeight: 44)
            .background(Capsule().fill(light ? Color(UIColor(hex: 0x111821)).opacity(0.084) : Color.white.opacity(0.12)))
            .contentShape(Capsule())
        }
        .buttonStyle(PressStyle())
        .disabled(loading)
        .frame(maxWidth: .infinity)
        .padding(.top, 16)
        .accessibilityLabel(loading ? "Loading more tracks like this" : "Show more tracks like this")
    }
}

/// Three coral bars bouncing out of phase; they hold still while paused.
struct EqBars: View {
    @Environment(Accent.self) private var accent
    let paused: Bool
    var color: Color? = nil
    var body: some View {
        TimelineView(.animation(paused: paused)) { tl in
            let t = tl.date.timeIntervalSinceReferenceDate
            HStack(alignment: .bottom, spacing: 2) {
                ForEach(0..<3) { i in
                    let phase = (t / 1.1 + Double(i) * 0.25) * 2 * .pi
                    // Paused: all three rest low (scaleY .35).
                    RoundedRectangle(cornerRadius: 1).fill(color ?? accent.coral)
                        .frame(width: 3, height: paused ? 14 * 0.35 : 14 * (0.65 - 0.35 * cos(phase)))
                }
            }
            .frame(width: 20, height: 14, alignment: .bottomTrailing)
        }
        .accessibilityLabel(paused ? "Paused" : "Playing")
    }
}

/// The playing track on an artwork row: a 50% dark scrim over the cover and three white bars (3pt wide,
/// up to 7/13/10pt), moving while it plays, so "playing" doesn't rest on the accent colour alone.
struct ArtPlayingBars: View {
    @Environment(Player.self) private var player
    let radius: CGFloat
    private let tops: [CGFloat] = [7, 13, 10]
    var body: some View {
        let paused = player.paused
        RoundedRectangle(cornerRadius: radius, style: .continuous).fill(.black.opacity(0.5))
            .overlay {
                TimelineView(.animation(paused: paused)) { tl in
                    let t = tl.date.timeIntervalSinceReferenceDate
                    HStack(alignment: .bottom, spacing: 2) {
                        ForEach(0..<3) { i in
                            let phase = (t / 1.1 + Double(i) * 0.25) * 2 * .pi
                            RoundedRectangle(cornerRadius: 1).fill(.white)
                                .frame(width: 3, height: paused ? tops[i] * 0.5 : tops[i] * (0.65 - 0.35 * cos(phase)))
                        }
                    }
                    .frame(height: 13, alignment: .bottom)
                }
            }
            .accessibilityHidden(true)
    }
}

/// The large coral play button.
struct CoralButton: View {
    @Environment(Accent.self) private var accent
    let symbol: String
    var size: CGFloat = 60
    var iconSize: CGFloat = 24
    let label: String
    let action: () -> Void
    var body: some View {
        Button(action: action) {
            Image(systemName: symbol).font(.system(size: iconSize, weight: .bold))
                .foregroundStyle(Theme.onCoral)
                .frame(width: size, height: size)
                .background(Circle().fill(accent.coral))
                .shadow(color: accent.coralGlow, radius: 15, y: 10)
        }
        .buttonStyle(IconButtonStyle())
        .accessibilityLabel(label)
    }
}

struct IconButton: View {
    let symbol: String
    var size: CGFloat = 20
    var weight: Font.Weight = .regular
    /// The mini player uses 40pt buttons.
    var box: CGFloat = 44
    let label: String
    let action: () -> Void
    var body: some View {
        Button(action: action) {
            Image(systemName: symbol).font(.system(size: size, weight: weight)).frame(width: box, height: box)
        }
        .buttonStyle(IconButtonStyle())
        .accessibilityLabel(label)
    }
}

/// Back button floating over cover art.
struct FloatingBack: View {
    @Environment(AppModel.self) private var app
    var overArt = true
    var body: some View {
        Button { if !app.nav.path.isEmpty { app.nav.path.removeLast() } } label: {
            Image(systemName: "chevron.left").font(.system(size: 19, weight: .medium))
                .foregroundStyle(overArt ? Theme.onArt : Theme.fg)
                .frame(width: 44, height: 44)
                .background(Circle().fill(.ultraThinMaterial))
                .background(Circle().fill(overArt ? Color.black.opacity(0.28) : Theme.glass))
        }
        .buttonStyle(IconButtonStyle())
        .accessibilityLabel("Back")
        .padding(.leading, 12)
        .padding(.top, 10)
    }
}

/// Emphasises the matching part of a search result in the accent colour.
func highlight(_ text: String, _ term: String, _ color: Color) -> Text {
    guard !term.isEmpty, let r = text.range(of: term, options: [.caseInsensitive, .diacriticInsensitive]) else { return Text(text) }
    var a = AttributedString(text)
    // By the attribute's type: the `.foregroundColor` key path is not Sendable.
    if let ar = Range(r, in: a) { a[ar][AttributeScopes.SwiftUIAttributes.ForegroundColorAttribute.self] = color }
    return Text(a)
}

/// Album card shadow: 0 8px 20px, black .3 in dark, ink .18 in light.
struct CardShadow: ViewModifier {
    @Environment(\.colorScheme) private var scheme
    var enabled = true
    func body(content: Content) -> some View {
        content.shadow(color: !enabled ? .clear : scheme == .light ? Color(red: 17 / 255, green: 24 / 255, blue: 33 / 255).opacity(0.18) : .black.opacity(0.3), radius: 10, y: 8)
    }
}

/// A small glass pill button (Skip, Try again): 32pt high, 15pt semibold.
struct PillButton: View {
    @Environment(\.colorScheme) private var scheme
    let title: String
    /// A glyph from the asset catalog before the title.
    var image: String? = nil
    @ScaledMetric(relativeTo: .subheadline) private var glyph: CGFloat = 16
    let action: () -> Void
    var body: some View {
        Button(action: action) {
            HStack(spacing: 6) {
                if let image { Image(image).resizable().renderingMode(.template).scaledToFit().frame(width: glyph, height: glyph) }
                Text(title).font(.subheadline.weight(.semibold)).lineLimit(1)
            }
                .foregroundStyle(Theme.fg)
                .padding(.horizontal, 14).padding(.vertical, 4).frame(minHeight: 32)
                .background(Capsule().fill(PagePill.fill(scheme == .light)))
                .overlay(Capsule().strokeBorder(LinearGradient(colors: [Color.white.opacity(scheme == .light ? 0.6 : 0.18), .clear], startPoint: .top, endPoint: .center), lineWidth: 1))
                .frame(minHeight: 44)
                .contentShape(Rectangle())
        }
        .buttonStyle(PressStyle())
    }
}

/// A More like this tap: a copy of a cover flying from one frame to another (450 ms, cubic-bezier(.32,.72,0,1)),
/// done with Core Animation so it runs on the render server whatever the main thread is doing. Fill the space the
/// frames were measured in.
struct CoverFlight: UIViewRepresentable {
    struct Request: Equatable {
        let id = UUID()
        let image: UIImage
        let from: CGRect
        let to: CGRect
    }
    let request: Request?
    let landed: () -> Void

    func makeUIView(context: Context) -> UIView {
        let v = UIView()
        v.isUserInteractionEnabled = false
        v.backgroundColor = .clear
        return v
    }

    func updateUIView(_ v: UIView, context: Context) {
        guard let r = request, context.coordinator.flying != r.id else { return }
        context.coordinator.flying = r.id
        // The copy carries a 0 8 24 rgba(0,0,0,.35) shadow, on a holder (the image clips).
        let copy = UIView(frame: r.from)
        copy.layer.shadowColor = UIColor.black.cgColor
        copy.layer.shadowOpacity = 0.35
        copy.layer.shadowRadius = 12
        copy.layer.shadowOffset = CGSize(width: 0, height: 8)
        let image = UIImageView(image: r.image)
        image.contentMode = .scaleAspectFill
        image.clipsToBounds = true
        image.layer.cornerRadius = 8
        image.layer.cornerCurve = .continuous
        image.frame = copy.bounds
        image.autoresizingMask = [.flexibleWidth, .flexibleHeight]
        copy.addSubview(image)
        v.addSubview(copy)
        let anim = UIViewPropertyAnimator(duration: 0.45, timingParameters: UICubicTimingParameters(
            controlPoint1: CGPoint(x: 0.32, y: 0.72), controlPoint2: CGPoint(x: 0, y: 1)))
        anim.addAnimations { copy.frame = r.to }
        anim.addCompletion { _ in
            landed()
            // Give the bar a frame to show the new cover under the copy before it goes.
            DispatchQueue.main.async { copy.removeFromSuperview() }
        }
        anim.startAnimation()
        CATransaction.flush()
    }

    func makeCoordinator() -> Coordinator { Coordinator() }
    final class Coordinator { var flying: UUID? }
}
