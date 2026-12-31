import Foundation
import Libmpv
import Synchronization

/// A thin audio-only wrapper around libmpv. Events are read on a dedicated thread and handed to `onEvent`
/// on the main queue; commands can be sent from any thread (libmpv is thread-safe). `time-pos` goes through a
/// `PositionThrottle` on the event thread, so the main queue gets a few positions a second.
///
/// The event thread holds only the `Core`, never the `MPV`. When the owner lets go of the `MPV`, its `deinit` asks the
/// thread to stop; the thread leaves its loop, destroys the handle (`mpv_terminate_destroy`) and ends.
final class MPV: Sendable {
    enum Event: Sendable {
        case pause(Bool)
        case timePos(Double)
        case duration(Double)
        case playlistPos(Int)
        case idle(Bool)
        case buffering(Bool)
        case endFile(error: String?)
        case fileLoaded
        case loaded(LoadedRanges)
    }

    private let core: Core
    /// Set by the owner before events flow; read on the main queue only.
    @MainActor var onEvent: ((Event) -> Void)?

    #if DEBUG
    /// Tests: how many mpv instances (and event threads) are alive in this process.
    static let alive = Atomic<Int>(0)
    #endif

    init() {
        let core = Core()
        self.core = core
        #if DEBUG
        Self.alive.add(1, ordering: .relaxed)
        #endif
        let t = Thread { [weak self] in
            core.run { event in
                DispatchQueue.main.async { [weak self] in self?.onEvent?(event) }
            }
            // Until `stop()` has made its last call on the handle (also when mpv's core ended on its own: `MPV` may
            // still send commands to it, which fail and are logged).
            core.waitForRelease()
            mpv_terminate_destroy(core.handle)
            #if DEBUG
            MPV.alive.subtract(1, ordering: .relaxed)
            #endif
        }
        t.name = "mpv-events"
        t.qualityOfService = .userInitiated
        t.start()
    }

    deinit {
        core.stop()
    }

    func command(_ args: [String]) { core.command(args) }

    /// mpv's `af` (audio filter chain); empty clears it. Applies to what's playing straight away.
    func setAudioFilter(_ chain: String) {
        core.check(mpv_set_property_string(core.handle, "af", chain), "set af")
    }

    /// Call before a `loadfile` or `seek`: the position Player waits from until audio flows (`waitingFrom`).
    func expect(from start: Double) {
        core.expected.store(start.bitPattern, ordering: .releasing)
    }

    /// Whether to send `.loaded`: only the screen needs it. Turned on, the current ranges come at once.
    @MainActor func watchLoaded(_ on: Bool) {
        guard core.watching.exchange(on, ordering: .acquiringAndReleasing) != on else { return }
        if on { core.observe("demuxer-cache-state", MPV_FORMAT_NONE, Core.loadedId) } else { mpv_unobserve_property(core.handle, Core.loadedId) }
    }

    func setPause(_ paused: Bool) {
        var flag: Int32 = paused ? 1 : 0
        core.check(mpv_set_property(core.handle, "pause", MPV_FORMAT_FLAG, &flag), "set pause")
    }
}

/// The mpv handle and what the event thread needs. The thread owns it; `MPV` only sends commands through it.
// @unchecked Sendable: `handle` is only passed to libmpv, which is thread-safe, and only the event thread destroys it,
// after its loop has ended (libmpv forbids destroying a handle while a thread waits on it). `expected`,
// `watching` and `stopping` are atomic, and `released` is a semaphore. The throttles live in `run`, on the event thread alone.
private final class Core: @unchecked Sendable {
    let handle: OpaquePointer
    /// Where the next load or seek starts (a Double's bits), for the throttle. `none`: not given.
    let expected = Atomic<UInt64>(Core.none)
    static let none = UInt64.max
    /// `MPV.watchLoaded`.
    let watching = Atomic<Bool>(false)
    static let loadedId: UInt64 = 7
    private let stopping = Atomic<Bool>(false)
    /// Signalled by `stop()` after its last call on the handle; the event thread waits for it before destroying.
    private let released = DispatchSemaphore(value: 0)

