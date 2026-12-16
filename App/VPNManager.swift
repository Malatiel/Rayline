import Foundation
import AppKit
import CommonCrypto
import Darwin

@MainActor
final class VPNManager: ObservableObject {

    // MARK: - State

    enum State: Equatable {
        case disconnected
        case connecting
        case disconnecting
        case connected
        case error(String)

        var isConnected: Bool  { if case .connected  = self { return true }; return false }
        var isConnecting: Bool    { if case .connecting    = self { return true }; return false }
        var isDisconnecting: Bool { if case .disconnecting = self { return true }; return false }
        var isError: Bool      { if case .error      = self { return true }; return false }
    }

    // MARK: - Published

    @Published var state:          State    = .disconnected
    @Published var logs:           [String] = []
    @Published var config:         ProxyConfig?
    @Published var hasSingBox:     Bool     = false
    @Published var isDownloading:  Bool     = false
    @Published var downloadStatus: String   = ""
    @Published private(set) var isResettingSystemProxy: Bool = false
    @Published private(set) var customSingBoxPath: String = ""

    @Published var pingMs:      Int? = nil
    @Published var packetsSent: Int  = 0
    @Published var packetsRecv: Int  = 0

    /// Whether traffic was last seen actually passing through the tunnel.
    /// `nil` means not checked yet. Distinct from `pingMs`, which only says the
    /// server's port answers and stays healthy-looking with dead credentials.
    @Published private(set) var tunnelVerified: Bool?
    @Published private(set) var isVerifyingTunnel = false

    @Published var killSwitchEnabled: Bool = false {
        didSet { UserDefaults.standard.set(killSwitchEnabled, forKey: "killSwitchEnabled") }
    }

    @Published var autoConnectEnabled: Bool = false {
        didSet { UserDefaults.standard.set(autoConnectEnabled, forKey: "autoConnect") }
    }

    @Published var autoReconnectEnabled: Bool = true {
        didSet { UserDefaults.standard.set(autoReconnectEnabled, forKey: Self.autoReconnectKey) }
    }

    @Published var failoverEnabled: Bool = false {
        didSet { UserDefaults.standard.set(failoverEnabled, forKey: Self.failoverKey) }
    }

    @Published var lastPingUpdate: Date?

    nonisolated static let socksPort: Int = 10808
    nonisolated static let customSingBoxPathKey = "customSingBoxPath"
    nonisolated static let autoReconnectKey = "autoReconnect"
    nonisolated static let failoverKey = "failoverEnabled"

    // Connection timing, in seconds. Centralised so they are easy to find and
    // tune rather than scattered as literals across the connect/ping paths.
    nonisolated static let socksReadyTimeout: TimeInterval = 5.0   // total wait for sing-box to open the SOCKS port
    nonisolated static let socksProbeTimeout: TimeInterval = 0.5   // per-attempt TCP connect timeout while polling
    nonisolated static let socksPollInterval: TimeInterval = 0.2   // delay between readiness attempts
    nonisolated static let pingInterval: TimeInterval = 3.0        // how often the connected-state RTT refreshes
    nonisolated static let pingTimeout: TimeInterval = 2.0         // per-ping TCP connect timeout
    nonisolated static let tunnelVerifyTimeout: TimeInterval = 10.0 // full SOCKS handshake + request through the tunnel

    // Directory where we install sing-box
    nonisolated static let installDir: URL = AppPaths.defaultDataDir

    private let configPath = VPNManager.installDir.appendingPathComponent("singbox.json").path
    private var process: Process?
    private var logTailHandle: FileHandle?
    private var logTailSource: DispatchSourceRead?
    private var pingTimer: Timer?
    private var connectTask: Task<Void, Never>?
    private var disconnectTask: Task<Void, Never>?
    private var recoveryTask: Task<Void, Never>?
    private var connectionGeneration: Int = 0
    private var proxySnapshots: [ProxySnapshot]?
    private let proxySnapshotStore: ProxySnapshotStore

    private let reconnectPolicy: ReconnectPolicy
    private var reconnectTask: Task<Void, Never>?
    private var reconnectAttempt = 0
    private var connectedAt: Date?

    /// Profiles the current connection may fail over between. Retained so an
    /// automatic reconnect rebuilds the same group rather than silently
    /// dropping to a single server.
    private var connectGroup: [ProxyConfig] = []

    /// Picks which system-proxy snapshot represents the user's own settings.
    ///
    /// A snapshot we are already holding was taken before Rayline touched the
    /// system proxy, so it is the only trustworthy record of what to restore.
    /// A snapshot taken while our proxy is still applied — which is exactly the
    /// state Proxy Guard leaves behind after a drop — describes Rayline's own
    /// configuration and would strand the user on a dead proxy if persisted.
    nonisolated static func snapshotToRetain(
        existing: [ProxySnapshot]?,
        freshlyTaken: [ProxySnapshot]
    ) -> [ProxySnapshot] {
        var originals = existing ?? []
        for current in freshlyTaken {
            guard let index = originals.firstIndex(where: { $0.service == current.service }) else {
                originals.append(current)
                continue
            }
            // A different endpoint selected during an outage supersedes our snapshot.
            let saved = originals[index]
            if !current.isRayline && (current.server != saved.server || current.port != saved.port) {
                originals[index] = current
            }
        }
        return originals
    }

