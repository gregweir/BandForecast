# Build BandForecast 0.146.0

For Ubuntu x64 see [Build on Linux](Tools/linux/BUILD.md).

## Windows x64

Use Windows x64, .NET SDK 10.0.405, Python 3.13.17 and WinLibs GCC 16.2.0 x64 UCRT POSIX SEH r3 with GNU Fortran. The tested compiler ZIP SHA-256 is 3c69305081e4a647144339a936244fcf7d3d9e558319e1ad7be2cd2886d4b6a1. Put the matching mingw64/bin first on PATH so gcc, gfortran and ar use the same installation. Keep the extracted path short.

In PowerShell at the extracted source root run `./Tools/build-windows.ps1`. The script restores locked packages from NuGet. For offline builds add `-OfflineFeed C:\path\to\local-feed` with the required NuGet packages. The compiler and SDK are external build tools. No account, personal profile, private test fixtures or propagation data are needed.

The script runs core and desktop checks, audits the unbranded app before adding the engine, builds VOACAPL and libquadmath, and copies the pinned winpthreads DLL from the compiler. It verifies the native outputs against the tested build. See Model/runtime/README.txt to replace libquadmath independently. Tools/native.py describes the link order and flags. The five source directories come from VOACAPL 0.7.7. The geographic inputs are included with credits. The optional geographical data generation scripts are separate from the build.

Look in the new output-* folder for the Windows ZIP and Windows-files.csv. Compare that inventory to the one at the source root. ZIP compression may vary by Python version. A different toolchain or changed source can change hashes. Review changes before updating pins.

The optional Tools/NtiaChecks test takes three local arguments in order, the published BandForecast.dll, a previously obtained NTIA ZIP and the Windows ZIP. It uses simulated network responses. The regular build needs none of the tables and does not contact NTIA. Predictions remain experimental.
