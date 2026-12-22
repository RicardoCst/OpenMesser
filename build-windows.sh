#!/usr/bin/env bash
# Windows build: compiles against Microsoft's own .NET Framework 4 reference assemblies, so a call
# that exists in Mono but not in Windows is a compile error. Usage: build-windows.sh <ref dir> <out.exe> [mcs options / extra .cs]
# <ref dir>: build/.NETFramework/v4.0 of the NuGet package Microsoft.NETFramework.ReferenceAssemblies.net40
set -euo pipefail
REF=$(realpath "$1"); OUT=$(realpath -m "$2"); shift 2
cd "$(dirname "$0")"
mcs -nologo -optimize+ -platform:x86 -target:winexe -out:"$OUT" -noconfig -nostdlib \
  -r:"$REF/mscorlib.dll" -r:"$REF/System.dll" -r:"$REF/System.Core.dll" -r:"$REF/System.Windows.Forms.dll" \
  -r:"$REF/System.Drawing.dll" -r:"$REF/System.Web.Extensions.dll" -r:"$REF/System.Management.dll" "$@" \
  $(find . -name '*.cs' -not -path './build/*' -not -path './tools/*' -not -path './tests/*' | sort)
