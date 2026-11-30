using System;
using System.Collections.Generic;

namespace KSPCoop.Shared
{
    public enum CoPilotRole : byte
    {
        Pilot = 0,     // Full flight + staging + SAS/RCS + throttle
        CoPilot = 1,   // Flight axes + throttle + SAS/RCS + gear/lights/brakes (no accidental staging unless permitted)
        Engineer = 2,  // Action groups, gear, lights, brakes, RCS translation, resource/docking assist
        Observer = 3   // View-only passenger
    }

    public enum DiscreteVesselAction : byte
    {
        Stage = 1,
        ToggleSAS = 2,
        ToggleRCS = 3,
        ToggleGear = 4,
        ToggleLights = 5,
        ToggleBrakes = 6,
        ActionGroup = 7,
        SetSASMode = 8
    }

    [Serializable]
    public class PlayerInfo
    {
        public int PlayerId { get; set; }
        public string PlayerName { get; set; }
        public string SceneName { get; set; } = "SpaceCenter";
        public string ActiveVesselId { get; set; } = string.Empty;
        public string ActiveVesselName { get; set; } = string.Empty;
        public CoPilotRole RoleInActiveVessel { get; set; } = CoPilotRole.Pilot;
        public int PingMs { get; set; } = -1;
    }

    /// <summary>
    /// Represents a single player's real-time control inputs for a vessel.
    /// Mirrors KSP's FlightCtrlState axes.
    /// </summary>
    [Serializable]
    public struct VesselControlInput
    {
        public int PlayerId;
        public string VesselId;
        public long SequenceNumber;
        public double ClientTimestampUtc;

        // Analog rotational/translational axes [-1, 1]
        public float Pitch;
        public float Yaw;
        public float Roll;
        public float X;
        public float Y;
        public float Z;
        public float WheelSteer;
        public float WheelThrottle;

        // Throttle [0, 1] and whether this player is actively commanding throttle
        public float MainThrottle;
        public bool HasThrottleOverride;
    }

    [Serializable]
    public struct DiscreteActionPacket
    {
        public int PlayerId;
        public string VesselId;
        public DiscreteVesselAction Action;
        public int Parameter; // e.g., ActionGroup index (1..10) or SAS mode enum
        public bool State;
    }

    /// <summary>
    /// Combines simultaneous inputs from multiple players controlling the same vessel.
    /// Analog axes are summed and clamped to [-1, 1] so two players (e.g. Pilot + CoPilot/Engineer)
    /// can fly or dock together smoothly without overwriting each other's axes.
    /// </summary>
    public static class CoPilotInputMixer
    {
        public static float Clamp(float value, float min, float max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        public static bool CanPerformAction(CoPilotRole role, DiscreteVesselAction action)
        {
            switch (role)
            {
                case CoPilotRole.Pilot:
                    // Pilot has full flight controls, staging, and throttle.
                    return true;
                case CoPilotRole.CoPilot:
                    // Co-Pilot shares flight controls and throttle but must not stage:
                    // a stray Space or part interaction used to launch the rocket.
                    return action != DiscreteVesselAction.Stage;
                case CoPilotRole.Engineer:
                    return action == DiscreteVesselAction.ActionGroup
                        || action == DiscreteVesselAction.ToggleGear
                        || action == DiscreteVesselAction.ToggleLights
                        || action == DiscreteVesselAction.ToggleBrakes
                        || action == DiscreteVesselAction.ToggleRCS;
                case CoPilotRole.Observer:
                default:
                    return false;
            }
        }

        public static VesselControlInput BlendInputs(
            string vesselId,
            IEnumerable<KeyValuePair<CoPilotRole, VesselControlInput>> playerInputs,
            float baseThrottle)
        {
            var result = new VesselControlInput
            {
                VesselId = vesselId,
                MainThrottle = baseThrottle,
                HasThrottleOverride = false
            };

            float throttleSum = 0f;
            int throttleCommanders = 0;

            foreach (var entry in playerInputs)
            {
                CoPilotRole role = entry.Key;
                VesselControlInput inp = entry.Value;

                if (role == CoPilotRole.Observer)
                    continue;

                if (role == CoPilotRole.Pilot || role == CoPilotRole.CoPilot)
                {
                    result.Pitch += inp.Pitch;
                    result.Yaw += inp.Yaw;
                    result.Roll += inp.Roll;
                    result.WheelSteer += inp.WheelSteer;
                    result.WheelThrottle += inp.WheelThrottle;

                    if (inp.HasThrottleOverride)
                    {
                        throttleSum += inp.MainThrottle;
                        throttleCommanders++;
                    }
                }

                // Pilot, CoPilot, and Engineer can all contribute RCS translation (X, Y, Z)
                result.X += inp.X;
                result.Y += inp.Y;
                result.Z += inp.Z;
            }

            result.Pitch = Clamp(result.Pitch, -1f, 1f);
            result.Yaw = Clamp(result.Yaw, -1f, 1f);
            result.Roll = Clamp(result.Roll, -1f, 1f);
            result.X = Clamp(result.X, -1f, 1f);
            result.Y = Clamp(result.Y, -1f, 1f);
            result.Z = Clamp(result.Z, -1f, 1f);
            result.WheelSteer = Clamp(result.WheelSteer, -1f, 1f);
            result.WheelThrottle = Clamp(result.WheelThrottle, -1f, 1f);

            if (throttleCommanders > 0)
            {
                result.MainThrottle = Clamp(throttleSum / throttleCommanders, 0f, 1f);
                result.HasThrottleOverride = true;
            }

            return result;
        }
    }

