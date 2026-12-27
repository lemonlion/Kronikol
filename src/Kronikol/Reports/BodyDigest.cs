using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;

namespace Kronikol.Reports;

/// <summary>
/// A body's identity: the whole SHA-1 of its UTF-8. Its <c>b:</c> address is the first digits of this, eight unless two
/// bodies of one report share those (#239).
/// </summary>
internal readonly record struct BodyDigest(ulong High, ulong Middle, uint Low)
{
    /// <summary>The digits of an address: what a body needs, what it takes where another shares those, and the whole hash.</summary>
    internal const int Short = 8, Long = 16, Whole = 40;

    internal static BodyDigest Of(ReadOnlySpan<byte> utf8)
    {
        Span<byte> hash = stackalloc byte[SHA1.HashSizeInBytes];
        SHA1.HashData(utf8, hash);
        return new BodyDigest(BinaryPrimitives.ReadUInt64BigEndian(hash), BinaryPrimitives.ReadUInt64BigEndian(hash[8..]),
            BinaryPrimitives.ReadUInt32BigEndian(hash[16..]));
    }

    internal static BodyDigest Of(string text) => Of(System.Text.Encoding.UTF8.GetBytes(text));

    /// <summary>
    /// How many digits tell bodies that share their first eight apart: eight for one alone, sixteen for several, and the
    /// whole hash for several of which two share sixteen.
    /// </summary>
    internal static int DigitsFor(IReadOnlyCollection<BodyDigest> sharing) =>
        sharing.Count < 2 ? Short : sharing.Select(d => d.High).Distinct().Count() == sharing.Count ? Long : Whole;

    internal string Hex => string.Create(CultureInfo.InvariantCulture, $"{High:x16}{Middle:x16}{Low:x8}");

    internal string Address(int digits = Short) =>
        "b:" + (digits == Short ? ((uint)(High >> 32)).ToString("x8", CultureInfo.InvariantCulture) : Hex[..digits]);
}
