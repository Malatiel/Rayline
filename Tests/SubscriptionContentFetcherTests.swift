import XCTest
@testable import RaylineCore

final class SubscriptionContentFetcherTests: XCTestCase {
    private func stream(_ bytes: [UInt8]) -> AsyncStream<UInt8> {
        AsyncStream { continuation in
            for byte in bytes { continuation.yield(byte) }
            continuation.finish()
        }
    }

    func testLimitCountsBytesAndAllowsExactSize() async throws {
        let data = Array("аб".utf8)
        let result = try await SubscriptionContentFetcher.read(stream(data), limit: 4)
        XCTAssertEqual(result, "аб")
        do {
            _ = try await SubscriptionContentFetcher.read(stream(data), limit: 3)
            XCTFail("An oversized response must be rejected before decoding")
        } catch {
            XCTAssertEqual(error as? SubscriptionFetchError, .tooLarge)
        }
    }

    func testInvalidUTF8IsRejectedWithinLimit() async {
        do {
            _ = try await SubscriptionContentFetcher.read(stream([0xff]), limit: 1)
            XCTFail("Expected invalid UTF-8")
        } catch {
            XCTAssertEqual(error as? SubscriptionFetchError, .nonUTF8)
        }
    }
}
