import SwiftUI

// MARK: Sessions, Music folders, Sound analysis

typealias Device = Components.Schemas.DeviceDto

/// This device on its own, then the others; swipe one to sign it out, or sign them all out.
struct SessionsPage: View {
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