    init() {
        handle = mpv_create()
        // Audio only: no video output, and embedded cover art is not treated as a video track.
        set("vo", "null")
        set("vid", "no")
        set("audio-display", "no")
        // Without exclusive mode mpv opens a mixable audio session, and iOS then shows no lock screen controls.
        set("audio-exclusive", "yes")
        // Gapless settings shared with the Electron client (coral-app/electron/mpv-player.mjs).
        set("gapless-audio", "yes")
        set("prefetch-playlist", "yes")
        set("audio-buffer", "1.0")
        set("idle", "yes")
        set("keep-open", "no")
        set("cache", "yes")
        set("demuxer-max-bytes", "64MiB")
        // ffmpeg takes a playlist the server is still making for a live stream and starts near its end: start at its first part.
        set("demuxer-lavf-o", "live_start_index=0")
        set("network-timeout", "20")
        set("user-agent", "Coral iOS")
        set("input-default-bindings", "no")
        set("terminal", "no")
        #if DEBUG
        if let ao = ProcessInfo.processInfo.environment["MPV_AO"] { set("ao", ao) }
        mpv_request_log_messages(handle, ProcessInfo.processInfo.environment["MPV_LOG"] ?? "warn")
        #endif
        check(mpv_initialize(handle), "initialize")

        observe("pause", MPV_FORMAT_FLAG, 1)
        observe("time-pos", MPV_FORMAT_DOUBLE, 2)
        observe("duration", MPV_FORMAT_DOUBLE, 3)
        observe("playlist-pos", MPV_FORMAT_INT64, 4)
        observe("idle-active", MPV_FORMAT_FLAG, 5)
        observe("paused-for-cache", MPV_FORMAT_FLAG, 6)
    }

    /// Asks the event thread to leave its loop. Any thread.
    func stop() {
        stopping.store(true, ordering: .releasing)
        mpv_wakeup(handle)
        released.signal()
    }

    /// The event thread, after `run`: returns once `stop()` is done with the handle.
    func waitForRelease() { released.wait() }

    func set(_ name: String, _ value: String) {
        check(mpv_set_option_string(handle, name, value), "option \(name)")
    }

    func observe(_ name: String, _ format: mpv_format, _ id: UInt64) {
        mpv_observe_property(handle, id, name, format)
    }

    func check(_ status: Int32, _ what: String) {
        if status < 0 { Log.player.error("mpv \(what, privacy: .public) failed: \(String(cString: mpv_error_string(status)), privacy: .public)") }
    }

    func command(_ args: [String]) {
        var cargs = args.map { strdup($0) } + [nil]
        defer { cargs.forEach { free($0) } }
        cargs.withUnsafeMutableBufferPointer { buf in
            buf.baseAddress!.withMemoryRebound(to: UnsafePointer<CChar>?.self, capacity: buf.count) { ptr in
                check(mpv_command(handle, ptr), "command \(args.first ?? "")")
            }
        }
    }

    private func takeExpected() -> Double? {
        let bits = expected.exchange(Self.none, ordering: .acquiring)
        return bits == Self.none ? nil : Double(bitPattern: bits)
    }

    /// What mpv has loaded now. `cache-end` in the same map is a guess; `seekable-ranges` is what is there.
    private func loadedRanges() -> LoadedRanges {
        var root = mpv_node()
        guard mpv_get_property(handle, "demuxer-cache-state", MPV_FORMAT_NODE, &root) >= 0 else { return LoadedRanges() }
        defer { mpv_free_node_contents(&root) }
        let state = root.fields
        guard let list = state["seekable-ranges"], list.format == MPV_FORMAT_NODE_ARRAY, let ranges = list.u.list?.pointee else { return LoadedRanges() }
        let found = (0..<Int(ranges.num)).compactMap { i -> ClosedRange<Double>? in
            let range = ranges.values[i].fields
            guard let start = range["start"]?.u.double_, let end = range["end"]?.u.double_, start <= end else { return nil }
            return start...end
        }
        return LoadedRanges(ranges: found.sorted { $0.lowerBound < $1.lowerBound }, toEnd: state["eof-cached"]?.u.flag == 1)
    }

