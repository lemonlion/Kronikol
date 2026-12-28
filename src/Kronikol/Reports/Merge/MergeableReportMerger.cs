using System.Globalization;
using Kronikol.ComponentDiagram;
using static Kronikol.DefaultDiagramsFetcher;

namespace Kronikol.Reports.Merge;

/// <summary>
/// Combines several <see cref="MergeableReport"/>s — typically produced by parallel CI runners each
/// executing a disjoint subset of the test suite — into a single report equivalent to one produced
/// had all tests run together.
/// </summary>
public static class MergeableReportMerger
{
    /// <summary>Merges the supplied reports into one. Throws if the sequence is empty.</summary>
    public static MergeableReport Merge(IReadOnlyList<MergeableReport> reports)
    {
        if (reports is null || reports.Count == 0)
            throw new ArgumentException("At least one report is required to merge.", nameof(reports));

        reports = DisambiguateRuntimeIds(reports);
        var (kept, duplicateDiagnostics) = DropWhatWasAlreadySupplied(reports);
        reports = kept;

        var interactions = reports.SelectMany(r => r.Interactions).ToArray();
        var serviceId = reports.Select(r => r.ServiceId).Distinct(StringComparer.Ordinal).Count() == 1 ? reports[0].ServiceId : null;
        var partyDiagnostics = new List<DiagnosticEntry>();
        var parties = MergeParties(reports, interactions, serviceId, partyDiagnostics);
        var templateDiagnostics = new List<DiagnosticEntry>();
        var shapeTemplates = MergeShapeTemplates(reports, templateDiagnostics);
        var (plantUmlServer, noPlantUmlServerBecause) = MergePlantUmlServer(reports);
        // A report that cannot say votes neither way on how a page looks, where on the server it keeps the pictures out.
        var optionsSet = ReportOptionsData.Agreed(reports.Select(r => r.OptionsSet), out var optionsDiffering);

        return new MergeableReport
        {
            KronikolVersion = reports[0].KronikolVersion,

            // Only when every shard agrees. Shards of one run share a suite, and that is the case this
            // carries; shards of DIFFERENT suites have no single answer, and inventing one would re-key
            // every scenario in the merged file to a suite half of them never belonged to. Null there is
            // the honest answer and reproduces the pre-3.1.0 ids, which is also the only id scheme two
            // different suites ever shared.
            Suite = reports.Select(r => r.Suite).Distinct(StringComparer.Ordinal).Count() == 1
                ? reports[0].Suite
                : null,

            StartTime = reports.Min(r => r.StartTime),
            EndTime = reports.Max(r => r.EndTime),
            Features = MergeFeatures(reports),
            Diagrams = MergeDiagrams(reports),
            ComponentRelationships = MergeRelationships(reports),
            InternalFlowSegments = MergeMap(reports.Select(r => r.InternalFlowSegments)),
            WholeTestFlow = MergeMap(reports.Select(r => r.WholeTestFlow)),
            WholeTestVisualization = reports
                .Select(r => r.WholeTestVisualization)
                .FirstOrDefault(v => v != WholeTestFlowVisualization.None),
            CiMetadata = ReconcileCiMetadata(reports),
            RunIds = RunIdsOf(reports),

            // Only when every shard agrees, for the same reason `Suite` above is: there is no single
            // answer otherwise, and the merging machine's own environment is not one of the candidates.
            // A shard that recorded none contributes a null, which fails the test - that is deliberate,
            // since one shard's environment does not describe a shard that never said.
            Environment = reports.Select(r => r.Environment).Distinct().Count() == 1
                ? reports[0].Environment
                : null,
            // The traffic simply concatenates - no dedup here, because a request and its response
            // deliberately share one RequestResponseId. A scenario the merge was given twice has already
            // lost its second copy's traffic above, which is the only duplication there ever was.
            Interactions = interactions,
            // Kept only when every shard has the same one, a shard without one included, as Suite is (#190).
            ServiceId = serviceId,
            Parties = parties,
            ShapeTemplates = shapeTemplates,
            PlantUmlServer = plantUmlServer,
            NoPlantUmlServerBecause = noPlantUmlServerBecause,
            OptionsSet = optionsSet,
            OptionsDiffering = optionsDiffering,
            PayloadsCompressed = reports.Any(r => r.PayloadsCompressed),
            FileCompressed = reports.Any(r => r.FileCompressed),
            StepPaths = MergeByScenario(reports.Select(r => r.StepPaths)),
            // Each shard's own marks, carried: never recomputed over the merged calls (plans/WARM_UP_PLAN.md 4.3).
            WarmUp = MergeWarmUp(reports.Select(r => r.WarmUp)),
            Annotations = MergeByScenario(reports.Select(r => r.Annotations)),
            Diagnostics = [.. reports.SelectMany(r => r.Diagnostics), .. duplicateDiagnostics, .. DisagreementDiagnostics(reports), .. partyDiagnostics, .. templateDiagnostics]
        };
    }

