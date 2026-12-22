import SwiftUI

/// Light or Dark as two previews, and Match iPhone (off by default).
struct AppearancePage: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    @Environment(\.colorScheme) private var scheme

    var body: some View {
        // With Match iPhone on, the preview of whatever the iPhone is using now shows as chosen.
        let chosen: ThemeChoice = app.settings.theme == .system ? (scheme == .light ? .light : .dark) : app.settings.theme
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
                Toggle(isOn: Binding(get: { app.settings.theme == .system },
                                     set: { app.settings.theme = $0 ? .system : (scheme == .light ? .light : .dark) })) {
                    Text("Match iPhone").font(.body)
                }
                .tint(accent.coral)
                .padding(.horizontal, 16).padding(.vertical, 6).frame(minHeight: 52)
            } footer: { "Follows the iPhone’s own light and dark setting." }
        }
        .navigationTitle("Appearance")
        .plainBack("Settings")
    }

    private func preview(_ t: ThemeChoice, chosen: Bool) -> some View {
        let light = t == .light
        let ink = light ? Color(UIColor(hex: 0x10141A)) : Color(UIColor(hex: 0xEEF2F6))
        let swatches: [UInt32] = [0xFF6B5E, 0x6B8FCB, 0xC8A46E, 0x7FB08E]
        return Button { app.settings.theme = t } label: {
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
