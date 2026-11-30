# KSPCoop

**Co-op multiplayer for Kerbal Space Program Career and Sandbox.**  
Host from the game or run a dedicated server; play with friends over LAN or the Internet.

[Русская версия](README_RU.md) · [Documentation](https://github.com/baraba-k/KSPCoop/wiki) · [Releases](https://github.com/baraba-k/KSPCoop/releases/latest) · [Mod compatibility](https://github.com/baraba-k/KSPCoop/blob/main/MOD_COMPATIBILITY.md)

---

## What you need

- Kerbal Space Program **1.12.x** (Windows).
- The **same KSP version, DLCs and mods** on every client. Mod version mismatch is the most common cause of missing ships and parts.
- For Internet play: the host's TCP port (default `25565`) reachable from outside, or a private network such as Radmin VPN, ZeroTier or Tailscale.
- No account and no central service: one player hosts, the others connect to that host.

---

## Install the client (5 minutes)

1. Open [Releases](https://github.com/baraba-k/KSPCoop/releases/latest) and download `KSPCoop_Client.zip`.
2. Extract the `GameData` folder into your Kerbal Space Program directory.
3. Check that these files exist:
   ```text
   <KSP>/GameData/KSPCoop/Plugins/KSPCoop.Client.dll
   <KSP>/GameData/KSPCoop/Plugins/KSPCoop.Shared.dll
   ```
4. Start KSP and press **F10**.

The same archive contains the embedded host. You do **not** need a separate server to play with a friend on the same network.

---

## Play with a friend

### Host

1. Load a **Career** or **Sandbox** save.
2. Press **F10** → **Network**.
3. Choose **Host Server**, enter your nickname and an optional password.
4. Click **Start Server (Open to Network)**.
5. Give your friend your IP and port (default `25565`).

### Join

1. Press **F10** → **Network**.
2. Choose **Connect**.
3. Enter the host IP, port and password.
4. Click **Connect to Server**.

If the host is in Sandbox, joining from the main menu creates a Sandbox session. If the host is in Career, it creates a Career session. Career and Sandbox clients cannot mix in one session.

### Internet play

- Forward **TCP 25565** on the host router, or
- use a private VPN such as Radmin VPN, ZeroTier or Tailscale.
- Do not forward UDP; KSPCoop uses TCP.

---

## What is synchronized

- Vessels, parts, orbits, staging, docking/undocking, EVA, repair, resources and science modules.
- Career mode: funds, science, reputation, tech tree, facilities, contracts and milestones.
- Sandbox: vessels, parts, resources, science modules, authority and interaction.
- Co-pilot roles: Pilot, Co-Pilot, Engineer, Observer.
- Time warp by consensus, with an emergency drop to 1x.
- Chat, player list, latency, auto-reconnect and server administration.
- Science subjects and contract parameter progress.
- Per-part resources, including Ore, Metal, RocketParts and mod resources.

---

## Controls

| Key / UI | Action |
| --- | --- |
| **F10** | Open or close the KSPCoop window |
| **Network** tab | Host, join, chat, player list, reconnect toggles |
| **CoPilot** tab | Board a friend's vessel as Co-Pilot, Engineer or Observer |
| **Career** tab | Career state and snapshot controls |
| **Alt + . / Alt + ,** | Physics warp controls (still subject to co-op rules) |

---

## Dedicated server

Use a dedicated server if the host should stay online without running KSP.

- Windows: `KSPCoop_Server_Windows.zip` → `KSPCoop.Server.exe`.
- Linux: `KSPCoop_Server_Linux.zip` → `./start-server.sh`.
- The Linux build is self-contained; no separate .NET installation is required.
- The server stores `coop_server_state.dat` and reads `KSPCoop.cfg`.

Full instructions, every config key, systemd, backups, updates and administration:
**[Server](https://github.com/baraba-k/KSPCoop/wiki/Server)** · **[Configuration](https://github.com/baraba-k/KSPCoop/wiki/Configuration)**.

---

## Troubleshooting first aid

| Problem | Check |
| --- | --- |
| Cannot connect | Correct IP, TCP port open, server running, same protocol version |
| `Incompatible mod version` | Update **both** client and server |
| Friend's ship is missing | Same KSP version, DLCs and mods installed; no missing parts |
| Career/Sandbox mismatch | Host and client must use the same game mode |
| Rubber-banding | Lower `sync.activeSendHz`, check latency and packet loss |
| Server does not start | Read the console output and `KSPCoop.cfg`; check the port is free |

More: **[Troubleshooting](https://github.com/baraba-k/KSPCoop/wiki/Troubleshooting)**.

---

## Documentation

| Page | Contents |
| --- | --- |
| [Documentation](https://github.com/baraba-k/KSPCoop/wiki) | Documentation index |
| [Server](https://github.com/baraba-k/KSPCoop/wiki/Server) | Dedicated server, ports, systemd, backups, admin |
| [Configuration](https://github.com/baraba-k/KSPCoop/wiki/Configuration) | Every config key, type, default and effect |
| [Architecture](https://github.com/baraba-k/KSPCoop/wiki/Architecture) | Network model, authority, sync, persistence |
| [Troubleshooting](https://github.com/baraba-k/KSPCoop/wiki/Troubleshooting) | Symptoms and fixes |
| [Development](https://github.com/baraba-k/KSPCoop/wiki/Development) | Build, test and release |
| [Mod API](https://github.com/baraba-k/KSPCoop/wiki/Mod-API) | `CoopKspApi` for other mods |
| [MOD_COMPATIBILITY.md](https://github.com/baraba-k/KSPCoop/blob/main/MOD_COMPATIBILITY.md) | Verified, best-effort and unsupported mods |

---

## Project status

KSPCoop is an open-source community project. It is not affiliated with Squad, Private Division or Intercept Games. Kerbal Space Program is a trademark of its respective owners.

Licensed under the [MIT License](LICENSE).
