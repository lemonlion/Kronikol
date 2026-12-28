using System.Text;

namespace Kronikol.Tests.Templates;

/// <summary>
/// A machine with other programs than this one has, as far as the history action's scripts can tell: shell functions
/// every bash of the job loads (<c>BASH_ENV</c>, which a runner passes on). A stub on <c>PATH</c> would not do, because
/// Git for Windows' bash puts its own directories first. <c>plans/HISTORY_ACTION_MACHINE_PLAN.harness</c> holds the same
/// cells run on real old gits, which this one agrees with.
/// </summary>
internal static class StandInMachine
{
    /// <summary>
    /// A git from before 2.31: it reads nothing from <c>GIT_CONFIG_COUNT</c>, refuses <c>GIT_CONFIG_PARAMETERS</c> in the
    /// form 2.31 gave it (<c>'key'='value'</c>) and, before 2.28, has no <c>init -b</c> and refuses a first
    /// <c>fetch --filter</c>. What it does otherwise, the machine's git does.
    /// </summary>
    public static void OldGit(RunnerJob job, string version)
    {
        var before228 = Version.Parse(version) < new Version(2, 28) ? """
              case " $* " in
                *" init "*" -b "*) echo "error: unknown switch \`b'" >&2; return 129 ;;
                *" fetch "*" --filter="*) echo "fatal: --filter can only be used when extensions.partialClone is set" >&2; return 128 ;;
              esac
            """ : "";
        Load(job, $$"""
            git() {
              case ${GIT_CONFIG_PARAMETERS:-} in
                *"'='"*) echo "error: bogus format in GIT_CONFIG_PARAMETERS" >&2; echo "fatal: unable to parse command-line config" >&2; return 128 ;;
              esac
            {{before228}}
              env -u GIT_CONFIG_COUNT git "$@"
            }
            """);
    }

    /// <summary>A machine without <paramref name="program"/>.</summary>
    public static void Without(RunnerJob job, string program) =>
        Load(job, $$"""{{program}}() { echo "bash: {{program}}: command not found" >&2; return 127; }""");

    /// <summary>
    /// A machine that does not let go of the folders the phases work in: Windows deletes none that another program has
    /// open, and an editor or a virus scanner opens a new one for a while.
    /// </summary>
    public static void HoldsFolders(RunnerJob job) =>
        Load(job, """
            rm() {
              local last
              for last in "$@"; do :; done
              case $last in
                */kronikol-history | */kronikol-history-*) [ ! -d "$last" ] || { echo "rm: cannot remove '$last': Device or resource busy" >&2; return 1; } ;;
              esac
              command rm "$@"
            }
            """);

    /// <summary>
    /// Another program fetches in the phases' repositories whenever they do something else, as an editor that keeps every
    /// repository of the disk up to date does. Any fetch empties <c>FETCH_HEAD</c> before it asks the server.
    /// </summary>
    public static void HasAnEditorThatFetches(RunnerJob job) =>
        Load(job, """
            git() {
              [ "$1" != -C ] || [ ! -f "$2/.git/FETCH_HEAD" ] || : > "$2/.git/FETCH_HEAD"
              command git "$@"
            }
            """);

    /// <summary>
    /// A git whose push fails while it traces its requests (<c>GIT_CURL_VERBOSE</c>), and does not hide the header, as one
    /// before 2.28 does not: the header comes out among the lines that say what went wrong.
    /// </summary>
    public static void PushFailsWithTheHeaderInItsTrace(RunnerJob job) =>
        Load(job, """
            git() {
              case " $* " in
                *" push "*)
                  echo "=> Send header: Authorization: basic $(printf 'x-access-token:%s' "$KRONIKOL_HISTORY_TOKEN" | base64 | tr -d '\r\n')" >&2
                  echo "fatal: the remote end hung up unexpectedly" >&2
                  return 128
                  ;;
              esac
              command git "$@"
            }
            """);

    /// <summary>Another run's push lands just before this job's first one: the origin's branch then holds <paramref name="theirs"/>.</summary>
    public static void LosesTheFirstRace(RunnerJob job, BareOrigin origin, string theirs) =>
        Load(job, $$"""
            git() {
              case " $* " in
                *" push "*)
                  if [ ! -e "{{ChildProcess.Slashes(job.Root)}}/raced" ]; then
                    : > "{{ChildProcess.Slashes(job.Root)}}/raced"
                    command git --git-dir="{{ChildProcess.Slashes(origin.GitDir)}}" update-ref "refs/heads/{{HistoryWorld.Branch}}" {{theirs}}
                  fi
                  ;;
              esac
              command git "$@"
            }
            """);

    private static void Load(RunnerJob job, string function)
    {
        var file = Path.Combine(job.Root, "stand-in-machine.sh");
        File.AppendAllText(file, function.ReplaceLineEndings("\n") + "\n", new UTF8Encoding(false));
        job.Env["BASH_ENV"] = ChildProcess.Slashes(file);
    }
}
