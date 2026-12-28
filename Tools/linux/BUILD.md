# Rebuild BandForecast 0.146.0 on Ubuntu x64

This recipe reproduces the reviewed experimental Linux preview, including the Linux installation guide and GNU notices. Use the complete source ZIP extracted into a new directory. No developer checkout, station profile, scientific tables, RadioBook fixtures or separate prediction software are required.

## Prerequisites

Use Ubuntu 24.04 amd64 and a regular user account. Install the .NET SDK specified by global.json (10.0.405, Linux x64). The SDK archive is available from [Microsoft](https://builds.dotnet.microsoft.com/dotnet/Sdk/10.0.405/dotnet-sdk-10.0.405-linux-x64.tar.gz). Its SHA-512 is
`04194d97c08e371b9a91fa0617ad23dc6b228d3f7c776201c01af1433d569f95f3f30c88c6617c3bbc70f54eb8b4c4333a8b02bdb3ec80fb684dce54e2a37da5`.
Extract to an empty directory. Set DOTNET_ROOT to that directory and prepend it to PATH.

Use Ubuntu's gcc-13, binutils, libc6-dev, Python 3, locales (en_US.UTF-8 enabled), tar, gzip, coreutils, findutils, grep, diffutils, unzip and ca-certificates. The reference system used GCC 13.3.0-6ubuntu2~24.04.2, binutils 2.42-4ubuntu2.12, glibc 2.39-0ubuntu8.14, tar 1.35+dfsg-3ubuntu0.5 and gzip 1.12-1ubuntu3.2. Keep the package copyright files installed. Standard Ubuntu desktop libraries are required for running the GUI.

The default compiler is gfortran-13. To use the exact compiler without installing it system-wide, run the following in an empty directory with Ubuntu noble-updates enabled.

```bash
apt-get download gfortran-13-x86-64-linux-gnu=13.3.0-6ubuntu2~24.04.2 libgfortran-13-dev=13.3.0-6ubuntu2~24.04.2
sha256sum -c <<'SUMS'
4392b033760d81d36b3fe632ddaf024cebd261d0c9567e8aa9d3d573ae06db17  gfortran-13-x86-64-linux-gnu_13.3.0-6ubuntu2~24.04.2_amd64.deb
938547082a2f7f018ae31f0f7449efac2d32c5de7023119629b65fd783bf77a3  libgfortran-13-dev_13.3.0-6ubuntu2~24.04.2_amd64.deb
SUMS
```

Only after both checks pass, extract the compiler and its static libraries.

```bash
for deb in gfortran-13-x86-64-linux-gnu_*.deb libgfortran-13-dev_*.deb; do
    dpkg-deb -x "$deb" toolchain
done
export FC="$PWD/toolchain/usr/bin/x86_64-linux-gnu-gfortran-13"
```

## Build and verify

From the extracted source root in the same shell run

```bash
bash Tools/build-linux.sh
```

The script uses locked NuGet.org dependencies, runs the core and desktop checks and compiles VOACAPL with the GNU Fortran and GCC runtimes linked statically. It does not contact NTIA. The LinuxStaticFortran property selects the verified Linux executable. Windows uses its own engine verification. Keep the GNU notices in the model folder.

The new output-linux-* directory contains an unpacked application, a tar.gz archive, SHA256SUMS and intermediate build files. Keep only the tar.gz and its outer checksum for distribution review. The script checks the complete inventory against payload.sha256, then verifies the compressed archive. Keep the source file bytes intact. Missing locales, different dependency versions, updated licence files and other toolchains may change hashes. Inspect differences before changing any pins. Do not disable model verification. Predictions remain experimental.

See [Linux first steps](START-HERE.txt) and [Linux licensing](LICENSING.md). GNU-objects.csv lists the selected runtime members and their source hashes. GNU-supplement.txt preserves the additional upstream notices. Keep both files with the engine.
