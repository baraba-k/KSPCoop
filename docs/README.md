# KSPCoop Documentation

This is the wiki-style entry point. The top-level [README](../README.md) is the
five-minute quick start for players; these pages are the reference.

## Start here

| Page | Read it when |
| --- | --- |
| [Server](server.md) | You want a dedicated Windows or Linux server |
| [Configuration](configuration.md) | You need to change a server setting |
| [Troubleshooting](troubleshooting.md) | Something does not connect or drifts |
| [Architecture](architecture.md) | You want to understand how synchronization works |
| [Development](development.md) | You build, test or package KSPCoop |
| [Mod API](mod-api.md) | You write another KSP mod that integrates with KSPCoop |
| [Mod compatibility](../MOD_COMPATIBILITY.md) | You want to know which mods are verified |

## Recommended reading order

1. **Player:** top-level README → Troubleshooting.
2. **Server owner:** Server → Configuration → Architecture (persistence and updates).
3. **Mod author:** Mod API → Architecture → Mod compatibility.
4. **Contributor:** Development → Architecture.

## Support policy

KSPCoop is a community project. When reporting a problem, include:

- KSP version and DLCs.
- KSPCoop version on **both** client and server.
- The exact archive used (`Client`, `Server_Windows`, `Server_Linux`).
- Whether the host is in-game or a dedicated server, and whether the game mode is Career or Sandbox.
- `KSP.log`, the server console output, and `CoopDiagnostics` lines for the affected vessel.
- A minimal reproduction: what both players did, in order.

Do not paste passwords, public IPs you do not want published, or personal data.
