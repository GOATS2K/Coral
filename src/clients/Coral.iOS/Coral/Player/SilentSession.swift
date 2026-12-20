import AVFoundation

// Task 374: while this iPhone controls another device (Play on), iOS shows the lock screen, Control Center and Dynamic
// Island controls only for the app that holds a playing, non-mixable audio session, and suspends an app that plays
// nothing a few seconds after it leaves the screen. So, as Spotify does during Connect, Coral plays digital silence
// while the other device plays. That keeps Coral the Now Playing app and keeps it (and its hub socket) running.

/// When to hold the silent session.
enum SilentSessionRule {
    /// How long the silence stays after the other device paused, so a quick pause and play stay live.
    static let pauseLimit: TimeInterval = 5 * 60

    /// - remote: this iPhone controls another device. playing: that device plays. pausedAt: when it paused, in this
    ///   iPhone's clock. holding: the silence plays now. otherAudio: another app plays (only stops a start; while
    ///   Coral holds its session, another app that starts interrupts it). interrupted: a call or another app took the
    ///   session and did not give it back.
    static func shouldHold(remote: Bool, playing: Bool, pausedAt: Date?, holding: Bool, otherAudio: Bool,
                           interrupted: Bool, now: Date) -> Bool {
        guard remote, !interrupted else { return false }
        if !holding, otherAudio { return false }
        if playing { return true }
        guard let pausedAt else { return false }
        return now.timeIntervalSince(pausedAt) < pauseLimit
    }
}

/// The sound side of the silence, behind a protocol so the tests run without audio.
@MainActor protocol SilentOutput: AnyObject {
    var otherAudioPlaying: Bool { get }
    /// Claims a non-mixable `.playback` session and plays silence.
    func start() async
    /// Stops the silence and ends the session.
    func stop() async
}

/// Runs a piece of audio session work after the work before it. In the app this is VolumeKeys' chain, so the
/// silence, the volume buttons' session and Player's release never overtake one another.
typealias SessionChain = @MainActor (@escaping @MainActor () async -> Void) -> Void

/// Starts and stops the silence. Player owns it; RemoteControl decides with `SilentSessionRule`.
@MainActor final class SilentSession {
    /// The silence plays (or is about to). Changes at once; the session follows in the chain.
    private(set) var holding = false
    /// A call or another app took the session. Cleared when the interruption ends with "resume", when the app comes
    /// back on screen, or when remote mode ends.
    private(set) var interrupted = false
    /// Runs after the silence stopped, in the chain (VolumeKeys takes the session back if it watches).
    var afterStop: (@MainActor () async -> Void)?
    /// An interruption began or ended: RemoteControl decides again.
    var changed: (() -> Void)?
    var chain: SessionChain
    private let output: SilentOutput
    private var work: Task<Void, Never>?

    var otherAudioPlaying: Bool { output.otherAudioPlaying }

    init(output: SilentOutput) {
        self.output = output
        chain = { _ in }
        chain = { [weak self] body in self?.ownChain(body) }
    }

    func set(_ on: Bool) {
        guard on != holding else { return }
        holding = on
        console("silent session: \(on ? "start" : "stop")")
        if on {
            chain { [output] in await output.start() }
        } else {
            chain { [output, weak self] in
                await output.stop()
                await self?.afterStop?()
            }
        }
    }

    /// The session was interrupted (iOS already stopped the audio).
    func interruptionBegan() {
        interrupted = true
        set(false)
        changed?()
    }

    func interruptionEnded(resume: Bool) {
        guard resume, interrupted else { return }
        interrupted = false
        changed?()
    }

    /// The app is back on screen, or remote mode ended: an old interruption no longer counts.
    func clearInterruption() {
        guard interrupted else { return }
        interrupted = false
        changed?()
    }

    /// Waits for the session work so far (tests; the app's chain has its own).
    func settled() async { await work?.value }

    private func ownChain(_ body: @escaping @MainActor () async -> Void) {
        let previous = work
        work = Task { await previous?.value; await body() }
    }
}

