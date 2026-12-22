/// Play on's volume slider: a change here (a drag step, a VoiceOver step) holds the shown value until 1 s after
/// the last change. Reports that arrive in that time may be from before the command landed, so they don't move it.
/// When the hold ends, the slider shows the reported volume.
struct VolumeHold: Equatable {
    static let duration: Duration = .seconds(1)

    /// The value this slider set, shown while held. Nil: show the reported volume.
    private(set) var value: Double?
    private(set) var generation = 0

    /// Holds `x`. Returns this change's generation, for `end` once the wait is over.
    @discardableResult
    mutating func set(_ x: Double) -> Int {
        value = x
        generation += 1
        return generation
    }

    /// The wait after a change is over: the hold ends unless a later change came.
    mutating func end(_ generation: Int) {
        if generation == self.generation { value = nil }
    }
}
