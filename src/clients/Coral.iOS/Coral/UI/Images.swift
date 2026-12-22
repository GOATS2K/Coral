import CoreImage
import CryptoKit
import SwiftUI
import UIKit

/// A square cover. Albums without art get a quiet glass tile with a note.
struct Cover: View {
    let url: URL?
    var radius: CGFloat = 16
    var circle = false
    /// Album cards: the card shadow, on real covers only (the no-cover tile has none).
    var cardShadow = false
    /// Crossfade to a new cover over this many seconds (the big Now Playing art), even from the cache.
    var crossfade: Double? = nil
    @State private var image: UIImage?
    /// The cover couldn't be fetched (or the album has none): show the no-cover tile.
    @State private var missing = false

    private var shape: AnyShape { circle ? AnyShape(Circle()) : AnyShape(RoundedRectangle(cornerRadius: radius, style: .continuous)) }

    var body: some View {
        Color.clear
            .aspectRatio(1, contentMode: .fit)
            .overlay {
                if let image {
                    Image(uiImage: image).resizable().scaledToFill().transition(.opacity).id(ObjectIdentifier(image))
                } else {
                    // While a cover loads: the plain frosted tile; only an album without one gets the note.
                    NoCover(shape: shape, showNote: url == nil || missing)
                }
            }
            .clipShape(shape)
            // Refactoring UI × HIG: a hairline inside every cover, so dark art keeps its shape on a dark ground.
            // Not on full-bleed art or mosaic tiles (radius 0), which have no edge of their own.
            .overlay { if image != nil, circle || radius > 0 { shape.stroke(CoverEdge.color, lineWidth: 1).clipShape(shape) } }
            .modifier(CardShadow(enabled: cardShadow && image != nil))
            .task(id: url) {
                missing = false
                guard let url else { image = nil; return }
                if let c = ImageStore.shared.cached(url) {
                    // A track change: the new cover crossfades over the old, ease-out.
                    if let d = crossfade, image != nil { withAnimation(.easeOut(duration: d)) { image = c } } else { image = c }
                    return
                }
                #if DEBUG
                UITestProbe.coverLoading()
                defer { UITestProbe.coverLoaded() }
                #endif
                let img = await ImageStore.shared.image(url)
                if img == nil { missing = true }
                withAnimation(.easeOut(duration: crossfade ?? 0.25)) { image = img }
            }
    }
}

/// An album without a cover: a frosted tile with a hairline edge, a brighter top edge and an
/// outline note. Without the note it is the placeholder while a cover loads.
struct NoCover: View {
    @Environment(\.colorScheme) private var scheme
    var shape: AnyShape = AnyShape(RoundedRectangle(cornerRadius: 12, style: .continuous))
    var showNote = true

    var body: some View {
        let light = scheme == .light
        let edge = Color.white.opacity(light ? 0.75 : 0.10)
        GeometryReader { g in
            ZStack {
                Rectangle().fill(.ultraThinMaterial)
                    .overlay(light ? Color.white.opacity(0.34) : Color(red: 30 / 255, green: 36 / 255, blue: 44 / 255).opacity(0.36))
                if showNote {
                    Image("no-cover").resizable().scaledToFit()
                        .frame(width: min(30, g.size.width * 0.4))
                        .foregroundStyle(Theme.dim)
                }
            }
            .overlay(alignment: .top) { edge.frame(height: 1) }
            .clipShape(shape)
            .overlay { shape.stroke(edge, lineWidth: 2).clipShape(shape) }
        }
        .accessibilityElement()
        .accessibilityLabel(showNote ? "No cover" : "")
        .accessibilityHidden(!showNote)
    }
}

struct BlurredCover: View {
    let url: URL?
    var brightness: Double = 1
    @State private var image: UIImage?

    var body: some View {
        ZStack {
            if let image {
                Image(uiImage: image).resizable().interpolation(.high).scaleEffect(GlowStore.bleed).id(image).transition(.opacity)
            }
        }
        .task(id: "\(url?.absoluteString ?? "")|\(brightness)") {
            guard let url else { return withAnimation(.easeInOut(duration: 0.9)) { image = nil } }
            if let c = GlowStore.shared.cached(url, brightness: brightness) { image = c; return }
            let g = await GlowStore.shared.glow(url, brightness: brightness)
            withAnimation(.easeInOut(duration: 0.9)) { image = g }
        }
    }
}

/// The cover hairline: white 12% on dark, #111821 10% on light.
enum CoverEdge {
    static let color = Color(UIColor { $0.userInterfaceStyle == .light ? UIColor(hex: 0x111821, alpha: 0.10) : UIColor(white: 1, alpha: 0.12) })
}

/// The no-cover tile as a flat, opaque image, for places that can't show the glass tile: the lock screen, Dynamic
/// Island, Control Center and CarPlay (they round it themselves), and the flying cover of a More like this tap. A vertical gradient
/// #2A3039 → #1A1F26 with the music notes at 36% of the width in #9AA3AE; the same in light and dark.
enum NoCoverArt {
    @MainActor static let image: UIImage = {
        let side: CGFloat = 600
        let format = UIGraphicsImageRendererFormat()
        format.opaque = true
        return UIGraphicsImageRenderer(size: CGSize(width: side, height: side), format: format).image { ctx in
            let colors = [UIColor(hex: 0x2A3039).cgColor, UIColor(hex: 0x1A1F26).cgColor] as CFArray
            if let g = CGGradient(colorsSpace: CGColorSpaceCreateDeviceRGB(), colors: colors, locations: [0, 1]) {
                ctx.cgContext.drawLinearGradient(g, start: .zero, end: CGPoint(x: 0, y: side), options: [])
            }
            if let notes = UIImage(named: "music-notes")?.withTintColor(UIColor(hex: 0x9AA3AE), renderingMode: .alwaysOriginal) {
                let w = side * 0.36, h = w * notes.size.height / max(notes.size.width, 1)
                notes.draw(in: CGRect(x: (side - w) / 2, y: (side - h) / 2, width: w, height: h))
            }
        }
    }()
}
