using System.Text;
using System.Text.RegularExpressions;

namespace Kronikol.Tool;

/// <summary>
/// Implements <c>kronikol init-agents</c>: install into an existing repository what the
/// <c>dotnet new kronikol-*</c> templates ship with a new one - the <c>kronikol-test-debugging</c> skill
/// under <c>.claude/skills/</c>, and the instruction block in <c>CLAUDE.md</c> and <c>AGENTS.md</c> - and the rules in
/// <c>.ignore</c> that let a search find what a run wrote.
///
/// <para><b>Why it exists.</b> The report is only useful to an agent that knows not to open it, and until
/// now the only way to teach one was a paragraph of the wiki telling a human to copy three files out of
/// GitHub by hand. Most repositories predate the templates, so most repositories never got the skill.</para>
///
/// <para><b>Why the block is delimited.</b> An installer that appends is right once and wrong every time
/// after: run it again after a tool upgrade and the file grows a second, stale copy. Everything between
/// <see cref="BeginMarker"/> and <see cref="EndMarker"/> is owned by this command and replaced wholesale;
/// everything outside them is the user's and is never touched. That makes "re-run it after upgrading" a
/// safe instruction rather than a hopeful one.</para>
///
/// <para>The files are embedded from <c>templates/</c>, which is the single canonical copy - the same
/// bytes the twelve templates pack and the repo's own <c>.claude/skills/</c> mirrors. <c>SkillDriftTests</c>
/// pins all four copies to it.</para>
/// </summary>
internal static class InitAgentsCommand
{
    /// <summary>Opens the region this command owns. Anything outside it belongs to the user.</summary>
    public const string BeginMarker = Kronikol.Reports.AgentInstructionsBlock.BeginMarker;

    /// <summary>Closes the region this command owns.</summary>
    public const string EndMarker = Kronikol.Reports.AgentInstructionsBlock.EndMarker;

    /// <summary>
    /// The file that makes a written report findable by a content search.
    ///
    /// <para>A report is written under the test project's build output, and <c>bin/</c> is gitignored in
    /// every .NET repository on earth — so `rg`, and every tool built on the same ignore rules, walks
    /// straight past <c>Failures.md</c> and the <c>CLAUDE.md</c> beside it. An agent told "search the repo
    /// for why the tests failed" finds nothing, and concludes there is nothing.</para>
    ///
    /// <para><c>.ignore</c> is ripgrep's own file and outranks <c>.gitignore</c>, so it can re-include what
    /// <c>.gitignore</c> excluded. Git itself is unaffected — it does not read <c>.ignore</c>, so nothing becomes
    /// committable that was not before.</para>
    /// </summary>
    private const string IgnoreFileName = ".ignore";

    private const string IgnoreBegin = "# kronikol:begin";

    private const string IgnoreEnd = "# kronikol:end";

