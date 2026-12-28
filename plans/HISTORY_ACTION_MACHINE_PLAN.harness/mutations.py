#!/usr/bin/env python3
"""Each guard of HISTORY_ACTION_MACHINE_PLAN broken in turn, and the facts that notice.

Usage: mutations.py <the action's folder> <work directory> <command...>
  The folder holds the scripts with the plan's changes in; it is copied into the work directory, which has to be a fresh
  one, for each mutation, and never written to.
  <command...> runs HistoryActionMachineTests, HistoryActionStaticTests and HistoryActionToolTests against the copy, whose
  path replaces {folder} in it, and prints the xUnit runner's output. AT_ONCE (3) runs that many at a time.
A mutation no fact notices is printed as NOT HELD, and the exit code is then 1.
"""
import concurrent.futures, os, pathlib, re, shutil, subprocess, sys

folder, work, command = pathlib.Path(sys.argv[1]), pathlib.Path(sys.argv[2]), sys.argv[3:]

MUTATIONS = [
    ('an old git is told nothing, as today', 'scripts/git.sh', [('  export GIT_CONFIG_PARAMETERS=', '  : GIT_CONFIG_PARAMETERS=')]),
    ('an old git is told in the form of 2.31', 'scripts/git.sh',
     [("'${pair//$quote/$escaped}'\"", "'$1'='${2//$quote/$escaped}'\"")]),
    ('what the job gives git is dropped', 'scripts/git.sh',
     [('export GIT_TERMINAL_PROMPT=0 GCM_INTERACTIVE=Never\n', 'export GIT_TERMINAL_PROMPT=0 GCM_INTERACTIVE=Never\nunset GIT_CONFIG_COUNT\n')]),
    ('what the job gives an old git is dropped', 'scripts/git.sh', [('${GIT_CONFIG_PARAMETERS:+$GIT_CONFIG_PARAMETERS }', '')]),
    ('git may wait for a person', 'scripts/git.sh', [('export GIT_TERMINAL_PROMPT=0 GCM_INTERACTIVE=Never\n', '')]),
    ('the header is spelled so that an old git traces it', 'scripts/git.sh', [('kh_git_header "Authorization: ', 'kh_git_header "AUTHORIZATION: ')]),
    ('a message quotes a traced header', 'scripts/lib.sh', [(" | grep -v -i 'authorization:'", '')]),
    ('the token on another program\'s command line', 'scripts/read.sh',
     [('if ! git init -q "$repo" 2> "$err"', 'if ! env TOKEN="$KRONIKOL_HISTORY_TOKEN" git init -q "$repo" 2> "$err"')]),
    ('record goes on with an empty token', 'scripts/record.sh', [('if [ -z "$KRONIKOL_HISTORY_TOKEN" ]; then', 'if false; then')]),
    ('a quote in a setting is not quoted', 'scripts/git.sh', [('${pair//$quote/$escaped}', '$pair')]),
    ('the machine\'s helpers stay', 'scripts/git.sh', [('kh_git_config credential.helper ""\n', '')]),
    ('the machine\'s hooks stay', 'scripts/git.sh', [('kh_git_config core.hooksPath "$KH_NO_HOOKS"\n', 'kh_git_config kronikol.hooksPath "$KH_NO_HOOKS"\n'), ('config --get core.hooksPath', 'config --get kronikol.hooksPath')]),
    ('the machine\'s line endings stay', 'scripts/git.sh', [('kh_git_config core.autocrlf false\n', '')]),
    ('the header the machine holds is not emptied', 'scripts/git.sh', [('    kh_git_header ""\n', '')]),
    ('the header is the server\'s, as today', 'scripts/git.sh',
     [('  kh_git_config "http.$KRONIKOL_HISTORY_REMOTE.extraheader" "$1"\n', '')]),
    ('the header is the remote\'s alone', 'scripts/git.sh', [('  kh_git_config "http.$KH_SERVER.extraheader" "$1"\n', '')]),
    ('askpass programs are switched off', 'scripts/git.sh', [('GCM_INTERACTIVE=Never\n', 'GCM_INTERACTIVE=Never GIT_ASKPASS=\n')]),
    ('the header is every server\'s', 'scripts/git.sh',
     [('  kh_git_config "http.$KH_SERVER.extraheader" "$1"\n', '  kh_git_config "http.extraheader" "$1"\n')]),
    ('the action has no helper of its own', 'scripts/git.sh', [('kh_git_config "credential.$KH_SERVER.helper"', ': "credential.$KH_SERVER.helper"')]),
    ('the action\'s helper answers every server', 'scripts/git.sh', [('kh_git_config "credential.$KH_SERVER.helper"', 'kh_git_config "credential.helper"')]),
    ('read needs init -b', 'scripts/read.sh', [('git init -q "$repo"', 'git init -q -b "$branch" "$repo"')]),
    ('read needs a first fetch that takes a filter', 'scripts/read.sh',
     [(' \\\n  && ! git -C "$repo" fetch -q --depth=1 --no-filter origin "+refs/heads/$branch:$KH_FETCHED" 2> "$err"; then', '; then')]),
    ('the second fetch asks for the filter that was refused', 'scripts/read.sh', [(' --no-filter', '')]),
    ('record needs init -b', 'scripts/record.sh', [('git init -q "$repo"', 'git init -q -b "$branch" "$repo"')]),
    ('record commits on the branch the machine starts one on', 'scripts/record.sh', [('  git -C "$repo" symbolic-ref HEAD "refs/heads/$branch"\n', '')]),
    ('a folder that cannot be deleted stops a phase', 'scripts/lib.sh',
     [('if rm -rf "$1" 2> /dev/null; then printf \'%s\' "$1"; else printf \'%s-%s\' "$1" "$(kh_random)"; fi', 'rm -rf "$1" && printf \'%s\' "$1"')]),
    ('read finds the tip in FETCH_HEAD', 'scripts/read.sh', [('--name-only "$KH_FETCHED" -- history.jsonl', '--name-only FETCH_HEAD -- history.jsonl')]),
    ('record finds the tip in FETCH_HEAD', 'scripts/record.sh', [('rev-parse "$KH_FETCHED"', 'rev-parse FETCH_HEAD')]),
    ('record blames the branch name', 'scripts/record.sh',
     [('cannot record on \'$branch\' ($(kh_message "$err")); nothing was recorded', 'branch \'$branch\' is not a branch name git takes')]),
    ('record checks the branch\'s name in the checkout', 'scripts/record.sh', [('git -C "$KH_TEMP" check-ref-format', 'git check-ref-format')]),
    ('record reads the tip from the checkout', 'scripts/record.sh',
     [('git -C "$repo" ls-remote --exit-code origin', 'git ls-remote --exit-code "$KRONIKOL_HISTORY_REMOTE"')]),
    ('record reads the default branch from the checkout', 'scripts/record.sh',
     [('git -C "$repo" ls-remote --symref origin', 'git ls-remote --symref "$KRONIKOL_HISTORY_REMOTE"')]),
    ('record reads the tip from outside a repository', 'scripts/record.sh',
     [('git -C "$repo" ls-remote --exit-code origin', 'git -C "$KH_TEMP" ls-remote --exit-code "$KRONIKOL_HISTORY_REMOTE"')]),
    ('record reads the default branch from outside a repository', 'scripts/record.sh',
     [('git -C "$repo" ls-remote --symref origin', 'git -C "$KH_TEMP" ls-remote --symref "$KRONIKOL_HISTORY_REMOTE"')]),
    ('record does not say that git could not start a repository', 'scripts/record.sh',
     [('  if ! git init -q "$repo" 2> "$err" ||', '  git init -q "$repo"\n  if')]),
    ('the gate says there is no ledger yet', 'scripts/gate.sh', [('there is no ledger to read this run against', 'there is no ledger yet to read this run against')]),
    ('the gate does not say why', 'scripts/gate.sh', [('so there is nothing to gate: $why', 'so there is nothing to gate')]),
    ('the SDK is looked for with awk', 'scripts/tool.sh',
     [('[ "$major" -lt 10 ] || sdk=$line', '[ "$major" -lt 10 ] || sdk=$(printf %s "$line" | awk 1)')]),
    ('the oldest SDK that will do runs the tool', 'scripts/tool.sh', [('[ "$major" -lt 10 ] || sdk=$line', '[ "$major" -lt 10 ] || [ -n "$sdk" ] || sdk=$line')]),
    ('the ledger\'s size is compared with awk', 'scripts/record.sh',
     [('[ "$(kh_megabytes "$warn")" -gt 0 ] && [ "$bytes" -ge "$(kh_megabytes "$warn")" ]; then',
       'awk -v b="$bytes" -v mb="$warn" \'BEGIN { exit !(mb + 0 > 0 && b + 0 >= mb * 1048576) }\'; then')]),
    ('a number of megabytes has to stand alone', 'scripts/lib.sh', [('[.]?([0-9]*)\' part', '[.]?([0-9]*)$\' part')]),
    ('the README does not say what git', 'README.md', [('- **git 2.18 or later,** for `read` and `record`.\n', '')]),
]


