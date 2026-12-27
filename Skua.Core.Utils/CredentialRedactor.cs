// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.

using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace Skua.Core.Utils;

public static partial class CredentialRedactor
{
    private const string RedactedPlaceholder = "[REDACTED]";
    private static readonly ConcurrentDictionary<string, byte> _registeredSecrets = new(StringComparer.Ordinal);

    public static void RegisterSecret(string? secret)
    {
        if (string.IsNullOrEmpty(secret) || secret.Length < 4)
            return;
        _registeredSecrets.TryAdd(secret, 0);
    }

    public static string Redact(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;

        string result = text;

        foreach (string secret in _registeredSecrets.Keys)
        {
            if (result.Contains(secret, StringComparison.Ordinal))
                result = result.Replace(secret, RedactedPlaceholder, StringComparison.Ordinal);
        }

        if (result.Contains("-p ", StringComparison.Ordinal)
            || result.Contains("--password", StringComparison.OrdinalIgnoreCase)
            || result.Contains("--gh-token", StringComparison.OrdinalIgnoreCase))
        {
            result = CliSecretRegex().Replace(result, "$1 " + RedactedPlaceholder);
        }

        if (result.Contains("pass", StringComparison.OrdinalIgnoreCase)
            || result.Contains("token", StringComparison.OrdinalIgnoreCase)
            || result.Contains("pword", StringComparison.OrdinalIgnoreCase)
            || result.Contains("Bearer ", StringComparison.OrdinalIgnoreCase)
            || result.Contains("ghp_", StringComparison.Ordinal)
            || result.Contains("github_pat_", StringComparison.Ordinal))
        {
            result = JsonSecretRegex().Replace(result, "$1\"" + RedactedPlaceholder + "\"");
            result = KeyValueSecretRegex().Replace(result, "$1=" + RedactedPlaceholder);
            result = SmartFoxPwordRegex().Replace(result, "<pword><![CDATA[" + RedactedPlaceholder + "]]></pword>");
            result = BearerOrGithubTokenRegex().Replace(result, "$1" + RedactedPlaceholder);
        }

        return result;
    }

    [GeneratedRegex(@"(--password|--gh-token|-p)(?:\s+)(?:""[^""]*""|'[^']*'|\S+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CliSecretRegex();

    [GeneratedRegex(@"(""(?:pass|password|strToken|token|ghToken|UserGitHubToken)""\s*:\s*)""[^""]*""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex JsonSecretRegex();

    [GeneratedRegex(@"\b(password|pass|strToken|gh_token|access_token)=([^\s&;,]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex KeyValueSecretRegex();

    [GeneratedRegex(@"<pword><!\[CDATA\[.*?\]\]></pword>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex SmartFoxPwordRegex();

    [GeneratedRegex(@"(Bearer\s+|ghp_|github_pat_)[A-Za-z0-9_\-\.]+", RegexOptions.CultureInvariant)]
    private static partial Regex BearerOrGithubTokenRegex();
}
