import SwiftUI

/// The small pill at the top of a page: "Offline" (tap for what it means) or, briefly, "Back online".
struct OfflinePill: View {
    /// VoiceOver's label while offline, where the page needs more than "Offline".
    var label: String? = nil
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    @Environment(\.colorScheme) private var scheme

    var body: some View {
        if app.reachability.offline || app.reachability.backOnline {
            Button { if app.reachability.offline { withAnimation(Theme.ease) { app.nav.offlineInfo = true } } } label: {
                HStack(spacing: 6) {
                    Image(systemName: app.reachability.offline ? "icloud.slash" : "icloud").font(.system(size: 13, weight: .semibold))
                    Text(app.reachability.offline ? "Offline" : "Back online").font(.footnote.weight(.semibold))
                }
                .foregroundStyle(app.reachability.offline ? Theme.fg : accent.lit)
                .padding(.horizontal, 10).padding(.vertical, 4).frame(minHeight: 28)
                .background(Capsule().fill(.ultraThinMaterial))
                .overlay(Capsule().strokeBorder(PagePill.glassEdge(scheme == .light), lineWidth: 1))
                .frame(height: 44).contentShape(Rectangle())
            }
            .buttonStyle(PressStyle())
            .accessibilityLabel(app.reachability.offline ? label ?? "Offline" : "Back online")
            .accessibilityHint(app.reachability.offline ? (label == nil ? "What offline means" : "More about offline") : "")
            .transition(.opacity)
        }
    }
}

/// What offline means, with Downloads and Try again: a glass card under the pill, the page dimmed.
/// Drawn over the whole app (a popover inside the hub's paging scroll view reset its page).
struct OfflineInfo: View {
    @Environment(AppModel.self) private var app
    @Environment(\.colorScheme) private var scheme
    @State private var trying = false

    private func close() { withAnimation(Theme.ease) { app.nav.offlineInfo = false } }

    var body: some View {
        if app.nav.offlineInfo {
            ZStack(alignment: .topLeading) {
                Color.black.opacity(0.35).ignoresSafeArea().onTapGesture { close() }.accessibilityHidden(true)
                FittedScroll { card }.padding(.top, 50).padding(.horizontal, 10)
            }
            .transition(.opacity)
            .onChange(of: app.reachability.offline) { _, off in if !off { close() } }
        }
    }

    private var card: some View {
        VStack(alignment: .leading, spacing: 6) {
            Label("Can’t reach \(app.serverHost)", systemImage: "icloud.slash").font(.headline).fixedSize(horizontal: false, vertical: true)
            Text("Only downloaded music plays until Coral reaches the server.")
                .font(.subheadline).foregroundStyle(Theme.dim).fixedSize(horizontal: false, vertical: true)
            LargeTextStack {
                // Downloads opens the downloads page itself.
                Button { close(); app.nav.settingsOpensDownloads = true; app.nav.accountOpen = true } label: { pill("Downloads") }
                Button {
                    trying = true
                    Task { await app.reachability.checkServer(); trying = false; if !app.reachability.offline { close() } }
                } label: { pill(trying ? "Trying…" : "Try again") }
                .disabled(trying)
            }
            .buttonStyle(PressStyle())
            .padding(.top, 8)
        }
        .padding(16)
        .frame(maxWidth: 360, alignment: .leading)
        .background(RoundedRectangle(cornerRadius: 22, style: .continuous).fill(.regularMaterial))
        .overlay(RoundedRectangle(cornerRadius: 22, style: .continuous).strokeBorder(Theme.edge, lineWidth: 1))
        .accessibilityElement(children: .contain)
        .accessibilityAddTraits(.isModal)
    }

    private func pill(_ s: String) -> some View {
        Text(s).font(.subheadline.weight(.semibold)).foregroundStyle(Theme.fg)
            .frame(maxWidth: .infinity).padding(.vertical, 4).frame(minHeight: 40)
            .background(Capsule().fill(PagePill.glass(scheme == .light)))
    }
}

