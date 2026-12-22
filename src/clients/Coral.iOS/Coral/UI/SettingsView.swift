import SwiftUI

/// Settings: you, Sessions, the Server section for admins (Music folders, Sound
/// analysis), App (Appearance, Playback, Equalizer), About (the app's and the server's version) and Sign out. Downloads waits for the sync API.
struct SettingsSheet: View {
    @Environment(AppModel.self) private var app
    @Environment(Player.self) private var player
    @Environment(\.dismiss) private var dismiss
    @State private var sessions: Int?
    @State private var folders: Int?
    @State private var atOnce: Int32?
    /// About's Server value; nil while it loads.
    @State private var serverVersion: String?
    @Environment(\.colorScheme) private var scheme
    @State private var showDownloads = false

    var body: some View {
        stack
            // Settings covers the app's own notices: the hidden-track and offline notices show over every page here.
            .overlay(alignment: .bottom) { QueueNoticeView().padding(.bottom, 24).animation(Theme.ease, value: app.queueNotice) }
            .overlay(alignment: .bottom) { ToastView().padding(.bottom, 24).animation(Theme.ease, value: app.toast) }
    }

    private var stack: some View {
        NavigationStack {
            SettingsPage {
                SettingsCard {
                    NavigationLink { AccountPage() } label: {
                        HStack(spacing: 14) {
                            Avatar(size: 52)
                            VStack(alignment: .leading, spacing: 0) {
                                Text(app.username).font(.title3.weight(.semibold)).lineLimit(1)
                                Text([serverHost(app.server), app.role?.rawValue].compactMap { $0 }.joined(separator: " · "))
                                    .font(.subheadline).foregroundStyle(Theme.accessoryDim).lineLimit(1)
                            }
                            Spacer(minLength: 0)
                        }
                        .padding(.horizontal, 12).frame(height: 76).contentShape(Rectangle())
                    }
                    .buttonStyle(RowStyle())
                    .accessibilityLabel("\(app.username), \(app.role?.rawValue ?? ""). Account")
                    SettingsSeparator(inset: 0)
                    SettingsLink(icon: "laptopcomputer.and.iphone", title: "Sessions", value: sessions.map(String.init)) { SessionsPage() }
                    // Hidden from recommendations: the count, no value at 0. Offline greyed,
                    // and a tap says why it doesn't open.
                    let hiddenCount = app.recommendations.hidden.count
                    SettingsLink(icon: "circle.slash", title: "Hidden from recommendations", value: hiddenCount > 0 ? String(hiddenCount) : nil,
                                 last: true, offline: app.offline ? { _ = app.recommendations.explainOffline() } : nil) { HiddenTracksPage() }
                }
                if app.role == .admin {
                    SettingsSection("Server") {
                        SettingsCard {
                            SettingsLink(icon: "folder", title: "Music folders", value: folders.map(String.init)) { MusicFoldersPage() }
                            SettingsLink(icon: "waveform", title: "Sound analysis", value: atOnce.map { "\($0) at once" }, last: true) { SoundAnalysisPage() }
                        }
                    }
                }
                SettingsSection("App") {
                    SettingsCard {
                        SettingsLink(icon: "circle.lefthalf.filled", title: "Appearance", value: app.theme == .system ? "Match iPhone" : app.theme.rawValue) { AppearancePage() }
                        SettingsLink(icon: "play", title: "Playback") { PlaybackPage() }
                        SettingsLink(icon: "slider.horizontal.3", title: "Equalizer", value: player.equalizer.currentCurve?.name) {
                            EqualizerPage(device: player.equalizer.current).plainBack("Settings")
                        }
                        SettingsLink(icon: "arrow.down.to.line", title: "Downloads",
                                     value: app.downloads.items.isEmpty ? nil : byteSize(app.downloads.bytesOnDisk), last: true) { DownloadsPage() }
                    }
                }
                AboutSection(app: versionText(BuildInfo.main), server: serverVersion)
                SignOutCard()
            }
            .navigationDestination(isPresented: $showDownloads) { DownloadsPage() }
            // About's Server row, beside the other loads so a slow answer holds up nothing. A failure never fails
            // the page: the row says why.
            .task {
                guard let api = app.api else { return }
                do { serverVersion = serverVersionText(.success(try await api.run { try await $0.serverVersion().ok.body.json })) }
                catch { serverVersion = serverVersionText(.failure(error as? APIError ?? .server(""))) }
            }
            .onAppear { if app.settingsOpensDownloads { app.settingsOpensDownloads = false; showDownloads = true } }
            .navigationTitle("Settings")
            .toolbar {
                // Done is a glass pill, 44pt high.
                ToolbarItem(placement: .topBarTrailing) {
                    Button { dismiss() } label: {
                        Text("Done").font(.headline).foregroundStyle(Theme.fg)
                            .padding(.horizontal, 18).frame(height: 44)
                            .background(Capsule().fill(PagePill.glass(scheme == .light)))
                            .overlay(Capsule().strokeBorder(PagePill.glassEdge(scheme == .light), lineWidth: 1))
                    }
                    .buttonStyle(PressStyle())
                }
                .sharedBackgroundVisibility(.hidden)
            }
            .task {
                guard let api = app.api else { return }
                sessions = try? await api.run { try await $0.getDevices().ok.body.json }.filter { $0.hasActiveSession || $0.isCurrent }.count
                if app.role == .admin {
                    folders = try? await api.run { try await $0.getMusicFolders().ok.body.json }.count
                    atOnce = try? await api.run { try await $0.getSoundAnalysis().ok.body.json }.maxConcurrentInstances
                }
            }
        }
        .tint(Theme.fg)
    }
}

/// "coral.home:7214" from the stored server URL.
func serverHost(_ server: String) -> String? {
    guard let u = URL(string: server), let host = u.host() else { return nil }
    return u.port.map { "\(host):\($0)" } ?? host
}

// MARK: Pages

private struct AccountPage: View {
    @Environment(AppModel.self) private var app
    var body: some View {
        SettingsPage(largeTitle: false) {
            VStack(spacing: 0) {
                Avatar(size: 88)
                Text(app.username).font(.title2.weight(.bold)).padding(.top, 10)
                if let role = app.role, let host = serverHost(app.server) {
                    Text("\(role.rawValue) on \(host)").font(.subheadline).foregroundStyle(Theme.accessoryDim)
                }
            }
            .frame(maxWidth: .infinity)
            .padding(.top, -12)
            SettingsCard {
                SettingsValueRow(title: "Username", value: app.username)
                SettingsValueRow(title: "Role", value: app.role?.rawValue ?? "", last: true)
            }
            SettingsCard {
                SettingsLink(title: "Change password", last: true) { ChangePasswordPage() }
            }
        }
        .navigationTitle("")
        .plainBack("Settings")
    }
}

