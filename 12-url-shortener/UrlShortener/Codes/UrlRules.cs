using System;

namespace UrlShortener.Codes;

public static class UrlRules
{
    // Aliases may never be exactly CodeSpace.Length characters. Generated codes are always
    // exactly that long, so the two namespaces cannot collide and an alias can never
    // steal a code that the generator will hand out later.
    public const int MinAliasLength = 4;
    public const int MaxAliasLength = 32;

    public static bool TryNormalizeLongUrl(string? input, int maxLength, out string normalized, out string error)
    {
        normalized = string.Empty;
        error = string.Empty;

        var trimmed = input?.Trim();
        if (string.IsNullOrEmpty(trimmed)) { error = "longUrl is required."; return false; }
        if (trimmed.Length > maxLength) { error = $"longUrl is longer than {maxLength} characters."; return false; }
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)) { error = "longUrl must be an absolute URL."; return false; }
        // http and https only: javascript:, data: and file: targets must never be redirect targets.
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) { error = "Only http and https URLs are allowed."; return false; }

        normalized = uri.AbsoluteUri; // lower-cases scheme and host, escapes characters; keeps path, query and fragment
        return true;
    }

    public static bool IsValidAlias(string? alias) =>
        alias is not null
        && alias.Length >= MinAliasLength
        && alias.Length <= MaxAliasLength
        && alias.Length != CodeSpace.Length
        && IsCodeCharacters(alias);

    // Cheap shape check before touching the store, so junk paths never reach it.
    public static bool LooksLikeCode(string? code) =>
        code is not null
        && code.Length >= MinAliasLength
        && code.Length <= MaxAliasLength
        && IsCodeCharacters(code);

    private static bool IsCodeCharacters(string text)
    {
        foreach (var c in text)
        {
            var ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '-' || c == '_';
            if (!ok) return false;
        }
        return true;
    }
}
