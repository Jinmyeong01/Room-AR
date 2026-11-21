using System;
using System.Text.RegularExpressions;

// Product identity, not a downloader: only exact supported seller hosts and product routes.
public static class FurnitureProductLinks
{
    static readonly Regex Ikea = new Regex(@"^/[a-z]{2}/[a-z]{2}/p/[^/]+-(s?\d{8})/?$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    static readonly Regex Ohou = new Regex(@"^/goods/(\d+)/?$", RegexOptions.CultureInvariant);
    public static string Key(string input)
    {
        if (string.IsNullOrWhiteSpace(input) || input.Length > 4096 ||
            !Uri.TryCreate(input.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            !string.IsNullOrEmpty(uri.UserInfo) || !uri.IsDefaultPort) return null;
        var host = uri.IdnHost.ToLowerInvariant();
        if (host == "ikea.com" || host == "www.ikea.com") {
            var match = Ikea.Match(uri.AbsolutePath);
            return match.Success ? "ikea:" + match.Groups[1].Value.ToLowerInvariant() : null;
        }
        if (host == "store.ohou.se") {
            var match = Ohou.Match(uri.AbsolutePath);
            return match.Success ? "ohou:" + match.Groups[1].Value : null;
        }
        return null;
    }
}