private struct ChangePasswordPage: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    @Environment(\.dismiss) private var dismiss
    @State private var current = ""
    @State private var new = ""
    @State private var confirm = ""
    @State private var busy = false
    @State private var error: String?

    var body: some View {
        let ready = !current.isEmpty && !new.isEmpty && new == confirm && !busy
        SettingsPage {
            SettingsSection("Current password") {
                SettingsCard { field("Current password", $current, content: .password) }
            }
            SettingsSection("New password") {
                SettingsCard {
                    field("New password", $new, content: .newPassword)
                    SettingsSeparator(inset: 16)
                    field("Confirm new password", $confirm, content: .newPassword)
                } footer: {
                    if !confirm.isEmpty, new != confirm { "The new passwords don’t match." }
                    else { error ?? "Your other sessions stay signed in." }
                }
            }
            Button { Task { await change() } } label: {
                ZStack {
                    if busy { ProgressView().tint(Theme.onCoral) } else { Text("Change password") }
                }
                .font(.headline).foregroundStyle(Theme.onCoral)
                .frame(maxWidth: .infinity).padding(.vertical, 6).frame(minHeight: 50)
                .background(Capsule().fill(accent.coral))
                .opacity(ready || busy ? 1 : 0.5)
            }
            .buttonStyle(PressStyle())
            .disabled(!ready)
        }
        .navigationTitle("Change password")
        .plainBack("Account")
    }

    private func field(_ prompt: String, _ text: Binding<String>, content: UITextContentType) -> some View {
        SecureField(prompt, text: text)
            .textContentType(content)
            .font(.body)
            .padding(.horizontal, 16).padding(.vertical, 6).frame(minHeight: 52)
    }

    private func change() async {
        guard let api = app.api else { return }
        busy = true
        defer { busy = false }
        do {
            _ = try await api.run {
                try await $0.changePassword(body: .json(.init(currentPassword: current, newPassword: new))).ok
            }
            dismiss()
        } catch APIError.unauthorized {
            error = "The current password is wrong."
        } catch {
            self.error = error.localizedDescription
        }
    }
}

/// Light or Dark as two previews, Match iPhone (off by default), and how Now playing shows a long title (two previews).
private struct AppearancePage: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    @Environment(\.colorScheme) private var scheme

    var body: some View {
        // With Match iPhone on, the preview of whatever the iPhone is using now shows as chosen.
        let chosen: ThemeChoice = app.theme == .system ? (scheme == .light ? .light : .dark) : app.theme
        SettingsPage {
            SettingsCard {
                HStack(spacing: 0) {
                    preview(.light, chosen: chosen == .light)
                    preview(.dark, chosen: chosen == .dark)
                }
                .padding(.horizontal, 16).padding(.vertical, 24)
                .accessibilityElement(children: .contain)
                .accessibilityLabel("Theme")
            }
            SettingsCard {
                Toggle(isOn: Binding(get: { app.theme == .system },
                                     set: { app.theme = $0 ? .system : (scheme == .light ? .light : .dark) })) {
                    Text("Match iPhone").font(.body)
                }
                .tint(accent.coral)
                .padding(.horizontal, 16).padding(.vertical, 6).frame(minHeight: 52)
            } footer: { "Follows the iPhone’s own light and dark setting." }
            SettingsSection("Now playing") {
                SettingsCard {
                    HStack(spacing: 0) {
                        titlePreview(.scroll)
                        titlePreview(.wrap)
                    }
                    .padding(.horizontal, 16).padding(.vertical, 24)
                    .accessibilityElement(children: .contain)
                    .accessibilityLabel("Track title display")
                } footer: { "For track titles too long for one line." }
                SettingsCard {
                    HStack(spacing: 12) {
                        timePreview(.remaining)
                        timePreview(.total)
                    }
                    .padding(16)
                    .accessibilityElement(children: .contain)
                    .accessibilityLabel("Time")
                } footer: { "The time at the end of the seek bar." }
            }
        }
        .navigationTitle("Appearance")
        .plainBack("Settings")
    }

    /// A small Now playing in the theme in use: a cover, a long title shown the chosen way (the scrolling one moves),
    /// the artist and the seek bar; the same frame, name and choice mark as the theme previews.
    private func titlePreview(_ t: NowPlayingTitle) -> some View {
        let chosen = app.nowPlayingTitle == t
        let light = scheme == .light
        let ink = light ? Color(UIColor(hex: 0x10141A)) : Color(UIColor(hex: 0xEEF2F6))
        let title = "Back to the Street (feat. Philippa Hanna) (Nu:Tone Remix)"
        return Button { app.nowPlayingTitle = t } label: {
            VStack(spacing: 0) {
                VStack(alignment: .leading, spacing: 0) {
                    RoundedRectangle(cornerRadius: 7, style: .continuous).fill(Color(UIColor(hex: 0xC8A46E)))
                        .frame(width: 94, height: 94).padding(.bottom, 12)
                    Group {
                        if t == .wrap {
                            // The whole title, as the real player shows it at full width; the preview is too narrow for two lines.
                            Text(title).font(.system(size: 10, weight: .bold))
                                .fixedSize(horizontal: false, vertical: true)
                        } else {
                            Marquee(text: title) { Text($0).font(.system(size: 13, weight: .bold)) }
                        }
                    }
                    .foregroundStyle(ink).frame(width: 94, alignment: .leading)
                    Capsule().fill(ink.opacity(0.45)).frame(width: 44, height: 5).padding(.top, 6)
                    Capsule().fill(ink.opacity(0.2)).frame(width: 94, height: 3).padding(.top, 14)
                        .overlay(alignment: .leading) { Capsule().fill(accent.coral).frame(width: 30, height: 3).padding(.top, 14) }
                    Spacer(minLength: 0)
                }
                .padding(.horizontal, 12).padding(.top, 28)
                .frame(width: 118, height: 236, alignment: .topLeading)
                .background(RoundedRectangle(cornerRadius: 22, style: .continuous).fill(Color(UIColor(hex: light ? 0xE3E9EF : 0x0F1318))))
                .clipShape(RoundedRectangle(cornerRadius: 22, style: .continuous))
                .overlay(RoundedRectangle(cornerRadius: 22, style: .continuous)
                    .strokeBorder(chosen ? accent.coral : Color.white.opacity(0.18), lineWidth: chosen ? 3 : 1))
                .shadow(color: .black.opacity(0.3), radius: 12, y: 8)
                .accessibilityHidden(true)
                Text(t.rawValue).font(.body).padding(.top, 12)
                ZStack {
                    if chosen {
                        Circle().fill(accent.coral)
                        Image(systemName: "checkmark").font(.system(size: 12, weight: .bold)).foregroundStyle(Theme.onCoral)
                    } else {
                        Circle().strokeBorder(SettingsColor.value, lineWidth: 1.5)
                    }
                }
                .frame(width: 24, height: 24).padding(.top, 20)
            }
            .frame(maxWidth: .infinity)
            .contentShape(Rectangle())
        }
        .buttonStyle(PressStyle())
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(t.rawValue)
        .accessibilityAddTraits(chosen ? [.isButton, .isSelected] : .isButton)
    }

    /// A seek bar with its two times, the right one shown the chosen way; name and choice mark as the previews above.
    private func timePreview(_ t: NowPlayingTime) -> some View {
        let chosen = app.nowPlayingTime == t
        return Button { app.nowPlayingTime = t } label: {
            VStack(spacing: 0) {
                VStack(spacing: 6) {
                    Capsule().fill(Theme.track).frame(height: 4)
                        .overlay(alignment: .leading) { GeometryReader { g in Capsule().fill(accent.coral).frame(width: g.size.width * 0.3) } }
                    HStack {
                        Text("1:32")
                        Spacer()
                        Text(t == .total ? "5:08" : "-3:36")
                    }
                    .font(.footnote).monospacedDigit().foregroundStyle(Theme.fg.opacity(0.8))
                }
                .padding(.horizontal, 14).padding(.vertical, 16)
                .background(RoundedRectangle(cornerRadius: 14, style: .continuous).fill(Theme.ground))
                .overlay(RoundedRectangle(cornerRadius: 14, style: .continuous)
                    .strokeBorder(chosen ? accent.coral : Color.white.opacity(0.18), lineWidth: chosen ? 3 : 1))
                .accessibilityHidden(true)
                Text(t.rawValue).font(.body).padding(.top, 12)
                ZStack {
                    if chosen {
                        Circle().fill(accent.coral)
                        Image(systemName: "checkmark").font(.system(size: 12, weight: .bold)).foregroundStyle(Theme.onCoral)
                    } else {
                        Circle().strokeBorder(SettingsColor.value, lineWidth: 1.5)
                    }
                }
                .frame(width: 24, height: 24).padding(.top, 14)
            }
            .frame(maxWidth: .infinity)
            .contentShape(Rectangle())
        }
        .buttonStyle(PressStyle())
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(t == .total ? "Total, 5:08" : "Remaining, minus 3:36")
        .accessibilityAddTraits(chosen ? [.isButton, .isSelected] : .isButton)
    }

    private func preview(_ t: ThemeChoice, chosen: Bool) -> some View {
        let light = t == .light
        let ink = light ? Color(UIColor(hex: 0x10141A)) : Color(UIColor(hex: 0xEEF2F6))
        let swatches: [UInt32] = [0xFF6B5E, 0x6B8FCB, 0xC8A46E, 0x7FB08E]
        return Button { app.theme = t } label: {
            VStack(spacing: 0) {
                VStack(alignment: .leading, spacing: 0) {
                    Capsule().fill(ink).frame(width: 52, height: 5).padding(.bottom, 23)
                    VStack(alignment: .leading, spacing: 10) {
                        ForEach(swatches, id: \.self) { c in
                            HStack(spacing: 5) {
                                RoundedRectangle(cornerRadius: 4).fill(Color(UIColor(hex: c))).frame(width: 18, height: 18)
                                VStack(alignment: .leading, spacing: 3) {
                                    Capsule().fill(ink).frame(width: 50, height: 5)
                                    Capsule().fill(ink.opacity(0.45)).frame(width: 32, height: 5)
                                }
                            }
                        }
                    }
                    Spacer(minLength: 0)
                }
                .padding(.leading, 12).padding(.top, 28)
                .frame(width: 118, height: 236, alignment: .topLeading)
                .background(RoundedRectangle(cornerRadius: 22, style: .continuous).fill(Color(UIColor(hex: light ? 0xE3E9EF : 0x0F1318))))
                .overlay(RoundedRectangle(cornerRadius: 22, style: .continuous)
                    .strokeBorder(chosen ? accent.coral : Color.white.opacity(0.18), lineWidth: chosen ? 3 : 1))
                .shadow(color: .black.opacity(0.3), radius: 12, y: 8)
                Text(light ? "Light" : "Dark").font(.body).padding(.top, 12)
                ZStack {
                    if chosen {
                        Circle().fill(accent.coral)
                        Image(systemName: "checkmark").font(.system(size: 12, weight: .bold)).foregroundStyle(Theme.onCoral)
                    } else {
                        Circle().strokeBorder(SettingsColor.value, lineWidth: 1.5)
                    }
                }
                .frame(width: 24, height: 24).padding(.top, 20)
            }
            .frame(maxWidth: .infinity)
            .contentShape(Rectangle())
        }
        .buttonStyle(PressStyle())
        .accessibilityLabel(light ? "Light" : "Dark")
        .accessibilityAddTraits(chosen ? .isSelected : [])
    }
}

