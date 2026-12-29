import SwiftUI

/// The tracks a mix's tune can be, best first. A tap picks one.
struct ChooseTrackSheet: View {
    @Environment(AppModel.self) private var app
    @Environment(\.dismiss) private var dismiss
    let tune: MixTune
    let pick: (Components.Schemas.TrackDto) -> Void

    var body: some View {
        VStack(spacing: 0) {
            SheetBar(title: "Choose track") { Button("Cancel") { dismiss() }.font(.body).foregroundStyle(Theme.fg) } trailing: {}
            ScrollView {
                VStack(alignment: .leading, spacing: 0) {
                    Text("\(tune.matches.count) matches at \(fmt(Double(tune.start)))").font(.subheadline).monospacedDigit()
                        .foregroundStyle(SheetInk2.secondary).padding(.vertical, 8)
                    ForEach(tune.matches, id: \.id) { row($0) }
                }
                .padding(.horizontal, 16)
            }
        }
        .presentationDetents([.medium, .large])
        .presentationBackground(SheetColor.card)
        .presentationDragIndicator(.visible)
    }

    private func row(_ track: Components.Schemas.TrackDto) -> some View {
        let chosen = !tune.maybe && track.id == tune.track?.id
        return Button { pick(track); dismiss() } label: {
            HStack(spacing: 14) {
                Cover(url: app.api?.url(track.album.artworks?.small), radius: 8).frame(width: 48, height: 48)
                VStack(alignment: .leading, spacing: 1) {
                    Text(track.title).font(.body).oneLine()
                    Text([ArtistRef.line(track.artists), track.album.name].filter { !$0.isEmpty }.joined(separator: " · ")).font(.subheadline).foregroundStyle(SheetInk2.secondary).oneLine()
                }
                .multilineTextAlignment(.leading)
                Spacer()
                if chosen { Image(systemName: "checkmark").font(.callout.weight(.semibold)).foregroundStyle(SheetInk2.secondary) }
            }
            .padding(.vertical, 6).frame(minHeight: 64).contentShape(Rectangle())
            .overlay(alignment: .bottom) { Theme.fg.opacity(0.14).frame(height: 0.5) }
        }
        .buttonStyle(RowStyle())
        .accessibilityAddTraits(chosen ? .isSelected : [])
    }
}
