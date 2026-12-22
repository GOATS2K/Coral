import SwiftUI

struct QualityPage: View {
    @Environment(AppModel.self) private var app
    let title: String
    let mobile: Bool
    var body: some View {
        @Bindable var app = app
        SettingsPage {
            SettingsCard {
                Checklist(options: StreamQuality.allCases, selection: mobile ? $app.mobileQuality : $app.wifiQuality)
            } footer: {
                "Original quality plays your files as they are. AAC uses less data."
            }
        }
        .navigationTitle(title)
        .plainBack("Playback")
    }
}
