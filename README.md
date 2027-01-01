# WMMT · Windows Memory Management Tools

[![Windows build](https://github.com/n00bgames/wmmt/actions/workflows/windows.yml/badge.svg)](https://github.com/n00bgames/wmmt/actions/workflows/windows.yml)
**Windows x64** · **.NET 10** · **WPF** · [MIT license](LICENSE)

I leave my PC running for days. Somewhere between a few local LLM sessions, a game, and a browser full of tabs, even typing can start to feel sluggish. By the time I open Task Manager, the app I suspect is often long gone.

I got tired of bouncing between task managers. Some couldn't show me what I needed. Others wanted a subscription for the features I cared about. So I built the task manager I wanted for a PC that runs AI workloads alongside everything else.

The first thing I wanted was simple. Let me put **tokens per second next to free VRAM**, then look back at what happened before the slowdown. And please let me keep both views open.

[Build and run](#build-and-run) · [User guide](docs/user-guide.md) · [MCP setup](docs/user-guide.md#mcp) · [Changelog](CHANGELOG.md)

![WMMT showing grouped Windows processes beside GPU utilization, VRAM, video engines, power and clock charts](docs/screenshots/overview.png)

*These screenshots use sample data in the WMMT interface. The readings illustrate the views and are not benchmarks.*

## What's inside

| | |
| --- | --- |
| **🪟 Split view** | Put any two panels side by side. Drag the divider, swap them, or give one the whole window. |
| **🔎 Process families** | Expand an EXE into its PIDs. Search by name, parent or child. Track private memory, handles, threads, CPU, I/O and GPU use. |
| **🕒 30-day history** | Look up an app after it exits. An optional background recorder keeps collecting while the dashboard is closed. Export time ranges to CSV or JSON. |
| **🧠 Memory** | Compare available RAM, standby cache, commit, pagefile use, paging activity and disk latency before deciding what to change. |
| **🎛️ GPU** | Watch dedicated and shared memory, 3D, compute, copy, video encode and decode. NVIDIA sensors add power, temperature, clocks and fan speed where supported. |
| **📡 Network** | See Ethernet and Wi-Fi separately, including negotiated link speeds and traffic in both directions. Enable per-app TCP and UDP rates on demand. |
| **🛠️ App controls** | Request a graceful restart, adjust priority, trim a quiet app's working set, or manage persistent blocklist rules. Force close is a separate action. |
| **🔌 Read-only MCP** | Give a trusted assistant six tools to inspect live metrics, process families, history, network activity and local AI services. Process controls stay in the desktop app. |

## How fast is the model running?

Open **AI** beside **GPU**. STRATA reports live generation speed. LM Studio shows loaded instances and the last server decode rate. Forge Neo shows its selected checkpoint, generation progress and sampled iterations per second. WMMT checks the local services without loading a model.

![Local STRATA, LM Studio and Forge Neo readings next to detailed GPU charts](docs/screenshots/inference.png)

## What changed while I was away?

I use **Network** alongside **History** to check what the machine was doing during a VR session. For a single app, double-click its PID to open its history. WMMT saves roughly one-minute peaks and the minimum free VRAM for each interval.

![WMMT comparing Ethernet and Wi-Fi throughput and the busiest applications with system history](docs/screenshots/network-history.png)

Press **Ctrl+F** and search for `firefox` to see its immediate family. Try `parent:firefox` to find its children or `child:1234` to find the parent of PID 1234. **Esc** clears the search.

## Build and run

On Windows x64, install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). These PowerShell commands build WMMT and open the dashboard.

```powershell
git clone https://github.com/n00bgames/wmmt.git
Set-Location wmmt
dotnet publish WMMT.csproj -c Release --no-self-contained -o Release
.\Release\WMMT.exe
```

Keep the files in `Release` together. To run a published build on another PC, install the **.NET 10 Desktop Runtime for Windows x64** there. You can also download the Windows artifact from a successful [GitHub Actions run](https://github.com/n00bgames/wmmt/actions/workflows/windows.yml).

## Your machine, your call

- **Local history.** WMMT stores measurements under `%LOCALAPPDATA%\WMMT`. Enabling the background recorder adds a per-user sign-in entry and a local SNMP trap receiver on `127.0.0.1:162`.
- **Optional permissions.** The dashboard runs as a standard user. Windows prompts for elevation if you turn on per-app network rates.
- **Explicit actions.** Restart waits up to 30 seconds for a normal exit. A blocklist rule can close a matching app shortly after it starts. Force close and blocklist enforcement can discard unsaved work.
- **Sharing data.** Snapshots and exports can identify apps you use. Check them before sharing. A connected MCP client can also read local telemetry.

[Contributing](CONTRIBUTING.md) · [Reporting security concerns](SECURITY.md) · [MIT license](LICENSE)
