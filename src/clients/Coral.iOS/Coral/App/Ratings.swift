import Foundation
import Observation

/// Thumbs up (Like) or down (Dislike) on a recommended track.
typealias Rating = Components.Schemas.TrackRatingValue
/// Where a rated track was recommended: More like this, autoplay, a radio or a playlist's More like this.
typealias RatingSource = Components.Schemas.TrackRatingSource

/// What a track was recommended from, and how it got played. A rating belongs to the track and the seed.
struct RateContext: Hashable {
    enum Seed: Hashable {
        /// More like this, autoplay and radio: the track the recommendation came from.
        case track(String)
        /// A playlist page's More like this.
        case playlist(String)
    }
    let seed: Seed
    let source: RatingSource

    static func track(_ id: String, _ source: RatingSource) -> Self { .init(seed: .track(id), source: source) }
    static func playlist(_ id: String) -> Self { .init(seed: .playlist(id), source: .playlistRecommendations) }

    /// The playing item's context: a More like this tap or an autoplay item carry their seed; a radio's tracks have
    /// the radio's first track. Nil for anything else, for the radio's first track and when the seed is the track.
    static func playing(_ item: QueueItem?, context: PlaybackContext?) -> Self? {
        guard let item else { return nil }
        if let s = item.seedTrackId {
            guard s != item.track.id else { return nil }
            return .track(s, item.picked || !item.auto ? .moreLikeThis : .autoplay)
        }
        if let context, context.kind == .radio, context.id != item.track.id { return .track(context.id, .radio) }
        return nil
    }
}

/// The server calls the ratings make. `RatingsServer.api` is the real one; tests give their own.
struct RatingsServer {
    struct Saved { let trackId: String; let rating: Rating }
    var list: (RateContext.Seed) async throws -> [Saved]
    var put: (_ trackId: String, Rating, RateContext) async throws -> Void
    var clear: (_ trackId: String, RateContext.Seed) async throws -> Void

    static func api(_ api: CoralAPI) -> Self {
        .init(
            list: { seed in
                let q: Operations.TrackRatings.Input.Query = switch seed {
                case .track(let id): .init(seedTrackId: id)
                case .playlist(let id): .init(playlistId: id)
                }
                return try await api.run { try await $0.trackRatings(query: q).ok.body.json }.map { Saved(trackId: $0.track.id, rating: $0.rating) }
            },
            put: { trackId, rating, ctx in
                var body = Components.Schemas.SetTrackRatingDto(rating: rating, source: ctx.source)
                switch ctx.seed {
                case .track(let id): body.seedTrackId = id
                case .playlist(let id): body.playlistId = id
                }
                _ = try await api.run { try await $0.rateTrack(path: .init(trackId: trackId), body: .json(body)).ok }
            },
            clear: { trackId, seed in
                let q: Operations.ClearTrackRating.Input.Query = switch seed {
                case .track(let id): .init(seedTrackId: id)
                case .playlist(let id): .init(playlistId: id)
                }
                _ = try await api.run { try await $0.clearTrackRating(path: .init(trackId: trackId), query: q).ok }
            })
    }
}

/// Like and Dislike on tracks played from More like this, autoplay, a radio and a playlist's More like this
/// (task 324; the server's /api/recommendations/ratings from task 318). One rating per track and seed. A change shows
/// at once; if the server says no, the old rating comes back with a notice.
@MainActor @Observable
final class Ratings {
    struct Key: Hashable { let seed: RateContext.Seed; let trackId: String }

    private(set) var ratings: [Key: Rating] = [:]
    @ObservationIgnored weak var app: AppModel?
    /// Tests: the server, and offline.
    @ObservationIgnored var testServer: RatingsServer?
    @ObservationIgnored var testOffline = false
    /// Tests: the tracks whose save failed (each posted the notice).
    @ObservationIgnored private(set) var failed: [String] = []
    /// Seeds whose ratings were asked for, so each loads once per sign-in.
    @ObservationIgnored private var loaded: Set<RateContext.Seed> = []
    /// Rated here since the last reset: a load that answers later doesn't undo them.
    @ObservationIgnored private var touched: Set<Key> = []
    @ObservationIgnored private var generation = 0

