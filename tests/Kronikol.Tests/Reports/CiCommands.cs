namespace Kronikol.Tests.Reports;

/// <summary>
/// A line as the Azure Pipelines agent reads it: a port of its <c>Command.TryParse</c> and
/// <c>CommandStringConvertor.Unescape</c> (microsoft/azure-pipelines-agent at <c>b148a697c5</c>, MIT), with its
/// <c>DECODE_PERCENTS</c> at the default, on. A fact that compared a command's text with the text it expects would pass on
/// one the agent cuts short at a <c>]</c>; this asks what the agent is left with.
/// </summary>
internal sealed record AgentCommand(string Area, string Event, IReadOnlyDictionary<string, string> Properties, string Data)
{
    private const string Prefix = "##vso[";

    /// <summary>The characters a Windows agent refuses in an attachment's name: what <c>Path.GetInvalidFileNameChars()</c> gives there, whatever runs this.</summary>
    public static readonly char[] InvalidInAName = [.. Enumerable.Range(0, 32).Select(c => (char)c), '"', '<', '>', '|', ':', '*', '?', '\\', '/'];

    public string Name => Properties.GetValueOrDefault("name", "");
    public string ArtifactName => Properties.GetValueOrDefault("artifactname", "");
    public string ContainerFolder => Properties.GetValueOrDefault("containerfolder", "");

    public bool IsSection => Area == "task" && (Event == "uploadsummary" || Event == "addattachment" && Properties.GetValueOrDefault("type") == "Distributedtask.Core.Summary");
    public bool IsUpload => Area == "artifact" && Event == "upload";

    /// <summary>Every command in <paramref name="output"/>. The agent reads a line at a time, and a lone CR ends one.</summary>
    public static IReadOnlyList<AgentCommand> In(string output) =>
        output.Split(["\r\n", "\n", "\r"], StringSplitOptions.None).Select(TryParse).OfType<AgentCommand>().ToArray();

    public static AgentCommand? TryParse(string line)
    {
        var prefix = line.IndexOf(Prefix, StringComparison.Ordinal);
        if (prefix < 0)
            return null;
        var end = line.IndexOf(']', prefix);
        if (end < 0)
            return null;

        var info = line[(prefix + Prefix.Length)..end];
        var space = info.IndexOf(' ');
        var name = (space < 0 ? info : info[..space]).Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (name.Length != 2)
            return null;

        var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (space > 0)
        {
            foreach (var property in info[(space + 1)..].Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var pair = property.Split('=', 2, StringSplitOptions.RemoveEmptyEntries);
                if (pair.Length == 2)
                    properties[pair[0]] = Unescape(pair[1]);
            }
        }

        return new AgentCommand(name[0], name[1], properties, Unescape(line[(end + 1)..]));
    }

    private static string Unescape(string text) => text
        .Replace("%3B", ";", StringComparison.Ordinal)
        .Replace("%0D", "\r", StringComparison.Ordinal)
        .Replace("%0A", "\n", StringComparison.Ordinal)
        .Replace("%5D", "]", StringComparison.Ordinal)
        .Replace("%AZP25", "%", StringComparison.Ordinal);
}

/// <summary>
/// A line as GitHub's runner reads it: a port of <c>ActionCommand.TryParseV2</c> and of the older <c>TryParse</c>, which it
/// still tries (actions/runner at <c>55f52e5798</c>, MIT). The first wants <c>::</c> at the start of the line, once the
/// blanks before it are dropped; the second finds <c>##[</c> anywhere.
/// </summary>
internal sealed record GitHubCommand(string Name, string Data)
{
    /// <summary>The commands a runner acts on; any other name is text.</summary>
    private static readonly HashSet<string> Registered = new(StringComparer.OrdinalIgnoreCase)
    {
        "set-env", "set-output", "save-state", "add-path", "add-mask", "add-matcher", "remove-matcher",
        "debug", "warning", "error", "notice", "group", "endgroup", "echo", "stop-commands"
    };

    /// <summary>Every command in <paramref name="output"/>. The runner reads a line at a time, and a lone CR ends one.</summary>
    public static IReadOnlyList<GitHubCommand> In(string output) =>
        output.Split(["\r\n", "\n", "\r"], StringSplitOptions.None).Select(TryParse).OfType<GitHubCommand>().ToArray();

    public static GitHubCommand? TryParse(string line)
    {
        var trimmed = line.TrimStart();
        if (trimmed.StartsWith("::", StringComparison.Ordinal) && trimmed.IndexOf("::", 2, StringComparison.Ordinal) is > 0 and var end
            && Registered.Contains(trimmed[2..end].Split(' ')[0]))
            return new GitHubCommand(trimmed[2..end].Split(' ')[0], trimmed[(end + 2)..]);

        var old = line.IndexOf("##[", StringComparison.Ordinal);
        if (old >= 0 && line.IndexOf(']', old) is > 0 and var close && Registered.Contains(line[(old + 3)..close].Split(' ')[0]))
            return new GitHubCommand(line[(old + 3)..close].Split(' ')[0], line[(close + 1)..]);

        return null;
    }
}
