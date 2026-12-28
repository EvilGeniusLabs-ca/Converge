#!/usr/bin/env bash
#
# Builds, tests, and publishes Converge. The twin of build.ps1, for Linux and macOS.
#
# Publishes the Converge desktop application as a self-contained single file,
# into artifacts/publish/<runtime>/.
#
# Usage:
#   ./build.sh                          test, then publish for this machine
#   ./build.sh --all                    publish for every supported runtime
#   ./build.sh --runtime linux-arm64    publish for one named runtime (repeat for more)
#   ./build.sh --configuration Debug    Debug instead of Release
#   ./build.sh --skip-tests             publish without running the tests first
#   ./build.sh --package                also build the downloads into artifacts/packages/
#                                       (zip, tar.gz; .app and .dmg on a Mac - packaging/)
#   ./build.sh --sign                   sign the release (release builds only): the Windows
#                                       exe with Authenticode before packaging
#                                       (packaging/sign-windows.sh), and with --package,
#                                       SHA256SUMS + SHA256SUMS.asc over the downloads, GPG
#                                       (packaging/checksums.sh)
#   ./build.sh --no-checksums           with --sign, skip SHA256SUMS (CI build jobs: the
#                                       release job sums every platform's files at once)
#
# --package starts artifacts/packages/ empty, so one run makes one complete set: name
# every runtime the release needs in the same run.

set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
solution="$root/Converge.slnx"
publish_root="$root/artifacts/publish"

supported=(win-x64 linux-x64 linux-arm64 osx-x64 osx-arm64)

# The one publishable project. Converge.Data is a library and rides along inside it.
project="$root/src/Converge/Converge.csproj"

configuration=Release
requested=()
all=false
skip_tests=false
package=false
sign=false
checksums=true

die() { echo "error: $*" >&2; exit 1; }

while [[ $# -gt 0 ]]; do
    case "$1" in
        --all)              all=true; shift ;;
        --runtime|-r)       requested+=("${2:-}"); shift 2 ;;
        --configuration|-c) configuration="${2:-}"; shift 2 ;;
        --skip-tests)       skip_tests=true; shift ;;
        --package)          package=true; shift ;;
        --sign)             sign=true; shift ;;
        --no-checksums)     checksums=false; shift ;;
        -h|--help)          sed -n '3,26p' "${BASH_SOURCE[0]}" | sed 's/^# \{0,1\}//'; exit 0 ;;
        *)                  die "unknown argument: $1" ;;
    esac
done

host_runtime() {
    local os cpu
    case "$(uname -s)" in
        Linux)  os=linux ;;
        Darwin) os=osx ;;
        MINGW*|MSYS*|CYGWIN*) os=win ;;
        *) die "unrecognised operating system: $(uname -s)" ;;
    esac
    case "$(uname -m)" in
        x86_64|amd64)  cpu=x64 ;;
        arm64|aarch64) cpu=arm64 ;;
        *) die "unsupported architecture: $(uname -m)" ;;
    esac
    echo "$os-$cpu"
}

if [[ "$all" == true ]]; then
    runtimes=("${supported[@]}")
elif [[ ${#requested[@]} -gt 0 ]]; then
    for runtime in "${requested[@]}"; do
        [[ " ${supported[*]} " == *" $runtime "* ]] || die "unsupported runtime: $runtime (one of: ${supported[*]})"
    done
    runtimes=("${requested[@]}")
else
    runtimes=("$(host_runtime)")
    [[ " ${supported[*]} " == *" ${runtimes[0]} "* ]] || die "this machine's runtime (${runtimes[0]}) is not a supported target; use --runtime"
    echo "No runtime given, using this machine's: ${runtimes[0]}"
fi

# Only release builds are signed, never development builds.
if [[ "$sign" == true && "$configuration" != Release ]]; then
    die "--sign is for release builds only; drop --configuration $configuration"
fi

echo "Building $configuration"
dotnet build "$solution" -c "$configuration" --nologo

if [[ "$skip_tests" != true ]]; then
    # No test project exists yet. Once tests/ holds one, this runs it and a
    # failure stops the publish.
    if [[ -d "$root/tests" ]] && find "$root/tests" -name '*.csproj' -print -quit | grep -q .; then
        echo "Running tests"
        # No --nologo here: dotnet test forwards unknown options to the test app, and
        # Microsoft.Testing.Platform rejects it and runs zero tests.
        dotnet test --solution "$solution" -c "$configuration" --no-build
    else
        echo "No test projects under tests/ - nothing to run."
    fi
fi

if [[ "$package" == true ]]; then rm -rf "$root/artifacts/packages"; fi

for rid in "${runtimes[@]}"; do
    out="$publish_root/$rid"
    echo "Publishing $rid --> $out"

    # Self-contained, single file, and trimmed come from Directory.Build.props,
    # which applies them whenever a runtime identifier is named.
    dotnet publish "$project" \
        -c "$configuration" \
        -r "$rid" \
        -o "$out" \
        --nologo

    # Sign before packaging, so the exe inside the zip is the signed one.
    if [[ "$sign" == true && "$rid" == win-* ]]; then
        "$root/packaging/sign-windows.sh" "$out"
    fi

    if [[ "$package" == true ]]; then
        if [[ "$rid" == osx-* && "$(uname -s)" == Darwin ]]; then
            "$root/packaging/pack-macapp.sh" "$out"
        fi
        "$root/packaging/package-platform.sh" "$rid" "$out"
    fi
done

# Last, so the sums cover every download this run made, signed exes included.
if [[ "$sign" == true && "$checksums" == true ]]; then
    if [[ "$package" == true ]]; then
        echo "Writing and signing SHA256SUMS"
        "$root/packaging/checksums.sh" "$root/artifacts/packages"
    else
        echo "No SHA256SUMS: it covers the downloads, so it needs --package."
    fi
fi

echo
echo "Done. Output:"
for rid in "${runtimes[@]}"; do echo "  $publish_root/$rid"; done
if [[ "$package" == true ]]; then echo "  $root/artifacts/packages"; fi