private struct PlaybackPage: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    var body: some View {
        @Bindable var app = app
        SettingsPage {
            SettingsCard {
                Toggle(isOn: $app.gapless) { Text("Gapless playback").font(.body) }
                    .tint(accent.coral)
                    .padding(.horizontal, 16).padding(.vertical, 6).frame(minHeight: 52)
            }
            SettingsCard {
                HStack(spacing: 8) {
                    Text("Load ahead").font(.body)
                    Spacer(minLength: 8)
                    Text(plural(app.loadAhead, "track")).font(.body).monospacedDigit()
                    PlusMinus(label: "Tracks to load ahead", value: $app.loadAhead, range: AppModel.loadAheadRange)
                }
                .padding(.leading, 16).padding(.trailing, 14).padding(.vertical, 6).frame(minHeight: 52)
            } footer: { "How many upcoming tracks Coral downloads before they play. More helps on a weak connection." }
            SettingsSection("Streaming quality") {
                SettingsCard {
                    SettingsLink(title: "Wi-Fi", value: app.wifiQuality.rawValue) { QualityPage(title: "Wi-Fi", mobile: false) }
                    SettingsLink(title: "Mobile data", value: app.mobileQuality.rawValue, last: true) { QualityPage(title: "Mobile data", mobile: true) }
                } footer: { "Low Data Mode uses the Mobile data quality." }
            }
        }
        .navigationTitle("Playback")
        .plainBack("Settings")
    }
}

private struct QualityPage: View {
    @Environment(AppModel.self) private var app
    let title: String
    let mobile: Bool
    var body: some View {
        @Bindable var app = app
        SettingsPage {
            SettingsCard {
                Checklist(options: StreamQuality.allCases, selection: mobile ? $app.mobileQuality : $app.wifiQuality)
            } footer: {
                "Original quality plays your files as they are. AAC uses less data."
            }
        }
        .navigationTitle(title)
        .plainBack("Playback")
    }
}

// MARK: Building blocks

/// Large-title page over the dot grid, cards 16pt from the edges and 24pt apart.
struct SettingsPage<Content: View>: View {
    var largeTitle = true
    @ViewBuilder let content: Content
    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 24) { content }
                .padding(.horizontal, 16).padding(.top, 16).padding(.bottom, 40)
        }
        .scrollContentBackground(.hidden)
        .background { AppBackground(active: false).ignoresSafeArea() }
        .navigationBarTitleDisplayMode(largeTitle ? .large : .inline)
        .foregroundStyle(Theme.fg)
    }
}

enum SettingsColor {
    /// Card: white .07 with a white .1 ring on dark; white .62 with an ink .07 ring on light.
    static let card = Color(UIColor { $0.userInterfaceStyle == .light ? .white.withAlphaComponent(0.62) : .white.withAlphaComponent(0.07) })
    static let ring = Color(UIColor { $0.userInterfaceStyle == .light ? UIColor(hex: 0x111821, alpha: 0.07) : .white.withAlphaComponent(0.1) })
    static let line = Color(UIColor { $0.userInterfaceStyle == .light ? UIColor(hex: 0x111821, alpha: 0.098) : .white.withAlphaComponent(0.14) })
    static let tile = Color(UIColor { $0.userInterfaceStyle == .light ? UIColor(hex: 0x111821, alpha: 0.082) : .white.withAlphaComponent(0.12) })
    /// The card's colour as an opaque fill, for rows that slide over a swipe action (Sessions).
    static let cardOpaque = Color(UIColor { $0.userInterfaceStyle == .light ? UIColor(hex: 0xF4F6F8) : UIColor(hex: 0x20252C) })
    /// Row values and footnotes.
    static let value = Color(UIColor { $0.userInterfaceStyle == .light ? UIColor(hex: 0x5B6673) : UIColor(hex: 0xB0B9C4) })
}

