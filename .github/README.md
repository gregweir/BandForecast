# BandForecast

[![Pre-release: 0.141.0](badges/preview.svg)](https://github.com/gregweir/BandForecast/releases/tag/v0.141.0)
[![Windows 11 x64](badges/platform.svg)](https://github.com/gregweir/BandForecast/releases/tag/v0.141.0)
[![Licence: MIT](badges/licence.svg)](../LICENSE)
[![Predictions: experimental](badges/predictions.svg)](#get-an-experimental-prediction)

BandForecast is a free Windows app for amateur radio listeners. Pick a destination to see which frequency to try, which direction to aim your antenna and when to try again.

**[Download BandForecast 0.141.0 for Windows 11 x64](https://github.com/gregweir/BandForecast/releases/download/v0.141.0/BandForecast-0.141.0-win-x64.zip)** · [Setup and checksums](../RELEASE-NOTES.md)

<p align="center">
  <a href="screenshots/dashboard.png"><img src="screenshots/dashboard.png" width="39%" alt="Compact dashboard in light mode. The sample suggests listening for voices on 14.250 MHz using upper sideband."></a>
  <a href="screenshots/planner.png"><img src="screenshots/planner.png" width="56%" alt="Dark 24-hour planner. Stars move from 20 metres in the afternoon to 40 metres in the evening."></a>
</p>

*Maple Cove is fictional. Both screenshots use made-up conditions. Select either image to enlarge it.*

## Try it first

1. Right-click the downloaded ZIP, choose **Extract All** and open **BandForecast.exe** in the new folder. BandForecast is unsigned. If Windows blocks it or you are unsure of its origin, stop and leave your protections on.
2. Choose **Explore sample** to practise without entering a location. The dashboard explains the suggested band and radio setting.
3. Choose **24 hours** to compare bands. A star marks the first band to try each hour.

## Get an experimental prediction

VOACAPL runs on your computer and estimates how well signals might travel to you in a typical month. It’s a separate download. Find your town offline, confirm your country and time zone, then choose **Connect VOACAPL**.

The optional VOACAPL download comes from LogX_AI v1.2-beta12 and is unsigned. We couldn’t verify its exact MinGW runtime version, so we can’t tell whether [CVE-2018-1000101](https://nvd.nist.gov/vuln/detail/CVE-2018-1000101) applies. If you’re unsure, choose **Explore sample** instead.

[Connect VOACAPL step by step](../WINDOWS-GUIDE.md#optional-separate-model). Recent reception reports and space weather are separate observations. Both are off by default. Updates keep your previous choices.

## About

Developed by **Greg Weir, VA1GW**, for [Tartanleaf](https://www.tartanleaf.com/). Published by **Tartanleaf.com Inc.**

For more on why bands change with daylight, see Greg’s [*How Radio Works*](https://www.tartanleaf.com/radiobook/radiobook-how-radio-works/), part of the [RadioBook series](https://www.tartanleaf.com/radiobook/).

## Help and feedback

- [Report a bug or suggest an improvement](../CONTRIBUTING.md)
- [What stays on your computer and what online services receive](../PRIVACY.md)
- [Report a security concern privately](../SECURITY.md)

## Build and licence

See the [build guide](../BUILD.md) for the Windows x64 source build. The original BandForecast code is available under the [MIT licence](../LICENSE). [Branding and third-party terms](../LICENSING.md) are separate.
