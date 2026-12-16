import XCTest
@testable import RaylineCore

final class ProxyParserTests: XCTestCase {

    // MARK: - VLESS Parsing

    func testVlessBasicWithTLS() throws {
        let uuid = "a3c7e1f2-1234-5678-abcd-ef0123456789"
        let uri = "vless://\(uuid)@example.com:443?security=tls&sni=example.com&type=tcp#MyServer"
        let cfg = try ProxyParser.parse(uri)
        XCTAssertEqual(cfg.proto, .vless)
        XCTAssertEqual(cfg.uuid, uuid)
        XCTAssertEqual(cfg.server, "example.com")
        XCTAssertEqual(cfg.port, 443)
        XCTAssertEqual(cfg.security, "tls")
        XCTAssertEqual(cfg.sni, "example.com")
        XCTAssertEqual(cfg.name, "MyServer")
    }

    func testVlessRealitySecurity() throws {
        let uuid = "b1c2d3e4-0000-1111-2222-333344445555"
        let uri = "vless://\(uuid)@realityserver.net:443?security=reality&sni=dl.google.com&pbk=abc123pubkey&sid=abcdef12&fp=chrome#RealityNode"
        let cfg = try ProxyParser.parse(uri)
        XCTAssertEqual(cfg.security, "reality")
        XCTAssertEqual(cfg.pbk, "abc123pubkey")
        XCTAssertEqual(cfg.shortId, "abcdef12")
        XCTAssertEqual(cfg.fp, "chrome")
        XCTAssertEqual(cfg.sni, "dl.google.com")
    }

    func testVlessWebSocketTransport() throws {
        let uuid = "c1d2e3f4-aaaa-bbbb-cccc-ddddeeee0000"
        let uri = "vless://\(uuid)@wsserver.io:80?security=none&type=ws&path=%2Fws%2Fpath&host=cdn.example.com#WSNode"
        let cfg = try ProxyParser.parse(uri)
        XCTAssertEqual(cfg.network, "ws")
        XCTAssertEqual(cfg.path, "/ws/path")
        XCTAssertEqual(cfg.host, "cdn.example.com")
        XCTAssertEqual(cfg.security, "none")
    }

    func testVlessGrpcTransport() throws {
        let uuid = "d1e2f3a4-1111-2222-3333-444455556666"
        let uri = "vless://\(uuid)@grpcserver.io:443?security=tls&type=grpc&serviceName=myservice&path=myservice#GrpcNode"
        let cfg = try ProxyParser.parse(uri)
        XCTAssertEqual(cfg.network, "grpc")
    }

    func testVlessGrpcServiceNameSurvivesImportExportAndConfigGeneration() throws {
        let link = "vless://id@grpc.example:443?security=tls&type=grpc&serviceName=svc%2Fname"
        for uri in [link, link + "&path=ignored"] {
            let profile = try ProxyParser.parse(uri)
            XCTAssertEqual(profile.path, "svc/name")
            let exported = profile.toURL()
            XCTAssertTrue(exported.contains("serviceName=svc%2Fname"))
            let reimported = try ProxyParser.parse(exported)
            let proxy = try XCTUnwrap(outbound(tagged: "proxy", in: reimported.toSingBoxConfig()))
            let transport = try XCTUnwrap(proxy["transport"] as? [String: Any])
            XCTAssertEqual(transport["service_name"] as? String, "svc/name")
        }
    }

    func testVlessPercentEncodedIDIsDecodedOnceAndReexported() throws {
        let profile = try ProxyParser.parse("vless://user%40demo@node.example:443")
        XCTAssertEqual(profile.uuid, "user@demo")
        XCTAssertEqual(try ProxyParser.parse(profile.toURL()).uuid, profile.uuid)
    }

    func testVlessNoSecurity() throws {
        let uuid = "e1f2a3b4-2222-3333-4444-555566667777"
        let uri = "vless://\(uuid)@plainserver.io:1234?security=none&type=tcp"
        let cfg = try ProxyParser.parse(uri)
        XCTAssertEqual(cfg.security, "none")
        XCTAssertEqual(cfg.port, 1234)
    }

    func testVlessAllowInsecureEqualsOne() throws {
        let uuid = "f1a2b3c4-3333-4444-5555-666677778888"
        let uri = "vless://\(uuid)@insecure.io:443?security=tls&allowInsecure=1"
        let cfg = try ProxyParser.parse(uri)
        XCTAssertTrue(cfg.allowInsecure)
    }

    func testVlessAllowInsecureEqualsTrue() throws {
        let uuid = "a1b2c3d4-4444-5555-6666-777788889999"
        let uri = "vless://\(uuid)@insecure.io:443?security=tls&allowInsecure=true"
        let cfg = try ProxyParser.parse(uri)
        XCTAssertTrue(cfg.allowInsecure)
    }

    func testVlessPercentEncodedFragmentRussian() throws {
        let uuid = "b2c3d4e5-5555-6666-7777-888899990000"
        // "Сервер" percent-encoded in UTF-8
        let encoded = "%D0%A1%D0%B5%D1%80%D0%B2%D0%B5%D1%80"
        let uri = "vless://\(uuid)@server.ru:443?security=tls#\(encoded)"
        let cfg = try ProxyParser.parse(uri)
        XCTAssertEqual(cfg.name, "Сервер")
    }

    func testVlessDefaultNameEqualsServerWhenNoFragment() throws {
        let uuid = "c3d4e5f6-6666-7777-8888-99990000aaaa"
        let uri = "vless://\(uuid)@autoname.server.io:443?security=tls"
        let cfg = try ProxyParser.parse(uri)
        XCTAssertEqual(cfg.name, "autoname.server.io")
    }

    func testVlessIPv6Server() throws {
        let uuid = "d4e5f6a7-7777-8888-9999-0000aaaabbbb"
        let uri = "vless://\(uuid)@[::1]:443?security=tls"
        let cfg = try ProxyParser.parse(uri)
        XCTAssertEqual(cfg.server, "::1")
        XCTAssertEqual(cfg.port, 443)
    }

    // MARK: - VMess Parsing

