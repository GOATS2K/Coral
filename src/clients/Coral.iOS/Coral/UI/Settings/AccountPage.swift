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
