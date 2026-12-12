#!/usr/bin/env bash
# Proves the packed ConfIT package behaves for a clean consumer. Run it as `make pack.check`, from anywhere.
#
#   1. Packs the library as a unique prerelease version.
#   2. Asserts the package: no FluentAssertions dependency (ConfIT references no assertion library, and
#      FluentAssertions 8 and later is commercially licensed), and build/ + buildTransitive/ ConfIT.targets present.
#   3. Builds a committed consumer project (test/PackCheck/Consumer, outside both solutions) against that package
#      only, for every target framework, in three variants, and compares the test files found in each output
#      folder with the files that variant must produce:
#        default      the package's targets copy TestCase/** and suite.config.yaml with no project-file entries
#        opt-out      -p:ConfITCopyTestFiles=false copies only what the project lists itself
#        folder list  -p:ConfITTestFolders=Scenarios copies Scenarios/** instead of TestCase/**
#   4. Removes the version from the global NuGet packages folder and its working files, on every way out.
#
# The consumer restores from the packed package only: ConfIT's own dependencies come from the global packages
# folder, which the build that precedes a pack has filled, so the verdict never depends on the network.
#
# PACK_CHECK_SDK   optional .NET SDK version to pin for the consumer (a global.json in the temporary copy), to run the
#                  same check on a second SDK, for example the one CI uses.
# DOTNET           the dotnet executable (default: dotnet).
#
# Exit codes: 0 every assertion held, 1 one did not (each missing or unexpected file, or a failed build, is named),
#             2 the check could not run.
set -u

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
dotnet="${DOTNET:-dotnet}"
fixture="$root/test/PackCheck/Consumer"
version="0.0.0-packcheck.$(date +%s).$$"
# The physical path: MSBuild drops the folder part of a globbed item under a symlinked directory (macOS TMPDIR is
# under the /var symlink), which would copy every test file flat.
work="$(cd "$(mktemp -d)" && pwd -P)"
failed=0

globals="$("$dotnet" nuget locals global-packages -l 2>/dev/null | sed 's/^global-packages: *//')"
if [ ! -d "$globals" ]; then
  echo "pack-check: cannot find the global NuGet packages folder (got '$globals'), so the packed version could not be purged" >&2
  exit 2
fi

cleanup() {
  rm -rf "$work"
  rm -rf "${globals%/}/confit/$version"
  rmdir "${globals%/}/confit" 2>/dev/null    # only when nothing else is cached under it
}
trap cleanup EXIT
trap 'exit 130' INT TERM

fail() { echo "pack-check: $*" >&2; failed=1; }
abort() { echo "pack-check: $*" >&2; exit 2; }

#region Pack and assert the package

packages="$work/pkgs"
if ! "$dotnet" pack "$root/src/ConfIT/ConfIT.csproj" --configuration Release -nologo --verbosity quiet \
      -p:Version="$version" -p:NoWarn=NU1510 --output "$packages" >"$work/pack.log" 2>&1; then
  cat "$work/pack.log" >&2
  abort "dotnet pack failed"
fi

package="$(ls "$packages"/*.nupkg 2>/dev/null | head -1)"
[ -n "$package" ] || abort "dotnet pack produced no .nupkg"
entries="$(unzip -Z1 "$package" 2>/dev/null)" && [ -n "$entries" ] || abort "cannot list the entries of $package"
nuspec="$(unzip -p "$package" '*.nuspec' 2>/dev/null)" && [ -n "$nuspec" ] || abort "cannot read the .nuspec in $package"

if grep -qiE '<dependency[^>]*[[:space:]]id="FluentAssertions"' <<<"$nuspec"; then
  fail "the package lists a dependency on FluentAssertions"
fi
for entry in build/ConfIT.targets buildTransitive/ConfIT.targets; do
  grep -qxF "$entry" <<<"$entries" || fail "the package does not contain $entry"
done

#endregion

#region Build the consumer in each variant

consumer="$work/consumer"
cp -R "$fixture" "$consumer"
rm -rf "$consumer/bin" "$consumer/obj"

