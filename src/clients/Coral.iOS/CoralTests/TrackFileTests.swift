import XCTest
@testable import Coral

/// Track details' File rows (task 557). The words are the web app's (tests/clients/Coral.Web.Tests/audioFormat.test.ts).
final class TrackFileTests: XCTestCase {
    private typealias Format = Components.Schemas.AudioFormatDto
    private typealias Info = Components.Schemas.TrackFileInfoDto
    private let unknown = Format(sampleRate: 0, bitrate: 0)

    private func value(_ label: String, _ format: Format, _ info: Info? = nil) -> String? {
        TrackFile.rows(format, info).first { $0.label == label }?.value
    }

    private func size(_ bytes: Int64) -> String? { value("Size", unknown, Info(fileName: "a.mp3", sizeInBytes: bytes)) }

    func testAllRowsInOrder() {
        let info = Info(fileName: "01 - Open Water.flac", sizeInBytes: 18_105_402, audioMd5: "C894", folder: "/music/Night Signals")
        XCTAssertEqual(TrackFile.rows(Format(codec: "flac", bitDepth: 16, sampleRate: 44100, bitrate: 1411, channels: 2), info), [
            FileRow(label: "Format", value: "FLAC · Lossless"), FileRow(label: "Bitrate", value: "1,411 kbps"),
            FileRow(label: "Sample rate", value: "44.1kHz"), FileRow(label: "Bit depth", value: "16-bit"),
            FileRow(label: "Channels", value: "Stereo"), FileRow(label: "Size", value: "18 MB"),
            FileRow(label: "Audio MD5", value: "C894", below: true), FileRow(label: "Filename", value: "01 - Open Water.flac", below: true),
            FileRow(label: "Folder", value: "/music/Night Signals", below: true),
        ])
    }

    /// Offline, or without an answer, only what comes with the track shows.
    func testFormatRowsWithoutTheServer() {
        XCTAssertEqual(TrackFile.rows(Format(codec: "mp3", sampleRate: 48000, bitrate: 320, channels: 2), nil).map(\.label),
                       ["Format", "Bitrate", "Sample rate", "Channels"])
    }

    func testUnknownAndEmptyValuesHaveNoRow() {
        XCTAssertEqual(TrackFile.rows(unknown, nil), [])
        XCTAssertEqual(TrackFile.rows(Format(codec: "", bitDepth: 0, sampleRate: 0, bitrate: 0, channels: 0),
                                      Info(fileName: "", sizeInBytes: 0, audioMd5: "", folder: "")), [])
    }

    func testCodecNames() {
        let names = ["flac": "FLAC · Lossless", "ALAC": "ALAC · Lossless", "pcm": "PCM · Lossless", "wavpack": "WavPack · Lossless",
                     "ape": "APE · Lossless", "dsd": "DSD · Lossless", "wmalossless": "WMA · Lossless", "mp3": "MP3 · Lossy",
                     "aac": "AAC · Lossy", "opus": "Opus · Lossy", "vorbis": "Vorbis · Lossy", "wma": "WMA · Lossy"]
        for (codec, name) in names { XCTAssertEqual(value("Format", Format(codec: codec, sampleRate: 0, bitrate: 0)), name) }
    }

    func testSampleRatesKeepEveryDigit() {
        for (hz, text) in [11025: "11.025kHz", 22050: "22.05kHz", 44100: "44.1kHz", 48000: "48kHz", 96000: "96kHz"] {
            XCTAssertEqual(value("Sample rate", Format(sampleRate: Int32(hz), bitrate: 0)), text)
        }
    }

    func testChannels() {
        for (n, text) in [1: "Mono", 2: "Stereo", 6: "6"] {
            XCTAssertEqual(value("Channels", Format(sampleRate: 0, bitrate: 0, channels: Int32(n))), text)
        }
    }

    func testSizes() {
        XCTAssertEqual(size(5_379_946), "5.4 MB")
        XCTAssertEqual(size(5_000_000), "5 MB")
        XCTAssertEqual(size(22_439_732), "22 MB")
        XCTAssertEqual(size(1_234_000_000), "1.2 GB")
    }
}
