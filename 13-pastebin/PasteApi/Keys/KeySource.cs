using System.Security.Cryptography;
using Microsoft.AspNetCore.WebUtilities;
using PasteApi.Options;

namespace PasteApi.Keys;

public interface IKeySource
{
    /// <summary>Length in characters of every key this source returns.</summary>
    int KeyLength { get; }

    string NewKey();
}

/// <summary>
/// Keys come straight from a cryptographic random source. There is no counter and
/// no shared state, so there is nothing to coordinate between instances and
/// nothing an attacker can extrapolate from one key to the next.
/// </summary>
public sealed class RandomKeySource : IKeySource
{
    private readonly int _bytes;

    public RandomKeySource(PasteOptions options)
    {
        _bytes = options.KeyBytes;
        KeyLength = WebEncoders.Base64UrlEncode(new byte[_bytes]).Length;
    }

    public int KeyLength { get; }

    public string NewKey() => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(_bytes));
}

public static class KeyShape
{
    /// <summary>
    /// Cheap shape check before any lookup: right length, URL-safe alphabet only.
    /// Anything else cannot be a key we issued, so it never reaches the store or the logs.
    /// </summary>
    public static bool IsWellFormed(string? key, int expectedLength)
    {
        if (key is null || key.Length != expectedLength)
        {
            return false;
        }

        foreach (var c in key)
        {
            var ok = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-' || c == '_';
            if (!ok)
            {
                return false;
            }
        }

        return true;
    }
}
