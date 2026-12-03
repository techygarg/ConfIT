#!/usr/bin/env bash
# Asserts what a packed ConfIT package lists and contains.
#
#   tools/check-package.sh <directory> [--forbid <package-id>]... [--require <entry>]...
#
# <directory> holds exactly one .nupkg.
#   --forbid <package-id>  the package must not list that dependency, for any target framework. With no --forbid
#                          at all, FluentAssertions is forbidden: ConfIT references no assertion library, so a
#                          consumer who adds ConfIT is never handed one (FluentAssertions 8 and later is
#                          commercially licensed).
#   --require <entry>      the package must contain that path, for example build/ConfIT.targets.
#
# Exit codes: 0 clean, 1 a forbidden dependency is listed or a required entry is missing (each one named),
#             2 the package could not be found or read.
set -u

usage() { echo "usage: check-package.sh <directory> [--forbid <package-id>]... [--require <entry>]..." >&2; exit 2; }

[ $# -ge 1 ] || usage
directory="$1"
shift

forbidden=()
required=()
while [ $# -gt 0 ]; do
  case "$1" in
    --forbid)  [ $# -ge 2 ] || usage; forbidden+=("$2"); shift 2 ;;
    --require) [ $# -ge 2 ] || usage; required+=("$2");  shift 2 ;;
    *) usage ;;
  esac
done
[ ${#forbidden[@]} -eq 0 ] && forbidden=(FluentAssertions)

if [ ! -d "$directory" ]; then
  echo "check-package: '$directory' is not a directory" >&2
  exit 2
fi

shopt -s nullglob
packages=("$directory"/*.nupkg)
if [ ${#packages[@]} -ne 1 ]; then
  echo "check-package: expected one .nupkg in $directory, found ${#packages[@]}" >&2
  exit 2
fi
package="${packages[0]}"
name="$(basename "$package")"

if ! entries="$(unzip -Z1 "$package" 2>/dev/null)" || [ -z "$entries" ]; then
  echo "check-package: cannot list the entries of $package" >&2
  exit 2
fi
if ! nuspec="$(unzip -p "$package" '*.nuspec' 2>/dev/null)" || [ -z "$nuspec" ]; then
  echo "check-package: cannot read the .nuspec in $package" >&2
  exit 2
fi

status=0
for id in "${forbidden[@]}"; do
  if grep -qiE "<dependency[^>]*[[:space:]]id=\"${id}\"" <<<"$nuspec"; then
    echo "check-package: $name lists a dependency on $id" >&2
    status=1
  fi
done
for entry in "${required[@]}"; do
  if ! grep -qxF "$entry" <<<"$entries"; then
    echo "check-package: $name does not contain $entry" >&2
    status=1
  fi
done

if [ $status -eq 0 ]; then
  echo "  ✓ $name lists no dependency on: ${forbidden[*]}${required[*]:+; contains: ${required[*]}}"
fi
exit $status
