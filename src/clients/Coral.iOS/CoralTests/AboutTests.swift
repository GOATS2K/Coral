import XCTest
@testable import Coral

/// Settings › About: the version line and the Server row's states.
final class AboutTests: XCTestCase {
    private let utc = TimeZone(identifier: "UTC")!
    private let date = try! Date("2026-12-16T13:52:00Z", strategy: .iso8601)

    // Both known

    func testServerVersionWithCommitAndDate() {
        let v = ServerVersion(version: "0.2.0", commit: "4e4eeea0123456789abcdef", date: date)
        XCTAssertEqual(serverVersionText(.success(v), timeZone: utc), "0.2.0 · 4e4eeea · 16 Dec 2026")
    }

    func testServerBuiltWithoutGitShowsTheVersionAlone() {
        XCTAssertEqual(serverVersionText(.success(ServerVersion(version: "0.2.0")), timeZone: utc), "0.2.0")
    }

    // Server not reachable

    func testUnreachableServerReadsOffline() {
        XCTAssertEqual(serverVersionText(.failure(.unreachable)), "Offline")
        XCTAssertEqual(serverVersionText(.failure(.timedOut)), "Offline")
    }

    // Server too old to report its version

    func testServerWithoutTheEndpointReadsOlderVersion() {
        XCTAssertEqual(serverVersionText(.failure(.notFound("Not found"))), "Older version")
    }

    func testOtherErrorsReadUnknown() {
        XCTAssertEqual(serverVersionText(.failure(.server("boom"))), "Unknown")
        XCTAssertEqual(serverVersionText(.failure(.unauthorized)), "Unknown")
    }

    // The date and the app's build

    func testDateIsEnglishInTheGivenTimeZone() {
        XCTAssertEqual(versionDate(date, timeZone: utc), "16 Dec 2026")
        // 13:52 UTC is the next day in Auckland (UTC+13 in December).
        XCTAssertEqual(versionDate(date, timeZone: TimeZone(identifier: "Pacific/Auckland")!), "17 Dec 2026")
        XCTAssertEqual(versionDate(try! Date("2026-09-03T12:00:00Z", strategy: .iso8601), timeZone: utc), "3 Sep 2026")
    }

    func testAppBuildInfoFromInfoPlist() {
        let b = BuildInfo(info: ["CoralVersion": "0.2.0", "CoralCommit": "10cfaacd9f", "CoralCommitDate": "2026-12-17T14:49:16+01:00",
                                 "CFBundleShortVersionString": "0.1.0"])
        XCTAssertEqual(versionText(b, timeZone: utc), "0.2.0 · 10cfaac · 17 Dec 2026")
    }

    func testAppBuildNumberFollowsTheVersion() {
        let b = BuildInfo(info: ["CoralVersion": "1.2.19", "CoralBuild": "805", "CoralCommit": "3b2913b8e1",
                                 "CoralCommitDate": "2026-12-21T17:51:10+01:00"])
        XCTAssertEqual(versionText(b, timeZone: utc), "1.2.19 (805) · 3b2913b · 21 Dec 2026")
    }

    func testAppBuildWithoutTheBuildStepFallsBackToTheBundleVersion() {
        XCTAssertEqual(versionText(BuildInfo(info: ["CFBundleShortVersionString": "0.1.0"])), "0.1.0")
    }
}
