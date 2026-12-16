import Foundation

struct SubscriptionSource: Codable, Identifiable, Equatable {
    var id: UUID = UUID()
    var name: String
    var url: String
    var createdAt: Date = Date()
    var lastRefreshedAt: Date?
    var lastSummary: String?
    var lastError: String?
}

struct SubscriptionRefreshResult: Equatable {
    let sourceId: UUID
    let sourceName: String
    let addedCount: Int
    let skippedDuplicateCount: Int
    let updatedCount: Int
    let removedCount: Int
    let failedCount: Int
    let fastestProfileName: String?
    let message: String

    init(
        sourceId: UUID,
        sourceName: String,
        addedCount: Int,
        skippedDuplicateCount: Int,
        updatedCount: Int = 0,
        removedCount: Int = 0,
        failedCount: Int,
        fastestProfileName: String?,
        message: String
    ) {
        self.sourceId = sourceId
        self.sourceName = sourceName
        self.addedCount = addedCount
        self.skippedDuplicateCount = skippedDuplicateCount
        self.updatedCount = updatedCount
        self.removedCount = removedCount
        self.failedCount = failedCount
        self.fastestProfileName = fastestProfileName
        self.message = message
    }
}

enum SubscriptionError: LocalizableError, Equatable {
    case invalidURL
    case proxyLinkNotSubscription
    case duplicateURL
    case sourceNotFound
    case refreshInProgress

    var localizedMessage: LocalizedMessage {
        switch self {
        case .invalidURL:
            return LocalizedMessage(ru: "Введите HTTP(S) ссылку подписки", en: "Enter an HTTP(S) subscription URL")
        case .proxyLinkNotSubscription:
            return LocalizedMessage(
                ru: "Это ссылка на профиль, а не подписка — вставьте её в поле импорта ниже",
                en: "This is a profile link, not a subscription — paste it into the import field below"
            )
        case .duplicateURL:
            return LocalizedMessage(ru: "Такая подписка уже добавлена", en: "This subscription is already added")
        case .sourceNotFound:
            return LocalizedMessage(ru: "Подписка не найдена", en: "Subscription not found")
        case .refreshInProgress:
            return LocalizedMessage(ru: "Подписка уже обновляется", en: "Subscription refresh in progress")
        }
    }
}

enum SubscriptionFetchError: LocalizableError, Equatable {
    case httpStatus(Int)
    case tooLarge
    case nonUTF8
    case noValidProfiles

    var localizedMessage: LocalizedMessage {
        switch self {
        case .httpStatus(let status):
            return LocalizedMessage(ru: "Подписка вернула HTTP \(status)", en: "Subscription returned HTTP \(status)")
        case .tooLarge:
            return LocalizedMessage(ru: "Подписка слишком большая", en: "Subscription is too large")
        case .nonUTF8:
            return LocalizedMessage(ru: "Подписка не похожа на текст UTF-8", en: "Subscription is not UTF-8 text")
        case .noValidProfiles:
            return LocalizedMessage(
                ru: "В подписке не найдено валидных профилей",
                en: "No valid profiles found in subscription"
            )
        }
    }
}

@MainActor
final class SubscriptionManager: ObservableObject {
    typealias Fetch = (URL) async throws -> String
    typealias MeasureLatency = @Sendable (ProxyConfig) async -> Int?

    static let defaultSubscriptionsDir = ProfileManager.defaultProfilesDir
    nonisolated static let defaultMaxConcurrentLatencyChecks = 8

    let subscriptionsDir: URL
    let subscriptionsFile: URL

    @Published var sources: [SubscriptionSource] = []
    @Published var lastError: String?

    @Published var autoRefreshEnabled: Bool = true {
        didSet { UserDefaults.standard.set(autoRefreshEnabled, forKey: Self.autoRefreshKey) }
    }

    static let autoRefreshKey = "autoRefreshSubscriptions"

    private let refreshPolicy: SubscriptionRefreshPolicy
    private var autoRefreshTimer: Timer?
    private var refreshing = Set<UUID>()

