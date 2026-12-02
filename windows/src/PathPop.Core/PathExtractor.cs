using System.Text;
using System.Text.RegularExpressions;

namespace PathPop.Core;

public enum PathExtractFailureKind
{
    EmptyText,
    NoPathFound,
    PathsDoNotExist,
    ConfirmationRequired
}

public sealed record PathExtractResult(
    bool IsSuccess,
    string? Path,
    PathExtractFailureKind? FailureKind,
    IReadOnlyList<string> Candidates)
{
    public static PathExtractResult Success(string path) =>
        new(true, path, null, Array.Empty<string>());

    public static PathExtractResult EmptyText() =>
        new(false, null, PathExtractFailureKind.EmptyText, Array.Empty<string>());

    public static PathExtractResult NoPathFound() =>
        new(false, null, PathExtractFailureKind.NoPathFound, Array.Empty<string>());

    public static PathExtractResult PathsDoNotExist(IReadOnlyList<string> attempted) =>
        new(false, null, PathExtractFailureKind.PathsDoNotExist, attempted);

    public static PathExtractResult ConfirmationRequired(IReadOnlyList<string> candidates) =>
        new(false, null, PathExtractFailureKind.ConfirmationRequired, candidates);
}

/// <summary>
/// Deterministic Windows path extractor. The caller supplies the home directory and existence check;
/// this type never reads the clipboard, opens files, or changes application state.
/// </summary>
public static partial class PathExtractor
{
    private static readonly (string Left, string Right)[] Wrappers =
    [
        ("\"", "\""), ("'", "'"), ("`", "`"), ("“", "”"), ("‘", "’"),
        ("(", ")"), ("[", "]"), ("{", "}"), ("<", ">"), ("（", "）"),
        ("【", "】"), ("《", "》"), ("「", "」")
    ];

    private static readonly HashSet<char> TrailingDelimiters =
        new(".,;:!?，。；：！？\"'`”’)]}>）】》」");

    // Matches the start of a Windows local path:
    // - file:// URL
    // - Drive letter: C:\ or C:/
    // - Home shorthand: ~\ or ~/
    // - %USERPROFILE%\ or %USERPROFILE%/
    // - Local WSL UNC: \\wsl$\ or \\wsl.localhost\
    [GeneratedRegex(
        @"(?<![\p{L}\p{N}_/\\:~%])(?:file://|[A-Za-z]:[/\\]|~[/\\]|%USERPROFILE%[/\\]|\\\\wsl(?:\$|\.localhost)\\)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PathStartRegex();

    [GeneratedRegex(@"(?::[0-9]+){1,2}$", RegexOptions.CultureInvariant)]
    private static partial Regex ColonLineSuffixRegex();

    [GeneratedRegex(@"\([0-9]+(?:,[0-9]+)?\)$", RegexOptions.CultureInvariant)]
    private static partial Regex ParenLineSuffixRegex();

    public static PathExtractResult Extract(
        string text,
        string homeDirectory,
        Func<string, bool> fileExists)
    {
        var trimmed = (text ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            return PathExtractResult.EmptyText();
        }

        var normalizedHome = NormalizeHomeDirectory(homeDirectory);
        var attempted = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        string? TryExisting(string variant)
        {
            var resolved = ResolveLocalPath(variant, normalizedHome);
            if (resolved is null || !seen.Add(resolved))
            {
                return null;
            }

            attempted.Add(resolved);
            return fileExists(resolved) ? resolved : null;
        }

        // Only literal paths and explicit wrappers may reveal directly.
        var exactVariants = Variants(trimmed, stripLineSuffix: false, stripPunctuation: false);
        foreach (var variant in exactVariants)
        {
            var found = TryExisting(variant);
            if (found is not null)
            {
                return PathExtractResult.Success(found);
            }
        }

        var isSinglePath = exactVariants.Any(v => ResolveLocalPath(v, normalizedHome) is not null)
            && PathStartRegex().Matches(trimmed).Count <= 1;

        var inferred = new List<string>();
        if (isSinglePath)
        {
            // Never shorten a missing filename at spaces or punctuation.
            // Line/column suffixes may be line numbers OR real filename characters: ask first.
            foreach (var variant in Variants(trimmed, stripLineSuffix: true, stripPunctuation: false))
            {
                var found = TryExisting(variant);
                if (found is not null)
                {
                    inferred.Add(found);
                }
            }
        }
        else
        {
            var candidates = new List<string> { trimmed };
            candidates.AddRange(EmbeddedCandidates(trimmed));
            foreach (var candidate in candidates)
            {
                foreach (var variant in Variants(candidate, stripLineSuffix: true, stripPunctuation: true))
                {
                    var found = TryExisting(variant);
                    if (found is not null)
                    {
                        inferred.Add(found);
                    }
                }
            }
        }

        if (inferred.Count > 0)
        {
            return PathExtractResult.ConfirmationRequired(inferred);
        }

        return attempted.Count == 0
            ? PathExtractResult.NoPathFound()
            : PathExtractResult.PathsDoNotExist(attempted);
    }

    public static PathExtractResult ExtractFromRevealUrl(
        string rawUrl,
        string homeDirectory,
        Func<string, bool> fileExists)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return PathExtractResult.NoPathFound();
        }

        if (!Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out var uri))
        {
            return PathExtractResult.NoPathFound();
        }

