using System.Net;
using Kronikol.Constants;
using Kronikol.PlantUml;

namespace Kronikol.Tests;

/// <summary>
/// The files of the PlantUML engine the product pins, read from the first place that has them: the folder the run was given
/// or has filled before, then the engine's repository at the pinned tag, then the CDN a report names, which serves that tag.
/// Each file with a known hash is checked against it wherever it came from.
/// <para>
/// A report fetches 7.5 MB of engine, and a browser context starts with an empty cache, so the browser suite asked the CDN for
/// several gigabytes a run, from addresses GitHub's runners share. On 2026-12-27 and 28 it refused them with a 403 for minutes at
/// a time, and nine CI jobs went red. Linked into the browser suite, whose browsers are served from here (<c>EngineMirror</c>).
/// </para>
/// </summary>
internal sealed class PinnedEngine(string directory, IReadOnlyList<string> sources, Func<string, byte[]> download, Action<TimeSpan> wait)
{
    /// <summary>Names a folder that holds the engine's files, such as a clone of its repository at the tag. CI makes one.</summary>
    public const string DirectoryVariable = "KRONIKOL_TEST_ENGINE_DIR";

    /// <summary>What is waited before each further round of the sources: a refusal passes within seconds or lasts minutes.</summary>
    internal static readonly IReadOnlyList<TimeSpan> Waits = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(20)];

    /// <summary>The files a page asks for whose hash the product knows.</summary>
    internal static readonly IReadOnlyDictionary<string, string> Integrity = new Dictionary<string, string>
    {
        ["viz-global.js"] = TrackingDefaults.VizGlobalJsIntegrity,
        ["plantuml.js"] = TrackingDefaults.PlantUmlJsIntegrity,
        ["plantuml-wasm-bundle.js"] = TrackingDefaults.PlantUmlWasmEngineIntegrity,
    };

    private readonly Lock _lock = new();

    /// <summary>The CDN's address of the engine, and its repository's own at the same tag.</summary>
    internal static string Cdn => TrackingDefaults.PlantUmlJsCdnBase;

    /// <inheritdoc cref="Cdn"/>
    internal static string Repository => RepositoryOf(Cdn);

    /// <summary>The engine this version of the product pins, kept in <see cref="DirectoryVariable"/> or the machine's own folder.</summary>
    public static PinnedEngine Shared { get; } = new(DefaultDirectory(), [Repository, Cdn], Download, Thread.Sleep);

    /// <summary><c>https://cdn.jsdelivr.net/gh/owner/name@tag</c> as <c>https://raw.githubusercontent.com/owner/name/tag</c>.</summary>
    internal static string RepositoryOf(string cdnBase)
    {
        var route = cdnBase.Split("/gh/")[1].Split('@');
        return $"https://raw.githubusercontent.com/{route[0]}/{route[1]}";
    }

    /// <summary>
    /// The file's bytes. Null when a source says it has no such file: the engine asks for optional bundles its build may not have.
    /// </summary>
    public byte[]? Get(string file)
    {
        if (Path.GetFileName(file) != file)
            return null;
        lock (_lock)
        {
            var path = Path.Combine(directory, file);
            if (File.Exists(path) && File.ReadAllBytes(path) is var kept && Matches(file, kept))
                return kept;
            if (Fetch(file) is not { } bytes)
                return null;
            Keep(path, bytes);
            return bytes;
        }
    }

    /// <summary>The file from <paramref name="from"/>, or where that answers with an error, from the next of the sources.</summary>
    private byte[]? Fetch(string file)
    {
        var failures = new List<string>();
        for (var round = 0; round <= Waits.Count; round++)
        {
            if (round > 0)
                wait(Waits[round - 1]);
            foreach (var source in sources)
            {
                try
                {
                    var bytes = download($"{source}/{file}");
                    if (Matches(file, bytes))
                        return bytes;
                    failures.Add($"{source}: {EngineCache.Integrity(bytes)} ({bytes.Length} bytes), not {Integrity[file]}");
                }
                catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.NotFound)
                {
                    return null;
                }
                catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException)
                {
                    failures.Add($"{source}: {e.Message}");
                }
            }
        }

        throw new InvalidOperationException($"No source gave {file} of the pinned engine:\n  " + string.Join("\n  ", failures));
    }

    private static bool Matches(string file, byte[] bytes) =>
        !Integrity.TryGetValue(file, out var expected) || EngineCache.Integrity(bytes) == expected;

    // Under a name of its own and then renamed, as two test programs can fill one folder. A folder that cannot be written costs
    // the next run a download and this one nothing.
    private void Keep(string path, byte[] bytes)
    {
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(directory);
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(temp); } catch (Exception again) when (again is IOException or UnauthorizedAccessException) { /* left behind */ }
        }
    }

    private static string DefaultDirectory() =>
        Environment.GetEnvironmentVariable(DirectoryVariable) is { Length: > 0 } given
            ? given
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create),
                "Kronikol", "plantuml-js-tests", Cdn.Split('@')[^1]);

    internal static byte[] Download(string url)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(1) };
        return http.GetByteArrayAsync(url).GetAwaiter().GetResult();
    }
}
