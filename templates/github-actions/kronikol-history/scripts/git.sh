# Sourced by the scripts that run git, after lib.sh.
#
# Their git keeps the machine's configuration (proxies, CA bundles, URL rewrites, commit signing) and sets five things
# of its own over it, through the environment, so that nothing reaches a file or a command line
# (plans/HISTORY_ACTION_PLAN.md section 4.9):
#   - no prompt and no credential manager window, so nothing waits for a person, as actions/checkout sets for its git;
#   - no credential helper but one of the action's own, for this server, which answers with the token again: a wrong one
#     fails at once, and nothing of the machine's is asked for another, made to wait or told to erase what it stores
#     (plan F15). An askpass program would be asked whatever GIT_TERMINAL_PROMPT says, but only once no helper has
#     answered. GIT_ASKPASS is left alone, because a proxy's password or a certificate's can come from there;
#   - no line-ending conversion: the ledger's bytes are the tool's;
#   - no hook of the machine's: a policy hook meant for people's commits does not stop the data commit;
#   - the token as actions/checkout's header, for the remote's server only, set after the same key is emptied, so a
#     header the machine holds is not sent beside it (AZURE_DEVOPS_PARITY_PLAN.md F13), and set for the remote's own URL
#     as well. Git takes the header of the longest URL that matches: one the machine holds for an owner's repositories
#     would win over the server's, and the push would be made as whoever it names. The server's covers a URL the machine
#     rewrites to another on the same server.
# The header's value is masked before git first runs: the runner on its own masks the token inside it. Git hides it as well
# where it traces its requests (GIT_TRACE_CURL), but 2.32 and older only when it is spelled "Authorization:".
#
# Needs KRONIKOL_HISTORY_REMOTE, KRONIKOL_HISTORY_TOKEN (may be empty) and KRONIKOL_HISTORY_AUTH: basic, the
# x-access-token form github.com takes, or bearer.

unset GIT_DIR GIT_WORK_TREE GIT_INDEX_FILE GIT_OBJECT_DIRECTORY GIT_ALTERNATE_OBJECT_DIRECTORIES GIT_NAMESPACE GIT_COMMON_DIR
export GIT_TERMINAL_PROMPT=0 GCM_INTERACTIVE=Never

# Where a fetch puts the branch's tip. FETCH_HEAD is whatever was fetched there last, by any program: an editor that keeps
# every repository of the disk up to date fetches in these too, and any fetch empties it first.
KH_FETCHED=refs/kronikol-history/fetched

# KEY and VALUE for every git this script runs, after whatever configuration the environment already carries. Each is
# kept in KH_GIT_PARAMETERS as well, quoted as git -c quotes its own, for a git that reads none of these variables.
KH_GIT_PARAMETERS=
kh_git_config() {
  local n=${GIT_CONFIG_COUNT:-0} pair="$1=$2" quote="'" escaped="'\\''"
  export "GIT_CONFIG_KEY_$n=$1" "GIT_CONFIG_VALUE_$n=$2"
  export GIT_CONFIG_COUNT=$((n + 1))
  KH_GIT_PARAMETERS="${KH_GIT_PARAMETERS:+$KH_GIT_PARAMETERS }'${pair//$quote/$escaped}'"
}

# The header, for the server and for the remote's own URL.
kh_git_header() {
  kh_git_config "http.$KH_SERVER.extraheader" "$1"
  kh_git_config "http.$KRONIKOL_HISTORY_REMOTE.extraheader" "$1"
}

KH_NO_HOOKS=$(kh_native "$KH_TEMP/kronikol-history-no-hooks")
kh_git_config credential.helper ""
kh_git_config core.autocrlf false
kh_git_config core.hooksPath "$KH_NO_HOOKS"

case "${KRONIKOL_HISTORY_REMOTE:?KRONIKOL_HISTORY_REMOTE names the repository that holds the ledger}" in
  http://* | https://*)
    KH_SERVER=$(printf '%s\n' "$KRONIKOL_HISTORY_REMOTE" | sed -E 's#^(https?://[^/]+).*#\1/#')
    export KRONIKOL_HISTORY_TOKEN=${KRONIKOL_HISTORY_TOKEN:-}
    kh_git_config "credential.$KH_SERVER.helper" '!f() { test "$1" != get || { echo username=x-access-token; echo "password=$KRONIKOL_HISTORY_TOKEN"; }; }; f'
    kh_git_header ""
    if [ -n "$KRONIKOL_HISTORY_TOKEN" ]; then
      case "${KRONIKOL_HISTORY_AUTH:?KRONIKOL_HISTORY_AUTH is basic or bearer}" in
        basic) KH_CREDENTIAL=$(printf 'x-access-token:%s' "$KRONIKOL_HISTORY_TOKEN" | base64 | tr -d '\r\n') ;;
        bearer) KH_CREDENTIAL=$KRONIKOL_HISTORY_TOKEN ;;
        *)
          kh_error "KRONIKOL_HISTORY_AUTH is '$KRONIKOL_HISTORY_AUTH': basic or bearer"
          exit 2
          ;;
      esac
      kh_mask "$KH_CREDENTIAL"
      kh_git_header "Authorization: $KRONIKOL_HISTORY_AUTH $KH_CREDENTIAL"
      unset KH_CREDENTIAL
    fi
    ;;
esac

# Git reads GIT_CONFIG_COUNT from 2.31 on, and an older one ignores it without a word: it would send no token, and take
# whatever credential the machine has for the server instead. So git is asked for one of the settings, and one that has
# not heard gets them all where git -c puts its own. That variable is git's to change, and in 2.31 it did, but no git
# older than that will be released again (plans/HISTORY_ACTION_MACHINE_PLAN.md).
if [ "$(git -C "$KH_TEMP" config --get core.hooksPath 2> /dev/null)" != "$KH_NO_HOOKS" ]; then
  export GIT_CONFIG_PARAMETERS="${GIT_CONFIG_PARAMETERS:+$GIT_CONFIG_PARAMETERS }$KH_GIT_PARAMETERS"
fi
unset KH_GIT_PARAMETERS
