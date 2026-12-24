#!/usr/bin/env bash
# Compile OpenMesser with Mono on Linux.
# Needs: mono-devel (mcs) — e.g. `sudo apt install mono-devel libgdiplus`
# Output: build/OpenMesser.exe + data files (run with `mono build/OpenMesser.exe`)
set -euo pipefail
cd "$(dirname "$0")"
OUT=build
mkdir -p "$OUT"
mcs -nologo -optimize+ -target:winexe -out:"$OUT/OpenMesser.exe" \
  -r:System.Windows.Forms.dll -r:System.Drawing.dll \
  -r:System.Web.Extensions.dll -r:System.Management.dll \
  $(find . -name '*.cs' -not -path './build/*' -not -path './tools/*' -not -path './tests/*' | sort)
cp zones.json dtc.json bsi-open-zones.json bsi-mapped-params.json bsi2004-variants.json "$OUT/"
rm -rf "$OUT/packs"
cp -r packs "$OUT/"
rm -rf "$OUT/lang"
cp -r lang "$OUT/"
[ -f logo.png ] && cp logo.png "$OUT/" || true
echo "Built $OUT/OpenMesser.exe"
