# BandForecast 0.141.0 · Windows preview

Developed by **Greg Weir, VA1GW**, for **Tartanleaf**. Published by **Tartanleaf.com Inc.**

**Free for Windows 11 x64 · Portable · Experimental predictions**

BandForecast helps you decide what to listen to on amateur radio. Choose a destination to see a band, frequency, radio setting and compass direction to try this hour. If signals sound weak, check the 24-hour planner for another time.

**Both programs are unsigned.** Windows SmartScreen warned when we opened BandForecast in testing. The optional LogX_AI copy of VOACAPL is also unsigned. If Windows blocks a file or you cannot verify its origin, stop and leave your protections on. You can explore BandForecast without installing VOACAPL.

## New in 0.141.0

Setup and town search now keep their buttons readable when Windows switches between light and dark modes. You can continue without restarting setup.

Choose **More tools → About**, or **About** at the bottom of Settings, to check the app version, developer, publisher and licence. Press Escape or choose **Close** to return.

## Choose your download

- **For listeners**, choose `BandForecast-0.141.0-win-x64.zip` (52.6 MB). Includes the .NET runtime. No administrator access, account, subscription or radio-control software required.
- **For developers**, choose `BandForecast-0.141.0-source.zip` (4.0 MB). See `BUILD.md` for the .NET 10.0.405 build and tests. This preview covers Windows x64 only.

Look for these exact filenames under **Assets**. GitHub also lists automatic **Source code** archives. Those are repository snapshots. The checksums below apply only to the two named ZIPs.

Neither ZIP contains VOACAPL or its data. The original application code is MIT-licensed. Branding and third-party materials have separate terms. Keep `LICENSE`, `LICENSING.md` and `Notices` with the app.

## Your first listen

Right-click the Windows ZIP, choose **Extract All** and open **BandForecast.exe** inside the new folder. Keep the files together.

**Just looking around?** Choose **Explore sample**. The example conditions are made up. You can stop here. Choose **Finish setup** when you’re ready to return.

**For an experimental prediction**

1. Find your town offline or enter your Maidenhead grid (a short location code). Check the country and local time, correct them if needed and tick the confirmation box. Your callsign is optional.
2. Choose **Connect VOACAPL** in setup or Settings. If you already have a trusted compatible copy, select **Choose program** and select `voacapl.exe`. BandForecast looks for its data nearby. Otherwise, follow the optional download guide below.
3. Only if you trust the program, choose **Trust and test locally**. This runs it with your Windows permissions. A successful compatibility check cannot establish who created it. If the check fails, you can still use Sample.
4. After the check passes, choose **Show my prediction** in setup or **Save on device** in Settings. If the dashboard still says Sample, choose **Use predictions**.
5. For voices, select **SSB voice** in Settings and save. On the dashboard, use the frequency and sideband under **Listen now**. USB means upper sideband and LSB means lower sideband.

### Optional separate model

**Before downloading VOACAPL** — We couldn’t verify the exact MinGW runtime version in the tested LogX_AI v1.2-beta12 copy, so we can’t tell whether [CVE-2018-1000101](https://nvd.nist.gov/vuln/detail/CVE-2018-1000101) applies. If you’re unsure, choose **Explore sample** instead.

VOACAPL is the program that calculates experimental predictions on your computer. The Windows guide was tested with **LogX_AI v1.2-beta12**. Choose **Get VOACAPL for Windows** and then **Download free ZIP from GitHub**. Your browser opens GitHub. Extract the ZIP to a permanent folder separate from BandForecast. You don’t need to open LogX_AI or run its installer.

Return to BandForecast and select **Choose extracted folder**. If it cannot find the program, select the `concours\voacap\win64` folder inside the extracted copy. Continue at step 3 above.

## What the screen means

| Label | How to use it |
| --- | --- |
| **Sample** | Practise with invented conditions. Don’t use them to plan a listening session. |
| **Predictions · Experimental** | VOACAPL estimates typical conditions for the month on your route. The first choice can still be weak. Local noise, terrain and your antenna can change what you hear. |
| **Heard recently** | Optional reports show what other receivers heard in the last 15 minutes. A matching report is encouraging. Silence in the reports leaves reception unknown. |
| **NOAA weather** | Check the observation time and any warnings. Saved readings may be old. These observations do not change the model calculation. |

The experimental planner covers **10, 12, 15, 17, 20, 40 and 80 metres**. Use **24 hours** to explore, and **Now** to return to this hour. You can save favourite destinations, compare antenna setups and set reminders. Keep BandForecast open for alerts and reminders.

**Listening only.** The app does not tune or transmit. The Canadian and US band guide is a reference. A suggested listening frequency gives no permission to transmit.

## Privacy, updates and removal

Online feeds start off in a new profile. **Upgrading keeps your previous choices**, so feeds you enabled can reconnect at startup. You can use local predictions offline once the separate model is connected. Read the [privacy guide](PRIVACY.md) before enabling reports, especially FT8, which shares your approximate area.

Close BandForecast before updating. Extract the new version into a new folder and keep the old folder for rollback. These portable versions share settings, so going back won’t undo settings changes. To remove the app, delete its portable folder. Your profile and separate model remain. See the privacy guide for a full reset.

## Report a problem

**Suspect a security problem or a privacy leak?** Follow the [private reporting guide](SECURITY.md). Keep the details out of public issues.

For ordinary problems, check for an existing report under **Issues** if available. Choose the form for a bug, usability feedback or a suggestion. Use a made-up location. For example, “In 0.141.0 on Windows 11, I chose Explore sample and opened 24 hours. I expected the chart but saw a blank panel.”

Leave out callsigns, real grids, personal file paths, profiles, logs and unedited screenshots. Keep security-sensitive details out of public reports.

## Verify a download

In PowerShell, run `Get-FileHash -Algorithm SHA256 .\BandForecast-0.141.0-win-x64.zip` in the download folder. Substitute the source filename if needed. Compare the full result with a trusted copy of the matching line below. Stop if they differ. A match checks file integrity. It does not authenticate the publisher.

```text
68EDE8C3A450F5F7BC4F11283E3B35636DA70C6E34CC5DD515E8D59F8F024FA8  BandForecast-0.141.0-source.zip
05D731B4A7BB71C1C35923E094AC925EB303F5AAC0D023D6A8C0212EA954CB14  BandForecast-0.141.0-win-x64.zip
```