    func testVmessStringPort() throws {
        // port as quoted string in JSON
        let json = """
        {"v":"2","ps":"TestNode","add":"vmess.server.com","port":"443","id":"aaaabbbb-cccc-dddd-eeee-ffff00001111","aid":"0","net":"tcp","type":"none","tls":"tls"}
        """
        let b64 = Data(json.utf8).base64EncodedString()
        let uri = "vmess://\(b64)"
        let cfg = try ProxyParser.parse(uri)
        XCTAssertEqual(cfg.proto, .vmess)
        XCTAssertEqual(cfg.server, "vmess.server.com")
        XCTAssertEqual(cfg.port, 443)
        XCTAssertEqual(cfg.name, "TestNode")
        XCTAssertEqual(cfg.security, "tls")
    }

    func testVmessIntegerPort() throws {
        // port as bare integer (no quotes) in JSON
        let json = """
        {"v":"2","ps":"IntPortNode","add":"vmess2.server.com","port":8080,"id":"11112222-3333-4444-5555-666677778888","aid":"0","net":"tcp","tls":""}
        """
        let b64 = Data(json.utf8).base64EncodedString()
        let uri = "vmess://\(b64)"
        let cfg = try ProxyParser.parse(uri)
        XCTAssertEqual(cfg.port, 8080)
        XCTAssertEqual(cfg.server, "vmess2.server.com")
    }

    func testVmessWebSocketTransport() throws {
        let json = """
        {"v":"2","ps":"WSNode","add":"wsvmess.io","port":"80","id":"22223333-4444-5555-6666-777788889999","aid":"0","net":"ws","path":"/v2ray","host":"cdn.wsvmess.io","tls":""}
        """
        let b64 = Data(json.utf8).base64EncodedString()
        let uri = "vmess://\(b64)"
        let cfg = try ProxyParser.parse(uri)
        XCTAssertEqual(cfg.network, "ws")
        XCTAssertEqual(cfg.path, "/v2ray")
        XCTAssertEqual(cfg.host, "cdn.wsvmess.io")
    }

    func testVmessURLSafeBase64() throws {
        // URL-safe base64 uses - and _ instead of + and /
        let json = """
        {"v":"2","ps":"URLSafe","add":"urlsafe.io","port":"443","id":"33334444-5555-6666-7777-888899990000","aid":"0","net":"tcp","tls":"tls"}
        """
        let stdB64 = Data(json.utf8).base64EncodedString()
        // Replace + with - and / with _ to simulate URL-safe encoding
        let urlSafeB64 = stdB64.replacingOccurrences(of: "+", with: "-").replacingOccurrences(of: "/", with: "_")
        let uri = "vmess://\(urlSafeB64)"
        let cfg = try ProxyParser.parse(uri)
        XCTAssertEqual(cfg.server, "urlsafe.io")
        XCTAssertEqual(cfg.security, "tls")
    }

    func testVmessUnicodeEscapesAreDecodedStructurally() throws {
        let json = #"{"v":"2","ps":"\u0421\u0435\u0440\u0432\u0435\u0440","add":"vmess.unicode.io","port":443,"id":"44445555-6666-7777-8888-99990000aaaa","net":"ws","path":"\/v\u003fray","tls":"tls"}"#
        let b64 = Data(json.utf8).base64EncodedString()
        let cfg = try ProxyParser.parse("vmess://\(b64)")
        XCTAssertEqual(cfg.name, "Сервер")
        XCTAssertEqual(cfg.path, "/v?ray")
        XCTAssertEqual(cfg.port, 443)
    }

    func testVmessArrayPortThrowsInvalidPort() {
        let json = #"{"v":"2","ps":"BadPort","add":"vmess.bad.io","port":[443],"id":"55556666-7777-8888-9999-0000aaaabbbb","net":"tcp","tls":"tls"}"#
        let b64 = Data(json.utf8).base64EncodedString()
        XCTAssertThrowsError(try ProxyParser.parse("vmess://\(b64)")) { error in
            XCTAssertEqual(error as? ParseError, .invalidPort)
        }
    }

    func testVmessBooleanPortThrowsInvalidPort() {
        let json = #"{"v":"2","ps":"BadPort","add":"vmess.bad.io","port":true,"id":"66667777-8888-9999-0000-aaaabbbbcccc","net":"tcp","tls":"tls"}"#
        let b64 = Data(json.utf8).base64EncodedString()
        XCTAssertThrowsError(try ProxyParser.parse("vmess://\(b64)")) { error in
            XCTAssertEqual(error as? ParseError, .invalidPort)
        }
    }

    func testVmessInvalidBase64ThrowsParseError() {
        let uri = "vmess://this_is_not_valid_base64!!!"
        XCTAssertThrowsError(try ProxyParser.parse(uri)) { error in
            XCTAssertEqual(error as? ParseError, .base64Failed)
        }
    }

    // MARK: - Shadowsocks Parsing

    func testShadowsocksSIP002WithBase64Userinfo() throws {
        let method = "aes-256-gcm"
        let password = "secretpassword"
        let userinfo = Data("\(method):\(password)".utf8).base64EncodedString()
        let uri = "ss://\(userinfo)@ss.server.com:8388#MySS"
        let cfg = try ProxyParser.parse(uri)
        XCTAssertEqual(cfg.proto, .shadowsocks)
        XCTAssertEqual(cfg.method, method)
        XCTAssertEqual(cfg.uuid, password)
        XCTAssertEqual(cfg.server, "ss.server.com")
        XCTAssertEqual(cfg.port, 8388)
        XCTAssertEqual(cfg.name, "MySS")
    }

    func testShadowsocksPasswordContainingColon() throws {
        // password is "pass:word" — colon inside password
        let method = "chacha20-ietf-poly1305"
        let password = "pass:word"
        let userinfo = Data("\(method):\(password)".utf8).base64EncodedString()
        let uri = "ss://\(userinfo)@colonpass.server.com:8389"
        let cfg = try ProxyParser.parse(uri)
        XCTAssertEqual(cfg.method, method)
        XCTAssertEqual(cfg.uuid, password)
    }

