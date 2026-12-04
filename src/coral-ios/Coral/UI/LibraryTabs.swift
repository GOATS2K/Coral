import SwiftUI

// MARK: Artists (R32Artists)

struct LetterJump: Equatable {
    let letter: String
    let id = UUID()
}

/// Every artist A to Z under letter headers: 48pt round picture, 17pt name, 15pt album count, 64pt rows with a
/// hairline. The A–Z index beside it lives in the hub (it mustn't scroll), and passes its picks in as `jump`.
struct ArtistsPage: View {
    @Environment(AppModel.self) private var app
    @AppStorage("artistsZToA") private var zToA = false
    @AppStorage("artistsDownloadedOnly") private var downloadedOnly = false
    let jump: LetterJump?

    var body: some View {
        // R83ArtistsDownloadedOnly: only artists with something on the phone; empty letters drop out.
        let kept = downloadedOnly ? app.downloadedArtistIds : []
        let all = downloadedOnly ? app.artists.filter { kept.contains($0.id) } : app.artists
        let artists = zToA ? Array(all.reversed()) : all
        let groups = Dictionary(grouping: artists) { Self.letter($0.name) }
        let letters = zToA ? Array(Self.letters(all).reversed()) : Self.letters(all)
        ScrollViewReader { proxy in
          VStack(alignment: .leading, spacing: 0) {
            // R83AlbumsNoneDownloaded, for artists: outside the list's padding so it sits where Albums' does (guardian 31).
            if !app.artists.isEmpty && all.isEmpty {
                DownloadedOnlyEmpty(title: "Nothing downloaded yet", action: "Show all artists") { downloadedOnly = false }
            }
            LazyVStack(alignment: .leading, spacing: 0) {
                if app.artists.isEmpty { LibraryStatus() }
                ForEach(letters, id: \.self) { l in
                    Text(l).font(.subheadline.weight(.semibold)).foregroundStyle(Theme.accessoryDim)
                        .frame(height: 38, alignment: .center)
                        .accessibilityAddTraits(.isHeader)
                        .id("letter-\(l)")
                    ForEach(groups[l] ?? []) { ArtistListRow(artist: $0) }
                }
            }
            .padding(.top, all.isEmpty && !app.artists.isEmpty ? 0 : -16)
            .padding(.trailing, 14)
          }
            .onChange(of: jump) { _, j in
                // The rail is always A–Z and # (R83 ruling): a letter with no artists goes to the next one that has some.
                guard let j else { return }
                let rail = Array("ABCDEFGHIJKLMNOPQRSTUVWXYZ").map(String.init) + ["#"]
                let order = zToA ? Array(rail.reversed()) : rail
                let from = order.firstIndex(of: j.letter) ?? 0
                if let target = order[from...].first(where: letters.contains) ?? letters.last {
                    proxy.scrollTo("letter-\(target)", anchor: .top)
                }
            }
        }
    }

    /// A–Z, then # for names that don't start with a letter.
    static func letter(_ name: String) -> String {
        let first = name.folding(options: [.diacriticInsensitive, .caseInsensitive], locale: nil).first.map { String($0).uppercased() } ?? "#"
        return ("A"..."Z").contains(first) && first.count == 1 ? first : "#"
    }

    static func letters(_ artists: [LibraryArtist]) -> [String] {
        let present = Set(artists.map { letter($0.name) })
        return (Array("ABCDEFGHIJKLMNOPQRSTUVWXYZ").map(String.init) + ["#"]).filter(present.contains)
    }
}

private struct ArtistListRow: View {
    @Environment(AppModel.self) private var app
    let artist: LibraryArtist
    var body: some View {
        Button { app.path.append(Route.artist(artist.id, artist.name)) } label: {
            HStack(spacing: 12) {
                Cover(url: app.api?.url(app.artistCover(artist.id)?.small), circle: true).frame(width: 48, height: 48)
                VStack(alignment: .leading, spacing: 0) {
                    Text(artist.name).font(.body).lineLimit(1)
                    Text(plural(artist.albums.count, "album")).font(.subheadline).foregroundStyle(Theme.accessoryDim)
                }
                Spacer(minLength: 0)
            }
            .padding(.vertical, 6).frame(minHeight: 64)
            .contentShape(Rectangle())
            .overlay(alignment: .bottom) { Hairline() }
        }
        .buttonStyle(RowStyle())
        .accessibilityLabel("\(artist.name), \(plural(artist.albums.count, "album"))")
        .greyed(app.greyed(artist: artist.id))
    }
}

/// R32 rows' 0.5pt separator: white .14 on dark, ink .14 on light.
struct Hairline: View {
    var body: some View { Theme.fg.opacity(0.14).frame(height: 0.5) }
}

