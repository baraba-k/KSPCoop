# KSPCoop - Co-op Career Multiplayer for Kerbal Space Program

[Русская версия (README_RU.md)](README_RU.md)

**KSPCoop** is a co-op multiplayer mod for Kerbal Space Program Career Mode, designed for LAN and Internet play.

## Key Features

- **Shared Career Mode**: Funds, Science, Reputation, tech tree, KSC facility levels, active contracts, and milestones.
- **Embedded Host & Dedicated Server**: Host from the in-game window (`F10`) or run the standalone server on Windows or Linux.
- **Vessel & Universe Synchronization**: Orbital rails, nearby physics bubbles, docking, staging, undocking, crashes, and recovery.
- **Multi-Crew Co-Piloting**: Pilot, Co-Pilot, Engineer, and Observer roles on the same vessel.
- **Warp Consensus**: Voting for time acceleration with an instant emergency drop to 1x.
- **Desync & Anti-Grief Protection**: Protocol and DLC validation, launch-site locking, and remote-vessel deletion protection.
- **Full Localization**: English, Russian, Spanish, German, French, Italian, Japanese, Simplified Chinese, and Brazilian Portuguese.
- **Automatic Updates**: The client checks GitHub from the F10 window. The dedicated server checks and applies server updates automatically.

---

## Downloads

Each release contains three separate archives:

| Archive | Purpose |
| --- | --- |
| `KSPCoop_Client.zip` | KSP client mod and embedded host |
| `KSPCoop_Server_Windows.zip` | Standalone Windows server |
| `KSPCoop_Server_Linux.zip` | Self-contained Linux x64 server |

Download the latest files from [**Releases**](https://github.com/baraba-k/KSPCoop/releases/latest).

---

## Client Installation

1. Download `KSPCoop_Client.zip`.
2. Extract the `GameData` folder into your main Kerbal Space Program directory:
   ```text
   <KSP Folder>/GameData/KSPCoop/Plugins/KSPCoop.Client.dll
   <KSP Folder>/GameData/KSPCoop/Plugins/KSPCoop.Shared.dll
   ```
3. Start KSP and press **`F10`** to open or hide the mod window.

---

## Dedicated Server

### Windows

1. Extract `KSPCoop_Server_Windows.zip` into a separate folder.
2. Edit `KSPCoop.cfg` if needed.
3. Run `KSPCoop.Server.exe`.

### Linux

1. Extract `KSPCoop_Server_Linux.zip` into a separate folder.
2. Run:
   ```bash
   chmod +x start-server.sh KSPCoop.Server
   ./start-server.sh
   ```
3. The server is self-contained and does not require a separate .NET installation.

The server stores its state in `coop_server_state.dat` next to the executable. The embedded host uses the same config format.

### Server Auto-Update

The server reads the `[update]` section of `KSPCoop.cfg`:

```ini
[update]
auto = true
checkHours = 6
repo = baraba-k/KSPCoop
```

When a newer release is available, the server downloads the matching Windows or Linux archive, stages it, and restarts itself through a small helper script. The live config and saved state are preserved.

---

## How to Play Together

### Host In-Game

1. Load a Career save and press **`F10`**.
2. Open the **Network** tab, choose **Host Server**, enter a nickname and optional password.
3. Click **Start Server (Open to Network)** and share your IP and port (default `25565`).

### Join a Friend

1. Press **`F10`** and open the **Network** tab.
2. Choose **Connect**, enter the host IP, port, and password.
3. Click **Connect to Server**.

For Internet play, forward TCP port `25565` or use a private network such as Radmin VPN, ZeroTier, or Tailscale.

---

## Building from Source

### Client and Windows server

Requires Windows, .NET Framework 4.7.2, Visual Studio 2019+ / MSBuild, and KSP assemblies.

```powershell
msbuild src\KSPCoop.Shared\KSPCoop.Shared.csproj /p:Configuration=Release /p:TargetFramework=net472
msbuild src\KSPCoop.Server\KSPCoop.Server.csproj /p:Configuration=Release /p:TargetFramework=net472
msbuild src\KSPCoop.Client\KSPCoop.Client.csproj /p:Configuration=Release
msbuild src\KSPCoop.Tests\KSPCoop.Tests.csproj /p:Configuration=Release

.\src\KSPCoop.Tests\bin\Release\net472\KSPCoop.Tests.exe
```

### Linux server

Requires the .NET 8 SDK:

```powershell
dotnet publish src\KSPCoop.Server\KSPCoop.Server.csproj `
  -c Release -f net8.0 -r linux-x64 --self-contained true `
  /p:PublishSingleFile=true /p:IncludeNativeLibrariesForSelfExtract=true
```

Then package all three archives:

```powershell
.\deploy.ps1 -KspDir "C:\Program Files (x86)\Steam\steamapps\common\Kerbal Space Program"
```

Architecture details are documented in [ARCHITECTURE.md](ARCHITECTURE.md). The project is licensed under the [MIT License](LICENSE).