struct SettingsCard<Content: View>: View {
    @ViewBuilder let content: Content
    var footer: (() -> String)? = nil

    init(@ViewBuilder content: () -> Content, footer: (() -> String)? = nil) {
        self.content = content()
        self.footer = footer
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            VStack(spacing: 0) { content }
                .background(RoundedRectangle(cornerRadius: 16, style: .continuous).fill(SettingsColor.card))
                .overlay(RoundedRectangle(cornerRadius: 16, style: .continuous).strokeBorder(SettingsColor.ring, lineWidth: 1))
                .clipShape(RoundedRectangle(cornerRadius: 16, style: .continuous))
            if let footer {
                Text(footer()).font(.footnote).foregroundStyle(SettingsColor.value).padding(.horizontal, 16)
                    .fixedSize(horizontal: false, vertical: true)
            }
        }
    }
}

struct SettingsSection<Content: View>: View {
    let title: String
    @ViewBuilder let content: Content
    init(_ title: String, @ViewBuilder content: () -> Content) { self.title = title; self.content = content() }
    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            Text(title).font(.subheadline.weight(.semibold)).foregroundStyle(Theme.accessoryDim).padding(.horizontal, 16)
                .accessibilityAddTraits(.isHeader)
            content
        }
    }
}

struct SettingsSeparator: View {
    var inset: CGFloat
    var body: some View { SettingsColor.line.frame(height: 0.5).padding(.leading, inset) }
}

struct Chevron: View {
    var body: some View {
        Image(systemName: "chevron.right").font(.footnote.weight(.semibold)).foregroundStyle(SettingsColor.value)
            .accessibilityHidden(true)
    }
}

/// 52pt row: optional 30pt icon tile, title, value, chevron; hairline under all but the last row.
struct SettingsLink<Destination: View>: View {
    @Environment(\.dynamicTypeSize) private var size
    @ScaledMetric(relativeTo: .body) private var tile: CGFloat = 30
    var icon: String? = nil
    let title: String
    var value: String? = nil
    var last = false
    /// Set while offline for a row that needs the server: drawn at .4, and a tap
    /// calls this instead of opening the page.
    var offline: (() -> Void)? = nil
    @ViewBuilder let destination: () -> Destination

    var body: some View {
        VStack(spacing: 0) {
            if let offline {
                Button(action: offline) { row.opacity(0.4) }
                    .buttonStyle(RowStyle())
            } else {
                NavigationLink { destination() } label: { row }
                    .buttonStyle(RowStyle())
            }
            if !last { SettingsSeparator(inset: icon == nil ? 16 : 58) }
        }
    }

    private var row: some View {
        HStack(spacing: 12) {
            if let icon {
                Image(systemName: icon).font(.subheadline).frame(width: tile, height: tile)
                    .background(RoundedRectangle(cornerRadius: 8, style: .continuous).fill(SettingsColor.tile))
            }
            // Larger Text (HIG): at accessibility sizes the value goes under the title.
            if size.isAccessibilitySize {
                VStack(alignment: .leading, spacing: 2) {
                    Text(title).font(.body)
                    if let value { Text(value).font(.body).foregroundStyle(SettingsColor.value) }
                }
                Spacer(minLength: 8)
            } else {
                // A long title (Hidden from recommendations next to its count) wraps rather than cuts off (HIG).
                Text(title).font(.body).lineLimit(2).fixedSize(horizontal: false, vertical: true)
                Spacer(minLength: 8)
                if let value { Text(value).font(.body).foregroundStyle(SettingsColor.value).lineLimit(1).fixedSize() }
            }
            Chevron()
        }
        .padding(.leading, 16).padding(.trailing, 14).padding(.vertical, 6).frame(minHeight: 52).contentShape(Rectangle())
    }
}

private struct SettingsValueRow: View {
    let title: String
    let value: String
    var last = false
    /// About: a long press copies the value (as iOS Settings › General › About), and digits line up.
    var copyable = false
    var body: some View {
        VStack(spacing: 0) {
            ViewThatFits(in: .horizontal) {
                HStack {
                    Text(title).font(.body).lineLimit(1)
                    Spacer()
                    valueText.lineLimit(1)
                }
                VStack(alignment: .leading, spacing: 2) {
                    Text(title).font(.body)
                    valueText
                }
                .frame(maxWidth: .infinity, alignment: .leading)
            }
            .padding(.leading, 16).padding(.trailing, 14).padding(.vertical, 6).frame(minHeight: 52)
            .accessibilityElement(children: .combine)
            if !last { SettingsSeparator(inset: 16) }
        }
    }

    @ViewBuilder private var valueText: some View {
        let text = Text(value).font(.body).foregroundStyle(SettingsColor.value)
        if copyable { text.monospacedDigit().textSelection(.enabled) } else { text }
    }
}

/// About: the app's and the server's version, "0.2.0 · 4e4eeea · 16 Dec 2026" (version, short commit, commit date).
/// The Server value is "Offline", "Older version" or "Unknown" when it can't be read, and nil (an empty row of the
/// same height) while it loads.
struct AboutSection: View {
    let app: String
    let server: String?
    var body: some View {
        SettingsSection("About") {
            SettingsCard {
                SettingsValueRow(title: "App", value: app, copyable: true)
                SettingsValueRow(title: "Server", value: server ?? "", last: true, copyable: true)
            }
        }
    }
}

/// A checklist like iOS Settings: the chosen row gets an accent checkmark.
private struct Checklist<T: RawRepresentable & Hashable>: View where T.RawValue == String {
    @Environment(Accent.self) private var accent
    let options: [T]
    @Binding var selection: T
    var body: some View {
        ForEach(Array(options.enumerated()), id: \.element) { i, o in
            VStack(spacing: 0) {
                Button { selection = o } label: {
                    HStack {
                        Text(o.rawValue).font(.body)
                        Spacer()
                        if o == selection { Image(systemName: "checkmark").font(.callout.weight(.semibold)).foregroundStyle(accent.coral) }
                    }
                    .padding(.horizontal, 16).padding(.vertical, 6).frame(minHeight: 52).contentShape(Rectangle())
                }
                .buttonStyle(RowStyle())
                .accessibilityAddTraits(o == selection ? .isSelected : [])
                if i < options.count - 1 { SettingsSeparator(inset: 16) }
            }
        }
    }
}

private struct Avatar: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    let size: CGFloat
    var body: some View {
        Text(String(app.username.prefix(1)).uppercased())
            .font(.system(size: size * 0.43, weight: .semibold)).foregroundStyle(Theme.onCoral)
            .frame(width: size, height: size).background(Circle().fill(accent.coral))
            .accessibilityHidden(true)
    }
}

