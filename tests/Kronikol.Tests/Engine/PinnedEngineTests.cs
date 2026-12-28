using System.Net;
using System.Text;
using Kronikol.PlantUml;

namespace Kronikol.Tests.Engine;

/// <summary>
/// The suites read the pinned engine from wherever it can be had (<see cref="PinnedEngine"/>). CI's red runs of 2026-12-27 and 28
/// were a CDN that answered 403 for minutes, which failed every fact that draws a diagram.
/// </summary>
public class PinnedEngineTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "kronikol-engine-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly List<string> _asked = [];
    private readonly List<TimeSpan> _waited = [];

    public void Dispose()
    {
        try { Directory.Delete(_directory, true); } catch (DirectoryNotFoundException) { }
    }

    private PinnedEngine Engine(Func<string, byte[]> answer) => new(_directory, ["https://first", "https://second"], url =>
    {
        _asked.Add(url);
        return answer(url);
    }, _waited.Add);

    private static byte[] Refuse(HttpStatusCode status) => throw new HttpRequestException("refused", null, status);

    [Fact]
    public void A_source_that_refuses_gives_way_to_the_next_with_no_wait()
    {
        var bytes = Engine(url => url.StartsWith("https://first") ? Refuse(HttpStatusCode.Forbidden) : "themes"u8.ToArray()).Get("themes.js");

        Assert.Equal("themes", Encoding.UTF8.GetString(bytes!));
        Assert.Equal(["https://first/themes.js", "https://second/themes.js"], _asked);
        Assert.Empty(_waited);
    }

    [Fact]
    public void Every_source_refusing_is_waited_out()
    {
        var bytes = Engine(_ => _asked.Count <= 4 ? Refuse(HttpStatusCode.Forbidden) : "late"u8.ToArray()).Get("themes.js");

        Assert.Equal("late", Encoding.UTF8.GetString(bytes!));
        Assert.Equal(PinnedEngine.Waits.Take(2), _waited);
    }

    [Fact]
    public void Sources_that_never_answer_fail_naming_each()
    {
        var failure = Assert.Throws<InvalidOperationException>(() => Engine(_ => Refuse(HttpStatusCode.Forbidden)).Get("themes.js"));

        Assert.Contains("https://first: refused", failure.Message);
        Assert.Contains("https://second: refused", failure.Message);
        Assert.Equal(PinnedEngine.Waits, _waited);
    }

    [Fact]
    public void Bytes_that_are_not_the_pinned_engine_are_never_given()
    {
        var failure = Assert.Throws<InvalidOperationException>(() => Engine(_ => "a login page"u8.ToArray()).Get("plantuml.js"));

        Assert.Contains(PinnedEngine.Integrity["plantuml.js"], failure.Message);
        Assert.False(File.Exists(Path.Combine(_directory, "plantuml.js")));
    }

    [Fact]
    public void A_file_no_build_has_is_missing_and_asked_for_once()
    {
        Assert.Null(Engine(_ => Refuse(HttpStatusCode.NotFound)).Get("stdlib.js"));
        Assert.Single(_asked);
    }

    [Fact]
    public void A_path_is_no_file_of_the_engine()
    {
        Assert.Null(Engine(_ => throw new InvalidOperationException("asked")).Get("../secrets.txt"));
    }

    [Fact]
    public void A_file_fetched_once_is_read_from_the_folder_by_the_next_run()
    {
        Engine(_ => "themes"u8.ToArray()).Get("themes.js");
        _asked.Clear();

        var again = Engine(_ => throw new InvalidOperationException("asked")).Get("themes.js");

        Assert.Equal("themes", Encoding.UTF8.GetString(again!));
        Assert.Empty(_asked);
        Assert.Equal(["themes.js"], Directory.GetFiles(_directory).Select(Path.GetFileName));
    }

    [Fact]
    public void A_damaged_file_in_the_folder_is_not_used()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(Path.Combine(_directory, "plantuml.js"), "cut sho");

        Assert.Throws<InvalidOperationException>(() => Engine(_ => Refuse(HttpStatusCode.Forbidden)).Get("plantuml.js"));
        Assert.NotEmpty(_asked);
    }

    [Fact]
    public void The_repository_is_the_one_the_CDN_serves_at_the_same_tag()
    {
        Assert.Equal("https://raw.githubusercontent.com/owner/name/v1.2-x", PinnedEngine.RepositoryOf("https://cdn.jsdelivr.net/gh/owner/name@v1.2-x"));
    }

    [Theory]
    [Trait("Category", "Integration")]
    [InlineData("viz-global.js")]
    [InlineData("plantuml.js")]
    [InlineData("plantuml-wasm-bundle.js")]
    public void The_pinned_engine_can_be_had_and_hashes_to_the_products_constant(string file)
    {
        Assert.Equal(PinnedEngine.Integrity[file], EngineCache.Integrity(PinnedEngine.Shared.Get(file)!));
    }
}