/// How long a passing notice (the toast, the queue notice, the Play on banner) stays before it goes.
enum NoticeStay {
    /// Waits `time`. In a UI test (UITestProbe.noticesStay) it waits until the notice is closed or the next one comes:
    /// both end the notice's task.
    static func wait(_ time: Duration) async {
        #if DEBUG
        let time = await UITestProbe.noticesStay ? .seconds(24 * 60 * 60) : time
        #endif
        try? await Task.sleep(for: time)
    }
}

/// A banner: .lg glass, radius 20, 16pt from the sides, its bottom edge 180pt up the screen (above
/// the mini player and tab bar), gone after three seconds.
struct ToastView: View {
    @Environment(AppModel.self) private var app
    var body: some View {
        if let t = app.nav.toast {
            HStack(spacing: 12) {
                Image(systemName: t.symbol).font(.system(size: 22)).foregroundStyle(Theme.fg)
                VStack(alignment: .leading, spacing: 1) {
                    if let suffix = t.suffix {
                        FittedTitle(subject: t.title, suffix: suffix)
                    } else {
                        Text(t.title).font(.subheadline.weight(.semibold)).lineLimit(1)
                    }
                    if let d = t.detail { Text(d).font(.footnote).foregroundStyle(Theme.accessoryDim).lineLimit(t.suffix == nil ? nil : 1) }
                }
                // The text column fills the banner (flex-grow), so lines wrap at its full width.
                .frame(maxWidth: .infinity, alignment: .leading)
                .layoutPriority(1)
            }
            .padding(.horizontal, 14).padding(.vertical, 12)
            .background(LgGlass(shape: RoundedRectangle(cornerRadius: 20, style: .continuous)))
            .padding(.horizontal, 16)
            .transition(.move(edge: .bottom).combined(with: .opacity))
            .task(id: t.id) {
                UIAccessibility.post(notification: .announcement, argument: [t.title, t.detail].compactMap { $0 }.joined(separator: ". "))
                await NoticeStay.wait(.seconds(3))
                if app.nav.toast?.id == t.id { withAnimation(Theme.ease) { app.nav.toast = nil } }
            }
            .onTapGesture { withAnimation(Theme.ease) { app.nav.toast = nil } }
        }
    }
}

/// A 44pt glass pill centred above the mini player: the track's round thumb, the action,
/// a hairline and Undo in the accent. Gone after four seconds.
struct QueueNoticeView: View {
    @Environment(AppModel.self) private var app
    @Environment(Player.self) private var player
    @Environment(Accent.self) private var accent
    @Environment(\.colorScheme) private var scheme

    var body: some View {
        if let n = app.nav.queueNotice {
            HStack(spacing: 10) {
                if n.cover { Cover(url: app.api?.url(n.artwork?.small), radius: 16).frame(width: 32, height: 32).clipShape(Circle()) }
                // Long playlist names truncate past ~220pt. The hidden-track notice's line is whole.
                Text(n.text).font(.subheadline.weight(.semibold)).lineLimit(1)
                    .frame(maxWidth: n.wide ? nil : 220, alignment: .leading)
                    .fixedSize(horizontal: n.wide, vertical: true)
                if n.undo != nil || n.undoPlaylist != nil || n.undoRecommend != nil || n.tracklist != nil {
                    (scheme == .light ? Color(UIColor(hex: 0x111821)).opacity(0.2) : Color.white.opacity(0.25)).frame(width: 1, height: 18)
                    Button(n.tracklist?.title ?? "Undo") {
                        if let undo = n.undo { player.removeItem(undo) }
                        if let add = n.undoPlaylist { Task { await app.playlists.undoAdd(add) } }
                        if let r = n.undoRecommend { app.recommendations.undo(r, player: player) }
                        if let t = n.tracklist { app.tracklists.run(t) }
                        withAnimation(Theme.ease) { app.nav.queueNotice = nil }
                    }
                    .font(.subheadline).foregroundStyle(accent.litText)
                }
            }
            .padding(.leading, n.cover ? 6 : 18).padding(.trailing, 18).frame(height: 44)
            .background(Capsule().fill(.regularMaterial))
            .overlay(Capsule().strokeBorder(Theme.edge, lineWidth: 1))
            .shadow(color: .black.opacity(0.25), radius: 12, y: 6)
            .transition(.move(edge: .bottom).combined(with: .opacity))
            .task(id: n.id) {
                UIAccessibility.post(notification: .announcement, argument: n.text)
                await NoticeStay.wait(.seconds(4))
                if app.nav.queueNotice?.id == n.id { withAnimation(Theme.ease) { app.nav.queueNotice = nil } }
            }
            #if DEBUG
            // A notice that stays in a UI test closes with a tap, as the toast and the banner always do.
            .onTapGesture { if UITestProbe.noticesStay { withAnimation(Theme.ease) { app.nav.queueNotice = nil } } }
            #endif
        }
    }
}

