using System;
using System.Text.RegularExpressions;

// Product identity, not a downloader: only exact supported seller hosts and product routes.
public static class FurnitureProductLinks
{
    static readonly Regex Ikea = new Regex(@"^/([a-z]{2})/[a-z]{2}/p/[^/]+-(s?\d{8})/?$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    static readonly Regex Ohou = new Regex(@"^/goods/(\d+)/?$", RegexOptions.CultureInvariant);
    // Catalog entries are for one option. Tracking and the retailer's details
    // section can accompany that option, but variant selectors identify another.
    static bool IsBundledOptionUri(Uri uri)
    {
        if (uri.Fragment.Length > 0 && !uri.Fragment.Equals("#details", StringComparison.OrdinalIgnoreCase)) return false;
        foreach (var pair in uri.Query.TrimStart('?').Split('&')) {
            if (pair.Length == 0) continue;
            int end = pair.IndexOf('=');
            string name = Uri.UnescapeDataString(end < 0 ? pair : pair.Substring(0, end));
            if (!name.StartsWith("utm_", StringComparison.OrdinalIgnoreCase) &&
                !name.Equals("gclid", StringComparison.OrdinalIgnoreCase) &&
                !name.Equals("fbclid", StringComparison.OrdinalIgnoreCase)) return false;
        }
        return true;
    }
    public static string Key(string input)
    {
        if (string.IsNullOrWhiteSpace(input) || input.Length > 4096 ||
            !Uri.TryCreate(input.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            !string.IsNullOrEmpty(uri.UserInfo) || !uri.IsDefaultPort || !IsBundledOptionUri(uri)) return null;
        var host = uri.IdnHost.ToLowerInvariant();
        if (host == "ikea.com" || host == "www.ikea.com") {
            var match = Ikea.Match(uri.AbsolutePath);
            return match.Success ? "ikea:" + match.Groups[1].Value.ToLowerInvariant() + ":" + match.Groups[2].Value.ToLowerInvariant() : null;
        }
        if (host == "store.ohou.se") {
            var match = Ohou.Match(uri.AbsolutePath);
            return match.Success ? "ohou:" + match.Groups[1].Value : null;
        }
        return null;
    }
}
