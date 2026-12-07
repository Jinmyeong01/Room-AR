import Foundation

@main
enum LinkChecks {
    static func main() throws {
        let token = "abcdefghijklmnopABCDEFGHIJKLMNOP"
        func url(_ host: String) -> String { "http://" + host + ":8765/ar/" + token }
        let original = url("192.168.1.212")
        let hosts = ["192.168.0.1","10.254.1.180","172.16.0.1","172.31.255.254"]
        for host in hosts {
            let value = url(host)
            let link = try HandoffLink(value)
            precondition(link.base.absoluteString == value + "/")
        }
        var wrapper = URLComponents()
        wrapper.scheme = "roomar-layout"; wrapper.host = "open"
        wrapper.queryItems = [URLQueryItem(name: "url", value: original + "/")]
        let wrapped = try HandoffLink(wrapper.string!)
        precondition(wrapped.base.absoluteString == original + "/")
        let bad = [
            url("172.15.1.1"), url("172.32.0.1"), url("169.254.0.1"), url("127.0.0.1"),
            url("example.org"), url("192.168.000.1"), url("192.168.0.1.example.org"),
            url("10.1.2.3@8.8.8.8"), url("foo@10.1.2.3"), url("[::1]"),
            original + "?q=1", original + "#bad", original + "/details.json", original + "/../",
            original.replacingOccurrences(of: ":8765", with: ""), original.replacingOccurrences(of: ":8765", with: ":65536"),
            original.replacingOccurrences(of: "http:", with: "https:"), original + "X",
            wrapper.string! + "&url=x", "roomar-layout://elsewhere?url=" + original,
            original.replacingOccurrences(of: "/ar/", with: "/%61r/"),
            String(repeating: " ", count: 1) + url("github.com")
        ]
        for value in bad {
            guard (try? HandoffLink(value)) == nil else { fatalError("Accepted invalid handoff link") }
        }
        let mask: [UInt8] = Array(repeating: 0xff, count: 8) + Array(repeating: 0, count: 8)
        let global: [UInt8] = [0x20, 0x01, 0x0d, 0xb8, 0, 0, 0, 0] + Array(repeating: 0, count: 8)
        let uniqueLocal: [UInt8] = [0xfd, 0xab] + Array(repeating: 0, count: 14)
        func onLAN(_ target: [UInt8]) -> Bool {
            [global, uniqueLocal].contains { LANIPv6.sameSubnet(target, local: $0, mask: mask) }
        }
        let ipv6 = ["[2001:db8::9876]", "[fdab::1234]"]
        for host in ipv6 {
            let value = url(host)
            let direct = try HandoffLink(value, isOnLAN: onLAN)
            wrapper.queryItems = [URLQueryItem(name: "url", value: value)]
            let wrapped = try HandoffLink(wrapper.string!, isOnLAN: onLAN)
            precondition(direct.base.absoluteString == value + "/" && wrapped.base == direct.base)
        }
        let offLAN = ["[2001:db8:0:1::1]", "[2606:4700:4700::1111]", "[fdab:1::1]"]
        for host in offLAN {
            precondition((try? HandoffLink(url(host), isOnLAN: onLAN)) == nil)
        }
        let invalid = ["[::]", "[::1]", "[fe80::abcd%25en0]", "[ff02::1]", "[::ffff:10.0.0.1]", "[64:ff9b::c000:201]"]
        for host in invalid {
            precondition((try? HandoffLink(url(host), isOnLAN: { _ in true })) == nil)
        }
        precondition(!LANIPv6.sameSubnet(global, local: global, mask: Array(repeating: 0, count: 16)))
        print("Handoff links: \(hosts.count + bad.count + 2 + ipv6.count * 2 + offLAN.count + invalid.count) passed")
    }
}
