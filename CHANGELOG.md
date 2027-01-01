# Changelog

## 0.3.1

- Added graceful restart for an individual app with a main window. WMMT waits for a normal exit, checks for another instance and reports the new PID.
- Added **Stop waiting** and disposable tests for cancellation, refused shutdown and stale process IDs.

## 0.3.0

- Grouped PIDs by executable with expandable rows, combined usage and a flat-list option.
- Added parent and child searches in the desktop app and MCP, with checks for reused parent PIDs.

## 0.2.0

- Added Ethernet and Wi-Fi rates, link speeds, optional per-app TCP and UDP accounting, and local SNMP trap monitoring.
- Extended history, exports and MCP with network data.
- Added force close and a persistent exact-path blocklist with pause, resume and removal.

## 0.1.0

- Introduced the split-view process, memory, GPU, local AI and history panels.
- Added the optional background recorder, 30-day SQLite history, CSV and JSON exports, and read-only MCP tools.
- Added targeted working-set trimming and process priority controls.