    convenience init() {
        self.init(subscriptionsDir: Self.defaultSubscriptionsDir)
    }

    init(
        subscriptionsDir: URL,
        refreshPolicy: SubscriptionRefreshPolicy = .default
    ) {
        self.subscriptionsDir = subscriptionsDir
        self.subscriptionsFile = subscriptionsDir.appendingPathComponent("subscriptions.json")
        self.refreshPolicy = refreshPolicy
        autoRefreshEnabled = UserDefaults.standard.object(forKey: Self.autoRefreshKey) as? Bool ?? true
        loadSources()
    }

    // MARK: - Automatic refresh

    /// Refreshes only the subscriptions whose contents are stale.
    ///
    /// Nothing happens when no subscriptions are configured, so a user who never
    /// added one never generates background traffic.
    @discardableResult
    func autoRefreshIfDue(
        profileManager: ProfileManager,
        now: Date = Date(),
        fetch: @escaping Fetch = SubscriptionContentFetcher.fetch
    ) async -> [SubscriptionRefreshResult] {
        guard autoRefreshEnabled else { return [] }
        let due = refreshPolicy.sourcesDue(sources, now: now)
        guard !due.isEmpty else { return [] }

        var results: [SubscriptionRefreshResult] = []
        for source in due {
            let result = await refresh(
                sourceId: source.id,
                profileManager: profileManager,
                fetch: fetch
            )
            results.append(result)
        }
        return results
    }

    /// Starts the periodic due-check. Safe to call again; the previous timer is
    /// replaced rather than stacked.
    func startAutoRefresh(profileManager: ProfileManager) {
        autoRefreshTimer?.invalidate()
        autoRefreshTimer = Timer.scheduledTimer(
            withTimeInterval: refreshPolicy.checkInterval,
            repeats: true
        ) { [weak self, weak profileManager] _ in
            Task { @MainActor in
                guard let self, let profileManager else { return }
                await self.autoRefreshIfDue(profileManager: profileManager)
            }
        }
        // Catch up immediately: the app may have been closed past a due time.
        Task { @MainActor [weak self, weak profileManager] in
            guard let self, let profileManager else { return }
            await self.autoRefreshIfDue(profileManager: profileManager)
        }
    }

    func stopAutoRefresh() {
        autoRefreshTimer?.invalidate()
        autoRefreshTimer = nil
    }

    @discardableResult
    func addSource(urlString: String, name: String) throws -> SubscriptionSource {
        let normalizedURL = try normalizeURL(urlString)
        guard !sources.contains(where: { $0.url == normalizedURL.absoluteString }) else {
            throw SubscriptionError.duplicateURL
        }

        let cleanName = name.trimmingCharacters(in: .whitespacesAndNewlines)
        let source = SubscriptionSource(
            name: cleanName.isEmpty ? defaultName(for: normalizedURL) : cleanName,
            url: normalizedURL.absoluteString
        )
        sources.append(source)
        saveSources()
        return source
    }

    func deleteSource(id: UUID) {
        sources.removeAll { $0.id == id }
        saveSources()
    }

    func deleteSource(id: UUID, profileManager: ProfileManager) {
        let sourceName = sources.first { $0.id == id }?.name
        profileManager.deleteProfiles(sourceId: id, sourceName: sourceName)
        deleteSource(id: id)
    }

    func refreshAll(
        profileManager: ProfileManager,
        fetch: @escaping Fetch = SubscriptionContentFetcher.fetch
    ) async -> [SubscriptionRefreshResult] {
        var results: [SubscriptionRefreshResult] = []
        for source in sources {
            let result = await refresh(sourceId: source.id, profileManager: profileManager, fetch: fetch)
            results.append(result)
        }
        return results
    }

