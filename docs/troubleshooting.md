# Troubleshooting

Start with the first matching symptom. Collect logs before changing settings.

## Connection

### `Incompatible mod version`

The client and server use different protocol versions.

1. Update **both** sides to the same release.
2. Check the version shown in the KSPCoop window and the server startup line.
3. Do not mix old client archives with a new server.

### Cannot connect / connection timed out

- Is the server running and listening on the expected port?
- Is the IP correct? On the same PC use `127.0.0.1`; on LAN use the host's LAN IP.
- Is **TCP** (not UDP) port `25565` open in Windows Firewall/`ufw`?
- For Internet play, is the router forwarding TCP `25565` to the host?
- Try a private VPN (Radmin VPN, ZeroTier, Tailscale) to remove port-forwarding
  from the equation.
- Does the server log show the connection attempt? If not, traffic is not
  reaching it.

### `Invalid server password`

The server has `server.password` set; enter the exact value, including case.

### `Game mode mismatch`

The host is in Career and the client is in Sandbox (or vice versa). Both must use
the same mode. Restart the client from a matching save/mode.

### Kicked or banned

`kick` disconnects; `ban` blocks the nickname until the server restarts. Bans are
not persisted. Use the numeric player ID for `kick` if the name contains spaces.

## Missing or invisible ships

### Friend's vessel is not visible, but the target marker exists

Check:

1. Both clients have **exactly** the same KSP version, DLCs and part mods.
2. The server log and `KSP.log` do not contain `missing part` for that vessel.
3. The vessel is within the 50 km render range.
4. Both clients are on the same celestial body.
5. Restart both clients after adding/removing a mod; KSP caches part loaders.

A marker without a model usually means the vessel exists as a proto but was not
loaded/rendered locally, or a part is missing.

### Orbit is different / blinking

- Confirm both clients use the same KSP version and planet pack.
- On a Co-Pilot client, the ship's orbit is driven by the owner; a very poor
  connection can produce visible jumps.
- Check `sync.activeSendHz` and packet loss.
- If only one player sees a wrong body, report `BodyName`, `BodyIndex` and
  `KSP.log` lines around `[KSPCoop]`.

### Camera behaves like atmosphere entry in orbit

This was a Co-Pilot reference-body bug: altitude and `orbit.referenceBody` could
remain from the proto. Update to v1.5.1 or newer. If it still occurs, include the
vessel's body, altitude, situation and the `CoPilot` diagnostics.

## Docking and control

### Cannot dock

- Both clients need the same target vessel loaded.
- Keep the approach under the 50 km render range and reduce warp near docking.
- Standard warp is rejected within 200 m of another vessel.
- Docking ports must be armed on both clients; check the target marker distance
  against the visible model.

### Controls not responding after undocking

Update to v1.3.2 or newer. A Co-Pilot lock is cleared on undock and the new vessel
requests authority. If it still happens, note which vessel is active and whether
the Co-Pilot tab shows a role.

### Repair not visible to the other player

Repair/part failure events trigger a proto update for the **controlled** vessel.
A Co-Pilot repairing another player's hull is not authoritative; the owner should
repair or re-send the vessel. Update to v1.3.2+ for the event hooks.

## Career, Sandbox and science

### Career DESYNC alert

- The checksum deliberately ignores completed contracts.
- Compare the server console and both clients' `Career Revision`.
- A large mod that changes funds/science outside KSP events can drift.
- Reconnect; the server sends a fresh snapshot.

### Sandbox behaves like Career

Check the handshake mode. Career funds/contracts/facilities are disabled in
Sandbox by design. If a client creates a Career save when joining a Sandbox host,
the mode was not negotiated; update both sides to v1.5.0+.

### Science or resource numbers differ

- Only the vessel's control owner sends authoritative resource/science updates.
- Unloaded vessels update their proto, not live parts.
- Some background mod simulation runs only on the machine that owns the vessel.
- Update to v1.4.0+ for per-part resources and v1.3.1+ for science modules.

## Warp

- Warp-up may require all players to vote.
- Standard warp is blocked in atmosphere, near another vessel (< 200 m) and near
  an SOI transition.
- A rejected proposal sets a cooldown; try again after it expires.
- Physics warp is limited by KSP itself in atmosphere.

## Server

### Server exits immediately

- Check the console for the config path and parse errors.
- Is the port already in use?
- Does the account have write access for the state file?
- Try a different port/state path.

### State not saved

- `career.autoSaveSeconds` must be greater than zero.
- Run `save`; check the server directory for `coop_server_state.dat`.
- A service started with `StandardInput=null` has no console commands.

### Auto-update loops or fails

- The server directory must be writable.
- Check `update/update.log`.
- Disable `update.auto` and update manually if the helper cannot replace files.
- Back up the config and state before retrying.

## What to attach to a bug report

- KSP version, DLCs and mod list with versions.
- KSPCoop version on client(s) and server.
- Game mode: Career or Sandbox.
- Host type: embedded or dedicated, Windows or Linux.
- `KSP.log` from each affected client.
- Server console output and the relevant `CoopDiagnostics` lines.
- Exact reproduction steps and whether it happens every time.
