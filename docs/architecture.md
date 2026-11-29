# Architecture

This page is the technical map of KSPCoop. It describes what runs where, what the
server is authoritative for, and which data is synchronized.

## Projects

| Project | Target | Responsibility |
| --- | --- | --- |
| `KSPCoop.Shared` | `net472`, `net8.0` | Protocol, models, server, config, career checksum, warp consensus |
| `KSPCoop.Client` | `net472` | KSP plugin, UI, authority, vessels, career, science and resource sync |
| `KSPCoop.Server` | `net472`, `net8.0` | Console host, config loading, persistence, server updater |
| `KSPCoop.Tests` | `net472` | Protocol, networking, career, warp, authority, science and updater tests |

`KSPCoop.Shared` has no reference to KSP or Unity. That is why the same server
code can run on Windows and on Linux.

## Transport

The transport is **TCP** with length-prefixed binary frames. `PacketSerializer`
owns the framing and packet layout; `PacketType` lists the message set. A frame
larger than `MaxPacketSize` (16 MiB) is rejected.

Handshake sequence:

1. Client sends name, password, protocol version, DLC list and game mode.
2. Server validates protocol, password, ban list and game mode.
3. Server returns player ID, server UTC, warp state and the negotiated mode.
4. Server sends the career snapshot (Career only), vessels, resources and science.
5. Client sends its scene and starts normal synchronization.

Career and Sandbox are separate session modes. A mismatch is rejected at
handshake. The server ignores career deltas in Sandbox.

## Server authority

The server is authoritative for:

- Career revision and reward de-duplication.
- Vessel physics authority ownership.
- Warp proposals, votes and the applied warp state.
- Persisted world state.
- Launch-site occupancy and remote-vessel deletion protection.
- Stored late-join data for resources, science modules and known protos.

Clients simulate their own authoritative vessel and send snapshots/states. Other
vessels are remote: their pose is interpolated, their parts are isolated and
kinematic, and their authority owner drives state.

## Vessel authority

Every vessel has at most one control owner. The owner sends physics-bubble state
and part/proto updates. Other clients treat the vessel as remote.

- The authority can be released when the owner leaves flight or switches vessel.
- A remote-owned vessel can be boarded as Co-Pilot, Engineer or Observer.
- A Pilot can hand off authority; a non-owner cannot take a live Pilot's ship.
- Staging is checked against the control owner.
- `VesselRemove` is rejected when another player owns the vessel.

Co-Pilot mode uses kinematic parts and interpolated telemetry. The local client
must not run native physics on a ship whose authority is remote.

## Vessels and parts

Two paths are used:

1. **ProtoVessel** — full ConfigNode structure: parts, attachment nodes, crew,
   modules, resources and inventory. Used for new vessels, scene transitions,
   docking merges and structural changes.
2. **Vessel state** — high-frequency position, orbit, attitude, throttle, stage,
   control states and coarse fuel ratios.

Part modules that live in the ConfigNode travel with the ProtoVessel. This covers
most stock and mod parts. Modules that need in-place application (science,
inventory, robotics, parachutes) have dedicated handling.

Resource amounts are sent separately for **every** `PartResource` on every part,
so mining, converters and mod resources do not depend on the four coarse fuel
ratios in `VesselStatePacket`.

## Docking and EVA

Docking produces a merge packet:

- `SurvivingVesselId`, `AbsorbedVesselId`, initiator and merged proto.
- Server keeps the surviving vessel, transfers authority to its owner and makes
  other participants Co-Pilots.
- The absorbed vessel is removed from the world and from late-join state.

Undocking creates a new vessel. The control owner is re-evaluated, and a former
Co-Pilot lock is released so the player can control the new craft.

EVA creates a normal vessel; the EVA client requests authority, sends the proto,
and re-sends it after KSP finishes initializing the kerbal. Remote EVA meshes are
made visible when loaded.

## Career

`CareerStateSnapshot` carries funds, science, reputation, tech tree, facilities,
contracts, kerbals, science subjects and milestones. `CareerDelta` carries
incremental changes.

- The checksum includes active contracts only, so archived contracts do not cause
  permanent DESYNC.
- Completed contracts are moved to `ContractsFinished` and are not recreated.
- Contract parameter progress is polled once per second and sent as a full
  contract node when it changes.
- Science subject values are synchronized separately from total Science.
- Career-only packets are ignored in Sandbox.

## Science

Two layers exist:

- `ScienceSubject` records (subject value, cap and diminishing returns) are sent
  as career deltas and included in snapshots.
- `ScienceData` inside `ModuleScienceExperiment` and `ModuleScienceLab` is sent
  per vessel/part/module, with lab `dataStored` and `storedScience`.

The control owner is the source of truth for a loaded vessel. Science updates
from a non-owner are rejected by the server.

## Time warp

Warp is a proposal, not a local-only change. The server gathers votes from
authenticated players.

- Warp-down is immediate.
- A standard warp up requires consensus when `warp.requireUnanimous = true`.
- Standard warp is blocked in atmosphere, near a rendezvous (< 200 m) and near an
  SOI transition.
- Physics warp is policy-controlled by `warp.allowPhysicsWarp`.
- The server stores and broadcasts the applied rate and UTC.

## Persistence

`coop_server_state.dat` contains the career snapshot, known vessels, authority and
dedupe records. The path is `server.statePath`; relative paths resolve from the
config directory.

Saves happen every `career.autoSaveSeconds` seconds, on `save`, and on `stop`.
The file is not a KSP save; do not edit it as one. Back it up with the server
stopped, or immediately after a manual `save`.

## Auto-update

The client checks GitHub for `KSPCoop_Client.zip`; the server checks for
`KSPCoop_Server_Windows.zip` or `KSPCoop_Server_Linux.zip`. The server stages the
archive under `update/`, starts a platform-specific helper, preserves the live
config and state, and restarts itself.

Auto-update changes the server binary only. Clients are updated separately.

## Mods

Generic coverage:

- Vessels and parts from any mod, provided every client has the same mods.
- `PartModule` state saved in the ConfigNode.
- Every `PartResource`, including mod resources.
- Science modules handled by the science layer.

Not covered without an adapter:

- Static buildings and custom launch sites (Kerbal Konstructs and similar).
- Terrain/scatter changes.
- Background/off-scene simulation.
- Mod-specific windows and managers.

See [MOD_COMPATIBILITY.md](../MOD_COMPATIBILITY.md) for the support levels.

## Further reading

- [Server](server.md) — deployment and operations.
- [Configuration](configuration.md) — every setting.
- [Development](development.md) — build and test.
