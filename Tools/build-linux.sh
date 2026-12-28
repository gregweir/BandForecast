#!/usr/bin/env bash
# Ubuntu 24.04 amd64. Run from a clean extraction as a standard user.
set -euo pipefail
umask 077
cd "$(dirname "$0")/.."
[[ $(uname -sm) == 'Linux x86_64' && $(id -u) != 0 ]] || { echo "Use Linux x64 as a regular user" >&2; exit 1; }
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
export NUGET_PACKAGES="${NUGET_PACKAGES:-$HOME/.nuget/packages}"
export FC="${FC:-gfortran-13}"
[[ $(dotnet --version) == 10.0.405 && $("$FC" -dumpfullversion) == 13.3.0 ]] || { echo "See Tools/linux/BUILD.md for pinned tools" >&2; exit 1; }
out=$(mktemp -d "$PWD/output-linux-XXXXXXXX")
echo "Output: $out"
name=BandForecast-0.145.0-linux-x64
dest="$out/$name"
dotnet restore BandForecast.slnx --locked-mode --source https://api.nuget.org/v3/index.json
dotnet build BandForecast.slnx -c Release --no-restore -p:UseSharedCompilation=false
dotnet Tests/bin/Release/net10.0/BandForecast.Tests.dll
dotnet publish Desktop -c Release -r linux-x64 --self-contained true --no-restore \
    -p:UseSharedCompilation=false -p:NtiaSetup=true -p:LinuxStaticFortran=true -o "$dest"
python3 -B Tools/check_graphics.py "$dest"
mkdir "$dest/model"
python3 -B Tools/linux/engine.py "$out"
cp Model/runtime/{AUTHORS,COPYING,LICENSE,NOTICE-NTIA.txt,COPYING3,COPYING.RUNTIME,libbacktrace.txt} "$dest/model/"
cp Tools/linux/{GNU-supplement.txt,GNU-objects.csv} "$dest/model/"
cp /usr/share/common-licenses/LGPL-2.1 "$dest/model/"
cp /usr/share/doc/gcc-13-base/copyright "$dest/model/gcc-13-copyright.txt"
cp /usr/share/doc/libc6/copyright "$dest/model/libc6-copyright.txt"
grep -Eo 'lib(gfortran|gcc|gcc_eh)\.a\([^)]+\)' "$out/src/voacapw/engine.map" | LC_ALL=C sort -u >"$dest/model/archive-members.txt"
runtime="$NUGET_PACKAGES/microsoft.netcore.app.runtime.linux-x64/10.0.16"
cp "$runtime/LICENSE.TXT" "$dest/Notices/Dotnet.txt"
cp "$runtime/THIRD-PARTY-NOTICES.TXT" "$dest/Notices/Dotnet-third-party.txt"
cp Tools/linux/{START-HERE.txt,PRIVACY.md,LICENSING.md} "$dest/"
cd "$dest"
echo '423c39cd5f716e2513eed704dc80efad1d754bfd582553240344d3d6df9a12b3  model/voacapl' | sha256sum -c -
echo '2436baeab500c8ea43dc8b50e7bfc1218d491fbf645d8d0f365cbadc1913abcc  model/NOTICE-NTIA.txt' | sha256sum -c -
echo '8c753aceb24f705eabc7b05acd1afd4fefb5e96f8a7b5840bd6b6b8852b37e4f  model/GNU-supplement.txt' | sha256sum -c -
echo 'ca8fe9790ea1b97a085ecb939885e7cf6bbe02012a6f075dc049250f3659cd5a  model/GNU-objects.csv' | sha256sum -c -
readelf -d model/voacapl >"$out/needed.txt"
if grep -Ei 'gfortran|quadmath|libgcc|RPATH|RUNPATH' "$out/needed.txt"; then exit 1; fi
test -z "$(find . -type l -o -iname '*.bin' -o -iname '*.daw' -o -iname '*.pdb' -o -iname '*.exe' -o -iname '*.zip' -o -iname 'profile*')"
find . -type f -exec chmod 644 {} +
find . -type d -exec chmod 755 {} +
chmod 755 BandForecast model/voacapl createdump
./BandForecast --check
# Retain the collation and permissions used for the original 0.145.0 manifest.
find . -type f -print0 | LC_ALL=en_US.UTF-8 sort -z | xargs -0 sha256sum >"$out/manifest"
cp "$out/manifest" SHA256SUMS
chmod 600 SHA256SUMS
cmp SHA256SUMS "$OLDPWD/Tools/linux/payload.sha256"
cd "$out"
tar --sort=name --mtime=@0 --owner=0 --group=0 --numeric-owner -cf - "$name" | gzip -n -6 > "$name.tar.gz"
sha256sum "$name.tar.gz" | tee SHA256SUMS
echo '1d51f40a50e2e7296016738e782ef0c0f370d1073bd29d18af1b0bcd6235bc7a  BandForecast-0.145.0-linux-x64.tar.gz' | sha256sum -c -