    func refresh(
        sourceId: UUID,
        profileManager: ProfileManager,
        fetch: @escaping Fetch = SubscriptionContentFetcher.fetch,
        measureLatency: @escaping MeasureLatency = { profile in
            await SubscriptionLatencyMeasurer.measure(profile)
        }
    ) async -> SubscriptionRefreshResult {
        guard let idx = sources.firstIndex(where: { $0.id == sourceId }) else {
            return SubscriptionRefreshResult(
                sourceId: sourceId,
                sourceName: "",
                addedCount: 0,
                skippedDuplicateCount: 0,
                failedCount: 1,
                fastestProfileName: nil,
                message: SubscriptionError.sourceNotFound.localizedDescription
            )
        }

        let source = sources[idx]
        guard refreshing.insert(sourceId).inserted else {
            return SubscriptionRefreshResult(
                sourceId: sourceId, sourceName: source.name, addedCount: 0,
                skippedDuplicateCount: 0, failedCount: 1, fastestProfileName: nil,
                message: SubscriptionError.refreshInProgress.localizedDescription
            )
        }
        defer { refreshing.remove(sourceId) }
        guard let url = try? normalizeURL(source.url) else {
            return finishRefresh(
                sourceId: source.id,
                added: 0,
                skipped: 0,
                failed: 1,
                error: SubscriptionError.invalidURL.localizedDescription
            )
        }

        do {
            let text = try await fetch(url)
            // The user can delete the subscription while the provider is still
            // answering. Writing its profiles afterwards would resurrect them,
            // so the source has to still exist before the sync runs.
            guard sources.contains(where: { $0.id == source.id }) else {
                return finishRefresh(
                    sourceId: source.id,
                    added: 0,
                    skipped: 0,
                    failed: 1,
                    error: SubscriptionError.sourceNotFound.localizedDescription
                )
            }
            let parsed = ProfileImportParser.parse(text)
            var labeledProfiles = parsed.profiles
            for index in labeledProfiles.indices {
                labeledProfiles[index].sourceId = source.id
                labeledProfiles[index].sourceName = source.name
            }
            guard !labeledProfiles.isEmpty else {
                return finishRefresh(
                    sourceId: source.id,
                    added: 0,
                    skipped: 0,
                    failed: max(1, parsed.failureCount),
                    error: SubscriptionFetchError.noValidProfiles.localizedDescription
                )
            }

            let syncResult = profileManager.syncSubscriptionProfiles(
                labeledProfiles,
                sourceId: source.id,
                sourceName: source.name
            )
            // Refresh records latency and reports the fastest profile, but must
            // not change the user's active selection — that is reserved for the
            // explicit "select fastest" action (selectFastestProfile).
            let fastest = await measureFastestProfile(
                sourceId: source.id,
                profileManager: profileManager,
                measureLatency: measureLatency
            )
            let message = "Added: \(syncResult.addedCount), duplicates: \(syncResult.skippedDuplicateCount), updated: \(syncResult.updatedCount), removed: \(syncResult.removedCount), failed: \(parsed.failureCount)"
            return finishRefresh(
                sourceId: source.id,
                added: syncResult.addedCount,
                skipped: syncResult.skippedDuplicateCount,
                updated: syncResult.updatedCount,
                removed: syncResult.removedCount,
                failed: parsed.failureCount,
                fastestProfileName: fastest?.name,
                summary: message
            )
        } catch {
            return finishRefresh(
                sourceId: source.id,
                added: 0,
                skipped: 0,
                failed: 1,
                error: error.localizedDescription
            )
        }
    }

    private func finishRefresh(
        sourceId: UUID,
        added: Int,
        skipped: Int,
        updated: Int = 0,
        removed: Int = 0,
        failed: Int,
        fastestProfileName: String? = nil,
        summary: String? = nil,
        error: String? = nil
    ) -> SubscriptionRefreshResult {
        guard let idx = sources.firstIndex(where: { $0.id == sourceId }) else {
            return SubscriptionRefreshResult(
                sourceId: sourceId,
                sourceName: "",
                addedCount: added,
                skippedDuplicateCount: skipped,
                updatedCount: updated,
                removedCount: removed,
                failedCount: failed,
                fastestProfileName: fastestProfileName,
                message: error ?? summary ?? SubscriptionError.sourceNotFound.localizedDescription
            )
        }

        sources[idx].lastRefreshedAt = Date()
        sources[idx].lastSummary = summary
        sources[idx].lastError = error
        saveSources()

        return SubscriptionRefreshResult(
            sourceId: sources[idx].id,
            sourceName: sources[idx].name,
            addedCount: added,
            skippedDuplicateCount: skipped,
            updatedCount: updated,
            removedCount: removed,
            failedCount: failed,
            fastestProfileName: fastestProfileName,
            message: error ?? summary ?? ""
        )
    }

