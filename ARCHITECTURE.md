# KSPCoop Architecture

KSPCoop is split into a KSP client plugin, a shared protocol library, a standalone
server, and a test executable.

## Projects

| Project | Target | Responsibility |
| --- | --- | --- |
| `KSPCoop.Shared` | `net472`, `net8.0` | Packet models, serialization, server implementation, career checksum, warp consensus, config parser. |
| `KSPCoop.Client` | `net472` | KSP plugin, UI, career/vessel/time synchronization, client updater. |
| `KSPCoop.Server` | `net472`, `net8.0` | Console host, config loading, persistence, server auto-updater. |
| `KSPCoop.Tests` | `net472` | Protocol, networking, career, warp, authority, and updater tests. |

`KSPCoop.Shared` has no reference to KSP or Unity. That is what allows the same
server code to run on Windows and Linux.

## Network Model

The transport is TCP with length-prefixed binary frames. `PacketSerializer`
defines the packet layout and `PacketType` defines the message set.

The server is authoritative for:

- career revision and reward de-duplication;
- vessel physics authority;
- warp votes and the current warp state;
- persisted world state;
- launch-site occupancy and remote-vessel removal protection.

Clients send snapshots, deltas, vessel state, and authority requests. Remote
vessel positions are interpolated between state packets, while unloaded vessels
stay on Keplerian rails.

## Chat, Presence, and Public API

Chat messages and server pings use the same framed transport. The server pings
each authenticated client every three seconds and broadcasts the updated player
list with latency. Chat is server-relayed: the sender's nickname comes from the
authenticated session, not from the client payload, and messages are capped at
240 characters.

`CoopKspApi` is the public surface for other KSP mods. It exposes chat and
player-list events, connection events, `SendChat`, `IsConnected`, and
`LocalPlayerId`. Events are raised on the Unity main thread and isolated from
subscriber exceptions.

## Celestial Bodies

Vessel state and proto packets carry the reference body name. The receiving
client resolves that name against `FlightGlobals.Bodies` and falls back to the
numeric body index for older or stock-only peers. Vessel proto orbit snapshots
are re-pointed to the resolved body before the vessel is created.

## Career State

The server stores `CareerStateSnapshot` and broadcasts it to new clients.
Accepted, completed, failed, and cancelled contracts are synchronized, but the
career checksum deliberately includes only active contracts. Finished contracts
are archived in `ContractsFinished` without recreating duplicates.

v1.3.0 synchronizes `ScienceSubject` values and diminishing returns. v1.3.1
adds per-vessel `ScienceData` synchronization for `ModuleScienceExperiment` and
`ModuleScienceLab`, including lab data totals and late-join replay.

Active contract nodes are polled once per second. When a parameter state changes,
the client sends a `ContractProgress` delta with the updated contract node. The
server stores the node in the contract record and rebroadcasts it, so reconnecting
clients receive the latest progress in the career snapshot. Receivers apply
parameter states by index and never reopen a completed or failed contract.

## Vessel Authority

Each vessel has one authority owner. The owner sends physics-bubble state and
part/proto updates. Other clients treat the vessel as remote and apply
interpolated state.

Authority is released when the owner leaves flight or switches to another
vessel. A short local quarantine prevents stale packets from recreating a vessel
after a decouple, EVA, dock, or undock.

## Warp

Warp changes are proposals, not local-only changes. The server collects votes
from authenticated players. On-rails warp is rejected while a vessel is actually
inside an atmosphere; the client checks altitude against `atmosphereDepth`, not
the `SUB_ORBITAL` situation. Physics warp remains available where the server
configuration allows it.

## Localization

`CoopL10n` contains the dictionaries and typed enum helpers. The client uses the
current KSP language and falls back to English. Roles, vessel types, scene names,
and discrete actions are converted through helpers rather than raw enum names.

## Configuration

`config/KSPCoop.cfg` is an INI-like file. Missing keys keep safe defaults. It
covers server bind/port/password, player limit, sync rates, career rewards, warp
rules, orbit colors, safety, and server updates.

The embedded host reads the config from the plugin directory. The standalone
server reads `KSPCoop.cfg` next to the executable, or a path passed with
`--config`.

## Persistence

The server writes `coop_server_state.dat`. The path can be changed in
`[server] statePath`. Persistent state includes the career snapshot, known
vessels, authority, and dedupe records.

## Updates

The client checks the latest GitHub release, selects `KSPCoop_Client.zip`, and
runs a PowerShell helper after KSP exits.

The server checks the latest release and selects either
`KSPCoop_Server_Windows.zip` or `KSPCoop_Server_Linux.zip`. It downloads and
stages the archive, then starts a platform-specific helper that waits for the
old process to exit, copies the new files, preserves the live config and state,
and restarts the server.

## Build and Release

Windows client and server are built with MSBuild against .NET Framework 4.7.2.
The Linux server is published with the .NET 8 SDK as a self-contained
`linux-x64` single-file executable.

`deploy.ps1` produces three release assets:

- `KSPCoop_Client.zip`
- `KSPCoop_Server_Windows.zip`
- `KSPCoop_Server_Linux.zip`

The Linux archive includes `start-server.sh`, which restores the executable bit
after extraction.

## Tests

`KSPCoop.Tests.exe` covers packet framing, chat/ping/body-name serialization,
server/client handshakes, career checksum parity, reward de-duplication, warp
consensus, authority release, persistence, DLC mismatch handling, and updater
asset selection.
