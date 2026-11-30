using System;

namespace KSPCoop.Shared
{
    /// <summary>
    /// All network packet types exchanged between KSPCoop.Client and KSPCoop.Server.
    /// </summary>
    public enum PacketType : byte
    {
        // Connection & Session
        HandshakeRequest = 1,
        HandshakeResponse = 2,
        PlayerListUpdate = 3,
        Ping = 4,
        Pong = 5,
        ChatMessage = 6,
        PlayerSceneUpdate = 7,

        // Career Mode Synchronization
        CareerFullSnapshot = 10,
        CareerDelta = 11,
        CareerChecksum = 12,
        SyncComplete = 13,          // Initial join state fully queued by the server

        // Universe & Vessels
        VesselProtoSync = 20,       // Full ConfigNode text of a ProtoVessel
        VesselRemove = 21,          // Vessel destroyed / recovered / terminated / docked
        VesselStateUpdate = 22,     // High-frequency kinematics + orbit + resources
        VesselAuthorityRequest = 23,// Request or release physics authority over a vessel
        VesselAuthorityUpdate = 24,
        KerbalRosterSync = 25,
        UniverseChecksum = 26,      // Periodic vessel-ID + UTC parity check
        VesselProtoRequest = 27,    // Request fresh ProtoVessel snapshot from owner
        VesselDockMerge = 28,       // Two vessels docked into one surviving vessel
        VesselScienceData = 29,     // Per-vessel sync of science module ScienceData (experiments & lab)
        VesselResourceData = 30,    // Generic per-part PartResource amounts for any resource name

        // Co-Piloting (Shared Vessel Control)
        // Note: this block moved from 30-33 to 31-34 in protocol v10 to reserve 30 for VesselResourceData.
        CoPilotJoinVessel = 31,
        CoPilotInput = 32,
        CoPilotAction = 33,         // Discrete actions: Stage, Gear, Lights, Brakes, SAS, RCS, ActionGroup
        CoPilotRoleAssign = 34,

        // Unified UTC Time & Warp Consensus
        TimeSync = 40,
        WarpVotePropose = 41,
        WarpVoteCast = 42,
        WarpStateUpdate = 43,

        // Quicksave / Quickload & Desync Recovery
        QuicksaveInitiate = 50,
        QuicksaveSnapshot = 51,
        QuickloadInitiate = 52,
        QuickloadExecute = 53,
        DesyncAlert = 54,
        QuicksaveFlushRequest = 55,
        QuicksaveListResponse = 56,

        // Server Lifecycle
        ServerShutdown = 90
    }
}