    private func measureProfiles(
        from profiles: [ProxyConfig],
        maxConcurrentLatencyChecks: Int = SubscriptionManager.defaultMaxConcurrentLatencyChecks,
        measureLatency: @escaping MeasureLatency
    ) async -> [ProfileLatencyMeasurement] {
        let limit = max(1, maxConcurrentLatencyChecks)
        var nextIndex = 0
        var inFlight = 0
        let measuredAt = Date()
        var measurements: [ProfileLatencyMeasurement] = []

        return await withTaskGroup(of: ProfileLatencyMeasurement.self) { group in
            func scheduleNext() {
                guard nextIndex < profiles.count else { return }
                let profile = profiles[nextIndex]
                nextIndex += 1
                inFlight += 1
                group.addTask {
                    let latency = await measureLatency(profile)
                    return ProfileLatencyMeasurement(
                        profileId: profile.id,
                        latencyMs: latency,
                        measuredAt: measuredAt
                    )
                }
            }

            for _ in 0..<min(limit, profiles.count) {
                scheduleNext()
            }

            while inFlight > 0, let measurement = await group.next() {
                inFlight -= 1
                measurements.append(measurement)
                scheduleNext()
            }

            return measurements
        }
    }

    /// Measures latency for every profile of a source, records the results, and
    /// returns the lowest-latency profile **without** changing the active
    /// selection. Used by refresh, which should report (but not impose) the
    /// fastest profile.
    func measureFastestProfile(
        sourceId: UUID,
        profileManager: ProfileManager,
        maxConcurrentLatencyChecks: Int = SubscriptionManager.defaultMaxConcurrentLatencyChecks,
        measureLatency: @escaping MeasureLatency = { profile in
            await SubscriptionLatencyMeasurer.measure(profile)
        }
    ) async -> ProxyConfig? {
        let sourceProfiles = profileManager.profiles.filter { $0.sourceId == sourceId }
        let measurements = await measureProfiles(
            from: sourceProfiles,
            maxConcurrentLatencyChecks: maxConcurrentLatencyChecks,
            measureLatency: measureLatency
        )
        profileManager.updateLatencyMeasurements(measurements)

        let successfulMeasurements = measurements.compactMap { measurement in
            measurement.latencyMs.map { (profileId: measurement.profileId, latencyMs: $0) }
        }
        guard let best = successfulMeasurements.min(by: { $0.latencyMs < $1.latencyMs }) else {
            return nil
        }
        return profileManager.profiles.first(where: { $0.id == best.profileId })
    }

    /// Measures latency and switches the active profile to the fastest one.
    /// Triggered only by the explicit "select fastest" user action.
    @discardableResult
    func selectFastestProfile(
        sourceId: UUID,
        profileManager: ProfileManager,
        maxConcurrentLatencyChecks: Int = SubscriptionManager.defaultMaxConcurrentLatencyChecks,
        measureLatency: @escaping MeasureLatency = { profile in
            await SubscriptionLatencyMeasurer.measure(profile)
        }
    ) async -> ProxyConfig? {
        guard let fastest = await measureFastestProfile(
            sourceId: sourceId,
            profileManager: profileManager,
            maxConcurrentLatencyChecks: maxConcurrentLatencyChecks,
            measureLatency: measureLatency
        ) else {
            return nil
        }
        profileManager.selectProfile(id: fastest.id)
        return fastest
    }

    /// Schemes that identify a single proxy profile rather than a subscription.
    /// Pasting one of these into the subscription field is an easy mistake: the
    /// two inputs sit next to each other, so the error needs to say where the
    /// link actually belongs instead of just rejecting it.
    private static let proxyLinkSchemes: Set<String> = ["vless", "vmess", "ss", "trojan"]