    nonisolated static func keepGuardAfterFailure(enabled: Bool, held: [ProxySnapshot]?) -> Bool {
        enabled && held?.isEmpty == false
    }

    // MARK: - Init

    private var didAutoConnect = false

    init(
        performStartupRecovery: Bool = true,
        proxySnapshotStore: ProxySnapshotStore = .default,
        reconnectPolicy: ReconnectPolicy = .default
    ) {
        self.proxySnapshotStore = proxySnapshotStore
        self.reconnectPolicy = reconnectPolicy
        killSwitchEnabled = UserDefaults.standard.bool(forKey: "killSwitchEnabled")
        autoConnectEnabled = UserDefaults.standard.bool(forKey: "autoConnect")
        // Defaults to on for a menu-bar app that is meant to stay connected;
        // the Settings toggle is the escape hatch if it misbehaves.
        autoReconnectEnabled = UserDefaults.standard.object(forKey: Self.autoReconnectKey) as? Bool ?? true
        // Off by default: the group probes a third-party URL through every
        // member on repeat, which this app should not start doing unasked.
        failoverEnabled = UserDefaults.standard.bool(forKey: Self.failoverKey)
        customSingBoxPath = UserDefaults.standard.string(forKey: Self.customSingBoxPathKey) ?? ""
        hasSingBox = findSingBox() != nil
        if !hasSingBox {
            let L = LanguageManager.shared
            addLog(L.t("sing-box не найден — нажмите «Скачать»",
                        "sing-box not found — click «Download»"))
        }
        if performStartupRecovery {
            recoveryTask = Task { [weak self] in
                await self?.recoverPreviousSessionIfNeeded()
            }
        }
    }

    // MARK: - Connect

    func connect(urlString: String) {
        startConnectTask { manager, generation in
            manager.connectGroup = []
            await manager.doConnect(urlString: urlString, generation: generation)
        }
    }

    func connect(config cfg: ProxyConfig, group: [ProxyConfig] = []) {
        startConnectTask { manager, generation in
            manager.connectGroup = group.isEmpty ? [cfg] : group
            await manager.doConnectWith(config: cfg, generation: generation)
        }
    }

    func autoConnectOnLaunchIfNeeded(activeProfile: ProxyConfig?) {
        guard !didAutoConnect else { return }
        didAutoConnect = true
        guard autoConnectEnabled, let profile = activeProfile else { return }
        connect(config: profile)
    }

    private func startConnectTask(
        _ operation: @escaping @MainActor (VPNManager, Int) async -> Void
    ) {
        guard !state.isConnected, disconnectTask == nil, !isResettingSystemProxy else { return }
        // A connect that is already under way supersedes any pending retry.
        reconnectTask?.cancel()
        reconnectTask = nil
        let previous = connectTask
        previous?.cancel()
        connectionGeneration += 1
        let generation = connectionGeneration
        state = .connecting
        connectTask = Task { [weak self] in
            // Cancellation alone cannot stop networksetup calls already in flight.
            await previous?.value
            await self?.recoveryTask?.value
            guard let self, self.isCurrentConnect(generation) else { return }
            await operation(self, generation)
            if self.connectionGeneration == generation {
                self.connectTask = nil
            }
        }
    }

    private func isCurrentConnect(_ generation: Int) -> Bool {
        generation == connectionGeneration && !Task.isCancelled
    }

    private func doConnect(urlString: String, generation: Int) async {
        let L = LanguageManager.shared
        guard isCurrentConnect(generation) else { return }
        addLog(L.t("Разбор ссылки…", "Parsing link…"))

        let cfg: ProxyConfig
        do {
            cfg = try ProxyParser.parse(urlString)
        } catch {
            if isCurrentConnect(generation) {
                setState(.error(error.localizedDescription))
            }
            return
        }
        await doConnectWith(config: cfg, generation: generation)
    }