    /// The event loop, on the event thread. Returns when `stop()` was called or mpv shut down.
    func run(emit: (MPV.Event) -> Void) {
        var throttle = PositionThrottle()
        var loadedThrottle = LoadedThrottle()
        func sendLoaded() {
            guard watching.load(ordering: .acquiring) else { return }
            let now = loadedRanges()
            if loadedThrottle.sends(now, at: ProcessInfo.processInfo.systemUptime) { emit(.loaded(now)) }
        }
        while !stopping.load(ordering: .acquiring) {
            guard let ev = mpv_wait_event(handle, -1)?.pointee else { continue }
            switch ev.event_id {
            case MPV_EVENT_SHUTDOWN:
                return
            case MPV_EVENT_LOG_MESSAGE:
                if let msg = ev.data?.assumingMemoryBound(to: mpv_event_log_message.self).pointee {
                    Log.player.debug("mpv[\(String(cString: msg.prefix), privacy: .public)] \(PlayLog.redact(String(cString: msg.text).trimmingCharacters(in: .newlines)), privacy: .public)")
                }
            case MPV_EVENT_START_FILE:
                // A new file: a start left from the file before (a wait that never ended) goes.
                throttle.reset(from: takeExpected(), newFile: true)
            case MPV_EVENT_SEEK, MPV_EVENT_PLAYBACK_RESTART:
                throttle.reset(from: takeExpected())
            case MPV_EVENT_FILE_LOADED:
                throttle.reset(from: takeExpected())
                emit(.fileLoaded)
                // Player leaves out ranges from before this: they can be the last file's.
                loadedThrottle = LoadedThrottle()
                sendLoaded()
            case MPV_EVENT_END_FILE:
                if let end = ev.data?.assumingMemoryBound(to: mpv_event_end_file.self).pointee, end.reason == MPV_END_FILE_REASON_ERROR {
                    emit(.endFile(error: String(cString: mpv_error_string(end.error))))
                } else {
                    emit(.endFile(error: nil))
                }
            case MPV_EVENT_PROPERTY_CHANGE:
                guard let p = ev.data?.assumingMemoryBound(to: mpv_event_property.self).pointee else { continue }
                let has = p.format != MPV_FORMAT_NONE && p.data != nil
                switch ev.reply_userdata {
                case 1:
                    guard has else { break }
                    let paused = p.data.load(as: Int32.self) != 0
                    // Where it stopped, exactly; after a resume the first movement goes out at once. A resume leaves
                    // Player's start to the load or seek it belongs to: it can come before mpv's START_FILE.
                    if paused { if let t = throttle.flush() { emit(.timePos(t)) } } else { throttle.reset(from: nil) }
                    emit(.pause(paused))
                case 2:
                    if !has { throttle.reset(from: nil) }
                    if let t = throttle.position(has ? p.data.load(as: Double.self) : 0) { emit(.timePos(t)) }
                case 3: emit(.duration(has ? p.data.load(as: Double.self) : 0))
                case 4: emit(.playlistPos(has ? Int(p.data.load(as: Int64.self)) : -1))
                case 5: if has { emit(.idle(p.data.load(as: Int32.self) != 0)) }
                case 6:
                    guard has else { break }
                    let stalled = p.data.load(as: Int32.self) != 0
                    if stalled, let t = throttle.flush() { emit(.timePos(t)) }
                    emit(.buffering(stalled))
                case Self.loadedId: sendLoaded()
                default: break
                }
            default:
                break
            }
        }
    }
}

private extension mpv_node {
    /// A map's values by key.
    var fields: [String: mpv_node] {
        guard format == MPV_FORMAT_NODE_MAP, let map = u.list?.pointee else { return [:] }
        return Dictionary((0..<Int(map.num)).compactMap { i in map.keys[i].map { (String(cString: $0), map.values[i]) } }, uniquingKeysWith: { first, _ in first })
    }
}
