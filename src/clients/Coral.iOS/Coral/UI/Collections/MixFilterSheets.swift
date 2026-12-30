import SwiftUI

/// Key and BPM of the track the list starts from: chips that go on and off. The list behind follows each tap.
struct MixChoicesSheet: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    @Environment(\.dismiss) private var dismiss
    @Environment(\.dynamicTypeSize) private var size
    /// The narrowest key chip: "10A", or "Bb minor" in Traditional.
    @ScaledMetric(relativeTo: .subheadline) private var short: CGFloat = 48
    @ScaledMetric(relativeTo: .subheadline) private var long: CGFloat = 96
    @Binding var filter: MixFilter

    var body: some View {
        FittedSheet(opening: 300) {
            VStack(alignment: .leading, spacing: 0) {
                SheetBar(title: "Key and BPM") {} trailing: { DoneButton { dismiss() } }
                VStack(alignment: .leading, spacing: 20) {
                    if let key = filter.seed?.musicalKey { keys(key) }
                    if filter.seed?.roundedBpm != nil { tempo }
                }
                .padding(.horizontal, 16).padding(.top, 12).padding(.bottom, 20)
            }
        } bottom: {}
        .presentationBackground(SheetColor.card)
    }

    private func keys(_ key: MusicalKey) -> some View {
        let notation = app.settings.keyNotation
        return VStack(alignment: .leading, spacing: 4) {
            title("Key")
            grid(notation == .camelot ? short : long) {
                ForEach(Array(zip(key.mixing, key.mixingNames)), id: \.0) { k, what in
                    let on = filter.keys.contains(k)
                    chip(k.name(notation), on: on) { filter.keys = key.mixing.filter { $0 == k ? !on : filter.keys.contains($0) } }
                        .accessibilityLabel("\(k.name(notation)), \(what)")
                }
                chip("Any", on: filter.keys.isEmpty) { filter.keys = [] }.accessibilityLabel("Any key")
            }
        }
    }

    private var tempo: some View {
        VStack(alignment: .leading, spacing: 4) {
            LargeTextRow {
                title("BPM")
            } trailing: {
                if let from = filter.from, let to = filter.to {
                    Text("\(Int(from.rounded())) to \(Int(to.rounded()))").font(.subheadline).monospacedDigit().foregroundStyle(SheetInk2.secondary)
                }
            }
            grid(long * 0.75) {
                ForEach(MixFilter.spreads, id: \.self) { p in chip("±\(p)%", on: filter.spread == p) { filter.reach(p) } }
                chip("Any", on: filter.spread == nil) { filter.reach(nil) }.accessibilityLabel("Any BPM")
            }
        }
    }

    private func title(_ text: String) -> some View {
        Text(text).font(.subheadline.weight(.semibold)).foregroundStyle(SheetInk2.secondary).accessibilityAddTraits(.isHeader)
    }

    private func grid(_ narrowest: CGFloat, @ViewBuilder _ chips: () -> some View) -> some View {
        LazyVGrid(columns: [GridItem(.adaptive(minimum: narrowest), spacing: 8)], spacing: size.isAccessibilitySize ? 8 : 0, content: chips)
    }

    private func chip(_ text: String, on: Bool, action: @escaping () -> Void) -> some View {
        Button(action: action) { ChipLabel(title: text, on: on, fill: accent.coral, wide: true).monospacedDigit() }
            .buttonStyle(PressStyle())
            .accessibilityAddTraits(on ? .isSelected : [])
    }
}

