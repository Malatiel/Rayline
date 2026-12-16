import XCTest
@testable import RaylineCore

final class DiagnosticExporterTests: XCTestCase {
    func testRedactsSubscriptionPathsMixedCaseSchemesAndNonV4Identifiers() {
        let report = DiagnosticRedactor.redact("""
        failed HTTPS://provider.example/account/sample-ticket?other=value
        imported TrOjAn://sample-password@proxy.example:443
        id 00000000-0000-7000-8000-000000000001
        """)
        XCTAssertFalse(report.contains("sample-ticket"))
        XCTAssertFalse(report.contains("sample-password"))
        XCTAssertFalse(report.contains("00000000-0000"))
        XCTAssertTrue(report.contains("<redacted-proxy-url>"))
    }

    func testOverwritingPublicReportDoesNotReusePermissionsOrModifyOtherLinks() throws {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: false)
        defer { try? FileManager.default.removeItem(at: dir) }
        let original = dir.appendingPathComponent("original.txt")
        let report = dir.appendingPathComponent("report.txt")
        try Data("unchanged".utf8).write(to: original)
        try FileManager.default.setAttributes([.posixPermissions: 0o644], ofItemAtPath: original.path)
        try FileManager.default.linkItem(at: original, to: report)

        try DiagnosticExporter.write("updated", to: report)

        XCTAssertEqual(try String(contentsOf: original), "unchanged")
        XCTAssertEqual(try String(contentsOf: report), "updated")
        let attributes = try FileManager.default.attributesOfItem(atPath: report.path)
        XCTAssertEqual(attributes[.posixPermissions] as? Int, 0o600)
    }

    func testGivenProxyUrlAndUuidWhenRedactedThenSensitiveValuesAreRemoved() {
        let uuid = "123e4567-e89b-12d3-a456-426614174000"
        let input = "profile vless://\(uuid)@vpn.example:443?password=open-sesame#Work"

        let redacted = DiagnosticRedactor.redact(input, homeDirectory: "/home/test")

        XCTAssertFalse(redacted.contains(uuid))
        XCTAssertFalse(redacted.contains("open-sesame"))
        XCTAssertFalse(redacted.contains("vpn.example"))
        XCTAssertTrue(redacted.contains("<redacted-proxy-url>"))
    }

    func testGivenEmailAndLocalPathWhenRedactedThenTheyAreRemoved() {
        let home = "/" + "Use" + "rs/alice"
        let input = "contact alice@example.com log \(home)/.rayline/singbox.log"

        let redacted = DiagnosticRedactor.redact(input, homeDirectory: home)

        XCTAssertFalse(redacted.contains("alice@example.com"))
        XCTAssertFalse(redacted.contains(home))
        XCTAssertTrue(redacted.contains("<redacted-email>"))
        XCTAssertTrue(redacted.contains("~/"))
    }

    func testGivenTemporaryPathOutsideHomeWhenRedactedThenItIsRemoved() {
        let input = "binary /private/tmp/rayline-release/Rayline.app/Contents/MacOS/sing-box"

        let redacted = DiagnosticRedactor.redact(input, homeDirectory: "/home/test")

        XCTAssertFalse(redacted.contains("/private/tmp/rayline-release"))
        XCTAssertTrue(redacted.contains("<redacted-local-path>"))
    }

    func testGivenDiagnosticReportWhenMadeThenLogsAreRedacted() {
        let profile = ProxyConfig(
            id: UUID(),
            proto: .trojan,
            uuid: "top-secret-password",
            server: "vpn.example",
            port: 443,
            name: "Office",
            security: "tls"
        )
        let report = DiagnosticExporter.makeReport(
            appVersion: "1.0.8",
            build: "8",
            state: "connected",
            hasSingBox: true,
            customSingBoxPath: "/" + "Use" + "rs/alice/bin/sing-box",
            activeProfile: profile,
            logs: [
                "10:00:00 sing-box: /private/tmp/rayline/sing-box",
                "10:00:01 imported trojan://top-secret-password@vpn.example:443"
            ],
            now: Date(timeIntervalSince1970: 0)
        )

        XCTAssertFalse(report.contains("top-secret-password"))
        XCTAssertFalse(report.contains("/private/tmp/rayline"))
        XCTAssertTrue(report.contains("Rayline Diagnostics"))
        XCTAssertTrue(report.contains("<redacted-proxy-url>"))
    }

    func testGivenReportWriteWhenLoadedThenFileHasOwnerOnlyPermissions() throws {
        let url = FileManager.default.temporaryDirectory
            .appendingPathComponent("rayline-diagnostics-\(UUID().uuidString).txt")
        defer { try? FileManager.default.removeItem(at: url) }

        try DiagnosticExporter.write("diagnostics", to: url)

        let attrs = try FileManager.default.attributesOfItem(atPath: url.path)
        let permissions = try XCTUnwrap(attrs[.posixPermissions] as? NSNumber).intValue
        XCTAssertEqual(permissions & 0o777, 0o600)
        XCTAssertEqual(try String(contentsOf: url), "diagnostics")
    }
}
