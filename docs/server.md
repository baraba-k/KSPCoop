# Dedicated Server

The dedicated server keeps the world online without a running KSP client. It uses
the same protocol and configuration format as the embedded in-game host.

## Requirements

| Platform | Requirement |
| --- | --- |
| Windows | .NET Framework 4.7.2 or newer; `KSPCoop_Server_Windows.zip` |
| Linux | x64; `KSPCoop_Server_Linux.zip` is self-contained, no .NET install needed |
| Network | TCP port reachable by every player (default `25565`) |

The server does **not** need KSP installed. It needs the KSPCoop server archive,
write access to its own directory (or the configured state path) and an open TCP
port.

## Files

```text
KSPCoop.Server.exe          Windows server
KSPCoop.Server              Linux server
KSPCoop.Shared.dll          shared protocol and server code
KSPCoop.cfg                 configuration (created next to the executable)
coop_server_state.dat       saved world state
start-server.sh             Linux launcher
```

The exact file list depends on the archive. Do not copy a single executable out
of the archive; the server needs `KSPCoop.Shared.dll` and its config.

## Windows

1. Extract `KSPCoop_Server_Windows.zip` into its own folder.
2. Edit `KSPCoop.cfg` if needed.
3. Run `KSPCoop.Server.exe`.
4. Leave the console window open. It is the admin console.

The server writes state next to the executable by default. Run it from its own
folder, not from `System32` or a temporary directory.

## Linux

```bash
chmod +x KSPCoop.Server start-server.sh
./start-server.sh
```

`start-server.sh` restores the executable bit and starts the server in the
foreground. The Linux archive is a self-contained single-file build.

For a persistent service use a `systemd` unit:

```ini
[Unit]
Description=KSPCoop server
After=network-online.target
Wants=network-online.target

[Service]
Type=simple
User=kspcoop
WorkingDirectory=/opt/kspcoop
ExecStart=/opt/kspcoop/KSPCoop.Server --config /opt/kspcoop/KSPCoop.cfg
Restart=on-failure
RestartSec=5
StandardInput=null

[Install]
WantedBy=multi-user.target
```

```bash
sudo systemctl daemon-reload
sudo systemctl enable --now kspcoop
sudo journalctl -u kspcoop -f
```

`StandardInput=null` means the interactive admin commands are unavailable in
this mode. Stop the service with `sudo systemctl stop kspcoop`; make a backup
before stopping if the world matters.

## Starting with a custom config or overrides

```text
KSPCoop.Server.exe --config C:\kspcoop\my-server.cfg
KSPCoop.Server.exe --config /opt/kspcoop/KSPCoop.cfg
```

The server also accepts positional overrides after the config argument:

```text
KSPCoop.Server.exe 25566 0.0.0.0 mypassword
```

Positional order is **port**, **bind IP**, **password**. Prefer the config file
for permanent settings; command-line values are easy to expose in process lists.

## Ports and firewall

KSPCoop uses **TCP only**.

| Setting | Default | Notes |
| --- | --- | --- |
| Game port | `25565` | Change with `server.port`; every client must use the same port |
| Bind address | `0.0.0.0` | Listens on all IPv4 interfaces |

Windows Firewall example (run as administrator):

```powershell
New-NetFirewallRule -DisplayName "KSPCoop TCP 25565" -Direction Inbound -Protocol TCP -LocalPort 25565 -Action Allow
```

Linux with `ufw`:

```bash
sudo ufw allow 25565/tcp
```

For Internet play, forward the same TCP port on the router, or use a private
network such as Radmin VPN, ZeroTier or Tailscale. Do not forward UDP.

## Embedded host vs dedicated server

| | Embedded host | Dedicated server |
| --- | --- | --- |
| Runs inside KSP | Yes | No |
| KSP must stay open | Yes | No |
| Best for | Quick co-op game | Always-on community server |
| Admin console | KSPCoop window | Server terminal |
| World state | Host's KSP save | `coop_server_state.dat` |

Both use the same `KSPCoop.cfg` keys. The embedded host reads the config from the
plugin directory; the dedicated server reads the file next to its executable or
the path passed with `--config`.

## Save state, autosave and backups

The server persists its world to `server.statePath` (default
`coop_server_state.dat`). The state includes the career snapshot, known vessels,
authority and dedupe records.

- The server saves every `career.autoSaveSeconds` seconds (default `30`).
- `save` in the admin console writes immediately.
- `stop` saves and shuts down.
- A crash can lose the last autosave interval.

Backup procedure:

1. Run `save` in the console.
2. Stop the server (`stop` or the service manager).
3. Copy `coop_server_state.dat` and `KSPCoop.cfg` to a backup folder.
4. Start the server again.

Do not copy the state file while the server is running unless you accept a
possibly inconsistent snapshot. Keep at least one backup from before a major
KSPCoop update.

## Admin console

The dedicated server console accepts:

| Command | Action |
| --- | --- |
| `help` | Show commands |
| `players` | List authenticated players, scene and ping |
| `kick <id\|name> [reason]` | Disconnect one player |
| `ban <name>` | Disconnect and block a nickname until restart |
| `unban <name>` | Remove a session ban |
| `say <text>` | Broadcast a system chat message |
| `save` | Save immediately |
| `stop` | Save and shut down |

Bans are **in memory for the current server session**. They are not written to
disk. Nicknames with spaces are difficult to address with `kick`/`ban`; use the
numeric player ID for `kick`.

If the server is started with redirected input, as a service, or under a process
manager without a terminal, the console loop is not available.

## Logs

The server writes diagnostics to stdout/stderr. Capture them in your service
manager or redirect them to a file:

```bash
./start-server.sh >> server.log 2>&1
```

`network.logTraffic = true` enables verbose traffic logging. Use it only while
diagnosing a problem; it grows quickly.

`logging.level` exists in the sample config but is **not applied by the current
server parser**. Do not rely on it to change log verbosity.

## Auto-update

The `[update]` section controls self-update:

```ini
[update]
auto = true
checkHours = 6
repo = baraba-k/KSPCoop
```

When a newer release exists, the server downloads the matching Windows or Linux
archive, stages it in `update/`, starts a helper script and exits. The helper
waits for the process, copies the new files, preserves the live config and state,
and starts the server again.

Notes:

- The server must be allowed to write its own directory.
- A custom `--config` path and state path are preserved.
- Updates are downloaded from GitHub over HTTPS; review the release before
  enabling auto-update on a production server.
- Auto-update does not update KSP clients. Clients must update separately.

## Security checklist

- Use a non-empty `server.password` for any Internet-facing server.
- Restrict the TCP port to the players who need it, or use a private VPN.
- Do not run the server as `root`/Administrator.
- Keep the config and state files readable only by the server account.
- Bans are session-only; use firewall/VPN access control for persistent bans.
- Keep `safety.blockStageWhenNotOwner` and `safety.blockPilotHijack` enabled
  unless you deliberately want looser rules.
- Test the server on a non-production port and state path before exposing it.

## Related pages

- [Configuration](configuration.md) — every key and default.
- [Architecture](architecture.md) — protocol, authority and persistence.
- [Troubleshooting](troubleshooting.md) — connection and desync symptoms.