/// Minor or Major, then one of its twelve keys, alone or with the keys that mix with it.
struct KeySheet: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    @Environment(\.dismiss) private var dismiss
    @Environment(\.dynamicTypeSize) private var size
    @Binding var filter: MixFilter
    @State private var side: MusicalKey.Side
    @State private var mix: Bool

    init(filter: Binding<MixFilter>) {
        _filter = filter
        _side = State(initialValue: filter.wrappedValue.picked?.side ?? .minor)
        _mix = State(initialValue: filter.wrappedValue.keys.count > 1)
    }

    var body: some View {
        let notation = app.settings.keyNotation
        VStack(spacing: 0) {
            SheetBar(title: "Key") {} trailing: { DoneButton { dismiss() } }
            PageSegments(selection: $side, options: MusicalKey.Side.allCases.map { ($0, $0.label) })
                .padding(.horizontal, 16).padding(.top, 8).padding(.bottom, 4)
            ScrollView {
                VStack(spacing: 0) {
                    row("Any key", nil, chosen: filter.picked == nil) { pick(nil) }
                    ForEach(MusicalKey.all(side, notation), id: \.self) { k in
                        row(k.name(notation), k.name(notation == .camelot ? .traditional : .camelot), chosen: filter.picked == k) { pick(k) }
                    }
                }
                .padding(.horizontal, 16)
                // Under the keys at the accessibility sizes, so they keep the sheet's height.
                if size.isAccessibilitySize { mixSwitch }
            }
            .scrollBounceBehavior(.basedOnSize)
            if !size.isAccessibilitySize { mixSwitch }
        }
        .presentationDetents([.large])
        .presentationBackground(SheetColor.card)
        .presentationDragIndicator(.visible)
    }

    private var mixSwitch: some View {
        Toggle("Include keys that mix", isOn: Binding { mix } set: { on in
            mix = on
            if let key = filter.picked { filter.keys = on ? key.mixing : [key] }
        })
        .font(.body).tint(accent.coral)
        .padding(.horizontal, 16).padding(.vertical, 8).frame(minHeight: 52)
    }

    private func pick(_ key: MusicalKey?) {
        filter.keys = key.map { mix ? $0.mixing : [$0] } ?? []
        dismiss()
    }

    /// "8A   A minor ✓": the chosen notation, then the other one.
    private func row(_ name: String, _ other: String?, chosen: Bool, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            HStack(spacing: 12) {
                LargeTextRow { Text(name) } trailing: { if let other { Text(other).foregroundStyle(SheetInk2.secondary) } }
                Image(systemName: "checkmark").font(.callout.weight(.semibold)).foregroundStyle(accent.coral).opacity(chosen ? 1 : 0)
            }
            .font(.body).monospacedDigit()
            .padding(.vertical, 6).frame(minHeight: 44).contentShape(Rectangle())
            .overlay(alignment: .bottom) { Hairline() }
        }
        .buttonStyle(RowStyle())
        .accessibilityAddTraits(chosen ? .isSelected : [])
    }
}

/// The slowest and the fastest BPM. Half and double the tempo count too.
struct BpmSheet: View {
    @Environment(\.dismiss) private var dismiss
    @Binding var filter: MixFilter
    @State private var from: String
    @State private var to: String
    @FocusState private var focused: Field?
    /// Both labels are as wide as "From", so the fields are the same width.
    @ScaledMetric(relativeTo: .body) private var label: CGFloat = 42

    private enum Field { case from, to }

    init(filter: Binding<MixFilter>) {
        _filter = filter
        let text = { (v: Double?) in v.map { String(Int($0.rounded())) } ?? "" }
        _from = State(initialValue: text(filter.wrappedValue.from))
        _to = State(initialValue: text(filter.wrappedValue.to))
    }

    var body: some View {
        FittedSheet(opening: 230) {
            VStack(alignment: .leading, spacing: 0) {
                SheetBar(title: "BPM") {} trailing: { DoneButton { apply(); dismiss() } }
                VStack(alignment: .leading, spacing: 12) {
                    LargeTextStack(spacing: 24) {
                        field("From", $from, .from)
                        field("To", $to, .to)
                    }
                    PillButton(title: "Any BPM") { (from, to) = ("", ""); apply(); dismiss() }
                }
                .padding(.horizontal, 16).padding(.top, 16).padding(.bottom, 16)
            }
        } bottom: {}
        .presentationBackground(SheetColor.card)
        .onAppear { focused = .from }
        // Taken over when the typing stops: "1" on the way to "174" is no range.
        .task(id: [from, to]) {
            try? await Task.sleep(for: .milliseconds(400))
            if !Task.isCancelled { apply() }
        }
        // A swipe can close the sheet before that.
        .onDisappear { apply() }
    }

    private func apply() {
        if filter.from != Double(from) { filter.from = Double(from) }
        if filter.to != Double(to) { filter.to = Double(to) }
    }

