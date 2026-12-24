import Foundation

/// When an album came out, with only the parts its files have: "2021", "2021-05" or "2021-05-14". A missing month or
/// day is never filled in.
struct ReleaseDate: Equatable, Sendable {
    let year: Int
    private(set) var month: Int?
    private(set) var day: Int?

    /// Reads exactly the three forms the server sends; nil for any other text and for a date that can't exist.
    init?(_ text: String) {
        let parts = text.split(separator: "-", omittingEmptySubsequences: false)
        guard (1...3).contains(parts.count), zip(parts, [4, 2, 2]).allSatisfy({ part, length in
            part.count == length && part.allSatisfy { $0.isASCII && $0.isNumber }
        }) else { return nil }
        let numbers = parts.compactMap { Int($0) }
        guard numbers[0] > 0 else { return nil }
        year = numbers[0]
        if numbers.count > 1 { month = numbers[1] }
        if numbers.count > 2 { day = numbers[2] }
        guard components.isValidDate(in: Self.calendar) else { return nil }
    }

    /// The album's date, or its year alone when the date can't be read; nil without either.
    init?(_ album: Album) {
        if let date = album.releaseDate.flatMap({ ReleaseDate($0) }) { self = date; return }
        guard album.releaseYear > 0 else { return nil }
        year = Int(album.releaseYear)
    }

    /// "14 May 2021", "May 2021" or "2021", in the locale's language and order. `spoken`: the month's full name.
    func text(locale: Locale = .phone, spoken: Bool = false) -> String {
        guard month != nil, let date = Self.calendar.date(from: components) else { return String(year) }
        var style = Date.FormatStyle(locale: locale, calendar: Self.calendar, timeZone: .gmt)
            .year().month(spoken ? .wide : .abbreviated)
        if day != nil { style = style.day() }
        let text = date.formatted(style)
        // Isolated, so a right-to-left date doesn't reorder the English text around it.
        return locale.language.characterDirection == .rightToLeft ? "\u{2068}\(text)\u{2069}" : text
    }

    /// The first day of the known part.
    private var components: DateComponents { DateComponents(year: year, month: month ?? 1, day: day ?? 1) }

    /// Dates are made and written in this one calendar and time zone, so the phone's can't move them.
    private static let calendar: Calendar = {
        var c = Calendar(identifier: .gregorian)
        c.timeZone = .gmt
        return c
    }()
}

extension Locale {
    /// The phone's own language, with its region. `Locale.current` has the app's language, and Coral is only in English.
    static var phone: Locale { phone(languages: preferredLanguages, region: current.region) }

    static func phone(languages: [String], region: Region?) -> Locale {
        guard let language = languages.first else { return .current }
        var components = Locale.Components(identifier: language)
        if let region { components.languageComponents.region = region }
        return Locale(components: components)
    }
}

/// Albums by year, newest or oldest first, as in the web app (`lib/releaseOrder.ts`): in a year the full dates come
/// first ("2021-05-14", then "2021-05", then "2021"), by date in the same direction.
struct ReleaseOrder {
    private struct Key {
        let year: Int
        let date: String
        init(_ a: Album) {
            date = a.releaseDate ?? ""
            // A date that can't exist leaves releaseYear 0, and releaseDate still has the year.
            year = a.releaseYear > 0 ? Int(a.releaseYear) : Int(date.prefix(4)) ?? 0
        }
    }

    private let keys: [Key]
    private let newest: Bool

    init(_ albums: [Album], newest: Bool = true) {
        keys = albums.map(Key.init)
        self.newest = newest
    }

    /// Whether the album at `i` comes before the one at `j`; nil when they came out at the same time.
    func before(_ i: Int, _ j: Int) -> Bool? {
        let a = keys[i], b = keys[j]
        if a.year != b.year { return (a.year > b.year) == newest }
        if a.date.utf8.count != b.date.utf8.count { return a.date.utf8.count > b.date.utf8.count }
        if a.date != b.date { return (a.date > b.date) == newest }
        return nil
    }

    /// The albums in this order; `then` decides between two that came out at the same time (none: as they were).
    static func sort(_ albums: [Album], newest: Bool = true, then: (Album, Album) -> Bool = { _, _ in false }) -> [Album] {
        let order = ReleaseOrder(albums, newest: newest)
        return albums.indices.sorted { order.before($0, $1) ?? then(albums[$0], albums[$1]) }.map { albums[$0] }
    }
}
