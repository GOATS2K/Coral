import SwiftUI
import UIKit

/// Navigation bar: back button carrying the previous page's title (in the accent), an optional inline
/// title, and More options or page controls. Frosted with a hairline once content is under it.
struct PageBar<Trailing: View>: View {
    /// The bar's height under the status bar.
    static var height: CGFloat { 44 }
    @Environment(AppModel.self) private var app
    @Environment(\.tabSection) private var section
    @Environment(Accent.self) private var accent
    @Environment(\.colorScheme) private var scheme
    @Environment(\.dynamicTypeSize) private var typeSize
    let back: String
    let title: String?
    let frosted: Bool
    let trailing: Trailing
    @State private var backWidth: CGFloat = 0
    @State private var trailingWidth: CGFloat = 0
    @State private var titleWidth: CGFloat = 0
    @State private var barWidth: CGFloat = 0
    /// The back label is shown in full when it fits. With an inline title, it gets what the centred title
    /// leaves free, and at least 110pt.
    private var leadingWidth: CGFloat {
        guard title != nil else { return 30 + backWidth }
        if chevronOnly { return 44 }
        return min(max(110, (barWidth - 16 - titleWidth) / 2 - 4), 30 + backWidth)
    }

    /// At the accessibility sizes the bar has room for the title only.
    private var chevronOnly: Bool { title != nil && typeSize.isAccessibilitySize }

    init(back: String, title: String?, frosted: Bool, @ViewBuilder menu: () -> some View) where Trailing == AnyView {
        self.back = back; self.title = title; self.frosted = frosted
        let items = menu()
        trailing = AnyView(Menu { items } label: {
            Image(systemName: "ellipsis").font(.system(size: 19, weight: .medium)).frame(width: 44, height: 44)
        }
        .tint(Theme.fg)
        .accessibilityLabel("More options"))
    }

    init(back: String, title: String?, frosted: Bool, @ViewBuilder trailing: () -> Trailing) {
        self.back = back; self.title = title; self.frosted = frosted; self.trailing = trailing()
    }

