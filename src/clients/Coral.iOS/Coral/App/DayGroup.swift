import SwiftUI

/// Date buckets, newest first.
struct DayGroup<Item> {
    let title: String
    var items: [Item]

    /// Today / Yesterday / Earlier.
    static func recent(_ items: [Item], date: (Item) -> Date, now: Date = .now) -> [DayGroup] {
        let cal = Calendar.current
        return bucket(items) { i in
            let d = date(i)
            return cal.isDate(d, inSameDayAs: now) ? "Today" : cal.isDateInYesterday(d) ? "Yesterday" : "Earlier"
        }
    }

    /// This week / Earlier this month / Earlier.
    static func added(_ items: [Item], date: (Item) -> Date, now: Date = .now) -> [DayGroup] {
        let cal = Calendar.current
        return bucket(items) { i in
            let d = date(i)
            if cal.isDate(d, equalTo: now, toGranularity: .weekOfYear) { return "This week" }
            if cal.isDate(d, equalTo: now, toGranularity: .month) { return "Earlier this month" }
            return "Earlier"
        }
    }

    private static func bucket(_ items: [Item], key: (Item) -> String) -> [DayGroup] {
        var out: [DayGroup] = []
        for i in items {
            let k = key(i)
            if let j = out.firstIndex(where: { $0.title == k }) { out[j].items.append(i) } else { out.append(DayGroup(title: k, items: [i])) }
        }
        return out
    }
}
