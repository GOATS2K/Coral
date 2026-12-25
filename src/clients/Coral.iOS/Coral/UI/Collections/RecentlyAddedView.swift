import SwiftUI

// MARK: Recently added

struct RecentlyAddedView: View {
    @Environment(\.tabSection) private var section
    @Environment(Lighting.self) private var lighting: Lighting?
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent

    var body: some View {
        // Every album has a date added: the list as it is, newest first.
        let albums = app.catalog.albums
        CollectionPage(route: .recentlyAdded, title: "Recently added") {
            ForEach(DayGroup.added(Array(albums.prefix(120)), date: { Self.added($0) ?? .distantPast }), id: \.title) { g in
                CardSection(title: g.title) {
                    ForEach(g.items) { a in AlbumCard(album: a, tinted: true) }
                }
            }
            if albums.isEmpty { LibraryStatus(section: .albums).padding(.top, 20) }
        }
        .onAppear { lighting?.lightPage(app.api?.url(albums.first?.artworks?.medium), in: section) }
    }

    static func added(_ a: Album) -> Date? {
        a.createdAt
    }
}
