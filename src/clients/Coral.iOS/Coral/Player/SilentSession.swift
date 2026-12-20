import AVFoundation
import os

private let log = Logger(subsystem: "app.coral.ios", category: "silence")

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
    /// How long the silence stays across a hub drop, so a locked iPhone is not suspended before the hub is back.
    static let reconnectLimit: TimeInterval = 60

    ///   reconnecting: the hub dropped while another device played, under `reconnectLimit` ago. It only keeps a
    ///   silence that holds; it never starts one.
    static func shouldHold(remote: Bool, playing: Bool, pausedAt: Date?, holding: Bool, otherAudio: Bool,
                           interrupted: Bool, reconnecting: Bool = false, now: Date) -> Bool {
        guard !interrupted else { return false }
        guard remote else { return holding && reconnecting }
        if !holding, otherAudio { return false }
        if playing { return true }
        guard let pausedAt else { return false }
        return now.timeIntervalSince(pausedAt) < pauseLimit
    }
}

/// The sound side of the silence, behind a protocol so the tests run without audio.
@MainActor protocol SilentOutput: AnyObject {
    var otherAudioPlaying: Bool { get }
    /// Claims a non-mixable `.playback` session and plays silence. False when iOS refused the session (a start from
    /// the background, another app holding it): nothing is held then.
    func start() async -> Bool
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
    /// Counts starts, so a failed start only clears `holding` when no later start is waiting.
    private var starts = 0

    var otherAudioPlaying: Bool { output.otherAudioPlaying }

    init(output: SilentOutput) {
        self.output = output
        chain = { _ in }
        chain = { [weak self] body in self?.ownChain(body) }
    }

    func set(_ on: Bool) {
        guard on != holding else { return }
        holding = on
        log.info("\(on ? "start" : "stop", privacy: .public)")
        if on {
            starts += 1
            let start = starts
            chain { [output, weak self] in
                guard !(await output.start()), let self else { return }
                // No session: the volume buttons take their own (afterStop), and the next hub update tries again.
                log.error("start failed")
                if self.holding, start == self.starts { self.holding = false }
                await self.afterStop?()
            }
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

    func start() async -> Bool {
        guard !holding else { return true }
        bufferBefore = AVAudioSession.sharedInstance().preferredIOBufferDuration
        guard await Self.activate() else { bufferBefore = nil; return false }
        holding = true
        observe()
        guard build() else {
            // No output to play to: give the session back, so the volume buttons can take their own.
            await stop()
            return false
        }
        return true
    }

    func stop() async {
        // Never claimed (the start failed): nothing of ours to end.
        guard holding else { return }
        holding = false
        observers.forEach(NotificationCenter.default.removeObserver)
        observers = []
        engine?.stop()
        engine = nil
        let buffer = bufferBefore ?? 0
        bufferBefore = nil
        await Task.detached {
            let s = AVAudioSession.sharedInstance()
            // A failed deactivation leaves the session on and other apps are not told to resume: say so in the log.
            do { try s.setActive(false, options: .notifyOthersOnDeactivation) } catch {
                log.error("session end: \(error.localizedDescription, privacy: .public)")
            }
            do { try s.setPreferredIOBufferDuration(buffer) } catch {
                log.error("buffer size: \(error.localizedDescription, privacy: .public)")
            }
        }.value
    }

    /// Claims the non-mixable session. Off the main thread: setActive can block it.
    private static func activate() async -> Bool {
        await Task.detached { () -> Bool in
            let s = AVAudioSession.sharedInstance()
            do {
                try s.setCategory(.playback, mode: .default)
                // The largest buffer iOS allows: the app wakes for audio about 10 times a second.
                do { try s.setPreferredIOBufferDuration(0.1) } catch {
                    // The default buffer only wakes the app more often.
                    log.error("buffer size: \(error.localizedDescription, privacy: .public)")
                }
                try s.setActive(true)
                return true
            } catch {
                log.error("session: \(error.localizedDescription, privacy: .public)")
                return false
            }
        }.value
    }

    /// A new engine at the output's current sample rate, started. Replaces the one before. False when there is no
    /// output (sample rate 0, as on a simulator without a sound device or in the middle of a route change): connecting
    /// then raises an Objective-C exception that would end the app.
    @discardableResult
    private func build() -> Bool {
        engine?.stop()
        engine = nil
        let engine = AVAudioEngine()
        let format = engine.outputNode.inputFormat(forBus: 0)
        guard format.sampleRate > 0, format.channelCount > 0,
              let mono = AVAudioFormat(standardFormatWithSampleRate: format.sampleRate, channels: 1) else {
            log.error("no audio output (\(format.sampleRate, privacy: .public) Hz, \(format.channelCount, privacy: .public) channels)")
            return false
        }
        let source = Silence.node()
        engine.attach(source)
        engine.connect(source, to: engine.mainMixerNode, format: mono)
        // Set before the start: a configuration change that comes at once must find it.
        self.engine = engine
        do {
            try engine.start()
            return true
        } catch {
            log.error("engine: \(error.localizedDescription, privacy: .public)")
            return false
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
                    log.info("output changed, restarting")
                    self.build()
                }
            },
            // A rebuild found no output (mid route change): there is no engine left to post a change, so the next
            // route change tries again.
            nc.addObserver(forName: AVAudioSession.routeChangeNotification, object: nil, queue: .main) { [weak self] _ in
                // queue: .main, so this runs on the main thread.
                MainActor.assumeIsolated {
                    guard let self, self.holding, self.engine == nil else { return }
                    log.info("route changed with no engine, restarting")
                    self.build()
                }
            },
            nc.addObserver(forName: AVAudioSession.mediaServicesWereResetNotification, object: nil, queue: .main) { [weak self] _ in
                // queue: .main, so this runs on the main thread.
                MainActor.assumeIsolated {
                    guard let self, self.holding else { return }
                    log.info("media services reset, restarting")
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
