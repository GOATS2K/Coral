import SwiftUI

// MARK: Recently played

typealias RecentlyPlayed = Components.Schemas.RecentlyPlayedDto

struct RecentlyPlayedView: View {
    @Environment(\.tabSection) private var section
    @Environment(Lighting.self) private var lighting: Lighting?
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    @State private var items: [RecentlyPlayed]?
    @State private var error: String?

    var body: some View {
        CollectionPage(route: .recentlyPlayed, title: "Recently played") {
            ForEach(DayGroup.recent(items ?? [], date: \.lastPlayedAt), id: \.title) { g in
                CardSection(title: g.title) {
                    ForEach(g.items, id: \.id) { r in card(r) }
                }
            }
            if let error, items == nil {
                PageError(message: error) { self.error = nil; Task { await load() } }.padding(.top, 20)
            } else if items == nil {
                Spinner(ring: Theme.track, head: accent.secondary).frame(maxWidth: .infinity).padding(.top, 30)
            } else if items?.isEmpty == true {
                Text("Albums and playlists you play appear here.").font(.subheadline).foregroundStyle(accent.secondary).padding(.top, 20)
            }
        }
        .task { await load() }
    }

    private func card(_ r: RecentlyPlayed) -> some View {
        Button {
            app.nav.path.append(r.kind == .playlist ? Route.userPlaylist(r.id) : Route.album(r.id))
        } label: {
            VStack(alignment: .leading, spacing: 0) {
                Group {
                    if r.kind == .playlist {
                        PlaylistArt(artworks: r.artworks).aspectRatio(1, contentMode: .fit)
                            .clipShape(RoundedRectangle(cornerRadius: 12, style: .continuous))
                    } else {
                        Cover(url: app.api?.url(r.artworks.first?.medium), radius: 12, cardShadow: true)
                    }
                }
                .padding(.bottom, 8)
                Text(r.name).font(.subheadline.weight(.semibold)).lineLimit(1)
                Text(r.subtitle).font(.footnote).foregroundStyle(accent.secondary).lineLimit(1)
            }
        }
        .buttonStyle(PressStyle())
        .accessibilityLabel("\(r.name), \(r.subtitle)")
    }

    private func load() async {
        // Task 105: the first-load limit (4 s), then the page error.
        do { items = try await app.api?.run(timeout: CoralAPI.firstLoadTimeout) { try await $0.recentlyPlayed(query: .init(limit: 60)).ok.body.json } }
        catch { if !Task.isCancelled { self.error = error.localizedDescription } }
        lighting?.lightPage(app.api?.url(items?.first?.artworks.first?.medium), in: section)
    }
}
