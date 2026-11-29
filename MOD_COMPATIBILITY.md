# KSPCoop Mod Compatibility

KSPCoop keeps a crew in sync by exchanging **vessel ConfigNodes** (the `ProtoVessel`),
**kinematic state**, **per-part resource amounts**, and **science data**. Anything a mod
stores inside those structures travels between players for free. Anything a mod keeps
outside them, or draws only on the local screen, needs an adapter.

This page states honestly what has been tested and what is best-effort. Nothing here
should be read as a guarantee for a mod we have not tested.

---

## Compatibility levels

### Verified

Tested by us against stock KSP 1.12.x and its official DLCs. These are the only
configurations we can claim work. They are also the baseline every other claim leans on.

| Mod / content | What is verified |
| --- | --- |
| **Stock KSP 1.12.x** | Career state, vessels, orbits, docking/undocking, staging, resources, science, warp consensus, chat. Covered by the automated test suite and manual two-client play. |
| **Making History** | Vessel parts and missions save/load through the same ConfigNode path as stock. DLC presence is checked during handshake to warn on mismatch. |
| **Breaking Ground** | Robotic parts and deployed science are carried inside the vessel ConfigNode and per-part resource sync. DLC presence is checked during handshake. |

"Verified" means these builds were played and observed, not that every DLC feature was
exhaustively tested. Report anything that drifts.

---

### Generic best-effort

These mods are **not** individually verified. They are expected to work *to the extent*
that they use the stock extension points KSPCoop already synchronizes. If a mod only adds
parts, `PartResource`s, and `PartModule` state saved in the normal ConfigNode, KSPCoop
should carry it across players. If it adds buildings, terrain, or an off-scene simulation,
it will drift.

| Mod | Best-effort behaviour | Known limits |
| --- | --- | --- |
| **Extraplanetary Launchpads (EL)** | Parts and rocket-part resources travel with the vessel. | Recycled/build output that lives outside a vessel, custom launchpads as static objects, and its own UI are not synced. |
| **SimpleConstruction** | Ore → Metal/RocketParts production on loaded vessels syncs via generated `PartResource`s. | Static construction buildings and background conversion while a vessel is unloaded are not simulated on other clients. |
| **Global Construction** | Loaded-vessel production resources sync like any other `PartResource`. | Its accumulating construction sites, background simulation, and dedicated UI need an adapter. |
| **Sandcastle** | Printed/assembled parts that end up as normal `PartResource`s/proto state sync. | Site management, "3D print" timers running off-scene, and its window are local only. |
| **Kerbal Konstructs** | Nothing structural; it is a static-instance framework. | Its **static buildings, launch sites, runway objects, and terrain edits are not vessels** and are not synced. Two clients only match if both have identical KK configs installed. |
| **USI / MKS** | Base parts, `PartResource`s (Metal, Machinery, etc.), and `PartModule` KSPFields saved in the ConfigNode carry over. | Resource-chain conversion that runs only in the background/Harvester logic on an unloaded vessel is not simulated remotely; MKS UIs and life-support side effects depend on those timers. |
| **KIS / KAS** | Attached/stacked parts and their resources sync once they are part of a vessel. | Grabbed-in-hand inventory items, cable/piston runtime state, and the KIS/KAS windows are local; attach events depend on the resulting vessel proto being broadcast. |

For every mod in this table: **treat it as "often works, not validated."** Always have the
same mod versions installed on every client; KSPCoop does not resolve mod version skew.

### MechJeb 2

MechJeb2 **2.15.4.0** was downloaded from the official MuMech GitHub release and installed
locally for compatibility work. It is not yet in the verified list.

KSPCoop includes a reflection-based guard: MechJeb is allowed to control only a vessel
where the local client is the current authority and is not a CoPilot/Observer. On a
remote-owned vessel MechJeb's control output is deactivated so it cannot fight the
authority owner. MechJeb windows, settings and autopilot choices remain local. Warp
requests still have to go through KSPCoop's consensus; MechJeb cannot bypass it. A live
two-client autopilot run has not been performed yet.

