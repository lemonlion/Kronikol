using System.Collections.Concurrent;
using Kronikol.Tool;
using static Kronikol.Tests.History.RunIdentityWorld;

namespace Kronikol.Tests.History;

/// <summary>
/// One run as every reader reads it, before and after it is recorded, for each place an id comes from and for a report that says which
/// run it is and one that does not. Made once for all the facts that ask about it, since it takes a run and two merges.
///
/// <para>Six runs are recorded before it, in which everything passes but Refund order, which has failed in the last two. The run
/// changes something for every verdict history gives: Place order breaks and Refund order is fixed, Track order calls a service nobody
/// called before, New scenario is new and Old scenario is gone, and Cancel order is slow and List orders makes its call twice, each for
/// the first time, which is nothing until it has happened in two runs.</para>
/// </summary>
internal sealed class RunIdentityReadings
{
    private static readonly ConcurrentDictionary<(string Kind, bool OlderLibrary), Lazy<RunIdentityReadings>> Made = new();

    public static RunIdentityReadings Of(string kind, bool olderLibrary) =>
        Made.GetOrAdd((kind, olderLibrary), key => new Lazy<RunIdentityReadings>(() => new RunIdentityReadings(key.Kind, key.OlderLibrary))).Value;

    public static readonly Ran Place = new("Place order", Calls: ["GET /menu Menu", "POST /orders Orders"]);
    public static readonly Ran Refund = new("Refund order", Calls: "POST /refunds Payments");
    private static readonly Ran Cancel = new("Cancel order", Calls: "DELETE /orders/1 Orders");
    private static readonly Ran List = new("List orders", Calls: "GET /orders Orders");
    private static readonly Ran Track = new("Track order", Calls: "GET /orders/1 Orders");
    private static readonly Ran Old = new("Old scenario", Calls: "GET /menu Menu");

    public static Ran[] Before(int run) => [.. Steady(), Place, run >= 5 ? Refund.Fails() : Refund, Cancel, List, Track, Old];

    public static readonly Ran[] Seventh =
    [
        .. Steady(), Place.Fails(), Refund, Cancel with { Ms = 1000 }, List with { Calls = ["GET /orders Orders", "GET /orders Orders"] },
        Track with { Calls = ["GET /orders/1 Orders", "GET /prices Pricing"] }, new Ran("New scenario", Calls: "GET /menu Menu")
    ];

    public const string GivenId = "release:7";

    // ─── What was read ─────────────────────────────────────────

    /// <summary>A reader's answer before the run was recorded, and after.</summary>
    public sealed record Twice<T>(T Before, T After);

    public Twice<Merged> Merge { get; }
    public Twice<Said> GateOfTheMerge { get; }
    public Twice<Said> GateOfTheDataFile { get; }
    public Said GateOfTheFolder { get; }
    public Said GateOfTheDataFilesBehaviour { get; }
    public Twice<Said> HistoryOfTheDataFile { get; }
    public Twice<Said> FailuresOfTheDataFile { get; }

    /// <summary>What <c>query history</c> says of the run's folder and of its data file alone, once it is recorded.</summary>
    public (string Folder, string DataFile) Reading { get; }

    /// <summary>An import of the recorded run, from its data file and from the merge, and the ledger's ids after both.</summary>
    public (Said DataFile, Said Merge, string[] Ids, bool LedgerChanged) Import { get; }

    /// <summary>The ledger's ids after an import of the recorded run under an id it is given.</summary>
    public (Said Said, string[] Ids) ImportUnderAGivenId { get; }

    /// <summary>The folder, the data file and the merge read where the run was only ever imported, under an id it is given.</summary>
    public (string Which, Said History, Said Gate)[] ReadOnceImportedUnderAGivenId { get; }

    /// <summary>The run's own service card, and the ones of its data file alone and of the merge.</summary>
    public (string Own, string DataFile, string Merge) Card { get; }

    private RunIdentityReadings(string kind, bool olderLibrary)
    {
        using var world = new RunIdentityWorld();
        for (var run = 1; run <= 6; run++)
            world.Recorded(kind, run, Before(run));
        var six = File.ReadAllText(world.Ledger);
        var env = Env(kind, 7);
        var reports = world.Run(kind, 7, "run7", Seventh);
        var ownCard = File.ReadAllText(Path.Combine(reports, "service.json"));
        if (olderLibrary)
            AsAnOlderLibraryWroteIt(reports);
        var dataFile = world.Copy(reports, "copy");

        var mergeBefore = world.Merge(env, "merged", reports);
        var merged = Path.Combine(Directory.CreateDirectory(world.In("kept")).FullName, Path.GetFileName(mergeBefore.Data));
        File.Copy(mergeBefore.Data, merged);
        Card = (ownCard, CardOf(DataFileOf(dataFile)), File.ReadAllText(Path.Combine(mergeBefore.Folder, "service.json")));
        var gateOfTheMerge = world.History(env, "gate", merged);
        var gateOfTheDataFile = world.History(env, "gate", dataFile);
        var historyOfTheDataFile = world.Query(env, "history", dataFile);
        var failuresOfTheDataFile = world.Query(env, "failures", dataFile);

        Assert.Equal(0, world.History("record", reports).Exit);
        Merge = new(mergeBefore, world.Merge(env, "merged", reports));
        GateOfTheMerge = new(gateOfTheMerge, world.History(env, "gate", merged));
        GateOfTheDataFile = new(gateOfTheDataFile, world.History(env, "gate", dataFile));
        GateOfTheFolder = world.History(env, "gate", reports);
        GateOfTheDataFilesBehaviour = world.History(env, "gate", dataFile, "--fail-on", "behaviour-change");
        HistoryOfTheDataFile = new(historyOfTheDataFile, world.Query(env, "history", dataFile));
        FailuresOfTheDataFile = new(failuresOfTheDataFile, world.Query(env, "failures", dataFile));
        Reading = (world.Reading(env, reports), world.Reading(env, dataFile));

        var recorded = File.ReadAllText(world.Ledger);
        var importOfTheDataFile = world.History("import", dataFile);
        var importOfTheMerge = world.History("import", merged);
        Import = (importOfTheDataFile, importOfTheMerge, world.Ids(), File.ReadAllText(world.Ledger) != recorded);
        ImportUnderAGivenId = (world.History("import", dataFile, "--run-id", GivenId), world.Ids());

        File.WriteAllText(world.Ledger, six);
        Assert.Equal(0, world.History("import", reports, "--run-id", GivenId).Exit);
        ReadOnceImportedUnderAGivenId = [.. new[] { ("the folder", reports), ("the data file", dataFile), ("the merge", merged) }
            .Select(r => (r.Item1, world.Query(env, "history", r.Item2), world.History(env, "gate", r.Item2)))];
    }

    private static string CardOf(string dataFile)
    {
        var (output, error) = (new StringWriter(), new StringWriter());
        Assert.True(CardCommand.Run([dataFile], output, error) == 0, error.ToString());
        return output.ToString();
    }
}
