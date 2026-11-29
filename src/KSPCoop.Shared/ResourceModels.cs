using System;
using System.Collections.Generic;

namespace KSPCoop.Shared
{
    /// <summary>
    /// A single PartResource reading on a single part. Resource name is the KSP resource key
    /// (for example "LiquidFuel", "MonoPropellant", or a mod particle such as "ScrapMetal").
    /// The part is addressed by Part.flightID so the record survives docking and re-loading.
    /// </summary>
    [Serializable]
    public class ResourceAmountRecord
    {
        /// <summary>Part.flightID of the part that owns this resource.</summary>
        public uint PartFlightId { get; set; }

        /// <summary>Resource name as reported by PartResourceDefinition.name.</summary>
        public string ResourceName { get; set; } = string.Empty;

        /// <summary>Current stored amount.</summary>
        public double Amount { get; set; }

        /// <summary>Configured maximum amount for this resource on this part.</summary>
        public double MaxAmount { get; set; }

        /// <summary>
        /// Deterministic hash of part + resource + amount + max. Used for change detection
        /// and to suppress redundant / echo updates. Round-trip stable and culture-invariant.
        /// </summary>
        public string DataHash { get; set; } = string.Empty;
    }

    /// <summary>
    /// Carries generic per-part resource amounts for one vessel. A single packet may hold
    /// records for several parts/resources of the same vessel.
    /// </summary>
    [Serializable]
    public class VesselResourceDataPacket
    {
        public string VesselId { get; set; } = string.Empty;
        public int SourcePlayerId { get; set; }
        public List<ResourceAmountRecord> Records { get; set; } = new List<ResourceAmountRecord>();
    }
}
