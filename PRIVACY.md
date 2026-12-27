# BandForecast 0.141.0 · Privacy on Windows

Developed by **Greg Weir, VA1GW**, for **Tartanleaf**. Published by **Tartanleaf.com Inc.**

**You can use BandForecast offline.** No account or callsign is required. Town search works on your computer. BandForecast has no analytics or automatic crash reporting. All three internet feeds start off in a new profile.

For the most private setup, leave your callsign blank, keep the feeds off and skip external links. Choose **Explore sample** to practise. Experimental predictions work offline with a compatible model you install separately.

## Before you turn on a feed

Each provider can see your internet address (IP), when you connect and what you request. An IP address can suggest your location. BandForecast does not send your callsign, saved destinations or alert history to these feeds.

| Optional feature | What the provider receives | How to stop it |
| --- | --- | --- |
| FT8 reception reports from PSK Reporter | The first four characters of your grid, a request for FT8 reports in that area and a randomly generated BandForecast client ID. The connection uses TLS encryption. | **Heard recently → Turn off FT8** |
| Reverse Beacon Network (RBN) reports via HamQTH | A general request for recent spots across supported bands and the BandForecast version. The app matches your route locally. No station grid is sent. | **Heard recently → Turn off RBN** |
| Space weather from NOAA’s Space Weather Prediction Center | Requests for global solar and geomagnetic readings and bulletins. A request may include the date of a previously downloaded file. No station details are sent. | In **Settings**, clear **Show NOAA updates on the dashboard** and choose **Save on device**. |

**How much location does FT8 share?** For example, if your grid is `FN84tl`, the provider receives `FN84`. If you entered only four characters, that’s your whole entry. The app shows the area before you agree. Moving to another four-character area requires fresh consent. Choosing **Show my route** changes the local display. It doesn’t stop the subscription.

**Upgrading or sharing a PC?** Feed choices persist across restarts and upgrades that use the same Windows profile. If you want to start the new version offline, turn off all three feeds in the old version before closing it. Minimizing the window or switching to Sample can leave feeds active. Closing the app ends its active connections. Turning off a feed cannot withdraw earlier requests from a provider.

## What stays on this computer

The portable app keeps its profile outside the program folder. To find it, press **Windows + R**, enter `%LOCALAPPDATA%\BandForecast-Local` and press **Enter**. BandForecast does not encrypt these files. Someone using your Windows account could read them. Keep backups private, too.

- **Settings and history** in `profile-v1.json` can include your optional callsign, grid, country, qualification, time zone, equipment, routes, favourites, feed choices, reminders and up to 30 alert entries. Alert summaries can include the time, band, mode, destination, approximate route and whether reports matched. Pop-ups and screen readers can reveal these details to people nearby.
- **Recent reception reports** are processed in memory. BandForecast can save alert summaries without archiving the raw feed. If you choose **Follow local log**, the app reads new lines for that session. Choose **Stop following** to end it. Your original log stays where you put it.
- **Weather and timing** include cached NOAA readings, bulletins and timestamps in `swpc`, plus local scheduling information such as `rbn-delay.json`. Turning off NOAA leaves saved readings available for reference. Check their dates.
- **Model connection** in `local-voacapl.json` includes program and data paths and a file fingerprint. Paths can reveal your Windows username. A later session can use the saved connection to run the model again without another trust prompt.

## Separate software and websites

**Trust and test locally** starts an external program with your Windows permissions. BandForecast uses a test route first. For predictions it supplies route coordinates, month, solar assumptions, frequencies, power and antenna information through temporary local files. It normally removes the working folder after each run. A crash can leave temporary files behind.

Only connect software you trust. The optional LogX_AI copy of VOACAPL is unsigned. BandForecast’s checks do not control what a separate program can access or send. To forget the connection, choose **Settings → Disconnect → Save on device**. This leaves the separate installation on disk.

Opening the optional GitHub download, a map, a registration page or another external link contacts that site through your browser. The browser may send cookies or account information. Windows security checks, other software and external services have their own privacy settings and retention practices.

## Delete saved information

- **Clear alert history** from the dashboard while the model is connected. Press **F9**, then **Clear history → Delete all** when history is available. This also cancels pending reminders and one-time alerts. Your recurring alert preferences and quiet period stay in place.
- **Remove the app** by closing it and deleting its portable folder. This leaves your local profile, downloads and separate model installation intact.
- **Reset the profile** by closing all BandForecast windows and deleting only `%LOCALAPPDATA%\BandForecast-Local`. Check the folder name first. This removes saved settings, favourites, alerts, reminders, weather cache and connection details for versions sharing that profile. Save a private backup first if you want to keep anything. A backup can contain personal information.

## Asking for help

GitHub reporting is optional and separate from BandForecast. Public issues show your GitHub account, title, text and attachments. Use a fictional location and remove private details from error messages. Keep profile files, model paths, raw reports and identifying screenshots out of public posts.

For suspected exposure of personal data, follow the [private reporting guide](SECURITY.md). Even a private GitHub report identifies your account to the people handling it. Send only the minimum details needed.

[Back to the release notes](RELEASE-NOTES.md)
