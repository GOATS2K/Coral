import SwiftUI

// MARK: Pages

struct AccountPage: View {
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

struct Avatar: View {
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

struct SignOutCard: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    @State private var asks: Bool
    /// The size in the question. Kept, so it doesn't drop to zero while the sheet closes.
    @State private var bytes: Int64

    /// `asking`: previews and shots start with the question open, with this size.
    init(asking: Int64? = nil) {
        _asks = State(initialValue: asking != nil)
        _bytes = State(initialValue: asking ?? 0)
    }

    var body: some View {
        SettingsCard {
            // Sign out deletes the downloads, so it asks first when there are any on the phone.
            Button {
                Task {
                    // Right after launch the saved list may still load.
                    await app.downloads.listed()
                    bytes = app.downloads.bytesOnDisk
                    if bytes > 0 { asks = true } else { app.signOut() }
                }
            } label: {
                Text("Sign out").font(.body).foregroundStyle(accent.coral)
                    .frame(maxWidth: .infinity).padding(.vertical, 6).frame(minHeight: 52).contentShape(Rectangle())
            }
            .buttonStyle(RowStyle())
        }
        .bottomActionSheet(isPresented: $asks, message: "Signing out also removes \(byteSize(bytes)) of downloads from this iPhone.",
                           action: "Sign out") { app.signOut() }
    }
}