/// Offline, a page for something that isn't on the phone says so, in place of the server error.
/// Downloads opens the downloads page; Try again asks the server and, if it answers, the page reloads.
struct NotDownloaded: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    /// "album", "artist", "playlist".
    let noun: String
    /// Said in place of "This <noun> isn’t downloaded.": what opens when the server is back.
    var opens: String?
    let reload: () -> Void
    @State private var trying = false

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text("\(opens ?? "This \(noun) isn’t downloaded. It") opens when Coral can reach \(app.serverHost) again.")
                .font(.subheadline).foregroundStyle(accent.secondary)
                .fixedSize(horizontal: false, vertical: true)
            LargeTextStack {
                PillButton(title: "Downloads") { app.nav.settingsOpensDownloads = true; app.nav.accountOpen = true }
                PillButton(title: trying ? "Trying…" : "Try again") {
                    trying = true
                    Task { await app.reachability.checkServer(); trying = false; if !app.reachability.offline { reload() } }
                }
                .disabled(trying)
            }
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .accessibilityElement(children: .contain)
    }
}

/// Offline, anything with no files on the phone stays listed, at 40%, and says so to VoiceOver.
struct Greyed: ViewModifier {
    let on: Bool
    func body(content: Content) -> some View {
        content.opacity(on ? 0.4 : 1).accessibilityValue(on ? "Not downloaded" : "")
    }
}

extension View {
    func greyed(_ on: Bool) -> some View { modifier(Greyed(on: on)) }
}

/// Offline before the library has ever loaded (Home, and the tabs). Centred, 32pt from each
/// side, about a third of the way down; body #C9D0D8 (accessoryDim); Try again asks the server.
struct OfflineEmpty: View {
    @Environment(AppModel.self) private var app
    @Environment(\.colorScheme) private var scheme
    @State private var trying = false
    var body: some View {
        VStack(spacing: 0) {
            Text("Nothing downloaded yet").font(.title3.weight(.bold)).accessibilityAddTraits(.isHeader)
            Text("Coral can’t reach your server. Music you download plays here when you’re offline.")
                .font(.subheadline).foregroundStyle(Theme.accessoryDim).multilineTextAlignment(.center)
                .fixedSize(horizontal: false, vertical: true)
                .padding(.top, 8)
            Button { Task { trying = true; await app.reachability.checkServer(); trying = false } } label: {
                Text(trying ? "Trying…" : "Try again").font(.headline).foregroundStyle(Theme.fg)
                    .padding(.horizontal, 22).padding(.vertical, 6).frame(minHeight: 44)
                    .background(Capsule().fill(scheme == .light ? Color(UIColor(hex: 0x111821, alpha: 0.084)) : Color.white.opacity(0.12)))
            }
            .buttonStyle(PressStyle()).padding(.top, 20)
        }
        .frame(maxWidth: .infinity)
        // The page already insets 16pt on the left; 16 more each side centres it 32pt in.
        .padding(.horizontal, 16)
        .padding(.top, 140)
    }
}

/// The whole title, "(feat. …)" included, on up to two lines; when title and suffix don't
/// fit, only the title is shortened with "…", so the suffix (" isn't downloaded") always shows.
struct FittedTitle: View {
    let subject: String
    let suffix: String
    @State private var width: CGFloat = 0

    var body: some View {
        Text(fitted).font(.subheadline.weight(.semibold)).lineLimit(2)
            .fixedSize(horizontal: false, vertical: true)
            .frame(maxWidth: .infinity, alignment: .leading)
            .onGeometryChange(for: CGFloat.self) { $0.size.width } action: { width = $0 }
    }

