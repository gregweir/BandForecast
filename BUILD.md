# Build BandForecast 0.141.0 for Windows x64

Use Windows x64, PowerShell 7 and the .NET 10.0.405 SDK. Extract the source
into an empty folder, open PowerShell there and review the script before use.

```powershell
./Tools/build-external.ps1
```

The script restores locked packages from NuGet, builds the Release solution,
runs the core and desktop checks and creates a self-contained portable ZIP in
a new output folder. The .NET publish command only writes local files.
For offline builds, pass `-OfflineFeed` with a populated local NuGet feed
including the runtime packs. That option skips the online advisory check.
Use an unmodified extraction for a release comparison.

This source defaults to ExternalOnly. Keep `-p:ExternalOnly=true` for custom
build and publish commands. No VOACAPL files are needed to build or test.
See README.md for the separate optional connection and Sample mode.
Predictions remain experimental. Some developer diagnostic commands need
private reference fixtures and are outside the portable test suite.

## Verify the result

Compare the extracted files against Windows-files.csv using SHA-256.
ZIP timestamps and compression can change the archive digest.
For the dependency and notice checks, use Python 3.11 or newer with
the same NuGet package cache used during restore.

```powershell
$app = (Get-ChildItem -Directory output-* | Sort-Object CreationTime -Descending | Select-Object -First 1).FullName + '/portable'
if (!$env:NUGET_PACKAGES) { $env:NUGET_PACKAGES = "$HOME/.nuget/packages" }
python -B Tools/audit_distribution.py $app
python -B Tools/test_distribution.py $app
./Tools/check-signing-inputs.ps1 -Folder $app
```

The location data is included with its credits. Rebuilding that data is optional.
See Notices, LICENSE and LICENSING.md for terms. Logos, reference cases,
external model software and model data are excluded.
