import XCTest
@testable import Coral

/// Task 529: no message from the server or another device ends the app. Every message and every command is sent as the
/// hub's text, while this iPhone plays and while another device does, with fields missing, ids twice, unknown tracks
/// and numbers out of range. After one that can't be read the player is as before and the state is asked for once.
@MainActor
final class HubMessageTests: XCTestCase {
    /// A hub that counts what it is asked and answers Register.
    private final class Hub: PlaybackHub {
        var calls: [(target: String, args: [any Encodable])] = []
        var snapshot = "null"
        override var fresh: Bool { true }
        override func invoke(_ target: String, _ args: any Encodable...) async throws -> Data {
            calls.append((target, args))
            return Data((target == "Register" ? snapshot : "null").utf8)
        }
        var registers: Int { calls.filter { $0.target == "Register" }.count }
        var problems: [HubProblem] { calls.compactMap { $0.args.first as? HubProblem } }
    }

    private enum Role: CaseIterable { case here, elsewhere }

    @MainActor
    private struct Parts {
        let hub: Hub, remote: RemoteControl, player: Player

        /// Sends a message as the server does. `args` is the JSON of its arguments.
        func send(_ target: String, _ args: String) {
            hub.receiveForTesting(#"{"type":1,"target":"\#(target)","arguments":[\#(args)]}"#)
        }
        func send(_ message: HubMessage, _ fields: [String: String]) { send(message.rawValue, HubMessageTests.json(fields)) }
        func command(_ kind: HubCommandKind, _ fields: [String: String] = [:]) {
            send(.ExecuteCommand, fields.merging(["kind": #""\#(kind.rawValue)""#]) { a, _ in a })
        }
        var titles: [String] { player.queue.map(\.track.title) }
    }

    // MARK: The messages, as JSON

    private static let ids = (1...4).map { "00000000-0000-0000-0000-00000000000\($0)" }
    private static let huge = [String(Int.min), "-1", "0", String(Int32.max), String(Int.max)]

    nonisolated private static func json(_ fields: [String: String]) -> String {
        "{" + fields.map { #""\#($0.key)":\#($0.value)"# }.joined(separator: ",") + "}"
    }
    private static func list(_ l: [String]) -> String { "[" + l.joined(separator: ",") + "]" }
    private static func strings(_ l: [String]) -> String { list(l.map { #""\#($0)""# }) }
    private static func track(_ n: Int) -> String {
        String(decoding: try! JSONEncoder().encode(RemoteFixture.track(n)), as: UTF8.self)
    }

    /// An entry of a queue. `known` false: the server doesn't have the track.
    private static func entry(_ id: String, _ n: Int, known: Bool = true) -> String {
        json(["itemId": #""\#(id)""#, "trackId": #""t\#(n)""#, "auto": "false", "track": known ? track(n) : "null"])
    }
    private static let entries = (1...4).map { entry(ids[$0 - 1], $0) }
    private static func queue(_ items: [String] = entries, revision: Int = 1) -> [String: String] {
        ["queueRevision": "\(revision)", "items": list(items)]
    }
    private static func state(revision: Int = 1, active: String? = "studio", current: String? = ids[0],
                              _ more: [String: String] = [:]) -> [String: String] {
        ["revision": "\(revision)", "activeDeviceId": active.map { #""\#($0)""# } ?? "null", "queueRevision": "1",
         "currentItemId": current.map { #""\#($0)""# } ?? "null", "isPlaying": "false", "positionMs": "5000",
         "updatedAt": #""2026-12-25T10:00:00Z""#, "serverTime": #""2026-12-25T10:00:00Z""#, "shuffle": "false",
         "repeat": #""Off""#, "autoplay": "false"].merging(more) { _, b in b }
    }
    private static func takeOver(_ state: [String: String] = state(), _ items: [String] = entries) -> [String: String] {
        ["state": json(state), "queue": json(queue(items)), "play": "false", "transferId": #""x""#]
    }
    private static let studio: [String: String] = [
        "id": #""studio""#, "name": #""Studio Mac""#, "kind": #""Desktop""#, "isOnline": "true", "isActive": "true",
        "canPlay": "true", "supportsVolume": "true",
    ]
    private static func tracks(_ sent: [Int], known: [Int]) -> [String: String] {
        ["trackIds": strings(sent.map { "t\($0)" }), "tracks": list(known.map(track))]
    }

    /// A good message of each name, and the fields it can't be without. (A new message doesn't build until it is here.)
    private static func example(_ message: HubMessage) -> (fields: [String: String], needs: Set<String>)? {
        switch message {
        case .StateChanged:
            (state(revision: 9), ["revision", "queueRevision", "isPlaying", "positionMs", "updatedAt", "serverTime", "shuffle", "repeat", "autoplay"])
        case .QueueChanged: (queue(revision: 9), ["queueRevision", "items"])
        case .TakeOver: (takeOver(), ["state", "queue", "play"])
        case .TransferFailed: (["deviceId": #""studio""#, "reason": #""Timeout""#], ["deviceId", "reason"])
        case .Problem: (["deviceId": #""studio""#, "reason": #""NotFound""#], ["deviceId", "reason"])
        case .ExecuteCommand: (["kind": #""Pause""#], ["kind"])
        case .DevicesChanged, .Stop: nil  // a list; no argument
        }
    }

    /// A good command of each kind, with only the fields it needs.
    private static func example(_ kind: HubCommandKind) -> [String: String] {
        switch kind {
        case .Play, .Pause, .Next, .Previous: [:]
        case .Seek: ["positionMs": "7000"]
        case .JumpTo, .Move: ["itemId": #""\#(ids[2])""#]
        case .Remove: ["itemIds": strings([ids[2]])]
        case .PlayTracks, .PlayNext, .AddToQueue, .PlayInterlude: ["trackIds": strings(["t1"])]
        case .SetShuffle, .SetAutoplay: ["on": "true"]
        case .SetRepeat: ["repeat": #""All""#]
        case .SetVolume: ["volume": "0.5"]
        }
    }

    // MARK: Helpers

    private var mpvBefore = 0

    override func setUp() async throws { mpvBefore = MPVLeaks.alive }
    override func tearDown() async throws {
        // Commands can change the stored setting.
        UserDefaults.standard.removeObject(forKey: "autoplay")
        await MPVLeaks.assertBack(to: mpvBefore)
    }

    /// The four tracks, with the first one current, on this iPhone or on Studio Mac.
    private func make(_ role: Role) async -> Parts {
        let player = Player(silentOutput: FakeSilentOutput())
        try? await Task.sleep(for: .milliseconds(200))  // mpv's first events
        let remote = RemoteControl(player: player)
        let hub = Hub { nil }
        remote.connectedForTesting(hub)
        let parts = Parts(hub: hub, remote: remote, player: player)
        parts.send("DevicesChanged", Self.list([Self.json(Self.studio)]))
        switch role {
        case .here: parts.send(.TakeOver, Self.takeOver(Self.state(active: nil)))
        case .elsewhere:
            parts.send(.QueueChanged, Self.queue())
            parts.send(.StateChanged, Self.state())
        }
        hub.snapshot = Self.json(["devices": Self.list([Self.json(Self.studio)]), "queue": Self.json(Self.queue()),
                                  "state": Self.json(Self.state(active: role == .here ? nil : "studio"))])
        XCTAssertEqual(player.isRemote, role == .elsewhere)
        XCTAssertEqual(player.queue.count, 4)
        XCTAssertEqual(player.index, 0)
        return parts
    }

    private struct Shown: Equatable {
        let ids: [UUID], index: Int?, position: Double, paused: Bool, shuffle: Bool, unshuffled: [UUID]
        let repeatMode: Player.RepeatMode, autoplay: Bool, remote: Bool, device: String?
    }
    private func shown(_ p: Parts) -> Shown {
        let q = p.player
        return Shown(ids: q.queue.map(\.id), index: q.index, position: q.position, paused: q.paused, shuffle: q.shuffle,
                     unshuffled: q.unshuffled, repeatMode: q.repeatMode, autoplay: q.autoplay, remote: q.isRemote,
                     device: p.remote.playingOn?.id)
    }

    private func eventually(_ what: String, line: UInt = #line, _ condition: () -> Bool) async {
        let end = Date().addingTimeInterval(3)
        while !condition(), Date() < end { try? await Task.sleep(for: .milliseconds(5)) }
        XCTAssertTrue(condition(), what, line: line)
    }

    /// Lets the tasks the messages started run.
    private func settle() async { try? await Task.sleep(for: .milliseconds(150)) }

    private func assertOwnIds(_ p: Parts, _ what: String, line: UInt = #line) {
        XCTAssertEqual(Set(p.player.queue.map(\.id)).count, p.player.queue.count, "\(what): an id twice", line: line)
        if let i = p.player.index { XCTAssertTrue(p.player.queue.indices.contains(i), what, line: line) }
        // What the views, the lock screen and the report read.
        _ = (p.player.isLastTrack, p.player.upNextStart, p.player.neighbours, p.remote.stateReport(playing: true))
    }

    // MARK: Messages that can't be read

    func testABadMessageChangesNothingAndAsksOnce() async {
        for role in Role.allCases {
            for message in HubMessage.allCases where message != .Stop {
                let p = await make(role), before = shown(p), name = "\(message.rawValue), \(role)"
                func bad(_ args: String) {
                    p.send(message.rawValue, args)
                    XCTAssertEqual(shown(p), before, "\(name): \(args.prefix(200))")
                }
                bad("")
                for value in ["null", "5", #""x""#, "{}"] { bad(value) }
                if let (fields, needs) = Self.example(message) {
                    for f in needs.sorted() {
                        bad(Self.json(fields.filter { $0.key != f }))
                        bad(Self.json(fields.merging([f: "null"]) { _, b in b }))
                        bad(Self.json(fields.merging([f: #"{"no":1}"#]) { _, b in b }))
                    }
                } else {
                    for f in Self.studio.keys { bad(Self.list([Self.json(Self.studio.filter { $0.key != f })])) }
                    bad(Self.list(["null"]))
                }
                if message == .QueueChanged { bad(Self.json(Self.queue([Self.entries[0], "null"], revision: 9))) }
                await eventually("\(name): not asked again") { p.hub.registers > 0 }
                await settle()
                XCTAssertEqual(p.hub.registers, 1, "\(name): asked more than once")
                XCTAssertEqual(shown(p), before, "\(name): the answer changed something")

                // One that can be read, then a bad one: asked again.
                if let (fields, _) = Self.example(message) { p.send(message, fields) } else { p.send("DevicesChanged", "[]") }
                p.send(message.rawValue, "null")
                await eventually("\(name): not asked after a good one") { p.hub.registers == 2 }
            }
        }
    }

    func testABadCommandChangesNothingAndAsksOnce() async {
        for role in Role.allCases {
            let p = await make(role), before = shown(p)
            for kind in HubCommandKind.allCases {
                for f in Self.example(kind).keys {
                    for value in [nil, "null", #"{"no":1}"#] {
                        p.command(kind, value.map { [f: $0] } ?? [:])
                        XCTAssertEqual(shown(p), before, "\(kind.rawValue) with \(f) \(value ?? "missing"), \(role)")
                    }
                }
            }
            p.send(.ExecuteCommand, ["kind": #""Dance""#])
            XCTAssertEqual(shown(p), before)
            await eventually("not asked again, \(role)") { p.hub.registers > 0 }
            await settle()
            XCTAssertEqual(p.hub.registers, 1)
        }
    }

    func testTextThatIsNoMessage() async {
        let p = await make(.elsewhere), before = shown(p)
        for text in ["", "no", "[]", "{}", #"{"type":"1"}"#, #"{"type":1}"#, #"{"type":1,"target":5}"#,
                     #"{"type":1,"target":"StateChanged","arguments":[{"volume":1e999}]}"#, #"{"type":3}"#, #"{"type":99}"#] {
            p.hub.receiveForTesting(text)
        }
        p.send("Dance", "{}")
        XCTAssertEqual(shown(p), before)
        await settle()
        XCTAssertEqual(p.hub.registers, 2, "once for the text, once for the unknown message")
    }

    /// The answer to asking again can't be read either: no loop.
    func testABadAnswerIsNotAskedForAgain() async {
        let p = await make(.elsewhere), before = shown(p)
        p.hub.snapshot = "{}"
        for _ in 0..<5 { p.send("StateChanged", "{}") }
        await settle()
        XCTAssertEqual(p.hub.registers, 1)
        XCTAssertEqual(shown(p), before)
    }

    /// The answer brings what the bad message had, and never goes back to an older state.
    func testTheAnswerIsShown() async {
        let p = await make(.elsewhere)
        p.hub.snapshot = Self.json(["devices": Self.list([Self.json(Self.studio)]), "queue": Self.json(Self.queue()),
                                    "state": Self.json(Self.state(revision: 5, current: Self.ids[2]))])
        p.send("StateChanged", "{}")
        await eventually("the answer isn't shown") { p.player.index == 2 }
        p.send(.StateChanged, Self.state(revision: 8, current: Self.ids[3]))
        p.send("StateChanged", "{}")
        await eventually("not asked again") { p.hub.registers == 2 }
        await settle()
        XCTAssertEqual(p.player.index, 3, "an older answer replaced a newer state")
    }

    /// A restarted server's numbers start again: its queue is shown though the old one had a higher number.
    func testARestartedServersQueueIsShown() async {
        let p = await make(.elsewhere)
        p.send(.QueueChanged, Self.queue(revision: 7))
        p.hub.onDisconnected?()
        p.hub.snapshot = Self.json(["devices": Self.list([Self.json(Self.studio)]),
                                    "queue": Self.json(Self.queue([Self.entry(Self.ids[3], 4)])),
                                    "state": Self.json(Self.state(current: Self.ids[3]))])
        p.hub.onConnected?()
        await eventually("the old queue stayed") { p.player.queue.count == 1 && p.player.index == 0 }
    }

    // MARK: Good messages with odd content

    func testOddQueuesAndStates() async {
        let twice = [Self.entries[0], Self.entries[1], Self.entry(Self.ids[1], 3), Self.entry(Self.ids[1], 4)]
        let queues: [(String, [String], Int)] = [
            ("a track twice", [Self.entries[0], Self.entry(Self.ids[1], 1), Self.entries[2]], 3),
            ("an entry id twice", twice, 4),
            ("a track the server doesn't have", [Self.entry(Self.ids[0], 1, known: false)] + Self.entries[1...], 3),
            ("no track the server has", (1...4).map { Self.entry(Self.ids[$0 - 1], $0, known: false) }, 0),
            ("an entry id that is no id", [Self.entry("x", 1), Self.entries[1]], 1),
            ("an empty queue", [], 0),
        ]
        let order = #"["\#(Self.ids[0])","\#(Self.ids[1])","\#(Self.ids[1])","\#(Self.ids[1])","\#(Self.ids[1])","x"]"#
        let far = #""9999-12-31T23:59:59Z""#, old = #""0001-01-01T00:00:00Z""#
        let states: [(String, [String: String])] = [
            ("as usual", Self.state(revision: 9)),
            ("no current entry", Self.state(revision: 9, current: nil)),
            ("an unknown current entry", Self.state(revision: 9, current: UUID().hub)),
            ("an order with an id twice", Self.state(revision: 9, ["shuffle": "true", "unshuffledOrder": order])),
            ("an entry outside the queue with an id of the queue", Self.state(revision: 9, ["interlude": Self.entries[1]])),
            ("dates far away", Self.state(revision: 9, ["isPlaying": "true", "updatedAt": old, "serverTime": far])),
            ("dates the other way", Self.state(revision: 9, ["updatedAt": far, "serverTime": old])),
        ] + Self.huge.map { ("position and volume \($0)", Self.state(revision: 9, ["positionMs": $0, "volume": $0])) }
        for role in Role.allCases {
            let p = await make(role)
            for (what, items, count) in queues {
                for (n, (state, fields)) in states.enumerated() {
                    let name = "\(what), \(state), \(role)", extra = fields["interlude"] == nil ? 0 : 1
                    switch role {
                    case .here: p.send(.TakeOver, Self.takeOver(fields, items))
                    case .elsewhere:
                        p.send(.QueueChanged, Self.queue(items, revision: 9))
                        p.send(.StateChanged, fields.merging(["revision": "\(p.remote.revision + 1 + Int64(n))"]) { _, b in b })
                        if let v = p.remote.shownVolume { XCTAssertTrue((0...1).contains(v), name) }
                    }
                    XCTAssertEqual(p.player.queue.filter { !$0.auto }.count, count + extra, name)
                    XCTAssertGreaterThanOrEqual(p.player.position, 0, name)
                    assertOwnIds(p, name)
                    // Every command on it.
                    guard role == .here else { continue }
                    for kind in HubCommandKind.allCases where kind != .Play {
                        p.command(kind, Self.example(kind).merging(["tracks": Self.list([Self.track(1)])]) { a, _ in a })
                        assertOwnIds(p, "\(kind.rawValue) on \(name)")
                    }
                    p.command(.SetShuffle, ["on": "false"])
                    p.command(.SetRepeat, ["repeat": #""Off""#])
                }
            }
            await settle()
            XCTAssertEqual(p.hub.registers, 0, "\(role): a good message was called bad")
        }
    }

    func testOddCommands() async {
        let p = await make(.here), before = shown(p)
        let gone = #""\#(UUID().hub)""#
        // Nothing to do.
        for kind in [HubCommandKind.PlayTracks, .PlayNext, .AddToQueue, .PlayInterlude] {
            p.command(kind, Self.tracks([], known: []))
            p.command(kind, Self.tracks([7, 8], known: []))
        }
        for id in [gone, #""x""#] {
            p.command(.JumpTo, ["itemId": id])
            p.command(.Move, ["itemId": id])
            p.command(.Move, ["itemId": #""\#(Self.ids[2])""#, "afterItemId": gone])
            p.command(.Remove, ["itemIds": "[\(id)]"])
        }
        p.command(.Remove, ["itemIds": "[]"])
        p.command(.SetVolume, ["volume": "99"])
        XCTAssertEqual(shown(p), before)
        await settle()
        XCTAssertEqual(p.hub.problems.map(\.reason), Array(repeating: .NotFound, count: 4), "one for each command with no track")
        for ms in Self.huge {
            p.command(.Seek, ["positionMs": ms])
            XCTAssertGreaterThanOrEqual(p.player.position, 0)
            assertOwnIds(p, "Seek \(ms)")
        }
        for i in Self.huge + ["2"] {
            p.command(.PlayTracks, Self.tracks([1, 2], known: [1, 2]).merging(["startIndex": i]) { a, _ in a })
            XCTAssertEqual(p.player.index, 0, "start \(i)")
        }
        XCTAssertEqual(p.hub.registers, 0)
    }

    func testPositions() {
        XCTAssertEqual([-1, .nan, 0, 1.5, 1e300, .infinity].map(HubPosition.ms), [0, 0, 0, 1500, Int(Int32.max), Int(Int32.max)])
        XCTAssertEqual([-5, 1500].map(HubPosition.seconds), [0, 1.5])
    }

    // MARK: The right copy

    func testPlayTracksStartsAtTheChosenCopy() async {
        let p = await make(.here)
        func start(_ i: Int, _ sent: [Int], known: [Int]) -> Int? {
            p.command(.PlayTracks, Self.tracks(sent, known: known).merging(["startIndex": "\(i)"]) { a, _ in a })
            return p.player.index
        }
        XCTAssertEqual(start(2, [1, 2, 1, 3], known: [1, 2, 1, 3]), 2)
        XCTAssertEqual(p.titles, ["Track 1", "Track 2", "Track 1", "Track 3"])
        XCTAssertEqual(start(3, [1, 9, 2, 1], known: [1, 2, 1]), 2, "a track before it is missing")
        XCTAssertEqual(start(1, [1, 9, 2], known: [1, 2]), 0, "the chosen one is missing")
        p.command(.Next)
        XCTAssertEqual(p.player.current?.track.title, "Track 2")
    }

    func testAnEntryIdTwiceWorksLikeAnyOther() async {
        let p = await make(.here)
        // Tracks 2 and 4 have one id.
        let items = [Self.entries[0], Self.entries[1], Self.entries[2], Self.entry(Self.ids[1], 4)]
        p.send(.TakeOver, Self.takeOver(Self.state(), items))
        let copy = p.player.queue[3].id.hub
        for title in ["Track 2", "Track 3", "Track 4"] {
            p.command(.Next)
            XCTAssertEqual(p.player.current?.track.title, title)
        }
        XCTAssertEqual(p.remote.stateReport(playing: true).currentItemId, copy, "other devices see track 4")
        p.command(.Move, ["itemId": #""\#(copy)""#])
        XCTAssertEqual(p.titles, ["Track 4", "Track 1", "Track 2", "Track 3"])
        XCTAssertEqual(p.player.index, 0, "the playing track moved with its entry")
        p.command(.Remove, ["itemIds": Self.strings([Self.ids[1]])])
        XCTAssertEqual(p.titles, ["Track 4", "Track 1", "Track 3"])
    }

    /// The crash: shuffle off with an id twice in the order from before shuffle.
    func testShuffleOffWithAnEntryIdTwice() async {
        let p = await make(.here)
        // Queued as 1, 2, 3, 4 (3 has the id of 2), and shuffled to 4, 2, 3, 1.
        let items = [Self.entries[3], Self.entries[1], Self.entry(Self.ids[1], 3), Self.entries[0]]
        let order = Self.strings([Self.ids[0], Self.ids[1], Self.ids[1], Self.ids[3]])
        p.send(.TakeOver, Self.takeOver(Self.state(current: Self.ids[3], ["shuffle": "true", "unshuffledOrder": order]), items))
        p.command(.SetShuffle, ["on": "false"])
        XCTAssertEqual(p.titles, ["Track 1", "Track 2", "Track 3", "Track 4"])
        XCTAssertEqual(p.player.index, 3)
    }

    /// The same queue shown again keeps its ids, so the lists don't redraw.
    func testTheSameQueueKeepsItsIds() async {
        let p = await make(.elsewhere)
        let items = Self.entries + [Self.entry(Self.ids[1], 5), Self.entry(Self.ids[1], 6)]
        p.send(.QueueChanged, Self.queue(items, revision: 2))
        let first = p.player.queue.map(\.id)
        p.send(.QueueChanged, Self.queue(items, revision: 3))
        XCTAssertEqual(p.player.queue.map(\.id), first)
        XCTAssertEqual(first.prefix(4).map(\.hub), Self.ids, "the first of each keeps its id")
        XCTAssertEqual(Set(first).count, 6)
    }
}

/// Offline, a playlist starts at the chosen copy of a track that is in it twice.
@MainActor
final class OfflineStartTests: TracksTestCase {
    func testTheChosenCopyPlaysOffline() async {
        let t = (0...3).map(TracksServer.track)
        download([t[0], t[1], t[3]])
        await goOffline()
        player.play(tracks: [t[0], t[2], t[1], t[0], t[3]], at: 3, from: "Mix")
        XCTAssertEqual(player.queue.map(\.track.id), ["t0", "t1", "t0", "t3"])
        XCTAssertEqual(player.index, 2)
        // The first can't play: the queue starts at the first that can.
        player.play(tracks: [t[2], t[1], t[0]], at: 0, from: "Mix")
        XCTAssertEqual(player.current?.track.id, "t1")
    }
}
