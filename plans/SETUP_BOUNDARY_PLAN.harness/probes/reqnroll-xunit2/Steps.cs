using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Reqnroll;
using Xunit;

[Binding]
public sealed class Steps
{
    private HttpResponseMessage? _answer;

    [Given("a muffin is posted to the api")]
    public async Task PostAMuffin() => _answer = await Hooks.Client.PostAsJsonAsync("/muffins", new { name = "posted" });

    [Given("a muffin is seeded in the database")]
    public async Task SeedAMuffin()
    {
        await using var db = Hooks.Seeder();
        db.Muffins.Add(new Muffin { Name = "seeded" });
        await db.SaveChangesAsync();
    }

    [Given("the supplier mock is set up")]
    public void SetUpAMock()
    {
    }

    [When("the muffins are fetched")]
    public async Task FetchTheMuffins() => _answer = await Hooks.Client.GetAsync("/muffins");

    [When("the muffins are fetched after an explicit StartAction")]
    public async Task FetchAfterStartAction()
    {
        Kronikol.ReqNRoll.TrackingDiagramOverride.StartAction();
        _answer = await Hooks.Client.GetAsync("/muffins?after=StartAction");
    }

    [When("the muffins are renamed in the database")]
    public async Task RenameTheMuffins()
    {
        await using var db = Hooks.Seeder();
        await db.Muffins.Where(m => m.Name == "nobody").ExecuteUpdateAsync(s => s.SetProperty(m => m.Name, "renamed"));
    }

    [Then("the answer is good")]
    public void TheAnswerIsGood() => Assert.True(_answer is null || _answer.IsSuccessStatusCode);

    [Then("the api still answers")]
    public async Task TheApiStillAnswers() => Assert.True((await Hooks.Client.GetAsync("/muffins")).IsSuccessStatusCode);
}
