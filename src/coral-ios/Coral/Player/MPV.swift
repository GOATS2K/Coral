import Foundation
import Libmpv

/// A thin audio-only wrapper around libmpv. Events are read on a dedicated thread and handed to `onEvent`
/// on the main queue; commands can be sent from any thread (libmpv is thread-safe).
final class MPV: @unchecked Sendable {
    enum Event {
        case pause(Bool)
        case timePos(Double)
        case duration(Double)
        case playlistPos(Int)
        case idle(Bool)
        case buffering(Bool)
        case endFile(error: String?)
        case fileLoaded
    }

    private let handle: OpaquePointer
    var onEvent: ((Event) -> Void)?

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

        let t = Thread { [weak self] in self?.loop() }
        t.name = "mpv-events"
        t.qualityOfService = .userInitiated
        t.start()
    }

    private func set(_ name: String, _ value: String) {
        check(mpv_set_option_string(handle, name, value), "option \(name)")
    }

    private func observe(_ name: String, _ format: mpv_format, _ id: UInt64) {
        mpv_observe_property(handle, id, name, format)
    }

    private func check(_ status: Int32, _ what: String) {
        if status < 0 { console("mpv \(what) failed: \(String(cString: mpv_error_string(status)))") }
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

    /// mpv's `af` (audio filter chain); empty clears it. Applies to what's playing straight away.
    func setAudioFilter(_ chain: String) {
        check(mpv_set_property_string(handle, "af", chain), "set af")
    }

    func setPause(_ paused: Bool) {
        var flag: Int32 = paused ? 1 : 0
        check(mpv_set_property(handle, "pause", MPV_FORMAT_FLAG, &flag), "set pause")
    }

    private func loop() {
        while true {
            guard let ev = mpv_wait_event(handle, -1)?.pointee else { continue }
            switch ev.event_id {
            case MPV_EVENT_SHUTDOWN:
                return
            case MPV_EVENT_LOG_MESSAGE:
                if let msg = ev.data?.assumingMemoryBound(to: mpv_event_log_message.self).pointee {
                    console("mpv[\(String(cString: msg.prefix))] \(String(cString: msg.text).trimmingCharacters(in: .newlines))")
                }
            case MPV_EVENT_FILE_LOADED:
                emit(.fileLoaded)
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
                case 1: if has { emit(.pause(p.data.load(as: Int32.self) != 0)) }
                case 2: emit(.timePos(has ? p.data.load(as: Double.self) : 0))
                case 3: emit(.duration(has ? p.data.load(as: Double.self) : 0))
                case 4: emit(.playlistPos(has ? Int(p.data.load(as: Int64.self)) : -1))
                case 5: if has { emit(.idle(p.data.load(as: Int32.self) != 0)) }
                case 6: if has { emit(.buffering(p.data.load(as: Int32.self) != 0)) }
                default: break
                }
            default:
                break
            }
        }
    }

    private func emit(_ e: Event) {
        DispatchQueue.main.async { [weak self] in self?.onEvent?(e) }
    }
}
