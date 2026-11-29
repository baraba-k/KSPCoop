using System;
using System.Collections.Generic;

namespace KSPCoop.Shared
{
    /// <summary>
    /// Identifies which kind of science module a <see cref="ScienceModuleRecord"/> describes.
    /// The value is serialized on the wire and must remain stable.
    /// </summary>
    public enum ScienceModuleKind : byte
    {
        ModuleScienceExperiment = 0,
        ModuleScienceLab = 1
    }

    /// <summary>
    /// Science data snapshot for a single science module on a single part.
    /// Part and module are addressed by their flight IDs / index so the record
    /// stays valid across docking, undocking and re-launch.
    /// </summary>
    [Serializable]
    public class ScienceModuleRecord
    {
        /// <summary>Part.flightID of the owning part.</summary>
        public uint PartFlightId { get; set; }

        /// <summary>Index of the module inside Part.Modules.</summary>
        public int ModuleIndex { get; set; }

        /// <summary>Which module type this record belongs to.</summary>
        public ScienceModuleKind Kind { get; set; }

        /// <summary>
        /// Serialized ScienceData entries (each a ConfigNode text produced by ScienceData.Save),
        /// in the order returned by the module. Empty when the module holds no data.
        /// </summary>
        public List<string> ScienceDataNodes { get; set; } = new List<string>();

        /// <summary>
        /// Aggregated lab state (ModuleScienceLab.dataStored / storedScience), only populated
        /// for ModuleScienceLab records. Kept so the remote client can restore the exact
        /// lab readout without drifting totals.
        /// </summary>
        public float DataStored { get; set; }
        public float StoredScience { get; set; }

        /// <summary>
        /// Hash of the module state (kind + ordered ScienceData nodes). Used for change
        /// detection and to suppress redundant / echo updates.
        /// </summary>
        public string DataHash { get; set; } = string.Empty;
    }

    /// <summary>
    /// Carries science-module data for one vessel. A single packet may hold records for
    /// several parts/modules of the same vessel.
    /// </summary>
    [Serializable]
    public class VesselScienceDataPacket
    {
        public string VesselId { get; set; } = string.Empty;
        public int SourcePlayerId { get; set; }
        public List<ScienceModuleRecord> Records { get; set; } = new List<ScienceModuleRecord>();
    }
}