    private var server: RatingsServer? { testServer ?? app?.api.map(RatingsServer.api) }
    private var offline: Bool { testOffline || (app?.reachability.offline ?? false) }

    func rating(_ trackId: String, _ ctx: RateContext?) -> Rating? {
        ctx.flatMap { ratings[Key(seed: $0.seed, trackId: trackId)] }
    }

    /// Signing out or in as someone else.
    func reset() {
        ratings = [:]; loaded = []; touched = []; generation += 1
    }

    /// Loads one seed's ratings, once per sign-in. A failed load tries again next time.
    func load(_ seed: RateContext.Seed) async {
        guard !loaded.contains(seed), !offline, let server else { return }
        loaded.insert(seed)
        let g = generation
        do {
            let list = try await server.list(seed)
            guard g == generation else { return }
            for s in list {
                let key = Key(seed: seed, trackId: s.trackId)
                if !touched.contains(key) { ratings[key] = s.rating }
            }
        } catch {
            guard g == generation else { return }
            loaded.remove(seed)
            Log.library.error("ratings for \(String(describing: seed), privacy: .public) failed to load: \(error.localizedDescription, privacy: .public)")
        }
    }

    /// A tap on Like or Dislike: choosing the rating the track has clears it. The change shows at once; the save
    /// runs after.
    func choose(_ r: Rating, track: Track, _ ctx: RateContext) {
        guard let change = begin(rating(track.id, ctx) == r ? nil : r, track: track, ctx) else { return }
        Task { await save(change) }
    }

    /// Saves a rating (nil clears it). Shows it at once and puts the old one back when saving fails. Offline: the
    /// banner, no change. True when saved.
    @discardableResult
    func rate(_ r: Rating?, track: Track, _ ctx: RateContext) async -> Bool {
        guard let change = begin(r, track: track, ctx) else { return false }
        return await save(change)
    }

    private struct Change {
        let key: Key
        let rating: Rating?
        let before: Rating?
        let track: Track
        let context: RateContext
        let server: RatingsServer
        let generation: Int
    }

    /// Shows the new rating. Nil when nothing can be saved (offline: the banner says why).
    private func begin(_ r: Rating?, track: Track, _ ctx: RateContext) -> Change? {
        if offline {
            _ = app?.recommendations.explainOffline()
            return nil
        }
        guard let server else { return nil }
        let key = Key(seed: ctx.seed, trackId: track.id)
        let change = Change(key: key, rating: r, before: ratings[key], track: track, context: ctx, server: server, generation: generation)
        touched.insert(key)
        ratings[key] = r
        return change
    }

    private func save(_ c: Change) async -> Bool {
        do {
            if let r = c.rating { try await c.server.put(c.track.id, r, c.context) } else { try await c.server.clear(c.track.id, c.context.seed) }
            return true
        } catch APIError.notFound where c.rating == nil {
            // Nothing to remove on the server: it's cleared either way.
            return true
        } catch {
            Log.library.error("rating \(c.track.id, privacy: .public) failed: \(error.localizedDescription, privacy: .public)")
            guard c.generation == generation else { return false }
            // Only if nothing changed it since.
            if ratings[c.key] == c.rating { ratings[c.key] = c.before }
            failed.append(c.track.id)
            app?.nav.queueNotice = QueueNotice(artwork: app?.catalog.artwork(c.track.album.id), text: "Can’t save your rating. Try again.", whole: true)
            return false
        }
    }

    #if DEBUG
    /// Design shots: a rating on this phone only.
    func setForDesign(_ r: Rating?, trackId: String, _ ctx: RateContext) {
        let key = Key(seed: ctx.seed, trackId: trackId)
        touched.insert(key)
        ratings[key] = r
    }
    #endif
}
