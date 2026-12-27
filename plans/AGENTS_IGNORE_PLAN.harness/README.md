# Harness for AGENTS_IGNORE_PLAN.md

What each `.ignore` block does to a content search, measured with real ripgrep releases, real `.gitignore` files and the file
lists of real repositories. Python 3 and git; nothing here is built or shipped.

| File | What it does |
|---|---|
| `make_blocks.py <blocks>` | Writes the blocks compared, except `shipped` (5.35.2), `pre-4271` (3.3.0 to 4.27.0) and `issue` (#218's suggestion), which are kept as files |
| `blocks/` | The blocks. `plan` is the recommended one, `plan-keep` the same with the `TestResults` group kept (Q1), `plan-light` the same with three rules that spare a search some walking (measured, left out), `named` the option that names `Debug`, `Release` and `net*`. `released` is what 5.35.3 writes (§10) |
| `gitignores/` | `dotnet-new` (SDK 10.0.405's `dotnet new gitignore`), `visualstudio` (github/gitignore at 90e1bba3, 2026-11-09, CC0), `by-hand` (four lines). `matrix.py` adds a fourth, one `.gitignore` in each project folder |
| `matrix.py <rg-dir> <gitignores> <blocks> <work>` | Lays out every place a run can put a report, a build's output around it, and folders named `bin` and `TestResults` that hold source; then lists what `rg --files` finds with no block and with each. `--git` compares git's list with ripgrep's |
| `each_line.py <gitignores> <block> <work>` | Takes each rule out, and takes the first `**/` off each, one at a time |
| `sample_repos.py <out> <stratum>` | The file lists of public C# repositories (GitHub's trees API; nothing is cloned) |
| `sample_report.py <sample> [--list]` | Which of them track code in a folder named `bin`, `TestResults`, `.logs` or `artifacts`, and how deep |
| `sample_replay.py <sample> <rg> <blocks> <work> <names>` | Those repositories' own paths under their own `.gitignore` files: what each block takes out of a search |
| `artifacts_share.py <sample> <part> <parts>` | How many of them build into `artifacts/` |
| `walk_cost.py <rg> <blocks> <file-list> <work> <copies> <names> [--again]` | What walking the build output costs a search: entries looked at, processor time, time on the clock. Windows only. The file list is one of a built checkout, `rg --files -uu` |
| `prototype.diff` | The block, the two fixes and the redesigned facts, against main at 16559d9f |
| `mutate.py <checkout> <results.tsv>` | Breaks the released code one way at a time, each rule of the block among them, and asks the facts whether they notice |
| `snippets.py <rg-dir> <gitignore> <block> <work>` | The lines the wiki gives to add below the block, tried on ripgrep 14.1.1 and 16.0 |
| `starts.py <rg-dir> <gitignores> <block> <work>` | What a search finds by the folder it is started in, with the block and without: what it gives and what it takes away there |
| `nested.py <rg-dir> <gitignore> <block> <work>` | The block at the root, in the project's own folder and in both, searched three ways on four ripgreps |
| `results/` | What each printed. `released-*` and `mutations.tsv` are the block and the code 5.35.3 shipped; the rest is the plan's |

ripgrep comes from its GitHub releases (14.1.1, 15.1.0, 15.2.0, 16.0.0), each in a folder of its own under `<rg-dir>`; their
hashes were checked against the published ones. Claude Code 2.1.358 carries 14.1.1.

Terms in the tables: **reach** is how many of the four files of each newest report a search lists; **kept** the digests of
earlier runs under `runs/`; **leak** files it did not list without the block, does with it, and that are not one of the four;
**loss** files it listed without the block and no longer does.

The sample is public repositories' file lists (`sample/`, December 2026); GitHub cut 5 of the 482 lists short.

The timings were taken on a busy machine. The entries counted do not depend on that, and processor time hardly does: two blocks
that walk the same folders came within 1% of each other. The time on the clock moved by up to 40% between equal runs.
