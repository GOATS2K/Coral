import SwiftUI

/// Dislike and Like for the playing track, before the heart on Now playing. Shown only while the track came from
/// More like this, autoplay or a radio. The chosen one is filled in the accent; tapping it again clears the rating.
struct RateButtons: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    let track: Track
    let context: RateContext

    var body: some View {
        let rating = app.ratings.rating(track.id, context)
        HStack(spacing: 0) {
            button(.down, rating)
            button(.up, rating)
        }
        .accessibilityElement(children: .contain)
        .accessibilityLabel("Rate this track")
        .task(id: context.seed) { await app.ratings.load(context.seed) }
    }

    private func button(_ r: Rating, _ current: Rating?) -> some View {
        let on = current == r
        return Button { app.ratings.choose(r, track: track, context) } label: {
            Image(systemName: RatedMark.symbol(r, filled: on)).font(.system(size: 20))
                .foregroundStyle(on ? accent.coral : accent.secondary).frame(width: 44, height: 44)
                .contentTransition(.symbolEffect(.replace))
        }
        .buttonStyle(IconButtonStyle())
        .accessibilityLabel(r == .up ? "Like" : "Dislike")
        .accessibilityAddTraits(on ? .isSelected : [])
        .accessibilityIdentifier(r == .up ? "rate-like" : "rate-dislike")
    }
}

/// A rated More like this row's filled thumb, before its ···. VoiceOver reads it with the row ("Liked").
/// Loads the row's seed's ratings the first time a row of it shows.
struct RatedMark: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    let trackId: String
    let context: RateContext?

    var body: some View {
        Group {
            if let r = app.ratings.rating(trackId, context) {
                Image(systemName: Self.symbol(r, filled: true)).font(.system(size: 15))
                    .foregroundStyle(accent.litText)
                    .accessibilityHidden(true)
            }
        }
        .task(id: context?.seed) { if let s = context?.seed { await app.ratings.load(s) } }
    }

    static func symbol(_ r: Rating, filled: Bool) -> String {
        (r == .up ? "hand.thumbsup" : "hand.thumbsdown") + (filled ? ".fill" : "")
    }

    /// What VoiceOver adds to the row's label.
    static func spoken(_ r: Rating?) -> String {
        switch r { case .up: ", Liked"; case .down: ", Disliked"; case nil: "" }
    }
}

/// Like and Dislike in a More like this row's menu, before Don't recommend this track. The chosen one is checked;
/// choosing it again clears it.
struct RateMenuItems: View {
    @Environment(AppModel.self) private var app
    let track: Track
    let context: RateContext

    var body: some View {
        let rating = app.ratings.rating(track.id, context)
        item(.up, "Like", rating)
        item(.down, "Dislike", rating)
    }

    private func item(_ r: Rating, _ title: String, _ current: Rating?) -> some View {
        Toggle(isOn: Binding(get: { current == r }, set: { _ in app.ratings.choose(r, track: track, context) })) {
            Label(title, systemImage: RatedMark.symbol(r, filled: current == r))
        }
    }
}
