import XCTest
@testable import RaylineCore

@MainActor
final class VPNManagerTests: XCTestCase {
    override func setUp() {
        super.setUp()
        UserDefaults.standard.removeObject(forKey: VPNManager.customSingBoxPathKey)
    }

    override func tearDown() {
        UserDefaults.standard.removeObject(forKey: VPNManager.customSingBoxPathKey)
        super.tearDown()
    }

    // MARK: - stripAnsi

    func testStripAnsiPlainText() {
        XCTAssertEqual(VPNManager.stripAnsi("hello world"), "hello world")
    }

    func testStripAnsiColourCodes() {
        XCTAssertEqual(VPNManager.stripAnsi("\u{1B}[32mOK\u{1B}[0m"), "OK")
    }

    func testStripAnsiMultipleCodes() {
        let input = "\u{1B}[1;31mERROR\u{1B}[0m: \u{1B}[33msomething\u{1B}[0m"
        XCTAssertEqual(VPNManager.stripAnsi(input), "ERROR: something")
    }

    func testStripAnsiEmptyString() {
        XCTAssertEqual(VPNManager.stripAnsi(""), "")
    }

    func testStripAnsiNoEscapeButBrackets() {
        XCTAssertEqual(VPNManager.stripAnsi("[info] started"), "[info] started")
    }

    func testStripAnsiPartialEscape() {
        // ESC without [ should be kept (edge case — stripAnsi only strips ESC[ sequences)
        XCTAssertEqual(VPNManager.stripAnsi("\u{1B}not-bracket"), "\u{1B}not-bracket")
    }

    // MARK: - Logging

    func testAddLog() {
        let vpn = VPNManager(performStartupRecovery: false)
        let before = vpn.logs.count
        vpn.addLog("test message")
        XCTAssertEqual(vpn.logs.count, before + 1)
        XCTAssertTrue(vpn.logs.last!.contains("test message"))
    }

    func testAddLogTimestamp() {
        let vpn = VPNManager(performStartupRecovery: false)
        vpn.addLog("hello")
        // Should contain HH:mm:ss prefix
        let log = vpn.logs[0]
        let parts = log.split(separator: " ", maxSplits: 1)
        XCTAssertEqual(parts.count, 2)
        XCTAssertTrue(parts[0].contains(":"), "First part should be a timestamp")
    }

    func testLogCapAt300() {
        let vpn = VPNManager(performStartupRecovery: false)
        for i in 0..<350 {
            vpn.addLog("line \(i)")
        }
        XCTAssertEqual(vpn.logs.count, 300)
        XCTAssertTrue(vpn.logs.first!.contains("line 50"), "Oldest 50 entries should be evicted")
        XCTAssertTrue(vpn.logs.last!.contains("line 349"))
    }

    func testClearLog() {
        let vpn = VPNManager(performStartupRecovery: false)
        vpn.addLog("a")
        vpn.addLog("b")
        vpn.clearLog()
        XCTAssertTrue(vpn.logs.isEmpty)
    }

    // MARK: - Initial state

    func testInitialState() {
        let vpn = VPNManager(performStartupRecovery: false)
        XCTAssertFalse(vpn.state.isConnected)
        XCTAssertFalse(vpn.state.isConnecting)
        XCTAssertNil(vpn.config)
        XCTAssertNil(vpn.pingMs)
        XCTAssertEqual(vpn.packetsSent, 0)
        XCTAssertEqual(vpn.packetsRecv, 0)
    }

    // MARK: - Local sing-box selection

    func testSetCustomSingBoxPathAcceptsExecutableFile() throws {
        let path = try makeTempSingBox(permissions: 0o755)
        defer { try? FileManager.default.removeItem(atPath: path) }

        let vpn = VPNManager(performStartupRecovery: false)
        XCTAssertTrue(vpn.setCustomSingBoxPath(path))
        XCTAssertEqual(vpn.customSingBoxPath, path)
        XCTAssertEqual(UserDefaults.standard.string(forKey: VPNManager.customSingBoxPathKey), path)
        XCTAssertEqual(vpn.findSingBox(), path)
        XCTAssertTrue(vpn.hasSingBox)
    }

