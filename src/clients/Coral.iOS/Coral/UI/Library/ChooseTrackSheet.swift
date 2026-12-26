import SwiftUI

/// The tracks a mix's tune can be, best first. A tap picks one.
struct ChooseTrackSheet: View {
    @Environment(AppModel.self) private var app
    @Environment(\.dismiss) private var dismiss
    let tune: MixTune

    var body: some View {
        VStack(spacing: 0) {
            HStack { Button("Cancel") { dismiss() }.font(.body).foregroundStyle(Theme.fg); Spacer() }
                .overlay { SheetTitle(text: "Choose track") }
                .frame(height: 44).padding(.horizontal, 16).padding(.top, 12)
            ScrollView {
                VStack(alignment: .leading, spacing: 0) {
                    Text("\(tune.matches.count) matches at \(fmt(Double(tune.start)))").font(.subheadline).monospacedDigit()
                        .foregroundStyle(SheetInk2.secondary).padding(.vertical, 8)
                    ForEach(tune.matches) { row($0) }
                }
                .padding(.horizontal, 16)
            }
        }
        .presentationDetents([.medium, .large])
        .presentationBackground(SheetColor.card)
        .presentationDragIndicator(.visible)
    }

    private func row(_ track: Track) -> some View {
        let chosen = !tune.maybe && track.id == tune.track?.id
        return Button { dismiss() } label: {
            HStack(spacing: 14) {
                Cover(url: app.api?.url(app.catalog.artwork(track.album.id)?.small), radius: 8).frame(width: 48, height: 48)
                VStack(alignment: .leading, spacing: 1) {
                    Text(track.title).font(.body).lineLimit(1)
                    Text("\(track.artistLine) · \(track.album.name)").font(.subheadline).foregroundStyle(SheetInk2.secondary).lineLimit(1)
                }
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
