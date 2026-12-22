import SwiftUI

struct PlaybackPage: View {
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