    func testSetCustomSingBoxPathRejectsMissingFile() {
        let path = NSTemporaryDirectory() + "missing-sing-box-\(UUID().uuidString)"

        let vpn = VPNManager(performStartupRecovery: false)
        XCTAssertFalse(vpn.setCustomSingBoxPath(path))
        XCTAssertTrue(vpn.customSingBoxPath.isEmpty)
        XCTAssertNil(UserDefaults.standard.string(forKey: VPNManager.customSingBoxPathKey))
        XCTAssertTrue(vpn.state.isError)
    }

    func testSetCustomSingBoxPathRejectsNonExecutableFile() throws {
        let path = try makeTempSingBox(permissions: 0o644)
        defer { try? FileManager.default.removeItem(atPath: path) }

        let vpn = VPNManager(performStartupRecovery: false)
        XCTAssertFalse(vpn.setCustomSingBoxPath(path))
        XCTAssertTrue(vpn.customSingBoxPath.isEmpty)
        XCTAssertNil(UserDefaults.standard.string(forKey: VPNManager.customSingBoxPathKey))
        XCTAssertTrue(vpn.state.isError)
    }

    func testClearCustomSingBoxPathRemovesSavedPath() throws {
        let path = try makeTempSingBox(permissions: 0o755)
        defer { try? FileManager.default.removeItem(atPath: path) }

        let vpn = VPNManager(performStartupRecovery: false)
        XCTAssertTrue(vpn.setCustomSingBoxPath(path))

        vpn.clearCustomSingBoxPath()
        XCTAssertTrue(vpn.customSingBoxPath.isEmpty)
        XCTAssertNil(UserDefaults.standard.string(forKey: VPNManager.customSingBoxPathKey))
    }

    func testStateEquatable() {
        XCTAssertEqual(VPNManager.State.disconnected, VPNManager.State.disconnected)
        XCTAssertEqual(VPNManager.State.connected, VPNManager.State.connected)
        XCTAssertEqual(VPNManager.State.error("x"), VPNManager.State.error("x"))
        XCTAssertNotEqual(VPNManager.State.error("x"), VPNManager.State.error("y"))
        XCTAssertNotEqual(VPNManager.State.connected, VPNManager.State.disconnected)
    }

    func testStateFlags() {
        XCTAssertTrue(VPNManager.State.connected.isConnected)
        XCTAssertFalse(VPNManager.State.connected.isConnecting)
        XCTAssertFalse(VPNManager.State.connected.isError)

        XCTAssertTrue(VPNManager.State.connecting.isConnecting)
        XCTAssertFalse(VPNManager.State.connecting.isConnected)

        XCTAssertTrue(VPNManager.State.disconnecting.isDisconnecting)
        XCTAssertFalse(VPNManager.State.disconnecting.isConnecting)
        XCTAssertFalse(VPNManager.State.disconnecting.isConnected)
        XCTAssertFalse(VPNManager.State.disconnecting.isError)

        XCTAssertTrue(VPNManager.State.error("fail").isError)
        XCTAssertFalse(VPNManager.State.error("fail").isConnected)

        XCTAssertFalse(VPNManager.State.disconnected.isConnected)
        XCTAssertFalse(VPNManager.State.disconnected.isConnecting)
        XCTAssertFalse(VPNManager.State.disconnected.isError)
    }

    // MARK: - SingBoxDownloadError descriptions

    func testDownloadErrorDescriptions() {
        // Just ensure they don't crash and return non-empty strings
        for err: SingBoxDownloadError in [.extractFailed, .checksumMismatch] {
            let desc = err.errorDescription
            XCTAssertNotNil(desc)
            XCTAssertFalse(desc!.isEmpty)
        }
    }

    private let fixtureHash = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"

