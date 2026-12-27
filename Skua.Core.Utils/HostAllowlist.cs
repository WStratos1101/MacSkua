// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.

using System.Collections.Concurrent;
using System.Net;
using System.Text.RegularExpressions;

namespace Skua.Core.Utils;

public static partial class HostAllowlist
{
    private static readonly string[] _exactHosts =
    {
        "aq.com",
        "aqworlds.com",
        "battleon.com",
        "artix.com",
        "www.artix.com",
        "github.com",
        "api.github.com",
        "codeload.github.com",
        "aqwwiki.wikidot.com",
        "127.0.0.1",
        "localhost",
        "::1"
    };

    private static readonly string[] _suffixHosts =
    {
        ".aq.com",
        ".aqworlds.com",
        ".artix.com",
        ".battleon.com",
        ".githubusercontent.com"
    };

    private static readonly ConcurrentDictionary<string, byte> _dynamicAllowedHosts = new(StringComparer.OrdinalIgnoreCase);

    public static void AllowHost(string? host)
    {
        string normalized = NormalizeHost(host);
        if (!string.IsNullOrEmpty(normalized))
            _dynamicAllowedHosts.TryAdd(normalized, 0);
    }

    public static void AllowUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return;
        if (Uri.TryCreate(url.Trim(), UriKind.Absolute, out Uri? uri) && !string.IsNullOrWhiteSpace(uri.Host))
            AllowHost(uri.Host);
    }

    public static bool IsAllowedHost(string? host)
    {
        string normalized = NormalizeHost(host);
        if (string.IsNullOrEmpty(normalized))
            return false;

        if (_dynamicAllowedHosts.ContainsKey(normalized))
            return true;

        foreach (string exact in _exactHosts)
        {
            if (normalized.Equals(exact, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        foreach (string suffix in _suffixHosts)
        {
            if (normalized.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && normalized.Length > suffix.Length)
                return true;
        }

        if (IPAddress.TryParse(normalized, out IPAddress? ip) && IPAddress.IsLoopback(ip))
            return true;

        return false;
    }

    public static bool IsAllowedUri(Uri? uri)
    {
        if (uri is null || !uri.IsAbsoluteUri)
            return false;
        return IsAllowedHost(uri.Host);
    }

    public static bool IsAllowedUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return false;
        return Uri.TryCreate(url.Trim(), UriKind.Absolute, out Uri? uri) && IsAllowedUri(uri);
    }

    public static void EnsureAllowedHost(string? host, string context = "Network")
    {
        if (!IsAllowedHost(host))
            throw new InvalidOperationException($"Blocked by MacSkua HOST_ALLOWLIST ({context}): host '{host ?? "(null)"}' is not permitted.");
    }

    public static ScriptNetworkScanResult ScanScriptSource(string? source)
    {
        if (string.IsNullOrWhiteSpace(source))
            return ScriptNetworkScanResult.Clean;

        string stripped = StripComments(source);

        List<string> apiHits = new();
        bool hasProcessStart = ProcessStartRegex().IsMatch(stripped);
        if (hasProcessStart)
            apiHits.Add("Process.Start");

        foreach (Match m in NetworkApiRegex().Matches(stripped))
        {
            string token = m.Value;
            if (!apiHits.Contains(token, StringComparer.Ordinal))
                apiHits.Add(token);
        }

        List<string> disallowedUrls = new();
        int allowedUrlCount = 0;

        foreach (Match m in UrlLiteralRegex().Matches(stripped))
        {
            string rawUrl = m.Value.TrimEnd('"', '\'', ')', ']', ',', ';', '.');
            if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out Uri? uri))
                continue;
            if (IsAllowedUri(uri))
            {
                allowedUrlCount++;
            }
            else if (!disallowedUrls.Contains(uri.Host, StringComparer.OrdinalIgnoreCase))
            {
                disallowedUrls.Add(uri.Host);
            }
        }

        bool hasRawNetApi = apiHits.Any(a => !a.Equals("Process.Start", StringComparison.Ordinal));
        bool requiresConfirmation =
            hasProcessStart
            || (hasRawNetApi && disallowedUrls.Count > 0)
            || (hasRawNetApi && allowedUrlCount == 0);

        if (!requiresConfirmation)
            return ScriptNetworkScanResult.Clean;

        return new ScriptNetworkScanResult(true, apiHits, disallowedUrls);
    }

    private static string NormalizeHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host))
            return string.Empty;
        string trimmed = host.Trim().Trim('[', ']').TrimEnd('.');
        return trimmed;
    }

    private static string StripComments(string source)
    {
        string noBlock = BlockCommentRegex().Replace(source, " ");
        return LineCommentRegex().Replace(noBlock, " ");
    }

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex BlockCommentRegex();

    [GeneratedRegex(@"//[^\r\n]*", RegexOptions.CultureInvariant)]
    private static partial Regex LineCommentRegex();

    [GeneratedRegex(@"\bProcess\s*\.\s*Start\b", RegexOptions.CultureInvariant)]
    private static partial Regex ProcessStartRegex();

    [GeneratedRegex(@"\b(?:HttpClient|WebClient|HttpWebRequest|WebRequest|TcpClient|UdpClient|Socket)\b", RegexOptions.CultureInvariant)]
    private static partial Regex NetworkApiRegex();

    [GeneratedRegex(@"https?://[^\s""'<>\\]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UrlLiteralRegex();
}

public sealed record ScriptNetworkScanResult(
    bool RequiresConfirmation,
    IReadOnlyList<string> DetectedApis,
    IReadOnlyList<string> DisallowedHosts)
{
    public static ScriptNetworkScanResult Clean { get; } =
        new(false, Array.Empty<string>(), Array.Empty<string>());
}

public sealed class HostAllowlistHandler : DelegatingHandler
{
    public HostAllowlistHandler(HttpMessageHandler innerHandler) : base(innerHandler)
    {
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Uri? uri = request.RequestUri;
        if (uri is not null && !HostAllowlist.IsAllowedUri(uri))
        {
            throw new HttpRequestException(
                $"Blocked by MacSkua HOST_ALLOWLIST: outbound HTTP request to '{uri.Host}' is not permitted.");
        }

        return base.SendAsync(request, cancellationToken);
    }
}
