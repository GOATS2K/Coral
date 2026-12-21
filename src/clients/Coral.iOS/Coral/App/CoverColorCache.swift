import Foundation

/// The colours of the covers that lit the screen, so going back to a cover doesn't read its image again. It keeps the
/// `limit` covers used last and drops the one used longest ago, so it stops growing with the covers seen.
struct CoverColorCache {
    let limit: Int
    private var colors: [URL: CoverColors] = [:]
    /// Least recently used first.
    private var order: [URL] = []

    init(limit: Int = 256) { self.limit = limit }

    var count: Int { colors.count }

    /// A hit counts as a use.
    mutating func colors(for url: URL) -> CoverColors? {
        guard let c = colors[url] else { return nil }
        touch(url)
        return c
    }

    mutating func set(_ c: CoverColors, for url: URL) {
        if colors.updateValue(c, forKey: url) != nil { return touch(url) }
        order.append(url)
        if order.count > limit { colors[order.removeFirst()] = nil }
    }

    private mutating func touch(_ url: URL) {
        guard order.last != url, let i = order.firstIndex(of: url) else { return }
        order.append(order.remove(at: i))
    }
}
