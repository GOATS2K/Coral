import SwiftUI

// The Tracks page's filters: the chips under Find, and the card of the track the list starts from. Their sheets are in
// MixFilterSheets.swift.

/// The sheets the chips and the card open.
enum MixSheet: String, Identifiable {
    case start, key, bpm, choices
    var id: String { rawValue }
}

/// Start from a track, Key and BPM. A chip with a choice has the accent fill and says it.
struct MixChips: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    let filter: MixFilter
    let open: (MixSheet) -> Void

    var body: some View {
        ScrollViewReader { scroll in
            ScrollView(.horizontal, showsIndicators: false) {
                HStack(spacing: 8) {
                    chip("Start from a track", on: false, .start)
                    chip(filter.keyChip(app.settings.keyNotation), on: !filter.keys.isEmpty, .key)
                    chip(filter.bpmChip, on: filter.hasBpm, .bpm)
                }
                .padding(.horizontal, 16)
            }
            // A chosen chip is wider: the whole chip shows.
            .onChange(of: filter.keys) { reveal(.key, scroll) }
            .onChange(of: filter.bpmChip) { reveal(.bpm, scroll) }
        }
        .padding(.horizontal, -16)
    }

    private func reveal(_ chip: MixSheet, _ scroll: ScrollViewProxy) {
        withAnimation(.easeOut(duration: 0.18)) { scroll.scrollTo(chip, anchor: .center) }
    }

    private func chip(_ title: String, on: Bool, _ sheet: MixSheet) -> some View {
        Button { open(sheet) } label: { ChipLabel(title: title, on: on, fill: accent.pageCoral, opens: true) }
            .buttonStyle(PressStyle())
            .accessibilityAddTraits(on ? .isSelected : [])
            .id(sheet)
    }
}

/// The track the list starts from. Its last row has its key and BPM, and opens the choices.
struct MixSeedCard: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    @Environment(\.dynamicTypeSize) private var size
    let track: Track
    let filter: MixFilter
    let choose: () -> Void
    let close: () -> Void

    var body: some View {
        let notation = app.settings.keyNotation
        let facts = track.keyAndBpm(notation)
        VStack(spacing: 0) {
            LargeTextStack(spacing: 12) {
                Cover(url: app.api?.url(app.catalog.artwork(track.album.id)?.small), radius: 8).frame(width: 56, height: 56)
                VStack(alignment: .leading, spacing: 0) {
                    Text("Mixes with").font(.footnote).foregroundStyle(accent.secondary)
                    Text(track.title).font(.headline).oneLine()
                    Text(track.artistLine).font(.subheadline).foregroundStyle(accent.secondary).oneLine()
                }
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding(.trailing, size.isAccessibilitySize ? 0 : 32)
                .accessibilityElement(children: .combine)
            }
            .padding(12)
            .overlay(alignment: .topTrailing) {
                Button(action: close) {
                    Image(systemName: "xmark").font(.system(size: 14, weight: .semibold)).foregroundStyle(Theme.fg).frame(width: 44, height: 44)
                }
                .buttonStyle(IconButtonStyle())
                .accessibilityLabel("Show all tracks")
            }
            // Coral knows neither: there is nothing to choose.
            if !facts.isEmpty {
                Hairline().padding(.horizontal, 12)
                Button(action: choose) {
                    LargeTextRow {
                        Text(facts)
                    } trailing: {
                        HStack(spacing: 6) {
                            Text(filter.choices(notation)).foregroundStyle(accent.secondary)
                            Image(systemName: "chevron.down").font(.caption.weight(.semibold)).foregroundStyle(accent.secondary)
                        }
                    }
                    .font(.subheadline).monospacedDigit()
                    .padding(.horizontal, 12).padding(.vertical, 6).frame(minHeight: 44).contentShape(Rectangle())
                }
                .buttonStyle(RowStyle())
                .accessibilityLabel("\(track.keyAndBpmSpoken(notation)). \(filter.choices(notation))")
            }
        }
        .glass(radius: 16)
        .accessibilityElement(children: .contain)
        .accessibilityLabel("Tracks that mix with \(track.title)")
    }
}

/// A chip's look: a 34pt capsule in a 44pt target, the chosen one in the accent.
struct ChipLabel: View {
    @Environment(\.colorScheme) private var scheme
    let title: String
    let on: Bool
    let fill: Color
    /// The chip opens a sheet.
    var opens = false
    /// As wide as its place in a grid.
    var wide = false

    var body: some View {
        let light = scheme == .light
        HStack(spacing: 5) {
            Text(title).font(.subheadline.weight(.semibold)).lineLimit(1)
            if opens { Image(systemName: "chevron.down").font(.caption2.weight(.bold)) }
        }
        .foregroundStyle(on ? (light ? Color.white : Theme.onCoral) : Theme.fg)
        .padding(.horizontal, wide ? 4 : 14).padding(.vertical, 4).frame(maxWidth: wide ? .infinity : nil, minHeight: 34)
        .background(Capsule().fill(on ? AnyShapeStyle(fill) : AnyShapeStyle(PagePill.fill(light))))
        .overlay(Capsule().strokeBorder(PagePill.sheen(light, hidden: on), lineWidth: 1))
        .frame(minHeight: 44).contentShape(Rectangle())
    }
}
