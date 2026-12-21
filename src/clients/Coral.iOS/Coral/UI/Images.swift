import CoreImage
import CryptoKit
import SwiftUI
import UIKit

/// Album art cache: decoded images in memory, raw bytes in a disk-backed URLCache.
actor ImageStore {
    static let shared = ImageStore()

    // nonisolated(unsafe): NSCache is thread-safe (Apple documents it so), though the SDK does not mark it Sendable.
    // Cached lookups can then skip the actor hop.
    nonisolated(unsafe) private let memory = NSCache<NSURL, UIImage>()
    private var inflight: [URL: Task<UIImage?, Never>] = [:]
    private let session: URLSession = {
        let c = URLSessionConfiguration.default
        // 15 s without a byte, 60 s in all: a cover on a dead link gives up rather than waiting for days.
        c.timeoutIntervalForRequest = 15
        c.timeoutIntervalForResource = 60
        c.urlCache = URLCache(memoryCapacity: 32 << 20, diskCapacity: 512 << 20)
        c.requestCachePolicy = .returnCacheDataElseLoad
        return URLSession(configuration: c)
    }()

    /// At most 400 covers and 64 MB of decoded pixels: one 1200 × 1200 cover is about 5.5 MB, so the count alone let
    /// memory grow with every cover seen. A cover pushed out loads again from the disk cache.
    static let countLimit = 400
    static let costLimit = 64 << 20

    init(countLimit: Int = ImageStore.countLimit, costLimit: Int = ImageStore.costLimit) {
        memory.countLimit = countLimit
        memory.totalCostLimit = costLimit
    }

    nonisolated func cached(_ url: URL) -> UIImage? { memory.object(forKey: url as NSURL) }

    /// The decoded image's size in bytes: width × height × 4 × scale².
    nonisolated static func cost(_ img: UIImage) -> Int {
        Int(img.size.width * img.scale) * Int(img.size.height * img.scale) * 4
    }

    /// Keeps a decoded cover, counted by its bytes.
    nonisolated func remember(_ img: UIImage, for url: URL) {
        memory.setObject(img, forKey: url as NSURL, cost: Self.cost(img))
    }

    /// Covers of downloaded albums, kept on the phone (the URLCache only holds what was viewed, and evicts).
    private static let pinned: URL = {
        let d = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
            .appending(path: "Artwork", directoryHint: .isDirectory)
        try? FileManager.default.createDirectory(at: d, withIntermediateDirectories: true)
        return d
    }()

    /// Keyed by path and query, so a change of server address keeps them.
    private static func pinnedFile(_ url: URL) -> URL {
        let key = url.path() + "?" + (url.query() ?? "")
        let hash = Insecure.SHA1.hash(data: Data(key.utf8)).map { String(format: "%02x", $0) }.joined()
        return pinned.appending(path: hash)
    }

    /// The cover is kept on the phone (a download's).
    nonisolated static func isPinned(_ url: URL) -> Bool { FileManager.default.fileExists(atPath: pinnedFile(url).path) }

    /// A full-size surface's cover (album hero, Now Playing, lock screen): the original. Offline, the original if the
    /// phone kept it (downloads pin it), otherwise the medium one cards have cached.
    static func fullSize(_ a: Artwork?, api: CoralAPI?, offline: Bool) -> URL? {
        guard let api, let a else { return nil }
        if offline, let o = api.url(a.original), !isPinned(o) { return api.url(a.medium) }
        return api.url(a.original)
    }

    /// Saves a cover for offline use (a download's), fetching it if it isn't saved yet.
    /// True when the cover is on the phone (already, or now).
    @discardableResult
    func pin(_ url: URL) async -> Bool {
        let f = Self.pinnedFile(url)
        if FileManager.default.fileExists(atPath: f.path) { return true }
        guard let (data, r) = try? await session.data(from: url), (r as? HTTPURLResponse)?.statusCode == 200 else { return false }
        return (try? data.write(to: f, options: .atomic)) != nil
    }

    func image(_ url: URL) async -> UIImage? {
        if let img = memory.object(forKey: url as NSURL) { return img }
        if let t = inflight[url] { return await t.value }
        let file = Self.pinnedFile(url)
        let t = Task<UIImage?, Never> {
            let data: Data
            if let d = try? Data(contentsOf: file) { data = d }
            else if let (d, _) = try? await session.data(from: url) { data = d }
            else { return nil }
            guard let img = UIImage(data: data) else { return nil }
            return await img.byPreparingForDisplay() ?? img
        }
        inflight[url] = t
        let img = await t.value
        inflight[url] = nil
        if let img { remember(img, for: url) }
        return img
    }
}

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

