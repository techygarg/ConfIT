#!/usr/bin/env bash
# Fails when a packed ConfIT package lists a dependency it must not carry.
#
#   tools/check-package.sh <directory> [package-id ...]
#
# <directory> holds exactly one .nupkg. The ids default to FluentAssertions: ConfIT references no assertion library,
# so a consumer who adds ConfIT is never handed one (FluentAssertions 8 and later is commercially licensed).
# Every dependency group of the .nuspec is searched, so a dependency of any target framework is caught.
#
# Exit codes: 0 clean, 1 a forbidden dependency is listed, 2 the package could not be found or read.
set -u

directory="${1:-}"
shift || true
forbidden=("$@")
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

if ! nuspec="$(unzip -p "${packages[0]}" '*.nuspec' 2>/dev/null)" || [ -z "$nuspec" ]; then
  echo "check-package: cannot read the .nuspec in ${packages[0]}" >&2
  exit 2
fi

status=0
for id in "${forbidden[@]}"; do
  if grep -qiE "<dependency[^>]*[[:space:]]id=\"${id}\"" <<<"$nuspec"; then
    echo "check-package: $(basename "${packages[0]}") lists a dependency on $id" >&2
    status=1
  fi
done

if [ $status -eq 0 ]; then
  echo "  ✓ $(basename "${packages[0]}") lists no dependency on: ${forbidden[*]}"
fi
exit $status
