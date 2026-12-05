import SwiftUI

/// The album "sleeve": full-bleed art stays put while a glass panel scrolls up over it, and the art dims
/// as it is covered. Playlists use the same object with a mosaic.
struct Sleeve<Art: View, Panel: View>: View {
    @ViewBuilder let art: Art
    @ViewBuilder let panel: Panel
    @State private var pageScroll = SheetScroll()

    var body: some View {
        GeometryReader { geo in
            let w = geo.size.width
            ZStack(alignment: .topLeading) {
                art.frame(width: w, height: w).clipped()
                    .overlay(OffsetReader(scroll: pageScroll) { y in Theme.ground.opacity(min(0.85, max(0, y / w))) })
                    .ignoresSafeArea(edges: .top)
                ScrollView(showsIndicators: false) {
                    VStack(spacing: 0) {
                        Color.clear.frame(height: w - 28 - geo.safeAreaInsets.top)
                        VStack(alignment: .leading, spacing: 0) { panel }
                            .padding(.horizontal, 24).padding(.top, 22).padding(.bottom, 120)
                            .frame(maxWidth: .infinity, minHeight: geo.size.height + geo.safeAreaInsets.bottom, alignment: .top)
                            .glass(UnevenRoundedRectangle(topLeadingRadius: 28, topTrailingRadius: 28, style: .continuous))
                    }
                }
                .onScrollGeometryChange(for: CGFloat.self) { $0.contentOffset.y + $0.contentInsets.top } action: { _, y in pageScroll.y = y }
                FloatingBack()
            }
        }
        .background(Theme.ground.opacity(0.001))
        .toolbar(.hidden, for: .navigationBar)
    }
}

/// Title block shared by album and playlist: name, by-line, meta, shuffle and play.
struct SleeveHead: View {
    let title: String
    let by: String
    let meta: String
    var onBy: (() -> Void)? = nil
    let shuffle: () -> Void
    let play: () -> Void

    var body: some View {
        HStack(spacing: 8) {
            VStack(alignment: .leading, spacing: 2) {
                Text(title).font(.title.weight(.bold)).tracking(-0.5).fixedSize(horizontal: false, vertical: true)
                if let onBy {
                    Button(action: onBy) { Text(by).font(.callout).foregroundStyle(Theme.dim).multilineTextAlignment(.leading) }.buttonStyle(.plain)
                } else {
                    Text(by).font(.callout).foregroundStyle(Theme.dim)
                }
                Text(meta).font(.footnote).monospacedDigit().foregroundStyle(Theme.dim)
            }
            .frame(maxWidth: .infinity, alignment: .leading)
            IconButton(symbol: "shuffle", size: 18, weight: .medium, label: "Shuffle", action: shuffle)
            CoralButton(symbol: "play.fill", iconSize: 24, label: "Play", action: play)
        }
    }
}

/// final46: one duration format for album, playlist and queue headers. "1 h 15 min", a whole hour "2 h", under an hour
/// whole minutes floored ("59 min"), under a minute seconds ("24 sec", never "0 min"). Spoken, the words are in full
/// ("1 hour 15 minutes", "24 seconds").
func durationText(_ seconds: Int, spoken: Bool = false) -> String {
    let s = max(seconds, 0), h = s / 3600, m = s % 3600 / 60
    if spoken {
        if h > 0 { return m > 0 ? "\(plural(h, "hour")) \(plural(m, "minute"))" : plural(h, "hour") }
        return m > 0 ? plural(m, "minute") : plural(s, "second")
    }
    if h > 0 { return m > 0 ? "\(h) h \(m) min" : "\(h) h" }
    return m > 0 ? "\(m) min" : "\(s) sec"
}

