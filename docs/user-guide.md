# WMMT user guide

Follow the [build instructions](../README.md#build-and-run) on Windows x64. Keep the published files together. The dashboard runs as a standard user. Per-app network counters require separate Windows approval.

## Dashboard

Each side can show Processes, Memory, GPU, Network, AI, History or Blocklist. Drag the divider, swap the sides, or choose Single view. The sample button cycles through 5, 10, 1 and 3 seconds. Minimizing the window changes the interval to 10 seconds. Freeze holds one process table while recording continues. Save snapshot creates a JSON file in `%LOCALAPPDATA%\WMMT\Snapshots` with current processes and up to 100 recent system samples. Snapshots are retained until you delete them.

- **Processes** shows individual PIDs. Click headings to sort and scroll horizontally for threads, handles, I/O, priority, start time and GPU memory. Δ tracks growth since that process was first observed by this window. CPU % is normalized across logical processors. Cores counts logical processor equivalents. Process I/O includes non-disk I/O. Some protected process counters are unavailable.
- **Memory** shows available and standby RAM, peak and current commit, kernel pools, pagefile use and disk activity. Pages in includes mapped files. The foreground time measures a WM_NULL response capped at 150 ms. It does not measure individual keystrokes. The monitor records no keystrokes, screenshots, command lines or window titles.
- **GPU** uses NVIDIA device 0 and matching Windows engines where available. Engine charts report the busiest matching hardware engine. Some drivers account for compute under 3D. A dash denotes missing data. Dedicated, local, shared and committed process counters are raw Windows figures that may overlap or exceed the card total. An exclamation mark flags an individual local or dedicated value above card capacity. Use the NVIDIA reading for physical VRAM.
- **AI** queries local services only when this panel is open or a client invokes wmmt_ai. No model is started. STRATA uses the native instance configuration and its transient credential for the matching loopback engine's /metrics endpoint. LM Studio uses /api/v1/models on port 1234. Throughput comes from the most recent decode timing in the tail of a recently updated server log, across all models. The time shown is the log update time. It may differ from the last decode time. The log text is not stored or exported. Forge Neo uses /sdapi/v1/options and /sdapi/v1/progress with image retrieval disabled on port 7860. Enable --api in Forge to expose this information. The model is the selected checkpoint. Steps per second are measured between polls of one job. Set WMMT_LM_PORT or WMMT_FORGE_PORT before starting WMMT to override ports.
- **History** groups PIDs by executable name. Double-click a process to open its history, or search for a recorded name including one that has exited. A gap means no sample. Records show the peak of each metric in approximately one minute, except free VRAM which records the low. Peaks need not coincide. The first and final intervals can be shorter. Charts merge intervals for long ranges. Short-lived processes between samples may be missed. Historical records do not include AI prompts, model names or token rates.

## Find an executable or process family

**Processes** groups matching PIDs by executable name, regardless of folder. Click a gold row to expand it, or use Enter, Space or the left and right arrows. Turn off **Group EXEs** for a flat list. Group values sum the visible members with available counters. RAM may include shared pages more than once. GPU % shows the busiest PID. Select an individual PID for actions. The Parent column shows the parent's name and PID, and Children counts direct children.

Press **Ctrl+F** to focus the search box and **Esc** to clear it. A plain search automatically expands matching groups and includes direct parents and children across executable names. Numeric searches use exact PIDs. Names match case-insensitively with or without .exe.

| Search | Results |
| --- | --- |
| `firefox.exe` | Matching names, their parents and direct children |
| `1234` | PID 1234 and its immediate family |
| `parent:1234` | Children of PID 1234 |
| `child:worker` | Parents of matching worker processes |
| `exe:firefox` or `pid:1234` | Direct matches only |

Windows reports the original parent PID. A missing parent or a PID known to have been reused appears as unavailable. Protected processes can lack creation times. The same search syntax works in the wmmt_processes MCP filter.

## Networking and wireless VR

Network shows the active Ethernet adapter and primary Wi-Fi radio, including when disconnected. The Wi-Fi adapter named Wi-Fi is preferred. Other active interfaces appear below. The RX and TX speeds are negotiated rates in each direction. Traffic and link usage use the change in interface octets between samples. Error and discard counts are cumulative. A new or reconnected adapter needs two readings. Hardware totals exclude virtual adapters. In History select System to compare wired and wireless one-minute peaks. For Air Link, try Network and GPU together at a one-second interval.

Choose **Enable app rates** for a Windows elevation prompt. This optional session-only helper aggregates Windows TCP and UDP send and receive events by PID, including IPv6, virtual links and loopback. It shares byte totals locally. No packet contents or destination addresses are logged. Enablement does not persist at sign-in. Stop app rates ends the helper. Rates need two successful samples. Short-lived processes, dropped events, retransmission accounting, loopback, and protocol overhead can cause differences from physical interface totals. A dash means missing data. Without approval, adapter monitoring remains available. The recorder can continue reading the helper when the dashboard closes.

The background recorder listens exclusively on **127.0.0.1 UDP 162** for local SNMPv1 and v2c trap notifications. The Network panel's **Send test** uses the same local receiver. It accepts local test communities without authentication. Keep it local. No LAN firewall rule, external listener, SNMP agent, or change to the Windows SNMP Trap service is needed. The last 32 records in `%LOCALAPPDATA%\WMMT\traps.json` include timestamps, versions, event names and OIDs. Community strings and other values are discarded. This small event list is separate from the 30-day performance database. Stopping the recorder stops this listener.

## Recording and exporting

**Recorder on** means WMMT starts a per-user, Below Normal priority worker at sign-in. It waits while the dashboard records, then takes over within a few seconds of closing it. Background samples run every ten seconds. Signing out or sleeping pauses collection. Clicking the recorder button lets you disable it and remove the WMMT Recorder value under HKCU\Software\Microsoft\Windows\CurrentVersion\Run. The open dashboard still records. Disable recording before moving the release directory, then re-enable at the new location.

History is a local SQLite database at `%LOCALAPPDATA%\WMMT\metrics.db`. Old rows are pruned on startup and hourly at the 30-day cutoff. Disk use depends on process count. SQLite reuses freed space. If the worker encounters an error it writes recorder-error.txt in that directory and retries. To clear all records, disable recording, close the dashboard and remove the database and its -wal and -shm companions together.

In History choose a range and select **Export** for the system or selected app. **Export all** includes every recorded app plus the system within the same range. Choose CSV or JSON in the Save dialog. Both export original stored intervals using UTC timestamps. Empty fields mean unavailable. System resident is physical RAM in use. System commit and app private bytes share one column. CSV escapes spreadsheet formula prefixes. Partial intervals may take up to one minute to appear. Files can contain personal app names. Large exports may take considerable disk space.

PowerShell examples for new files only. Omit the last argument for system history, specify the exact process name without .exe for one app, or use '*' for everything.

```powershell
.\Release\WMMT.exe --export .\system.csv 24 | Out-Null
.\Release\WMMT.exe --export .\discord.json 720 DiscordPTB | Out-Null
.\Release\WMMT.exe --export .\all.csv 168 '*' | Out-Null
```

## Restart

In **Processes**, expand the executable group and select the PID with the app's main window. Choose **Restart** and confirm the path. Respond to any save prompt in the app. WMMT requests a normal window close and waits up to 30 seconds. If the app stays open, minimizes to the tray, or exits with an error, WMMT skips the relaunch. **Stop waiting** cancels the pending relaunch. It cannot undo a close request already delivered to the app.

After a clean exit, WMMT opens the same executable from its installation folder without command-line arguments. The app decides whether to reopen documents, windows or profiles. WMMT checks for a new instance before launching and reports the new PID. Only one restart can run at a time across both panes. Background processes without a main window, blocked apps, WMMT itself and protected processes are excluded. Restart never falls back to Force close.

## Force close and blocklist

**Force close** in Processes targets only the selected PID after checking the executable path, start time, owner, session and critical status. Unsaved work can be lost. **Block app** adds a persistent exact-path rule for all current and future instances in your session. Use it only for apps you recognize. The recorder checks roughly every two seconds, so programs may run briefly before closing. It cannot prevent a launch or stop an elevated app from an ordinary session. An update that moves the executable to another directory needs a new rule.

**Blocklist** lets you search the list, review counts and last stops, pause, resume or remove entries. Pausing the recorder also pauses enforcement. The readable list is in `%LOCALAPPDATA%\WMMT\blocklist.json` once a rule exists. No rules ship enabled. MCP has no process-management access.

## Controls

Select a process to change its CPU priority between Normal and Below Normal. The change lasts until that process exits or priority is changed again. Quiet filters for eligible processes with at least 64 MiB resident, all visible windows minimized, and low sampled CPU, I/O and reported GPU activity for a minute. Trim RAM requests EmptyWorkingSet on one selected process after confirmation. It can slow the next access and leaves committed allocations intact. The app checks process identity, ownership and session, and excludes core Windows processes. No automatic trimming, cache purging or pagefile changes are performed.

## MCP

The local stdio server uses `WMMT.exe --mcp`. Choose the [Codex example](examples/WMMT.codex.toml) or the [JSON client example](examples/WMMT.mcp.json), replace the example path with the absolute path to your published executable, and merge the entry into your client's configuration. Connect only trusted clients. MCP communicates over standard input and output. A connected client can read system telemetry and app names. History and app enumeration use a read-only SQLite connection. Live queries work with the dashboard closed.

| Tool | Use |
| --- | --- |
| wmmt_status | System, foreground response, pagefile and GPU telemetry |
| wmmt_processes | Filter by name, rank by cpu, ram, private, handles, vram, gpu, io, other, up or down |
| wmmt_network | Network rates, adapter speeds, local traps, and top apps when enabled |
| wmmt_history | System or exact app, 1–43200 minutes, about 120 buckets |
| wmmt_apps | Search stored process names |
| wmmt_ai | Report available local models and inference measurements |

## Build and checks

Use the .NET 10 SDK. The checked-in icon is generated by `node make-icon.mjs`. Disable the recorder and exit WMMT before replacing an active build.

```powershell
dotnet publish -c Release --no-self-contained -o .\Release
.\Release\WMMT.exe --check | Out-Null
.\Release\WMMT.exe --check-rules | Out-Null
.\Release\WMMT.exe --check-restart | Out-Null
python .\smoke.py --live
```

The check writes check.json with local telemetry and tests synthetic TCP and UDP event records, trap parsing, and history exports. The rules and restart checks use disposable child processes. The Python smoke test with `--live` requires existing recorded history. Omit that flag for a fresh machine. The preview flag `--preview` uses a temporary database and writes dashboard.png, panels.png, controls.png and processes.png. These diagnostic artifacts may show process names and other personal information.
