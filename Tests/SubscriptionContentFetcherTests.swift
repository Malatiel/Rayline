import XCTest
@testable import RaylineCore

final class SubscriptionContentFetcherTests: XCTestCase {
    func testPartialHTTPResponseCannotReplaceAnEntireSubscription() throws {
        let url = try XCTUnwrap(URL(string: "https://provider.example/source"))
        let partial: [(Int, [String: String])] = [(206, [:]), (200, ["Content-Range": "bytes 0-9/100"])]
        for (code, fields) in partial {
            let response = try XCTUnwrap(HTTPURLResponse(
                url: url, statusCode: code, httpVersion: nil, headerFields: fields
            ))
            XCTAssertThrowsError(try SubscriptionContentFetcher.validate(response))
        }
        let complete = try XCTUnwrap(HTTPURLResponse(
            url: url, statusCode: 200, httpVersion: nil, headerFields: nil
        ))
        XCTAssertNoThrow(try SubscriptionContentFetcher.validate(complete))
    }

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
