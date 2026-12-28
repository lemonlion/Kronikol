# Loaded through BASH_ENV by the scripts under test: the machine's git, acting as one from before 2.31 as far as the
# action can tell. STAND_IN is the version it stands for. It reads nothing from GIT_CONFIG_COUNT, refuses GIT_CONFIG_PARAMETERS
# in the form 2.31 gave it and, before 2.28, has no init -b and refuses a first fetch --filter. results/stand-in.txt compares the matrix on it with the matrix on the real
# versions. The facts have the same one in C# (StandInMachine.OldGit).
git() {
  local minor=${STAND_IN#*.}
  minor=${minor%%.*}
  case ${GIT_CONFIG_PARAMETERS:-} in
    *"'='"*) echo "error: bogus format in GIT_CONFIG_PARAMETERS" >&2; echo "fatal: unable to parse command-line config" >&2; return 128 ;;
  esac
  if [ "$minor" -lt 28 ]; then
    case " $* " in
      *" init "*" -b "*) echo "error: unknown switch \`b'" >&2; echo "usage: git init [-q | --quiet] [--bare] [<directory>]" >&2; return 129 ;;
      *" fetch "*" --filter="*) echo "fatal: --filter can only be used when extensions.partialClone is set" >&2; return 128 ;;
    esac
  fi
  env -u GIT_CONFIG_COUNT git "$@"
}