    private func doConnectWith(config cfg: ProxyConfig, generation: Int) async {
        let L = LanguageManager.shared
        guard isCurrentConnect(generation) else { return }
        guard cfg.isValid else {
            setState(.error(L.t("Недопустимый профиль", "Invalid proxy profile")))
            return
        }
        if !hasSingBox {
            await downloadSingBox()
            guard isCurrentConnect(generation), hasSingBox else { return }
        }
        guard let sbPath = findSingBox() else {
            setState(.error(L.t("sing-box не найден", "sing-box not found")))
            return
        }
        config = cfg

        // A failover group only makes sense with somewhere to fail over to;
        // the builder returns nil for a single profile and we use the plain
        // config, which keeps the common case byte-for-byte as before.
        let failoverJSON = failoverEnabled
            ? ProxyConfig.singBoxFailoverConfig(profiles: connectGroup)
            : nil
        if failoverJSON != nil {
            addLog(L.t("Автовыбор сервера: \(connectGroup.count) профиля(ей) в группе",
                       "Server failover: \(connectGroup.count) profiles in the group"))
        }
        let json = failoverJSON ?? cfg.toSingBoxConfig()
        addLog("sing-box: \(sbPath)")

        let proc = Process()
        proc.executableURL = URL(fileURLWithPath: sbPath)
        proc.arguments     = ["run", "-c", configPath]

        let logFile = Self.installDir.appendingPathComponent("singbox.log")
        defer {
            if !state.isConnected { removeGeneratedConfig() }
        }
        do {
            try SecureFile.write(Data(json.utf8), to: URL(fileURLWithPath: configPath))
            try SecureFile.write(Data(), to: logFile)
            let fh = try FileHandle(forWritingTo: logFile)
            proc.standardOutput = fh
            proc.standardError  = fh
            try proc.run()
        } catch {
            if isCurrentConnect(generation) {
                setState(.error(L.t("Не удалось запустить sing-box: \(error.localizedDescription)",
                                    "Failed to start sing-box: \(error.localizedDescription)")))
            }
            return
        }
        process = proc
        proc.terminationHandler = { [weak self] terminatedProc in
            Task { @MainActor [weak self] in
                // While connecting, the task below owns rollback and must await
                // any pending system writes before attempting restoration.
                guard let self, self.process === terminatedProc, self.state.isConnected else { return }
                self.handleUnexpectedDisconnect()
            }
        }
        addLog("sing-box PID=\(proc.processIdentifier)")

        // Start tailing the log file so sing-box output appears in UI
        startLogTail(path: logFile.path)

        let ready = await waitForSocksPort(timeout: Self.socksReadyTimeout, process: proc)
        guard isCurrentConnect(generation) else {
            cleanupCancelledConnect(process: proc)
            return
        }
        guard proc.isRunning else {
            setState(.error(L.t("sing-box завершился сразу (см. лог)",
                                "sing-box exited immediately (check log tab)")))
            stopLogTail()
            process = nil
            return
        }
        guard ready else {
            stopProcess()
            stopLogTail()
            setState(.error(L.t("sing-box не открыл порт \(Self.socksPort) за \(Int(Self.socksReadyTimeout)) сек",
                                "sing-box did not open port \(Self.socksPort) within \(Int(Self.socksReadyTimeout)) sec")))
            return
        }

        let held = proxySnapshots
        let store = proxySnapshotStore
        do {
            let result = try await Task.detached(priority: .utility) {
                try SystemProxy.live.enable(retaining: held, store: store)
            }.value
            proxySnapshots = result.snapshots
            guard isCurrentConnect(generation), proc.isRunning, result.failures.isEmpty else {
                // Manual disconnect waits for this attempt and restores the snapshot itself.
                if !Self.keepGuardAfterFailure(enabled: killSwitchEnabled, held: held) {
                    await restoreHeldProxy()
                }
                cleanupCancelledConnect(process: proc)
                if isCurrentConnect(generation) {
                    let detail = result.failures.joined(separator: ", ")
                    setState(.error(L.t("Не удалось применить системный proxy. \(detail)",
                                        "Failed to apply system proxy. \(detail)")))
                }
                return
            }
        } catch {
            cleanupCancelledConnect(process: proc)
            if isCurrentConnect(generation) {
                setState(.error(L.t("Не удалось сохранить состояние proxy: \(error.localizedDescription)",
                                    "Failed to save proxy state: \(error.localizedDescription)")))
            }
            return
        }
        addLog(L.t("Подключено! SOCKS5 127.0.0.1:\(Self.socksPort)",
                   "Connected! SOCKS5 127.0.0.1:\(Self.socksPort)"))
        state = .connected
        connectedAt = Date()
        startPing(host: cfg.server, port: cfg.port)
        verifyTunnel()
    }

    // MARK: - Disconnect

    func disconnect() {
        guard disconnectTask == nil else { return }
        reconnectTask?.cancel()
        reconnectTask = nil
        reconnectAttempt = 0
        connectedAt = nil
        let pending = connectTask
        pending?.cancel()
        connectTask = nil
        connectionGeneration += 1
        state = .disconnecting
        disconnectTask = Task { [weak self] in
            await pending?.value
            await self?.recoveryTask?.value
            await self?.performDisconnect()
        }
    }

    func disconnectAndWait() async {
        disconnect()
        await disconnectTask?.value
    }

    private func performDisconnect() async {
        stopPing()
        stopLogTail()
        stopProcess()
        let L = LanguageManager.shared
        let restored = await restoreHeldProxy()
        removeGeneratedConfig()
        config = nil
        connectGroup = []
        if restored {
            state = .disconnected
            addLog(L.t("Отключено", "Disconnected"))
        } else {
            setState(.error(L.t("Не удалось восстановить системный proxy",
                                "Failed to restore system proxy")))
        }
        disconnectTask = nil
    }

