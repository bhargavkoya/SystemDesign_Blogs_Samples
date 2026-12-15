using System;

namespace UrlShortener.Codes;

public static class Base62
{
    // Same mapping as Alex Xu Vol 1 ch 8: 0-9, a-z, A-Z.
    public const string Alphabet = "0123456789abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ";

    public static string Encode(long value, int padTo = 0)
    {
        if (value < 0) throw new ArgumentOutOfRangeException(nameof(value));
        if (padTo < 0 || padTo > 16) throw new ArgumentOutOfRangeException(nameof(padTo));

        Span<char> buffer = stackalloc char[16]; // a long needs at most 11 base-62 digits
        var pos = buffer.Length;
        do
        {
            buffer[--pos] = Alphabet[(int)(value % 62)];
            value /= 62;
        } while (value > 0);

        while (buffer.Length - pos < padTo) buffer[--pos] = '0'; // fixed width, so every code has 7 characters
        return new string(buffer.Slice(pos));
    }

    public static long Decode(string text)
    {
        long result = 0;
        foreach (var c in text)
        {
            var digit = Alphabet.IndexOf(c);
            if (digit < 0) throw new FormatException($"'{c}' is not a base-62 character.");
            result = checked(result * 62 + digit);
        }
        return result;
    }
}