/// The A–Z index on the right edge (as on Songs): tap or slide along it to jump to a letter.
struct LetterIndex: View {
    @Environment(Accent.self) private var accent
    let letters: [String]
    let pick: (LetterJump) -> Void
    @State private var last: String?
    private let row: CGFloat = 14

    var body: some View {
        if letters.count > 1 {
            VStack(spacing: 0) {
                ForEach(letters, id: \.self) { l in
                    Text(l).font(.caption2.weight(.semibold)).foregroundStyle(accent.coral).frame(width: 20, height: row)
                }
            }
            .padding(.vertical, 6)
            .contentShape(Rectangle())
            .gesture(DragGesture(minimumDistance: 0).onChanged { v in
                let i = Int((v.location.y - 6) / row)
                guard letters.indices.contains(i), letters[i] != last else { return }
                last = letters[i]
                UISelectionFeedbackGenerator().selectionChanged()
                pick(LetterJump(letter: letters[i]))
            }.onEnded { _ in last = nil })
            .padding(.trailing, 2)
            .accessibilityElement()
            .accessibilityLabel("Index")
            .accessibilityAdjustableAction { dir in
                let i = last.flatMap { letters.firstIndex(of: $0) } ?? -1
                let n = min(letters.count - 1, max(0, i + (dir == .increment ? 1 : -1)))
                last = letters[n]
                pick(LetterJump(letter: letters[n]))
            }
        }
    }
}

struct ArtistsSortButton: View {
    @AppStorage("artistsZToA") private var zToA = false
    @AppStorage("artistsDownloadedOnly") private var downloadedOnly = false
    @State private var open = false
    var body: some View {
        SortButton(label: zToA ? "Sort: name, Z to A" : "Sort: name, A to Z", filtered: downloadedOnly) { open = true }
            .accessibilityIdentifier("sort-artists")
            .sortMenu("Sort and filter artists", isPresented: $open, selection: $zToA, options: [(false, "Name, A to Z"), (true, "Name, Z to A")],
                      downloadedOnly: $downloadedOnly)
    }
}

// MARK: Albums (R32Albums, R32AlbumsList, R32AlbumsSort)

enum AlbumSort: String, CaseIterable {
    case added, title, artist, year, played
    var label: String {
        switch self {
        case .added: "Recently added"
        case .title: "Title"
        case .artist: "Artist"
        case .year: "Year"
        case .played: "Recently played"
        }
    }
}

/// Every album, newest added first by default: R17 discography cards in a grid, or 72pt rows with artist and year.
struct AlbumsPage: View {
    @Environment(AppModel.self) private var app
    @AppStorage("libraryLayout") private var layout = "list"
    @AppStorage("albumsSort") private var sort = AlbumSort.added
    @AppStorage("albumsDownloadedOnly") private var downloadedOnly = false

    var body: some View {
        // R83AlbumsDownloadedOnly: only albums with something on the phone.
        let albums = sorted(downloadedOnly ? app.albums.filter { app.hasFiles(album: $0.id) } : app.albums)
        VStack(spacing: 0) {
            if app.albums.isEmpty { LibraryStatus() } else if albums.isEmpty {
                // R83AlbumsNoneDownloaded.
                DownloadedOnlyEmpty(title: "Nothing downloaded yet", action: "Show all albums") { downloadedOnly = false }
            } else if layout == "grid" {
                LazyVGrid(columns: [GridItem(.flexible(), spacing: 16), GridItem(.flexible(), spacing: 16)], spacing: 20) {
                    ForEach(albums) { AlbumCard(album: $0, tinted: true) }
                }
            } else {
                LazyVStack(spacing: 0) {
                    ForEach(albums) { AlbumListRow(album: $0) }
                }
                .padding(.top, -8)
            }
        }
    }

    private func sorted(_ all: [Album]) -> [Album] {
        let byName = { (a: Album, b: Album) in a.name.localizedCaseInsensitiveCompare(b.name) == .orderedAscending }
        switch sort {
        case .added: return all
        case .title: return all.sorted(by: byName)
        case .artist:
            return all.sorted { a, b in
                let c = a.artistLine.localizedCaseInsensitiveCompare(b.artistLine)
                return c == .orderedSame ? a.releaseYear > b.releaseYear : c == .orderedAscending
            }
        case .year: return all.sorted { $0.releaseYear == $1.releaseYear ? byName($0, $1) : $0.releaseYear > $1.releaseYear }
        case .played:
            // Albums never played on this phone keep their recently-added order after the played ones.
            let played = app.history.albumPlayed
            return all.enumerated().sorted { a, b in
                let x = played[a.element.id] ?? 0, y = played[b.element.id] ?? 0
                return x == y ? a.offset < b.offset : x > y
            }.map(\.element)
        }
    }
}