    @discardableResult
    private func restoreHeldProxy() async -> Bool {
        guard let snapshots = proxySnapshots, !snapshots.isEmpty else { return true }
        let store = proxySnapshotStore
        let L = LanguageManager.shared
        do {
            let failures = try await Task.detached(priority: .utility) {
                try SystemProxy.live.restore(snapshots, store: store)
            }.value
            guard failures.isEmpty else {
                addLog(L.t("⚠ Не удалось восстановить proxy: \(failures.joined(separator: "; "))",
                           "⚠ Failed to restore proxy: \(failures.joined(separator: "; "))"))
                return false
            }
            proxySnapshots = nil
            return true
        } catch {
            addLog(L.t("⚠ Не удалось удалить состояние proxy: \(error.localizedDescription)",
                       "⚠ Failed to remove proxy state: \(error.localizedDescription)"))
            return false
        }
    }

    private func handleUnexpectedDisconnect() {
        let L = LanguageManager.shared
        let uptime = connectedAt.map { Date().timeIntervalSince($0) } ?? 0
        connectionGeneration += 1
        connectedAt = nil
        stopPing()
        stopLogTail()
        process = nil
        removeGeneratedConfig()

        if killSwitchEnabled {
            // Keep the original snapshot for a manual disconnect or reconnect.
            addLog(L.t(
                "⚠️ Прокси-защита: соединение оборвалось — системный прокси оставлен включённым",
                "⚠️ Proxy Guard: connection lost — system proxy kept active"
            ))
            setState(.error(L.t(
                "Прокси-защита: соединение оборвалось",
                "Proxy Guard: connection lost"
            )))
        } else {
            recoveryTask = Task { [weak self] in
                _ = await self?.restoreHeldProxy()
            }
            setState(.error(L.t("Соединение оборвалось", "Connection lost")))
        }

        scheduleReconnect(afterUptime: uptime)
    }

    /// Queues one retry of the profile that just dropped.
    ///
    /// The system proxy is left exactly as the branch above decided: under Proxy
    /// Guard it stays applied, and the retained snapshot of the user's own
    /// settings survives the reconnect via `snapshotToRetain`.
    private func scheduleReconnect(afterUptime uptime: TimeInterval) {
        guard autoReconnectEnabled, let cfg = config else { return }
        let L = LanguageManager.shared
        let group = connectGroup

        if reconnectPolicy.shouldResetAttempts(afterConnectionLasting: uptime) {
            reconnectAttempt = 0
        }
        reconnectAttempt += 1

        guard let delay = reconnectPolicy.delay(forAttempt: reconnectAttempt) else {
            addLog(L.t(
                "Автоподключение прекращено после \(reconnectPolicy.maxAttempts) попыток",
                "Auto-reconnect gave up after \(reconnectPolicy.maxAttempts) attempts"
            ))
            reconnectAttempt = 0
            return
        }

        let seconds = Int(delay)
        addLog(L.t(
            "Переподключение через \(seconds) с (попытка \(reconnectAttempt) из \(reconnectPolicy.maxAttempts))",
            "Reconnecting in \(seconds)s (attempt \(reconnectAttempt) of \(reconnectPolicy.maxAttempts))"
        ))

        let generation = connectionGeneration
        reconnectTask?.cancel()
        reconnectTask = Task { [weak self] in
            try? await Task.sleep(nanoseconds: UInt64(delay * 1_000_000_000))
            guard let self, !Task.isCancelled else { return }
            // A manual disconnect during the wait bumps the generation, and it
            // must win over a retry that was queued before the user acted.
            guard self.connectionGeneration == generation, self.autoReconnectEnabled else { return }
            // Drop the reference before connecting: `connect` cancels any
            // pending retry, which would otherwise be this very task.
            self.reconnectTask = nil
            self.connect(config: cfg, group: group)
        }
    }

    private func recoverPreviousSessionIfNeeded() async {
        let L = LanguageManager.shared
        let startupConfigPath = configPath
        if let executablePath = findSingBox() {
            let stopped = await Task.detached(priority: .utility) {
                StaleSingBoxCleaner(configPath: startupConfigPath, executablePath: executablePath)
                    .terminateStaleProcesses()
            }.value
            if !stopped.isEmpty {
                addLog(L.t("Остановлен зависший sing-box после предыдущего запуска",
                           "Stopped stale sing-box from previous run"))
            }
        }

        removeGeneratedConfig()
        do {
            let snapshots = try proxySnapshotStore.load()
            guard !snapshots.isEmpty else { return }
            proxySnapshots = snapshots
        } catch {
            addLog(L.t("⚠ Не удалось прочитать сохранённое состояние proxy: \(error.localizedDescription)",
                       "⚠ Failed to read saved proxy state: \(error.localizedDescription)"))
            return
        }

        if await restoreHeldProxy() {
            addLog(L.t("Системный proxy восстановлен", "System proxy restored"))
        }
    }

    private func removeGeneratedConfig() {
        if unlink(configPath) != 0 && errno != ENOENT {
            addLog(LanguageManager.shared.t("⚠ Не удалось удалить конфигурацию sing-box",
                                            "⚠ Failed to remove sing-box configuration"))
        }
    }

    // MARK: - Download sing-box