private struct SignOutCard: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    var body: some View {
        SettingsCard {
            Button { app.signOut() } label: {
                Text("Sign out").font(.body).foregroundStyle(accent.coral)
                    .frame(maxWidth: .infinity).padding(.vertical, 6).frame(minHeight: 52).contentShape(Rectangle())
            }
            .buttonStyle(RowStyle())
        }
    }
}

// MARK: Hidden from recommendations

/// The tracks hidden from recommendations, newest first, each with Recommend again. Empty says how to hide one;
/// a failed load offers Try again. Offline the list stays as last loaded and the pills are greyed, still tappable.
private struct HiddenTracksPage: View {
    @Environment(AppModel.self) private var app
    @State private var items: [ExcludedTrack]?
    @State private var failed = false

    var body: some View {
        // A title this long reads inline (as iOS Settings' long titles do) rather than cut off as a large title.
        SettingsPage(largeTitle: false) {
            if let items {
                Text(items.isEmpty ? "To hide a track, open its menu and choose “Don’t recommend this track”."
                     : "These tracks don’t appear in More like this, radio or playlist suggestions.")
                    .font(.subheadline).foregroundStyle(SettingsColor.value)
                    .fixedSize(horizontal: false, vertical: true)
                    .padding(.horizontal, 16)
                if !items.isEmpty {
                    SettingsCard {
                        ForEach(items, id: \.track.id) { e in
                            HiddenTrackRow(entry: e, last: e.track.id == items.last?.track.id)
                        }
                    }
                }
            } else if failed {
                PageError(message: "Couldn’t load your hidden tracks.") { failed = false; Task { await load() } }
                    .padding(.horizontal, 16)
            } else {
                Spinner().frame(maxWidth: .infinity).padding(.top, 40)
            }
        }
        .navigationTitle("Hidden from recommendations")
        .plainBack("Settings")
        .task(id: app.recommendations.version) { await load() }
    }

    /// Offline or on an error, a list already shown stays as it was.
    private func load() async {
        guard let api = app.api else { return }
        do {
            let list = try await api.run { try await $0.excludedTracks().ok.body.json }
            items = list
            app.recommendations.sync(Set(list.map(\.track.id)))
            failed = false
        } catch {
            Log.ui.error("hidden tracks: \(error.localizedDescription, privacy: .public)")
            if items == nil { failed = true }
        }
    }
}

/// 64pt row: the 40pt cover, the title, the artists only (as album and playlist track rows), and Recommend again.
private struct HiddenTrackRow: View {
    @Environment(AppModel.self) private var app
    @Environment(Player.self) private var player
    let entry: ExcludedTrack
    var last = false

    var body: some View {
        let t = entry.track
        VStack(spacing: 0) {
            HStack(spacing: 12) {
                Cover(url: app.api?.url((entry.artworks ?? app.artwork(t.album.id))?.small), radius: 6).frame(width: 40, height: 40)
                VStack(alignment: .leading, spacing: 0) {
                    Text(t.title).font(.body).lineLimit(1)
                    Text(t.artistLine).font(.subheadline).foregroundStyle(Theme.accessoryDim).lineLimit(1)
                }
                .frame(maxWidth: .infinity, alignment: .leading)
                .accessibilityElement(children: .combine)
                PillButton(title: "Recommend again") { app.recommendations.recommendAgain(t, player: player) }
                    .fixedSize()
                    .opacity(app.offline ? 0.4 : 1)
                    .accessibilityLabel("Recommend \(t.title) again")
            }
            .padding(.leading, 16).padding(.trailing, 12).padding(.vertical, 6).frame(minHeight: 64)
            if !last { SettingsSeparator(inset: 68) }
        }
    }
}

// MARK: Sessions, Music folders, Sound analysis

typealias Device = Components.Schemas.DeviceDto

/// This device on its own, then the others; swipe one to sign it out, or sign them all out.
private struct SessionsPage: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    @State private var devices: [Device]?
    @State private var error: String?
    @State private var confirmAll = false

    var body: some View {
        let current = devices?.first(where: \.isCurrent)
        let others = (devices ?? []).filter { !$0.isCurrent && $0.hasActiveSession }.sorted { $0.lastSeenAt > $1.lastSeenAt }
        SettingsPage {
            if let current {
                SettingsSection("This \(UIDevice.current.model)") {
                    // This device's row opens Rename this iPhone.
                    SettingsCard {
                        NavigationLink { RenameDevicePage(device: current) { await load() } } label: {
                            DeviceRow(device: current, last: true, chevron: true)
                        }
                        .buttonStyle(RowStyle())
                        .accessibilityLabel("\(current.name), iOS app, now. Rename")
                    }
                }
            }
            if !others.isEmpty {
                SettingsSection("Other sessions") {
                    SettingsCard {
                        ForEach(others, id: \.id) { d in
                            DeviceRow(device: d, last: d.id == others.last?.id)
                                .modifier(SwipeToRemove(enabled: true, title: "Sign out", actionName: "Sign out") { signOut([d]) })
                        }
                    }
                }
                SettingsCard {
                    Button { confirmAll = true } label: {
                        Text("Sign out all other sessions").font(.body).foregroundStyle(accent.coral)
                            .frame(maxWidth: .infinity).padding(.vertical, 6).frame(minHeight: 52).contentShape(Rectangle())
                    }
                    .buttonStyle(RowStyle())
                }
            }
            if devices == nil, error == nil { Spinner().frame(maxWidth: .infinity).padding(.top, 40) }
            if let error { Text(error).font(.subheadline).foregroundStyle(SettingsColor.value).padding(.horizontal, 16) }
        }
        .navigationTitle("Sessions")
        .plainBack("Settings")
        .task { await load() }
        // Sign out all: an action sheet from the bottom of the page, not a popover on the button.
        .bottomActionSheet(isPresented: $confirmAll, message: "\(joinedList(others.map(\.name))) will have to sign in again.",
                           action: "Sign out \(plural(others.count, "session"))") { signOutOthers() }
    }

    private func load() async {
        guard let api = app.api else { return }
        do { devices = try await api.run { try await $0.getDevices().ok.body.json }; error = nil }
        catch { self.error = "Couldn’t load your sessions." }
    }

    private var others: [Device] { (devices ?? []).filter { !$0.isCurrent && $0.hasActiveSession } }

    private func signOutOthers() {
        Task {
            _ = try? await app.api?.run { try await $0.signOutOtherDevices() }
            await load()
        }
    }

    /// Signs devices out one by one (the swipe), then reloads.
    private func signOut(_ ds: [Device]) {
        Task {
            guard let api = app.api else { return }
            for d in ds { _ = try? await api.run { try await $0.deleteDevice(path: .init(id: d.id)) } }
            await load()
        }
    }
}

/// 64pt row: a 40pt device tile, the name, then "iOS app · 2 h ago".
private struct DeviceRow: View {
    let device: Device
    var last = false
    var chevron = false
    var body: some View {
        VStack(spacing: 0) {
            HStack(spacing: 12) {
                Image(systemName: symbol).font(.system(size: 18)).frame(width: 40, height: 40)
                    .background(RoundedRectangle(cornerRadius: 10, style: .continuous).fill(SettingsColor.tile))
                VStack(alignment: .leading, spacing: 0) {
                    Text(device.name).font(.body).lineLimit(1)
                    Text("\(kind) · \(ago(device.isCurrent ? .now : device.lastSeenAt))").font(.subheadline)
                        .foregroundStyle(Theme.accessoryDim).lineLimit(1)
                }
                Spacer(minLength: 0)
                if chevron { Chevron() }
            }
            .padding(.leading, 16).padding(.trailing, chevron ? 14 : 16).padding(.vertical, 6).frame(minHeight: 64)
            .background(chevron ? Color.clear : SettingsColor.cardOpaque)
            .accessibilityElement(children: .combine)
            if !last { SettingsSeparator(inset: 68) }
        }
    }

