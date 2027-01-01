# Contributing to WMMT

If a reading looks wrong, tell us which panel you used, the sampling interval, and what you compared it with. Include the Windows build, WMMT version and relevant hardware. Crop or replace private data before posting. See [Security](SECURITY.md) for sensitive reports.

## Local development

Use the .NET 10 SDK on Windows x64. Clone your fork and make a branch for the change. Publish to a separate folder if you're using WMMT as your daily monitor.

```powershell
dotnet publish WMMT.csproj -c Release --no-self-contained -o Release
foreach ($check in '--check', '--check-rules', '--check-restart') {
    $process = Start-Process .\Release\WMMT.exe -ArgumentList $check -PassThru -WindowStyle Hidden
    if (-not $process.WaitForExit(60000) -or $process.ExitCode -ne 0) {
        throw "Failed $check"
    }
}
python smoke.py
```

The MCP smoke test uses the Python 3 standard library and expects the build in `Release`. Use `python smoke.py --live` to check historical data after recording some samples. Run the desktop checks from a Windows user session. The restart and rule tests create disposable child processes.

## Review checklist

- Explain what the user can now do or what reading you corrected. Include the checks you ran.
- Verify both single and split views for UI changes. Keep expensive sampling off the UI thread.
- For new counters, document units, aggregation, unavailable values, and how they appear in exports and MCP.
- For process actions, check identity, ownership and session again before acting. Keep MCP read-only.
- Use sample data in public screenshots. Exclude logs, local MCP settings, history databases and generated builds.

The [user guide](docs/user-guide.md) covers permissions, storage and the individual panels. Please follow the [code of conduct](CODE_OF_CONDUCT.md).