    private func field(_ name: String, _ text: Binding<String>, _ field: Field) -> some View {
        HStack(spacing: 12) {
            Text(name).font(.body).frame(minWidth: label, alignment: .leading)
            TextField("", text: text)
                .font(.body).monospacedDigit().keyboardType(.numberPad).focused($focused, equals: field).tint(SheetField.caret)
                .padding(.horizontal, 12).padding(.vertical, 6).frame(maxWidth: .infinity, minHeight: 44)
                .background(RoundedRectangle(cornerRadius: 10, style: .continuous).fill(SheetField.fill))
                .overlay(RoundedRectangle(cornerRadius: 10, style: .continuous).strokeBorder(SheetField.edge, lineWidth: 1))
                .accessibilityLabel(name)
        }
    }
}

/// Picks the track to start from: the playing one first, else what the user types.
struct StartFromSheet: View {
    @Environment(AppModel.self) private var app
    @Environment(\.dismiss) private var dismiss
    let playing: Track?
    @State var query = ""
    /// The matches for the text. Nil until they are here.
    @State var found: [Track]?
    @State private var error: String?
    @State private var attempt = 0
    let pick: (Track) -> Void
    @FocusState private var focused: Bool

    var body: some View {
        let empty = query.trimmingCharacters(in: .whitespaces).isEmpty
        VStack(spacing: 0) {
            SheetBar(title: "Start from a track") { Button("Cancel") { dismiss() }.font(.body).foregroundStyle(Theme.fg) } trailing: {}
            FindField(query: $query, prompt: "Find a track").focused($focused).tint(SheetField.caret)
                .padding(.horizontal, 16).padding(.top, 8)
            ScrollView {
                LazyVStack(alignment: .leading, spacing: 0) {
                    if empty {
                        if let playing {
                            Text("Playing now").font(.subheadline.weight(.semibold)).foregroundStyle(SheetInk2.secondary)
                                .padding(.top, 16).padding(.bottom, 4).accessibilityAddTraits(.isHeader)
                            row(playing)
                        }
                    } else if let error {
                        PageError(message: error) { attempt += 1 }.padding(.top, 16)
                    } else if let found {
                        if found.isEmpty {
                            Text("No tracks found.").font(.subheadline).foregroundStyle(SheetInk2.secondary).padding(.top, 16)
                        }
                        ForEach(found) { row($0) }
                    }
                }
                .padding(.horizontal, 16).padding(.top, 4)
            }
            .scrollDismissesKeyboard(.immediately)
        }
        .presentationDetents([.large])
        .presentationBackground(SheetColor.card)
        .presentationDragIndicator(.visible)
        .onAppear { focused = true }
        .task(id: [query, "\(attempt)"]) { await find() }
    }

    private func find() async {
        let text = query.trimmingCharacters(in: .whitespaces)
        error = nil
        guard !text.isEmpty else { found = nil; return }
        try? await Task.sleep(for: .milliseconds(200))
        guard !Task.isCancelled, let api = app.api else { return }
        do {
            let page = try await api.run { try await $0.page(.init(find: text), offset: 0, limit: 30) }
            if !Task.isCancelled { found = page.tracks }
        } catch {
            guard !Task.isCancelled else { return }
            Log.library.error("find a track failed: \(error.localizedDescription, privacy: .public)")
            (found, self.error) = (nil, error.localizedDescription)
        }
    }

    private func row(_ track: Track) -> some View {
        Button { pick(track); dismiss() } label: {
            LargeTextStack(spacing: 12) {
                Cover(url: app.api?.url(app.catalog.artwork(track.album.id)?.small), radius: 6).frame(width: 44, height: 44)
                VStack(alignment: .leading, spacing: 1) {
                    Text(track.title).font(.callout).oneLine()
                    Text(track.artistLine).font(.footnote).foregroundStyle(SheetInk2.secondary).oneLine()
                }
                .multilineTextAlignment(.leading)
                .frame(maxWidth: .infinity, alignment: .leading)
                TrackFacts(track: track, notation: app.settings.keyNotation, dim: SheetInk2.secondary)
            }
            .padding(.vertical, 6).frame(minHeight: 60).contentShape(Rectangle())
            .overlay(alignment: .bottom) { Hairline() }
        }
        .buttonStyle(RowStyle())
    }
}

/// A sheet's Done.
private struct DoneButton: View {
    let action: () -> Void
    var body: some View { Button("Done", action: action).font(.headline).foregroundStyle(SheetInk2.create).frame(minHeight: 44) }
}
