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
    @State private var showFolders = false

    var body: some View {
        stack
            // Settings covers the app's own notices: the hidden-track and offline notices show over every page here.
            .overlay(alignment: .bottom) { QueueNoticeView().padding(.bottom, 24).animation(Theme.ease, value: app.nav.queueNotice) }
            .overlay(alignment: .bottom) { ToastView().padding(.bottom, 24).animation(Theme.ease, value: app.nav.toast) }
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
                        .padding(.horizontal, 12).padding(.vertical, 6).frame(minHeight: 76).contentShape(Rectangle())
                    }
                    .buttonStyle(RowStyle())
                    .accessibilityLabel("\(app.username), \(app.role?.rawValue ?? ""). Account")
                    SettingsSeparator(inset: 0)
                    SettingsLink(icon: "laptopcomputer.and.iphone", title: "Sessions", value: sessions.map(String.init)) { SessionsPage() }
                    // Hidden from recommendations: the count, no value at 0. Offline greyed,
                    // and a tap says why it doesn't open.
                    let hiddenCount = app.recommendations.hidden.count
                    SettingsLink(icon: "circle.slash", title: "Hidden from recommendations", value: hiddenCount > 0 ? String(hiddenCount) : nil,
                                 last: true, largest: .accessibility3, offline: app.reachability.offline ? { _ = app.recommendations.explainOffline() } : nil) { HiddenTracksPage() }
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
                        SettingsLink(icon: "circle.lefthalf.filled", title: "Appearance", value: app.settings.theme == .system ? "Match iPhone" : app.settings.theme.rawValue) { AppearancePage() }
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
            .navigationDestination(isPresented: $showFolders) { MusicFoldersPage() }
            // About's Server row, beside the other loads so a slow answer holds up nothing. A failure never fails
            // the page: the row says why.
            .task {
                guard let api = app.api else { return }
                do { serverVersion = serverVersionText(.success(try await api.run { try await $0.serverVersion().ok.body.json })) }
                catch { serverVersion = serverVersionText(.failure(error as? APIError ?? .server(""))) }
            }
            .onAppear { if app.nav.settingsOpensDownloads { app.nav.settingsOpensDownloads = false; showDownloads = true } }
            .onAppear { if app.nav.settingsOpensFolders { app.nav.settingsOpensFolders = false; showFolders = true } }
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