    public enum VesselSyncMode : byte
    {
        OrbitalRails = 0,   // Keplerian elements (when outside physics bubble or warping)
        PhysicsBubble = 1   // Body-relative position, velocity, quaternion, angular velocity
    }

    [Serializable]
    public class VesselProtoPacket
    {
        public string VesselId { get; set; }
        public string VesselName { get; set; }
        public string VesselType { get; set; } // Ship, Station, Lander, Probe, Rover, Base, Debris, EVA
        public string BodyName { get; set; } = string.Empty;
        public double ModifiedUtc { get; set; }
        public string ProtoNodeText { get; set; }
    }

    [Serializable]
    public class VesselStatePacket
    {
        public string VesselId;
        public string VesselName;
        public int OwnerPlayerId;
        public long SequenceNumber;
        public double UniversalTime;
        public float PingSec;
        public double MissionTime;
        public VesselSyncMode SyncMode;
        public int BodyIndex;
        public string BodyName = string.Empty;
        public string Situation; // LANDED, SPLASHED, PRELAUNCH, FLYING, SUB_ORBITAL, ORBITING, ESCAPING, DOCKED
        public string LandedAt = string.Empty; // e.g. "LaunchPad", "Runway" (for remote occupancy tracking without blocking local spawns)
        public double Latitude;
        public double Longitude;
        public double Altitude;

        // Orbital Elements (OrbitalRails)
        public double SemiMajorAxis;
        public double Eccentricity;
        public double Inclination;
        public double LongitudeOfAscendingNode;
        public double ArgumentOfPeriapsis;
        public double MeanAnomalyAtEpoch;
        public double Epoch;

        // Physics Bubble Kinematics (Body-relative)
        public double PosX, PosY, PosZ;
        public double VelX, VelY, VelZ;
        public float RotX, RotY, RotZ, RotW;
        public float AngVelX, AngVelY, AngVelZ;

        // Vessel Telemetry & State
        public float MainThrottle;
        public int CurrentStage;
        public bool SasEnabled;
        public bool RcsEnabled;
        public bool GearDown;
        public bool LightsOn;
        public bool BrakesOn;
        public float LiquidFuelRatio;
        public float OxidizerRatio;
        public float ElectricChargeRatio;
        public float MonoPropellantRatio;
    }

    [Serializable]
    public class VesselDockMergePacket
    {
        public string SurvivingVesselId;
        public string AbsorbedVesselId;
        public int InitiatorPlayerId;
        public VesselProtoPacket MergedProto;
    }
}
