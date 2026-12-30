import SwiftUI

/// Light or Dark as two previews, Match iPhone (off by default), and how Now playing shows a long title (two previews).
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
            SettingsSection("Key notation") {
                SettingsCard {
                    ForEach(KeyNotation.allCases, id: \.self) { n in
                        notationRow(n)
                        if n != KeyNotation.allCases.last { SettingsSeparator(inset: 16) }
                    }
                }
            }
        }
        .navigationTitle("Appearance")
        .plainBack("Settings")
    }

    /// "Camelot  8A", with an accent check on the chosen one.
    private func notationRow(_ n: KeyNotation) -> some View {
        let chosen = app.settings.keyNotation == n
        return Button { app.settings.keyNotation = n } label: {
            HStack(spacing: 12) {
                LargeTextRow {
                    Text(n.rawValue)
                } trailing: {
                    Text(n.example).foregroundStyle(SettingsColor.value)
                }
                Image(systemName: "checkmark").font(.callout.weight(.semibold)).foregroundStyle(accent.coral).opacity(chosen ? 1 : 0)
            }
            .font(.body)
            .padding(.horizontal, 16).padding(.vertical, 6).frame(minHeight: 52).contentShape(Rectangle())
        }
        .buttonStyle(RowStyle())
        .accessibilityAddTraits(chosen ? .isSelected : [])
    }

    /// A small Now playing in the theme in use: a cover, a long title shown the chosen way (the scrolling one moves),
    /// the artist and the seek bar; the same frame, name and choice mark as the theme previews.
    private func titlePreview(_ t: NowPlayingTitle) -> some View {
        let chosen = app.settings.nowPlayingTitle == t
        let light = scheme == .light
        let ink = light ? Color(UIColor(hex: 0x10141A)) : Color(UIColor(hex: 0xEEF2F6))
        let title = "Back to the Street (feat. Philippa Hanna) (Nu:Tone Remix)"
        return Button { app.settings.nowPlayingTitle = t } label: {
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
        let chosen = app.settings.nowPlayingTime == t
        return Button { app.settings.nowPlayingTime = t } label: {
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
