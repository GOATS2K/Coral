import AVFoundation
import MediaPlayer
import UIKit

// The volume buttons (task 309): while this iPhone controls another device that has a volume and the app is open, a
// press on the iPhone's volume buttons changes that device's volume and shows the volume panel. iOS has no public
// call for the buttons, so Coral watches AVAudioSession.outputVolume, which needs an active session: an .ambient one,
// which mixes with other apps and never ducks them. After each press the iPhone's own volume is put back with the
// slider of a hidden MPVolumeView (undocumented, option B of the plan); when that slider is missing, the iPhone's
// volume moves with the presses (option A). The hidden MPVolumeView also keeps iOS's own volume display away.

/// Runs `action` on the main actor once `duration` has passed. The app waits in real time (`VolumeTimer.real`);
/// the tests pass a fake that runs the action when the test says so.
typealias VolumeTimer = @MainActor (_ duration: Duration, _ action: @escaping @MainActor () -> Void) -> Void

enum VolumeTimers {
    static let real: VolumeTimer = { duration, action in
        Task { @MainActor in
            try? await Task.sleep(for: duration)
            action()
        }
    }
}

/// Turns changes of the iPhone's volume into steps for the other device. It holds no volume: the base comes from
/// RemoteControl (#306's hold, else the reported volume).
struct VolumeButtonLogic {
    /// One press of the iPhone's buttons, as iOS steps its own volume.
    static let step = 1.0 / 16
    /// A headset, CarPlay or AirPlay coming or going sets its own volume: changes this soon after a route change are
    /// not presses.
    static let routeQuiet: TimeInterval = 1
    /// Changes this soon after the session starts are the session settling, not presses.
    static let startQuiet: TimeInterval = 0.3
    /// How long the put-back value (option B) may take to come back as a change.
    static let resetWait: TimeInterval = 0.5

    private var startedAt: Date?
    private var routeChangedAt: Date?
    /// Option B: an iPhone volume a press was put back to, until its change comes in or `resetWait` runs out.
    private struct PutBack { let value: Float; var at: Date }
    /// Held buttons can bring the next press before a put-back's change, so several can wait at once.
    private var putBacks: [PutBack] = []

    static func shouldWatch(remoteVolume: Double?, active: Bool, otherAudio: Bool) -> Bool {
        remoteVolume != nil && active && !otherAudio
    }

    mutating func started(at date: Date) { startedAt = date; routeChangedAt = nil; putBacks = [] }
    mutating func ended() { startedAt = nil; routeChangedAt = nil; putBacks = [] }
    mutating func routeChanged(at date: Date) { routeChangedAt = date }

    /// A new output (headphones, CarPlay, AirPlay) sets its own volume. Coral's own category switch to .ambient is
    /// a route change too, and is no reason to ignore presses.
    static func isNewOutput(_ reason: AVAudioSession.RouteChangeReason) -> Bool {
        [.newDeviceAvailable, .oldDeviceUnavailable, .override].contains(reason)
    }
    /// Option B: the iPhone's volume was put back to `value` after a press.
    mutating func putBack(_ value: Float, at date: Date) {
        putBacks.removeAll { abs($0.value - value) < 0.001 }
        putBacks.append(PutBack(value: value, at: date))
    }

    /// Option B: where to put the iPhone back after a press from `old`. While an earlier put-back is still on its
    /// way, the iPhone goes back to that one's value (where the run of presses started).
    mutating func putBackValue(old: Float, at date: Date) -> Float {
        putBacks.removeAll { date.timeIntervalSince($0.at) >= Self.resetWait }
        return putBacks.first?.value ?? old
    }

    /// The iPhone's volume went from `from` to `to`. Returns the other device's new volume (one step per press from
    /// `base`, 0…1), or nil when this was no press.
    mutating func outputChanged(from: Float, to: Float, at date: Date, base: Double?) -> Double? {
        guard let startedAt else { return nil }
        putBacks.removeAll { date.timeIntervalSince($0.at) >= Self.resetWait }
        if let i = putBacks.firstIndex(where: { abs(to - $0.value) < 0.001 }) {
            putBacks.remove(at: i)
            return nil
        }
        if date.timeIntervalSince(startedAt) < Self.startQuiet { return nil }
        if let at = routeChangedAt, date.timeIntervalSince(at) < Self.routeQuiet { return nil }
        guard let base, let steps = Self.steps(from: Double(from), to: Double(to)) else { return nil }
        return min(1, max(0, base + Double(steps) * Self.step))
    }

