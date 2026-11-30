using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace KSPCoop.Shared
{
    public enum CoopGameMode : byte
    {
        Career = 0,
        Science = 1,
        Sandbox = 2,
        Unknown = 255
    }

    public enum CareerDeltaType : byte
    {
        FundsChanged = 1,
        ScienceChanged = 2,
        ReputationChanged = 3,
        TechResearched = 4,
        ContractAccepted = 5,
        ContractCompleted = 6,
        ContractFailedOrCancelled = 7,
        FacilityUpgraded = 8,
        KerbalHiredOrUpdated = 9,
        Milestone = 10,
        ContractProgress = 11,
        ScienceSubject = 12
    }

    public enum CareerTransactionReason : byte
    {
        Unknown = 0,
        ContractAdvance = 1,
        ContractReward = 2,
        ContractPenalty = 3,
        VesselLaunch = 4,
        VesselRecovery = 5,
        ScienceTransmission = 6,
        TechUnlock = 7,
        FacilityUpgrade = 8,
        KerbalHire = 9,
        Milestone = 10,
        Strategy = 11
    }

    [Serializable]
    public class ContractRecord
    {
        public string ContractId { get; set; }
        public string Title { get; set; }
        public string State { get; set; } // Offered, Active, Completed, Failed, Cancelled
        public string SerializedNode { get; set; } // KSP ConfigNode text for exact reconstruction
    }

    [Serializable]
    public class KerbalRecord
    {
        public string Name { get; set; }
        public string Trait { get; set; } // Pilot, Engineer, Scientist, Tourist
        public string Gender { get; set; } // Male, Female
        public string RosterStatus { get; set; } // Available, Assigned, Dead, Missing
        public int Experience { get; set; }
        public float ExperiencePoints { get; set; }
        public float Courage { get; set; }
        public float Stupidity { get; set; }
        public bool IsVeteran { get; set; }
        public string FlightLogNode { get; set; } // Serialized CAREER_LOG / FLIGHT_LOG ConfigNode
    }

    [Serializable]
    public class ScienceSubjectRecord
    {
        public string SubjectId { get; set; }
        public string SerializedNode { get; set; }
    }

    [Serializable]
    public class CareerStateSnapshot
    {
        public long Revision { get; set; }
        public double Funds { get; set; }
        public float Science { get; set; }
        public float Reputation { get; set; }
        public HashSet<string> UnlockedTechIds { get; set; } = new HashSet<string>();
        public Dictionary<string, float> FacilityLevels { get; set; } = new Dictionary<string, float>();
        public List<ContractRecord> Contracts { get; set; } = new List<ContractRecord>();
        public List<KerbalRecord> Kerbals { get; set; } = new List<KerbalRecord>();
        public List<ScienceSubjectRecord> ScienceSubjects { get; set; } = new List<ScienceSubjectRecord>();
        public HashSet<string> CompletedMilestones { get; set; } = new HashSet<string>();

        /// <summary>
        /// Deterministic SHA-256 checksum of canonical career state for desync detection.
        /// </summary>
        public string BuildChecksumString()
        {
            var sb = new StringBuilder();
            sb.AppendFormat(CultureInfo.InvariantCulture, "F:{0:F0}|S:{1:F1}|R:{2:F1}|", Math.Round(Funds), Math.Round(Science, 1), Math.Round(Reputation, 1));

            var sortedTech = new List<string>(UnlockedTechIds);
            sortedTech.Sort(StringComparer.Ordinal);
            sb.Append("TECH:");
            for (int i = 0; i < sortedTech.Count; i++)
            {
                sb.Append(sortedTech[i]).Append(',');
            }

            var sortedFacilities = new List<string>(FacilityLevels.Keys);
            sortedFacilities.Sort(StringComparer.Ordinal);
            sb.Append("|FAC:");
            for (int i = 0; i < sortedFacilities.Count; i++)
            {
                string key = sortedFacilities[i];
                sb.AppendFormat(CultureInfo.InvariantCulture, "{0}={1:F1},", key, FacilityLevels[key]);
            }

            var sortedContracts = new List<ContractRecord>(Contracts);
            sortedContracts.Sort((a, b) => string.CompareOrdinal(a.ContractId, b.ContractId));
            sb.Append("|CON:");
            for (int i = 0; i < sortedContracts.Count; i++)
            {
                if (string.Equals(sortedContracts[i].State, "Active", StringComparison.OrdinalIgnoreCase))
                    sb.AppendFormat("{0}:{1},", sortedContracts[i].ContractId, sortedContracts[i].State);
            }

            var sortedKerbals = new List<KerbalRecord>(Kerbals);
            sortedKerbals.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
            sb.Append("|KER:");
            for (int i = 0; i < sortedKerbals.Count; i++)
            {
                sb.AppendFormat("{0}:{1},", sortedKerbals[i].Name, sortedKerbals[i].RosterStatus);
            }

            var sortedMilestones = new List<string>(CompletedMilestones);
            sortedMilestones.Sort(StringComparer.Ordinal);
            sb.Append("|MIL:");
            for (int i = 0; i < sortedMilestones.Count; i++)
                sb.Append(sortedMilestones[i]).Append(',');

            return ComputeShortSha256(sb.ToString());
        }

        public string ComputeChecksum() => ComputeShortSha256(BuildChecksumString());

        public static string ComputeUniverseChecksum(IEnumerable<string> vesselIds)
        {
            var sorted = new List<string>(vesselIds);
            sorted.Sort(StringComparer.Ordinal);
            var sb = new StringBuilder();
            sb.Append("VES:");
            for (int i = 0; i < sorted.Count; i++)
                sb.Append(sorted[i]).Append(';');
            return ComputeShortSha256(sb.ToString());
        }

        private static string ComputeShortSha256(string text)
        {
            using (var sha = SHA256.Create())
            {
                byte[] bytes = Encoding.UTF8.GetBytes(text);
                byte[] hash = sha.ComputeHash(bytes);
                var hex = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++)
                {
                    hex.Append(hash[i].ToString("x2"));
                }
                return hex.ToString().Substring(0, 16);
            }
        }
    }

    [Serializable]
    public class CareerDeltaPacket
    {
        public long BaseRevision { get; set; }
        public long NewRevision { get; set; }
        public int SourcePlayerId { get; set; }
        public CareerDeltaType DeltaType { get; set; }
        public CareerTransactionReason Reason { get; set; }
        public double NumericDelta { get; set; }
        public string StringKey { get; set; }     // TechID, FacilityID, ContractID, or KerbalName
        public string StringPayload { get; set; } // Serialized ConfigNode or State
    }
}
