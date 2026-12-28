# Harness for QUERY_SCRIPT_ISOLATION_PLAN.md

What a repository's build settings do to the `query.cs` beside a report, measured with the real script (`Build` of
`QueryScriptGenerator` in the published 5.35.2), real SDKs and the build files of real repositories. Python 3, `gh`, and a Linux
container for everything that runs other people's build files. Nothing here is built or shipped.

Every run is judged against the answer the tool gives, byte for byte: **clean** is that answer and nothing else on stdout, **polluted**
the answer with something else, **failed** no answer. The question asked is `--describe`, which needs no report.

| File | What it does |
|---|---|
| `beside.props` | The file, as a run writes it |
| `probe.py`, `cases.py` | How a run is made and judged, and the 22 small repositories |
| `issue.py` | #114's repository on six SDKs, first and second run |
| `claims.sh` | #114's statements one by one, its workaround and the plan's (container) |
| `matrix.py` | Each small repository with each form of the script. Its `beside` form is an earlier, shorter text of the file |
| `sdks.py` | One repository with everything at once, on six SDKs, today and with `beside.props` |
| `names.py` | What a `Directory.Build.props` beside the script is told on each SDK. The project's name changes in 10.0.3xx; `FileBasedProgram` does not |
| `again.py`, `cache.sh` | When a compiled script is built again, and what it costs; two first queries at once |
| `cost.py` | What the file costs a repository that has no build files |
| `together.py` | Two queries started together: on a script never compiled, on one a test run wrote again, on one left alone |
| `response_file.py` | Whether a `Directory.Build.rsp` above the script reaches it |
| `workaround.py` | The two switches of the plan's section 9, in the repository with everything at once |
| `same.cs` | Whether anything but `query.cs` is built as if `beside.props` were not there: 62 arrangements of projects, scripts and build files, each evaluated with it and without it by the MSBuild of every SDK named, and every property, item and import compared |
| `framework.py` | The same question put to Visual Studio's MSBuild (.NET Framework), in four folders |
| `odd.py` | The script and a project in folders with unusual names, by `dotnet build` |
| `root.sh` | The file in a container's `/`, where the folder above is itself |
| `feeds.py` | The script under five kinds of `NuGet.config`, with three forms of the lines for them |
| `packs.sh` | The script on an SDK installed without the reference assemblies of frameworks it does not use |
| `offline.sh` | No network and no packages (container started with `--network none`) |
| `sample_fetch.py`, `sample_more.py` | The build files of 482 public repositories, by the trees API and raw files; nothing is cloned. The list of names is #218's sample |
| `eval/eval.cs`, `sample_report.py` | What each would hand a script, by evaluating with the SDK's own MSBuild the project the SDK would make up. The props file beside it names that MSBuild |
| `replay.sh`, `replay_report.py` | The script run under each repository's own build files (container). `replay-3` and `replay-4` are the released text, in containers with no network; `replay-5` is the released script without the file |
| `clones.sh` | Every repository that did not come out clean, again on a real clone one commit deep (container) |
| `verdicts.py` | The two together: a clone decides over a replay, and failures that a full checkout might not have are named |
| `mutants.py`, `mutants.sh` | The released code broken one thing at a time, all in one build, and which facts notice |
| `accept.py` | #114's repository with a published version: a real test project, its first query parsed, the tool, a merge given `Reports/*` and one in the root |
| `results/` | What each printed |

SDKs 10.0.100, 10.0.116, 10.0.204 and 11.0.101 were downloaded from Microsoft and checked against the published SHA-512; 10.0.300 and
10.0.405 were installed. The containers are `mcr.microsoft.com/dotnet/sdk:10.0` (10.0.401) and `:11.0`.

The replay runs the script from `/` with full paths, so a `global.json` that pins an SDK the container does not have does not decide
the outcome. The sample (16 MB of other people's build files) is not kept: the two fetch scripts write it again.

Times were taken on a busy machine and are only good for comparing rows of one table.