    private var fitted: String {
        let whole = subject + suffix
        guard width > 0 else { return whole }
        let font = UIFont.systemFont(ofSize: UIFont.preferredFont(forTextStyle: .subheadline).pointSize, weight: .semibold)
        func fits(_ s: String) -> Bool {
            let h = (s as NSString).boundingRect(with: CGSize(width: width, height: .greatestFiniteMagnitude),
                                                 options: [.usesLineFragmentOrigin], attributes: [.font: font], context: nil).height
            return h <= font.lineHeight * 2 + 1
        }
        if fits(whole) { return whole }
        let chars = Array(subject)
        var lo = 0, hi = chars.count
        while lo < hi {
            let mid = (lo + hi + 1) / 2
            if fits(String(chars[..<mid]).trimmingCharacters(in: .whitespaces) + "…" + suffix) { lo = mid } else { hi = mid - 1 }
        }
        return String(chars[..<lo]).trimmingCharacters(in: .whitespaces) + "…" + suffix
    }
}

/// "Downloaded only" keeps two settings per tab, one for online (default off) and one for offline (default
/// on, key + "Offline"). The toggle reads and writes whichever is in effect, so neither changes the other.
@MainActor @propertyWrapper struct DownloadedOnly: DynamicProperty {
    @Environment(AppModel.self) private var app
    @AppStorage private var online: Bool
    @AppStorage private var offline: Bool

    init(_ key: String) {
        _online = AppStorage(wrappedValue: false, key)
        _offline = AppStorage(wrappedValue: true, key + "Offline")
    }

    var wrappedValue: Bool {
        get { app.reachability.offline ? offline : online }
        nonmutating set { if app.reachability.offline { offline = newValue } else { online = newValue } }
    }

    var projectedValue: Binding<Bool> { Binding(get: { wrappedValue }, set: { wrappedValue = $0 }) }
}

/// "Downloaded only" left nothing. The centred block of Search's nothing-found state, with a 44pt download glyph,
/// a 22/28 title and, 20pt under it, a pill that turns the filter off.
/// No body text (the user: "Remove the subtitle copy. The button is enough.").
struct DownloadedOnlyEmpty: View {
    let title: String
    let action: String
    var top: CGFloat = 140
    let turnOff: () -> Void
    var body: some View {
        EmptyBlock(symbol: "arrow.down.to.line", title: title, top: top) { EmptyBlockPill(title: action, action: turnOff) }
    }
}

/// The centred block of an empty page: a 44pt glyph, a 22/28 title, and what goes under it.
struct EmptyBlock<Below: View>: View {
    let symbol: String
    let title: String
    var top: CGFloat = 140
    @ViewBuilder let below: Below
    var body: some View {
        VStack(spacing: 0) {
            Image(systemName: symbol).font(.system(size: 36, weight: .light)).foregroundStyle(Theme.accessoryDim)
                .frame(width: 44, height: 44).accessibilityHidden(true)
            Text(title).font(.title2.weight(.bold)).padding(.top, 12).accessibilityAddTraits(.isHeader)
            below
        }
        .multilineTextAlignment(.center)
        .fixedSize(horizontal: false, vertical: true)
        .padding(.horizontal, 16)
        .padding(.top, top)
        .frame(maxWidth: .infinity)
    }
}

/// An empty page's one pill, 20pt under the title.
struct EmptyBlockPill: View {
    @Environment(\.colorScheme) private var scheme
    let title: String
    let action: () -> Void
    var body: some View {
        Button(action: action) {
            Text(title).font(.headline).foregroundStyle(Theme.fg)
                .padding(.horizontal, 22).frame(minHeight: 44)
                .background(Capsule().fill(scheme == .light ? Color(UIColor(hex: 0x111821, alpha: 0.084)) : Color.white.opacity(0.12)))
        }
        .buttonStyle(PressStyle()).padding(.top, 20)
    }
}

