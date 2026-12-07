using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

// Unity's DevelopmentOnly HTTP setting handles the Android manifest.
// iOS also requires a local-network disclosure and, since iOS 17, local IP exceptions.
public sealed class DemoNetworkBuild : IPostprocessBuildWithReport
{
    const string Usage = "같은 Wi-Fi에 있는 데모 서버에서 도면을 분석하고 등록된 3D 가구를 불러옵니다.";
    const string MacUsage = "같은 Wi-Fi의 휴대폰에서 QR을 열고 이 Mac에 배치한 가구를 AR로 볼 수 있게 합니다.";
    static readonly string[] LocalRanges = { "127.0.0.0/8", "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "::1", "fe80::/10", "fc00::/7" };

    public int callbackOrder => 2000;
    public void OnPostprocessBuild(BuildReport report)
    {
        if (report.summary.platform == BuildTarget.StandaloneOSX) {
            string appPlist = Path.Combine(report.summary.outputPath, "Contents", "Info.plist");
            if (File.Exists(appPlist)) {
                var mac = XDocument.Load(appPlist);
                Set(mac.Root.Element("dict"), "NSLocalNetworkUsageDescription", new XElement("string", MacUsage));
                mac.Save(appPlist);
                BuildMacReview(report.summary.outputPath);
            }
            return;
        }
        if (report.summary.platform != BuildTarget.iOS) return;
        string path = Path.Combine(report.summary.outputPath, "Info.plist");
        var doc = XDocument.Load(path);
        ConfigurePlist(doc, (report.summary.options & BuildOptions.Development) != 0);
        doc.Save(path);
    }

    static void BuildMacReview(string bundle)
    {
        string tools = Path.GetFullPath(Path.Combine(UnityEngine.Application.dataPath, "../Tools"));
        string quotedBundle = "\"" + Path.GetFullPath(bundle).Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        var info = new ProcessStartInfo("/bin/sh", "build_buyer_mac_review.sh " + quotedBundle) {
            UseShellExecute = false, WorkingDirectory = tools, RedirectStandardError = true
        };
        using var compile = Process.Start(info);
        string errors = compile.StandardError.ReadToEnd();
        compile.WaitForExit();
        if (compile.ExitCode != 0) throw new BuildFailedException("Mac 사진 검토 화면 빌드 실패. " + errors);
    }

    static XElement Value(XElement dict, string key) =>
        dict.Elements("key").FirstOrDefault(k => k.Value == key)?.ElementsAfterSelf().FirstOrDefault();

    static void Set(XElement dict, string key, XElement value)
    {
        var old = Value(dict, key);
        if (old == null) dict.Add(new XElement("key", key), value);
        else old.ReplaceWith(value);
    }

    static void Remove(XElement dict, string key)
    {
        var keyElement = dict?.Elements("key").FirstOrDefault(k => k.Value == key);
        keyElement?.ElementsAfterSelf().FirstOrDefault()?.Remove();
        keyElement?.Remove();
    }

    static XElement Dictionary(XElement parent, string key)
    {
        var dict = Value(parent, key);
        if (dict?.Name == "dict") return dict;
        dict = new XElement("dict");
        Set(parent, key, dict);
        return dict;
    }

    internal static void ConfigurePlist(XDocument doc, bool development)
    {
        var root = doc.Root.Element("dict");
        if (!development) {
            // An append-to-existing Xcode export can retain this demo's plist additions.
            if (Value(root, "NSLocalNetworkUsageDescription")?.Value != Usage) return;
            Remove(root, "NSLocalNetworkUsageDescription");
            var previousAts = Value(root, "NSAppTransportSecurity");
            if (previousAts == null) return;
            Remove(previousAts, "NSAllowsLocalNetworking");
            var previousExceptions = Value(previousAts, "NSExceptionDomains");
            foreach (string range in LocalRanges) Remove(previousExceptions, range);
            return;
        }
        Set(root, "NSLocalNetworkUsageDescription", new XElement("string", Usage));
        var ats = Dictionary(root, "NSAppTransportSecurity");
        Set(ats, "NSAllowsArbitraryLoads", new XElement("false"));
        Set(ats, "NSAllowsLocalNetworking", new XElement("true"));
        var exceptions = Dictionary(ats, "NSExceptionDomains");
        foreach (string range in LocalRanges)
            Set(Dictionary(exceptions, range), "NSExceptionAllowsInsecureHTTPLoads", new XElement("true"));
    }
}