    /// Whole steps from one value to the other: one press, or two that iOS joined. At 0 and 1 iOS stops short of a
    /// whole step, so a smaller change that ends there counts as one.
    static func steps(from: Double, to: Double) -> Int? {
        let delta = to - from
        let n = (delta / step).rounded()
        if n != 0, abs(n) <= 2, abs(delta - n * step) < 0.01 { return Int(n) }
        if abs(delta) >= 0.01, abs(delta) < step + 0.01, to <= 0.001 || to >= 0.999 { return delta > 0 ? 1 : -1 }
        return nil
    }
}

/// The iPhone side the volume buttons need, behind a protocol so the tests run without hardware.
@MainActor protocol SystemVolume: AnyObject {
    var otherAudioPlaying: Bool { get }
    /// Starts the .ambient session and the hidden volume view.
    func activate() async
    /// Ends the session and puts back the category Player uses.
    func deactivate() async
    /// Another session is already on (Player's silence, task 374): only the hidden volume view.
    func attach()
    /// Removes the hidden volume view and leaves the session to its owner.
    func detach()
    /// Ends Player's session after it stopped playing here (other apps may go on).
    func release() async
    /// Calls `changed(old, new)` for each change of the iPhone's volume.
    func observe(_ changed: @escaping @MainActor (Float, Float) -> Void)
    func stopObserving()
    /// Option B: puts the iPhone's volume back. False when that can't be done here (option A).
    func putBack(_ value: Float) -> Bool
}

/// Owns the watch on the volume buttons: starts it while the rules allow, ends it otherwise.
@MainActor final class VolumeKeys {
    private let remote: RemoteControl
    private let system: SystemVolume
    private let now: () -> Date
    private var logic = VolumeButtonLogic()
    private var active = false
    /// Whether Coral watches (or is about to). Changes at once; the session follows in `work`.
    private(set) var watching = false
    /// Session work, one after the other, so an end never overtakes a start.
    private var work: Task<Void, Never>?
    private var observers: [NSObjectProtocol] = []
    /// Player's silence holds a `.playback` session (task 374). While it does, the watch uses that session: no
    /// `.ambient` switch, and the end leaves the session on.
    var sessionHeld: @MainActor () -> Bool = { false }
    /// While another app's audio keeps the buttons with iOS, how often to look again. iOS tells an app without an
    /// active session nothing when that audio stops.
    var otherAudioCheck: Duration = .seconds(2)
    private let timer: VolumeTimer
    /// The other-audio check that is waiting, if any. A newer number (or nil) cancels an older one.
    private var otherAudioWait: Int?
    private var otherAudioWaits = 0

    init(remote: RemoteControl, system: SystemVolume, now: @escaping () -> Date = Date.init,
         timer: @escaping VolumeTimer = VolumeTimers.real) {
        self.remote = remote
        self.system = system
        self.now = now
        self.timer = timer
        listen()
    }

    /// The app moved between foreground and not.
    func setActive(_ on: Bool) { active = on; update() }

    /// Starts or ends the watch to match the rules.
    func update() {
        let otherAudio = system.otherAudioPlaying
        let want = VolumeButtonLogic.shouldWatch(remoteVolume: remote.volume, active: active, otherAudio: otherAudio)
        if want, !watching { start() } else if !want, watching { end() }
        // Only another app's audio is in the way: look again until it stops.
        if otherAudio, active, remote.volume != nil { waitForOtherAudio() } else { otherAudioWait = nil }
    }

    private func waitForOtherAudio() {
        guard otherAudioWait == nil else { return }
        otherAudioWaits += 1
        let wait = otherAudioWaits
        otherAudioWait = wait
        timer(otherAudioCheck) { [weak self] in
            guard let self, self.otherAudioWait == wait else { return }
            self.otherAudioWait = nil
            self.update()
        }
    }

    /// Player stopped playing here (`halt`): its session ends in the same chain as the watch's start, so it can't
    /// end the .ambient session that starts after it. While watching, the session is the watch's and stays on.
    func playerStopped() {
        chain { [self] in
            guard !watching, !sessionHeld() else { return }
            await system.release()
        }
    }

    /// Ends the watch; done when the session is off. Player calls it before it claims the session.
    func endNow() async {
        if watching { end() }
        await work?.value
    }

    /// Waits for the session work so far (tests).
    func settled() async { await work?.value }

    private func start() {
        console("volume buttons: watching")
        watching = true
        logic.started(at: now())
        chain { [self] in
            if sessionHeld() { system.attach() } else { await system.activate() }
            guard watching else { return }
            system.observe { [weak self] old, new in self?.changed(from: old, to: new) }
        }
    }

    private func end() {
        console("volume buttons: back to iOS")
        watching = false
        logic.ended()
        chain { [self] in
            system.stopObserving()
            if sessionHeld() { system.detach() } else { await system.deactivate() }
        }
    }

    /// Player's silence stopped and ended its session (runs in the chain): a watch still going needs its own.
    func silenceStopped() async {
        guard watching else { return }
        await system.activate()
    }