/// Transfer failed, Went offline and the one-track problem: an opaque card 180pt up the screen with the
/// device's glyph, a title and a line, and a Play here or Resume playback pill. Sticky banners stay until something
/// plays; the others go after four seconds. Tap to dismiss.
struct RemoteBannerView: View {
    @Environment(RemoteControl.self) private var remote
    @Environment(Accent.self) private var accent
    @Environment(\.colorScheme) private var scheme
    @Environment(\.dynamicTypeSize) private var typeSize

    var body: some View {
        ZStack { card }.animation(Theme.ease, value: remote.banner)
    }

    /// The glyph, the text and Play here; under each other at the accessibility sizes.
    private func message(_ b: RemoteBanner, _ light: Bool) -> some View {
        LargeTextStack(spacing: 12) {
            Image(systemName: b.serverGone ? "icloud.slash" : deviceSymbol(b.kind)).font(.system(size: 20))
            VStack(alignment: .leading, spacing: 0) {
                Text(b.title).font(.subheadline.weight(.semibold)).lineLimit(typeSize.isAccessibilitySize ? nil : b.action == .resume ? 3 : 2)
                if let d = b.detail {
                    Text(d).font(.footnote).foregroundStyle(light ? Color(UIColor(hex: 0x4F5A67)) : Color(UIColor(hex: 0xC9D0D8)))
                }
            }
            .frame(maxWidth: .infinity, alignment: .leading)
            .layoutPriority(1)
            if let action = b.action {
                Button { withAnimation(Theme.ease) { action == .resume ? remote.resumePlayback() : remote.playHere() } } label: {
                    Text(action.rawValue).font(.subheadline.weight(.semibold)).lineLimit(1).minimumScaleFactor(0.7)
                        .foregroundStyle(Theme.onCoral)
                        .padding(.horizontal, 14).padding(.vertical, 6).frame(minHeight: 34)
                        .background(Capsule().fill(accent.coral))
                }
                .buttonStyle(.plain)
                .fixedSize(horizontal: !typeSize.isAccessibilitySize, vertical: true)
            }
        }
    }

    @ViewBuilder private var card: some View {
        let light = scheme == .light
        if let b = remote.banner {
            Group {
                // Only at the accessibility sizes: at the others the scroll view takes the pull down that closes the card.
                if typeSize.isAccessibilitySize {
                    ViewThatFits(in: .vertical) {
                        message(b, light)
                        ScrollView { message(b, light) }
                    }
                } else { message(b, light) }
            }
            .foregroundStyle(light ? Color(UIColor(hex: 0x111821)) : Color(UIColor(hex: 0xEEF2F6)))
            .padding(.horizontal, 14).padding(.vertical, 12)
            .background {
                let shape = RoundedRectangle(cornerRadius: 20, style: .continuous)
                shape.fill(.ultraThinMaterial)
                    .overlay(shape.fill(light ? Color(UIColor(hex: 0xFAFBFC)).opacity(0.86) : Color(UIColor(hex: 0x1E242C)).opacity(0.95)))
                    .overlay(shape.strokeBorder(light ? Color(UIColor(hex: 0x111821)).opacity(0.056) : Color.white.opacity(0.08)))
                    .shadow(color: .black.opacity(0.35), radius: 25, y: 18)
            }
            .padding(.horizontal, 16)
            .accessibilityElement(children: .combine)
            .accessibilityAddTraits(.updatesFrequently)
            .transition(.move(edge: .bottom).combined(with: .opacity))
            .task(id: b.id) {
                UIAccessibility.post(notification: .announcement, argument: [b.title, b.detail].compactMap { $0 }.joined(separator: ". "))
                guard !b.sticky else { return }
                await NoticeStay.wait(.seconds(4))
                if remote.banner?.id == b.id { withAnimation(Theme.ease) { remote.banner = nil } }
            }
            // A tap dismisses a passing banner; a sticky one only goes with its pill or a swipe.
            .onTapGesture { if !b.sticky { withAnimation(Theme.ease) { remote.banner = nil } } }
            .gesture(DragGesture(minimumDistance: 20).onEnded { g in
                if abs(g.translation.width) > 60 || g.translation.height > 40 { withAnimation(Theme.ease) { remote.banner = nil } }
            })
            .accessibilityAction(named: "Dismiss") { withAnimation(Theme.ease) { remote.banner = nil } }
        }
    }
}
