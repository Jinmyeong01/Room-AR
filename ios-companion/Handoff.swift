import Foundation

enum HandoffError: LocalizedError {
    case link, response(Int), size, redirect
    var errorDescription: String? {
        switch self {
        case .link: return "같은 Wi-Fi에서 Mac이 표시한 배치 QR의 http 주소를 입력해 주세요."
        case .response(404): return "배치 링크가 만료됐습니다. Mac에서 새 QR을 열어 주세요."
        case .response(let code): return "가구를 가져오지 못했습니다 (HTTP \(code))."
        case .size: return "휴대폰에서 열 수 있는 크기를 초과했습니다. 배치 가구 수를 줄여 주세요."
        case .redirect: return "선택한 Mac의 배치 주소를 확인해 주세요."
        }
    }
}

struct HandoffLink {
    let base: URL
    init(_ input: String) throws {
        var raw = input.trimmingCharacters(in: .whitespacesAndNewlines)
        guard raw.utf8.count <= 2048 else { throw HandoffError.link }
        if let wrapper = URLComponents(string: raw), wrapper.scheme == "roomar-layout" {
            guard wrapper.host == "open", wrapper.user == nil, wrapper.password == nil, wrapper.port == nil,
                  wrapper.path.isEmpty, wrapper.fragment == nil, let query = wrapper.queryItems,
                  query.count == 1, query[0].name == "url", let value = query[0].value
            else { throw HandoffError.link }
            raw = value
        }
        guard let url = URLComponents(string: raw), url.scheme == "http", let host = url.host,
              url.user == nil, url.password == nil, let port = url.port, (1...65535).contains(port),
              url.query == nil, url.fragment == nil else { throw HandoffError.link }
        let pieces = host.split(separator: ".", omittingEmptySubsequences: false)
        let octets = pieces.compactMap { UInt8($0) }
        guard octets.count == 4, pieces.count == 4, octets.map(String.init).joined(separator: ".") == host,
              octets[0] == 10 || (octets[0] == 192 && octets[1] == 168) ||
                (octets[0] == 172 && (16...31).contains(octets[1])) else { throw HandoffError.link }
        let path = url.percentEncodedPath
        let expression = "^/ar/[a-zA-Z0-9_-]{32}/?$"
        guard path.range(of: expression, options: .regularExpression) != nil,
              let baseURL = URL(string: "http://\(host):\(port)" + (path.hasSuffix("/") ? path : path+"/"))
        else { throw HandoffError.link }
        base = baseURL
    }
}

// No redirects, cookies, cache or proxy are needed for the explicit private IPv4 address.
private final class SameOriginDownload: NSObject, URLSessionTaskDelegate {
    func urlSession(_ session: URLSession, task: URLSessionTask,
                    willPerformHTTPRedirection response: HTTPURLResponse, newRequest request: URLRequest,
                    completionHandler: @escaping (URLRequest?) -> Void) { completionHandler(nil) }
}

enum Handoff {
    static func read(_ link: HandoffLink) async throws -> LayoutScene {
        let config = URLSessionConfiguration.ephemeral
        config.timeoutIntervalForRequest = 12
        config.timeoutIntervalForResource = 45
        config.httpShouldSetCookies = false
        config.connectionProxyDictionary = [:]
        let session = URLSession(configuration: config, delegate: SameOriginDownload(), delegateQueue: nil)
        defer { session.invalidateAndCancel() }
        async let details = fetch("details.json", limit: 4 * 1024 * 1024, base: link.base, session: session)
        async let mesh = fetch("mesh.rmv", limit: 12 + 12 * 1_500_000, base: link.base, session: session)
        let payload = try await (details, mesh)
        try Task.checkCancellation()
        return try LayoutScene(details: payload.0, mesh: payload.1)
    }

    private static func fetch(_ file: String, limit: Int, base: URL, session: URLSession) async throws -> Data {
        let url = base.appendingPathComponent(file)
        let (stream, response) = try await session.bytes(from: url)
        guard let http = response as? HTTPURLResponse, http.url == url else { throw HandoffError.redirect }
        guard http.statusCode == 200 else { throw HandoffError.response(http.statusCode) }
        guard http.expectedContentLength <= Int64(limit) else { throw HandoffError.size }
        var data = [UInt8]()
        if http.expectedContentLength > 0 { data.reserveCapacity(Int(http.expectedContentLength)) }
        for try await byte in stream {
            guard data.count < limit else { throw HandoffError.size }
            data.append(byte)
        }
        return Data(data)
    }
}
