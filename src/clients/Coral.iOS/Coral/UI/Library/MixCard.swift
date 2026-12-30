import SwiftUI

/// A glass card about a mix: what Coral does with it, or an offer. In the look of Home's analysis card.
struct MixCard: View {
    /// The ring fills once the server says how far the search is.
    enum Icon { case spinner, ring(Double), symbol(String) }
    @Environment(\.dynamicTypeSize) private var size
    /// The icons grow with the text.
    @ScaledMetric(relativeTo: .subheadline) private var scale: CGFloat = 1
    let icon: Icon
    let title: String
    var text = ""
    var action: (title: String, run: () -> Void)?
    var hide: (() -> Void)?

    var body: some View {
        // At the accessibility sizes the text goes under the icon and gets the whole width.
        let large = size.isAccessibilitySize
        let layout = large ? AnyLayout(VStackLayout(alignment: .leading, spacing: 12)) : AnyLayout(HStackLayout(alignment: .top, spacing: 12))
        layout {
            Group {
                switch icon {
                case .spinner: Spinner(diameter: 19.5 * scale, line: 2.5 * scale)
                case .ring(let fraction): AnalysisRing(fraction: fraction, scale: scale).animation(Theme.ease, value: fraction)
                case .symbol(let name): Image(systemName: name).font(.system(size: 17 * scale, weight: .medium)).accessibilityHidden(true)
                }
            }
            .frame(width: 22 * scale, height: 22 * scale)
            VStack(alignment: .leading, spacing: 2) {
                Text(title).font(.subheadline.weight(.semibold))
                if !text.isEmpty { Text(text).font(.subheadline).foregroundStyle(Theme.dim) }
                if let action { PillButton(title: action.title, action: action.run).padding(.top, 4).padding(.bottom, -6) }
            }
            .monospacedDigit()
            .fixedSize(horizontal: false, vertical: true)
            .frame(maxWidth: .infinity, alignment: .leading)
            .padding(.trailing, hide == nil || large ? 0 : 28)
        }
        .padding(.horizontal, 16).padding(.vertical, 14)
        .overlay(alignment: .topTrailing) {
            if let hide {
                Button(action: hide) {
                    Image(systemName: "xmark").font(.system(size: 13 * scale, weight: .semibold)).foregroundStyle(Theme.dim)
                        .frame(width: max(44, 28 * scale), height: max(44, 28 * scale))
                }
                .buttonStyle(IconButtonStyle())
                .accessibilityLabel("Hide")
            }
        }
        .glass(radius: 16)
        .accessibilityElement(children: .contain)
    }
}

extension MixCard {
    /// "12 tracks found so far." / "45% of the mix searched."
    init(_ p: Components.Schemas.MixProgressDto, action: (title: String, run: () -> Void)? = nil) {
        self.init(icon: .ring(Double(p.percent) / 100), title: "\(plural(Int(p.found), "track")) found so far.",
                  text: "\(p.percent)% of the mix searched.", action: action)
    }

    /// What Coral does with the mix. Nil when there is nothing to say.
    init?(_ mix: Mix, progress: Components.Schemas.MixProgressDto?, again: @escaping () -> Void) {
        if let problem = mix.problem { self.init(icon: .symbol("exclamationmark.circle"), title: problem); return }
        switch mix.state {
        case .ready, .notAMix, .removed, .marked: return nil
        case .searching:
            if let p = progress {
                self.init(p)
            } else {
                self.init(icon: .spinner, title: "Finding the tracks in this mix.", text: "This can take a few minutes.")
            }
        case .waiting: self.init(icon: .spinner, title: "Waiting for another mix to finish.")
        case .learning:
            let l = mix.learning
            let left = l?.secondsLeft.map { " About \(durationText(Int($0))) left." } ?? ""
            self.init(icon: .spinner, title: "Coral is still learning your library.", text: l.map { "\($0.done.formatted()) of \(plural(Int($0.total), "track")).\(left)" } ?? "")
        case .failed: self.init(icon: .symbol("exclamationmark.circle"), title: "Coral can’t read this file.", action: ("Try again", again))
        case .searchFailed: self.init(icon: .symbol("exclamationmark.circle"), title: "Couldn’t look for the tracks.", action: ("Try again", again))
        }
    }
}
