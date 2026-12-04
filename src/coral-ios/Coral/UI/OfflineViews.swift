import SwiftUI

// Offline, from the Final page: R24HubOffline, R24OfflineInfo, R24AlbumOffline, R24AlbumOfflineTap, R24BackOnline.

/// The small pill at the top of a page: "Offline" (tap for what it means) or, briefly, "Back online".
struct OfflinePill: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    @Environment(\.colorScheme) private var scheme

    var body: some View {
        if app.offline || app.backOnline {
            Button { if app.offline { withAnimation(Theme.ease) { app.offlineInfo = true } } } label: {
                HStack(spacing: 6) {
                    Image(systemName: app.offline ? "icloud.slash" : "icloud").font(.system(size: 13, weight: .semibold))
                    Text(app.offline ? "Offline" : "Back online").font(.footnote.weight(.semibold))
                }
                .foregroundStyle(app.offline ? Theme.fg : accent.lit)
                .padding(.horizontal, 10).padding(.vertical, 4).frame(minHeight: 28)
                .background(Capsule().fill(.ultraThinMaterial))
                .overlay(Capsule().strokeBorder(PagePill.glassEdge(scheme == .light), lineWidth: 1))
                .frame(height: 44).contentShape(Rectangle())
            }
            .buttonStyle(PressStyle())
            .accessibilityLabel(app.offline ? "Offline" : "Back online")
            .accessibilityHint(app.offline ? "What offline means" : "")
            .transition(.opacity)
        }
    }
}

/// R24OfflineInfo: what offline means, with Downloads and Try again: a glass card under the pill, the page dimmed.
/// Drawn over the whole app (a popover inside the hub's paging scroll view reset its page).
struct OfflineInfo: View {
    @Environment(AppModel.self) private var app
    @Environment(\.colorScheme) private var scheme
    @State private var trying = false

    private func close() { withAnimation(Theme.ease) { app.offlineInfo = false } }

    var body: some View {
        if app.offlineInfo {
            ZStack(alignment: .topLeading) {
                Color.black.opacity(0.35).ignoresSafeArea().onTapGesture { close() }.accessibilityHidden(true)
                card.padding(.top, 50).padding(.horizontal, 10)
            }
            .transition(.opacity)
            .onChange(of: app.offline) { _, off in if !off { close() } }
        }
    }

    private var card: some View {
        VStack(alignment: .leading, spacing: 6) {
            Label("Can’t reach \(app.serverHost)", systemImage: "icloud.slash").font(.headline)
            Text("Your downloads still play. Everything else comes back when the server does.")
                .font(.subheadline).foregroundStyle(Theme.dim).fixedSize(horizontal: false, vertical: true)
            HStack(spacing: 8) {
                // Bug 5: Downloads opens the downloads page itself, not the top of Settings.
                Button { close(); app.settingsOpensDownloads = true; app.accountOpen = true } label: { pill("Downloads") }
                Button {
                    trying = true
                    Task { await app.checkServer(); trying = false; if !app.offline { close() } }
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

/// R24AlbumOfflineTap's notice, near the top, gone after three seconds.
struct ToastView: View {
    @Environment(AppModel.self) private var app
    var body: some View {
        if let t = app.toast {
            HStack(spacing: 12) {
                Image(systemName: t.symbol).font(.system(size: 18)).foregroundStyle(Theme.dim)
                VStack(alignment: .leading, spacing: 1) {
                    Text(t.title).font(.subheadline.weight(.semibold)).lineLimit(1)
                    if let d = t.detail { Text(d).font(.footnote).foregroundStyle(Theme.dim) }
                }
                Spacer(minLength: 0)
            }
            .padding(.horizontal, 16).padding(.vertical, 12)
            .background(RoundedRectangle(cornerRadius: 18, style: .continuous).fill(.regularMaterial))
            .overlay(RoundedRectangle(cornerRadius: 18, style: .continuous).strokeBorder(Theme.edge, lineWidth: 1))
            .padding(.horizontal, 16)
            .transition(.move(edge: .top).combined(with: .opacity))
            .task(id: t.id) {
                UIAccessibility.post(notification: .announcement, argument: [t.title, t.detail].compactMap { $0 }.joined(separator: ". "))
                try? await Task.sleep(for: .seconds(3))
                if app.toast?.id == t.id { withAnimation(Theme.ease) { app.toast = nil } }
            }
            .onTapGesture { withAnimation(Theme.ease) { app.toast = nil } }
        }
    }
}

/// R23PlayingNextAdded: a 44pt glass pill centred above the mini player: the track's round thumb, the action,
/// a hairline and Undo in the accent. Gone after four seconds.
struct QueueNoticeView: View {
    @Environment(AppModel.self) private var app
    @Environment(Player.self) private var player
    @Environment(Accent.self) private var accent
    @Environment(\.colorScheme) private var scheme

    var body: some View {
        if let n = app.queueNotice {
            HStack(spacing: 10) {
                Cover(url: app.api?.url(n.artwork?.small), radius: 16).frame(width: 32, height: 32).clipShape(Circle())
                // R59AddedToPlaylist: long playlist names truncate past ~220pt.
                Text(n.text).font(.subheadline.weight(.semibold)).lineLimit(1).frame(maxWidth: 220, alignment: .leading).fixedSize(horizontal: false, vertical: true)
                if n.undo != nil || n.undoPlaylist != nil {
                    (scheme == .light ? Color(UIColor(hex: 0x111821)).opacity(0.2) : Color.white.opacity(0.25)).frame(width: 1, height: 18)
                    Button("Undo") {
                        if let undo = n.undo { player.removeItem(undo) }
                        if let add = n.undoPlaylist { Task { await app.playlists.undoAdd(add) } }
                        withAnimation(Theme.ease) { app.queueNotice = nil }
                    }
                    .font(.subheadline).foregroundStyle(accent.litText)
                }
            }
            .padding(.leading, 6).padding(.trailing, 18).frame(height: 44)
            .background(Capsule().fill(.regularMaterial))
            .overlay(Capsule().strokeBorder(Theme.edge, lineWidth: 1))
            .shadow(color: .black.opacity(0.25), radius: 12, y: 6)
            .transition(.move(edge: .bottom).combined(with: .opacity))
            .task(id: n.id) {
                UIAccessibility.post(notification: .announcement, argument: n.text)
                try? await Task.sleep(for: .seconds(4))
                if app.queueNotice?.id == n.id { withAnimation(Theme.ease) { app.queueNotice = nil } }
            }
        }
    }
}
