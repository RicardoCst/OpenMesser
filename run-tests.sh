#!/usr/bin/env bash
# Checks that need no car, no adapter and no private data. Needs mono-devel, python3 and an X display (xvfb-run in CI).
set -euo pipefail
cd "$(dirname "$0")"
OUT=$(mktemp -d)
trap 'rm -rf "$OUT"' EXIT
# The language files hold every text of the program, and no translation has a mistake in it.
python3 tools/langs.py --check
mcs -nologo -nowarn:0168,0219,0414,0649,0169 -out:"$OUT/tests.exe" -main:Tests \
  -r:System.Windows.Forms.dll -r:System.Drawing.dll -r:System.Web.Extensions.dll -r:System.Management.dll \
  $(find . -name '*.cs' -not -path './build/*' -not -path './tools/*' | sort)
XDG_DATA_HOME="$OUT/data" XDG_CONFIG_HOME="$OUT/config" mono "$OUT/tests.exe" "$PWD" "$OUT" "$@"