    var body: some View {
        let light = scheme == .light
        // The inline title is centred on the screen, clear of the wider of the back button and the trailing controls.
        ZStack {
            Text(title ?? "").font(.headline).lineLimit(1)
                // With no title the back label can be wider than half the bar; padding by it would widen the page.
                .padding(.horizontal, title == nil ? 0 : max(leadingWidth, trailingWidth) + 4)
                .background {
                    Text(title ?? "").font(.headline).fixedSize().hidden()
                        .onGeometryChange(for: CGFloat.self) { $0.size.width } action: { titleWidth = $0 }
                }
                .accessibilityAddTraits(.isHeader).accessibilityHidden(title == nil)
            HStack(spacing: 0) {
                Button { let stack = app.nav.stacks[section]!; if !stack.routes.isEmpty { stack.routes.removeLast() } } label: {
                    HStack(spacing: 0) {
                        Image(systemName: "chevron.left").font(.system(size: 19, weight: .medium)).frame(width: 30, height: 44)
                            // Alone, it still has a 44pt wide target.
                            .frame(width: chevronOnly ? 44 : 30, alignment: .leading)
                        if !chevronOnly { Text(back).font(.body).lineLimit(1) }
                    }
                    // Tracks, Recently played: the back label in the page's text colour.
                    .foregroundStyle(Theme.fg)
                    // As wide as the label; it truncates only when the trailing controls need the room.
                    .frame(maxWidth: leadingWidth, alignment: .leading)
                    .background(alignment: .leading) {
                        Text(back).font(.body).fixedSize().hidden()
                            .onGeometryChange(for: CGFloat.self) { $0.size.width } action: { backWidth = $0 }
                    }
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .accessibilityLabel("Back to \(back)")
                Spacer(minLength: 0)
                HStack(spacing: 0) { trailing }.foregroundStyle(Theme.fg)
                    .onGeometryChange(for: CGFloat.self) { $0.size.width } action: { trailingWidth = $0 }
            }
        }
        .padding(.horizontal, 8)
        .frame(height: 44)
        .frame(maxWidth: .infinity)
        .onGeometryChange(for: CGFloat.self) { $0.size.width } action: { barWidth = $0 }
        .background {
            if frosted {
                Rectangle().fill(.ultraThinMaterial)
                    .overlay(light ? Color(UIColor(hex: 0xE3E9EF)).opacity(0.6) : Color(UIColor(hex: 0x0F1318)).opacity(0.55))
                    .overlay(alignment: .bottom) { (light ? Color(UIColor(hex: 0x111821)).opacity(0.12) : Color.white.opacity(0.14)).frame(height: 0.5) }
                    .ignoresSafeArea(edges: .top)
                    .transition(.opacity)
            }
        }
    }
}

extension View {
    /// The panel under a cover can't be pulled down off the art: pulling past the top holds the content still.
    func pinnedAtTop() -> some View {
        visualEffect { content, proxy in
            content.offset(y: -max(0, proxy.frame(in: .scrollView(axis: .vertical)).minY))
        }
    }
}

/// Title 2 section header (22/28 bold) with an optional "See all ›".
struct PageSectionHeader: View {
    @Environment(Accent.self) private var accent
    let title: String
    var seeAll: (() -> Void)? = nil
    var body: some View {
        HStack {
            Text(title).font(.title2.weight(.bold)).tracking(-0.22).accessibilityAddTraits(.isHeader)
            Spacer()
            if let seeAll {
                Button(action: seeAll) {
                    HStack(spacing: 2) {
                        Text("See all")
                        Image(systemName: "chevron.right").font(.system(size: 12, weight: .semibold))
                    }
                    .font(.system(size: 15)).foregroundStyle(accent.secondary)
                    .frame(minHeight: 44).padding(.leading, 12).contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                // The 44pt target overflows the 28pt header row, so the title sits where it would
                // without the link.
                .padding(.vertical, -8)
                .accessibilityLabel("See all \(title)")
            }
        }
        .padding(.vertical, 4).frame(minHeight: 28)
        .padding(.bottom, 12)
    }
}

/// Play in the accent, Shuffle in glass; 44pt pills, 17pt semibold.
struct PlayShuffle: View {
    @Environment(\.colorScheme) private var scheme
    @Environment(Player.self) private var player
    let name: String
    /// On the page the queue was started from, Play shows Pause while playing and resumes in place while paused.
    var context: PlaybackContext? = nil
    let play: () -> Void
    let shuffle: () -> Void
    /// Two equal pills across the page.
    var fill = false
    /// Shuffle under Play. Nil: at the accessibility sizes.
    var stacked: Bool?
    var body: some View {
        let light = scheme == .light
        LargeTextStack(spacing: fill ? 12 : 8, stacked: stacked) {
            // A More like this pick or autoplay isn't this page's playback any more.
            let here = context != nil && player.context == context && player.current != nil && player.current?.auto != true
            let pause = here && !player.paused
            PlayPill(name: name, pause: pause, fill: fill) { here ? player.toggle() : play() }
            Button(action: shuffle) {
                HStack(spacing: 8) { Image(systemName: "shuffle").font(.subheadline.weight(.medium)); Text("Shuffle").lineLimit(1).minimumScaleFactor(0.7) }
                    .frame(maxWidth: fill ? .infinity : nil)
                    .foregroundStyle(Theme.fg)
                    .modifier(PagePill())
                    .background(Capsule().fill(PagePill.fill(light)))
                    .overlay(Capsule().strokeBorder(PagePill.sheen(light), lineWidth: 1))
            }
            .buttonStyle(PressStyle())
            .accessibilityLabel("Shuffle \(name)")
        }
    }
}

/// Play (or Pause) in the accent.
struct PlayPill: View {
    @Environment(Accent.self) private var accent
    @Environment(\.colorScheme) private var scheme
    let name: String
    let pause: Bool
    var fill = false
    let action: () -> Void
    var body: some View {
        Button(action: action) {
            HStack(spacing: 8) {
                Image(systemName: pause ? "pause.fill" : "play.fill").font(.footnote)
                Text(pause ? "Pause" : "Play").lineLimit(1).minimumScaleFactor(0.7)
            }
            .frame(maxWidth: fill ? .infinity : nil)
            .foregroundStyle(scheme == .light ? Color.white : Theme.onCoral)
            .modifier(PagePill())
            .background(Capsule().fill(accent.pageCoral).shadow(color: accent.pageCoralGlow, radius: 9, y: 6))
        }
        .buttonStyle(PressStyle())
        .accessibilityLabel("\(pause ? "Pause" : "Play") \(name)")
    }
}

struct PagePill: ViewModifier {
    func body(content: Content) -> some View {
        content.font(.headline)
            .padding(.leading, 16).padding(.trailing, 20).padding(.vertical, 6).frame(minHeight: 44)
    }
    /// On dark, white .13 over an rgba(10,12,16,.20) layer, so text passes over a bright Wash.
    /// The two layers flattened into one: alpha 1 − .87 × .8 = .304, colour (.13 × 255 + .174 × ink) / .304.
    static let darkGlass = Color(red: 114.8 / 255, green: 115.9 / 255, blue: 118.2 / 255).opacity(0.304)
    /// Glass pill: white .13 (over the dark layer) on dark, ink .07 on light.
    static func fill(_ light: Bool) -> Color {
        light ? Color(red: 17 / 255, green: 24 / 255, blue: 33 / 255).opacity(0.07) : darkGlass
    }
    /// Settings' Done and the Queue's Shuffle/Clear: white .13 (over the dark layer) on dark, ink .091 on light.
    static func glass(_ light: Bool) -> Color {
        light ? Color(red: 17 / 255, green: 24 / 255, blue: 33 / 255).opacity(0.091) : darkGlass
    }
    /// Their lit edge: white .18 on dark, white .8 on light.
    static func glassEdge(_ light: Bool) -> LinearGradient {
        LinearGradient(colors: [Color.white.opacity(light ? 0.8 : 0.18), .clear], startPoint: .top, endPoint: .center)
    }
    /// The lit top edge.
    static func sheen(_ light: Bool, hidden: Bool = false) -> LinearGradient {
        LinearGradient(colors: [Color.white.opacity(hidden ? 0 : light ? 0.6 : 0.18), .clear], startPoint: .top, endPoint: .center)
    }
}

struct FavouriteButton: View {
    @Environment(Accent.self) private var accent
    let on: Bool
    let name: String
    let toggle: (Bool) -> Void
    var body: some View {
        Button { toggle(on) } label: {
            Image(systemName: on ? "heart.fill" : "heart").font(.system(size: 15, weight: .medium))
                .foregroundStyle(on ? accent.pageCoral : Theme.fg).frame(width: 44, height: 44)
        }
        .buttonStyle(IconButtonStyle())
        .accessibilityLabel(on ? "Remove \(name) from favourites" : "Add \(name) to favourites")
    }
}

/// Scrim over the top of full-bleed art: 170pt, rgba(8,10,14) at .66 / .46 / .18 / 0.
struct ArtScrim: View {
    @Environment(\.colorScheme) private var scheme
    var body: some View {
        if scheme == .light {
            // Light mode: a soft scrim so the light status bar reads on any cover.
            LinearGradient(stops: [.init(color: .black.opacity(0.42), location: 0), .init(color: .black.opacity(0.18), location: 0.5),
                                   .init(color: .black.opacity(0), location: 1)], startPoint: .top, endPoint: .bottom)
                .frame(height: 120).allowsHitTesting(false)
        } else {
            dark
        }
    }
    private var dark: some View {
        let c = Color(red: 8 / 255, green: 10 / 255, blue: 14 / 255)
        return LinearGradient(stops: [.init(color: c.opacity(0.66), location: 0), .init(color: c.opacity(0.46), location: 0.32),
                                      .init(color: c.opacity(0.18), location: 0.66), .init(color: c.opacity(0), location: 1)],
                              startPoint: .top, endPoint: .bottom)
            .frame(height: 170)
            .allowsHitTesting(false)
    }
}

/// Content fades into the ground behind the mini player and tab bar.
struct BottomScrim: View {
    @Environment(\.colorScheme) private var scheme
    var body: some View {
        let g = scheme == .light ? Color(UIColor(hex: 0xE3E9EF)) : Color(UIColor(hex: 0x0F1318))
        LinearGradient(stops: [.init(color: g.opacity(0), location: 0), .init(color: g.opacity(0.7), location: 0.55),
                               .init(color: g.opacity(0.9), location: 1)], startPoint: .top, endPoint: .bottom)
            .frame(height: 190)
            .ignoresSafeArea(edges: .bottom)
            .allowsHitTesting(false)
            .accessibilityHidden(true)
    }
}

/// Task 105: a page couldn't reach the server (or not in time) and shows what's on the phone under this.
/// The page error's type: 15pt subheadline in the cover-tinted secondary, then Try again. VoiceOver hears it once as
/// a status when it appears.
struct LoadFailedNotice: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    let retry: () -> Void

