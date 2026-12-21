#if DEBUG
import Darwin
import Foundation
import Synchronization

/// What the image and colour caches hold, for the memory run (task 386, NavigationPerfUITests). With
/// CORAL_DEBUG_CACHE_LOG set to a file, MainThreadMeter appends "<unix time> <footprint MB> <glows> <cover colours>"
/// once a second. CORAL_DEBUG_GLOW_LIMIT and CORAL_DEBUG_COLOR_LIMIT set lower limits, so a small library reaches them.
enum CacheStats {
    /// Glows in GlowStore's cache: added minus evicted. GlowStore is an actor, so the count is atomic.
    static let glows = Atomic<Int>(0)
    /// Covers in Lighting's colour cache.
    @MainActor static var coverColors = 0

    static func limit(_ name: String) -> Int? { ProcessInfo.processInfo.environment[name].flatMap(Int.init) }

    /// The app's memory as Xcode's gauge shows it (phys_footprint), in MB.
    static func footprintMB() -> Double {
        var info = task_vm_info_data_t()
        var count = mach_msg_type_number_t(MemoryLayout<task_vm_info_data_t>.size / MemoryLayout<integer_t>.size)
        let ok = withUnsafeMutablePointer(to: &info) {
            $0.withMemoryRebound(to: integer_t.self, capacity: Int(count)) { task_info(mach_task_self_, task_flavor_t(TASK_VM_INFO), $0, &count) }
        }
        return ok == KERN_SUCCESS ? Double(info.phys_footprint) / 1_048_576 : -1
    }
}

/// Counts the glows NSCache drops.
final class GlowEvictions: NSObject, NSCacheDelegate {
    func cache(_ cache: NSCache<AnyObject, AnyObject>, willEvictObject obj: Any) {
        CacheStats.glows.subtract(1, ordering: .relaxed)
    }
}
#endif