    /// Reads the scheme by hand rather than via `URL(string:)`, because proxy
    /// links can carry characters that make `URL` parsing return nil — in which
    /// case we would lose the very information needed to explain the mistake.
    private func schemePrefix(of raw: String) -> String? {
        guard let colon = raw.firstIndex(of: ":") else { return nil }
        let scheme = raw[raw.startIndex..<colon].lowercased()
        return scheme.isEmpty ? nil : scheme
    }

    private func normalizeURL(_ raw: String) throws -> URL {
        let trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)

        if let scheme = schemePrefix(of: trimmed),
           Self.proxyLinkSchemes.contains(scheme) {
            throw SubscriptionError.proxyLinkNotSubscription
        }

        // Reject multiple pasted links before Foundation can percent-encode
        // credentials from the next line into the subscription request.
        guard trimmed.rangeOfCharacter(from: .whitespacesAndNewlines) == nil,
              trimmed.rangeOfCharacter(from: .controlCharacters) == nil,
              !trimmed.contains("\\"),
              let url = URL(string: trimmed), url.host?.isEmpty == false,
              ["http", "https"].contains(url.scheme?.lowercased() ?? "") else {
            throw SubscriptionError.invalidURL
        }
        return url
    }

    private func defaultName(for url: URL) -> String {
        if let host = url.host, !host.isEmpty {
            return host
        }
        return "Subscription \(sources.count + 1)"
    }

    private func loadSources() {
        let fm = FileManager.default
        guard fm.fileExists(atPath: subscriptionsFile.path) else { return }
        do {
            let data = try Data(contentsOf: subscriptionsFile)
            sources = try JSONDecoder().decode([SubscriptionSource].self, from: data)
            lastError = nil
        } catch {
            let L = LanguageManager.shared
            lastError = L.t(
                "Не удалось загрузить подписки: \(error.localizedDescription)",
                "Failed to load subscriptions: \(error.localizedDescription)"
            )
            sources = []
        }
    }

    private func saveSources() {
        do {
            try SecureFile.write(JSONEncoder().encode(sources), to: subscriptionsFile)
            lastError = nil
        } catch {
            let L = LanguageManager.shared
            lastError = L.t(
                "Не удалось сохранить подписки: \(error.localizedDescription)",
                "Failed to save subscriptions: \(error.localizedDescription)"
            )
        }
    }
}

enum SubscriptionContentFetcher {
    static func fetch(from url: URL) async throws -> String {
        var request = URLRequest(url: url)
        request.cachePolicy = .reloadIgnoringLocalCacheData
        request.timeoutInterval = 20

        let session = URLSession(configuration: .ephemeral)
        defer { session.invalidateAndCancel() }
        let (bytes, response) = try await session.bytes(for: request)
        try validate(response)
        return try await read(bytes, limit: ProfileImportParser.maxInputBytes)
    }

    static func validate(_ response: URLResponse) throws {
        guard let http = response as? HTTPURLResponse else { throw URLError(.badServerResponse) }
        guard http.statusCode == 200 else {
            throw SubscriptionFetchError.httpStatus(http.statusCode)
        }
        guard http.value(forHTTPHeaderField: "Content-Range") == nil else { throw URLError(.badServerResponse) }
        guard response.expectedContentLength <= Int64(ProfileImportParser.maxInputBytes) else {
            throw SubscriptionFetchError.tooLarge
        }
    }

    static func read<Bytes: AsyncSequence>(_ bytes: Bytes, limit: Int) async throws -> String
    where Bytes.Element == UInt8 {
        var data = Data()
        for try await byte in bytes {
            guard data.count < limit else { throw SubscriptionFetchError.tooLarge }
            data.append(byte)
        }
        guard let text = String(data: data, encoding: .utf8) else {
            throw SubscriptionFetchError.nonUTF8
        }
        return text
    }
}

enum SubscriptionLatencyMeasurer {
    static func measure(_ profile: ProxyConfig) async -> Int? {
        await TCPProbe.measure(host: profile.server, port: profile.port, timeout: 2.0)
    }
}