    /// <summary>
    /// Four files of the newest run in every reports folder back within a search's reach, and nothing else changed:
    /// <c>.ignore</c> outranks every <c>.gitignore</c>, so a rule here that is too narrow leaves the reports hidden, and one
    /// that is too wide hides source from everybody who searches the repository (plans/AGENTS_IGNORE_PLAN.md).
    ///
    /// <para>Every rule opens with <c>**/</c>. One with a slash in it otherwise holds only in this file's own folder, and a
    /// test project sits in a folder of its own: until 5.35.3 that kept its <c>Failures.md</c> hidden (#218).</para>
    ///
    /// <para>A folder is walked only if no rule excludes it, so each one is re-included, what that brings in is excluded
    /// again, and then the four files are named. For <c>bin</c> what is excluded again is what lies a folder or more
    /// below it, <c>**/bin/*/**</c>, where a build writes. Files directly in a <c>bin</c> are left as
    /// <c>.gitignore</c> has them: that is where a repository keeps source in one, an AWS CDK app's
    /// <c>infra/bin/app.ts</c> or a Rust program's <c>src/bin/tool.rs</c>, and no rule can tell such a <c>bin</c> from a
    /// build's.</para>
    ///
    /// <para>The runs before the newest, up to four of them in <c>runs/</c>, stay out: most of what a search found would be an
    /// old failure, and the newest digest names the run before it when that one failed. So do a run's <c>attachments/</c>.</para>
    ///
    /// <para><b>What can be kept out as a folder is, and what is in it is let through again.</b> A <c>.gitignore</c>'s
    /// <c>bin/</c> keeps a search from walking into <c>bin</c> and says nothing of one that starts inside it; a rule here
    /// speaks about every file below this one, wherever a search starts. So <c>rg timeout …/Reports/attachments</c> has to
    /// find what it did. That cannot be had for the files directly in the folders on the way to a report: there a search
    /// finds the four files, and <c>-u</c> the rest.</para>
    /// </summary>
    private const string IgnoreBody = """
        # Kronikol writes its reports under the build output, which .gitignore excludes. These lines put the newest
        # run's Failures.md, Failures.jsonl, CLAUDE.md and AGENTS.md back within reach of a content search, in every
        # project of the repository, and nothing else: the report itself is tens of megabytes, read through kronikol
        # query. A search started inside a bin/ follows them too: rg -u searches everything there.
        # A rule of your own below this block wins over it. Git does not read this file.
        !**/artifacts/
        **/artifacts/*/
        !**/bin/
        **/bin/*/**
        !**/bin/**/
        !**/bin/**/attachments/**
        **/bin/**/attachments/
        !**/bin/**/runs/**
        **/bin/**/runs/
        !**/bin/**/Failures.md
        !**/bin/**/Failures.jsonl
        !**/bin/**/CLAUDE.md
        !**/bin/**/AGENTS.md
        !**/.logs/
        **/.logs/**
        !**/.logs/kronikol/
        !**/.logs/kronikol/**/
        !**/.logs/**/attachments/**
        **/.logs/**/attachments/
        !**/.logs/**/runs/**
        **/.logs/**/runs/
        !**/.logs/**/Failures.md
        !**/.logs/**/Failures.jsonl
        !**/.logs/**/CLAUDE.md
        !**/.logs/**/AGENTS.md
        """;


    /// <summary>
    /// The five strings every <c>templates/kronikol-*/.template.config/template.json</c> rewrites in every
    /// file it copies. None may appear in the shipped agent files: <c>net10.0</c> in SKILL.md would arrive
    /// in a scaffolded project as <c>net8.0</c>, silently, with nothing failing.
    /// </summary>
    public static readonly string[] TemplateSubstitutionTokens =
        ["SERVICE_NAME", "DOWNSTREAM_SERVICE", "15050", "net10.0", "KronikolComponentTests"];

    /// <summary>The skill's files, as relative paths under <c>.claude/skills/kronikol-test-debugging/</c>.</summary>
    public static readonly string[] SkillFiles =
        ["SKILL.md", "references/commands.md", "scripts/query.py"];

    private const string SkillDirectory = ".claude/skills/kronikol-test-debugging";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Throws rather than substituting U+FFFD, so a file this command cannot read is refused
    /// instead of quietly rewritten with its non-ASCII bytes destroyed.</summary>
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// Installs the skill and the instruction block into <paramref name="workingDirectory"/> (or the
    /// directory named on the command line). The working directory is a parameter rather than a read of
    /// <see cref="Directory.GetCurrentDirectory"/> for the same reason the environment is injected
    /// elsewhere in this tool: the tests run in one parallel xunit process and must not mutate it.
    /// </summary>
    public static int Run(IReadOnlyList<string> args, TextWriter @out, TextWriter error,
        string? workingDirectory = null)
    {
        string? target = null;

        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            switch (arg)
            {
                case "-h" or "--help":
                    PrintUsage(@out);
                    return 0;
                default:
                    if (arg.StartsWith('-'))
                    {
                        error.WriteLine($"Unknown option: {arg}");
                        return 2;
                    }
                    if (target is not null)
                    {
                        error.WriteLine("init-agents takes one directory, not several.");
                        PrintUsage(error);
                        return 2;
                    }
                    target = arg;
                    break;
            }
        }

        var root = Path.GetFullPath(target ?? workingDirectory ?? Directory.GetCurrentDirectory());

        if (!Directory.Exists(root))
        {
            // Creating it would turn a mistyped path into a tree of files in a place nobody meant.
            error.WriteLine($"No such directory: {root}");
            return 1;
        }

