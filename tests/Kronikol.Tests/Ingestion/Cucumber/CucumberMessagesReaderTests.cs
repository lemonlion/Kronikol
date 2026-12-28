using Kronikol.Ingestion.Cucumber;

namespace Kronikol.Tests.Ingestion.Cucumber;

public class CucumberMessagesReaderTests
{
    [Fact]
    public void Reads_every_envelope_kind_of_the_golden_playwright_bdd_fixture()
    {
        var messages = CucumberFixtures.Read();

        Assert.Equal(2, messages.GherkinDocuments.Count);
        Assert.Equal(6, messages.Pickles.Count);          // 4 scenarios + 2 outline rows
        Assert.Equal(6, messages.TestCases.Count);
        Assert.Equal(8, messages.TestCaseStarted.Count);  // 6 first attempts + 2 retries
        Assert.Equal(8, messages.TestCaseFinished.Count);
        Assert.NotEmpty(messages.TestStepStarted);
        Assert.NotEmpty(messages.TestStepFinished);
        Assert.NotEmpty(messages.Attachments);
        Assert.NotNull(messages.TestRunStarted);
        Assert.NotNull(messages.TestRunFinished);
        Assert.Equal(0, messages.MalformedLines);
        Assert.False(messages.IsEmpty);
    }

    [Fact]
    public void An_envelope_that_holds_half_a_character_is_read()
    {
        // cucumber-js writes its messages with JSON.stringify, which gives half an emoji as an escape.
        var messages = CucumberMessagesReader.Read(new StringReader(
            """{"pickle":{"id":"p1","name":"Says \ud83d\ude00 and \ud83d","steps":[]}}"""));

        Assert.Equal("Says 😀 and \uFFFD", Assert.Single(messages.Pickles).Name);
        Assert.Equal(0, messages.MalformedLines);
        Assert.Empty(messages.Warnings);
    }

    [Fact]
    public void Reads_the_producer_metadata()
    {
        var messages = CucumberFixtures.Read();

        Assert.Equal("playwright-bdd", messages.Meta?.Implementation?.Name);
        Assert.StartsWith("32.", messages.Meta?.ProtocolVersion);
    }

    [Fact]
    public void Counts_source_envelopes_as_unknown_rather_than_failing()
    {
        // The fixture carries two `source` envelopes (the raw feature text) that this reader does not consume.
        var messages = CucumberFixtures.Read();

        Assert.Equal(2, messages.UnknownEnvelopes);
        // Every producer writes them and no report shows them, so they are counted and never warned about: the
        // synthesis's warnings reach the run's diagnostics (#105), where this one would stand on every ingest.
        Assert.Empty(messages.UnreadEnvelopeTypes);
        Assert.DoesNotContain(CucumberFeatureSynthesizer.Build(messages, CucumberFixtures.Decoding()).Warnings,
            w => w.Contains("does not read", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void An_envelope_whose_content_a_report_could_need_is_warned_about_by_type()
    {
        var messages = CucumberMessagesReader.Read(new StringReader(
            """
            {"source":{"uri":"features/a.feature","data":"Feature: A","mediaType":"text/x.cucumber.gherkin+plain"}}
            {"parseError":{"source":{"uri":"features/b.feature"},"message":"(3:5): expected: #TagLine, got 'Scenari: x'"}}
            {"someFutureEnvelope":{"id":"1"}}
            {"stepDefinition":{"id":"sd1"}}
            {"pickle":{"id":"p1","name":"Only pickle","steps":[]}}
            """));

        Assert.Equal(4, messages.UnknownEnvelopes);
        Assert.Equal(["parseError", "someFutureEnvelope"], messages.UnreadEnvelopeTypes);
        Assert.Contains(CucumberFeatureSynthesizer.Build(messages).Warnings,
            w => w == "Cucumber messages: envelopes of a type Kronikol does not read were ignored: parseError, someFutureEnvelope.");
    }

    [Fact]
    public void An_unknown_envelope_type_is_ignored()
    {
        var messages = CucumberMessagesReader.Read(new StringReader(
            """
            {"someFutureEnvelope":{"id":"1","whatever":true}}
            {"pickle":{"id":"p1","name":"Only pickle","steps":[]}}
            """));

        Assert.Single(messages.Pickles);
        Assert.Equal(1, messages.UnknownEnvelopes);
        Assert.Equal(0, messages.MalformedLines);
    }

    [Fact]
    public void Unknown_properties_inside_a_known_envelope_are_ignored()
    {
        var messages = CucumberMessagesReader.Read(new StringReader(
            """{"pickle":{"id":"p1","name":"With extras","brandNewField":{"nested":[1,2]},"steps":[]}}"""));

        Assert.Equal("With extras", Assert.Single(messages.Pickles).Name);
        Assert.Equal(0, messages.MalformedLines);
    }

    [Fact]
    public void A_malformed_line_is_counted_and_skipped()
    {
        var messages = CucumberMessagesReader.Read(new StringReader(
            """
            {"pickle":{"id":"p1","name":"Good","steps":[]}}
            {"pickle": not json at all
            42
            {"pickle":{"id":"p2","name":"Also good","steps":[]}}
            """), "fixture.ndjson");

        Assert.Equal(2, messages.Pickles.Count);
        Assert.Equal(2, messages.MalformedLines);
        Assert.Contains(messages.Warnings, w => w.StartsWith("fixture.ndjson:2"));
        Assert.Contains(messages.Warnings, w => w.StartsWith("fixture.ndjson:3"));
    }

    [Fact]
    public void An_empty_file_reads_as_empty()
    {
        var messages = CucumberMessagesReader.Read(new StringReader("\n   \n"));

        Assert.True(messages.IsEmpty);
        Assert.Equal(0, messages.MalformedLines);
        Assert.Empty(messages.Warnings);
    }

    [Fact]
    public void Reading_several_files_merges_them()
    {
        var messages = CucumberMessagesReader.ReadFiles([CucumberFixtures.MessagesPath, CucumberFixtures.MessagesPath]);

        Assert.Equal(12, messages.Pickles.Count);
        Assert.Equal(4, messages.GherkinDocuments.Count);
    }

    [Fact]
    public void A_missing_file_throws_FileNotFoundException()
    {
        Assert.Throws<FileNotFoundException>(() =>
            CucumberMessagesReader.ReadFile(Path.Combine(Path.GetTempPath(), "no-such-messages-" + Guid.NewGuid().ToString("N") + ".ndjson")));
    }

    [Fact]
    public void Timestamps_convert_seconds_and_nanos_to_an_instant()
    {
        var timestamp = new CucumberTimestamp { Seconds = 1_700_000_000, Nanos = 250_000_000 };

        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1_700_000_000).AddMilliseconds(250), timestamp.ToInstant());
        Assert.Equal(TimeSpan.FromMilliseconds(250), new CucumberTimestamp { Nanos = 250_000_000 }.ToDuration());
    }

    [Fact]
    public void The_generated_spec_fixture_still_carries_the_bdd_data_block()
    {
        // The sidekick reporter parses this block as the fallback source when no messages file exists;
        // the fixture pins its shape for playwright-bdd 9.2.
        var spec = File.ReadAllText(CucumberFixtures.GeneratedSpecPath);

        Assert.Contains("const bddFileData = [ // bdd-data-start", spec);
        Assert.Contains("]; // bdd-data-end", spec);
        foreach (var key in new[] { "pwTestLine", "pickleLine", "tags", "steps", "pwStepLine", "gherkinStepLine", "keywordType", "textWithKeyword", "isBg", "stepMatchArguments" })
            Assert.Contains($"\"{key}\"", spec);
    }
}
