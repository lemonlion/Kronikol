using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace Kronikol.Tracking;

/// <summary>
/// What a record's address says, whichever shape it has. A consumer may log any <see cref="Uri"/>, a relative one among them
/// (<c>new Uri("orders", UriKind.Relative)</c> through <see cref="MessageTracker"/>), and <see cref="Uri"/> refuses these members on
/// a relative one with an <see cref="InvalidOperationException"/>, which cost a run its diagram and its report.
/// </summary>
internal static partial class RecordedUri
{
    /// <summary>The path and query, or a relative address as it was written.</summary>
    internal static string PathAndQuery(Uri uri) => uri.IsAbsoluteUri ? uri.PathAndQuery : uri.OriginalString;

    /// <summary>
    /// The address a stored text stands for, or null when it is none. A report's data file, the ingest feed and an exported span hold
    /// <see cref="Uri.ToString"/>'s text, and parsing that gives the address back but for one thing: <c>ToString</c> writes a <c>%20</c>
    /// at the end as a space and <see cref="Uri"/> trims it, so <c>/search/foo%20</c> read as <c>/search/foo</c> (#233). Every reader of
    /// such a text reads it here.
    /// </summary>
    /// <remarks>
    /// Never under <see cref="UriKind.Absolute"/>, which on Unix takes <c>/orders?page=1</c> for a file and escapes its query into the
    /// path; under <see cref="UriKind.RelativeOrAbsolute"/> it is a relative address on every system, and those keep their end space.
    /// </remarks>
    internal static Uri? Read(string? text)
    {
        if (!Uri.TryCreate(text, UriKind.RelativeOrAbsolute, out var uri))
            return null;
        // A bare C:/orders.db, a file with no scheme written, holds no escapes: a % in it is a %.
        if (!text.EndsWith(' ') || !uri.IsAbsoluteUri || !text.StartsWith(uri.Scheme + ":", StringComparison.OrdinalIgnoreCase))
            return uri;
        // Nor does a host, so a space after one is not a %20: http://[::1] would gain a path by it.
        var authority = text.IndexOf("://", StringComparison.Ordinal);
        if (authority >= 0 && text.IndexOfAny(['/', '?', '#'], authority + 3) < 0)
            return uri;

        var kept = text.TrimEnd(' ');
        var escaped = kept + string.Concat(Enumerable.Repeat("%20", text.Length - kept.Length));
        return Uri.TryCreate(escaped, UriKind.Absolute, out var whole) ? whole : uri;
    }

    /// <summary>A stored text read (<see cref="Read"/>) as an absolute address: one that names its scheme and an authority, if an empty one.</summary>
    internal static bool TryAbsolute(string address, [NotNullWhen(true)] out Uri? uri)
    {
        uri = address.Contains("://", StringComparison.Ordinal) && Read(address) is { IsAbsoluteUri: true } read ? read : null;
        return uri is not null;
    }

    /// <summary>An address as a URI is written (RFC 3986), escaped, for what asks for one: OpenTelemetry's <c>url.full</c>. A relative one as it was logged.</summary>
    internal static string Escaped(Uri uri) => uri.IsAbsoluteUri ? uri.AbsoluteUri : uri.OriginalString;

    /// <summary>
    /// A stored text, of an address or of a key made from one (<c>CallOperation</c>), as a line can show it: a space at the end or beside
    /// another, and every other space, control or formatting character, as its escape. A terminal and a page show none of them, and
    /// <c>QueryWriter.OneLine</c> trims or folds most, so two addresses printed alike. A single space inside stays one.
    /// </summary>
    internal static string Visible(string text) => Unseen().Replace(text, match => Uri.EscapeDataString(match.Value));

    [GeneratedRegex(@"[\p{Z}\p{Cc}\p{Cf}-[ ]]| (?= |\z)")]
    private static partial Regex Unseen();

    /// <summary>
    /// Whether an address holds <paramref name="part"/> in any form a view prints it: as it is stored, as a line shows that
    /// (<see cref="Visible"/>), or escaped whole, as a listing and a diagram print its path. A part without an escape in it is looked for in the
    /// stored text alone, as the others differ from it in their escapes only: <c>100%</c> is not in <c>/100 off</c>.
    /// </summary>
    internal static bool Holds(string address, string part)
    {
        bool In(string form) => form.Contains(part, StringComparison.OrdinalIgnoreCase);
        return In(address) || (Escape().IsMatch(part) && (In(Visible(address)) || (TryAbsolute(address, out var uri) && In(uri.AbsoluteUri))));
    }

    [GeneratedRegex("%[0-9A-Fa-f]{2}")]
    private static partial Regex Escape();

    /// <summary>The path, or a relative address as it was written up to its query or fragment.</summary>
    internal static string AbsolutePath(Uri uri)
    {
        if (uri.IsAbsoluteUri)
            return uri.AbsolutePath;

        var written = uri.OriginalString;
        var end = written.IndexOfAny(['?', '#']);
        return end < 0 ? written : written[..end];
    }
}
