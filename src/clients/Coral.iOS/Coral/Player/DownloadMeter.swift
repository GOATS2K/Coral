import Darwin
import Foundation
import os

/// While downloads run, logs every 10 s how often progress reached the main actor and how busy the main thread was
/// (its own CPU time), so a Release build can be measured with `log show` or Console. Each progress write is also an
/// `os_signpost` event for Instruments.
@MainActor
final class DownloadMeter {
    nonisolated static let log = Logger(subsystem: "app.coral.ios", category: "downloads")
    nonisolated static let signposter = OSSignposter(subsystem: "app.coral.ios", category: "downloads")
    private var writes = 0
    private var ticker: Task<Void, Never>?

    func progressWritten() {
        writes += 1
        Self.signposter.emitEvent("progress")
    }

    func start() {
        guard ticker == nil else { return }
        ticker = Task { [weak self] in
            var wall = ProcessInfo.processInfo.systemUptime, main = Self.threadCPU(), app = Self.processCPU()
            while !Task.isCancelled {
                try? await Task.sleep(for: .seconds(10))
                guard let self, !Task.isCancelled else { return }
                let w = ProcessInfo.processInfo.systemUptime, m = Self.threadCPU(), a = Self.processCPU()
                let s = w - wall
                Self.log.notice("meter: \(s, format: .fixed(precision: 1)) s, \(self.writes) progress updates, main thread \(m - main, format: .fixed(precision: 2)) s busy (\(100 * (m - main) / s, format: .fixed(precision: 1))%), app \(a - app, format: .fixed(precision: 2)) s CPU")
                self.writes = 0
                wall = w; main = m; app = a
            }
        }
    }

    func stop() {
        ticker?.cancel()
        ticker = nil
    }

    /// CPU seconds of the calling thread (the meter runs on the main actor, so the main thread's).
    private static func threadCPU() -> Double {
        var info = thread_basic_info()
        var count = mach_msg_type_number_t(MemoryLayout<thread_basic_info_data_t>.size / MemoryLayout<integer_t>.size)
        let port = mach_thread_self()
        defer { mach_port_deallocate(mach_task_self_, port) }
        let kr = withUnsafeMutablePointer(to: &info) {
            $0.withMemoryRebound(to: integer_t.self, capacity: Int(count)) { thread_info(port, thread_flavor_t(THREAD_BASIC_INFO), $0, &count) }
        }
        guard kr == KERN_SUCCESS else { return 0 }
        return Double(info.user_time.seconds + info.system_time.seconds) + Double(info.user_time.microseconds + info.system_time.microseconds) / 1e6
    }

    /// CPU seconds of the whole app.
    private static func processCPU() -> Double {
        var u = rusage()
        getrusage(RUSAGE_SELF, &u)
        return Double(u.ru_utime.tv_sec + u.ru_stime.tv_sec) + Double(u.ru_utime.tv_usec + u.ru_stime.tv_usec) / 1e6
    }
}
