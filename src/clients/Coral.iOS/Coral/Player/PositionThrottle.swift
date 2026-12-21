/// Picks which of mpv's `time-pos` values go to the main thread. mpv reports the position many times a second; the
/// seek bar and the lock screen need a few. Owned by the mpv event thread alone.
///
/// A value is sent when it is at least `step` from the last one sent, or goes backwards. After a reset (a load or a
/// seek) every value is sent until one is more than `moved` past both the first value after the reset and the start
/// Player waits from: Player ends `waiting` on that value (`t > waitingFrom + 0.05`), so it must arrive at once.
struct PositionThrottle {
    static let step = 0.25
    static let moved = 0.05

    private var last: Double?
    private var held: Double?
    private var armed = false
    private var first: Double?
    private var start: Double?

    /// A load or a seek began. `start`: where Player waits from (nil: not known; a start given earlier in this
    /// wait is kept).
    mutating func reset(from start: Double?) {
        if let start { self.start = start } else if !armed { self.start = nil }
        armed = true
        first = nil
    }

    /// The value to send, or nil to hold it back.
    mutating func position(_ t: Double) -> Double? {
        if armed {
            let first = first ?? t
            self.first = first
            if t > max(first, start ?? first) + Self.moved {
                armed = false
                start = nil
            }
            return send(t)
        }
        if let last, t >= last, t - last < Self.step {
            held = t
            return nil
        }
        return send(t)
    }

    /// The last value held back, once: sent where playback stands still (a pause, a stall), so the position there is
    /// exact.
    mutating func flush() -> Double? {
        guard let held else { return nil }
        return send(held)
    }

    private mutating func send(_ t: Double) -> Double {
        last = t
        held = nil
        return t
    }
}