    private var os: String {
        switch device.os {
        case .iOS: "iOS"
        case .android: "Android"
        case .macOS: "macOS"
        case .windows: "Windows"
        case .linux: "Linux"
        }
    }
    private var kind: String {
        switch device._type {
        case .native: "\(os) app"
        case .electron: "\(os) desktop app"
        case .web: "\(os) browser"
        }
    }
    private var symbol: String {
        switch device.os {
        case .iOS: device.name.localizedCaseInsensitiveContains("iPad") ? "ipad" : "iphone"
        case .android: "smartphone"
        case .macOS: "laptopcomputer"
        case .windows, .linux: "desktopcomputer"
        }
    }
}

/// The name this iPhone has in Sessions and in other devices' Play on. An empty name goes back to
/// the one it signs in with.
private struct RenameDevicePage: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    @Environment(\.dismiss) private var dismiss
    let device: Device
    let saved: () async -> Void
    @State private var name: String
    @State private var busy = false
    @State private var error: String?
    @FocusState private var focused: Bool

    init(device: Device, saved: @escaping () async -> Void) {
        self.device = device
        self.saved = saved
        _name = State(initialValue: device.name)
    }

    var body: some View {
        SettingsPage {
            SettingsCard {
                HStack(spacing: 12) {
                    TextField("Name", text: $name)
                        .font(.body)
                        .focused($focused)
                        .submitLabel(.done)
                        .onSubmit { Task { await save() } }
                        .onChange(of: name) { _, _ in error = nil }
                        .accessibilityLabel("Name")
                    if !name.isEmpty {
                        Button { name = "" } label: {
                            Image(systemName: "xmark.circle.fill").font(.system(size: 17)).foregroundStyle(Color(UIColor(hex: 0x9AA4B0)))
                                .frame(width: 44, height: 44)
                        }
                        .buttonStyle(.plain)
                        .accessibilityLabel("Clear")
                    }
                }
                .padding(.leading, 16).frame(height: 52)
            } footer: { error ?? "Your other devices show this name in Play on." }
            Button { Task { await save() } } label: {
                ZStack {
                    if busy { ProgressView().tint(Theme.onCoral) } else { Text("Save") }
                }
                .font(.headline).foregroundStyle(Theme.onCoral)
                .frame(maxWidth: .infinity).frame(height: 50)
                .background(Capsule().fill(accent.coral))
            }
            .buttonStyle(PressStyle())
            .disabled(busy)
        }
        .navigationTitle("Rename this \(UIDevice.current.model)")
        .plainBack("Sessions")
        .onAppear { focused = true }
    }

    private func save() async {
        guard let api = app.api, !busy else { return }
        busy = true
        defer { busy = false }
        let trimmed = name.trimmingCharacters(in: .whitespacesAndNewlines)
        do {
            _ = try await api.run {
                try await $0.renameDevice(path: .init(id: device.id), body: .json(.init(name: trimmed.isEmpty ? nil : trimmed))).ok
            }
            await saved()
            dismiss()
        } catch {
            Log.ui.error("rename device: \(error.localizedDescription, privacy: .public)")
            self.error = "Couldn’t rename this \(UIDevice.current.model). Try again."
        }
    }
}

/// "now", "5 min ago", "2 h ago", "yesterday", "4 days ago", "3 weeks ago", "2 months ago".
func ago(_ date: Date, now: Date = .now) -> String {
    let s = max(0, now.timeIntervalSince(date))
    switch s {
    case ..<60: return "now"
    case ..<3600: return "\(Int(s / 60)) min ago"
    case ..<86_400: return "\(Int(s / 3600)) h ago"
    case ..<172_800: return "yesterday"
    case ..<(86_400 * 14): return "\(Int(s / 86_400)) days ago"
    case ..<(86_400 * 60): return "\(Int(s / (86_400 * 7))) weeks ago"
    default:
        let m = Int(s / (86_400 * 30))
        return m < 24 ? "\(m) months ago" : "\(m / 12) years ago"
    }
}

typealias MusicFolder = Components.Schemas.MusicFolderDto
typealias SoundAnalysis = Components.Schemas.SoundAnalysisStatusDto

/// Polls an endpoint while a page is open: every 2 s while something is running, every 10 s otherwise.
@MainActor
private func poll(every busy: @escaping @MainActor () -> Bool, _ load: @escaping @MainActor () async -> Void) async {
    while !Task.isCancelled {
        await load()
        try? await Task.sleep(for: .seconds(busy() ? 2 : 10))
    }
}