if [ -n "${PACK_CHECK_SDK:-}" ]; then
  printf '{ "sdk": { "version": "%s", "rollForward": "latestPatch", "allowPrerelease": false } }\n' \
    "$PACK_CHECK_SDK" > "$consumer/global.json"
fi
sdk="$(cd "$consumer" && "$dotnet" --version 2>/dev/null)"
# The consumer builds for every framework the library supports: read from the library, never kept here, so a new
# target framework is checked the day it is added.
library_frameworks="$(sed -n 's|.*<TargetFrameworks>\(.*\)</TargetFrameworks>.*|\1|p' "$root/src/ConfIT/ConfIT.csproj" | head -1)"
[ -n "$library_frameworks" ] || abort "no TargetFrameworks in src/ConfIT/ConfIT.csproj"
sed "s|<TargetFrameworks>.*</TargetFrameworks>|<TargetFrameworks>$library_frameworks</TargetFrameworks>|" \
    "$consumer/Consumer.csproj" > "$consumer/Consumer.csproj.new" && mv "$consumer/Consumer.csproj.new" "$consumer/Consumer.csproj"
frameworks="${library_frameworks//;/ }"

if ! (cd "$consumer" && "$dotnet" restore -nologo --verbosity quiet --source "$packages" \
        -p:ConfITPackageVersion="$version") >"$work/restore.log" 2>&1; then
  cat "$work/restore.log" >&2
  abort "the consumer could not restore the packed ConfIT $version"
fi

# The test files the variant's output folder holds, one relative path per line.
found_in() {
  (cd "$1" && find . -type f \( -path './TestCase/*' -o -path './Scenarios/*' \
      -o -name suite.config.yaml -o -name appsettings.Tests.json \) | sed 's|^\./||' | LC_ALL=C sort)
}

# build_variant <name> <expected files, one per line> [msbuild property]...
build_variant() {
  local name="$1" expected="$2"
  shift 2

  if ! (cd "$consumer" && "$dotnet" build --no-restore --no-incremental --configuration Release -nologo \
          --verbosity quiet -p:ConfITPackageVersion="$version" -p:BaseOutputPath="bin/$name/" "$@") \
          >"$work/build-$name.log" 2>&1; then
    tail -20 "$work/build-$name.log" >&2
    fail "[$name] the consumer did not build"
    return
  fi

  local framework dir actual file
  expected="$(printf '%s\n' "$expected" | LC_ALL=C sort)"
  for framework in $frameworks; do
    dir="$consumer/bin/$name/Release/$framework"
    [ -d "$dir" ] || { fail "[$name/$framework] no output folder"; continue; }
    actual="$(found_in "$dir")"
    while IFS= read -r file; do
      [ -n "$file" ] && fail "[$name/$framework] missing from the output folder: $file"
    done < <(LC_ALL=C comm -23 <(printf '%s\n' "$expected") <(printf '%s\n' "$actual"))
    while IFS= read -r file; do
      [ -n "$file" ] && fail "[$name/$framework] must not be in the output folder: $file"
    done < <(LC_ALL=C comm -13 <(printf '%s\n' "$expected") <(printf '%s\n' "$actual"))
  done
}

build_variant default "
suite.config.yaml
TestCase/a.yaml
TestCase/b.yml
TestCase/c.json
TestCase/content.yaml
TestCase/d.graphql
TestCase/explicit.yaml
TestCase/Request/body.json
TestCase/Response/expected.json"

build_variant opt-out "
TestCase/explicit.yaml" -p:ConfITCopyTestFiles=false

build_variant folder-list "
Scenarios/s1.yaml
suite.config.yaml
TestCase/explicit.yaml" -p:ConfITTestFolders=Scenarios

#endregion

if [ $failed -ne 0 ]; then
  exit 1
fi
echo "  ✓ clean consumer (SDK $sdk, $frameworks): default, opt-out and folder-list variants copy exactly the expected files"
exit 0
