# Server Configuration Reference

KSPCoop reads an INI-like file named `KSPCoop.cfg` next to the server executable,
or a path passed with `--config`.

## Format rules

```ini
# comment
; also a comment

[server]
bindIp = 0.0.0.0
port = 25565
password = ""
```

- Section and key names are case-insensitive.
- Values may be unquoted; surrounding double quotes are stripped.
- Missing keys and missing sections keep safe defaults.
- A malformed value is ignored and the default is kept; the server does not fail
  to start because of one bad line.
- Unknown keys and sections are ignored.
- Booleans accept `true` or `false` (case-insensitive).
- Decimal values use invariant culture (`.` as the decimal separator).
- Restart the server (or the embedded host) after changing values; most settings
  are read at startup.

## `[server]`

| Key | Type | Default | Meaning |
| --- | --- | --- | --- |
| `bindIp` | string | `0.0.0.0` | Local address to listen on. `0.0.0.0` = all IPv4 interfaces; `127.0.0.1` = local only |
| `port` | integer | `25565` | TCP port. Valid range 1–65535. Every client must use the same port |
| `password` | string | empty | Shared server password. Empty means no password. This is not encryption; use a trusted network/VPN |
| `maxPlayers` | integer | `8` | Maximum authenticated players. The server rejects connections above this limit |
| `statePath` | string | `coop_server_state.dat` | World state file. Relative paths are resolved from the config directory |

## `[network]`

| Key | Type | Default | Meaning |
| --- | --- | --- | --- |
| `tickHz` | integer ≥ 1 | `20` | Server tick rate. Higher = smoother updates and more CPU; lower = cheaper but choppier |
| `logTraffic` | boolean | `false` | Verbose per-packet traffic logging. Useful for debugging, expensive and noisy in normal play |

## `[sync]`

| Key | Type | Default | Meaning |
| --- | --- | --- | --- |
| `activeSendHz` | integer ≥ 1 | `20` | State updates per second for the locally controlled active vessel. Lower it on a weak network/CPU |
| `secondarySendHz` | integer ≥ 1 | `1` | State updates per second for secondary/remote vessels |
| `protoFlushSeconds` | decimal | `0.25` | Debounce interval for batching ProtoVessel updates. Lower = more traffic, faster part-state propagation |
| `checksumSeconds` | decimal | `15` | Interval between career/desync checksum checks |

`activeSendHz` and `secondarySendHz` are the first settings to reduce for
rubber-banding. Very low values make docking and close formation flight harder.

## `[career]`

| Key | Type | Default | Meaning |
| --- | --- | --- | --- |
| `autoSaveSeconds` | decimal | `30` | Automatic state save interval in seconds. `0` means no periodic save (manual `save` still works) |
| `dedupeRewardSeconds` | decimal | `1.5` | Window for de-duplicating the same reward claimed by several players nearly simultaneously |

`dedupeRewardSeconds` is a time window, not a count. Too small allows duplicate
contract/milestone rewards; too large can suppress legitimate separate rewards
of the same amount.

## `[warp]`

| Key | Type | Default | Meaning |
| --- | --- | --- | --- |
| `blockInAtmosphere` | boolean | `true` | Reject on-rails warp while the active vessel is inside an atmosphere |
| `allowPhysicsWarp` | boolean | `true` | Allow physics warp (KSP `Modes.LOW`) where the client permits it |
| `requireUnanimous` | boolean | `true` | Every connected player must approve a standard warp proposal |

Warp-down to 1x is always immediate and never requires a vote. Standard warp is
also rejected near a rendezvous/docking (under 200 m) and near an SOI transition.

## `[orbit_colors]`

| Key | Type | Default | Meaning |
| --- | --- | --- | --- |
| `enabled` | boolean | `true` | Enable per-player orbit colors for remote vessels |
| `colorOwnVessels` | boolean | `false` | Also color the local player's orbit |
| `includeDebris` | boolean | `false` | Assign colors to debris |
| `includeEva` | boolean | `false` | Assign colors to EVA kerbals |
| `palette` | comma-separated hex | `FF3B30,FF9500,FFCC00,34C759,00C7BE,007AFF,5856D6,AF52DE,FF2D55,A2845C` | Colors used in player-ID order. Hex RGB, no `#` |

## `[safety]`

| Key | Type | Default | Meaning |
| --- | --- | --- | --- |
| `blockStageWhenNotOwner` | boolean | `true` | Reject staging from a player who is not the current control owner |
| `blockPilotHijack` | boolean | `true` | Block taking Pilot from an active owner unless the owner hands off |
| `rejectNegativeFunds` | boolean | `true` | Reject a funds delta that would make the server balance negative |

These are server-side authority checks. Disabling them weakens anti-griefing and
is not recommended on a public server.

## `[update]`

| Key | Type | Default | Meaning |
| --- | --- | --- | --- |
| `auto` | boolean | `true` | Enable automatic server self-update checks |
| `checkHours` | decimal ≥ 0.1 | `6` | Hours between update checks |
| `repo` | string | `baraba-k/KSPCoop` | GitHub repository in `owner/name` form used for releases |

See [server.md](server.md#auto-update) for staging and restart behavior.

## `[logging]`

| Key | Type | Default | Meaning |
| --- | --- | --- | --- |
| `level` | string | `info` | **Reserved.** The current server parser does not apply this key; verbosity is controlled by the build and by `network.logTraffic` |

The sample file keeps this section for forward compatibility. Do not expect
`logging.level = debug` to change output in the current build.

## Complete sample

```ini
[server]
bindIp = 0.0.0.0
port = 25565
password =
maxPlayers = 8
statePath = coop_server_state.dat

[network]
tickHz = 20
logTraffic = false

[sync]
activeSendHz = 20
secondarySendHz = 1
protoFlushSeconds = 0.25
checksumSeconds = 15

[career]
autoSaveSeconds = 30
dedupeRewardSeconds = 1.5

[warp]
blockInAtmosphere = true
allowPhysicsWarp = true
requireUnanimous = true

[orbit_colors]
enabled = true
colorOwnVessels = false
includeDebris = false
includeEva = false
palette = FF3B30,FF9500,FFCC00,34C759,00C7BE,007AFF,5856D6,AF52DE,FF2D55,A2845C

[safety]
blockStageWhenNotOwner = true
blockPilotHijack = true
rejectNegativeFunds = true

[update]
auto = true
checkHours = 6
repo = baraba-k/KSPCoop

[logging]
level = info
```

## Recommended profiles

### Small LAN game (2–4 players)

```ini
[sync]
activeSendHz = 20
secondarySendHz = 1

[update]
auto = true
```

### Weak CPU or poor uplink

```ini
[sync]
activeSendHz = 10
secondarySendHz = 1
protoFlushSeconds = 0.5
checksumSeconds = 30
```

### Public server

```ini
[server]
password = change-me
maxPlayers = 8

[safety]
blockStageWhenNotOwner = true
blockPilotHijack = true
rejectNegativeFunds = true

[update]
auto = true
checkHours = 12
```

Use a VPN or firewall allowlist for persistent access control; `ban` is
session-only.