        // A read-only working copy, a file an editor has locked and a directory sitting where a file should
        // be are all ordinary conditions. The rest of this tool answers them with a message and an exit
        // code; a stack trace here would also leave the repository half-installed with no way to tell.
        try
        {
            foreach (var relative in SkillFiles)
            {
                var destination = Path.Combine(root, Path.Combine(SkillDirectory.Split('/')),
                    Path.Combine(relative.Split('/')));
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                Report(@out, root, destination, WriteIfChanged(destination, Resource("skills/kronikol-test-debugging/" + relative)));
            }

            var block = Resource("agents/CLAUDE.md");
            foreach (var name in new[] { "CLAUDE.md", "AGENTS.md" })
            {
                var destination = Path.Combine(root, name);
                var (merged, problem) = Merge(destination, block);
                if (merged is null)
                {
                    error.WriteLine($"{destination}: {problem}");
                    return 1;
                }
                Report(@out, root, destination, WriteIfChanged(destination, merged));
            }

            {
                var ignore = Path.Combine(root, IgnoreFileName);
                // One line ending throughout: with Environment.NewLine after LFs, a second run on Windows found a CRLF,
                // rewrote the file in it and said "updated".
                var rules = Kronikol.Reports.AgentInstructionsBlock.Wrap(IgnoreBody.ReplaceLineEndings("\n"), IgnoreBegin, IgnoreEnd) + "\n";
                var (merged, problem) = Merge(ignore, Encoding.UTF8.GetBytes(rules), IgnoreBegin, IgnoreEnd, above: true);
                if (merged is null)
                {
                    error.WriteLine($"{ignore}: {problem}");
                    return 1;
                }
                Report(@out, root, ignore, WriteIfChanged(ignore, merged));
                foreach (var rule in RulesThatHideTheReports(Encoding.UTF8.GetString(merged)))
                    @out.WriteLine($"note      .ignore: its own rule {rule} comes after the block and wins, so a search still passes the reports in there by");
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            error.WriteLine($"Could not write into {root}: {exception.Message}");
            error.WriteLine("Some files may already have been installed; fix the permission and run this again.");
            return 1;
        }

        @out.WriteLine();
        @out.WriteLine("Re-run this after upgrading Kronikol.Tool: the block between the markers is replaced,");
        @out.WriteLine("everything else in CLAUDE.md, AGENTS.md and .ignore is left alone.");
        return 0;
    }

    /// <summary>
    /// The rules below the block in <paramref name="ignore"/> that take a whole folder the reports are in out of a search.
    /// They win, as a repository's own rules are meant to, and nothing about a search that finds nothing would say why.
    /// </summary>
    private static IEnumerable<string> RulesThatHideTheReports(string ignore)
    {
        var (_, end, _) = Kronikol.Reports.AgentInstructionsBlock.FindRegion(ignore, IgnoreBegin, IgnoreEnd);
        return ignore[Math.Max(end, 0)..].Split('\n').Select(line => line.Trim())
            .Where(line => Regex.IsMatch(line, @"^(\*\*/|/)?(bin|Bin|\[Bb\]in|artifacts|\.logs)(/|/\*{1,2})?$", RegexOptions.CultureInvariant));
    }

    private enum Outcome { Wrote, Updated, Unchanged }

    private static void Report(TextWriter @out, string root, string path, Outcome outcome)
    {
        var label = outcome switch
        {
            Outcome.Wrote => "wrote    ",
            Outcome.Updated => "updated  ",
            _ => "unchanged"
        };
        @out.WriteLine($"{label} {Path.GetRelativePath(root, path).Replace('\\', '/')}");
    }

    private static Outcome WriteIfChanged(string path, byte[] content)
    {
        var existed = File.Exists(path);
        if (existed && File.ReadAllBytes(path).AsSpan().SequenceEqual(content))
            return Outcome.Unchanged;

        File.WriteAllBytes(path, content);
        return existed ? Outcome.Updated : Outcome.Wrote;
    }