def run(numbered):
    number, (name, file, edits) = numbered
    copy = work / f'm{number:02}'
    shutil.copytree(folder, copy)
    path = copy / file
    text = path.read_bytes().decode('utf-8')
    for old, new in edits:
        if text.count(old) != 1:
            return name, None, f'{text.count(old)} matches in {file} for {old[:60]!r}'
        text = text.replace(old, new)
    path.write_bytes(text.encode('utf-8'))
    result = subprocess.run([a.replace('{folder}', str(copy)) for a in command], capture_output=True, text=True, encoding='utf-8', errors='replace')
    output = result.stdout + result.stderr
    total = re.search(r'Total: (\d+), Errors: (\d+), Failed: (\d+)', output)
    if not total or total.group(1) == '0':
        return name, None, 'the facts did not run: ' + output[-300:]
    failed = sorted(set(re.findall(r'HistoryAction(?:Machine|Static|Tool)Tests\.(\w+)(?:\([^\n]*\))? \[FAIL\]', output)))
    if len(failed) == 0 and total.group(3) != '0':
        return name, None, f'{total.group(3)} failed and none was named'
    return name, failed, ''


held = True
work.mkdir(parents=True, exist_ok=True)
with concurrent.futures.ThreadPoolExecutor(int(os.environ.get('AT_ONCE', '3'))) as pool:
    for name, failed, problem in pool.map(run, enumerate(MUTATIONS, 1)):
        if problem or not failed:
            held = False
        print(f'{"NOT RUN" if problem else "held" if failed else "NOT HELD"}\t{name}\t{problem or ", ".join(failed)}', flush=True)
sys.exit(0 if held else 1)