    private func makeInstallerFixture() throws -> (archive: URL, directory: URL, installed: URL) {
        let directory = FileManager.default.temporaryDirectory
            .appendingPathComponent("rayline-install-\(UUID().uuidString)", isDirectory: true)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: false)
        addTeardownBlock { try? FileManager.default.removeItem(at: directory) }
        let archive = directory.appendingPathComponent("fixture")
        let installed = directory.appendingPathComponent("sing-box")
        try Data("abc".utf8).write(to: archive)
        try Data("old".utf8).write(to: installed)
        return (archive, directory, installed)
    }

    func testMissingOrMismatchedChecksumPreventsExtraction() throws {
        let fixture = try makeInstallerFixture()
        for expected in [nil, String(repeating: "0", count: 64)] {
            XCTAssertThrowsError(try VPNManager.installSingBoxArchive(
                fixture.archive, in: fixture.directory, expectedHash: expected
            ) { _ in
                XCTFail("Extraction must be gated on a pinned checksum")
                return 0
            }) { error in
                XCTAssertEqual(error as? SingBoxDownloadError, .checksumMismatch)
            }
        }
        XCTAssertEqual(try Data(contentsOf: fixture.installed), Data("old".utf8))
    }

    func testBadExtractionLeavesExistingBinaryUntouched() throws {
        let fixture = try makeInstallerFixture()
        for failure in ["nonzero", "missing", "empty", "link", "hard-link"] {
            XCTAssertThrowsError(try VPNManager.installSingBoxArchive(
                fixture.archive, in: fixture.directory, expectedHash: fixtureHash
            ) { staging in
                let file = staging.appendingPathComponent("sing-box")
                switch failure {
                case "nonzero":
                    try Data("partial".utf8).write(to: file)
                    return 1
                case "empty":
                    try Data().write(to: file)
                case "link":
                    try FileManager.default.createSymbolicLink(at: file, withDestinationURL: fixture.installed)
                case "hard-link":
                    try FileManager.default.linkItem(at: fixture.installed, to: file)
                default: break
                }
                return 0
            }) { error in
                XCTAssertEqual(error as? SingBoxDownloadError, .extractFailed)
            }
            XCTAssertEqual(try Data(contentsOf: fixture.installed), Data("old".utf8))
        }
    }

    func testVerifiedExtractionReplacesOnlyInstalledBinary() throws {
        let fixture = try makeInstallerFixture()
        try VPNManager.installSingBoxArchive(fixture.archive, in: fixture.directory, expectedHash: fixtureHash) {
            try Data("new".utf8).write(to: $0.appendingPathComponent("sing-box"))
            return 0
        }
        XCTAssertEqual(try Data(contentsOf: fixture.installed), Data("new".utf8))
        XCTAssertEqual(try FileManager.default.contentsOfDirectory(atPath: fixture.directory.path).sorted(),
                       ["fixture", "sing-box"])
    }

    private func makeTempSingBox(permissions: Int) throws -> String {
        let url = FileManager.default.temporaryDirectory
            .appendingPathComponent("sing-box-\(UUID().uuidString)")
        try Data("#!/bin/sh\nexit 0\n".utf8).write(to: url)
        try FileManager.default.setAttributes(
            [.posixPermissions: permissions],
            ofItemAtPath: url.path
        )
        return url.path
    }

    // MARK: - System proxy snapshot retention

    private func snapshot(_ service: String, enabled: Bool, server: String, port: String) -> ProxySnapshot {
        ProxySnapshot(service: service, enabled: enabled, server: server, port: port)
    }

    func testGivenNoExistingSnapshotThenTheFreshOneIsKept() {
        let fresh = [snapshot("Wi-Fi", enabled: false, server: "", port: "")]
        let kept = VPNManager.snapshotToRetain(existing: nil, freshlyTaken: fresh)
        XCTAssertEqual(kept, fresh)
    }

    func testGivenEmptyExistingSnapshotThenTheFreshOneIsKept() {
        let fresh = [snapshot("Wi-Fi", enabled: true, server: "10.0.0.1", port: "1080")]
        let kept = VPNManager.snapshotToRetain(existing: [], freshlyTaken: fresh)
        XCTAssertEqual(kept, fresh)
    }

    /// The Proxy Guard case: reconnecting while our own proxy is still applied
    /// must not record that proxy as the state to restore later.
    func testGivenHeldSnapshotThenOurOwnProxyStateIsNotRecorded() {
        let userOriginal = [snapshot("Wi-Fi", enabled: false, server: "", port: "")]
        let ourOwnProxy = [snapshot("Wi-Fi", enabled: true, server: "127.0.0.1", port: "10808")]

        let kept = VPNManager.snapshotToRetain(existing: userOriginal, freshlyTaken: ourOwnProxy)

        XCTAssertEqual(kept, userOriginal, "The user's own settings must survive a reconnect")
        XCTAssertNotEqual(kept, ourOwnProxy, "Rayline must never restore the user onto its own proxy")
    }

    func testReconnectRetainsOriginalsAndSnapshotsNewServices() {
        let original = snapshot("Wi-Fi", enabled: false, server: "", port: "0")
        let local = snapshot("Wi-Fi", enabled: true, server: "127.0.0.1", port: "10808")
        let ethernet = snapshot("Ethernet", enabled: true, server: "proxy.test", port: "1080")
        XCTAssertEqual(
            VPNManager.snapshotToRetain(existing: [original], freshlyTaken: [local, ethernet]),
            [original, ethernet]
        )
    }

    func testReconnectRestoresManualEndpointChosenDuringOutage() {
        let saved = snapshot("Wi-Fi", enabled: false, server: "", port: "0")
        let edited = snapshot("Wi-Fi", enabled: true, server: "manual.example", port: "1080")
        XCTAssertEqual(VPNManager.snapshotToRetain(existing: [saved], freshlyTaken: [edited]), [edited])
    }

    func testFailedReconnectDoesNotLiftAnExistingProxyGuard() {
        let held = [snapshot("Wi-Fi", enabled: false, server: "", port: "0")]
        XCTAssertTrue(VPNManager.keepGuardAfterFailure(enabled: true, held: held))
        XCTAssertFalse(VPNManager.keepGuardAfterFailure(enabled: true, held: nil))
        XCTAssertFalse(VPNManager.keepGuardAfterFailure(enabled: false, held: held))
    }

    private func makeProxyStore() -> ProxySnapshotStore {
        let dir = FileManager.default.temporaryDirectory
            .appendingPathComponent("rayline-proxy-\(UUID().uuidString)", isDirectory: true)
        addTeardownBlock { try? FileManager.default.removeItem(at: dir) }
        return ProxySnapshotStore(fileURL: dir.appendingPathComponent("proxy-state.json"))
    }

    func testSnapshotIsOnDiskBeforeFirstSystemWrite() throws {
        let store = makeProxyStore()
        let original = snapshot("Wi-Fi", enabled: false, server: "proxy.test", port: "1080")
        var changes = [[String]]()
        let proxy = SystemProxy { args in
            switch args.first {
            case "-listallnetworkservices":
                return (0, "An asterisk (*) denotes that a network service is disabled.\nWi-Fi\n*USB\n")
            case "-getsocksfirewallproxy":
                return (0, "Enabled: No\nServer: proxy.test\nPort: 1080\nAuthenticated Proxy Enabled: 0")
            default:
                XCTAssertEqual(try? store.load(), [original])
                changes.append(args)
                return (0, "")
            }
        }
        let result = try proxy.enable(retaining: nil, store: store)
        XCTAssertTrue(result.failures.isEmpty)
        XCTAssertEqual(changes, [
            ["-setsocksfirewallproxy", "Wi-Fi", "127.0.0.1", "10808"],
            ["-setsocksfirewallproxystate", "Wi-Fi", "on"]
        ])
    }

    func testMissingOrUnrestorableStatePreventsAllChanges() {
        let replies: [(Int32, String)] = [
            (1, ""), (0, "Enabled: Yes\nPort: 1080"), (0, "Unexpected output"),
            (0, "Enabled: Yes\nServer: proxy.test\nPort: 0"),
            (0, "Enabled: No\nServer: proxy.test\nPort: 1080\nAuthenticated Proxy Enabled: 1")
        ]
        for reply in replies {
            let proxy = SystemProxy { args in
                switch args.first {
                case "-listallnetworkservices": return (0, "Wi-Fi\nEthernet")
                case "-getsocksfirewallproxy":
                    return args.last == "Wi-Fi" ? (0, "Enabled: No\nServer: \nPort: 0") : reply
                default: XCTFail("No service may be changed"); return (0, "")
                }
            }
            XCTAssertThrowsError(try proxy.enable(retaining: nil, store: makeProxyStore()))
        }
    }

    func testSnapshotWriteFailureDoesNotChangeSystemProxy() throws {
        let store = makeProxyStore()
        try FileManager.default.createDirectory(at: store.fileURL, withIntermediateDirectories: true)
        let proxy = SystemProxy { args in
            switch args.first {
            case "-listallnetworkservices": return (0, "Wi-Fi")
            case "-getsocksfirewallproxy": return (0, "Enabled: No\nServer: \nPort: 0")
            default: XCTFail("No proxy changes without durable recovery state"); return (0, "")
            }
        }
        XCTAssertThrowsError(try proxy.enable(retaining: [], store: store))
    }

    func testDisabledProxyRecoversSavedEndpointBeforeSwitchingOff() throws {
        let saved = snapshot("USB LAN", enabled: false, server: "proxy.test", port: "1080")
        var changes = [[String]]()
        let proxy = SystemProxy { args in
            if args.first == "-getsocksfirewallproxy" {
                return (0, "Enabled: Yes\nServer: 127.0.0.1\nPort: 10808")
            }
            changes.append(args)
            return (0, "")
        }
        XCTAssertTrue(try proxy.restore([saved], store: makeProxyStore()).isEmpty)
        XCTAssertEqual(changes, [
            ["-setsocksfirewallproxy", "USB LAN", "proxy.test", "1080"],
            ["-setsocksfirewallproxystate", "USB LAN", "off"]
        ])
    }

    func testRestorePreservesLaterManualProxyChange() throws {
        let saved = snapshot("Wi-Fi", enabled: false, server: "", port: "0")
        let proxy = SystemProxy { args in
            XCTAssertEqual(args, ["-getsocksfirewallproxy", "Wi-Fi"])
            return (0, "Enabled: Yes\nServer: user.test\nPort: 8080")
        }
        XCTAssertTrue(try proxy.restore([saved], store: makeProxyStore()).isEmpty)
    }

    func testPartialRestoreKeepsStateUntilRetrySucceeds() throws {
        let store = makeProxyStore()
        let saved = snapshot("Wi-Fi", enabled: false, server: "proxy.test", port: "1080")
        try store.save([saved])
        var endpoint = "127.0.0.1\nPort: 10808"
        var attempts = 0
        let proxy = SystemProxy { args in
            switch args.first {
            case "-getsocksfirewallproxy": return (0, "Enabled: Yes\nServer: \(endpoint)")
            case "-setsocksfirewallproxy":
                endpoint = "proxy.test\nPort: 1080"
                return (0, "")
            case "-setsocksfirewallproxystate":
                attempts += 1
                return (attempts == 1 ? 1 : 0, "")
            default: XCTFail("Unexpected networksetup call"); return (1, "")
            }
        }
        XCTAssertEqual(try proxy.restore([saved], store: store), ["Wi-Fi"])
        XCTAssertEqual(try store.load(), [saved])
        XCTAssertEqual(try proxy.restore([saved], store: store), [])
        XCTAssertEqual(attempts, 2)
        XCTAssertEqual(try store.load(), [])
    }

    func testInvalidRecoveryFileIsNeverOverwrittenByReconnect() throws {
        let store = makeProxyStore()
        let partial = Data("[".utf8)
        try SecureFile.write(partial, to: store.fileURL)
        let proxy = SystemProxy { _ in
            XCTFail("A damaged recovery file needs explicit recovery")
            return (1, "")
        }
        XCTAssertThrowsError(try proxy.enable(retaining: nil, store: store))
        XCTAssertEqual(try Data(contentsOf: store.fileURL), partial)
    }

    /// A user who genuinely had their own SOCKS proxy configured must get it
    /// back, not have it replaced by ours.
    func testGivenUserHadOwnProxyThenItIsPreservedAcrossReconnect() {
        let userProxy = [snapshot("Wi-Fi", enabled: true, server: "192.168.1.50", port: "3128")]
        let ourOwnProxy = [snapshot("Wi-Fi", enabled: true, server: "127.0.0.1", port: "10808")]

        let kept = VPNManager.snapshotToRetain(existing: userProxy, freshlyTaken: ourOwnProxy)

        XCTAssertEqual(kept, userProxy)
    }
}