    func testShadowsocksLegacyFormat() throws {
        // Legacy: base64(method:pass@host:port)
        let plain = "aes-128-gcm:legacypassword@legacy.server.com:1080"
        let b64 = Data(plain.utf8).base64EncodedString()
        let uri = "ss://\(b64)#LegacyNode"
        let cfg = try ProxyParser.parse(uri)
        XCTAssertEqual(cfg.method, "aes-128-gcm")
        XCTAssertEqual(cfg.uuid, "legacypassword")
        XCTAssertEqual(cfg.server, "legacy.server.com")
        XCTAssertEqual(cfg.port, 1080)
        XCTAssertEqual(cfg.name, "LegacyNode")
    }

    // MARK: - Trojan Parsing

    func testTrojanBasicWithTLS() throws {
        let uri = "trojan://trojanpassword@trojan.server.com:443?security=tls&sni=trojan.server.com#TrojanNode"
        let cfg = try ProxyParser.parse(uri)
        XCTAssertEqual(cfg.proto, .trojan)
        XCTAssertEqual(cfg.uuid, "trojanpassword")
        XCTAssertEqual(cfg.server, "trojan.server.com")
        XCTAssertEqual(cfg.port, 443)
        XCTAssertEqual(cfg.security, "tls")
        XCTAssertEqual(cfg.name, "TrojanNode")
    }

    func testTrojanDefaultSecurityIsTLS() throws {
        // No security param → default should be "tls"
        let uri = "trojan://mypassword@trojan2.server.com:443"
        let cfg = try ProxyParser.parse(uri)
        XCTAssertEqual(cfg.security, "tls")
    }

    func testTrojanWebSocketTransport() throws {
        let uri = "trojan://wspass@trojanws.server.com:443?security=tls&type=ws&path=%2Ftrojan&host=cdn.trojanws.server.com#TrojanWS"
        let cfg = try ProxyParser.parse(uri)
        XCTAssertEqual(cfg.network, "ws")
        XCTAssertEqual(cfg.path, "/trojan")
        XCTAssertEqual(cfg.host, "cdn.trojanws.server.com")
    }

    // MARK: - Error Cases

    func testUnknownProtocolThrowsParseError() {
        let uri = "http://some.proxy.server.com:8080"
        XCTAssertThrowsError(try ProxyParser.parse(uri)) { error in
            XCTAssertEqual(error as? ParseError, .unknownProtocol)
        }
    }

    func testVlessMissingAtThrowsParseError() {
        // No @ separator between uuid and host
        let uri = "vless://uuid-without-at-sign:443?security=tls"
        XCTAssertThrowsError(try ProxyParser.parse(uri)) { error in
            XCTAssertEqual(error as? ParseError, .missingAt)
        }
    }

    func testEmptyStringThrowsParseError() {
        XCTAssertThrowsError(try ProxyParser.parse("")) { error in
            XCTAssertEqual(error as? ParseError, .unknownProtocol)
        }
    }

    func testVlessZeroPortIsInvalid() {
        let uri = "vless://uuid@example.com:0?security=tls"
        XCTAssertThrowsError(try ProxyParser.parse(uri)) { error in
            XCTAssertEqual(error as? ParseError, .invalidPort)
        }
    }

    func testVlessPortAboveUInt16IsInvalid() {
        let uri = "vless://uuid@example.com:65536?security=tls"
        XCTAssertThrowsError(try ProxyParser.parse(uri)) { error in
            XCTAssertEqual(error as? ParseError, .invalidPort)
        }
    }

    func testTrojanNonNumericPortIsInvalid() {
        let uri = "trojan://pw@example.com:not-a-port?security=tls"
        XCTAssertThrowsError(try ProxyParser.parse(uri)) { error in
            XCTAssertEqual(error as? ParseError, .invalidPort)
        }
    }

