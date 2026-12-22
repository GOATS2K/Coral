#if DEBUG
import Darwin
import Foundation

/// Main-thread CPU time for performance runs (NavigationPerfUITests). `sample` and Instruments need rights a sandboxed
/// agent doesn't have, so the app measures itself: with CORAL_DEBUG_MAIN_THREAD_LOG set to a file, a background
/// thread appends "<unix time> <main-thread CPU ms>" every 50 ms. On the simulator the path is on the Mac.
enum MainThreadMeter {
    /// Call on the main thread.
    @MainActor static func startIfAsked() {
        startLaunchLogIfAsked()
        logSearchesIfAsked()
        logCachesIfAsked()
        guard let path = ProcessInfo.processInfo.environment["CORAL_DEBUG_MAIN_THREAD_LOG"] else { return }
        let main = mach_thread_self()
        FileManager.default.createFile(atPath: path, contents: nil)
        guard let file = FileHandle(forWritingAtPath: path) else { return }
        let thread = Thread {
            while true {
                file.write(Data("\(Date().timeIntervalSince1970) \(cpuMilliseconds(main))\n".utf8))
                usleep(50_000)
            }
        }
        thread.qualityOfService = .utility
        thread.start()
    }

    /// With CORAL_DEBUG_CACHE_LOG set to a file, appends "<unix time> <footprint MB> <glows> <cover colours>" once a
    /// second (CacheStats). The timer runs on the main thread, where the colour count lives.
    private static func logCachesIfAsked() {
        guard let path = ProcessInfo.processInfo.environment["CORAL_DEBUG_CACHE_LOG"] else { return }
        FileManager.default.createFile(atPath: path, contents: nil)
        guard let file = FileHandle(forWritingAtPath: path) else { return }
        Timer.scheduledTimer(withTimeInterval: 1, repeats: true) { _ in
            MainActor.assumeIsolated {   // A main run loop timer runs on the main thread.
                let line = "\(Date().timeIntervalSince1970) \(CacheStats.footprintMB()) \(CacheStats.glows.load(ordering: .relaxed)) \(CacheStats.coverColors)\n"
                file.write(Data(line.utf8))
            }
        }
    }

    /// With CORAL_DEBUG_SEARCH_LOG set to a file, appends "<unix time> <colour searches so far>"
    /// (`CoverColors.searchCount`) twice a second. The timer runs on the main thread, where the count lives.
    private static func logSearchesIfAsked() {
        guard let path = ProcessInfo.processInfo.environment["CORAL_DEBUG_SEARCH_LOG"] else { return }
        FileManager.default.createFile(atPath: path, contents: nil)
        guard let file = FileHandle(forWritingAtPath: path) else { return }
        Timer.scheduledTimer(withTimeInterval: 0.5, repeats: true) { _ in
            MainActor.assumeIsolated {   // A main run loop timer runs on the main thread.
                file.write(Data("\(Date().timeIntervalSince1970) \(CoverColors.searchCount)\n".utf8))
            }
        }
    }

    /// With CORAL_DEBUG_LAUNCH_LOG set to a file, `mark` appends "<what> <seconds since the process started> <main-thread
    /// CPU ms>" (launch runs: "first-frame" and "library", the first frame with the tabs).
    @MainActor private static var launchLog: FileHandle?
    @MainActor private static var mainThread: thread_act_t = 0
    @MainActor private static var marked: Set<String> = []

    /// As early as possible.
    @MainActor static func startLaunchLogIfAsked() {
        guard launchLog == nil, let path = ProcessInfo.processInfo.environment["CORAL_DEBUG_LAUNCH_LOG"] else { return }
        mainThread = mach_thread_self()
        FileManager.default.createFile(atPath: path, contents: nil)
        launchLog = FileHandle(forWritingAtPath: path)
    }

    /// Writes `what` once, on the main thread's next turn (after the frame drawn in this one is committed).
    @MainActor static func mark(_ what: String) {
        guard let file = launchLog, marked.insert(what).inserted else { return }
        DispatchQueue.main.async {
            let line = String(format: "%@ %.3f %.1f\n", what, Date().timeIntervalSince1970 - processStart(), cpuMilliseconds(mainThread))
            file.write(Data(line.utf8))
        }
    }

    /// When this process started (seconds since 1970).
    static func processStart() -> Double {
        var info = kinfo_proc()
        var size = MemoryLayout<kinfo_proc>.size
        var mib: [Int32] = [CTL_KERN, KERN_PROC, KERN_PROC_PID, getpid()]
        guard sysctl(&mib, 4, &info, &size, nil, 0) == 0 else { return 0 }
        let t = info.kp_proc.p_un.__p_starttime
        return Double(t.tv_sec) + Double(t.tv_usec) / 1_000_000
    }

    /// The thread's user and system time so far.
    static func cpuMilliseconds(_ thread: thread_act_t) -> Double {
        var info = thread_basic_info()
        var count = mach_msg_type_number_t(MemoryLayout<thread_basic_info>.size / MemoryLayout<integer_t>.size)
        let ok = withUnsafeMutablePointer(to: &info) {
            $0.withMemoryRebound(to: integer_t.self, capacity: Int(count)) { thread_info(thread, thread_flavor_t(THREAD_BASIC_INFO), $0, &count) }
        }
        guard ok == KERN_SUCCESS else { return -1 }
        let user = Double(info.user_time.seconds) * 1000 + Double(info.user_time.microseconds) / 1000
        let system = Double(info.system_time.seconds) * 1000 + Double(info.system_time.microseconds) / 1000
        return user + system
    }
}
#endif

#if DEBUG
import SwiftUI

/// `-perf-navigate`: shows each tab, then opens the first artist with a cover on the Artists tab and goes back,
/// CORAL_DEBUG_PERF_ROUNDS times (20), 1.5 s apart. It writes "<unix time> push|pop|end" to CORAL_DEBUG_PERF_MARKS
/// and quits. The same pushes as a tap, without the UI test's own work in the app (accessibility snapshots), for
/// MainThreadMeter's numbers. With -autoplay-album, going back to the hub relights it with the playing cover.
enum PerfNavigation {
    @MainActor static func runIfAsked(app: AppModel) async {
        let env = ProcessInfo.processInfo.environment
        guard CommandLine.arguments.contains("-perf-navigate"), let path = env["CORAL_DEBUG_PERF_MARKS"] else { return }
        FileManager.default.createFile(atPath: path, contents: nil)
        guard let marks = FileHandle(forWritingAtPath: path) else { return }
        func mark(_ what: String) { marks.write(Data("\(Date().timeIntervalSince1970) \(what)\n".utf8)) }
        while app.catalog.artists.isEmpty { try? await Task.sleep(for: .milliseconds(200)) }
        // Every tab once, as after a while of use: each tab's hub is built.
        for tab in [Section.home, .albums, .playlists, .artists] {
            app.nav.tab = tab
            try? await Task.sleep(for: .seconds(1.5))
        }
        // An artist with a cover, so the page lights the screen.
        guard let artist = app.catalog.artists.first(where: { $0.albums.contains { $0.artworks != nil } }) else { return }
        for _ in 0..<(Int(env["CORAL_DEBUG_PERF_ROUNDS"] ?? "") ?? 20) {
            mark("push")
            app.nav.path.append(.artist(artist.id, artist.name))
            try? await Task.sleep(for: .seconds(1.5))
            mark("pop")
            app.nav.path.removeLast()
            try? await Task.sleep(for: .seconds(1.5))
        }
        mark("end")
        // The run is over: quit, so `simctl launch --console` returns.
        exit(0)
    }
}
#endif
