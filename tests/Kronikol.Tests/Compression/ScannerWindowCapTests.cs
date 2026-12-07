using Kronikol.Compression;
using Kronikol.Query;

namespace Kronikol.Tests.Compression;

/// <summary>
/// <c>kronikol query</c>'s scanner grows its window for one long token by doubling, and until 5.35.1 it doubled an
/// <see cref="int"/> unchecked, so a token past 1 GiB asked the pool for a negative size and left the tool as an unhandled
/// <see cref="ArgumentOutOfRangeException"/> (plans/LARGE_SHARDS_MERGE_PLAN.md 5.1, T13). The growth is capped now, and a
/// token past the cap is refused by name. The facts lower the cap, as a token of 2 GB is no fixture.
/// </summary>
public class ScannerWindowCapTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"kronikol-scanner-cap-{Guid.NewGuid():N}.json");

    public ScannerWindowCapTests() => File.WriteAllText(_path,
        """{"kronikolVersion":"5.35.0","formatVersion":1,"features":[{"name":"F","scenarios":[{"id":"s1","name":"x","diagrams":["""
        + "\"" + new string('d', 3_000_000) + "\"]}]}]}");

    public void Dispose()
    {
        ReportScanner.WindowCapForTests.Value = null;
        File.Delete(_path);
    }

    [Fact]
    public void T13_a_token_longer_than_the_windows_cap_is_refused_by_name()
    {
        ReportScanner.WindowCapForTests.Value = 1 << 20;

        var refused = Assert.Throws<ReportDecodeException>(() => ReportScanner.Scan(_path));

        Assert.Contains("One value in this report is more than 1,048,576 bytes of JSON", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void T13_kronikol_query_says_it_could_not_read_the_report_and_exits_1()
    {
        ReportScanner.WindowCapForTests.Value = 1 << 20;
        var error = new StringWriter();

        var exit = QueryCommand.Run(["summary", _path], new StringWriter(), error);

        Assert.Equal(1, exit);
        Assert.Contains("Could not read " + _path + ": One value in this report is more than 1,048,576 bytes of JSON", error.ToString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public void T13_under_the_cap_the_window_grows_to_hold_the_token()
    {
        ReportScanner.WindowCapForTests.Value = 8 << 20;

        using var index = ReportScanner.Scan(_path);

        Assert.Equal("5.35.0", index.KronikolVersion);
    }
}
