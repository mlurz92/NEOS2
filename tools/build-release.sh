#!/usr/bin/env bash
# Erzeugt die Windows-Release-Artefakte (x64, self-contained, ohne .NET-Installation lauffähig):
#   dist/NEOS_Portable_<Version>_win-x64.zip   – portable Version (entpacken, NEOS.exe starten)
#   dist/NEOS-Setup-<Version>.exe              – Installationsprogramm (Benutzerinstallation, Verknüpfungen, Update mit Datenerhalt)
set -euo pipefail
cd "$(dirname "$0")/.."
VER=$(grep -oP '(?<=<Version>)[^<]+' Directory.Build.props)
OUT=dist; PUB=$OUT/publish/NEOS
rm -rf "$OUT"; mkdir -p "$PUB"
dotnet publish src/NEOS.App -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true \
  -p:DebugType=none -p:DebugSymbols=false -o "$PUB" -nologo -v q
rm -f "$PUB"/*.pdb
cp docs/Benutzer-und-IT-Hinweise.md "$PUB/LIESMICH.md"
( cd "$OUT/publish" && zip -qr9 "../NEOS_Portable_${VER}_win-x64.zip" NEOS )
( cd "$PUB" && rm -f ../../payload.zip && zip -qr9 ../../payload.zip . )
dotnet publish tools/NEOS.Setup -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true \
  -p:DebugType=none -p:Payload="$PWD/$OUT/payload.zip" -o "$OUT/setup" -nologo -v q
mv "$OUT/setup/NEOS-Setup.exe" "$OUT/NEOS-Setup-${VER}.exe"
rm -rf "$OUT/setup" "$OUT/payload.zip"
( cd "$OUT" && sha256sum NEOS-Setup-*.exe NEOS_Portable_*.zip > SHA256SUMS.txt )
ls -la "$OUT"