/// The server's folders (not links), "Checked 2 h ago" or "Scanning · 840 of 1,350" with a bar,
/// then Scan all folders now. Adding a folder needs a folder picker that isn't designed yet.
private struct MusicFoldersPage: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    @Environment(\.colorScheme) private var scheme
    @State private var folders: [MusicFolder]?
    @State private var starting = false
    @State private var adding = false
    @State private var newPath = ""
    @State private var addError: String?

    /// #FF8A80 on dark; the darker light accent on light, for contrast on the light card.
    private var addColor: Color { scheme == .light ? accent.coral : Color(UIColor(hex: 0xFF8A80)) }

    private var scanning: Bool { folders?.contains { $0.scan.map { $0.completedAt == nil && !$0.isFailed } ?? false } ?? false }

    var body: some View {
        SettingsPage {
            if let folders {
                SettingsCard {
                    ForEach(folders, id: \.id) { f in folderRow(f, last: false) }
                    // Add folder, in the accent. The server's path is typed in (no picker yet).
                    Button { newPath = ""; adding = true } label: {
                        HStack(spacing: 8) {
                            Image(systemName: "plus").font(.system(size: 13, weight: .regular)).frame(width: 30, height: 30)
                                .background(RoundedRectangle(cornerRadius: 8, style: .continuous).fill(scheme == .light ? addColor.opacity(0.18) : Color(red: 1, green: 107 / 255, blue: 94 / 255).opacity(0.18)))
                            Text("Add folder").font(.body)
                            Spacer()
                        }
                        .foregroundStyle(addColor)
                        .padding(.leading, 16).padding(.trailing, 14).padding(.vertical, 6).frame(minHeight: 52).contentShape(Rectangle())
                    }
                    .buttonStyle(RowStyle())
                } footer: { "Folders on the server with your music. Coral adds new files from them." }
                SettingsCard {
                    Button { scanAll() } label: {
                        Text("Scan all folders now").font(.body)
                            .frame(maxWidth: .infinity).padding(.vertical, 6).frame(minHeight: 52).contentShape(Rectangle())
                    }
                    .buttonStyle(RowStyle())
                    .disabled(starting || scanning)
                    .opacity(starting || scanning ? 0.5 : 1)
                }
            } else {
                Spinner().frame(maxWidth: .infinity).padding(.top, 40)
            }
        }
        .navigationTitle("Music folders")
        .plainBack("Settings")
        .sheet(isPresented: $adding) {
            AddFolderSheet(path: $newPath, error: addError) { await add($0) }
        }
        .task {
            await poll(every: { scanning || starting }) {
                if let f = try? await app.api?.run({ try await $0.getMusicFolders().ok.body.json }) { folders = f }
            }
        }
    }

    private func folderRow(_ f: MusicFolder, last: Bool) -> some View {
        let scan = f.scan.flatMap { $0.completedAt == nil && !$0.isFailed ? $0 : nil }
        return HStack(alignment: .top, spacing: 12) {
            Image(systemName: "folder").font(.system(size: 15, weight: .medium)).frame(width: 30, height: 30)
                .background(RoundedRectangle(cornerRadius: 8, style: .continuous).fill(SettingsColor.tile))
                .padding(.top, 17)
            VStack(alignment: .leading, spacing: 0) {
                Text(f.path).font(.body).lineLimit(1).truncationMode(.middle)
                if let scan {
                    let done = Int(scan.tracksAdded + scan.tracksUpdated)
                    let total = max(Int(scan.expectedTracks), done)
                    Text("Scanning · \(done.formatted()) of \(total.formatted())").font(.footnote).foregroundStyle(Theme.accessoryDim)
                    ScanBar(fraction: total > 0 ? Double(done) / Double(total) : 0, height: 4).padding(.top, 6)
                } else {
                    // A folder never scanned since the server started recording it reports year 1.
                    Text(f.lastScan.timeIntervalSince1970 > 0 ? "Checked \(ago(f.lastScan))" : "Never checked")
                        .font(.footnote).foregroundStyle(Theme.accessoryDim)
                }
            }
            .padding(.vertical, 12)
            .frame(maxWidth: .infinity, alignment: .leading)
            .overlay(alignment: .bottom) { if !last { SettingsColor.line.frame(height: 0.5) } }
        }
        .padding(.leading, 16).padding(.trailing, 14)
        .frame(minHeight: 64)
        .accessibilityElement(children: .combine)
    }

    /// Adds the folder; true when the server took it (the sheet closes).
    private func add(_ path: String) async -> Bool {
        let path = path.trimmingCharacters(in: .whitespaces)
        guard !path.isEmpty else { return false }
        do {
            _ = try await app.api?.run { try await $0.addMusicFolder(body: .json(.init(path: path))).created.body.json }
            addError = nil
            newPath = ""
            folders = (try? await app.api?.run { try await $0.getMusicFolders().ok.body.json }) ?? folders
            return true
        } catch {
            addError = error.localizedDescription
            return false
        }
    }

    private func scanAll() {
        starting = true
        Task {
            _ = try? await app.api?.run { try await $0.runIndexer() }
            folders = (try? await app.api?.run { try await $0.getMusicFolders().ok.body.json }) ?? folders
            starting = false
        }
    }
}

/// Progress of the analysis, or "Up to date", then "Tracks at once".
private struct SoundAnalysisPage: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    @State private var status: SoundAnalysis?
    @State private var concurrency = 1
    @State private var saving: Task<Void, Never>?
    /// For the time-left estimate: the first count seen, and when.
    @State private var start: (count: Int, at: Date)?

    var body: some View {
        SettingsPage {
            Text("Coral listens to each track once to find music that sounds alike.")
                .font(.subheadline).foregroundStyle(Theme.accessoryDim).padding(.top, -16)
                .fixedSize(horizontal: false, vertical: true)
            if let status {
                progress(status)
                SettingsCard {
                    HStack(spacing: 8) {
                        Text("Tracks at once").font(.body)
                        Spacer(minLength: 8)
                        Text("\(concurrency)").font(.body).monospacedDigit()
                        PlusMinus(label: "Tracks analysed at once", value: $concurrency, range: 1...max(1, Int(status.cpuCores)))
                    }
                    .padding(.leading, 16).padding(.trailing, 14).padding(.vertical, 6).frame(minHeight: 52)
                } footer: {
                    "More is faster. It uses more of the server’s processor. The server has \(plural(Int(status.cpuCores), "core"))."
                }
            } else {
                Spinner().frame(maxWidth: .infinity).padding(.top, 40)
            }
        }
        .navigationTitle("Sound analysis")
        .plainBack("Settings")
        .task {
            await poll(every: { status?.analysing == true }) {
                guard let s = try? await app.api?.run({ try await $0.getSoundAnalysis().ok.body.json }) else { return }
                if status == nil { concurrency = Int(s.maxConcurrentInstances) }
                status = s
                let done = Int(s.analysedTracks)
                if start == nil || done < (start?.count ?? 0) { start = (done, .now) }
            }
        }
        .onChange(of: concurrency) { _, n in
            guard let s = status, n != Int(s.maxConcurrentInstances) else { return }
            saving?.cancel()
            saving = Task {
                try? await Task.sleep(for: .milliseconds(400))
                guard !Task.isCancelled else { return }
                _ = try? await app.api?.run { try await $0.setSoundAnalysisConcurrency(body: .json(.init(maxConcurrentInstances: Int32(n)))) }
            }
        }
    }

    @ViewBuilder private func progress(_ s: SoundAnalysis) -> some View {
        let done = Int(s.analysedTracks), total = Int(s.totalTracks)
        VStack(alignment: .leading, spacing: 0) {
            if s.analysing, total > 0 {
                ViewThatFits(in: .horizontal) {
                    HStack(alignment: .firstTextBaseline) {
                        Text("Analysing new tracks").font(.headline)
                        Spacer()
                        Text("\(done.formatted()) of \(total.formatted())").font(.subheadline).monospacedDigit()
                            .foregroundStyle(Theme.accessoryDim)
                    }
                    VStack(alignment: .leading, spacing: 2) {
                        Text("Analysing new tracks").font(.headline)
                        Text("\(done.formatted()) of \(total.formatted())").font(.subheadline).monospacedDigit()
                            .foregroundStyle(Theme.accessoryDim)
                    }
                }
                ScanBar(fraction: Double(done) / Double(total), height: 8).padding(.top, 12)
                if let left = timeLeft(done: done, total: total) {
                    Text(left).font(.footnote).foregroundStyle(Theme.accessoryDim).padding(.top, 10)
                }
            } else {
                HStack(spacing: 10) {
                    Image(systemName: "checkmark").font(.system(size: 17, weight: .semibold)).foregroundStyle(accent.coral)
                        .frame(width: 20, height: 20)
                    Text("Up to date").font(.headline)
                }
                Text("New tracks are analysed after each scan.").font(.subheadline).foregroundStyle(Theme.accessoryDim).padding(.top, 6)
            }
        }
        .padding(16)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(RoundedRectangle(cornerRadius: 16, style: .continuous).fill(SettingsColor.card))
        .overlay(RoundedRectangle(cornerRadius: 16, style: .continuous).strokeBorder(SettingsColor.ring, lineWidth: 1))
        .accessibilityElement(children: .combine)
    }

    /// The app's own estimate from the rate since the page opened: "About 40 min left".
    private func timeLeft(done: Int, total: Int) -> String? {
        guard let start, done > start.count else { return nil }
        let rate = Double(done - start.count) / Date.now.timeIntervalSince(start.at)
        let s = Double(total - done) / rate
        guard s.isFinite, s > 0 else { return nil }
        if s < 90 { return "About a minute left" }
        if s < 3600 { return "About \(Int((s / 60).rounded())) min left" }
        return "About \(String(format: "%.0f", s / 3600)) h left"
    }
}

