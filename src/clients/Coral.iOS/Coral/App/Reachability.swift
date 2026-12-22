import Foundation
import Network
import Observation

/// Whether the server can be reached, and whether the phone is on mobile data. Part of `AppModel`.
@MainActor @Observable
final class Reachability {
    /// The server can't be reached: no network, or the server (often over Tailscale) dropped while Wi-Fi stays up.
    private(set) var offline = false {
        didSet {
            guard offline != oldValue else { return }
            if !offline {
                backOnline = true; Task { try? await Task.sleep(for: .seconds(3)); backOnline = false }
                // Lists refill in place when the server is back.
                Task { await backAgain() }
            }
        }
    }
    /// "Back online" for a few seconds after the server comes back.
    private(set) var backOnline = false
    @ObservationIgnored private var probing: Task<Void, Never>?
    @ObservationIgnored private var failures = FailureCount()
    /// The phone has no network path (NWPath not satisfied).
    @ObservationIgnored private var noNetwork = false
    /// Told when the network path comes and goes, so the playback hub drops or reconnects at once.
    @ObservationIgnored weak var remote: RemoteControl?
    /// The signed-in session's API (AppModel's), nil when signed out.
    @ObservationIgnored var api: @MainActor () -> CoralAPI? = { nil }
    /// The server is back: AppModel reloads the playlists and the library.
    @ObservationIgnored var backAgain: @MainActor () async -> Void = {}
    /// On mobile data or not: AppModel's downloads go on or wait.
    @ObservationIgnored var mobileChanged: @MainActor () -> Void = {}
    @ObservationIgnored private let network = NWPathMonitor()

    /// Signed out: no more probes, and not offline.
    func stopWatching() { probing?.cancel(); offline = false }

    /// Asks the server every 30 seconds while online, every 8 while not, and whenever the network changes.
    func watchServer() {
        probing?.cancel()
        probing = Task { [weak self] in
            while !Task.isCancelled {
                guard let self else { return }
                await self.checkServer()
                // A first failure is checked again soon rather than shown.
                try? await Task.sleep(for: .seconds(self.failures.count == 1 ? 2 : self.offline ? 8 : 30))
            }
        }
    }

    /// Any answer from the server counts as reachable.
    func checkServer() async {
        #if DEBUG
        if CommandLine.arguments.contains("-uitest-offline") { offline = true; return }
        #endif
        guard let api = api() else { return }
        // No network path at all (Airplane Mode without Wi-Fi): nothing remote can answer, whatever the hub last said.
        if noNetwork {
            if !offline { PlayLog.add("offline: no network path") }
            offline = true
            return
        }
        // Real traffic wins: while the playback hub is connected the server is reachable, whatever a side request says.
        if hubConnected { return reachable() }
        // The API's own client on an /api path, for at most 4 s (CoralAPI.probeTimeout): a HEAD to the server root on
        // its own session failed on the user's setup while the API and the hub worked.
        let started = Date()
        if let error = await api.probe() {
            let elapsed = String(format: "%.1f", Date().timeIntervalSince(started))
            guard let why = Self.networkFailure(error) else {
                Log.network.error("server probe failed after \(elapsed, privacy: .public) s: \(error.localizedDescription, privacy: .public)")
                return
            }
            Log.network.error("server probe failed after \(elapsed, privacy: .public) s: \(String(describing: why), privacy: .public)")
            failed(why)
        } else {
            reachable()
        }
    }

    /// The probe's failure as a short reason when it was the network's (no answer, or none in time); nil for
    /// anything else, e.g. a cancelled probe (the app went to the background), which says nothing.
    nonisolated static func networkFailure(_ error: any Error) -> String? {
        if (error as? APIError) == .timedOut { return "timed out" }
        guard let code = (error as? URLError)?.code else { return nil }
        let network: Set<URLError.Code> = [.notConnectedToInternet, .cannotConnectToHost, .cannotFindHost, .timedOut,
                                            .networkConnectionLost, .dnsLookupFailed, .internationalRoamingOff, .dataNotAllowed]
        return network.contains(code) ? "URLError \(code.rawValue)" : nil
    }

    /// A probe or a request failed on the network. Two in a row (the next probe comes 2 s after the first):
    /// one dropped request isn't offline.
    private func failed(_ why: String) {
        if failures.fail() {
            if !offline { PlayLog.add("offline: two failures in a row, last \(why)") }
            offline = true
        }
    }

    /// A page's request failed on the network (no answer, or none in time; CoralAPI's onUnreachable). Counts like a
    /// failed probe, so the app goes offline when every request fails, without waiting for the next 30 s probe; the
    /// first one is checked again at once.
    func requestFailed() {
        guard api() != nil else { return }
        countRequestFailure()
    }

    /// `requestFailed` once signed in (internal for CoralTests).
    func countRequestFailure() {
        guard !offline else { return }
        let first = failures.count == 0
        failed("request failed")
        if first { Task { await checkServer() } }
    }

    /// Bumped when the phone gets a network path back: pages whose load failed try again.
    private(set) var networkReturned = 0

    /// On mobile data or in Low Data Mode.
    /// Both ways: on Wi-Fi the downloads go on; on mobile data their rows say "Waiting for Wi-Fi" (or go on).
    private(set) var onMobile = false { didSet { if onMobile != oldValue { mobileChanged() } } }

    /// NWPathMonitor's news: the phone has a network path (`up`), on mobile data or Low Data Mode (`mobile`).
    func networkPath(up: Bool, mobile: Bool) async {
        if onMobile != mobile { onMobile = mobile }
        if up == noNetwork {
            noNetwork = !up
            Log.network.info("network path \(up ? "back" : "lost", privacy: .public)")
            remote?.networkChanged(available: up)
            if up { networkReturned += 1 }
        }
        await checkServer()
    }

    /// The playback hub's WebSocket is up (set by RemoteControl). While it is, the app isn't offline.
    var hubConnected = false {
        // Dropped: check now rather than at the next 30 s probe.
        didSet { if hubConnected { reachable() } else if oldValue { Task { await checkServer() } } }
    }

    /// Any successful request (or the playback hub connecting) shows the server is there.
    func reachable() {
        guard !noNetwork else { return }
        #if DEBUG
        // Forced offline for UI tests stays offline, whatever answers.
        if CommandLine.arguments.contains("-uitest-offline") { return }
        #endif
        failures.reset()
        if offline { offline = false }
    }

    /// Starts NWPathMonitor (AppModel's init, once the parts are wired).
    func startMonitor() {
        // @Sendable: the monitor calls this on its own queue.
        network.pathUpdateHandler = { @Sendable [weak self] path in
            let mobile = path.isExpensive || path.isConstrained, up = path.status == .satisfied
            Task { @MainActor in await self?.networkPath(up: up, mobile: mobile) }
        }
        network.start(queue: .global(qos: .utility))
    }
}

/// Network failures in a row (probes and page loads). Two make the app offline: one dropped request isn't.
struct FailureCount {
    private(set) var count = 0
    /// Counts one; true when that makes two or more in a row.
    mutating func fail() -> Bool { count += 1; return count >= 2 }
    mutating func reset() { count = 0 }
}