    // Pinned version and checksums for supply-chain safety.
    // To update: change the tag, version, and SHA256 hashes from the official release.
    private static let singBoxTag     = "v1.11.4"
    private static let singBoxVersion = "1.11.4"
    private static let singBoxChecksums: [String: String] = [
        "darwin-arm64": "f4349633befd75c972a5a958cbfb6236a1e20b585425ae7c3ec73e5fa29217c5",
        "darwin-amd64": "ba5ee4d4630b6cb36c24f0f33d7f9b790b185eceebc74818ca6ff1283bd5e94b",
    ]

    private nonisolated static func sha256Hex(of fileURL: URL) throws -> String {
        let data = try Data(contentsOf: fileURL, options: .mappedIfSafe)
        guard let length = CC_LONG(exactly: data.count) else { throw SingBoxDownloadError.checksumMismatch }
        let digest = data.withUnsafeBytes { buf -> [UInt8] in
            var hash = [UInt8](repeating: 0, count: 32)
            CC_SHA256(buf.baseAddress, length, &hash)
            return hash
        }
        return digest.map { String(format: "%02x", $0) }.joined()
    }

    nonisolated static func installSingBoxArchive(
        _ archive: URL, in directory: URL, expectedHash: String?,
        extract: (URL) throws -> Int32
    ) throws {
        guard let expectedHash, try sha256Hex(of: archive) == expectedHash else {
            throw SingBoxDownloadError.checksumMismatch
        }

        // A pre-existing executable must never turn a failed extraction into
        // success. Only publish the newly extracted file after every check.
        let manager = FileManager.default
        try manager.createDirectory(at: directory, withIntermediateDirectories: true)
        let staging = directory.appendingPathComponent(".install-\(UUID().uuidString)", isDirectory: true)
        try manager.createDirectory(at: staging, withIntermediateDirectories: false,
                                    attributes: [.posixPermissions: 0o700])
        defer { try? manager.removeItem(at: staging) }
        let file = staging.appendingPathComponent("sing-box")
        guard try extract(staging) == 0,
              let attributes = try? manager.attributesOfItem(atPath: file.path),
              attributes[.type] as? FileAttributeType == .typeRegular,
              ((attributes[.size] as? NSNumber)?.int64Value ?? 0) > 0,
              (attributes[.referenceCount] as? NSNumber)?.intValue == 1 else {
            throw SingBoxDownloadError.extractFailed
        }
        try manager.setAttributes([.posixPermissions: 0o755], ofItemAtPath: file.path)
        let destination = directory.appendingPathComponent("sing-box")
        guard rename(file.path, destination.path) == 0 else {
            throw POSIXError(POSIXErrorCode(rawValue: errno) ?? .EIO)
        }
    }

    func downloadSingBox() async {
        let L = LanguageManager.shared
        isDownloading  = true
        downloadStatus = L.t("Скачивание sing-box…", "Downloading sing-box…")
        addLog(L.t("Скачивание sing-box с GitHub…", "Downloading sing-box from GitHub…"))

        do {
            let tag     = Self.singBoxTag
            let version = Self.singBoxVersion
            let archKey = isArm64 ? "darwin-arm64" : "darwin-amd64"
            let tarball = "sing-box-\(version)-\(archKey).tar.gz"
            let dlURL   = URL(string: "https://github.com/SagerNet/sing-box/releases/download/\(tag)/\(tarball)")!

            downloadStatus = L.t("Скачивание sing-box \(tag)…", "Downloading sing-box \(tag)…")
            addLog(L.t("Версия: \(tag), архитектура: \(archKey)",
                       "Version: \(tag), arch: \(archKey)"))

            // 1. Download tarball
            let (tmpURL, response) = try await URLSession.shared.download(from: dlURL)
            defer { _ = unlink(tmpURL.path) }
            guard (response as? HTTPURLResponse)?.statusCode == 200 else {
                throw URLError(.badServerResponse)
            }

            // 2. Verify SHA256 checksum
            downloadStatus = L.t("Проверка контрольной суммы…", "Verifying checksum…")
            let expectedHash = Self.singBoxChecksums[archKey]
            let installDir = Self.installDir
            try await Task.detached(priority: .utility) {
                try Self.installSingBoxArchive(tmpURL, in: installDir, expectedHash: expectedHash) { staging in
                    let tar = Process()
                    tar.executableURL = URL(fileURLWithPath: "/usr/bin/tar")
                    tar.arguments = ["-xzf", tmpURL.path, "-C", staging.path, "--strip-components=1",
                                     "sing-box-\(version)-\(archKey)/sing-box"]
                    try tar.run()
                    tar.waitUntilExit()
                    return tar.terminationReason == .exit ? tar.terminationStatus : -1
                }
            }.value
            addLog("SHA256 ✓")

            let installedPath = Self.installDir.appendingPathComponent("sing-box").path
            addLog("sing-box установлен: \(installedPath)")
            hasSingBox     = true
            isDownloading  = false
            downloadStatus = ""

        } catch {
            if !Task.isCancelled {
                addLog(L.t("ОШИБКА скачивания: \(error.localizedDescription)",
                           "Download error: \(error.localizedDescription)"))
                state = .error(L.t("Не удалось скачать sing-box: \(error.localizedDescription)",
                                   "Failed to download sing-box: \(error.localizedDescription)"))
            }
            isDownloading  = false
            downloadStatus = ""
        }
    }

