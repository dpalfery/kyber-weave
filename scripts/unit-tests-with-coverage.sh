#!/usr/bin/env bash
# Build, then run the unit tests once and write which lines they ran to artifacts/coverage.
# `kyber-weave review test-proof` runs this, so it must build: tests of an old build prove nothing.
set -euo pipefail

cd "$(dirname "$0")/.."
dotnet tool restore > /dev/null
dotnet build KyberWeave.sln -c Release -v quiet --nologo

# Apple chips cannot load the coverage profiler, so the product files are instrumented before the run and restored after it.
files=()
for file in tests/*/bin/Release/net10.0/KyberWeave.*.dll; do
  case "$file" in
    *.Tests.dll | *.Testing.dll | tests/KyberWeave.Integration.Tests/*) ;;
    *) files+=(--include-files "$file") ;;
  esac
done

dotnet dotnet-coverage collect --nologo --output-format cobertura --output artifacts/coverage/unit.cobertura.xml \
  "${files[@]}" "dotnet test --solution KyberWeave.Unit.slnf -c Release --no-build"
