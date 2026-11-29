using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using KSPCoop.Shared;

namespace KSPCoop.Client
{
    /// <summary>
    /// Generic per-part resource synchronization.
    /// Every ~1 second it captures every PartResource on every part of the loaded
    /// authority vessels (skipping co-pilot controlled vessels), hashes each record and
    /// sends only the records that changed. Incoming records are applied in place to the
    /// live PartResource.amount, and for unloaded vessels to the ProtoPartResourceSnapshot,
    /// so any resource name (stock or mod) stays in step across the crew.
    ///
    /// This is deliberately independent of VesselStatePacket's four fuel ratios: that
    /// packet continues to work for coarse interpolation, while this stream carries exact
    /// per-part amounts for every resource type.
    /// </summary>
    public class ResourceSync
    {
        public const float PollIntervalSeconds = 1.0f;

        // Amounts within this many units are treated as identical to avoid float chatter.
        private const double AmountTolerance = 0.01;

        private readonly CoopNetworkClient _net;
        private readonly VesselSyncManager _vesselSync;

        private float _lastPollUnscaledTime = 0f;
        private bool _applyingRemote;

        // (vesselId|partFlightId|resourceName) -> last hash we sent / last hash present locally.
        private readonly Dictionary<string, string> _lastSentHash = new Dictionary<string, string>(StringComparer.Ordinal);

        public ResourceSync(CoopNetworkClient net, VesselSyncManager vesselSync)
        {
            _net = net;
            _vesselSync = vesselSync;
        }

        public void Reset()
        {
            _applyingRemote = false;
            _lastPollUnscaledTime = 0f;
            _lastSentHash.Clear();
        }

        private static string Key(string vesselId, uint partId, string resourceName)
        {
            return vesselId + "|" + partId.ToString() + "|" + (resourceName ?? string.Empty);
        }

        /// <summary>
        /// Called from CoopModMain.Update(). Captures and sends changed resource amounts on
        /// the local authority vessels. No-op unless connected and inside a career scene.
        /// </summary>
        public void Poll()
        {
            if (_net == null || !_net.IsConnected) return;
            if (_applyingRemote) return;
            if (HighLogic.LoadedScene != GameScenes.FLIGHT && HighLogic.LoadedScene != GameScenes.SPACECENTER
                && HighLogic.LoadedScene != GameScenes.TRACKSTATION && HighLogic.LoadedScene != GameScenes.EDITOR) return;
            if (HighLogic.CurrentGame == null || (HighLogic.CurrentGame.Mode != Game.Modes.CAREER && HighLogic.CurrentGame.Mode != Game.Modes.SANDBOX)) return;
            if (FlightGlobals.Vessels == null) return;

            float now = Time.unscaledTime;
            if (_lastPollUnscaledTime > 0f && now - _lastPollUnscaledTime < PollIntervalSeconds) return;
            _lastPollUnscaledTime = now;

            for (int i = 0; i < FlightGlobals.Vessels.Count; i++)
            {
                Vessel v = FlightGlobals.Vessels[i];
                if (v == null || v.state == Vessel.State.DEAD || v.parts == null || v.parts.Count == 0) continue;
                if (v.vesselType == VesselType.Debris || v.vesselType == VesselType.Flag
                    || v.vesselType == VesselType.SpaceObject) continue;

                string vid = v.id.ToString();
                if (_vesselSync != null && !_vesselSync.HasAuthority(vid)) continue;
                if (_vesselSync != null && _vesselSync.IsActingAsCoPilotOn(vid)) continue;

                CaptureAndSend(vid, v);
            }
        }

        private void CaptureAndSend(string vesselId, Vessel v)
        {
            List<ResourceAmountRecord> records = CaptureVessel(v);
            if (records.Count == 0) return;

            List<ResourceAmountRecord> changed = null;
            for (int i = 0; i < records.Count; i++)
            {
                ResourceAmountRecord r = records[i];
                string key = Key(vesselId, r.PartFlightId, r.ResourceName);
                if (!_lastSentHash.TryGetValue(key, out string prev) || !string.Equals(prev, r.DataHash, StringComparison.Ordinal))
                {
                    if (changed == null) changed = new List<ResourceAmountRecord>();
                    changed.Add(r);
                }
            }
            if (changed == null) return;

            // Record what we are about to send so a relayed echo is treated as already-known.
            for (int i = 0; i < changed.Count; i++)
            {
                ResourceAmountRecord r = changed[i];
                _lastSentHash[Key(vesselId, r.PartFlightId, r.ResourceName)] = r.DataHash;
            }

            var pkt = new VesselResourceDataPacket
            {
                VesselId = vesselId,
                SourcePlayerId = _net.LocalPlayerId,
                Records = changed
            };
            _net.Send(PacketSerializer.SerializeVesselResourceData(pkt));
            CoopDiagnostics.Info("Resources", _net.LocalPlayerId, vesselId, $"Sent {changed.Count} changed resource record(s).");
        }

        /// <summary>
        /// Builds the current per-part resource records for a loaded vessel.
        /// All resource names are collected, not just LiquidFuel/Oxidizer/EC/MonoPropellant.
        /// </summary>
        public static List<ResourceAmountRecord> CaptureVessel(Vessel v)
        {
            var result = new List<ResourceAmountRecord>();
            if (v?.parts == null) return result;

            for (int pi = 0; pi < v.parts.Count; pi++)
            {
                Part p = v.parts[pi];
                if (p?.Resources == null) continue;
                for (int ri = 0; ri < p.Resources.Count; ri++)
                {
                    PartResource res = p.Resources[ri];
                    if (res?.info == null) continue;
                    string name = res.info.name;
                    if (string.IsNullOrEmpty(name)) continue;

                    double amount = res.amount;
                    double maxAmount = res.maxAmount;
                    result.Add(new ResourceAmountRecord
                    {
                        PartFlightId = p.flightID,
                        ResourceName = name,
                        Amount = amount,
                        MaxAmount = maxAmount,
                        DataHash = PacketSerializer.ComputeResourceHash(p.flightID, name, amount, maxAmount)
                    });
                }
            }
            return result;
        }

