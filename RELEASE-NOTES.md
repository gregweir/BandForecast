# BandForecast 0.146.0 · Free preview

1. **Download** the file for your computer from **Assets** under 0.146.0 on the [releases page](https://github.com/gregweir/BandForecast/releases).
2. **Extract** the entire archive into a new folder. Keep the files together.
3. **Open** BandForecast as a regular user and choose **Explore sample** to practise offline.

| Platform | Download | Open |
| --- | --- | --- |
| Windows 11 x64 | `BandForecast-0.146.0-win-x64.zip` | **BandForecast.exe** |
| Linux x64, tested on Ubuntu 24.04 | `BandForecast-0.146.0-linux-x64.tar.gz` | Run `./BandForecast` in the extracted folder. |

Windows may warn about the unsigned program. If blocked or unsure of its origin, stop and leave your protections on.

## What changed since 0.141.0

- Linux x64 joins the Windows preview. Both include VOACAPL. You no longer need a separate program to make predictions.
- **Get prediction data** explains the optional 4.5 MB request to NTIA. Read the terms offline before choosing **Agree and download**. NTIA sees your IP address. Once the 13 tables are saved, predictions work offline.
- On Ubuntu, Orca reads times more naturally and skips the extra word "label" after listening suggestions and setup instructions. Tested on Ubuntu 24.04 with X11 and with XWayland in a GNOME Wayland session.
- Narrator and NVDA read the privacy explanation when the dialog opens. Use Tab and Shift+Tab to read the terms sentence by sentence. Escape returns to the download options.
- **About** links to RadioBook and lets you check for a new version manually.

Predictions are experimental monthly estimates. Recent reception reports and space weather are optional observations. The app provides listening guidance only.

**Upgrading from 0.141.0?** Enter your settings again in this separate preview profile. Keep your old folder and engine. Close the preview and reopen your old copy to roll back.

## Check a download

Compare the full result with the line for your filename in **SHA256SUMS** from the same release. Run the appropriate command in the download folder. If the values differ, stop.

**Windows PowerShell**

```powershell
Get-FileHash .\BandForecast-0.146.0-win-x64.zip -Algorithm SHA256
```

**Linux terminal**

```bash
sha256sum BandForecast-0.146.0-linux-x64.tar.gz
```

A match checks the file against the published list. It does not verify the publisher’s identity.

[Windows first steps](START-HERE.txt) · [Linux first steps](https://github.com/gregweir/BandForecast/blob/v0.146.0/Tools/linux/START-HERE.txt) · [Privacy and removal](PRIVACY.md) · [BandForecast at Tartanleaf](https://www.tartanleaf.com/bandforecast/)
