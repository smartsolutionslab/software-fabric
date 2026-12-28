#!/usr/bin/env bash
# What a release does before it publishes: builds the solution under the version a release has (VersionPrefix with the
# suffix cleared), runs the generator's own tests on that build, and puts the package through build/tool-check.sh, which
# leaves it in <feed>. ci.yml builds <prefix>-dev, so a test that depends on the version fails only here (#1111).
#
# The release workflow (.github/workflows/release.yml) passes the pushed tag, which must name the version, and publishes
# the package afterwards. Without a tag it is the rehearsal (.github/workflows/release-rehearsal.yml), which checks the
# commit as if tagged v<VersionPrefix>. This script publishes nothing.
# Needs what building a generated project needs: its pinned SDK and the Aspire CLI bundle.
# Usage: build/release-check.sh <feed> [<tag>]
set -euo pipefail

if [[ $# -lt 1 || $# -gt 2 ]]; then
  echo "Usage: build/release-check.sh <feed> [<tag>]" >&2
  exit 2
fi
mkdir -p "$1"
feed="$(cd "$1" && pwd)"
cd "$(dirname "$0")/.."
tag="${2:-v$(dotnet msbuild src/Fabric.Cli/Fabric.Cli.csproj -getProperty:VersionPrefix)}"

dotnet build Fabric.slnx -c Release -p:VersionSuffix=
# The generator's own tests; the pack and profile tests run in ci.yml on every push to main.
dotnet test --project tests/Fabric.Core.Tests/Fabric.Core.Tests.csproj -c Release --no-build
dotnet test --project tests/Fabric.Cli.Tests/Fabric.Cli.Tests.csproj -c Release --no-build
# Packs the tool, installs it from the folder feed, generates a profile with it and builds the result.
build/tool-check.sh lean-crud "$feed" --release "$tag"