        /// <summary>
        /// Applies a received VesselResourceData packet to the local universe. Loaded vessels
        /// get their live PartResource.amount updated; unloaded vessels get their
        /// ProtoPartResourceSnapshot.amount updated so the change survives until they load.
        /// Safe to call from the main-thread packet dispatcher.
        /// </summary>
        public void HandleRemotePacket(VesselResourceDataPacket pkt)
        {
            if (pkt == null || string.IsNullOrEmpty(pkt.VesselId)) return;
            if (_net != null && pkt.SourcePlayerId != 0 && pkt.SourcePlayerId == _net.LocalPlayerId) return;
            if (FlightGlobals.Vessels == null) return;

            Vessel v = null;
            for (int i = 0; i < FlightGlobals.Vessels.Count; i++)
            {
                Vessel cand = FlightGlobals.Vessels[i];
                if (cand != null && cand.id.ToString() == pkt.VesselId) { v = cand; break; }
            }
            if (v == null) return;

            _applyingRemote = true;
            try
            {
                var records = pkt.Records ?? new List<ResourceAmountRecord>();
                if (v.loaded && v.parts != null && v.parts.Count > 0)
                {
                    for (int i = 0; i < records.Count; i++)
                        ApplyToLoadedVessel(pkt.VesselId, v, records[i]);
                }

                if (v.protoVessel?.protoPartSnapshots != null)
                {
                    for (int i = 0; i < records.Count; i++)
                        ApplyToProtoSnapshot(pkt.VesselId, v, records[i]);
                }
            }
            finally
            {
                _applyingRemote = false;
            }
        }

        private void ApplyToLoadedVessel(string vesselId, Vessel v, ResourceAmountRecord rec)
        {
            if (rec == null || string.IsNullOrEmpty(rec.ResourceName)) return;
            Part part = FindPartByFlightId(v, rec.PartFlightId);
            if (part?.Resources == null) return;

            for (int r = 0; r < part.Resources.Count; r++)
            {
                PartResource res = part.Resources[r];
                if (res?.info == null || !string.Equals(res.info.name, rec.ResourceName, StringComparison.Ordinal)) continue;

                string key = Key(vesselId, rec.PartFlightId, rec.ResourceName);
                string localHash = PacketSerializer.ComputeResourceHash(rec.PartFlightId, rec.ResourceName, res.amount, res.maxAmount);
                if (!string.IsNullOrEmpty(rec.DataHash) && string.Equals(rec.DataHash, localHash, StringComparison.Ordinal))
                {
                    _lastSentHash[key] = rec.DataHash;
                    continue;
                }

                if (Math.Abs(res.maxAmount - rec.MaxAmount) > AmountTolerance)
                    res.maxAmount = rec.MaxAmount;
                double clamped = Math.Max(0.0, Math.Min(rec.Amount, res.maxAmount));
                res.amount = clamped;

                _lastSentHash[key] = PacketSerializer.ComputeResourceHash(rec.PartFlightId, rec.ResourceName, res.amount, res.maxAmount);
            }
        }

        private void ApplyToProtoSnapshot(string vesselId, Vessel v, ResourceAmountRecord rec)
        {
            if (rec == null || string.IsNullOrEmpty(rec.ResourceName)) return;
            var parts = v.protoVessel.protoPartSnapshots;
            for (int i = 0; i < parts.Count; i++)
            {
                ProtoPartSnapshot pps = parts[i];
                if (pps == null || pps.flightID != rec.PartFlightId || pps.resources == null) continue;

                for (int r = 0; r < pps.resources.Count; r++)
                {
                    ProtoPartResourceSnapshot pres = pps.resources[r];
                    if (pres == null || !string.Equals(pres.resourceName, rec.ResourceName, StringComparison.Ordinal)) continue;

                    string key = Key(vesselId, rec.PartFlightId, rec.ResourceName);
                    double localHashAmount = pres.amount;
                    double localMax = pres.maxAmount;
                    string localHash = PacketSerializer.ComputeResourceHash(rec.PartFlightId, rec.ResourceName, localHashAmount, localMax);
                    if (!string.IsNullOrEmpty(rec.DataHash) && string.Equals(rec.DataHash, localHash, StringComparison.Ordinal))
                    {
                        _lastSentHash[key] = rec.DataHash;
                        continue;
                    }

                    if (Math.Abs(pres.maxAmount - rec.MaxAmount) > AmountTolerance)
                        pres.maxAmount = rec.MaxAmount;
                    pres.amount = Math.Max(0.0, Math.Min(rec.Amount, pres.maxAmount));
                    _lastSentHash[key] = PacketSerializer.ComputeResourceHash(rec.PartFlightId, rec.ResourceName, pres.amount, pres.maxAmount);
                }
            }
        }

        private static Part FindPartByFlightId(Vessel v, uint flightId)
        {
            if (v?.parts == null) return null;
            for (int i = 0; i < v.parts.Count; i++)
            {
                Part p = v.parts[i];
                if (p != null && p.flightID == flightId) return p;
            }
            return null;
        }
    }
}

