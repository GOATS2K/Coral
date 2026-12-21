import XCTest
@testable import Coral

/// Task 374: a RemoteControl that mirrors "Studio Mac", with a fake silence, for the lock screen tests.
@MainActor
enum RemoteFixture {
    static let studio = PlaybackDevice(id: "studio", name: "Studio Mac", kind: .Desktop, isOnline: true, isActive: true,
                                       canPlay: true, supportsVolume: false, lastActiveAt: nil)

    static func track(_ n: Int, artist: String = "GZA") -> Track {
        Track(id: "t\(n)", title: "Track \(n)", durationInSeconds: 240, trackNumber: Int32(n), discNumber: 1,
              sortIndex: Int32(n - 1), album: .init(id: "a1", name: "Liquid Swords"),
              artists: [.init(id: artist, name: artist, favorited: false, role: .main)], genres: [], favorited: false,
              format: .init(sampleRate: 44100, bitrate: 1000))
    }

    static let itemIds = (1...3).map { _ in UUID().uuidString.lowercased() }

    static var queue: HubQueue {
        HubQueue(queueRevision: 1, items: (0..<3).map {
            HubItem(itemId: itemIds[$0], trackId: "t\($0 + 1)", auto: false, playlistId: nil, track: track($0 + 1))
        })
    }

    /// The hub's state: `active` plays (or not) item `current` at `positionMs`, last changed `age` s before the
    /// server's clock reads `serverTime`.
    static func state(revision: Int64, active: String? = "studio", current: Int? = 0, playing: Bool = true,
                      positionMs: Int = 61_000, age: TimeInterval = 0, serverTime: Date = Date(),
                      interlude: HubItem? = nil) -> HubState {
        HubState(revision: revision, activeDeviceId: active, queueRevision: 1, currentItemId: current.map { itemIds[$0] },
                 interlude: interlude, isPlaying: playing, positionMs: positionMs,
                 updatedAt: serverTime.addingTimeInterval(-age), serverTime: serverTime, shuffle: false,
                 unshuffledOrder: nil, repeat: .Off, autoplay: false, volume: nil, context: nil)
    }

    struct Parts {
        let remote: RemoteControl
        let player: Player
        let output: FakeSilentOutput
        let sent: SentCommands
    }

    final class SentCommands { var all: [HubCommand] = [] }

    /// Another device plays track 1 of the queue at 61 s.
    static func make(playing: Bool = true, otherAudio: Bool = false, startWorks: Bool = true) -> Parts {
        let output = FakeSilentOutput()
        output.otherAudio = otherAudio
        output.startWorks = startWorks
        let player = Player(silentOutput: output)
        let remote = RemoteControl(player: player)
        let sent = SentCommands()
        remote.commandSent = { sent.all.append($0) }
        remote.devicesChanged([studio])
        remote.queueChanged(queue)
        remote.stateChanged(state(revision: 1, playing: playing))
        return Parts(remote: remote, player: player, output: output, sent: sent)
    }
}

/// The silence without sound: records starts and stops.
@MainActor
final class FakeSilentOutput: SilentOutput {
    var otherAudio = false
    /// False: iOS refuses the session (a start from the background).
    var startWorks = true
    private(set) var calls: [String] = []
    var otherAudioPlaying: Bool { otherAudio }
    func start() async -> Bool { calls.append(startWorks ? "start" : "start failed"); return startWorks }
    func stop() async { calls.append("stop") }
}
