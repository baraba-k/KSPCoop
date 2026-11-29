# Development

## Prerequisites

- Windows with KSP 1.12.x installed (client references KSP assemblies).
- .NET Framework 4.7.2 targeting pack or Visual Studio 2019+ / MSBuild.
- .NET 8 SDK for the Linux self-contained server.
- PowerShell 7+ recommended for `deploy.ps1`.

The client project references:

```text
<KSP>/KSP_x64_Data/Managed/Assembly-CSharp.dll
<KSP>/KSP_x64_Data/Managed/UnityEngine*.dll
```

Set `KSPDir` if KSP is not in the default Steam path:

```powershell
dotnet build src\KSPCoop.Client\KSPCoop.Client.csproj `
  -c Release -f net472 `
  -p:KSPDir="D:\Games\KSP"
```

## Build

### Windows `net472`

```powershell
msbuild src\KSPCoop.Shared\KSPCoop.Shared.csproj /p:Configuration=Release /p:TargetFramework=net472
msbuild src\KSPCoop.Server\KSPCoop.Server.csproj /p:Configuration=Release /p:TargetFramework=net472
msbuild src\KSPCoop.Client\KSPCoop.Client.csproj /p:Configuration=Release
msbuild src\KSPCoop.Tests\KSPCoop.Tests.csproj /p:Configuration=Release
```

`KSPCoop.Shared` and `KSPCoop.Server` are multi-targeted (`net472;net8.0`).
With the .NET SDK, pass the target explicitly:

```powershell
dotnet build src\KSPCoop.Server\KSPCoop.Server.csproj -c Release -f net472
dotnet build src\KSPCoop.Client\KSPCoop.Client.csproj -c Release -f net472
dotnet build src\KSPCoop.Tests\KSPCoop.Tests.csproj -c Release -f net472
```

### Linux server

```powershell
dotnet publish src\KSPCoop.Server\KSPCoop.Server.csproj `
  -c Release -f net8.0 -r linux-x64 `
  --self-contained true `
  /p:PublishSingleFile=true `
  /p:IncludeNativeLibrariesForSelfExtract=true `
  /p:DebugType=None
```

## Tests

```powershell
.\src\KSPCoop.Tests\bin\Release\net472\KSPCoop.Tests.exe
```

The executable returns a non-zero exit code if any assertion fails. Tests cover
packet framing/round-trips, handshakes, server/client networking, career checksum
and reward de-duplication, warp consensus, authority, docking, towing,
persistence, DLC mismatch, science and resource relay, and updater asset
selection.

## Packaging

`deploy.ps1` builds the three release archives and updates a local KSP install
when `-KspDir` is supplied:

```powershell
.\deploy.ps1 -KspDir "C:\Program Files (x86)\Steam\steamapps\common\Kerbal Space Program"
```

Outputs:

```text
deploy/KSPCoop_Client.zip
deploy/KSPCoop_Server_Windows.zip
deploy/KSPCoop_Server_Linux.zip
```

Do not package the `deploy` folder itself. Keep `KSPCoop.cfg` and state files out
of the archives except for the sample config.

## Release checklist

1. Update `CoopUpdater.CurrentVersion` and `ServerUpdater.CurrentVersion`.
2. Update `deploy/GameData/KSPCoop/KSPCoop.version`.
3. Run the tests.
4. Build `net472` and publish `linux-x64`.
5. Run `deploy.ps1`.
6. Commit, tag `vX.Y.Z`, push `main` and the tag.
7. Create a GitHub release with all three archives.
8. Do not put build/test log lines in user-facing release notes.

## Coding notes

- Shared code must not reference KSP or Unity.
- Public protocol changes require a `ProtocolVersion` bump and matching client +
  server updates.
- Keep KSP API calls on the Unity main thread unless the surrounding code is
  explicitly a background worker.
- Prefer reflection adapters for optional mods so the build has no hard dependency
  on them.
- Add a regression test for every protocol or authority change.