### Visual mods

Visual mods do not carry career/vessel state, so there is nothing for KSPCoop to
synchronize. Every client must install the same versions and configs; otherwise terrain,
clouds, lighting and scatter can look different.

Common visual mods reported by the KSP community include:

| Mod | Role |
| --- | --- |
| **EVE / EVE Redux** | Clouds, city lights and atmospheric effects |
| **Scatterer** | Atmospheric scattering and water |
| **Parallax** | Terrain, rocks and surface scatter |
| **TUFX** | Post-processing profiles |
| **Distant Object Enhancement** | Distant object visibility |
| **Waterfall** | Engine plume effects |
| **RealPlume / SmokeScreen** | Engine smoke and plume effects |
| **Spectra / Astronomer's Visual Pack** | Visual config packs |
| **Planetshine** | Planet lighting on vessels |
| **TextureReplacer** | Textures, suits and skybox |
| **Reentry Particle Effect** | Reentry visuals |

This is a popularity-oriented list, not a compatibility guarantee. Static terrain and
scatter differences are client-side and cannot be fixed by the co-op protocol.

---

### Unsupported

These need a dedicated adapter and are **not** synchronized today. Do not expect them to
work in co-op.

- **Static world objects**: Kerbal Konstructs instances, custom launchpads, ground scatter,
  and any building placed by a mod in the scene but not saved into a vessel.
- **Terrain edits** and height-map or scatter changes.
- **Background simulation**: off-scene resource conversion, production chains, life support
  decay, and anything that ticks while a vessel is unloaded or not owned by a player — it is
  computed only on the machine that has that logic running.
- **Mod UIs and windows**: KSPCoop relays data, not interface. A mod's own window will show
  whatever that client computed locally.
- **Mods with their own multiplayer/network layer** that conflicts with KSPCoop's.

---

## What generic sync covers

KSPCoop already transports these without per-mod code:

1. **Vessel structure (ConfigNode)** — every part, attachment, crew manifest, and
   `PartModule` state that KSP serializes into the `ProtoVessel`. New parts from a mod
   load on the other clients if the same mod is installed.
2. **Per-part resources** — every `PartResource` on every part, by name, amount and max.
   This includes mod resources such as Ore, Metal, RocketParts, Machinery, and life
   support supplies. Loaded vessels get their live `PartResource.amount` updated; unloaded
   vessels get their `ProtoPartResourceSnapshot` updated.
3. **Vessel kinematics** — position, orbit, attitude, throttle, control states, and the
   coarse fuel ratios in `VesselStatePacket`.
4. **Science** — `ModuleScienceExperiment` and `ModuleScienceLab` `ScienceData`.

## What needs an adapter

If a mod's important state does not live in one of the four structures above, KSPCoop
cannot carry it as-is. Adapters would be required for:

- **Static buildings and launch sites** (Kerbal Konstructs and similar) — they are not
  vessels, so the vessel sync path never sees them.
- **Terrain and world scatter** changes.
- **Background / off-scene simulation** — factories, converters, and life support that run
  while a vessel is unloaded.
- **Custom mod UIs** — reading and writing KSPCoop data yourself, for example through
  `CoopKspApi`, if you need the mod's window to reflect the crew's shared state.

An adapter is mod-specific and out of scope for the generic sync described here.

---

## Practical guidance

- Install the **same mod set and versions** on every client. KSPCoop warns about DLC
  mismatch during handshake, but not about missing mods; a missing part still breaks
  loading of that vessel.
- If a base drifts, the vessel itself usually re-syncs; what stays local is the mod's
  background production and its own UI.
- Please report mods that clearly work or clearly break so they can be moved out of
  "best-effort" into "verified" or documented as unsupported.