private struct AlbumListRow: View {
    @Environment(AppModel.self) private var app
    let album: Album
    var body: some View {
        let subtitle = [album.artistLine, album.releaseYear > 0 ? String(album.releaseYear) : nil].compactMap { $0 }.joined(separator: " · ")
        Button { app.path.append(Route.album(album.id)) } label: {
            HStack(spacing: 12) {
                Cover(url: app.api?.url(album.artworks?.small), radius: 8).frame(width: 56, height: 56)
                VStack(alignment: .leading, spacing: 0) {
                    Text(album.name).font(.body).lineLimit(1)
                    Text(subtitle).font(.subheadline).foregroundStyle(Theme.accessoryDim).lineLimit(1)
                }
                Spacer(minLength: 0)
            }
            .padding(.vertical, 6).frame(minHeight: 72)
            .contentShape(Rectangle())
            .overlay(alignment: .bottom) { Hairline() }
        }
        .buttonStyle(RowStyle())
        .accessibilityLabel("\(album.name), \(subtitle)")
        .greyed(app.greyed(album: album.id))
    }
}

/// Sort menu, then the grid/list switch (R17Discography's `.lg` capsule).
struct AlbumsControls: View {
    @Environment(\.colorScheme) private var scheme
    @State private var sortOpen = false
    @AppStorage("libraryLayout") private var layout = "list"
    @AppStorage("albumsSort") private var sort = AlbumSort.added
    @AppStorage("albumsDownloadedOnly") private var downloadedOnly = false

    var body: some View {
        HStack(spacing: 8) {
            SortButton(label: "Sort: \(sort.label.lowercased())", filtered: downloadedOnly) { sortOpen = true }
                .accessibilityIdentifier("sort-albums")
                .sortMenu("Sort and filter albums", isPresented: $sortOpen, selection: $sort, options: AlbumSort.allCases.map { ($0, $0.label) },
                          downloadedOnly: $downloadedOnly)
            HStack(spacing: 2) {
                segment("square.grid.2x2", "grid", "Grid")
                segment("layout-list", "list", "List")
            }
            .padding(4)
            .background(LgGlass())
        }
    }

    private func segment(_ symbol: String, _ value: String, _ label: String) -> some View {
        let on = layout == value
        let light = scheme == .light
        return Button { layout = value } label: {
            Group {
                if symbol == "layout-list" {
                    Image(symbol).resizable().renderingMode(.template).frame(width: 20, height: 20)
                } else {
                    Image(systemName: symbol).font(.system(size: 17, weight: .medium))
                }
            }
            .foregroundStyle(Theme.fg)
            .frame(width: 44, height: 36)
            .background(Capsule().fill(on ? AnyShapeStyle(PagePill.fill(light)) : AnyShapeStyle(Color.clear)))
            .overlay(Capsule().strokeBorder(PagePill.sheen(light, hidden: !on), lineWidth: 1))
        }
        .buttonStyle(PressStyle())
        .accessibilityLabel(label)
        .accessibilityAddTraits(on ? .isSelected : [])
    }
}

/// R32AlbumsSort: a 250pt glass menu under the header, 44pt rows with a check on the current one, over the page
/// dimmed by rgba(4,6,9,.25). Tapping outside closes it.
struct SortMenu<Value: Hashable>: View {
    let title: String
    let options: [(Value, String)]
    @Binding var selection: Value
    @Binding var isPresented: Bool
    /// R62PlaylistsSort: under a sort button at the right of the bar.
    var trailing = false
    /// R83AlbumsFilterMenu: "Downloaded only", a checkbox in its own section above the sort options.
    var downloadedOnly: Binding<Bool>? = nil
    @State private var shown = false