    var body: some View {
        let text = "Couldn’t reach \(app.serverHost)."
        VStack(alignment: .leading, spacing: 14) {
            Text(text).font(.subheadline).lineSpacing(2).foregroundStyle(accent.secondary)
                .fixedSize(horizontal: false, vertical: true)
            // The pill sits 14pt under the text and 16pt over the rows; its 44pt touch area stays.
            PillButton(title: "Try again", action: retry).padding(.vertical, -6)
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .accessibilityElement(children: .contain)
        .onAppear { UIAccessibility.post(notification: .announcement, argument: text) }
    }
}

struct PageError: View {
    @Environment(Accent.self) private var accent
    let message: String
    let retry: () -> Void
    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text(message).font(.subheadline).lineSpacing(2).foregroundStyle(accent.secondary)
                .fixedSize(horizontal: false, vertical: true)
            PillButton(title: "Try again", action: retry)
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .accessibilityElement(children: .contain)
    }
}

/// The art as the panel covers it: darkened in dark mode (brightness .15), faded into the
/// ground in light mode (opacity .25).
struct ArtCover: View {
    @Environment(\.colorScheme) private var scheme
    let progress: CGFloat
    var body: some View {
        Group {
            if scheme == .light {
                ZStack { Color.black.opacity(0.1 * min(1, progress * 4)); Theme.ground.opacity(min(0.75, progress)) }
            } else {
                Color.black.opacity(min(0.85, progress))
            }
        }
        .allowsHitTesting(false)
    }
}
