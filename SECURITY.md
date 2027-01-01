# Security

## Reporting a concern

Please keep reproduction details, credentials, logs, and private machine information out of public issues and pull requests.

Use **Security → Report a vulnerability** on GitHub if that option is available. Otherwise, open an issue titled **Private security contact requested** with no technical details and ask the maintainer to arrange a private channel.

In a private report, include the WMMT version, Windows build, affected feature, required privileges, and the smallest steps that demonstrate the problem. Use a disposable test application for process controls.

## Local data and permissions

- History, snapshots, blocklist rules and local trap records may identify applications and file paths. Review exports and screenshots before sharing.
- The optional network helper requests Windows elevation to collect per-process byte counts. The SNMP trap receiver accepts unauthenticated notifications on IPv4 loopback only. Local notifications can be spoofed.
- The MCP server uses standard input and output. Its tools are read-only, but a client may forward its results to another system. Connect only clients you trust.
- The AI panel reads local service metadata and a recent portion of LM Studio's server log. Never include native instance files, model service keys or raw AI logs in reports.

See the [user guide](docs/user-guide.md) for how to disable the recorder and remove its data.
