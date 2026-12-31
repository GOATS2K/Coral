/// The parts of the file mpv has loaded, from its `demuxer-cache-state`, in seconds of the file.
struct LoadedRanges: Equatable {
    /// By start. A seek past what is loaded begins a new one.
    var ranges: [ClosedRange<Double>] = []
    /// The last one reaches the file's end.
    var toEnd = false
}

/// Picks which of mpv's loaded ranges go to the main thread. mpv reports them about four times a second while a track
/// loads. Longer ones go at most twice a second; a new or moved start, and the end of the file, at once. Owned by the
/// mpv event thread alone.
struct LoadedThrottle {
    static let step = 0.5
    /// mpv drops audio played long ago, so a start can move a little each time.
    static let moved = 1.0

    private var last: LoadedRanges?
    private var sentAt = 0.0

    /// Whether to send `new`, at `now` in seconds.
    mutating func sends(_ new: LoadedRanges, at now: Double) -> Bool {
        if let last {
            guard new != last else { return false }
            let sameStarts = new.ranges.count == last.ranges.count
                && zip(new.ranges, last.ranges).allSatisfy { abs($0.lowerBound - $1.lowerBound) < Self.moved }
            if sameStarts, new.toEnd == last.toEnd, now - sentAt < Self.step { return false }
        }
        last = new
        sentAt = now
        return true
    }
}