    // MARK: - Ping (TCP RTT)

    private func startPing(host: String, port: Int) {
        stopPing()
        measureRTT(host: host, port: port)
        let generation = connectionGeneration
        pingTimer = Timer.scheduledTimer(withTimeInterval: Self.pingInterval, repeats: true) { [weak self] _ in
            DispatchQueue.main.async {
                guard let self, self.connectionGeneration == generation else { return }
                self.measureRTT(host: host, port: port)
            }
        }
    }

    private func stopPing() {
        pingTimer?.invalidate(); pingTimer = nil
        pingMs = nil; packetsSent = 0; packetsRecv = 0
        // The previous verdict describes a tunnel that no longer exists.
        lastPingUpdate = nil
        isVerifyingTunnel = false
        tunnelVerified = nil
    }

    func refreshPing() {
        guard state.isConnected, let cfg = config else { return }
        measureRTT(host: cfg.server, port: cfg.port)
        verifyTunnel()
    }

    /// Sends one real request through the local SOCKS proxy to confirm the
    /// tunnel carries traffic.
    ///
    /// Deliberately run only on connect and on manual refresh, never on the
    /// repeating ping: it opens a connection to an outside host, and doing that
    /// every few seconds would amount to a traffic pattern this app has no
    /// business generating.
    func verifyTunnel() {
        guard state.isConnected, !isVerifyingTunnel else { return }
        isVerifyingTunnel = true
        let generation = connectionGeneration
        let L = LanguageManager.shared

        Task { [weak self] in
            let ms = await SocksProbe.measure(
                socksPort: Self.socksPort,
                timeout: Self.tunnelVerifyTimeout
            )
            guard let self, self.connectionGeneration == generation else { return }
            self.isVerifyingTunnel = false
            // A disconnect may have landed while the probe was in flight.
            guard self.state.isConnected else { return }

            self.tunnelVerified = ms != nil
            if let ms {
                self.addLog(L.t("Туннель проверен: трафик проходит (\(ms) мс)",
                                "Tunnel verified: traffic passes (\(ms) ms)"))
            } else {
                self.addLog(L.t(
                    "⚠️ Туннель не пропускает трафик — проверьте профиль (ключи, REALITY, срок действия)",
                    "⚠️ Tunnel is not passing traffic — check the profile (keys, REALITY, expiry)"
                ))
            }
        }
    }

    private func measureRTT(host: String, port: Int) {
        let generation = connectionGeneration
        packetsSent += 1
        Task { [weak self] in
            let ms = await TCPProbe.measure(host: host, port: port, timeout: Self.pingTimeout)
            guard let self, self.connectionGeneration == generation, let ms else { return }
            self.pingMs = ms
            self.packetsRecv += 1
            self.lastPingUpdate = Date()
        }
    }

    // MARK: - Helpers

    /// Poll TCP connect to the local SOCKS port until it accepts or timeout expires.
    private func waitForSocksPort(timeout: Double, process proc: Process) async -> Bool {
        let deadline = Date().addingTimeInterval(timeout)
        while !Task.isCancelled && Date() < deadline && proc.isRunning {
            if await TCPProbe.measure(host: "127.0.0.1", port: Self.socksPort, timeout: Self.socksProbeTimeout) != nil {
                return true
            }
            try? await Task.sleep(nanoseconds: UInt64(Self.socksPollInterval * 1_000_000_000))
        }
        return false
    }

    private func stopProcess() {
        guard let proc = process, proc.isRunning else { process = nil; return }
        proc.terminate()
        addLog("sing-box PID=\(proc.processIdentifier) " +
               LanguageManager.shared.t("остановлен", "stopped"))
        process = nil
    }

    private func cleanupCancelledConnect(process proc: Process) {
        guard process === proc else { return }
        stopLogTail()
        stopProcess()
    }

    // MARK: - Log tailing

    private func startLogTail(path: String) {
        stopLogTail()
        guard let fh = FileHandle(forReadingAtPath: path) else { return }
        fh.seekToEndOfFile()

        let source = DispatchSource.makeReadSource(fileDescriptor: fh.fileDescriptor,
                                                   queue: .global(qos: .utility))
        source.setEventHandler { [weak self] in
            let data = fh.availableData
            guard !data.isEmpty,
                  let text = String(data: data, encoding: .utf8) else { return }
            let lines = text.components(separatedBy: "\n")
                            .map { Self.stripAnsi($0) }
                            .filter { !$0.isEmpty }
            DispatchQueue.main.async {
                guard let self else { return }
                for line in lines { self.addLog("▸ \(line)") }
            }
        }
        source.setCancelHandler { try? fh.close() }
        source.resume()

        logTailHandle = fh
        logTailSource = source
    }

    private func stopLogTail() {
        logTailSource?.cancel()
        logTailSource = nil
        logTailHandle = nil
    }