    /// <summary>
    /// The PlantUML server every report names, or none and why. The address of a CI summary's picture holds the diagram's source, captured
    /// bodies and all, so the server is never a guess (plans/MERGE_AS_ONE_RUN_PLAN.md 2.7): one report that does not say, from an older
    /// Kronikol, may be the one whose run was given a server of its own because its bodies must not leave the building.
    /// </summary>
    private static (string? Server, string? Because) MergePlantUmlServer(IReadOnlyList<MergeableReport> reports)
    {
        var silent = reports.Count(r => r.PlantUmlServer is null);
        if (silent > 0)
            return (null, SaysNoPlantUmlServer(silent, reports.Count));
        var servers = reports.Select(r => r.PlantUmlServer!).Distinct(StringComparer.Ordinal).ToList();
        return servers.Count == 1
            ? (servers[0], null)
            : (null, $"the reports' runs use {servers.Count} different PlantUML servers ({string.Join(", ", servers.Select(s => s.Length > 0 ? s : "none"))})");
    }

    /// <summary>Why a summary of <paramref name="reports"/> reports has no pictures where <paramref name="silent"/> of them do not say which server their run uses.</summary>
    internal static string SaysNoPlantUmlServer(int silent = 1, int reports = 1) =>
        (reports == 1 ? "the report does not say which PlantUML server its run uses"
            : silent == 1 ? $"1 of {reports} reports does not say which PlantUML server its run uses"
            : $"{silent} of {reports} reports do not say which PlantUML server their run uses")
        + $" (a mergeable report says it since Kronikol {PlantUmlServerSaidSince})";

    /// <summary>The release that began to write <see cref="MergeableReport.PlantUmlServer"/>.</summary>
    internal const string PlantUmlServerSaidSince = "5.37.1";

    /// <summary>
    /// The shards' HistoryShapeTemplates (#192, plan 4.5): kept when every shard records the same ones, and none otherwise,
    /// said by a diagnostic naming the shards of each set, as <c>history record</c>'s fold blanks a run whose shards were
    /// fingerprinted under different rules. A shard that records none counts as a set of its own: its run had no rules, or
    /// was made before a report could say.
    /// </summary>
    private static IReadOnlyList<History.HistoryShapeTemplate>? MergeShapeTemplates(IReadOnlyList<MergeableReport> reports, List<DiagnosticEntry> diagnostics)
    {
        var sets = reports
            .Select((report, i) => (Number: i + 1, Rules: report.ShapeTemplates ?? []))
            .GroupBy(x => string.Join("\n", x.Rules.Select(t => t.Pattern + "\u001f" + t.Placeholder)), StringComparer.Ordinal)
            .ToList();
        if (sets.Count == 1)
            return sets[0].First().Rules is { Count: > 0 } agreed ? agreed : null;

        var described = sets.Select(set =>
        {
            var numbers = set.Select(x => x.Number).ToList();
            var who = numbers.Count == 1
                ? $"report {numbers[0]} records"
                : $"reports {string.Join(", ", numbers.SkipLast(1))} and {numbers[^1]} record";
            var rules = set.First().Rules;
            return rules.Count == 0
                ? $"{who} none"
                : $"{who} {rules.Count} {(rules.Count == 1 ? "rule" : "rules")} ({History.HistoryShapeRules.Create(rules)?.Hash})";
        });
        diagnostics.Add(new DiagnosticEntry(DiagnosticKind.Other,
            $"Merged {reports.Count} reports that do not record the same HistoryShapeTemplates, so the merged report records none, "
            + "and a query of it templates a route by the built-in rules only: " + string.Join("; ", described) + "."));
        return null;
    }

