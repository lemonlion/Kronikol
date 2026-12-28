namespace Kronikol.History;

/// <summary>The Kronikol versions ledger lines and fragments name (<see cref="HistoryRun.Generator"/>), compared as versions.</summary>
internal static class HistoryVersions
{
    /// <summary>The numbered part of a Kronikol version (<c>5.17.0</c> of <c>5.17.0-beta.1+abc</c>), or null.</summary>
    public static Version? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var end = text.IndexOfAny(['-', '+', ' ']);
        return Version.TryParse(end < 0 ? text : text[..end], out var version) ? version : null;
    }

    /// <summary>Whether <paramref name="generator"/> names a Kronikol at or past <paramref name="since"/>; false for one that names none.</summary>
    public static bool Reads(string? generator, Version since) => Parse(generator) is { } version && version >= since;

    /// <summary>The oldest of the versions named, null when any names none: what every one of them can read.</summary>
    public static string? Oldest(IEnumerable<string?> generators)
    {
        string? oldest = null;
        foreach (var generator in generators)
        {
            if (Parse(generator) is not { } version)
                return null;
            if (oldest is null || version < Parse(oldest))
                oldest = generator;
        }
        return oldest;
    }
}
