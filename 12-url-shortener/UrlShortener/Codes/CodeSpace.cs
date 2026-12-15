using System;

namespace UrlShortener.Codes;

// Maps a sequential ID to a 7-character code and back.
// This is a permutation of [0, 62^7): every ID gets a distinct code, so no
// collision handling is needed. It hides the ordering from a casual reader.
// It is NOT a secret: it is linear, and two (id, code) pairs reveal the multiplier.
public static class CodeSpace
{
    public const int Length = 7;
    public const long Size = 3_521_614_606_208L; // 62^7

    // Must be coprime with 62^7 = 2^7 * 31^7, so odd and not a multiple of 31.
    private const long Multiplier = 2_420_864_154_713L;
    private static readonly long Inverse = ModInverse(Multiplier, Size);

    public static string ToCode(long id)
    {
        if (id < 0 || id >= Size) throw new ArgumentOutOfRangeException(nameof(id), "Code space exhausted.");
        // id * Multiplier reaches about 8.5e24, far past long.MaxValue, so multiply in 128 bits.
        var scrambled = (long)((UInt128)id * (UInt128)Multiplier % (UInt128)Size);
        return Base62.Encode(scrambled, Length);
    }

    public static long ToId(string code)
    {
        var scrambled = Base62.Decode(code);
        return (long)((UInt128)scrambled * (UInt128)Inverse % (UInt128)Size);
    }

    // Extended Euclid. Coefficients stay within +-Size, so long is enough.
    private static long ModInverse(long a, long m)
    {
        long t = 0, newT = 1, r = m, newR = a;
        while (newR != 0)
        {
            var q = r / newR;
            (t, newT) = (newT, t - q * newT);
            (r, newR) = (newR, r - q * newR);
        }
        if (r != 1) throw new InvalidOperationException("Multiplier is not coprime with the code space.");
        return t < 0 ? t + m : t;
    }
}
