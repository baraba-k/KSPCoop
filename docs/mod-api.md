# Mod API

`CoopKspApi` is the supported integration surface for other KSP mods. It does not
expose the packet protocol and it has no compile-time dependency on network code.

Namespace: `KSPCoop.Client`  
Assembly: `KSPCoop.Client.dll`

## Example

```csharp
using KSPCoop.Client;

CoopKspApi.Connected += () =>
{
    // A co-op session is established.
};

CoopKspApi.Disconnected += reason =>
{
    // reason is human-readable.
};

CoopKspApi.ChatMessageReceived += (sender, text, isSystem) =>
{
    // sender is empty for system messages.
};

CoopKspApi.PlayerListUpdated += players =>
{
    foreach (var p in players)
    {
        // p.PlayerId, p.PlayerName, p.SceneName,
        // p.ActiveVesselId, p.ActiveVesselName,
        // p.RoleInActiveVessel, p.PingMs
    }
};

CoopKspApi.SendChat("Hello from another mod");
```

## Members

| Member | Meaning |
| --- | --- |
| `Connected` | Session handshake succeeded |
| `Disconnected(string reason)` | Connection ended |
| `ChatMessageReceived(string sender, string text, bool isSystem)` | A chat/system message arrived |
| `PlayerListUpdated(IList<PlayerInfo>)` | Player list changed |
| `IsConnected` | Current connection state |
| `LocalPlayerId` | Assigned player ID, `0` when not connected |
| `SendChat(string text)` | Send a chat message through the server |

## Threading

Events are raised on the Unity main thread by `CoopModMain`. You may update UI and
call KSP APIs from the handlers. Do not block a handler; long work should be
queued to a coroutine or worker and applied back on the main thread.

## Safety

- Subscriber exceptions are isolated; one bad handler does not break packet
  processing.
- `PlayerListUpdated` receives a copy of the list. Mutating it does not change
  KSPCoop's internal state.
- Chat is server-relayed. The server replaces the sender with the authenticated
  nickname and caps messages at 240 characters.
- The API does not grant vessel authority. Use the normal CoPilot/authority UI or
  a supported mod adapter.

## Compatibility policy

`CoopKspApi` is source-compatible for the v1.x line. New members may be added;
existing signatures should not be broken without a major version bump.

For mods that need their own synchronized state, the preferred route is a
dedicated adapter using the shared protocol models, not reflection against
KSPCoop internals. Document the adapter and test it with two clients.
