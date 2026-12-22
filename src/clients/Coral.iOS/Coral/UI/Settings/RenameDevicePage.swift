import SwiftUI

/// The name this iPhone has in Sessions and in other devices' Play on. An empty name goes back to
/// the one it signs in with.
struct RenameDevicePage: View {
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
