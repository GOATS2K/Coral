import Foundation

/// A row of Track details' File section.
struct FileRow: Hashable {
    let label: String
    let value: String
    /// Under the label: a checksum, a filename or a folder.
    var below = false
}

/// Track details' File section, with the web app's words and order (Coral.Web's lib/audioFormat.ts).
enum TrackFile {
    private static let names = ["opus": "Opus", "vorbis": "Vorbis", "wavpack": "WavPack", "wmalossless": "WMA"]

    /// The rows for the format, which comes with the track, and for the server's answer once it's there. A value Coral
    /// doesn't know has no row.
    static func rows(_ format: Components.Schemas.AudioFormatDto, _ info: Components.Schemas.TrackFileInfoDto?) -> [FileRow] {
        var rows: [FileRow] = []
        func add(_ label: String, _ value: String?, below: Bool = false) {
            if let value, !value.isEmpty { rows.append(FileRow(label: label, value: value, below: below)) }
        }
        if let codec = format.codec?.lowercased(), !codec.isEmpty {
            add("Format", "\(names[codec] ?? codec.uppercased()) · \(DownloadFormat.lossless.contains(codec) ? "Lossless" : "Lossy")")
        }
        if format.bitrate > 0 { add("Bitrate", "\(number(Double(format.bitrate), decimals: 0)) kbps") }
        if format.sampleRate > 0 { add("Sample rate", "\(number(Double(format.sampleRate) / 1000, decimals: 3))kHz") }
        if let depth = format.bitDepth, depth > 0 { add("Bit depth", "\(depth)-bit") }
        if let channels = format.channels, channels > 0 { add("Channels", channels == 1 ? "Mono" : channels == 2 ? "Stereo" : "\(channels)") }
        if let info {
            if info.sizeInBytes > 0 { add("Size", size(Double(info.sizeInBytes))) }
            add("Audio MD5", info.audioMd5, below: true)
            add("Filename", info.fileName, below: true)
            add("Folder", info.folder, below: true)
        }
        return rows
    }

    /// "5.4 MB", "18 MB", "1.2 GB".
    private static func size(_ bytes: Double) -> String {
        let (value, unit) = bytes >= 1e9 ? (bytes / 1e9, "GB") : (bytes / 1e6, "MB")
        return "\(number(value, decimals: value < 10 ? 1 : 0)) \(unit)"
    }

    /// Up to `decimals` decimals, written as in the app's English text: "1,411", "22.05".
    private static func number(_ value: Double, decimals: Int) -> String {
        value.formatted(.number.precision(.fractionLength(0...decimals)).locale(Locale(identifier: "en_GB")))
    }
}