    /// <summary>
    /// The bytes <paramref name="path"/> should hold: the block alone when the file is new, otherwise the
    /// existing file with the delimited region replaced - or the block appended, once, when there is no
    /// region yet. A new file keeps the shipped bytes exactly; an existing one gets the block re-punctuated
    /// in whichever line ending it already uses, so a CRLF repository does not end up mixed.
    ///
    /// <para>Null, with the reason, for the three shapes there is no safe reading of: bytes that are not
    /// UTF-8, a block opened and never closed, and two blocks in one file. Every repair for those is a
    /// guess, and a wrong guess deletes or corrupts somebody's instructions - so nothing is written.</para>
    /// </summary>
    private static (byte[]? Bytes, string? Problem) Merge(string path, byte[] block) =>
        Merge(path, block, Kronikol.Reports.AgentInstructionsBlock.BeginMarker, Kronikol.Reports.AgentInstructionsBlock.EndMarker);

    /// <summary>
    /// The same for a block of other markers. With <paramref name="above"/> a new block goes above what the file holds
    /// rather than below it: in a <c>.ignore</c> the last rule that matches decides, so a block below the repository's own
    /// rules would overrule them.
    /// </summary>
    private static (byte[]? Bytes, string? Problem) Merge(string path, byte[] block, string begin, string end, bool above = false)
    {
        if (!File.Exists(path))
            return (block, null);

        var raw = File.ReadAllBytes(path);
        var bom = raw is [0xEF, 0xBB, 0xBF, ..];

        string existing;
        try
        {
            // Strict, not the replacement fallback File.ReadAllText uses. An older Windows repository's
            // CLAUDE.md may be Windows-1252, and decoding-then-re-encoding it would silently replace every
            // non-ASCII byte with U+FFFD - outside the markers, in text this command promises not to touch.
            existing = StrictUtf8.GetString(raw.AsSpan(bom ? 3 : 0));
        }
        catch (DecoderFallbackException)
        {
            return (null, "is not valid UTF-8, so appending to it would corrupt the bytes that are already "
                          + "there. Re-save it as UTF-8 and run this again.");
        }

        var text = Encoding.UTF8.GetString(block);
        string? merged, problem = null;
        if (above && existing.Trim().Length > 0 && Kronikol.Reports.AgentInstructionsBlock.FindRegion(existing, begin, end).Count == 0)
        {
            var newLine = existing.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            merged = text.ReplaceLineEndings(newLine) + newLine + existing;
            // As the merge below ends a file it splices into, or the next run would add it and say "updated".
            if (!merged.EndsWith(newLine, StringComparison.Ordinal))
                merged += newLine;
        }
        else
        {
            merged = Kronikol.Reports.AgentInstructionsBlock.Merge(existing, text, begin, end, out problem);
        }

        if (merged is null)
            return (null, problem);

        var bytes = Utf8NoBom.GetBytes(merged);
        return (bom ? [0xEF, 0xBB, 0xBF, .. bytes] : bytes, null);
    }

    private static byte[] Resource(string logicalName)
    {
        var assembly = typeof(InitAgentsCommand).Assembly;
        using var stream = assembly.GetManifestResourceStream(logicalName)
                           ?? throw new InvalidOperationException($"Embedded resource {logicalName} not found.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    public static void PrintUsage(TextWriter w)
    {
        w.WriteLine("Usage: kronikol init-agents [<dir>]");
        w.WriteLine();
        w.WriteLine("  Teaches the agents working in a repository how to debug its test runs: installs the");
        w.WriteLine("  kronikol-test-debugging skill under .claude/skills/ and adds the instruction block to");
        w.WriteLine("  CLAUDE.md and AGENTS.md. This is what `dotnet new kronikol-*` ships with a new project;");
        w.WriteLine("  init-agents is for the repositories that came first. It also writes a block of rules in");
        w.WriteLine("  .ignore, so that ripgrep and the search tools built on it find the newest run's Failures.md");
        w.WriteLine("  under the build output .gitignore excludes. Git does not read that file.");
        w.WriteLine();
        w.WriteLine("Arguments:");
        w.WriteLine("  <dir>        Repository root (default: the current directory). It must already exist.");
        w.WriteLine("Options:");
        w.WriteLine("  -h, --help   Show this help.");
        w.WriteLine();
        w.WriteLine("  Safe to re-run: the block between <!-- kronikol:begin --> and <!-- kronikol:end -->, or");
        w.WriteLine("  # kronikol:begin and # kronikol:end in .ignore, is replaced in place and everything else in");
        w.WriteLine("  those files is left untouched.");
        w.WriteLine();
        w.WriteLine("Example:");
        w.WriteLine("  kronikol init-agents .");
    }
}
