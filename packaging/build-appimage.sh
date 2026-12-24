#!/usr/bin/env bash
# Build a self-contained AppImage (Mono runtime + assemblies bundled with mkbundle,
# libgdiplus + its non-base deps and libMonoPosixHelper bundled as native libs).
# Intended for an Ubuntu 22.04 build host/container with:
#   apt install mono-devel libgdiplus libmono-system-windows-forms4.0-cil \
#               libmono-system-web-extensions4.0-cil libmono-system-management4.0-cil file wget
set -euo pipefail
cd "$(dirname "$0")/.."
VERSION="${VERSION:-dev}"
ARCH=x86_64
APP=openmesser
APPDIR="$PWD/build/AppDir"

./build-linux.sh
rm -rf "$APPDIR"
mkdir -p "$APPDIR/usr/lib/$APP" "$APPDIR/usr/lib/native" "$APPDIR/usr/share/applications" \
         "$APPDIR/usr/share/icons/hicolor/scalable/apps"

# 1) Single native executable: mono runtime + every referenced assembly + mono config.
# The stock config maps native libs to "$mono_libdir/lib*.so"; inside a bundle $mono_libdir
# is empty (-> "/libmono-native.so"), so drop the prefix and let dlopen find them through
# LD_LIBRARY_PATH (usr/lib/native, set by AppRun).
sed 's#\$mono_libdir/##g' /etc/mono/config > build/mono-config
mkbundle --simple --deps -L /usr/lib/mono/4.5 \
  --machine-config /etc/mono/4.5/machine.config --config build/mono-config \
  -o "$APPDIR/usr/lib/$APP/OpenMesser" build/OpenMesser.exe
chmod +x "$APPDIR/usr/lib/$APP/OpenMesser"
cp build/*.json "$APPDIR/usr/lib/$APP/"
cp -r build/packs build/lang "$APPDIR/usr/lib/$APP/"
rm -rf "$APPDIR/usr/lib/$APP/packs/private"
[ -f build/logo.png ] && cp build/logo.png "$APPDIR/usr/lib/$APP/" || true

# 2) Native libs P/Invoked through mono's dllmap (gdiplus -> libgdiplus.so.0,
#    MonoPosixHelper -> SerialPort on Linux), plus whatever they and the runtime link
#    against that is not part of a normal desktop base system.
find_lib() { ldconfig -p | awk -v n="$1" '$1==n {print $NF; exit}'; }
GDIP="$(find_lib libgdiplus.so.0)"
MPH="$(find_lib libMonoPosixHelper.so || true)"
[ -n "$MPH" ] || MPH="$(find /usr/lib -name 'libMonoPosixHelper.so*' 2>/dev/null | sort | head -1 || true)"
[ -n "$GDIP" ] && [ -n "$MPH" ] || { echo "libgdiplus / libMonoPosixHelper not found"; exit 1; }
cp -L "$GDIP" "$APPDIR/usr/lib/native/libgdiplus.so.0"
cp -L "$MPH" "$APPDIR/usr/lib/native/libMonoPosixHelper.so"
# System.Native (File.Exists etc. in Mono's corefx code) lives in libmono-native.so.
MN="$(find /usr/lib -name 'libmono-native.so*' \( -type f -o -type l \) 2>/dev/null | sort | head -1 || true)"
[ -n "$MN" ] || { echo "libmono-native.so not found"; exit 1; }
cp -L "$MN" "$APPDIR/usr/lib/native/libmono-native.so"

# AppImage excludelist essentials: never bundle glibc, X11/GL, fontconfig/freetype.
EXCLUDE='^(ld-linux|libc|libm|libdl|libpthread|librt|libresolv|libutil|libnsl|libgcc_s|libstdc\+\+|libX[a-zA-Z0-9]*|libxcb[a-z0-9-]*|libGL[A-Za-z]*|libEGL|libdrm|libfontconfig|libfreetype|libz|libexpat|libuuid|libharfbuzz|libgobject-2\.0|libglib-2\.0|libgio-2\.0|libgmodule-2\.0|libgthread-2\.0|libffi|libpcre[0-9]*|libbsd|libmd|libselinux|libmount|libblkid)\.so'
copy_deps() {
  ldd "$1" | awk '/=> \//{print $1" "$3}' | while read -r name path; do
    if [[ "$name" =~ $EXCLUDE ]]; then continue; fi
    [ -e "$APPDIR/usr/lib/native/$name" ] && continue
    cp -L "$path" "$APPDIR/usr/lib/native/$name"
    copy_deps "$path"
  done
}
copy_deps "$APPDIR/usr/lib/native/libgdiplus.so.0"
copy_deps "$APPDIR/usr/lib/native/libMonoPosixHelper.so"
copy_deps "$APPDIR/usr/lib/native/libmono-native.so"
copy_deps "$APPDIR/usr/lib/$APP/OpenMesser"
echo "Bundled native libs:"; ls -1 "$APPDIR/usr/lib/native"

# 3) AppImage metadata + launcher.
cp packaging/$APP.desktop "$APPDIR/usr/share/applications/"
cp packaging/$APP.desktop "$APPDIR/"
cp packaging/$APP.svg "$APPDIR/usr/share/icons/hicolor/scalable/apps/"
cp packaging/$APP.svg "$APPDIR/"
cp packaging/$APP.svg "$APPDIR/.DirIcon"
cp packaging/AppRun "$APPDIR/AppRun"; chmod +x "$APPDIR/AppRun"

# 4) Pack.
TOOL=build/appimagetool-$ARCH.AppImage
if [ ! -x "$TOOL" ]; then
  wget -q -O "$TOOL" "https://github.com/AppImage/appimagetool/releases/download/continuous/appimagetool-$ARCH.AppImage"
  chmod +x "$TOOL"
fi
OUTFILE="build/OpenMesser-${VERSION}-${ARCH}.AppImage"
APPIMAGE_EXTRACT_AND_RUN=1 ARCH=$ARCH "$TOOL" --no-appstream "$APPDIR" "$OUTFILE"
echo "Built $OUTFILE"
