using System.Text.RegularExpressions;

namespace Kronikol.Tests.EndToEnd;

/// <summary>
/// The tests that need Playwright's Firefox or WebKit, and the one lane of CI that installs the two, E2E (Firefox &amp;
/// WebKit). The lane finds them by name (<c>filter: firefox|webkit</c>, matched against a test's full name and its row's
/// arguments), and every other lane skips them, so one that does not say its browser would run nowhere in CI, and its run
/// would be green all the same (plans/BACK_LANDING_PLAN.md Q3, #235). Core Tests hold the lane itself
/// (<c>CiEngineLaneTests</c>).
/// </summary>
public class EngineLaneTests
{
    private static readonly string Root = Path.GetDirectoryName(SourcePath())!;

    private static IEnumerable<(string Name, string Text)> Sources() =>
        Directory.EnumerateFiles(Root, "*.cs", SearchOption.AllDirectories)
            .Where(file => !Regex.IsMatch(file, @"[\\/](bin|obj)[\\/]"))
            .Select(file => (Path.GetFileName(file), File.ReadAllText(file).ReplaceLineEndings("\n")))
            .Where(file => file.Item1 is not ("PlaywrightTestBase.cs" or "EngineLaneTests.cs"));

    [Fact]
    public void A_test_that_names_Firefox_or_WebKit_in_its_body_says_so_in_its_name_or_its_rows()
    {
        var silent = new List<string>();
        var said = 0;
        foreach (var (file, text) in Sources())
        {
            // a member's attributes, its name and its body, up to the next member's
            foreach (Match member in Regex.Matches(text, @"(?m)^    (?<attributes>(?:\[[^\n]*\]\n    )*)(?:public|private|protected|internal)\b[^\n(=;]*?\b(?<name>\w+)\((?<body>(?:.*\n)(?:(?!    (?:\[|///|public|private|protected|internal)).*\n?)*)"))
            {
                // a test, or a helper that starts the browser for one
                if (!Regex.IsMatch(member.Groups["attributes"].Value, @"\[(Fact|Theory)\b") && !Regex.IsMatch(member.Groups["body"].Value, @"\b(LaunchAsync|InEngineAsync)\(")) continue;
                foreach (var engine in Regex.Matches(member.Groups["body"].Value, "\"(firefox|webkit)\"").Select(m => m.Groups[1].Value).Distinct())
                {
                    if (member.Groups["name"].Value.Contains(engine, StringComparison.OrdinalIgnoreCase) ||
                        member.Groups["attributes"].Value.Contains($"\"{engine}\"", StringComparison.Ordinal)) said++;
                    else silent.Add($"{file}: {member.Groups["name"].Value} ({engine})");
                }
            }
        }

        Assert.True(said >= 8, $"the search found {said} tests that name a browser in their body");
        Assert.True(silent.Count == 0, "CI's E2E (Firefox & WebKit) lane would not find, and so nothing in CI would run: " + string.Join(", ", silent));
    }

    [Fact]
    public void No_test_starts_Firefox_or_WebKit_by_itself()
    {
        // LaunchAsync skips the test where the browser is not installed and fails it in the lane that installs it
        var bare = Sources()
            .SelectMany(file => Regex.Matches(file.Text, @"\.(Firefox|Webkit)\s*\.\s*LaunchAsync\(").Select(m => $"{file.Name}:{file.Text[..m.Index].Count(c => c == '\n') + 1}"))
            .ToList();

        Assert.True(bare.Count == 0, "Use PlaywrightTestBase.LaunchAsync: " + string.Join(", ", bare));
    }

    private static string SourcePath([System.Runtime.CompilerServices.CallerFilePath] string path = "") => path;
}
