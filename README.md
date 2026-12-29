# BandForecast

[![Pre-release 0.146.0](.github/badges/preview.svg)](RELEASE-NOTES.md)
[![Windows 11 x64](.github/badges/platform.svg)](START-HERE.txt)
[![Linux x64](.github/badges/linux.svg)](Tools/linux/START-HERE.txt)
[![MIT licence](.github/badges/licence.svg)](LICENSE)
[![Experimental predictions](.github/badges/predictions.svg)](#get-an-experimental-prediction)

**What can I listen to now?** Pick a destination. BandForecast suggests a band, a frequency and a listening mode, shows the direction from your station and explains when to try again. It’s free, with no account or radio connection required.

<p align="center">
  <a href=".github/screenshots/dashboard.png"><img src=".github/screenshots/dashboard.png" width="39%" alt="Light dashboard for FN96ma toward London suggesting 7.180 MHz LSB for voice on 40 metres, with weak signals expected."></a>
  <a href=".github/screenshots/planner.png"><img src=".github/screenshots/planner.png" width="56%" alt="Dark 24-hour planner from FN96ma toward London showing 40 metres in the afternoon and 80 metres overnight, in Halifax time."></a>
</p>

*BandForecast 0.146.0 on Windows, listening from FN96ma toward London, UK. These experimental predictions show typical December conditions, not live reception reports. Select either image to enlarge it.*

## Open the app

Find **0.146.0** on the [releases page](https://github.com/gregweir/BandForecast/releases). Under **Assets**, choose the file for your computer. The source files are for developers.

**[Watch the installation and first forecast walkthrough (3:24)](https://youtu.be/LfHUQ0yMhX0)** — follow the Windows 11 and Linux setup for BandForecast 0.146.0, including checksum verification and optional prediction data.

| Computer | File | First launch |
| --- | --- | --- |
| [Windows 11 x64](START-HERE.txt) | `BandForecast-0.146.0-win-x64.zip` | Choose **Extract All**. Open **BandForecast.exe** in the new folder. |
| [Linux x64](Tools/linux/START-HERE.txt) | `BandForecast-0.146.0-linux-x64.tar.gz` | Extract the whole archive. Open a terminal in the folder containing BandForecast and run `./BandForecast`. |

Use your regular account. Keep the extracted files together. The Windows app is unsigned and may trigger a warning. If Windows blocks it or you’re unsure of its origin, stop and leave protections on. Linux testing covered Ubuntu 24.04 x64, including an X11 desktop.

**Try it offline** with **Explore sample**. No location is needed. Choose **24 hours** to see how the planner works. A star marks the first band to try each hour. Even the best option can be quiet.

## Get an experimental prediction

1. Choose **Find my town or city** or enter your Maidenhead grid, a short code for your area. Check the country and time zone, then select **My country and local time are correct**.
2. Choose **Get prediction data**. The VOACAPL engine is included. It needs 13 tables to estimate how signals travel between you and your destination. You can skip this step and return through **Settings**.
3. Choose **Read NTIA terms**. If you accept, select **Agree and download**. The one-time download is about 4.5 MB. NTIA sees your IP address. Your station details stay on your computer.
4. Choose **Show my prediction**. If you used Settings, choose **Save on device**, then **Use predictions** if Sample is still showing. Once the tables are saved, predictions work offline.

**Listen now** gives the dial setting. For example, **14.250 MHz USB** means tune to 14.250 MHz and select upper sideband for voice. If you hear nothing, check **Try again** or select a later hour.

Predictions describe typical conditions for the month. Optional FT8 and Reverse Beacon Network reports show what other receivers heard recently. A missing report doesn’t mean a band is closed. NOAA space weather gives separate context. Check the observation times. BandForecast never tunes or transmits, and a listening suggestion does not give you permission to transmit.

## Got five minutes to try BandForecast?

New to amateur radio? I’d especially like to hear from you. Choose **Explore sample** to try BandForecast free and offline without entering your location. Can you find a frequency and mode to try now, then use **24 hours** to pick another time? The sample uses made-up conditions. Predictions are experimental.

[Send me a short note through Tartanleaf](https://www.tartanleaf.com/contact/) with your operating system and what helped or got in the way. The form asks for your name and email. Please leave out callsigns, locations, screenshots and logs.

I’m preparing an application for free Windows code signing through SignPath. I’ll ask your permission before sharing any feedback with them.

73, Greg Weir, VA1GW

## Moving from 0.141.0

Extract into a new folder. This preview has separate settings, so enter your preferences again. It leaves the old installation and any separate VOACAPL or LogX_AI files alone. To go back, close BandForecast and reopen the old copy.

[Release notes and checksums](RELEASE-NOTES.md) · [Privacy and removal](PRIVACY.md) · [Report a bug](CONTRIBUTING.md) · [Report a security concern privately](SECURITY.md)

## Project

Developed by **Greg Weir, VA1GW**, for [Tartanleaf](https://www.tartanleaf.com/bandforecast/). Published by **Tartanleaf.com Inc.** Learn more in [RadioBook](https://www.tartanleaf.com/radiobook/) and [*How Radio Works*](https://www.tartanleaf.com/radiobook/radiobook-how-radio-works/).

[Build for Windows](BUILD.md) · [Build for Linux](Tools/linux/BUILD.md) · [MIT licence](LICENSE) · [Branding and third-party terms](LICENSING.md) · [Linux runtime notices](Tools/linux/LICENSING.md)