    var body: some View {
        ZStack(alignment: trailing ? .topTrailing : .topLeading) {
            // R62PlaylistsSortLight: a faint ink scrim on light.
            Color(UIColor { $0.userInterfaceStyle == .light ? UIColor(hex: 0x111821, alpha: 0.08) : UIColor(hex: 0x040609, alpha: 0.25) }).opacity(shown ? 1 : 0)
                .contentShape(Rectangle())
                .onTapGesture { close() }
                .accessibilityLabel("Close menu")
                .accessibilityAddTraits(.isButton)
            VStack(spacing: 0) {
                if let downloadedOnly {
                    Button { downloadedOnly.wrappedValue.toggle(); close() } label: {
                        HStack(spacing: 10) {
                            Image(systemName: "checkmark").font(.system(size: 15, weight: .bold))
                                .frame(width: 18).opacity(downloadedOnly.wrappedValue ? 1 : 0)
                            Text("Downloaded only").font(.body)
                            Spacer(minLength: 0)
                            Image(systemName: "arrow.down.to.line").font(.system(size: 16, weight: .semibold)).frame(width: 18)
                        }
                        .padding(.horizontal, 16).frame(height: 44)
                        .contentShape(Rectangle())
                    }
                    .buttonStyle(RowStyle())
                    .accessibilityAddTraits(downloadedOnly.wrappedValue ? .isSelected : [])
                    // The board's 8pt section gap: black .22 on dark, ink .06 on light.
                    Color(UIColor { $0.userInterfaceStyle == .light ? UIColor(hex: 0x111821, alpha: 0.06) : UIColor(white: 0, alpha: 0.22) })
                        .frame(height: 8).accessibilityHidden(true)
                }
                ForEach(Array(options.enumerated()), id: \.offset) { i, o in
                    Button { selection = o.0; close() } label: {
                        HStack(spacing: 10) {
                            Image(systemName: "checkmark").font(.system(size: 15, weight: .bold))
                                .frame(width: 18).opacity(selection == o.0 ? 1 : 0)
                            Text(o.1).font(.body)
                            Spacer(minLength: 0)
                        }
                        .padding(.horizontal, 16).frame(height: 44)
                        .contentShape(Rectangle())
                        .overlay(alignment: .bottom) { if i < options.count - 1 { Self.separator.frame(height: 0.5) } }
                    }
                    .buttonStyle(RowStyle())
                    .accessibilityAddTraits(selection == o.0 ? .isSelected : [])
                }
            }
            .foregroundStyle(Theme.fg)
            .frame(width: 250)
            .background(RoundedRectangle(cornerRadius: 16, style: .continuous).fill(.ultraThinMaterial)
                .overlay(RoundedRectangle(cornerRadius: 16, style: .continuous).fill(Self.fill)))
            .clipShape(RoundedRectangle(cornerRadius: 16, style: .continuous))
            .shadow(color: Color(UIColor { $0.userInterfaceStyle == .light ? UIColor(hex: 0x111821, alpha: 0.18) : UIColor(white: 0, alpha: 0.45) }), radius: 20, y: 12)
            .scaleEffect(shown ? 1 : 0.9, anchor: trailing ? .topTrailing : .topLeading)
            .opacity(shown ? 1 : 0)
            .padding(trailing ? .trailing : .leading, 16).padding(.top, 92)
            .accessibilityElement(children: .contain)
            .accessibilityLabel(title)
        }
        .ignoresSafeArea()
        .presentationBackground(.clear)
        .onAppear { withAnimation(Theme.ease) { shown = true } }
    }

    private func close() {
        withAnimation(.easeOut(duration: 0.15)) { shown = false } completion: {
            var t = Transaction(); t.disablesAnimations = true
            withTransaction(t) { isPresented = false }
        }
    }

    static var fill: Color { Color(UIColor { $0.userInterfaceStyle == .light ? UIColor(hex: 0xFAFBFC, alpha: 0.86) : UIColor(hex: 0x262C34, alpha: 0.9) }) }
    static var separator: Color { Color(UIColor { $0.userInterfaceStyle == .light ? UIColor(hex: 0x111821, alpha: 0.12) : UIColor(white: 1, alpha: 0.12) }) }
}

extension View {
    /// Presents a SortMenu over everything, without the cover's slide-up.
    func sortMenu<Value: Hashable>(_ title: String, isPresented: Binding<Bool>, selection: Binding<Value>, options: [(Value, String)], trailing: Bool = false,
                                   downloadedOnly: Binding<Bool>? = nil) -> some View {
        fullScreenCover(isPresented: isPresented) {
            SortMenu(title: title, options: options, selection: selection, isPresented: isPresented, trailing: trailing, downloadedOnly: downloadedOnly)
        }
        .transaction { $0.disablesAnimations = true }
    }
}

/// R32's sort button: a plain 44pt glyph.
struct SortButton: View {
    @Environment(\.colorScheme) private var scheme
    let label: String
    /// R83AlbumsDownloadedOnly: while "Downloaded only" is on, the button is a filled accent circle.
    var filtered = false
    let action: () -> Void
    var body: some View {
        let light = scheme == .light
        Button(action: action) {
            // R26Playlists / R32Albums: a plain glyph, no glass circle.
            Image(systemName: "arrow.up.arrow.down").font(.system(size: 17, weight: .medium))
                .foregroundStyle(filtered ? (light ? Color.white : Color(UIColor(hex: 0x10141A))) : Theme.fg)
                .frame(width: 44, height: 44)
                .background(Circle().fill(filtered ? Color(UIColor(hex: light ? 0x7C403C : 0xFF6B5E)) : .clear))
        }
        .buttonStyle(PressStyle())
        .accessibilityLabel(filtered ? "\(label). Showing downloaded only" : label)
    }
}