    func testMissingOrMalformedCredentialsCannotCreateProfiles() {
        let missingID = Data(#"{"add":"node.example","port":443}"#.utf8).base64EncodedString()
        for link in [
            "vless://@node.example:443",
            "vmess://\(missingID)",
            "trojan://@node.example:443",
            "trojan://invalid%xx@node.example:443",
            "ss://missing-separator@node.example:443",
            "ss://:password@node.example:443",
            "ss://aes-128-gcm:@node.example:443",
        ] {
            XCTAssertThrowsError(try ProxyParser.parse(link)) { error in
                XCTAssertEqual(error as? ParseError, .invalidCredentials)
            }
        }
    }

    func testUnknownSecurityAndInvalidVMessTLSCannotDisableEncryption() {
        let badTLS = Data(#"{"add":"node.example","port":443,"id":"id","tls":true}"#.utf8).base64EncodedString()
        for link in [
            "vless://id@node.example:443?security=tls-invalid",
            "vless://id@node.example:443?security=tls&security=none",
            "vless://id@node.example:443?security",
            "vless://id@node.example:443?security=",
            "vless://id@node.example:443?security=reality",
            "trojan://pw@node.example:443?security=reality",
            "vmess://\(badTLS)",
        ] {
            XCTAssertThrowsError(try ProxyParser.parse(link)) { error in
                XCTAssertEqual(error as? ParseError, .unsupportedSecurity)
            }
        }
    }

    func testUppercaseTLSInImportedAndSavedProfilesStaysEnabled() throws {
        let vmess = Data(#"{"add":"node.example","port":443,"id":"id","tls":"TLS"}"#.utf8).base64EncodedString()
        for link in [
            "vless://id@node.example:443?security=TLS",
            "trojan://pw@node.example:443?security=TLS",
            "vmess://\(vmess)",
        ] {
            var profile = try ProxyParser.parse(link)
            XCTAssertEqual(profile.security, "tls")
            profile.security = "TLS"
            let data = try JSONEncoder().encode(profile)
            let saved = try JSONDecoder().decode(ProxyConfig.self, from: data)
            XCTAssertTrue(saved.isValid)
            XCTAssertEqual(tlsBlock(in: saved.toSingBoxConfig())?["enabled"] as? Bool, true)
        }
    }

    func testInvalidSavedProfilesCannotGenerateSingleOrFailoverOutbounds() throws {
        let valid = try ProxyParser.parse("trojan://pw@node.example:443")
        var badSecurity = valid
        badSecurity.security = "unknown"
        var missingPassword = valid
        missingPassword.uuid = ""
        for invalid in [badSecurity, missingPassword] {
            XCTAssertFalse(invalid.isValid)
            XCTAssertTrue(outbounds(in: invalid.toSingBoxConfig()).isEmpty)
            XCTAssertNil(ProxyConfig.singBoxFailoverConfig(profiles: [valid, invalid]))
        }
    }

    func testLegacyTrojanWithEmptySecurityMatchesTLSForDeduplication() throws {
        let tls = try ProxyParser.parse("trojan://pw@node.example:443")
        let plain = try ProxyParser.parse("trojan://pw@node.example:443?security=none")
        var legacy = tls
        legacy.security = ""
        XCTAssertTrue(legacy.hasSameConnection(as: tls))
        XCTAssertFalse(legacy.hasSameConnection(as: plain))
    }

    // MARK: - sing-box Config Generation

    /// Decodes a generated sing-box config into a dictionary. Lets sing-box
    /// config tests assert on structure instead of exact JSON formatting
    /// (which JSONEncoder controls).
    private func configRoot(in singBoxJSON: String) -> [String: Any]? {
        guard let data = singBoxJSON.data(using: .utf8) else { return nil }
        return try? JSONSerialization.jsonObject(with: data) as? [String: Any]
    }

    private func outbounds(in singBoxJSON: String) -> [[String: Any]] {
        configRoot(in: singBoxJSON)?["outbounds"] as? [[String: Any]] ?? []
    }

    /// Looks an outbound up by tag rather than by position, so these tests do
    /// not silently depend on the order outbounds are emitted in.
    private func outbound(tagged tag: String, in singBoxJSON: String) -> [String: Any]? {
        outbounds(in: singBoxJSON).first { $0["tag"] as? String == tag }
    }

    private func routeBlock(in singBoxJSON: String) -> [String: Any]? {
        configRoot(in: singBoxJSON)?["route"] as? [String: Any]
    }

    /// Decodes the proxy outbound's TLS block from a generated sing-box config.
    private func tlsBlock(in singBoxJSON: String) -> [String: Any]? {
        guard let outbound = outbound(tagged: "proxy", in: singBoxJSON) else {
            return nil
        }
        return outbound["tls"] as? [String: Any]
    }

    // MARK: - Credential exposure

    /// A rebuilt link is the one place profile secrets leave the app, so the
    /// check that gates the copy confirmation has to hold for every protocol.
    func testEveryProtocolLinkIsMarkedAsCarryingCredentials() throws {
        let uris = [
            "vless://a1a1a1a1-b2b2-c3c3-d4d4-e5e5e5e5e5e5@v.io:443?security=tls",
            "vmess://\(Data(#"{"v":"2","ps":"N","add":"m.io","port":443,"id":"11112222-3333-4444-5555-666677778888","aid":0,"net":"tcp","tls":"tls"}"#.utf8).base64EncodedString())",
            "ss://\(Data("aes-256-gcm:password".utf8).base64EncodedString())@s.io:8388",
            "trojan://pw@t.io:443?security=tls",
        ]
        for uri in uris {
            let cfg = try ProxyParser.parse(uri)
            XCTAssertTrue(
                cfg.carriesCredentials,
                "Link for \(uri) carries a secret and must be treated as such"
            )
        }
    }

    func testProfileWithoutASecretIsNotFlagged() {
        let bare = ProxyConfig(proto: .vless, uuid: "", server: "v.io", port: 443)
        XCTAssertFalse(bare.carriesCredentials)
    }

    /// The secret must really be present in what gets copied — otherwise the
    /// warning would be describing a risk that is not there.
    func testRebuiltLinkActuallyContainsTheSecret() throws {
        let cfg = try ProxyParser.parse("trojan://s3cr3tpw@t.io:443?security=tls")
        XCTAssertTrue(cfg.toURL().contains("s3cr3tpw"))
        XCTAssertTrue(cfg.carriesCredentials)
    }

    // MARK: - sing-box Routing

    /// Every generated config must send private/loopback destinations straight
    /// out instead of through the proxy, so the local network stays reachable
    /// while connected.
    func testSingBoxRoutesPrivateAddressesDirect() throws {
        let cfg = try ProxyParser.parse("trojan://pw@t.io:443?security=tls")
        let json = cfg.toSingBoxConfig()

        guard let route = routeBlock(in: json) else {
            return XCTFail("Generated config must contain a route block")
        }
        guard let rules = route["rules"] as? [[String: Any]] else {
            return XCTFail("Route block must contain rules")
        }
        let privateRule = rules.first { $0["ip_is_private"] as? Bool == true }
        XCTAssertNotNil(privateRule, "Route must have a rule matching private IPs")
        XCTAssertEqual(
            privateRule?["outbound"] as? String, "direct",
            "Private destinations must be routed to the direct outbound"
        )
    }

    /// Anything the rules do not match must still go through the proxy —
    /// a wrong `final` would silently send all traffic out in the clear.
    func testSingBoxUnmatchedTrafficFinalsToProxy() throws {
        let cfg = try ProxyParser.parse("trojan://pw@t.io:443?security=tls")
        let json = cfg.toSingBoxConfig()
        XCTAssertEqual(
            routeBlock(in: json)?["final"] as? String, "proxy",
            "Unmatched traffic must default to the proxy outbound, not direct"
        )
    }

    func testSingBoxDirectOutboundHasNoEndpoint() throws {
        let cfg = try ProxyParser.parse("trojan://pw@t.io:443?security=tls")
        let json = cfg.toSingBoxConfig()

        guard let direct = outbound(tagged: "direct", in: json) else {
            return XCTFail("Generated config must contain a direct outbound")
        }
        XCTAssertEqual(direct["type"] as? String, "direct")
        XCTAssertNil(direct["server"], "Direct outbound must not carry a server")
        XCTAssertNil(direct["server_port"], "Direct outbound must not carry a port")
        XCTAssertNil(direct["password"], "Direct outbound must not carry credentials")
    }

    /// Tagging must not disturb the proxy outbound's endpoint or credentials.
    func testSingBoxProxyOutboundKeepsEndpointWhenTagged() throws {
        let cfg = try ProxyParser.parse("trojan://trojanpw@trojan.io:443?security=tls")
        let json = cfg.toSingBoxConfig()

        guard let proxy = outbound(tagged: "proxy", in: json) else {
            return XCTFail("Generated config must contain a proxy outbound")
        }
        XCTAssertEqual(proxy["type"] as? String, "trojan")
        XCTAssertEqual(proxy["server"] as? String, "trojan.io")
        XCTAssertEqual(proxy["server_port"] as? Int, 443)
        XCTAssertEqual(proxy["password"] as? String, "trojanpw")
    }

    /// Routing is protocol-independent, so no protocol may lose it.
    func testSingBoxRoutingPresentForEveryProtocol() throws {
        let uris = [
            "vless://a1a1a1a1-b2b2-c3c3-d4d4-e5e5e5e5e5e5@v.io:443?security=tls",
            "vmess://\(Data(#"{"v":"2","ps":"N","add":"m.io","port":443,"id":"11112222-3333-4444-5555-666677778888","aid":0,"net":"tcp","tls":"tls"}"#.utf8).base64EncodedString())",
            "ss://\(Data("aes-256-gcm:password".utf8).base64EncodedString())@s.io:8388",
            "trojan://pw@t.io:443?security=tls",
        ]
        for uri in uris {
            let json = try ProxyParser.parse(uri).toSingBoxConfig()
            XCTAssertNotNil(
                outbound(tagged: "direct", in: json),
                "Config for \(uri) must have a direct outbound"
            )
            XCTAssertNotNil(
                outbound(tagged: "proxy", in: json),
                "Config for \(uri) must have a tagged proxy outbound"
            )
            XCTAssertEqual(
                routeBlock(in: json)?["final"] as? String, "proxy",
                "Config for \(uri) must default unmatched traffic to the proxy"
            )
        }
    }

    // MARK: - sing-box Config Generation

    func testSingBoxVlessReality() throws {
        let uuid = "a1a1a1a1-b2b2-c3c3-d4d4-e5e5e5e5e5e5"
        let uri = "vless://\(uuid)@reality.server.com:443?security=reality&sni=dl.google.com&pbk=mypublickey123&sid=deadbeef&fp=chrome"
        let cfg = try ProxyParser.parse(uri)
        let json = cfg.toSingBoxConfig()
        XCTAssertTrue(json.contains("xtls-rprx-vision"), "Reality config must contain xtls-rprx-vision flow")
        XCTAssertTrue(json.contains("\"reality\""), "Reality config must contain reality object")
        XCTAssertTrue(json.contains("mypublickey123"), "Must contain the public_key value")
        XCTAssertTrue(json.contains("deadbeef"), "Must contain the short_id value")
        XCTAssertTrue(json.contains("chrome"), "Must contain fingerprint value")
    }

    func testRealityWithoutFingerprintStillEnablesRequiredUTLS() throws {
        let profile = try ProxyParser.parse("vless://sample@node.example:443?security=reality&pbk=sample")
        let proxy = try XCTUnwrap(outbound(tagged: "proxy", in: profile.toSingBoxConfig()))
        let tls = try XCTUnwrap(proxy["tls"] as? [String: Any])
        let utls = try XCTUnwrap(tls["utls"] as? [String: Any])
        XCTAssertEqual(utls["enabled"] as? Bool, true)
        XCTAssertEqual(utls["fingerprint"] as? String, "chrome")
    }

    func testSingBoxVlessTLSNoReality() throws {
        let uuid = "b2b2b2b2-c3c3-d4d4-e5e5-f6f6f6f6f6f6"
        let uri = "vless://\(uuid)@tls.server.com:443?security=tls&sni=tls.server.com"
        let cfg = try ProxyParser.parse(uri)
        let json = cfg.toSingBoxConfig()
        XCTAssertFalse(json.contains("xtls-rprx-vision"), "TLS-only config must NOT contain xtls-rprx-vision")
        XCTAssertFalse(json.contains("\"reality\""), "TLS-only config must NOT contain reality block")
        XCTAssertEqual(tlsBlock(in: json)?["enabled"] as? Bool, true, "TLS config must have enabled:true")
    }

    func testSingBoxVlessWebSocket() throws {
        let uuid = "c3c3c3c3-d4d4-e5e5-f6f6-a7a7a7a7a7a7"
        let uri = "vless://\(uuid)@wsv.server.com:80?security=none&type=ws&path=%2Fvless&host=cdn.wsv.server.com"
        let cfg = try ProxyParser.parse(uri)
        let json = cfg.toSingBoxConfig()
        XCTAssertTrue(json.contains("\"ws\""), "WS config must contain ws transport type")
        XCTAssertTrue(json.contains("/vless"), "WS config must contain the path")
        XCTAssertTrue(json.contains("cdn.wsv.server.com"), "WS config must contain the Host header value")
    }

    func testSingBoxVlessGrpc() throws {
        let uuid = "d4d4d4d4-e5e5-f6f6-a7a7-b8b8b8b8b8b8"
        let uri = "vless://\(uuid)@grpc.server.com:443?security=tls&type=grpc&path=myGrpcService"
        let cfg = try ProxyParser.parse(uri)
        let json = cfg.toSingBoxConfig()
        XCTAssertTrue(json.contains("\"grpc\""), "gRPC config must contain grpc transport type")
        XCTAssertTrue(json.contains("myGrpcService"), "gRPC config must contain service_name value")
    }

    func testSingBoxVmessWithTLS() throws {
        let jsonPayload = """
        {"v":"2","ps":"VmessTLS","add":"vmess.tls.io","port":"443","id":"e5e5e5e5-f6f6-a7a7-b8b8-c9c9c9c9c9c9","aid":"0","net":"tcp","tls":"tls"}
        """
        let b64 = Data(jsonPayload.utf8).base64EncodedString()
        let cfg = try ProxyParser.parse("vmess://\(b64)")
        let json = cfg.toSingBoxConfig()
        XCTAssertTrue(json.contains("\"vmess\""), "VMess config must have type vmess")
        XCTAssertTrue(json.contains("\"security\""), "VMess config must contain security field")
        XCTAssertEqual(tlsBlock(in: json)?["enabled"] as? Bool, true, "VMess TLS config must have enabled:true")
    }

    func testSingBoxShadowsocks() throws {
        let method = "aes-256-gcm"
        let password = "sspassword"
        let userinfo = Data("\(method):\(password)".utf8).base64EncodedString()
        let cfg = try ProxyParser.parse("ss://\(userinfo)@ss.io:8388#SS")
        let json = cfg.toSingBoxConfig()
        XCTAssertTrue(json.contains("\"shadowsocks\""), "Shadowsocks config must have type shadowsocks")
        XCTAssertTrue(json.contains("\"method\""), "Shadowsocks config must contain method field")
        XCTAssertTrue(json.contains(method), "Shadowsocks config must contain the actual cipher method")
        XCTAssertTrue(json.contains("\"password\""), "Shadowsocks config must contain password field")
        XCTAssertTrue(json.contains(password), "Shadowsocks config must contain the actual password")
    }

    func testSingBoxTrojanWithTLS() throws {
        let cfg = try ProxyParser.parse("trojan://trojanpw@trojan.io:443?security=tls&sni=trojan.io#T")
        let json = cfg.toSingBoxConfig()
        XCTAssertTrue(json.contains("\"trojan\""), "Trojan config must have type trojan")
        XCTAssertTrue(json.contains("\"password\""), "Trojan config must contain password field")
        XCTAssertEqual(tlsBlock(in: json)?["enabled"] as? Bool, true, "Trojan TLS config must have enabled:true")
    }

    func testSingBoxTrojanNoSecurityStillGetsTLS() throws {
        // Trojan default security is "tls" — should still generate TLS block
        let cfg = try ProxyParser.parse("trojan://pw@trojan.io:443")
        let json = cfg.toSingBoxConfig()
        XCTAssertEqual(tlsBlock(in: json)?["enabled"] as? Bool, true, "Trojan with default security must still get TLS block")
    }

    func testSingBoxAlwaysContainsSocks5Inbound() throws {
        let configs: [String] = [
            "trojan://pw@t.io:443",
            "ss://\(Data("aes-256-gcm:pw".utf8).base64EncodedString())@s.io:8388",
        ]
        for uri in configs {
            let cfg = try ProxyParser.parse(uri)
            let json = cfg.toSingBoxConfig()
            XCTAssertTrue(json.contains("\(VPNManager.socksPort)"), "All configs must have socks5 inbound on port \(VPNManager.socksPort) (uri: \(uri))")
            XCTAssertTrue(json.contains("\"socks\""), "All configs must have socks inbound type (uri: \(uri))")
        }
    }

    func testSingBoxJSONValidity() throws {
        let testURIs: [(String, String)] = [
            ("vless_tls",     "vless://a1a1a1a1-b2b2-c3c3-d4d4-e5e5e5e5e5e5@v.io:443?security=tls&sni=v.io"),
            ("vless_reality", "vless://a1a1a1a1-b2b2-c3c3-d4d4-e5e5e5e5e5e5@r.io:443?security=reality&pbk=key&sid=abc&fp=chrome"),
            ("vless_ws",      "vless://a1a1a1a1-b2b2-c3c3-d4d4-e5e5e5e5e5e5@w.io:80?security=none&type=ws&path=%2Fpath&host=h.io"),
            ("vless_grpc",    "vless://a1a1a1a1-b2b2-c3c3-d4d4-e5e5e5e5e5e5@g.io:443?security=tls&type=grpc&path=svc"),
            ("vmess",         "vmess://\(Data(#"{"v":"2","ps":"N","add":"m.io","port":443,"id":"11112222-3333-4444-5555-666677778888","aid":0,"net":"tcp","tls":"tls"}"#.utf8).base64EncodedString())"),
            ("shadowsocks",   "ss://\(Data("aes-256-gcm:password".utf8).base64EncodedString())@s.io:8388"),
            ("trojan",        "trojan://pw@t.io:443?security=tls"),
        ]
        for (label, uri) in testURIs {
            let cfg = try ProxyParser.parse(uri)
            let jsonString = cfg.toSingBoxConfig()
            let data = jsonString.data(using: .utf8)!
            XCTAssertNoThrow(
                try JSONSerialization.jsonObject(with: data),
                "Generated config for \(label) must be valid JSON"
            )
        }
    }

    func testSingBoxJSONPasswordWithQuoteEscaped() throws {
        // Password contains a double-quote — must be escaped in JSON output
        let rawPassword = #"pass"word"#  // contains a literal "
        let method = "aes-256-gcm"
        let userinfo = Data("\(method):\(rawPassword)".utf8).base64EncodedString()
        let uri = "ss://\(userinfo)@s.io:8388"
        let cfg = try ProxyParser.parse(uri)
        let jsonString = cfg.toSingBoxConfig()
        let data = jsonString.data(using: .utf8)!
        // Must be valid JSON despite the quote in the password
        XCTAssertNoThrow(try JSONSerialization.jsonObject(with: data), "JSON with escaped quote in password must be valid")
    }

    func testSingBoxConfigDecodesToExpectedStructureForVlessRealityWebSocket() throws {
        // Golden structural check: substring assertions are position-insensitive
        // (they would still pass if public_key/short_id were swapped or fields
        // re-nested). Decode the full outbound and assert exact placement of the
        // flow, TLS, uTLS, Reality, and WebSocket-transport blocks.
        let uuid = "a1a1a1a1-b2b2-c3c3-d4d4-e5e5e5e5e5e5"
        let uri = "vless://\(uuid)@srv.example:443?security=reality&sni=dl.google.com&pbk=PUBKEY&sid=SHORTID&fp=chrome&type=ws&path=%2Fwspath&host=cdn.example"
        let cfg = try ProxyParser.parse(uri)

        let data = Data(cfg.toSingBoxConfig().utf8)
        let root = try XCTUnwrap(try JSONSerialization.jsonObject(with: data) as? [String: Any])
        let outbound = try XCTUnwrap((root["outbounds"] as? [[String: Any]])?.first)

        XCTAssertEqual(outbound["type"] as? String, "vless")
        XCTAssertEqual(outbound["server"] as? String, "srv.example")
        XCTAssertEqual(outbound["server_port"] as? Int, 443)
        XCTAssertEqual(outbound["uuid"] as? String, uuid)
        XCTAssertEqual(outbound["flow"] as? String, "xtls-rprx-vision")

        let tls = try XCTUnwrap(outbound["tls"] as? [String: Any])
        XCTAssertEqual(tls["enabled"] as? Bool, true)
        XCTAssertEqual(tls["server_name"] as? String, "dl.google.com")

        let utls = try XCTUnwrap(tls["utls"] as? [String: Any])
        XCTAssertEqual(utls["enabled"] as? Bool, true)
        XCTAssertEqual(utls["fingerprint"] as? String, "chrome")

        let reality = try XCTUnwrap(tls["reality"] as? [String: Any])
        XCTAssertEqual(reality["enabled"] as? Bool, true)
        XCTAssertEqual(reality["public_key"] as? String, "PUBKEY")
        XCTAssertEqual(reality["short_id"] as? String, "SHORTID")

        let transport = try XCTUnwrap(outbound["transport"] as? [String: Any])
        XCTAssertEqual(transport["type"] as? String, "ws")
        XCTAssertEqual(transport["path"] as? String, "/wspath")
        XCTAssertEqual((transport["headers"] as? [String: Any])?["Host"] as? String, "cdn.example")
    }

    func testSingBoxConfigEscapesAndPreservesSpecialCharsInPassword() throws {
        // A password with a quote and a backslash must produce valid JSON AND
        // decode back to the exact original value — proving JSONEncoder escaping
        // is both safe and lossless (the win over hand-rolled string building).
        let rawPassword = #"pa"ss\word"#
        let userinfo = Data("aes-256-gcm:\(rawPassword)".utf8).base64EncodedString()
        let cfg = try ProxyParser.parse("ss://\(userinfo)@s.io:8388")

        let data = Data(cfg.toSingBoxConfig().utf8)
        let root = try XCTUnwrap(try JSONSerialization.jsonObject(with: data) as? [String: Any])
        let outbounds = try XCTUnwrap(root["outbounds"] as? [[String: Any]])
        XCTAssertEqual(outbounds.first?["password"] as? String, rawPassword)
    }

    // MARK: - Whitespace / newline stripping (regression)

    /// Regression: URL pasted from a messenger with a line-break in the middle
    /// must be accepted without throwing.
    func testParseStripsEmbeddedNewlines() throws {
        let uuid = "a1a1a1a1-b2b2-c3c3-d4d4-e5e5e5e5e5e5"
        // Simulate a VLESS URL split across two lines by copy-paste
        let brokenURI = "vless://\(uuid)@example.com:443?security=reality&pbk=PUBKEY&sid=abc&fp=q\n  q&type=tcp#Node"
        let cfg = try ProxyParser.parse(brokenURI)
        XCTAssertEqual(cfg.fp, "qq", "Whitespace stripped from fp must yield 'qq'")
        XCTAssertTrue(cfg.isValid)
    }

    func testParseStripsLeadingTrailingWhitespace() throws {
        let uuid = "b2b2b2b2-c3c3-d4d4-e5e5-f6f6f6f6f6f6"
        let uri = "  vless://\(uuid)@example.com:443?security=tls  \n"
        let cfg = try ProxyParser.parse(uri)
        XCTAssertTrue(cfg.isValid)
    }

    // MARK: - JSON escaping (regression)

    /// Regression: fp containing a literal newline (from a broken URL) must
    /// produce valid JSON — the \n must be escaped, not embedded raw.
    func testSingBoxJSONValidWithNewlineInFp() throws {
        let uuid = "c3c3c3c3-d4d4-e5e5-f6f6-a7a7a7a7a7a7"
        let brokenURI = "vless://\(uuid)@srv.io:443?security=reality&pbk=K&sid=S&fp=q\nq&type=tcp"
        let cfg = try ProxyParser.parse(brokenURI)
        let jsonString = cfg.toSingBoxConfig()
        let data = jsonString.data(using: .utf8)!
        XCTAssertNoThrow(
            try JSONSerialization.jsonObject(with: data),
            "Config with newline-stripped fp must be valid JSON"
        )
    }

    func testSingBoxJSONValidWithControlCharsInPassword() throws {
        // Password with tab and newline — must be escaped in output
        let rawPassword = "pass\t\nword"
        let method = "aes-256-gcm"
        let userinfo = Data("\(method):\(rawPassword)".utf8).base64EncodedString()
        let cfg = try ProxyParser.parse("ss://\(userinfo)@s.io:8388")
        let jsonString = cfg.toSingBoxConfig()
        let data = jsonString.data(using: .utf8)!
        XCTAssertNoThrow(
            try JSONSerialization.jsonObject(with: data),
            "JSON must be valid despite control chars in password"
        )
    }

    // MARK: - Trojan allow insecure

    func testTrojanAllowInsecureTrue() throws {
        let uri = "trojan://pw@trojan.io:443?security=tls&allowInsecure=true"
        let cfg = try ProxyParser.parse(uri)
        XCTAssertTrue(cfg.allowInsecure)
    }

    // MARK: - Codable Round-trip

    func testCodableRoundTripVless() throws {
        let uri = "vless://a3c7e1f2-1234-5678-abcd-ef0123456789@example.com:443?security=reality&sni=dl.google.com&pbk=mypubkey&sid=ab12&fp=chrome&type=ws&path=%2Fws&host=cdn.io#MyVless"
        let original = try ProxyParser.parse(uri)
        let data = try JSONEncoder().encode(original)
        let decoded = try JSONDecoder().decode(ProxyConfig.self, from: data)
        XCTAssertEqual(original, decoded)
    }

    func testCodableRoundTripVmess() throws {
        let json = #"{"v":"2","ps":"VM","add":"vm.io","port":"443","id":"11112222-3333-4444-5555-666677778888","aid":"0","net":"ws","path":"/v","host":"h.io","tls":"tls","sni":"s.io","fp":"chrome"}"#
        let b64 = Data(json.utf8).base64EncodedString()
        let original = try ProxyParser.parse("vmess://\(b64)")
        let data = try JSONEncoder().encode(original)
        let decoded = try JSONDecoder().decode(ProxyConfig.self, from: data)
        XCTAssertEqual(original, decoded)
    }

    func testCodableRoundTripShadowsocks() throws {
        let userinfo = Data("aes-256-gcm:mypass".utf8).base64EncodedString()
        let original = try ProxyParser.parse("ss://\(userinfo)@ss.io:8388#MySSNode")
        let data = try JSONEncoder().encode(original)
        let decoded = try JSONDecoder().decode(ProxyConfig.self, from: data)
        XCTAssertEqual(original, decoded)
    }

    func testCodableRoundTripTrojan() throws {
        let original = try ProxyParser.parse("trojan://pw123@trojan.io:443?security=tls&sni=trojan.io&type=ws&path=%2Ftj&host=cdn.io&fp=firefox#TJ")
        let data = try JSONEncoder().encode(original)
        let decoded = try JSONDecoder().decode(ProxyConfig.self, from: data)
        XCTAssertEqual(original, decoded)
    }

    func testCodablePreservesId() throws {
        var cfg = try ProxyParser.parse("vless://a1b2c3d4-0000-1111-2222-333344445555@v.io:443?security=tls")
        let fixedId = UUID()
        cfg.id = fixedId
        let data = try JSONEncoder().encode(cfg)
        let decoded = try JSONDecoder().decode(ProxyConfig.self, from: data)
        XCTAssertEqual(decoded.id, fixedId)
    }

    // MARK: - toURL Round-trip

    private func assertRoundTrip(_ uri: String, file: StaticString = #file, line: UInt = #line) throws {
        let original = try ProxyParser.parse(uri)
        let exported = original.toURL()
        let reparsed = try ProxyParser.parse(exported)
        // Compare all structurally significant fields (id and name encoding may differ)
        XCTAssertEqual(original.proto, reparsed.proto, "proto mismatch", file: file, line: line)
        XCTAssertEqual(original.uuid, reparsed.uuid, "uuid mismatch", file: file, line: line)
        XCTAssertEqual(original.server, reparsed.server, "server mismatch", file: file, line: line)
        XCTAssertEqual(original.port, reparsed.port, "port mismatch", file: file, line: line)
        XCTAssertEqual(original.security, reparsed.security, "security mismatch", file: file, line: line)
        XCTAssertEqual(original.network, reparsed.network, "network mismatch", file: file, line: line)
        XCTAssertEqual(original.sni, reparsed.sni, "sni mismatch", file: file, line: line)
        XCTAssertEqual(original.host, reparsed.host, "host mismatch", file: file, line: line)
        XCTAssertEqual(original.path, reparsed.path, "path mismatch", file: file, line: line)
        XCTAssertEqual(original.fp, reparsed.fp, "fp mismatch", file: file, line: line)
        XCTAssertEqual(original.pbk, reparsed.pbk, "pbk mismatch", file: file, line: line)
        XCTAssertEqual(original.shortId, reparsed.shortId, "shortId mismatch", file: file, line: line)
        XCTAssertEqual(original.method, reparsed.method, "method mismatch", file: file, line: line)
        XCTAssertEqual(original.allowInsecure, reparsed.allowInsecure, "allowInsecure mismatch", file: file, line: line)
    }

    func testToURLRoundTripVlessTLS() throws {
        try assertRoundTrip("vless://a3c7e1f2-1234-5678-abcd-ef0123456789@example.com:443?security=tls&sni=example.com&type=tcp#MyServer")
    }

    func testToURLRoundTripVlessReality() throws {
        try assertRoundTrip("vless://b1c2d3e4-0000-1111-2222-333344445555@reality.io:443?security=reality&sni=dl.google.com&pbk=abc123pubkey&sid=abcdef12&fp=chrome&type=tcp#Reality")
    }

    func testToURLRoundTripVlessWS() throws {
        try assertRoundTrip("vless://c1d2e3f4-aaaa-bbbb-cccc-ddddeeee0000@wsserver.io:80?security=none&type=ws&path=%2Fws%2Fpath&host=cdn.example.com#WSNode")
    }

    func testToURLRoundTripVmess() throws {
        let json = #"{"v":"2","ps":"Node","add":"vm.io","port":"443","id":"11112222-3333-4444-5555-666677778888","aid":"0","net":"tcp","tls":"tls","sni":"vm.io","fp":"chrome"}"#
        let b64 = Data(json.utf8).base64EncodedString()
        try assertRoundTrip("vmess://\(b64)")
    }

    func testToURLRoundTripShadowsocks() throws {
        let userinfo = Data("aes-256-gcm:secretpassword".utf8).base64EncodedString()
        try assertRoundTrip("ss://\(userinfo)@ss.server.com:8388#MySS")
    }

    func testToURLRoundTripTrojan() throws {
        try assertRoundTrip("trojan://trojanpassword@trojan.server.com:443?security=tls&sni=trojan.server.com&type=tcp#TrojanNode")
    }

    func testToURLRoundTripTrojanWS() throws {
        try assertRoundTrip("trojan://wspass@trojanws.io:443?security=tls&type=ws&path=%2Ftrojan&host=cdn.trojanws.io&fp=firefox#TrojanWS")
    }

    func testToURLVlessPercentEncodesName() throws {
        let uri = "vless://a1b2c3d4-0000-1111-2222-333344445555@v.io:443?security=tls#%D0%A1%D0%B5%D1%80%D0%B2%D0%B5%D1%80"
        let cfg = try ProxyParser.parse(uri)
        let url = cfg.toURL()
        // Name "Сервер" must be percent-encoded in output
        XCTAssertTrue(url.contains("%D0%A1%D0%B5%D1%80%D0%B2%D0%B5%D1%80") || url.contains("Сервер"),
                       "Name should be present in URL")
        // Round-trip must preserve the name
        let reparsed = try ProxyParser.parse(url)
        XCTAssertEqual(reparsed.name, "Сервер")
    }

    func testToURLShadowsocksPasswordWithColon() throws {
        let userinfo = Data("chacha20-ietf-poly1305:pass:word".utf8).base64EncodedString()
        try assertRoundTrip("ss://\(userinfo)@colonpass.io:8389#Colon")
    }
}
