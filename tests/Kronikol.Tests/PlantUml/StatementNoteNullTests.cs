using System.Net;
using Kronikol.Constants;
using Kronikol.PlantUml;
using Kronikol.Tracking;

namespace Kronikol.Tests.PlantUml;

/// <summary>
/// A drawn JSON note drops a null property, as noise, except in a statement's note, where the content is the call
/// itself and a null is part of what it means (plans/MONGODB_DETAILED_PAYLOADS_PLAN.md, F22): <c>{ "deletedAt" : null }</c>
/// matches the documents with no <c>deletedAt</c>; drawn as <c>{}</c> it read as a filter matching every document.
/// </summary>
public class StatementNoteNullTests
{
    private static RequestResponseLog Request(string? category, string content, string method = "Find ← loans") =>
        new(
            TestName: "My Test",
            TestId: "test-1",
            Method: method,
            Content: content,
            Uri: new Uri("mongodb:///app/loans"),
            Headers: [],
            ServiceName: "MongoDB",
            CallerName: "LoanService",
            Type: RequestResponseType.Request,
            TraceId: Guid.NewGuid(),
            RequestResponseId: Guid.NewGuid(),
            TrackingIgnore: false,
            DependencyCategory: category);

    private static RequestResponseLog Response(RequestResponseLog request, string? content) =>
        request with
        {
            Type = RequestResponseType.Response,
            Content = content,
            StatusCode = HttpStatusCode.OK,
        };

    private static string Drawn(params RequestResponseLog[] logs) =>
        PlantUmlCreator.GetPlantUmlImageTagsPerTestId(logs).Single().PlantUmls.First().PlainText;

    [Fact]
    public void A_null_in_a_statement_note_is_drawn()
    {
        var request = Request(DependencyCategories.MongoDB, "{ \"filter\" : { \"deletedAt\" : null } }");

        var plantUml = Drawn(request, Response(request, null));

        Assert.Contains("\"deletedAt\": null", plantUml);
    }

    [Fact]
    public void A_null_in_a_statement_reply_is_drawn()
    {
        // A findAndModify that matched nothing answers value: null.
        var request = Request(DependencyCategories.MongoDB, "{ \"query\" : { \"status\" : \"Ready\" } }", "FindAndModify ↔ loans");

        var plantUml = Drawn(request, Response(request, "{ \"lastErrorObject\" : { \"n\" : 0, \"updatedExisting\" : false }, \"value\" : null }"));

        Assert.Contains("\"value\": null", plantUml);
    }

    [Fact]
    public void A_capped_statement_reply_keeps_its_nulls()
    {
        var request = Request(DependencyCategories.MongoDB, "{ \"filter\" : { } }");

        var plantUml = Drawn(request, Response(request, "[{ \"_id\" : 1, \"closedAt\" : null }]\n... (2 more documents not shown)"));

        Assert.Contains("\"closedAt\": null", plantUml);
        Assert.Contains("... (2 more documents not shown)", plantUml);
    }

    [Fact]
    public void An_atlas_data_api_body_keeps_its_nulls()
    {
        var request = Request(DependencyCategories.AtlasDataApi, "{\"collection\":\"loans\",\"filter\":{\"closedAt\":null}}", "POST");

        Assert.Contains("\"closedAt\": null", Drawn(request, Response(request, null)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(DependencyCategories.MongoDB)]
    public void A_json_note_holding_a_lone_surrogate_is_drawn_and_does_not_fail_the_diagram(string? category)
    {
        // `"x\ud800y"` is legal JSON (MongoDB's writer and the driver write a lone surrogate that way), and re-indenting
        // it threw InvalidOperationException, which only a JsonException was caught for: the whole diagram failed.
        var request = Request(category, "{ \"name\" : \"x\\ud800y\", \"n\" : 1 }", "POST");

        var plantUml = Drawn(request, Response(request, null));

        Assert.Contains("name", plantUml);
        Assert.Contains("ud800", plantUml);
    }

    [Theory]
    [InlineData("{\"say\":\"Great ½\n\n…truncated (500 chars total)")] // a cap that fell inside an emoji
    [InlineData("{\"say\":\"Great ½\",\"n\":1}")] // a message whose sender cut one, in this process
    public void A_body_that_holds_the_half_itself_is_drawn_and_does_not_fail_the_diagram(string content)
    {
        // Not the escape of a half, as above, but the half: .NET does not begin to read such text as JSON, and throws ArgumentException.
        var request = Request(null, content.Replace('½', '\ud83d'), "POST") with { Uri = new Uri("http://example.com/api/reviews") };

        Assert.Contains("Great", Drawn(request, Response(request, null)));
    }

    [Fact]
    public void An_http_body_still_drops_its_nulls()
    {
        var request = Request(null, "{\"name\":\"Ada\",\"middleName\":null}", "POST") with { Uri = new Uri("http://example.com/api/people") };

        var plantUml = Drawn(request, Response(request, null));

        Assert.Contains("\"name\": \"Ada\"", plantUml);
        Assert.DoesNotContain("middleName", plantUml);
    }
}