/// The real silence: an AVAudioEngine whose only source writes zeros. No file, no decoding, no network.
@MainActor final class AudioEngineSilence: SilentOutput {
    private var engine: AVAudioEngine?
    /// Between a start that got the session and the next stop.
    private var holding = false
    private var observers: [NSObjectProtocol] = []
    /// The buffer size asked for before the silence, put back when it stops (mpv's playback uses it).
    private var bufferBefore: TimeInterval?

    var otherAudioPlaying: Bool { AVAudioSession.sharedInstance().isOtherAudioPlaying }

    func start() async {
        guard !holding else { return }
        bufferBefore = AVAudioSession.sharedInstance().preferredIOBufferDuration
        guard await Self.activate() else { return }
        holding = true
        observe()
        build()
    }

    func stop() async {
        holding = false
        observers.forEach(NotificationCenter.default.removeObserver)
        observers = []
        engine?.stop()
        engine = nil
        let buffer = bufferBefore ?? 0
        bufferBefore = nil
        await Task.detached {
            let s = AVAudioSession.sharedInstance()
            try? s.setActive(false, options: .notifyOthersOnDeactivation)
            try? s.setPreferredIOBufferDuration(buffer)
        }.value
    }

    /// Claims the non-mixable session. Off the main thread: setActive can block it.
    private static func activate() async -> Bool {
        await Task.detached { () -> Bool in
            let s = AVAudioSession.sharedInstance()
            do {
                try s.setCategory(.playback, mode: .default)
                // The largest buffer iOS allows: the app wakes for audio about 10 times a second.
                try? s.setPreferredIOBufferDuration(0.1)
                try s.setActive(true)
                return true
            } catch {
                console("silent session: \(error)")
                return false
            }
        }.value
    }

    /// A new engine at the output's current sample rate, started. Replaces the one before.
    private func build() {
        engine?.stop()
        engine = nil
        let engine = AVAudioEngine()
        let format = engine.outputNode.inputFormat(forBus: 0)
        let source = Silence.node()
        engine.attach(source)
        engine.connect(source, to: engine.mainMixerNode, format: AVAudioFormat(standardFormatWithSampleRate: format.sampleRate, channels: 1))
        // Set before the start: a configuration change that comes at once must find it.
        self.engine = engine
        do {
            try engine.start()
        } catch {
            console("silent session: engine \(error)")
        }
    }

    /// A new output (AirPods, CarPlay, a speaker) stops the engine; a media services reset drops the session too.
    /// Either way the silence starts again, or iOS would suspend Coral.
    private func observe() {
        let nc = NotificationCenter.default
        observers = [
            nc.addObserver(forName: .AVAudioEngineConfigurationChange, object: nil, queue: .main) { [weak self] n in
                let changed = n.object as AnyObject?
                // queue: .main, so this runs on the main thread.
                MainActor.assumeIsolated {
                    guard let self, self.holding, changed === self.engine else { return }
                    console("silent session: output changed, restarting")
                    self.build()
                }
            },
            nc.addObserver(forName: AVAudioSession.mediaServicesWereResetNotification, object: nil, queue: .main) { [weak self] _ in
                // queue: .main, so this runs on the main thread.
                MainActor.assumeIsolated {
                    guard let self, self.holding else { return }
                    console("silent session: media services reset, restarting")
                    self.engine = nil
                    Task {
                        guard await Self.activate(), self.holding else { return }
                        self.build()
                    }
                }
            },
        ]
    }

    #if DEBUG
    /// Tests: the engine playing the silence now.
    var engineForTesting: AVAudioEngine? { engine }
    #endif
}

/// Not on the main actor: the render block runs on the audio thread.
private enum Silence {
    static func node() -> AVAudioSourceNode {
        AVAudioSourceNode { _, _, _, buffers in
            for b in UnsafeMutableAudioBufferListPointer(buffers) {
                if let data = b.mData { memset(data, 0, Int(b.mDataByteSize)) }
            }
            return noErr
        }
    }
}