extension UIImage {
    /// The cover's main colour: an 8-colour median-cut palette
    /// of an 80×80 copy, ignoring near-black, near-white and grey, scored by area^0.6 × (0.08 + chroma).
    /// Plus the mean luminance.
    nonisolated func coverColors() -> CoverColors {
        let n = 80
        var px = [UInt8](repeating: 0, count: n * n * 4)
        guard let cg = cgImage,
              let ctx = CGContext(data: &px, width: n, height: n, bitsPerComponent: 8, bytesPerRow: n * 4, space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue)
        else { return .none }
        ctx.interpolationQuality = .high
        ctx.draw(cg, in: CGRect(x: 0, y: 0, width: n, height: n))
        var pixels: [SIMD3<Double>] = []
        pixels.reserveCapacity(n * n)
        var lumSum = 0.0
        for i in stride(from: 0, to: px.count, by: 4) {
            let p = SIMD3(Double(px[i]), Double(px[i + 1]), Double(px[i + 2])) / 255
            pixels.append(p)
            lumSum += 0.299 * p.x + 0.587 * p.y + 0.114 * p.z
        }
        // Median cut: keep splitting the most populous box that still varies, along its widest channel.
        var boxes = [pixels]
        while boxes.count < 8 {
            boxes.sort { $0.count > $1.count }
            var split: (index: Int, channel: Int)?
            for (i, b) in boxes.enumerated() {
                let lo = b.reduce(SIMD3(repeating: 1.0)) { pointwiseMin($0, $1) }
                let hi = b.reduce(SIMD3(repeating: 0.0)) { pointwiseMax($0, $1) }
                let r = hi - lo
                if r.max() > 0 { split = (i, r.x >= r.y && r.x >= r.z ? 0 : r.y >= r.z ? 1 : 2); break }
            }
            guard let split else { break }
            let b = boxes.remove(at: split.index).sorted { $0[split.channel] < $1[split.channel] }
            boxes += [Array(b[..<(b.count / 2)]), Array(b[(b.count / 2)...])]
        }
        let total = Double(n * n)
        var best: (score: Double, h: Double, s: Double)?
        var biggest: (share: Double, h: Double, s: Double) = (0, 5, 1)
        for b in boxes where !b.isEmpty {
            let m = b.reduce(SIMD3(repeating: 0.0), +) / Double(b.count)
            let mx = m.max(), mn = m.min(), d = mx - mn, l = (mx + mn) / 2
            let s = d == 0 ? 0 : d / (1 - abs(2 * l - 1))
            var h = 0.0
            if d > 0 {
                h = mx == m.x ? ((m.y - m.z) / d).truncatingRemainder(dividingBy: 6) : mx == m.y ? (m.z - m.x) / d + 2 : (m.x - m.y) / d + 4
                h = (h * 60 + 360).truncatingRemainder(dividingBy: 360)
            }
            let share = Double(b.count) / total
            if share > biggest.share { biggest = (share, h, s) }
            guard d > 0.04, l > 0.06, l < 0.94 else { continue }
            let score = pow(share, 0.6) * (0.08 + d)
            if score > (best?.score ?? -1) { best = (score, h, s) }
        }
        let pick = best.map { ($0.h, $0.s) } ?? (biggest.h, biggest.s)
        return CoverColors(hue: pick.0.rounded(), saturation: pick.1, meanLuminance: lumSum / total)
    }
}

/// The blurred, saturated light-source version of a cover, computed once per URL with Core Image.
/// A small blurred image scaled up looks the same as blurring the full view live, at a fraction of the cost.
actor GlowStore {
    static let shared = GlowStore()
    private let context = CIContext(options: [.cacheIntermediates: false])
    static let side: CGFloat = 96
    static let margin: CGFloat = 30
    /// How much larger than its frame the glow image is drawn: the cover fills the frame, the faded margin spills over.
    static let bleed = (side + 2 * margin) / side

    // nonisolated(unsafe): NSCache is thread-safe (Apple documents it so), though the SDK does not mark it Sendable.
    // Views can then read it synchronously without hopping onto the actor. The only glow cache: one glow is
    // 156 × 156 px (about 100 KB), so the limit keeps it near 6 MB.
    nonisolated(unsafe) private let memo = NSCache<NSString, UIImage>()
    static let limit = 64
    #if DEBUG
    private let evictions = GlowEvictions()
    init() {
        memo.countLimit = CacheStats.limit("CORAL_DEBUG_GLOW_LIMIT") ?? Self.limit
        memo.delegate = evictions
    }
    #else
    init() { memo.countLimit = Self.limit }
    #endif
    nonisolated var countLimit: Int { memo.countLimit }
    nonisolated private static func key(_ url: URL, _ brightness: Double) -> String { "\(url.absoluteString)|\(Int(brightness * 100))" }
    nonisolated func cached(_ url: URL, brightness: Double = 1) -> UIImage? { memo.object(forKey: Self.key(url, brightness) as NSString) }

    /// `brightness` multiplies the colours (CSS brightness()), used to bring a cover's mean to mid-grey.
    func glow(_ url: URL, brightness: Double = 1) async -> UIImage? {
        let key = Self.key(url, brightness)
        if let g = memo.object(forKey: key as NSString) { return g }
        guard let src = await ImageStore.shared.image(url), let cg = src.cgImage else { return nil }
        let side = Self.side, m = Self.margin
        var img = CIImage(cgImage: cg)
        img = img.transformed(by: CGAffineTransform(scaleX: side / img.extent.width, y: side / img.extent.height))
        img = img.applyingFilter("CIColorControls", parameters: [kCIInputSaturationKey: 1.8])
        if brightness != 1 {
            let k = CGFloat(brightness)
            img = img.applyingFilter("CIColorMatrix", parameters: [
                "inputRVector": CIVector(x: k, y: 0, z: 0, w: 0), "inputGVector": CIVector(x: 0, y: k, z: 0, w: 0),
                "inputBVector": CIVector(x: 0, y: 0, z: k, w: 0)])
        }
        // Blur onto transparency (no clamping) so the glow fades out at its edges like a live blur,
        // instead of ending in a hard line where the cover's square ends.
        img = img.applyingGaussianBlur(sigma: 10).cropped(to: CGRect(x: -m, y: -m, width: side + 2 * m, height: side + 2 * m))
        guard let out = context.createCGImage(img, from: img.extent) else { return nil }
        let g = UIImage(cgImage: out)
        memo.setObject(g, forKey: key as NSString)
        #if DEBUG
        CacheStats.glows.add(1, ordering: .relaxed)
        #endif
        return g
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