    /// Strip ANSI colour escape sequences from sing-box log output.
    static func stripAnsi(_ s: String) -> String {
        // Matches ESC[ ... m sequences
        var result = ""
        var i = s.startIndex
        while i < s.endIndex {
            if s[i] == "\u{1B}", let bracket = s.index(i, offsetBy: 1, limitedBy: s.endIndex),
               bracket < s.endIndex, s[bracket] == "[" {
                // skip until 'm'
                var j = s.index(bracket, offsetBy: 1, limitedBy: s.endIndex) ?? bracket
                while j < s.endIndex && s[j] != "m" { j = s.index(after: j) }
                if j < s.endIndex { j = s.index(after: j) }
                i = j
            } else {
                result.append(s[i])
                i = s.index(after: i)
            }
        }
        return result
    }

    private func setState(_ s: State) {
        state = s
        if case .error(let msg) = s {
            addLog(LanguageManager.shared.t("ОШИБКА: \(msg)", "ERROR: \(msg)"))
        }
    }

    private static let logDateFormatter: DateFormatter = {
        let df = DateFormatter(); df.dateFormat = "HH:mm:ss"; return df
    }()

    func addLog(_ msg: String) {
        logs.append("\(Self.logDateFormatter.string(from: Date())) \(msg)")
        if logs.count > 300 { logs.removeFirst() }
    }

    func clearLog() { logs.removeAll() }

    func resetSystemProxySettings() {
        let L = LanguageManager.shared
        guard !state.isConnected, !state.isConnecting, !state.isDisconnecting else {
            addLog(L.t("Сначала отключитесь, затем сбросьте системный proxy",
                       "Disconnect before resetting system proxy settings"))
            return
        }
        guard !isResettingSystemProxy else { return }

        reconnectTask?.cancel()
        reconnectTask = nil
        isResettingSystemProxy = true
        addLog(L.t("Сброс системного SOCKS proxy…",
                   "Resetting system SOCKS proxy…"))

        let previous = recoveryTask
        recoveryTask = Task { [weak self] in
            await previous?.value
            guard let self else { return }
            defer { self.isResettingSystemProxy = false }
            do {
                let failures = try await Task.detached(priority: .utility) {
                    try SystemProxy.live.disableAll()
                }.value
                guard failures.isEmpty else {
                    let detail = failures.joined(separator: ", ")
                    self.setState(.error(L.t("Не удалось сбросить системный proxy: \(detail)",
                                             "Failed to reset system proxy: \(detail)")))
                    return
                }
                try self.proxySnapshotStore.clear()
                self.proxySnapshots = nil
                self.addLog(L.t("Системный SOCKS proxy сброшен",
                                "System SOCKS proxy reset"))
            } catch {
                self.setState(.error(L.t("Не удалось сбросить системный proxy: \(error.localizedDescription)",
                                         "Failed to reset system proxy: \(error.localizedDescription)")))
            }
        }
    }

    @discardableResult
    func setCustomSingBoxPath(_ path: String) -> Bool {
        let L = LanguageManager.shared
        guard FileManager.default.isExecutableFile(atPath: path) else {
            addLog(L.t("Выбранный sing-box не найден или не исполняемый: \(path)",
                       "Selected sing-box was not found or is not executable: \(path)"))
            state = .error(L.t("Выбранный sing-box не исполняемый",
                               "Selected sing-box is not executable"))
            hasSingBox = findSingBox() != nil
            return false
        }

        customSingBoxPath = path
        UserDefaults.standard.set(path, forKey: Self.customSingBoxPathKey)
        hasSingBox = true
        addLog(L.t("Локальный sing-box выбран: \(path)",
                   "Local sing-box selected: \(path)"))
        return true
    }

    func clearCustomSingBoxPath() {
        customSingBoxPath = ""
        UserDefaults.standard.removeObject(forKey: Self.customSingBoxPathKey)
        hasSingBox = findSingBox() != nil
        let L = LanguageManager.shared
        addLog(L.t("Локальный путь sing-box очищен",
                   "Local sing-box path cleared"))
    }

    func findSingBox() -> String? {
        // 1. Bundled inside .app/Contents/MacOS/ — highest priority
        let bundledInApp = Bundle.main.bundlePath + "/Contents/MacOS/sing-box"
        // 2. User-selected local binary
        let selected = customSingBoxPath
        // 3. Previously downloaded to Rayline's local data directory.
        let downloaded = Self.installDir.appendingPathComponent("sing-box").path
        // 4. System-wide installs
        let candidates = [bundledInApp, selected, downloaded,
                          "/opt/homebrew/bin/sing-box",
                          "/usr/local/bin/sing-box",
                          "/usr/bin/sing-box"]
        if let found = candidates.first(where: { FileManager.default.isExecutableFile(atPath: $0) }) {
            return found
        }
        return nil
    }

    private var isArm64: Bool {
        #if arch(arm64)
        return true
        #else
        return false
        #endif
    }
}

// MARK: - Download error