    /// <summary>
    /// The shards' parties blocks as one (#190, plans/PARTY_IDENTITY_PLAN.md §5.6), or null when no shard declared
    /// anything. A field the shards that list a party agree on is kept; one they disagree on is left out, and a kind
    /// they disagree on is unknown, each said by a <see cref="DiagnosticKind.PartyDisagreement"/> naming the shards. What
    /// a shard declared or observed stays so; what it inferred is inferred again over the merged calls.
    /// </summary>
    private static IReadOnlyList<Kronikol.Parties.Party>? MergeParties(IReadOnlyList<MergeableReport> reports, Tracking.RequestResponseLog[] interactions, string? serviceId, List<DiagnosticEntry> diagnostics)
    {
        var declaring = reports.Select((report, i) => (Report: report, Number: i + 1)).Where(x => x.Report.Parties is not null).ToList();
        if (declaring.Count == 0)
            return null;

        var calls = Kronikol.Parties.PartiesReport.CallsOf(interactions).ToList();
        var named = new HashSet<string>(calls.SelectMany(c => new[] { c.Caller, c.Service }), StringComparer.Ordinal);
        var descriptors = new List<Kronikol.Parties.PartyDescriptor>();
        var observed = new List<Kronikol.Parties.TestClientObservation>();
        var unknown = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in declaring.SelectMany(x => x.Report.Parties!).Select(p => p.Name).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            if (!named.Contains(name))
                continue;
            var rows = declaring.SelectMany(x => x.Report.Parties!.Where(p => p.Name == name).Select(p => (x.Number, Row: p))).ToList();

            string? Agreed(string field, Func<Kronikol.Parties.Party, string?> value)
            {
                var said = rows.Where(r => value(r.Row) is not null).GroupBy(r => value(r.Row)!, StringComparer.Ordinal).ToList();
                if (said.Count <= 1)
                    return said.Count == 1 ? said[0].Key : null;
                diagnostics.Add(new DiagnosticEntry(DiagnosticKind.PartyDisagreement,
                    $"Merged reports do not agree on the {field} of \"{name}\", so the merged report leaves it out: "
                    + string.Join("; ", said.Select(g => $"{(g.Count() == 1 ? "report" : "reports")} {string.Join(", ", g.Select(r => r.Number))} say \"{g.Key}\"")) + "."));
                return null;
            }

            var id = Agreed("id", p => p.Id);
            var note = Agreed("note", p => p.Note);
            var known = rows.Where(r => r.Row.KindSource is Kronikol.Parties.PartyKindSource.Declared or Kronikol.Parties.PartyKindSource.Observed).ToList();
            var kind = known.Count == 0 ? null : Agreed("kind", p => known.Any(r => ReferenceEquals(r.Row, p)) ? Kronikol.Parties.PartiesReport.KindName(p.Kind) : null);
            if (known.Count > 0 && kind is null)
                unknown.Add(name);

            Kronikol.Parties.PartyKind? declaredKind = null;
            if (kind is not null && Kronikol.Parties.PartiesFile.TryParseKind(kind, out var parsedKind))
            {
                if (known.All(r => r.Row.KindSource == Kronikol.Parties.PartyKindSource.Observed) && parsedKind is Kronikol.Parties.PartyKind.Test or Kronikol.Parties.PartyKind.UnderTest)
                    observed.Add(parsedKind == Kronikol.Parties.PartyKind.Test ? new(name, [], null) : new("", [name], null));
                else
                    declaredKind = parsedKind;
            }
            if (id is not null || note is not null || declaredKind is not null)
                descriptors.Add(new Kronikol.Parties.PartyDescriptor(name) { Id = id, Kind = declaredKind, Note = note });
        }

