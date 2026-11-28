# KSPCoop - Co-op Career Multiplayer for Kerbal Space Program

[Русская версия (README_RU.md)](README_RU.md)

**KSPCoop** is a co-op multiplayer mod for Kerbal Space Program (Career Mode) designed for playing together over LAN or the Internet.

## Key Features

- **Shared Career Mode**: Full synchronization of Funds, Science, Reputation, unlocked tech tree nodes, KSC facility upgrade levels (VAB, SPH, LaunchPad, etc.), active contracts, and milestones.
- **Embedded In-Game Host & Dedicated Server**: Host directly from your game session via the in-game GUI (press **F10**) or run the standalone console server (`KSPCoop.Server.exe`).
- **Vessel & Universe Synchronization**: Real-time transmission of orbital parameters (Keplerian rails) and nearby physics bubble (< 2.5 km) with smooth interpolation, docking, staging, undocking, and crash handling.
- **Multi-Crew Co-Piloting**: Multiple players can board the same vessel with assigned roles: Pilot, Co-Pilot, Engineer, or Observer.
- **Warp Consensus**: Fair time acceleration voting system with instant emergency drop to 1x upon entering atmosphere or during maneuvers.
- **Desync & Anti-Grief Protection**: Protocol version validation, DLC mismatch detection, occupied launch site locking, and remote vessel deletion prevention.
- **Multi-Language Support**: Automatically detects and adapts to your KSP language (English, Russian, Spanish, German, French, Italian, Japanese, Simplified Chinese, Brazilian Portuguese).
- **In-Game Auto-Updater**: Checks GitHub Releases asynchronously and updates KSPCoop DLLs with a single click in the F10 menu.

---

## Installation

1. Download the latest `KSPCoop_Release.zip` from [**Releases**](https://github.com/baraba-k/KSPCoop/releases/latest).
2. Extract the archive into your main Kerbal Space Program directory (next to `KSP_x64.exe`):
   ```text
   <KSP Folder>/GameData/KSPCoop/Plugins/KSPCoop.Client.dll
   <KSP Folder>/GameData/KSPCoop/Plugins/KSPCoop.Shared.dll
   ```
3. Start KSP. Toggle the mod interface at any time using the **`F10`** key.

---

## How to Play Together

### Option 1: Host Directly In-Game
1. Launch KSP, load your Career save, and press **F10**.
2. On the **Network** tab, select **Host Server**, enter your nickname, and optionally set a password.
3. Click **Start Server (Open to Network)** and share your IP address and port (default `25565`) with your friend.
   - If playing over the Internet, forward TCP port `25565` on your router or use Radmin VPN / ZeroTier / Tailscale.

### Option 2: Join a Friend
1. Launch KSP and press **F10**.
2. On the **Network** tab, select **Connect**, enter your friend's IP, port, and password (if required).
3. Click **Connect to Server**.

### Option 3: Dedicated Server
Run `Server/KSPCoop.Server.exe` on a separate computer or VPS.

---

## Building from Source

Requires Windows, `.NET Framework 4.7.2` (Visual Studio 2019+ / MSBuild), and KSP assemblies (`Assembly-CSharp.dll` and `UnityEngine*.dll`).

```powershell
# Build in Release
msbuild src\KSPCoop.Shared\KSPCoop.Shared.csproj /p:Configuration=Release
msbuild src\KSPCoop.Server\KSPCoop.Server.csproj /p:Configuration=Release
msbuild src\KSPCoop.Client\KSPCoop.Client.csproj /p:Configuration=Release
msbuild src\KSPCoop.Tests\KSPCoop.Tests.csproj /p:Configuration=Release

# Run unit and integration tests
.\src\KSPCoop.Tests\bin\Release\net472\KSPCoop.Tests.exe
```

Architecture details are documented in [ARCHITECTURE.md](ARCHITECTURE.md).
