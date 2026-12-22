#!/bin/bash
# Crea el .deb y la AppImage a partir de la app ya publicada. Lo llama instalador/crear-linux.ps1; no necesita administrador.
# Uso: crear.sh <app> <iconos> <licencias> <versión> <salida> <caché>
set -euo pipefail
app=$1 iconos=$2 licencias=$3 version=$4 salida=$5 cache=$6
aqui=$(cd "$(dirname "$0")" && pwd)
for p in dpkg-deb mksquashfs curl; do command -v $p >/dev/null || { echo "Falta $p: sudo apt install dpkg squashfs-tools curl" >&2; exit 1; }; done
obra=$(mktemp -d); trap 'rm -rf "$obra"' EXIT # en el disco de Linux: el de Windows no guarda los permisos
umask 022

# Lo común a los dos: /usr
raiz=$obra/raiz
mkdir -p "$raiz/usr/lib/rastro" "$raiz/usr/share/applications" "$raiz/usr/share/doc/rastro"
cp -r "$app/." "$raiz/usr/lib/rastro/"
cp "$licencias"/* "$raiz/usr/share/doc/rastro/"
cp "$aqui/rastro.desktop" "$raiz/usr/share/applications/"
for png in "$iconos"/*.png; do n=$(basename "$png" .png); install -Dm644 "$png" "$raiz/usr/share/icons/hicolor/${n}x$n/apps/rastro.png"; done
find "$raiz" -type d -exec chmod 755 {} +; find "$raiz" -type f -exec chmod 644 {} +
chmod 755 "$raiz/usr/lib/rastro/rastro"; rm -f "$raiz/usr/lib/rastro/createdump"

# .deb
deb=$obra/deb; cp -a "$raiz" "$deb"
mkdir -p "$deb/DEBIAN" "$deb/usr/bin" "$deb/usr/share/polkit-1/actions"
ln -s ../lib/rastro/rastro "$deb/usr/bin/rastro"
install -m644 "$aqui/rastro.policy" "$deb/usr/share/polkit-1/actions/io.github.thenetworkme.rastro.policy"
install -m755 "$aqui/prerm" "$deb/DEBIAN/prerm"
cat > "$deb/DEBIAN/control" <<FIN
Package: rastro
Version: $version
Architecture: amd64
Maintainer: thenetworkme <thenetworkme@users.noreply.github.com>
Installed-Size: $(du -sk "$deb/usr" | cut -f1)
Depends: libc6 (>= 2.27), libgcc-s1, libstdc++6, libssl3t64 | libssl3 | libssl1.1, ca-certificates, libgtk-3-0t64 | libgtk-3-0, libwebkit2gtk-4.1-0, libsqlite3-0, libx11-6, libxss1, xdg-utils
Recommends: libsecret-1-0, libxapp1, pkexec | policykit-1, libcanberra-gtk3-module | pulseaudio-utils
Section: utils
Priority: optional
Homepage: https://github.com/thenetworkme/Rastrus
Description: Registro de tiempo y sesiones de enfoque
 Anota qué aplicaciones usas y cuánto tiempo, con sesiones, tareas y pomodoro
 en una píldora siempre a mano. Los datos se guardan en tu equipo.
FIN
(cd "$deb" && find usr -type f -print0 | sort -z | xargs -0 md5sum > DEBIAN/md5sums)
dpkg-deb --root-owner-group -Zxz --build "$deb" "$obra/rastro.deb" >/dev/null # xz: lo abre cualquier Debian

# AppImage: un programa pequeño que monta lo que lleva pegado detrás.
motor=$cache/appimage-20251108
if [ ! -f "$motor" ]; then
    curl -fsSL -o "$obra/motor" https://github.com/AppImage/type2-runtime/releases/download/20251108/runtime-x86_64
    echo "2fca8b443c92510f1483a883f60061ad09b46b978b2631c807cd873a47ec260d  $obra/motor" | sha256sum -c --quiet
    cp "$obra/motor" "$motor"
fi
echo "2fca8b443c92510f1483a883f60061ad09b46b978b2631c807cd873a47ec260d  $motor" | sha256sum -c --quiet
img=$obra/img; cp -a "$raiz" "$img"
# libXss es la única que puede faltar en un escritorio normal. apt comprueba su firma.
(cd "$obra" && apt-get download libxss1 >/dev/null 2>&1 && dpkg-deb -x libxss1_*.deb xss)
cp -L "$obra/xss/usr/lib/x86_64-linux-gnu/libXss.so.1" "$img/usr/lib/rastro/"; chmod 644 "$img/usr/lib/rastro/libXss.so.1"
cp "$obra/xss/usr/share/doc/libxss1/copyright" "$img/usr/share/doc/rastro/libXss.txt"
install -m755 "$aqui/AppRun" "$img/AppRun"
cp "$aqui/rastro.desktop" "$img/"; cp "$iconos/256.png" "$img/rastro.png"; ln -s rastro.png "$img/.DirIcon"
mksquashfs "$img" "$obra/img.sq" -all-root -noappend -comp zstd -Xcompression-level 19 -b 256K -quiet -no-progress
cat "$motor" "$obra/img.sq" > "$obra/rastro.AppImage"

cp "$obra/rastro.deb" "$salida/rastro_${version}_amd64.deb"
cp "$obra/rastro.AppImage" "$salida/Rastro-x86_64.AppImage"
