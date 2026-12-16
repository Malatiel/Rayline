import Foundation
import Darwin

struct ProxySnapshotStore: Sendable {
    let fileURL: URL

    static let `default` = ProxySnapshotStore(
        fileURL: VPNManager.installDir.appendingPathComponent("proxy-state.json")
    )

    func save(_ snapshots: [ProxySnapshot]) throws {
        try SecureFile.write(JSONEncoder().encode(snapshots), to: fileURL)
    }

    func load() throws -> [ProxySnapshot] {
        do {
            let data = try Data(contentsOf: fileURL)
            return try JSONDecoder().decode([ProxySnapshot].self, from: data)
        } catch let error as CocoaError where error.code == .fileReadNoSuchFile {
            return []
        }
    }

    func clear() throws {
        if unlink(fileURL.path) != 0 && errno != ENOENT {
            throw CocoaError(.fileWriteUnknown)
        }
    }
}

struct StaleSingBoxProcess: Equatable {
    let pid: Int32
    let started: String
    let commandLine: String

    init?(line: String) {
        // ps fields: pid, ppid, five lstart fields, then the full command.
        let fields = line.split(maxSplits: 7, whereSeparator: \.isWhitespace)
        guard fields.count == 8, let pid = Int32(fields[0]), pid > 1,
              fields[1] == "1" else { return nil }
        self.pid = pid
        started = fields[2...6].joined(separator: " ")
        commandLine = String(fields[7].drop(while: \.isWhitespace))
    }
}

enum StaleSingBoxPolicy {
    static func shouldTerminate(commandLine: String, configPath: String, executablePath: String) -> Bool {
        guard executablePath.hasPrefix("/"), configPath.hasPrefix("/") else { return false }
        return commandLine == "\(executablePath) run -c \(configPath)"
    }
}

struct StaleSingBoxCleaner {
    let configPath: String
    let executablePath: String

    func terminateStaleProcesses() -> [StaleSingBoxProcess] {
        listProcesses().filter { process in
            guard process.pid != getpid(),
                  StaleSingBoxPolicy.shouldTerminate(commandLine: process.commandLine,
                                                    configPath: configPath,
                                                    executablePath: executablePath) else { return false }
            // Revalidate ownership, orphan status, start time and command just
            // before signalling. A PID alone can already refer to a new process.
            guard listProcesses().contains(process) else { return false }
            return Darwin.kill(process.pid, SIGTERM) == 0
        }
    }

    private func listProcesses() -> [StaleSingBoxProcess] {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/bin/ps")
        process.arguments = ["-xww", "-U", String(getuid()), "-o", "pid=,ppid=,lstart=,command="]
        process.environment = ["LC_TIME": "C", "LC_CTYPE": "UTF-8"]

        let pipe = Pipe()
        process.standardOutput = pipe
        process.standardError = FileHandle.nullDevice

        do {
            try process.run()
        } catch {
            return []
        }
        let data = pipe.fileHandleForReading.readDataToEndOfFile()
        process.waitUntilExit()
        guard process.terminationStatus == 0 else { return [] }
        return String(decoding: data, as: UTF8.self).split(separator: "\n")
            .compactMap { StaleSingBoxProcess(line: String($0)) }
    }
}
