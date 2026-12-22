import SwiftUI

struct ChangePasswordPage: View {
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