enum SingBoxDownloadError: LocalizableError, Equatable {
    case extractFailed, checksumMismatch
    var localizedMessage: LocalizedMessage {
        switch self {
        case .extractFailed:    return LocalizedMessage(ru: "Ошибка распаковки архива", en: "Failed to extract archive")
        case .checksumMismatch: return LocalizedMessage(ru: "Контрольная сумма SHA256 не совпадает — файл повреждён или подменён",
                                                        en: "SHA256 checksum mismatch — file corrupted or tampered")
        }
    }
}

// MARK: - System proxy (nonisolated, blocking — run off main thread)

struct ProxySnapshot: Sendable, Codable, Equatable {
    let service: String
    let enabled: Bool
    let server: String
    let port: String

    var isRayline: Bool { server == "127.0.0.1" && port == String(VPNManager.socksPort) }
}

/// Keep all reads and writes in one transaction on a worker task. Tests supply
/// a fake networksetup command so they cannot touch the host's network settings.
struct SystemProxy {
    let run: ([String]) -> (Int32, String)

    static let live = SystemProxy { args in
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/usr/sbin/networksetup")
        process.arguments = args
        let pipe = Pipe()
        process.standardOutput = pipe
        process.standardError = pipe
        do {
            try process.run()
        } catch {
            return (-1, error.localizedDescription)
        }
        let data = pipe.fileHandleForReading.readDataToEndOfFile()
        process.waitUntilExit()
        return (process.terminationStatus, String(decoding: data, as: UTF8.self))
    }

    private func services() throws -> [String] {
        let (status, output) = run(["-listallnetworkservices"])
        let names = output.split(separator: "\n").map(String.init)
            .filter { !$0.hasPrefix("*") && !$0.hasPrefix("An asterisk (*)") }
        guard status == 0, !names.isEmpty else { throw ProxyReadError() }
        return names
    }

    private func snapshot(service: String) throws -> ProxySnapshot {
        let (status, output) = run(["-getsocksfirewallproxy", service])
        guard status == 0 else { throw ProxyReadError() }

        var fields: [String: String] = [:]
        for line in output.split(separator: "\n") {
            guard let colon = line.firstIndex(of: ":") else { continue }
            let key = String(line[..<colon])
            fields[key] = line[line.index(after: colon)...].trimmingCharacters(in: .whitespaces)
        }
        // networksetup cannot export a stored password for later restoration.
        guard let enabled = fields["Enabled"]?.lowercased(), ["yes", "no"].contains(enabled),
              let server = fields["Server"], let port = fields["Port"],
              ["0", "no"].contains(fields["Authenticated Proxy Enabled"]?.lowercased() ?? "0"),
              (enabled == "no" && server.isEmpty && (port.isEmpty || port == "0")) ||
                (!server.isEmpty && (1...65535).contains(Int(port) ?? 0)) else {
            throw ProxyReadError()
        }
        return ProxySnapshot(service: service, enabled: enabled == "yes", server: server, port: port)
    }

    func enable(retaining existing: [ProxySnapshot]?, store: ProxySnapshotStore) throws
        -> (snapshots: [ProxySnapshot], failures: [String]) {
        let previous = try existing ?? store.load()
        let names = try services()
        let fresh = try names.map { try snapshot(service: $0) }
        let snapshots = VPNManager.snapshotToRetain(existing: previous, freshlyTaken: fresh)
        // Persist before touching even the first service. A crash or failed
        // write must leave either the old settings or a usable recovery file.
        try store.save(snapshots)
        var failures: [String] = []
        for name in names {
            if run(["-setsocksfirewallproxy", name, "127.0.0.1", "\(VPNManager.socksPort)"]).0 != 0 ||
                run(["-setsocksfirewallproxystate", name, "on"]).0 != 0 {
                failures.append(name)
                break
            }
        }
        return (snapshots, failures)
    }

    func restore(_ snapshots: [ProxySnapshot], store: ProxySnapshotStore) throws -> [String] {
        var failures: [String] = []
        for saved in snapshots {
            guard let current = try? snapshot(service: saved.service) else {
                failures.append(saved.service)
                continue
            }
            // Respect a manual switch to another endpoint while Rayline was
            // running. Also tolerate retries after only the endpoint was restored.
            let sameEndpoint = current.server == saved.server && current.port == saved.port
            guard current != saved, current.isRayline || sameEndpoint else { continue }
            if !sameEndpoint && !saved.server.isEmpty {
                guard (1...65535).contains(Int(saved.port) ?? 0),
                      run(["-setsocksfirewallproxy", saved.service, saved.server, saved.port]).0 == 0 else {
                    failures.append(saved.service)
                    continue
                }
            }
            if (saved.enabled && saved.server.isEmpty) ||
                run(["-setsocksfirewallproxystate", saved.service, saved.enabled ? "on" : "off"]).0 != 0 {
                failures.append(saved.service)
            }
        }
        if failures.isEmpty { try store.clear() }
        return failures
    }

    func disableAll() throws -> [String] {
        try services().filter { run(["-setsocksfirewallproxystate", $0, "off"]).0 != 0 }
    }
}

private struct ProxyReadError: LocalizableError {
    let localizedMessage = LocalizedMessage(
        ru: "Не удалось прочитать настройки SOCKS для безопасного восстановления",
        en: "Cannot read restorable SOCKS settings"
    )
}
