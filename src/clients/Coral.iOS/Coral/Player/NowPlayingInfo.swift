import MediaPlayer

/// What the lock screen, Control Center, the Dynamic Island and CarPlay show for the playing track, without the
/// artwork. The same for local playback and for another device's playback (Play on): Player fills it from its state,
/// which `mirror` sets from the hub in remote mode.
struct NowPlayingInfo: Equatable {
    var title: String
    var artist: String
    var album: String
    var duration: Double
    var elapsed: Double
    /// 1 while it plays, 0 paused, loading or waiting for the audio to start. iOS moves the position on from
    /// `elapsed` at this rate.
    var rate: Double
    var playing: Bool

    /// Nil when nothing is loaded: the info is cleared. `waiting`: after a load or seek, until the position moves.
    /// `device`: another device plays (Play on); the lock screen and Control Center show only the title and the artist
    /// line, so its name follows the artist: "GZA · Studio Mac".
    static func make(item: QueueItem?, duration: Double, position: Double, paused: Bool, buffering: Bool,
                     waiting: Bool = false, device: String? = nil) -> NowPlayingInfo? {
        guard let item else { return nil }
        let artist = item.track.artistLine
        let line = device.map { artist.isEmpty ? $0 : "\(artist) · \($0)" } ?? artist
        return NowPlayingInfo(title: item.track.title, artist: line, album: item.track.album.name,
                              duration: duration, elapsed: position, rate: paused || buffering || waiting ? 0 : 1, playing: !paused)
    }

    /// The keys for `MPNowPlayingInfoCenter.nowPlayingInfo` (artwork is added by Player).
    var dictionary: [String: Any] {
        [
            MPMediaItemPropertyTitle: title,
            MPMediaItemPropertyArtist: artist,
            MPMediaItemPropertyAlbumTitle: album,
            MPMediaItemPropertyPlaybackDuration: duration,
            MPNowPlayingInfoPropertyElapsedPlaybackTime: elapsed,
            MPNowPlayingInfoPropertyPlaybackRate: rate,
            MPNowPlayingInfoPropertyMediaType: MPNowPlayingInfoMediaType.audio.rawValue,
        ]
    }
}

/// A lock screen, Control Center, headphone or CarPlay control. Player runs it like the in-app control, so in remote
/// mode it becomes a hub command.
enum LockScreenCommand: Equatable {
    case play, pause, toggle, next, previous
    case seek(to: Double)
}
