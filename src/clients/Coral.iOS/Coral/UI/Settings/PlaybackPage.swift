import SwiftUI

struct PlaybackPage: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    var body: some View {
        @Bindable var settings = app.settings
        SettingsPage {
            SettingsCard {
                Toggle(isOn: $settings.gapless) { Text("Gapless playback").font(.body) }
                    .tint(accent.coral)
                    .padding(.horizontal, 16).padding(.vertical, 6).frame(minHeight: 52)
            }
            SettingsCard {
                SettingsStepperRow(title: "Load ahead", text: plural(app.settings.loadAhead, "track"), label: "Tracks to load ahead",
                                   value: $settings.loadAhead, range: AppSettings.loadAheadRange)
            } footer: { "How many upcoming tracks Coral downloads before they play. More helps on a weak connection." }
            SettingsSection("Streaming quality") {
                SettingsCard {
                    SettingsLink(title: "Wi-Fi", value: app.settings.wifiQuality.rawValue) { QualityPage(title: "Wi-Fi", mobile: false) }
                    SettingsLink(title: "Mobile data", value: app.settings.mobileQuality.rawValue, last: true) { QualityPage(title: "Mobile data", mobile: true) }
                } footer: { "Low Data Mode uses the Mobile data quality." }
            }
        }
        .navigationTitle("Playback")
        .plainBack("Settings")
    }
}
