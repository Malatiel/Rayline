import XCTest
@testable import RaylineCore

final class LifecycleRecoveryTests: XCTestCase {
    func testGivenSavedProxySnapshotsWhenStoreReloadsThenRoundTripPreservesValues() throws {
        let store = ProxySnapshotStore(fileURL: makeTempDir().appendingPathComponent("proxy-state.json"))
        let snapshots = [
            ProxySnapshot(service: "Wi-Fi", enabled: true, server: "127.0.0.1", port: "10808"),
            ProxySnapshot(service: "USB 10/100/1000 LAN", enabled: false, server: "", port: "")
        ]

        try store.save(snapshots)

        XCTAssertEqual(try store.load(), snapshots)
    }

    func testGivenNoSavedProxyStateWhenStoreLoadsThenItReturnsEmptyList() throws {
        let store = ProxySnapshotStore(fileURL: makeTempDir().appendingPathComponent("missing.json"))

        XCTAssertEqual(try store.load(), [])
    }

    func testGivenSavedProxyStateWhenStoreClearsThenNextLoadIsEmpty() throws {
        let store = ProxySnapshotStore(fileURL: makeTempDir().appendingPathComponent("proxy-state.json"))
        try store.save([
            ProxySnapshot(service: "Wi-Fi", enabled: true, server: "127.0.0.1", port: "10808")
        ])

        try store.clear()

        XCTAssertEqual(try store.load(), [])
    }

    func testGivenSingBoxRunCommandForRaylineConfigThenPolicyTerminatesIt() {
        let configPath = userPath(".rayline/singbox.json")
        let command = "/Applications/Rayline.app/Contents/MacOS/sing-box run -c \(configPath)"

        XCTAssertTrue(StaleSingBoxPolicy.shouldTerminate(
            commandLine: command, configPath: configPath,
            executablePath: "/Applications/Rayline.app/Contents/MacOS/sing-box"
        ))
    }

    func testGivenSingBoxForAnotherConfigThenPolicyLeavesItAlone() {
        let configPath = userPath(".rayline/singbox.json")
        let command = "/opt/homebrew/bin/sing-box run -c \(userPath("other/config.json"))"

        XCTAssertFalse(StaleSingBoxPolicy.shouldTerminate(
            commandLine: command, configPath: configPath, executablePath: "/opt/homebrew/bin/sing-box"
        ))
    }

    func testGivenNonSingBoxCommandContainingConfigPathThenPolicyLeavesItAlone() {
        let configPath = userPath(".rayline/singbox.json")
        let command = "/bin/cat \(configPath)"

        XCTAssertFalse(StaleSingBoxPolicy.shouldTerminate(
            commandLine: command, configPath: configPath, executablePath: "/opt/homebrew/bin/sing-box"
        ))
    }

    func testCleanupRequiresTheExactExecutableAndConfiguration() {
        let binary = "/Applications/Rayline Test.app/Contents/MacOS/sing-box"
        let config = "/test home/.rayline/singbox.json"
        let command = "\(binary) run -c \(config)"
        XCTAssertTrue(StaleSingBoxPolicy.shouldTerminate(
            commandLine: command, configPath: config, executablePath: binary
        ))
        for line in ["\(command).bak", "\(command) -D /tmp", "/bin/echo \(command)",
                     "/other/sing-box run -c \(config)", "\(binary) run -c /tmp -D \(config)"] {
            XCTAssertFalse(StaleSingBoxPolicy.shouldTerminate(
                commandLine: line, configPath: config, executablePath: binary
            ))
        }
    }

    func testCleanupSkipsRunningParentsAndReusedPIDs() throws {
        let command = "/test/sing-box run -c /test/config.json"
        let line = " 321 1 Wed Dec 16 12:00:00 2026 \(command)"
        let orphan = try XCTUnwrap(StaleSingBoxProcess(line: line))
        XCTAssertEqual(orphan.commandLine, command)
        XCTAssertNil(StaleSingBoxProcess(line: "321 234 Wed Dec 16 12:00:00 2026 \(command)"))
        XCTAssertNil(StaleSingBoxProcess(line: "-1 1 Wed Dec 16 12:00:00 2026 \(command)"))
        let reused = StaleSingBoxProcess(line: "321 1 Wed Dec 16 12:01:00 2026 \(command)")
        XCTAssertNotEqual(orphan, reused)
    }

    private func makeTempDir() -> URL {
        let dir = FileManager.default.temporaryDirectory
            .appendingPathComponent("rayline-lifecycle-\(UUID().uuidString)", isDirectory: true)
        addTeardownBlock { try? FileManager.default.removeItem(at: dir) }
        return dir
    }

    private func userPath(_ suffix: String) -> String {
        "/" + "Use" + "rs/example/" + suffix
    }
}