struct ScanBar: View {
    @Environment(Accent.self) private var accent
    let fraction: Double
    let height: CGFloat
    var body: some View {
        GeometryReader { g in
            ZStack(alignment: .leading) {
                Capsule().fill(SettingsColor.tile.opacity(1.2))
                Capsule().fill(accent.coral).frame(width: g.size.width * min(1, max(0, fraction)))
            }
        }
        .frame(height: height)
    }
}

/// "− | +" in a 32pt capsule, white .12 with a top highlight.
private struct PlusMinus: View {
    let label: String
    @Binding var value: Int
    let range: ClosedRange<Int>
    var body: some View {
        HStack(spacing: 0) {
            step("minus", "Fewer", -1)
            Color(UIColor { $0.userInterfaceStyle == .light ? UIColor(hex: 0x111821, alpha: 0.14) : .white.withAlphaComponent(0.2) }).frame(width: 1, height: 18)
            step("plus", "More", 1)
        }
        .background(Capsule().fill(SettingsColor.tile))
        .overlay(Capsule().strokeBorder(LinearGradient(colors: [.white.opacity(0.14), .clear], startPoint: .top, endPoint: .init(x: 0.5, y: 0.1)), lineWidth: 1))
        .accessibilityElement()
        .accessibilityLabel(label)
        .accessibilityValue("\(value)")
        .accessibilityAdjustableAction { d in value = min(range.upperBound, max(range.lowerBound, value + (d == .increment ? 1 : -1))) }
    }

    private func step(_ symbol: String, _ name: String, _ d: Int) -> some View {
        let ok = range.contains(value + d)
        return Button { value += d } label: {
            Image(systemName: symbol).font(.system(size: 16, weight: .medium)).frame(width: 44, height: 32).contentShape(Rectangle())
        }
        .buttonStyle(PressStyle())
        .disabled(!ok).opacity(ok ? 1 : 0.35)
        .accessibilityLabel(name)
    }
}

/// Cancel, Add folder, Add; the path field and what it's for.
private struct AddFolderSheet: View {
    @Environment(Accent.self) private var accent
    @Environment(\.dismiss) private var dismiss
    @Binding var path: String
    let error: String?
    let add: (String) async -> Bool
    @State private var saving = false
    /// The path the server refused.
    @State private var failed: String?
    @FocusState private var focused: Bool

    var body: some View {
        let ok = !path.trimmingCharacters(in: .whitespaces).isEmpty && !saving
        VStack(alignment: .leading, spacing: 0) {
            HStack {
                Button("Cancel") { dismiss() }.font(.body).foregroundStyle(Theme.fg)
                Spacer()
                Button("Add") { submit() }.font(.headline).foregroundStyle(ok ? SheetInk2.create : NewPlaylistInk.disabled).disabled(!ok)
            }
            .overlay { SheetTitle(text: "Add folder") }
            .frame(height: 44).padding(.top, 12)
            // The placeholder shows the answer's shape, in the New playlist placeholder colours.
            TextField("", text: $path, prompt: Text("/path/to/music").foregroundStyle(NewPlaylistInk.placeholder))
                .accessibilityLabel("Folder on the server")
                .font(.body).autocorrectionDisabled().textInputAutocapitalization(.never)
                .focused($focused).submitLabel(.done).onSubmit { if ok { submit() } }
                .tint(FolderField.caret)
                .padding(.horizontal, 16).padding(.vertical, 6).frame(minHeight: 52)
                .background(RoundedRectangle(cornerRadius: 14, style: .continuous).fill(FolderField.fill))
                // A failed path: a 1.5pt edge in the error colour.
                .overlay(RoundedRectangle(cornerRadius: 14, style: .continuous)
                    .strokeBorder(failed == nil ? FolderField.edge : FolderField.error, lineWidth: failed == nil ? 1 : 1.5))
                .padding(.top, 20)
            Text(failed.map { "Coral can’t find \($0) on the server. Check the path and that the server can read it." } ?? "The folder’s path on the server")
                .font(.footnote).foregroundStyle(failed == nil ? SheetInk2.secondary : FolderField.error)
                .fixedSize(horizontal: false, vertical: true)
                .padding(.horizontal, 16).padding(.top, 8)
            Spacer()
        }
        .padding(.horizontal, 16)
        .presentationDetents([.large])
        .presentationBackground(SheetColor.card)
        .presentationDragIndicator(.visible)
        .onAppear { focused = true }
    }

    private func submit() {
        saving = true
        let tried = path.trimmingCharacters(in: .whitespaces)
        Task {
            if await add(path) { dismiss() } else { failed = tried }
            saving = false
        }
    }
}

/// The New playlist field's fill and edge; the error in #FF8A80 / #A3352E.
private enum FolderField {
    static func dyn(_ light: UIColor, _ dark: UIColor) -> Color { Color(UIColor { $0.userInterfaceStyle == .light ? light : dark }) }
    static let fill = SheetField.fill
    static let edge = SheetField.edge
    static let error = dyn(UIColor(hex: 0xA3352E), UIColor(hex: 0xFF8A80))
    static let caret = SheetField.caret
}

// MARK: Previews

#if DEBUG

/// Settings' last sections with fake values: both versions known, the server offline, and a server too old to say.
struct AboutPreview: View {
    let server: String?
    var body: some View {
        NavigationStack {
            SettingsPage {
                SettingsSection("App") {
                    SettingsCard {
                        SettingsLink(icon: "circle.lefthalf.filled", title: "Appearance", value: "Match iPhone") { EmptyView() }
                        SettingsLink(icon: "play", title: "Playback") { EmptyView() }
                        SettingsLink(icon: "slider.horizontal.3", title: "Equalizer", value: "Flat") { EmptyView() }
                        SettingsLink(icon: "arrow.down.to.line", title: "Downloads", value: "1.2 GB", last: true) { EmptyView() }
                    }
                }
                AboutSection(app: "0.2.0 · 10cfaac · 17 Dec 2026", server: server)
                SignOutCard()
            }
            .navigationTitle("Settings")
        }
        .environment(AppModel())
        .environment(Accent())
    }
}

#Preview("Both known") { AboutPreview(server: "0.2.0 · 4e4eeea · 16 Dec 2026").preferredColorScheme(.dark) }
#Preview("Both known, light") { AboutPreview(server: "0.2.0 · 4e4eeea · 16 Dec 2026").preferredColorScheme(.light) }
#Preview("Offline") { AboutPreview(server: "Offline").preferredColorScheme(.dark) }
#Preview("Offline, light") { AboutPreview(server: "Offline").preferredColorScheme(.light) }
#Preview("Older server") { AboutPreview(server: "Older version").preferredColorScheme(.dark) }
#Preview("Older server, light") { AboutPreview(server: "Older version").preferredColorScheme(.light) }
#endif