        if (!string.Equals(uri.Scheme, "pathpop", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(uri.Host, "reveal", StringComparison.OrdinalIgnoreCase)
            || !string.IsNullOrEmpty(uri.AbsolutePath) && uri.AbsolutePath != "/"
            || !string.IsNullOrEmpty(uri.Fragment)
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !uri.IsDefaultPort)
        {
            return PathExtractResult.NoPathFound();
        }

        // Strict query parsing: must contain exactly one `path` parameter with valid percent-encoding.
        if (!TryExtractSinglePathQueryParam(rawUrl, out var pathValue) || string.IsNullOrEmpty(pathValue))
        {
            return PathExtractResult.NoPathFound();
        }

        var normalizedHome = NormalizeHomeDirectory(homeDirectory);
        var exact = ResolveRevealTarget(pathValue, normalizedHome);
        if (exact is null)
        {
            return PathExtractResult.NoPathFound();
        }

        if (fileExists(exact))
        {
            return PathExtractResult.Success(exact);
        }

        var attempted = new List<string> { exact };
        foreach (var stripped in StripLineSuffixes(pathValue))
        {
            var candidate = ResolveRevealTarget(stripped, normalizedHome);
            if (candidate is not null && !string.Equals(candidate, exact, StringComparison.OrdinalIgnoreCase))
            {
                if (fileExists(candidate))
                {
                    return PathExtractResult.ConfirmationRequired([candidate]);
                }

                if (!attempted.Contains(candidate, StringComparer.OrdinalIgnoreCase))
                {
                    attempted.Add(candidate);
                }
            }
        }

        return PathExtractResult.PathsDoNotExist(attempted);
    }

    private static bool TryExtractSinglePathQueryParam(string rawUrl, out string? value)
    {
        value = null;
        var qIndex = rawUrl.IndexOf('?');
        if (qIndex < 0)
        {
            return false;
        }

        var hashIndex = rawUrl.IndexOf('#', qIndex);
        if (hashIndex >= 0)
        {
            return false;
        }

        var query = rawUrl[(qIndex + 1)..];
        var parts = query.Split('&', StringSplitOptions.RemoveEmptyEntries);
        string? found = null;
        var count = 0;

        foreach (var part in parts)
        {
            var eqIndex = part.IndexOf('=');
            var rawKey = eqIndex >= 0 ? part[..eqIndex] : part;
            if (!TryPercentDecodeStrict(rawKey, out var key))
            {
                return false;
            }

            if (string.Equals(key, "path", StringComparison.Ordinal))
            {
                count++;
                if (eqIndex < 0)
                {
                    return false;
                }

                var rawVal = part[(eqIndex + 1)..];
                if (!TryPercentDecodeStrict(rawVal, out var decodedVal))
                {
                    return false;
                }

                found = decodedVal;
            }
        }

        if (count != 1 || string.IsNullOrEmpty(found))
        {
            return false;
        }

        value = found;
        return true;
    }

    private static string? ResolveRevealTarget(string path, string normalizedHome)
    {
        if (ContainsDisallowedControlChars(path))
        {
            return null;
        }

        if (path.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            return ParseLocalFileUrl(path);
        }

        return ResolveLocalPath(path, normalizedHome);
    }

    private static List<string> Variants(string raw, bool stripLineSuffix, bool stripPunctuation)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        void Add(string value)
        {
            var trimmed = value.Trim();
            if (trimmed.Length > 0 && seen.Add(trimmed))
            {
                result.Add(trimmed);
            }
        }