    /// Runs audio session work after the work before it. Player's silence uses it too (`SessionChain`).
    func chain(_ body: @escaping @MainActor () async -> Void) {
        let previous = work
        work = Task { await previous?.value; await body() }
    }

    private func changed(from old: Float, to new: Float) {
        guard watching else { return }
        let base = remote.volumeHold.value ?? remote.volume
        guard let x = logic.outputChanged(from: old, to: new, at: now(), base: base) else {
            console("volume buttons: \(old) → \(new) is no press")
            return
        }
        console("volume buttons: \(old) → \(new), volume \(x)")
        remote.pressedVolume(to: x)
        let back = logic.putBackValue(old: old, at: now())
        if system.putBack(back) { logic.putBack(back, at: now()) }
    }

    /// Route changes, calls and other apps' audio, for as long as the app runs.
    private func listen() {
        let nc = NotificationCenter.default
        observers = [
            nc.addObserver(forName: AVAudioSession.routeChangeNotification, object: nil, queue: .main) { [weak self] n in
                let reason = (n.userInfo?[AVAudioSessionRouteChangeReasonKey] as? UInt).flatMap(AVAudioSession.RouteChangeReason.init)
                MainActor.assumeIsolated {
                    guard let self, let reason, VolumeButtonLogic.isNewOutput(reason) else { return }
                    self.logic.routeChanged(at: self.now())
                }
            },
            // A call or Siri ends the watch. It starts again when the app is active again.
            nc.addObserver(forName: AVAudioSession.interruptionNotification, object: nil, queue: .main) { [weak self] n in
                let began = (n.userInfo?[AVAudioSessionInterruptionTypeKey] as? UInt) == AVAudioSession.InterruptionType.began.rawValue
                MainActor.assumeIsolated { guard let self else { return }; if began, self.watching { self.end() } else { self.update() } }
            },
            // Another app starts or stops playing: it keeps the buttons while it plays.
            nc.addObserver(forName: AVAudioSession.silenceSecondaryAudioHintNotification, object: nil, queue: .main) { [weak self] _ in
                MainActor.assumeIsolated { self?.update() }
            },
        ]
    }
}

/// The real iPhone: AVAudioSession and a hidden MPVolumeView in the key window.
@MainActor final class AudioSessionVolume: SystemVolume {
    private var observation: NSKeyValueObservation?
    private var volumeView: MPVolumeView?

    var otherAudioPlaying: Bool { AVAudioSession.sharedInstance().isOtherAudioPlaying }

    func activate() async {
        addVolumeView()
        // Off the main thread: setActive can block it.
        await Task.detached {
            let s = AVAudioSession.sharedInstance()
            do {
                try s.setCategory(.ambient)
                try s.setActive(true)
            } catch { console("volume buttons: \(error)") }
        }.value
    }

    /// While an MPVolumeView is in the window, iOS shows no volume display of its own.
    private func addVolumeView() {
        if volumeView == nil, let window = UIApplication.shared.connectedScenes
            .compactMap({ ($0 as? UIWindowScene)?.keyWindow }).first {
            let v = MPVolumeView(frame: CGRect(x: 0, y: 0, width: 1, height: 1))
            v.alpha = 0.01
            v.isUserInteractionEnabled = false
            v.accessibilityElementsHidden = true
            window.addSubview(v)
            volumeView = v
        }
    }

    func attach() { addVolumeView() }

    func detach() {
        volumeView?.removeFromSuperview()
        volumeView = nil
    }

    func deactivate() async {
        volumeView?.removeFromSuperview()
        volumeView = nil
        await Task.detached {
            let s = AVAudioSession.sharedInstance()
            try? s.setActive(false)
            try? s.setCategory(.playback, mode: .default)
        }.value
    }

    func release() async {
        await Task.detached { try? AVAudioSession.sharedInstance().setActive(false, options: .notifyOthersOnDeactivation) }.value
    }

    func observe(_ changed: @escaping @MainActor (Float, Float) -> Void) {
        observation = AVAudioSession.sharedInstance().observe(\.outputVolume, options: [.old, .new]) { _, c in
            guard let old = c.oldValue, let new = c.newValue, old != new else { return }
            DispatchQueue.main.async { changed(old, new) }
        }
    }

    func stopObserving() {
        observation?.invalidate()
        observation = nil
    }

    func putBack(_ value: Float) -> Bool {
        guard let slider = volumeView.flatMap(Self.slider) else { return false }
        // The slider's change only lands on the next turn of the run loop.
        DispatchQueue.main.async { slider.value = value }
        return true
    }

    private static func slider(in view: UIView) -> UISlider? {
        for v in view.subviews {
            if let s = v as? UISlider { return s }
            if let s = slider(in: v) { return s }
        }
        return nil
    }
}
