<h1 align="center">NetScope</h1>

<p align="center"><strong>Track Windows data usage by app and network, get usage alerts, and set bandwidth limits.</strong></p>

<p align="center">
  <a href="LICENSE"><img alt="MIT license" src="https://img.shields.io/badge/License-MIT-0c9186"></a>
  <img alt="Windows 10 and 11 x64" src="https://img.shields.io/badge/Windows-10%20%2F%2011%20x64-1672bd">
  <img alt=".NET Framework 4.8" src="https://img.shields.io/badge/.NET%20Framework-4.8-6851bb">
  <img alt="C# and WPF" src="https://img.shields.io/badge/C%23-WPF-09857b">
  <a href="https://github.com/YousefOsama20/NetScope/releases/latest"><img alt="Latest release" src="https://img.shields.io/github/v/release/YousefOsama20/NetScope?color=0c9186"></a>
</p>

<p align="center"><img src="docs/netscope.png" width="100%" alt="NetScope — a turquoise network pulse forming the letter N"></p>

<p align="center">
  <a href="https://github.com/YousefOsama20/NetScope/releases/latest/download/NetScope-Setup.exe"><strong>Download installer</strong></a> ·
  <a href="https://github.com/YousefOsama20/NetScope/releases/latest/download/NetScope.exe">Run without installing</a> ·
  <a href="https://github.com/YousefOsama20/NetScope/releases">Releases and checksums</a> ·
  <a href="docs/README.ar.md">الدليل بالعربية</a>
</p>

## Choose a download

| File | Use it for |
| --- | --- |
| **NetScope.exe** | View Windows usage history and receive alerts. No setup required. |
| **NetScope-Setup.exe** | Install the dashboard, Start shortcut and NetScopeMeter service for blocking and speed limits. Requires administrator approval. |

The NetScope executables are unsigned. Compare the SHA-256 hash of your download with `SHA256SUMS.txt` from the same release. To upgrade, exit the dashboard from its tray menu before running the new installer. Uninstall from Windows Apps & features. Saved preferences and rule data remain on the PC.

## Find out where your data went

1. Pick one network or all networks. Choose **Last N days** and enter a whole number including today, or select an exact date range.
2. Click a column header to sort. Click an app name to see its path, network breakdown and alert progress. **Ctrl+F** searches, **Esc** clears the search and **F5** refreshes.
3. Open **Daily total** in the sidebar and set a GB threshold for the whole device. This optional alert counts uploads and downloads across all networks, including unattributed traffic, regardless of the displayed period or network. It fires once per local day at the first reading at or above the threshold. Changing the threshold starts a new check. Hover over the meter to see remaining data. This alert does not block access.
4. Open **Alerts** to set independent daily, weekly and monthly thresholds across networks. Choose the first day of the week. **Over limit** filters the list.
5. Use **New limit** for per-app rules on one or all networks. Set separate download and upload rates, block access or apply an action when a quota is reached.

![Daily, weekly and monthly settings with example values](docs/alerts.png)

## Compare app limits

Choose **Calendar limits** for usage across all networks since the start of each period. Choose **View range** to compare the total in each row against all enabled app alert thresholds. For example, with **Last N days** set to 7, an app that used 3 GB on the selected network shows 300% of a 1 GB daily limit, 60% of a 5 GB weekly limit and 30% of a 10 GB monthly limit.

NetScope remembers the comparison mode. Alerts, blocking and the device daily total keep their original schedules. Rows change color only above 100%. Monthly (red) takes priority over weekly (purple), then daily (yellow).

![NetScope dashboard with sample apps and quota badges](docs/dashboard.png)

## What the numbers mean

NetScope reads Windows network history. Windows can delay updates, retain limited history or omit attribution. **Unattributed** covers usage without an identified app. A quota uses downloads plus uploads in decimal GB (1,000,000,000 bytes). The dashboard also shows the total in GiB.

Leave the dashboard open or in the tray to receive alerts. With alerts or quotas enabled, it checks usage every 15 minutes. Reopen the dashboard after restarting Windows. The installed service starts automatically. It checks actionable quotas every one to five minutes. Usage can exceed a threshold before Windows records it.

### Blocking an app

Install **NetScope-Setup.exe** to update the service along with the dashboard. Choose the actual executable, pick a network or **All networks**, then enable **Block internet access for this app**. In **Limits**, **Internet blocked** confirms the service applied the filters at the last refresh. **Waiting for network** means the selected profile is offline. Press **F5** after changing networks. If a block is unconfirmed, check the service status, app path and installed version.

Windows Filtering Platform enforces outbound blocks on the selected local executable and, when specified, the active network adapter. Filters cover public IPv4, global unicast IPv6 and the well-known NAT64 prefix. Local services, private addresses and separate proxy processes can remain reachable. A network change takes effect after profile detection. Disabling or removing a block releases its temporary filters. Test with a fresh request, as cached pages and buffered video can still appear. Speed limits continue to use WinDivert for attributable TCP/UDP traffic. A block alone requires no packet capture.

## Privacy and updates

Usage history stays on the device. Preferences and alert identifiers use the current Windows user registry. Service rules use local SQLite. The dashboard checks GitHub for a stable release at startup and every 24 hours while running, skipping recently successful checks. GitHub receives your IP address and NetScope version. The request contains no usage records, app names or network names. Right-click the tray icon to disable automatic checks or check manually. Opening the release page and installing an update are your choice.

## Build and release

From a clean checkout on Windows x64 with .NET Framework 4.8, run the following in PowerShell.

```powershell
.\build.ps1 -TestOnly
.\build.ps1
```

Outputs are in `dist`. Use `-SetupOnly` if the standalone executable is running. The build uses the local Framework compiler, Windows metadata and hash-checked dependencies in `vendor`.

GitHub Actions tests pushes to main and pull requests. For a release, change `Updates.Current` in `src/Updates.cs`, update `docs/release.md`, commit and push a matching tag such as `v1.8.0`. The tagged workflow builds both executables, verifies the version, generates checksums and publishes a GitHub release. Fork maintainers should also change the update URLs to their own repository before distribution.

## Licenses

NetScope is [MIT licensed](LICENSE). WinDivert is distributed separately under [LGPLv3](vendor/LICENSE). See [third-party notices](NOTICE.txt) and the [corresponding WinDivert source archive](vendor/WinDivert-source-2.2.2.zip). The screenshots use synthetic examples.