        Add(raw);
        var index = 0;
        while (index < result.Count)
        {
            var value = result[index++];

            foreach (var (left, right) in Wrappers)
            {
                if (value.StartsWith(left, StringComparison.Ordinal)
                    && value.EndsWith(right, StringComparison.Ordinal)
                    && value.Length >= left.Length + right.Length)
                {
                    Add(value[left.Length..^right.Length]);
                }
            }

            if (stripLineSuffix)
            {
                foreach (var stripped in StripLineSuffixes(value))
                {
                    Add(stripped);
                }
            }

            if (stripPunctuation && value.Length > 1)
            {
                var last = value[^1];
                if (TrailingDelimiters.Contains(last)
                    && !(last == '?' && value.StartsWith("file://", StringComparison.OrdinalIgnoreCase)))
                {
                    Add(value[..^1]);
                }
            }
        }

        return result;
    }

    private static IEnumerable<string> StripLineSuffixes(string value)
    {
        var colonMatch = ColonLineSuffixRegex().Match(value);
        if (colonMatch.Success && colonMatch.Index > 2)
        {
            yield return value[..colonMatch.Index];
        }

        var parenMatch = ParenLineSuffixRegex().Match(value);
        if (parenMatch.Success && parenMatch.Index > 2)
        {
            yield return value[..parenMatch.Index];
        }
    }

    private static List<string> EmbeddedCandidates(string text)
    {
        var candidates = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        void Add(ReadOnlySpan<char> span)
        {
            var value = span.Trim().ToString();
            if (value.Length > 0 && seen.Add(value))
            {
                candidates.Add(value);
            }
        }

        foreach (Match match in PathStartRegex().Matches(text))
        {
            var start = match.Index;
            var end = start;
            while (end < text.Length && text[end] is not '\r' and not '\n')
            {
                end++;
            }

            var tail = text.AsSpan(start, end - start);
            var isFileUrl = tail.StartsWith("file://", StringComparison.OrdinalIgnoreCase);
            Add(tail);

            for (var i = 0; i < tail.Length; i++)
            {
                var ch = tail[i];
                if (char.IsWhiteSpace(ch))
                {
                    Add(tail[..i]);
                }
                else if (TrailingDelimiters.Contains(ch) && !(ch == '?' && isFileUrl))
                {
                    Add(tail[..(i + 1)]);
                }
            }
        }

        return candidates
            .Select((value, idx) => (value, idx))
            .OrderByDescending(x => x.value.Length)
            .ThenBy(x => x.idx)
            .Select(x => x.value)
            .ToList();
    }

    private static string? ResolveLocalPath(string value, string normalizedHome)
    {
        if (string.IsNullOrEmpty(value) || ContainsDisallowedControlChars(value))
        {
            return null;
        }

        if (value.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            return ParseLocalFileUrl(value);
        }

        // Home shorthand: ~\ or ~/
        if (value.Length >= 2 && value[0] == '~' && (value[1] == '\\' || value[1] == '/'))
        {
            if (string.IsNullOrEmpty(normalizedHome))
            {
                return null;
            }

            var rest = value[2..];
            var combined = rest.Length == 0 ? normalizedHome : normalizedHome + "\\" + rest;
            return NormalizeWindowsDrivePath(combined);
        }

        // %USERPROFILE%\ or %USERPROFILE%/
        const string userProfilePrefix = "%USERPROFILE%";
        if (value.Length > userProfilePrefix.Length
            && value.StartsWith(userProfilePrefix, StringComparison.OrdinalIgnoreCase)
            && (value[userProfilePrefix.Length] == '\\' || value[userProfilePrefix.Length] == '/'))
        {
            if (string.IsNullOrEmpty(normalizedHome))
            {
                return null;
            }

            var rest = value[(userProfilePrefix.Length + 1)..];
            var combined = rest.Length == 0 ? normalizedHome : normalizedHome + "\\" + rest;
            return NormalizeWindowsDrivePath(combined);
        }

        // Local WSL UNC path: \\wsl$\<distro>\... or \\wsl.localhost\<distro>\...
        if (IsLocalWslPath(value))
        {
            return NormalizeWslPath(value);
        }

        // Drive letter path: C:\... or C:/...
        if (IsDriveRooted(value))
        {
            return NormalizeWindowsDrivePath(value);
        }

        return null;
    }

    private static string? ParseLocalFileUrl(string value)
    {
        if (!value.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        // Reject query or fragment
        if (value.IndexOf('?') >= 0 || value.IndexOf('#') >= 0)
        {
            return null;
        }

        var rest = value["file://".Length..];
        string rawPath;
        if (rest.StartsWith('/'))
        {
            // file:///C:/...
            rawPath = rest;
        }
        else if (rest.StartsWith("localhost/", StringComparison.OrdinalIgnoreCase))
        {
            // file://localhost/C:/...
            rawPath = rest["localhost".Length..];
        }
        else
        {
            // Reject remote host, userinfo, port, etc.
            return null;
        }

        if (!TryPercentDecodeStrict(rawPath, out var decoded) || string.IsNullOrEmpty(decoded))
        {
            return null;
        }

        if (ContainsDisallowedControlChars(decoded))
        {
            return null;
        }

        // Strip leading slash before drive letter: /C:/Users/... -> C:/Users/...
        if (decoded.Length >= 3 && decoded[0] == '/' && char.IsAsciiLetter(decoded[1]) && decoded[2] == ':')
        {
            decoded = decoded[1..];
        }

        if (!IsDriveRooted(decoded))
        {
            return null;
        }

        return NormalizeWindowsDrivePath(decoded);
    }

    private static bool TryPercentDecodeStrict(string input, out string decoded)
    {
        var bytes = new List<byte>(input.Length);
        var sb = new StringBuilder(input.Length);

        void FlushBytes()
        {
            if (bytes.Count > 0)
            {
                sb.Append(Encoding.UTF8.GetString(bytes.ToArray()));
                bytes.Clear();
            }
        }

        for (var i = 0; i < input.Length; i++)
        {
            if (input[i] == '%')
            {
                if (i + 2 >= input.Length)
                {
                    decoded = string.Empty;
                    return false;
                }

                var hi = HexVal(input[i + 1]);
                var lo = HexVal(input[i + 2]);
                if (hi < 0 || lo < 0)
                {
                    decoded = string.Empty;
                    return false;
                }

                bytes.Add((byte)((hi << 4) | lo));
                i += 2;
            }
            else
            {
                FlushBytes();
                sb.Append(input[i]);
            }
        }

        FlushBytes();
        var result = sb.ToString();
        // Verify no invalid UTF-8 sequences were silently turned into U+FFFD unless literal U+FFFD was in input
        if (result.Contains('\uFFFD') && !input.Contains('\uFFFD'))
        {
            decoded = string.Empty;
            return false;
        }

        decoded = result;
        return true;
    }

    private static int HexVal(char c) => c switch
    {
        >= '0' and <= '9' => c - '0',
        >= 'a' and <= 'f' => c - 'a' + 10,
        >= 'A' and <= 'F' => c - 'A' + 10,
        _ => -1
    };

    private static bool IsDriveRooted(string path) =>
        path.Length >= 3
        && char.IsAsciiLetter(path[0])
        && path[1] == ':'
        && (path[2] == '\\' || path[2] == '/');

    private static bool IsLocalWslPath(string path) =>
        path.StartsWith(@"\\wsl$\", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith(@"\\wsl.localhost\", StringComparison.OrdinalIgnoreCase);

    private static string NormalizeHomeDirectory(string homeDirectory)
    {
        if (string.IsNullOrWhiteSpace(homeDirectory))
        {
            return string.Empty;
        }

        var normalized = homeDirectory.Trim().Replace('/', '\\');
        while (normalized.Length > 3 && normalized.EndsWith('\\'))
        {
            normalized = normalized[..^1];
        }

        return normalized;
    }

    private static string? NormalizeWindowsDrivePath(string path)
    {
        if (!IsDriveRooted(path))
        {
            return null;
        }

        var drive = char.ToUpperInvariant(path[0]);
        var rest = path[2..].Replace('/', '\\');
        var collapsed = CollapseBackslashes(rest);
        if (collapsed.Length == 0 || collapsed == "\\")
        {
            return $"{drive}:\\";
        }

        if (collapsed.EndsWith('\\'))
        {
            collapsed = collapsed[..^1];
        }

        return $"{drive}:{collapsed}";
    }

    private static string? NormalizeWslPath(string path)
    {
        var normalized = path.Replace('/', '\\');
        var body = normalized[2..];
        var collapsed = CollapseBackslashes(body);
        if (collapsed.EndsWith('\\'))
        {
            collapsed = collapsed[..^1];
        }

        // Must at least have wsl$\<distro> or wsl.localhost\<distro>
        var segments = collapsed.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 2)
        {
            return null;
        }

        return @"\\" + collapsed;
    }

    private static string CollapseBackslashes(string value)
    {
        var sb = new StringBuilder(value.Length);
        var prevSlash = false;
        foreach (var ch in value)
        {
            if (ch == '\\')
            {
                if (!prevSlash)
                {
                    sb.Append('\\');
                    prevSlash = true;
                }
            }
            else
            {
                sb.Append(ch);
                prevSlash = false;
            }
        }

        return sb.ToString();
    }

    private static bool ContainsDisallowedControlChars(string value)
    {
        foreach (var ch in value)
        {
            if (ch is '\0' or '\r' or '\n')
            {
                return true;
            }
        }

        return false;
    }
}
