import SwiftUI

// MARK: Previews

#if DEBUG

/// Settings' last sections with fake values: both versions known, the server offline, and a server too old to say.
struct AboutPreview: View {
    let server: String?
    /// Sign out's question open, with this many bytes of downloads.
    var asking: Int64?
    var body: some View {
        NavigationStack {
            SettingsPage {
                SettingsSection("App") {
                    SettingsCard {
                        SettingsLink(icon: "circle.lefthalf.filled", title: "Appearance", value: "Match iPhone") { EmptyView() }
                        SettingsLink(icon: "play", title: "Playback") { EmptyView() }
                        SettingsLink(icon: "slider.horizontal.3", title: "Equalizer", value: "Flat") { EmptyView() }
                        SettingsLink(icon: "arrow.down.to.line", title: "Downloads", value: byteSize(asking ?? 1_200_000_000), last: true) { EmptyView() }
                    }
                }
                AboutSection(app: "0.2.0 · 10cfaac · 17 Dec 2026", server: server)
                SignOutCard(asking: asking)
            }
            .navigationTitle("Settings")
        }
        .environment(AppModel())
        .environment(Accent())
    }
}

#Preview("Both known") { AboutPreview(server: "0.2.0 · 4e4eeea · 16 Dec 2026").preferredColorScheme(.dark) }
#Preview("Both known, light") { AboutPreview(server: "0.2.0 · 4e4eeea · 16 Dec 2026").preferredColorScheme(.light) }
#Preview("Sign out asks") { AboutPreview(server: "0.2.0 · 4e4eeea · 16 Dec 2026", asking: 158_000_000).preferredColorScheme(.dark) }
#Preview("Sign out asks, light") { AboutPreview(server: "0.2.0 · 4e4eeea · 16 Dec 2026", asking: 158_000_000).preferredColorScheme(.light) }
#Preview("Offline") { AboutPreview(server: "Offline").preferredColorScheme(.dark) }
#Preview("Offline, light") { AboutPreview(server: "Offline").preferredColorScheme(.light) }
#Preview("Older server") { AboutPreview(server: "Older version").preferredColorScheme(.dark) }
#Preview("Older server, light") { AboutPreview(server: "Older version").preferredColorScheme(.light) }
#endif
