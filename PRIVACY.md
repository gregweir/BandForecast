# BandForecast 0.146.0 · Privacy on Windows and Linux

**To stay offline**, choose **Explore sample**, leave the three online feeds off and skip external links. Sample uses made-up conditions. You can look up a town locally without sending the search anywhere. BandForecast requires no account or callsign and has no analytics or automatic crash reporting.

For experimental predictions, the included VOACAPL engine needs a one-time download. After setup you can use your own route offline. You do not need to enable reception reports or space weather.

## Before you download prediction data

**Get prediction data** opens an explanation. **Read NTIA terms** shows the notice stored with the app. Neither action downloads the tables. Cancel to stay offline. You can return through **Settings**.

Choosing **Agree and download** requests `https://its.ntia.gov/media/38663/itshfbc_080121.zip` directly from the US National Telecommunications and Information Administration (NTIA). NTIA sees your IP address, the time and the requested file. BandForecast sends no callsign, grid, destination or station settings with this request.

BandForecast verifies the roughly 4.5 MB archive in memory and saves 13 converted or extracted tables. It never runs the installer in the archive. Table updates are manual. VOACAPL uses temporary files on your computer for the route, time, antenna and frequency inputs. A crash can leave temporary files behind.

## Optional online features

All three feeds start **off** in a fresh profile. Each provider can see your IP address, connection time and request. Your IP address can suggest your location. BandForecast matches your destination locally. The feeds do not receive your saved destinations, callsign or alert history from BandForecast.

| Feature | What else the provider receives | How to stop it |
| --- | --- | --- |
| FT8 reports from PSK Reporter | The first four characters of your grid, a request for FT8 reports there and a random BandForecast client ID. The connection uses TLS encryption. | **Heard recently → Turn off FT8** |
| Reverse Beacon Network reports via HamQTH | A general request for recent reports across supported bands and the BandForecast version. No station grid is sent. | **Heard recently → Turn off RBN** |
| NOAA space weather | Requests for global solar and geomagnetic observations and bulletins. A request may include the date of a previously downloaded file. No station details are sent. | In **Settings**, clear **Show NOAA updates on the dashboard** and choose **Save on device**. |

For example, PSK Reporter receives `FN84` if you enter `FN84TL`. If you enter only `FN84`, that is your whole entry. You see the area before agreeing. Changing to another four-character area requires fresh consent.

**Switching to Sample, minimizing the window or choosing Show my route can leave feeds running.** Closing the app ends active connections. Your choices are saved and enabled feeds can reconnect when you reopen the same profile. Turn them off before closing if you want to start offline next time. Turning a feed off cannot recall earlier requests.

**External links** open in your browser. **View NTIA’s download page** contacts NTIA even if you skip the in-app download. Visiting NTIA’s website, a map, a registration page, RadioBook or GitHub can send cookies or account information to that site. **Check for a new version** opens GitHub releases manually. Your operating system, browser and online services have their own security checks and data retention practices.

## Find your local files

This preview stores its profile outside the application folder, separately from 0.141.0. The files are unencrypted. Anyone with access to your account may be able to read them. Keep backups private.

| System | Open the preview profile |
| --- | --- |
| Windows | Press **Windows + R**, enter `%LOCALAPPDATA%\BandForecast-Preview` and press **Enter**. |
| Linux | Open `~/.local/share/BandForecast-Preview/`. Press **Ctrl+H** in Ubuntu Files to show hidden folders. If you set `XDG_DATA_HOME`, look for `BandForecast-Preview` inside that directory instead. |

- **Settings and alerts.** `profile-v1.json` can contain your optional callsign, grid, country, qualification, time zone, equipment, routes, favourites, feed choices, reminders and up to 30 history entries. Summaries can include the time, band, mode, destination, approximate route and whether reports matched. People nearby might see or hear notifications.
- **Reception reports.** The app processes recent reports in memory and can store alert summaries. It does not archive the raw feed. **Follow local log** reads new lines for that session. Choose **Stop following** to end it. The original log stays where you put it.
- **Weather and timing.** `swpc` contains cached readings, bulletins and timestamps. Check their dates, especially offline. Turning NOAA off leaves saved readings available. Files such as `rbn-delay.json` help space out requests.
- **Prediction data.** The tables are stored in `ntia-080121`. Repairing a damaged cache can leave a sibling folder whose name begins with `ntia-080121.invalid-`.

## Remove only what you choose

| To remove | What to do |
| --- | --- |
| Alert history | In Predictions, press **F9** and choose **Clear history → Delete all** when available. This also cancels pending reminders and one-time alerts. Recurring alert preferences and the quiet period remain. |
| Downloaded tables | Close the app. Remove only `ntia-080121` and any damaged copies identified above from the profile. Experimental predictions will need another download. Sample still works. |
| The application | Close BandForecast and remove its extracted folder. Your profile and tables remain for a reinstall. |
| All preview settings and saved data | Close every copy of BandForecast. Back up anything you want to keep. Check the path above and delete only the **BandForecast-Preview** folder. This affects every version sharing that profile and leaves separate backups and original logs in place. |

## Get help without exposing your location

Public GitHub issues show your account, text and attachments. Use fictional locations. Remove callsigns, grids, paths and identifying details from screenshots and error messages. Keep profiles, raw reports and logs private.

For a suspected security or privacy problem, [report it privately on GitHub](https://github.com/gregweir/BandForecast/security/advisories/new). The people handling the report can see your GitHub account. Share only what they need to understand the problem.

Developed by Greg Weir, VA1GW, for Tartanleaf. Published by Tartanleaf.com Inc.
