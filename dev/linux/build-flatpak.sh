#!/bin/bash
# Builds PawnsModLoader-<version>-linux.flatpak into dist/. Needs the .NET 9 SDK, flatpak and flatpak-builder, and an
# already built loader in src/Pawns.Loader/bin/Release (that one needs the game's files).
set -eu
cd "$(dirname "$0")/../.."
id=io.github.bananabatch.PawnsModLoader
version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' src/Pawns.Manager.Linux/Pawns.Manager.Linux.csproj)
files=build/flatpak-files
rm -rf build && mkdir -p $files dist
dotnet publish src/Pawns.Manager.Linux -c Release -r linux-x64 --self-contained -o $files/app -p:DebugType=none
cp packaging/flatpak/$id.{svg,desktop,metainfo.xml,xml} LICENSE THIRD-PARTY-NOTICES.txt $files/
dotnet=$(dirname "$(readlink -f "$(command -v dotnet)")")
for file in LICENSE.txt ThirdPartyNotices.txt; do cp "$dotnet/$file" "$files/dotnet-$file"; done
flatpak remote-add --user --if-not-exists flathub https://dl.flathub.org/repo/flathub.flatpakrepo
flatpak-builder --user --install-deps-from=flathub --force-clean --disable-rofiles-fuse --repo=build/repo build/app packaging/flatpak/$id.yml
flatpak build-bundle --runtime-repo=https://dl.flathub.org/repo/flathub.flatpakrepo build/repo "dist/PawnsModLoader-$version-linux.flatpak" $id
ls -l dist/*.flatpak