        // The shards said what their own checks found; the merged table is resolved again only for its rows.
        var table = Kronikol.Parties.PartyResolver.Resolve(calls, new Kronikol.Parties.PartyDeclarations(serviceId, descriptors, [], []), new Kronikol.Parties.PartyObservations(observed));
        return table.Parties.Select(p => unknown.Contains(p.Name) ? p with { Kind = Kronikol.Parties.PartyKind.Unknown, KindSource = null } : p).ToList();
    }

    /// <summary>The shards' warm-up marks, unioned: a call's id is a Guid and a scenario's is unique once
    /// <see cref="DisambiguateRuntimeIds"/> has run, so the first entry wins as it does for every side table.</summary>
    private static WarmUpResult MergeWarmUp(IEnumerable<WarmUpResult> sources)
    {
        var calls = new Dictionary<Guid, WarmUpMark>();
        var scenarios = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var source in sources)
        {
            foreach (var (id, mark) in source.Calls)
                calls.TryAdd(id, mark);
            foreach (var (id, ms) in source.ScenarioMs)
                scenarios.TryAdd(id, ms);
        }
        return calls.Count == 0 && scenarios.Count == 0 ? WarmUpResult.None : new WarmUpResult(calls, scenarios);
    }

    /// <summary>A shard's marks without the scenarios the merge dropped, and without those scenarios' calls.</summary>
    private static WarmUpResult WithoutScenarios(WarmUpResult warmUp, Tracking.RequestResponseLog[] interactions, HashSet<string> dropped)
    {
        if (warmUp.Calls.Count == 0 && warmUp.ScenarioMs.Count == 0)
            return warmUp;
        var droppedCalls = interactions.Where(i => dropped.Contains(i.TestId)).Select(i => i.RequestResponseId).ToHashSet();
        return new WarmUpResult(
            warmUp.Calls.Where(e => !droppedCalls.Contains(e.Key)).ToDictionary(e => e.Key, e => e.Value),
            warmUp.ScenarioMs.Where(e => !dropped.Contains(e.Key)).ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal));
    }

    /// <summary>
    /// Unions per-scenario side tables. Runtime ids are unique across the merge once
    /// <see cref="DisambiguateRuntimeIds"/> has run, so a collision is two entries for one scenario and
    /// the first wins, matching how the scenarios themselves merge.
    /// </summary>
    private static IReadOnlyDictionary<string, T> MergeByScenario<T>(IEnumerable<IReadOnlyDictionary<string, T>> sources)
    {
        var merged = new Dictionary<string, T>(StringComparer.Ordinal);
        foreach (var source in sources)
            foreach (var entry in source)
                merged.TryAdd(entry.Key, entry.Value);
        return merged;
    }

    /// <summary>
    /// Groups features by display name so a feature split across multiple runners is recombined into
    /// one, with its scenarios concatenated, and two features whose lanes made their names by the name
    /// their ids key on, so two shards that spell one differently (one with <c>TitleWords</c>, one without)
    /// are one feature too. Feature order is alphabetical to match the report's own ordering. Nothing is
    /// deduplicated here: <see cref="DropWhatWasAlreadySupplied"/> has already removed every scenario the
    /// merge was given twice, together with everything hung off it.
    /// </summary>
    private static Feature[] MergeFeatures(IReadOnlyList<MergeableReport> reports)
    {
        var byName = new Dictionary<string, Feature>(StringComparer.Ordinal);
        // Only names a lane made (plans/TITLES_AS_WRITTEN_PLAN.md 4.5): two Gherkin titles that differ only in case are
        // two features with one key.
        var byKey = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var feature in reports.SelectMany(r => r.Features))
        {
            var name = byName.ContainsKey(feature.DisplayName) || !feature.NameGenerated
                || !byKey.TryGetValue(ScenarioStableId.FeatureKey(feature), out var paired)
                ? feature.DisplayName
                : paired;
            if (feature.NameGenerated)
                byKey.TryAdd(ScenarioStableId.FeatureKey(feature), name);
            if (!byName.TryGetValue(name, out var existing))
            {
                byName[name] = feature;
                continue;
            }

            // The tags both halves give the feature stay the feature's; each half's others move onto its own scenarios,
            // so no scenario gains or loses a tag (plans/TAGS_PLAN.md §4.13, F22): the tests NDJSON lane lifts per
            // shard the tags that shard's scenarios share, and the first shard's set held tags another's lacked.
            var shared = ScenarioTags.Shared([existing.Tags, feature.Tags]);
            byName[name] = existing with
            {
                NameGenerated = existing.NameGenerated && feature.NameGenerated,
                Scenarios = [.. WithFeatureTags(existing.Scenarios, existing.Tags, shared), .. WithFeatureTags(feature.Scenarios, feature.Tags, shared)],
                Endpoint = existing.Endpoint ?? feature.Endpoint,
                SourceFile = existing.SourceFile ?? feature.SourceFile,
                Description = existing.Description ?? feature.Description,
                Tags = shared.Length > 0 ? shared : null
            };
        }

        // in the order a single report puts its features (ReportGenerator orders them by name with the same comparer), so a
        // merged report hands out anchors and addresses as each shard's own did
        return byName.Keys.OrderBy(n => n, StringComparer.CurrentCulture).Select(n => byName[n]).ToArray();
    }

    /// <summary>
    /// A half's scenarios, each given the tags its feature had that the merged feature does not keep, ahead of its own,
    /// so its effective tags hold what they held.
    /// </summary>
    internal static IEnumerable<Scenario> WithFeatureTags(Scenario[] scenarios, string[]? featureTags, string[] kept)
    {
        var moved = (featureTags ?? []).Except(kept, ScenarioTags.Comparer).ToArray();
        return moved.Length == 0 ? scenarios : scenarios.Select(s => s with { Tags = ScenarioTags.Merge(moved, s.Tags) });
    }

    /// <summary>
    /// Drops every scenario the merge has already been given, and every shard that had nothing else.
    /// </summary>
    /// <remarks>
    /// <para>Scenarios used to be deduplicated where the features were unioned, and only there. The
    /// second copy's traffic, diagrams and component-diagram counts were not: the same shard supplied
    /// twice - a CI artifact downloaded into two folders, yesterday's merged file left in the directory
    /// being merged, the merge's own output fed back in - kept one scenario and gave it every interaction
    /// twice, two identical diagrams, and a component diagram reading "16 calls across 6 tests" where the
    /// run made 8 across 3. Nothing said so. Dropping the copy in one place, with everything keyed to it,
    /// is what makes the rest of the merge a plain concatenation.</para>
    ///
    /// <para>What tells a copy from a second run is the scenario's content, not its runtime id. The id
    /// looked like the obvious key and the invariant written beside it said "a scenario id belongs to
    /// exactly one shard, so a collision means the same runner's output was supplied twice". That is
    /// false for the frameworks most likely to be sharded: NUnit's id is a per-process sequential counter
    /// (this repository's own NUnit report contains <c>"id": "0-1002"</c>), so every shard process mints
    /// the same ids for entirely different tests, and a shard whose test failed merged green.</para>
    ///
    /// <para>And the content includes how the run ENDED. Two shards that both ran one scenario - an
    /// overlapping partition, a failed shard re-run beside its first attempt - are two runs, with
    /// different results or (almost always) different durations, and both are kept: first-wins would
    /// hide whichever one failed. A copy has the same result, timing and message, because it is the same
    /// bytes. Retries inside one shard differ by attempt, and stay, as they do in the single-run report.
    /// </para>
    /// </remarks>
    private static (IReadOnlyList<MergeableReport> Kept, IReadOnlyList<DiagnosticEntry> Diagnostics) DropWhatWasAlreadySupplied(
        IReadOnlyList<MergeableReport> reports)
    {
        // The report that first supplied each scenario: a report's own two rows that look alike are two rows, as its run wrote
        // them, and only a later report's copy is one already supplied.
        var keptOf = new Dictionary<string, int>(StringComparer.Ordinal);
        var shardsThatRan = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);
        var kept = new List<MergeableReport>(reports.Count);
        var dropped = 0;
        var skippedShards = 0;

        for (var index = 0; index < reports.Count; index++)
        {
            var report = reports[index];
            var heldHere = new Dictionary<string, int>(StringComparer.Ordinal);
            var survivors = 0;
            var survivorIds = new HashSet<string>(StringComparer.Ordinal);
            var duplicateIds = new HashSet<string>(StringComparer.Ordinal);
            var features = new List<Feature>(report.Features.Length);

            foreach (var feature in report.Features)
            {
                var scenarios = new List<Scenario>(feature.Scenarios.Length);
                foreach (var scenario in feature.Scenarios)
                {
                    var identity = Identity(report.Suite, feature, scenario);
                    // As many as the fullest report held, whichever comes first: a copy adds none, and a report's own look-alike rows stay.
                    var held = heldHere[identity] = heldHere.GetValueOrDefault(identity) + 1;
                    if (held <= keptOf.GetValueOrDefault(identity))
                    {
                        duplicateIds.Add(scenario.Id);
                        continue;
                    }
                    keptOf[identity] = held;

                    scenarios.Add(scenario);
                    survivors++;
                    survivorIds.Add(scenario.Id);

                    // A scenario that is not a test is each shard's own (an ingest folds the traffic it could not attribute),
                    // so two of them are no test that ran twice.
                    if (scenario.NotATest)
                        continue;
                    var what = WhatItIs(report.Suite, feature, scenario);
                    if (!shardsThatRan.TryGetValue(what, out var shards))
                        shardsThatRan[what] = shards = [];
                    shards.Add(index);
                }

                if (scenarios.Count == feature.Scenarios.Length)
                    features.Add(feature);
                else if (scenarios.Count > 0)
                    features.Add(feature with { Scenarios = scenarios.ToArray() });
            }

            if (duplicateIds.Count == 0)
            {
                kept.Add(report);
                continue;
            }

            dropped += report.Features.Sum(f => f.Scenarios.Length) - survivors;
            if (survivors == 0)
            {
                // The whole shard had been seen: its relationships, its diagnostics, everything. It is
                // the same runner's output twice, and the second time contributes nothing.
                skippedShards++;
                continue;
            }

            // Everything on the side travels by runtime id. Within one shard two scenarios can share an
            // id (a retry under NUnit), so an id a survivor still uses is left alone - stripping it would
            // take the survivor's own calls with it.
            duplicateIds.ExceptWith(survivorIds);
            kept.Add(report with
            {
                Features = features.ToArray(),
                // An expired call sits under no scenario and names the one it came from (until 4.16.3 a copy's were kept).
                Interactions = report.Interactions
                    .Where(i => !duplicateIds.Contains(i.TestId) && !(i.ExpiredFromTestId is { } from && duplicateIds.Contains(from)))
                    .ToArray(),
                Diagrams = report.Diagrams.Where(d => !duplicateIds.Contains(d.TestRuntimeId)).ToArray(),
                StepPaths = report.StepPaths.Where(e => !duplicateIds.Contains(e.Key)).ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal),
                WarmUp = WithoutScenarios(report.WarmUp, report.Interactions, duplicateIds),
                Annotations = report.Annotations.Where(e => !duplicateIds.Contains(e.Key)).ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal),
                WholeTestFlow = report.WholeTestFlow.Where(e => !duplicateIds.Contains(e.Key)).ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal)
            });
        }

        var diagnostics = new List<DiagnosticEntry>();
        if (dropped > 0)
            diagnostics.Add(new DiagnosticEntry(
                DiagnosticKind.Other,
                $"{dropped} scenario(s) were supplied twice with the same result and timing - the same runner's output given to the merge more than once - and were counted once"
                + (skippedShards > 0 ? $"; {skippedShards} shard(s) contained nothing else and were skipped." : ".")));

        var overlapping = shardsThatRan.Count(entry => entry.Value.Count > 1);
        if (overlapping > 0)
            diagnostics.Add(new DiagnosticEntry(
                DiagnosticKind.Other,
                $"{overlapping} scenario(s) ran in more than one shard with different results or timings; every run of them is kept, "
                + "so the merged report holds more scenarios than the suite. Shards of one run should partition it."));

        return (kept, diagnostics);
    }

    /// <summary>
    /// Gives every distinct scenario a runtime id that is unique across the whole merge, rewriting the
    /// side tables that are keyed by it.
    /// </summary>
    /// <remarks>
    /// <para>Everything hung off a scenario travels by its runtime id: its captured traffic, its step
    /// paths, its annotations and its diagrams. A runtime id is a per-PROCESS value - NUnit's is a
    /// sequential counter, and <see cref="ScenarioStableId"/>'s own documentation says the id "varies by
    /// test framework and can be randomised" - so two shards routinely mint the same one for different
    /// tests. Once the merge stopped deleting the second of those, both survived under one id and each
    /// of them acquired ALL of both scenarios' calls.</para>
    ///
    /// <para>Renumbering loses little. The runtime id has no meaning outside the process that minted it, and
    /// <c>stableId</c>, which every cross-run comparison uses, is computed from the scenario's content and is
    /// untouched. Since 5.23.0 <c>kronikol query</c> takes the id as <c>id:&lt;id&gt;</c> (#184) and prints it on
    /// every scenario row, so a renamed scenario answers to <c>id:&lt;id&gt;#N</c>; a refused <c>id:</c> names the
    /// renamed ones, and a host checks its own run's report, whose ids are as its framework minted them. Only
    /// genuine collisions are renumbered - a scenario whose id is not already taken keeps it - so the
    /// ordinary merge, and every report written by a framework with globally unique ids, is unchanged.
    /// </para>
    /// </remarks>
    private static IReadOnlyList<MergeableReport> DisambiguateRuntimeIds(IReadOnlyList<MergeableReport> reports)
    {
        // Which identity claimed each id first. A second claim by the SAME identity is the same scenario
        // arriving twice and keeps the id; a second claim by a different one is the collision.
        var owner = new Dictionary<string, string>(StringComparer.Ordinal);
        var rewritten = new List<MergeableReport>(reports.Count);
        var collisions = 0;

        foreach (var report in reports)
        {
            var renames = new Dictionary<string, string>(StringComparer.Ordinal);

            foreach (var feature in report.Features)
            foreach (var scenario in feature.Scenarios)
            {
                var identity = Identity(report.Suite, feature, scenario);
                if (!owner.TryGetValue(scenario.Id, out var taken))
                {
                    owner[scenario.Id] = identity;
                    continue;
                }

                if (string.Equals(taken, identity, StringComparison.Ordinal))
                    continue;

                var fresh = $"{scenario.Id}#{++collisions}";
                while (owner.ContainsKey(fresh))
                    fresh = $"{scenario.Id}#{++collisions}";

                owner[fresh] = identity;
                renames[scenario.Id] = fresh;
            }

            rewritten.Add(renames.Count == 0 ? report : Rename(report, renames));
        }

        return rewritten;
    }

    /// <summary>One shard with some of its scenario ids rewritten, in the scenario and in every side table keyed by it.</summary>
    private static MergeableReport Rename(MergeableReport report, Dictionary<string, string> renames)
    {
        string Id(string id) => renames.TryGetValue(id, out var fresh) ? fresh : id;

        return report with
        {
            Features = report.Features
                .Select(f => f with { Scenarios = f.Scenarios.Select(s => renames.TryGetValue(s.Id, out var fresh) ? s with { Id = fresh } : s).ToArray() })
                .ToArray(),
            // expiredFrom names a scenario too: an expired call follows its own shard's scenario, which until 4.7.3
            // kept the old id and was counted against the other shard's.
            Interactions = report.Interactions
                .Select(i => i with { TestId = Id(i.TestId), ExpiredFromTestId = i.ExpiredFromTestId is { } from ? Id(from) : null })
                .ToArray(),
            Diagrams = report.Diagrams.Select(d => d with { TestRuntimeId = Id(d.TestRuntimeId) }).ToArray(),
            StepPaths = report.StepPaths.ToDictionary(e => Id(e.Key), e => e.Value, StringComparer.Ordinal),
            // A mark names its scenario too: the page lists a scenario's calls in its tooltips by it, so a mark left on the
            // old id was listed under the other shard's scenario, and the renamed one listed none (until 4.16.3).
            WarmUp = report.WarmUp.Calls.Count == 0 && report.WarmUp.ScenarioMs.Count == 0
                ? report.WarmUp
                : new WarmUpResult(
                    report.WarmUp.Calls.ToDictionary(e => e.Key, e => e.Value with { ScenarioId = Id(e.Value.ScenarioId) }),
                    report.WarmUp.ScenarioMs.ToDictionary(e => Id(e.Key), e => e.Value, StringComparer.Ordinal)),
            Annotations = report.Annotations.ToDictionary(e => Id(e.Key), e => e.Value, StringComparer.Ordinal),
            InternalFlowSegments = report.InternalFlowSegments.ToDictionary(e => Id(e.Key), e => e.Value, StringComparer.Ordinal),
            WholeTestFlow = report.WholeTestFlow.ToDictionary(e => Id(e.Key), e => e.Value, StringComparer.Ordinal)
        };
    }

    /// <summary>
    /// What a scenario IS: the value <see cref="ScenarioStableId"/> hashes, under the suite the shard
    /// recorded. The suite is part of it because two suites can each hold an "Orders / Place order" and
    /// those are two scenarios, not one that ran twice - which is also why the merged report drops the
    /// suite when the shards disagree rather than picking one.
    /// </summary>
    private static string WhatItIs(string? suite, Feature feature, Scenario scenario) =>
        ScenarioStableId.For(suite, feature, scenario);

    /// <summary>
    /// What a scenario is AND how its run went - the key that tells "the same run twice" from "two runs of
    /// the same scenario". Two shards that both ran a scenario differ in result, attempt, duration or
    /// message, almost always in the duration alone; a copy of one shard differs in none of them.
    /// </summary>
    private static string Identity(string? suite, Feature feature, Scenario scenario) =>
        string.Join((char)31,
            WhatItIs(suite, feature, scenario),
            scenario.Attempt?.ToString(CultureInfo.InvariantCulture) ?? "",
            scenario.Result.ToString(),
            ComparedTicks(scenario.Duration),
            scenario.ErrorMessage ?? "");

    /// <summary>
    /// A duration as every copy of its scenario has it. Until 5.36.5 a merge read one duration in nineteen a tick short and wrote
    /// it on so, and a merge of that one could cut it again. Both sides are cut here as those versions cut, until nothing more
    /// comes off, so that a file they merged is still told as a copy of its shards however often it was merged.
    /// </summary>
    private static string ComparedTicks(TimeSpan? duration)
    {
        if (duration is not { } value)
            return "";

        while ((long)(value.TotalSeconds * TimeSpan.TicksPerSecond) is var cut && cut != value.Ticks)
            value = TimeSpan.FromTicks(cut);
        return value.Ticks.ToString(CultureInfo.InvariantCulture);
    }

    private static DiagramAsCode[] MergeDiagrams(IReadOnlyList<MergeableReport> reports)
    {
        var seen = new HashSet<(string, string)>();
        var result = new List<DiagramAsCode>();
        foreach (var d in reports.SelectMany(r => r.Diagrams))
            if (seen.Add((d.TestRuntimeId, d.CodeBehind)))
                result.Add(d);
        return result.ToArray();
    }

    /// <summary>
    /// Re-aggregates component relationships across reports. Runners execute disjoint test subsets, so
    /// call counts and test counts sum exactly; method sets are unioned.
    /// </summary>
    /// <remarks>
    /// A shard's relationships are the counts its own run computed, under its own participant filter,
    /// and cannot be recomputed here from the traffic without that filter - which is why they are summed
    /// rather than rebuilt. The sum is exact once <see cref="DropWhatWasAlreadySupplied"/> has removed
    /// every shard that was the same runner's output twice: that was the case in which one label read
    /// "16 calls across 6 tests" for a run that made 8 across 3.
    /// </remarks>
    private static ComponentRelationship[] MergeRelationships(IReadOnlyList<MergeableReport> reports)
    {
        var byKey = new Dictionary<(string, string, string), ComponentRelationship>();

        foreach (var rel in reports.SelectMany(r => r.ComponentRelationships))
        {
            var key = (rel.Caller, rel.Service, rel.Protocol);
            if (!byKey.TryGetValue(key, out var existing))
            {
                byKey[key] = rel with { Methods = new HashSet<string>(rel.Methods) };
            }
            else
            {
                var methods = new HashSet<string>(existing.Methods);
                methods.UnionWith(rel.Methods);
                byKey[key] = existing with
                {
                    Methods = methods,
                    CallCount = existing.CallCount + rel.CallCount,
                    TestCount = existing.TestCount + rel.TestCount,
                    DependencyCategory = existing.DependencyCategory ?? rel.DependencyCategory
                };
            }
        }

        return byKey.Values.ToArray();
    }

    private static Dictionary<string, T> MergeMap<T>(IEnumerable<Dictionary<string, T>> maps)
    {
        // First wins, matching MergeByScenario and matching how the scenarios themselves merge. This was
        // last-wins, so one surviving scenario could take its verdict, steps and annotations from the
        // first shard and its internal-flow segment and whole-test flow from the second - a chimera of
        // two runs under one id, with no rule saying which half came from where. Ids are unique across
        // disjoint runners and DisambiguateRuntimeIds now makes that true even when the frameworks
        // disagree, so in practice nothing collides; where something does, one shard is better than two.
        var result = new Dictionary<string, T>();
        foreach (var map in maps)
            foreach (var kvp in map)
                result.TryAdd(kvp.Key, kvp.Value);
        return result;
    }

    /// <summary>
    /// What the merge itself has to report about the merge: that the shards did not agree on the
    /// environment, the suite or the CI run, so the merged file records none, or the first.
    /// </summary>
    /// <remarks>
    /// Dropping the key is the honest answer, but silence is only honest if a reader can find out why
    /// nothing was said. The distinct environments go in the message rather than into a widened
    /// <c>environment</c> value, which keeps that key's declared shape - an object of exactly os and
    /// runtime - and so needs no format version bump. A shard that recorded none is listed as such,
    /// because "one shard did not say" is the reason as often as "they ran on different machines".
    /// </remarks>
    private static IEnumerable<DiagnosticEntry> DisagreementDiagnostics(IReadOnlyList<MergeableReport> reports)
    {
        var environments = reports.Select(r => r.Environment).Distinct().ToArray();
        if (environments.Length > 1)
        {
            var described = environments.Select(e => e is null ? "(not recorded)" : $"{e.Os} / {e.Runtime}");

            yield return new DiagnosticEntry(
                DiagnosticKind.Other,
                $"Merged {reports.Count} reports that do not agree on the environment, so the merged report records none. "
                + "Seen: " + string.Join("; ", described) + ".");
        }

        // Dropping the suite is not a cosmetic loss. ScenarioStableId folds it into the hash, so a
        // merged report with no suite re-keys EVERY scenario in it - the ids match neither the shards
        // it came from nor a baseline promoted from an earlier run of the same suite, and `diff` then
        // reports every scenario as both new and gone. That happened in silence.
        var suites = reports.Select(r => r.Suite).Distinct(StringComparer.Ordinal).ToArray();
        if (suites.Length > 1)
            yield return new DiagnosticEntry(
                DiagnosticKind.Other,
                $"Merged {reports.Count} reports from {suites.Length} different suites, so the merged report records none "
                + "and every stableId in it is computed without one — they will not match either the shards or a baseline. "
                + "Seen: " + string.Join("; ", suites.Select(x => x is null ? "(not recorded)" : x)) + ".");

        // Run identity, same argument. The first shard's commit and branch were taken for the whole
        // merge with nothing said, so a merge of artifacts from two builds looked like one build.
        var runs = reports.Select(r => r.CiMetadata)
            .Where(m => m is not null)
            .Select(m => $"{m!.CommitSha ?? "(no commit)"}@{m.Branch ?? "(no branch)"}")
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (runs.Length > 1)
            yield return new DiagnosticEntry(
                DiagnosticKind.Other,
                $"Merged reports from {runs.Length} different CI runs; the merged report records the first. "
                + "Seen: " + string.Join("; ", runs) + ".");
    }

    /// <summary>
    /// Picks the first report that captured CI metadata. Runners in the same workflow share repository,
    /// branch and commit, so the first non-null record represents the combined run; when they do not,
    /// <see cref="DisagreementDiagnostics"/> says so.
    /// </summary>
    private static CiMetadata? ReconcileCiMetadata(IReadOnlyList<MergeableReport> reports) =>
        reports.Select(r => r.CiMetadata).FirstOrDefault(m => m is not null);

    /// <summary>
    /// The ids the shards' runs are recorded under (#230), each once, the run that ended last at the end: a merged report is all of
    /// those runs, and its history ends at the newest. A shard that does not say, from an older Kronikol, counts under the id its CI
    /// variables give, which tells the shards of a re-run from those it did not run again. Where no shard says and they all give one
    /// id there is nothing to add: the merged file's own CI variables give it too, and where the host had set an id of its own a reader
    /// can still look for the run by what it holds.
    /// </summary>
    private static IReadOnlyList<string> RunIdsOf(IReadOnlyList<MergeableReport> reports)
    {
        var ids = reports
            .Select(report => (report.EndTime, Ids: report.RunIds.Count > 0 ? report.RunIds
                : History.HistoryRunBuilder.CiRunId(report.CiMetadata) is { } given ? [given] : (IReadOnlyList<string>)[]))
            .Where(report => report.Ids.Count > 0)
            // By name where two ended together, so that the order the files were given in decides nothing.
            .OrderBy(report => report.EndTime).ThenBy(report => report.Ids[^1], StringComparer.Ordinal)
            .SelectMany(report => report.Ids)
            .ToList();
        var newestLast = ids.Where((id, i) => ids.LastIndexOf(id) == i).ToArray();
        return newestLast.Length == 1 && reports.All(report => report.RunIds.Count == 0) ? [] : newestLast;
    }
}
