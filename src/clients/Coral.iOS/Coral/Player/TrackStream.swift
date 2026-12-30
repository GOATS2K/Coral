import Foundation

/// What mpv plays a track from.
struct TrackStream: Equatable {
    let url: URL
    /// Where its audio begins, in seconds of the track. A converted stream asked for further in begins there.
    var start = 0.0
    /// The server may still be making it (HLS): mpv only knows the part made so far, and a seek past that ends the track.
    var grows = false

    /// What to ask the server for. Original: the stored file, which mpv plays as is. A bitrate: AAC over HLS, encoded as
    /// it plays, from `position` on. The server never re-encodes a lossy file, so that one is asked for as the stored
    /// file too: it has its whole length at once. An unknown codec can be lossless, so it is converted.
    static func query(for track: Track, bitrate: Int?, from position: Double) -> Operations.GetStream.Input.Query {
        let codec = track.format.codec?.lowercased()
        let lossy = codec.map { !$0.isEmpty && !DownloadFormat.lossless.contains($0) } ?? false
        guard let bitrate, !lossy else { return .init(delivery: "original", quality: "original") }
        // The server ignores a start past the end.
        let start = Int32(max(0, min(position, Double(track.durationInSeconds) - 1)))
        return .init(delivery: "hls:fmp4", quality: "aac:\(bitrate)", start: start > 0 ? start : nil)
    }
}
