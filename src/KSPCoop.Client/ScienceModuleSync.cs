using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;
using KSPCoop.Shared;

namespace KSPCoop.Client
{
    /// <summary>
    /// Per-vessel science synchronization for scixce modules (ModuleScienceExperiment and
    /// ModuleScienceLab). Every ~2 seconds it captures the loaded vessels that carry science
    /// modules, hashes the serialized ScienceData, and only sends records that changed.
    /// Incoming records are applied in place to the matching vessel/part/module.
    ///
    /// Only the vessel's control owner broadcasts; the server relays to the other clients and
    /// keeps the latest state per vessel so late joiners catch up after the handshake.
    /// </summary>
    public class ScienceModuleSync
    {
        public const float PollIntervalSeconds = 2.0f;

        private readonly CoopNetworkClient _net;
        private readonly VesselSyncManager _vesselSync;

        private float _lastPollUnscaledTime = 0f;
        private bool _applyingRemote;

        // (vesselId|partFlightId|moduleIndex) -> last hash we sent / last hash present locally.
        private readonly Dictionary<string, string> _lastSentHash = new Dictionary<string, string>(StringComparer.Ordinal);
        // Vessel aggregate hash -> used to skip work when nothing relevant changed on a vessel.
        private readonly Dictionary<string, string> _lastVesselHash = new Dictionary<string, string>(StringComparer.Ordinal);

        // Cached reflection members (fields are non-public or KSPField-decorated in KSP).
        private static readonly FieldInfo _mseExperimentDataField = typeof(ModuleScienceExperiment).GetField(
            "experimentData",
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        private static readonly FieldInfo _labExperimentDataField = typeof(ModuleScienceLab).GetField(
            "ExperimentData",
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        private static readonly FieldInfo _labDataStoredField = typeof(ModuleScienceLab).GetField(
            "dataStored",
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        private static readonly FieldInfo _labStoredScienceField = typeof(ModuleScienceLab).GetField(
            "storedScience",
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        public ScienceModuleSync(CoopNetworkClient net, VesselSyncManager vesselSync)
        {
            _net = net;
            _vesselSync = vesselSync;
        }

        public void Reset()
        {
            _applyingRemote = false;
            _lastPollUnscaledTime = 0f;
            _lastSentHash.Clear();
            _lastVesselHash.Clear();
        }

        private static string Key(string vesselId, uint partId, int moduleIndex)
        {
            return vesselId + "|" + partId.ToString() + "|" + moduleIndex.ToString();
        }

        /// <summary>
        /// Called from CoopModMain.Update(). Captures and sends changed science data on the
        /// local authority vessels. No-op unless connected and inside a career scene.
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
                    || v.vesselType == VesselType.SpaceObject || v.vesselType == VesselType.EVA) continue;

                string vid = v.id.ToString();
                if (_vesselSync != null && !_vesselSync.HasAuthority(vid)) continue;
                if (_vesselSync != null && _vesselSync.IsActingAsCoPilotOn(vid)) continue;

                CaptureAndSend(vid, v);
            }
        }

        private void CaptureAndSend(string vesselId, Vessel v)
        {
            List<ScienceModuleRecord> records = CaptureVessel(v);
            if (records.Count == 0) return;

            var changed = new List<ScienceModuleRecord>();
            var aggregate = new StringBuilder(64);
            for (int i = 0; i < records.Count; i++)
            {
                ScienceModuleRecord r = records[i];
                string key = Key(vesselId, r.PartFlightId, r.ModuleIndex);
                aggregate.Append(key).Append('=').Append(r.DataHash).Append(';');
                if (!_lastSentHash.TryGetValue(key, out string prev) || !string.Equals(prev, r.DataHash, StringComparison.Ordinal))
                {
                    changed.Add(r);
                }
            }

            string aggHash = aggregate.ToString();
            if (changed.Count == 0)
            {
                _lastVesselHash[vesselId] = aggHash;
                return;
            }

            // Record what we are about to send so a relayed echo is treated as already-known.
            for (int i = 0; i < records.Count; i++)
            {
                ScienceModuleRecord r = records[i];
                _lastSentHash[Key(vesselId, r.PartFlightId, r.ModuleIndex)] = r.DataHash;
            }
            _lastVesselHash[vesselId] = aggHash;

            var pkt = new VesselScienceDataPacket
            {
                VesselId = vesselId,
                SourcePlayerId = _net.LocalPlayerId,
                Records = changed
            };
            _net.Send(PacketSerializer.SerializeVesselScienceData(pkt));
            CoopDiagnostics.Info("Science", _net.LocalPlayerId, vesselId, $"Sent {changed.Count} changed science module record(s).");
        }

        /// <summary>
        /// Builds the current science-module records for a loaded vessel.
        /// </summary>
        public static List<ScienceModuleRecord> CaptureVessel(Vessel v)
        {
            var result = new List<ScienceModuleRecord>();
            if (v?.parts == null) return result;

            for (int pi = 0; pi < v.parts.Count; pi++)
            {
                Part p = v.parts[pi];
                if (p?.Modules == null) continue;
                for (int mi = 0; mi < p.Modules.Count; mi++)
                {
                    PartModule mod = p.Modules[mi];
                    if (mod == null) continue;

                    if (mod is ModuleScienceExperiment mse)
                    {
                        var rec = CaptureExperiment(mse);
                        if (rec != null)
                        {
                            rec.PartFlightId = p.flightID;
                            rec.ModuleIndex = mi;
                            result.Add(rec);
                        }
                    }
                    else if (mod is ModuleScienceLab lab)
                    {
                        var rec = CaptureLab(lab);
                        if (rec != null)
                        {
                            rec.PartFlightId = p.flightID;
                            rec.ModuleIndex = mi;
                            result.Add(rec);
                        }
                    }
                }
            }
            return result;
        }

        private static ScienceModuleRecord CaptureExperiment(ModuleScienceExperiment mse)
        {
            var nodes = new List<string>();
            try
            {
                ScienceData[] data = mse.GetData();
                if (data != null)
                {
                    for (int i = 0; i < data.Length; i++)
                    {
                        if (data[i] == null) continue;
                        string text = SerializeScienceData(data[i]);
                        if (text != null) nodes.Add(text);
                    }
                }
            }
            catch { return null; }

            var rec = new ScienceModuleRecord
            {
                Kind = ScienceModuleKind.ModuleScienceExperiment,
                ScienceDataNodes = nodes
            };
            rec.DataHash = PacketSerializer.ComputeScienceDataHash(rec.Kind, nodes);
            return rec;
        }

        private static ScienceModuleRecord CaptureLab(ModuleScienceLab lab)
        {
            var nodes = new List<string>();
            float dataStored = 0f;
            float storedScience = 0f;
            try
            {
                var list = _labExperimentDataField?.GetValue(lab) as List<ScienceData>;
                if (list != null)
                {
                    for (int i = 0; i < list.Count; i++)
                    {
                        string text = SerializeScienceData(list[i]);
                        if (text != null) nodes.Add(text);
                    }
                }
                if (_labDataStoredField != null) dataStored = (float)_labDataStoredField.GetValue(lab);
                if (_labStoredScienceField != null) storedScience = (float)_labStoredScienceField.GetValue(lab);
            }
            catch { return null; }

            var rec = new ScienceModuleRecord
            {
                Kind = ScienceModuleKind.ModuleScienceLab,
                ScienceDataNodes = nodes,
                DataStored = dataStored,
                StoredScience = storedScience
            };
            rec.DataHash = PacketSerializer.ComputeScienceDataHash(rec.Kind, nodes, dataStored, storedScience, true);
            return rec;
        }

        private static string SerializeScienceData(ScienceData data)
        {
            if (data == null) return null;
            try
            {
                var node = new ConfigNode("ScienceData");
                data.Save(node);
                return node.ToString();
            }
            catch { return null; }
        }

        private static ScienceData LoadScienceData(string nodeText)
        {
            if (string.IsNullOrEmpty(nodeText)) return null;
            try
            {
                var node = ConfigNode.Parse(nodeText);
                if (node == null) return null;
                if (node.name != "ScienceData" && string.IsNullOrEmpty(node.GetValue("id")))
                {
                    var inner = node.GetNode("ScienceData");
                    if (inner != null) node = inner;
                }
                var sd = new ScienceData(0f, 0f, 0f, 0f, string.Empty, string.Empty, false, 0u, string.Empty);
                sd.Load(node);
                return sd;
            }
            catch { return null; }
        }

        /// <summary>
        /// Applies a received VesselScienceData packet to the local scene. Safe to call from
        /// the main thread packet dispatcher; unloaded vessels are ignored (the server re-sends
        /// the stored state when the client enters the scene).
        /// </summary>
        public void HandleRemotePacket(VesselScienceDataPacket pkt)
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
            if (v == null || v.parts == null) return;

            _applyingRemote = true;
            try
            {
                var records = pkt.Records ?? new List<ScienceModuleRecord>();
                for (int i = 0; i < records.Count; i++)
                {
                    ScienceModuleRecord rec = records[i];
                    if (rec == null) continue;
                    ApplyRecord(pkt.VesselId, v, rec);
                }
            }
            finally
            {
                _applyingRemote = false;
            }
        }

        private void ApplyRecord(string vesselId, Vessel v, ScienceModuleRecord rec)
        {
            Part part = FindPartByFlightId(v, rec.PartFlightId);
            if (part?.Modules == null || rec.ModuleIndex < 0 || rec.ModuleIndex >= part.Modules.Count) return;
            PartModule mod = part.Modules[rec.ModuleIndex];
            if (mod == null) return;

            string key = Key(vesselId, rec.PartFlightId, rec.ModuleIndex);
            string localHash = ComputeLocalHash(mod);

            // Echo / already-in-sync guard: if the incoming hash equals what we currently hold,
            // there is nothing to apply and re-sending would create a loop.
            if (!string.IsNullOrEmpty(rec.DataHash) && string.Equals(rec.DataHash, localHash, StringComparison.Ordinal))
            {
                _lastSentHash[key] = rec.DataHash;
                return;
            }

            bool applied = false;
            if (rec.Kind == ScienceModuleKind.ModuleScienceExperiment && mod is ModuleScienceExperiment mse)
            {
                applied = ApplyExperiment(mse, rec);
            }
            else if (rec.Kind == ScienceModuleKind.ModuleScienceLab && mod is ModuleScienceLab lab)
            {
                applied = ApplyLab(lab, rec);
            }

            if (applied)
            {
                // Remember the applied hash so the next poll does not bounce it back.
                string newHash = ComputeLocalHash(mod);
                _lastSentHash[key] = newHash;
                try { MonoUtilities.RefreshPartContextWindow(part); } catch { }
            }
        }

        private static bool ApplyExperiment(ModuleScienceExperiment mse, ScienceModuleRecord rec)
        {
            try
            {
                ScienceData first = null;
                var nodes = rec.ScienceDataNodes;
                for (int i = 0; i < nodes.Count; i++)
                {
                    ScienceData sd = LoadScienceData(nodes[i]);
                    if (sd != null) { first = sd; break; }
                }
                if (_mseExperimentDataField != null)
                    _mseExperimentDataField.SetValue(mse, first);
                return true;
            }
            catch (Exception ex)
            {
                CoopDiagnostics.Warn("Science", 0, null, $"Apply experiment failed: {ex.Message}");
                return false;
            }
        }

        private static bool ApplyLab(ModuleScienceLab lab, ScienceModuleRecord rec)
        {
            try
            {
                if (_labExperimentDataField != null)
                {
                    var list = new List<ScienceData>(rec.ScienceDataNodes?.Count ?? 0);
                    if (rec.ScienceDataNodes != null)
                    {
                        for (int i = 0; i < rec.ScienceDataNodes.Count; i++)
                        {
                            ScienceData data = LoadScienceData(rec.ScienceDataNodes[i]);
                            if (data != null) list.Add(data);
                        }
                    }
                    _labExperimentDataField.SetValue(lab, list);
                }
                if (_labDataStoredField != null) _labDataStoredField.SetValue(lab, rec.DataStored);
                if (_labStoredScienceField != null) _labStoredScienceField.SetValue(lab, rec.StoredScience);
                return true;
            }
            catch (Exception ex)
            {
                CoopDiagnostics.Warn("Science", 0, null, $"Apply lab failed: {ex.Message}");
                return false;
            }
        }

        private static string ComputeLocalHash(PartModule mod)
        {
            try
            {
                if (mod is ModuleScienceExperiment mse)
                {
                    var rec = CaptureExperiment(mse);
                    return rec?.DataHash ?? string.Empty;
                }
                if (mod is ModuleScienceLab lab)
                {
                    var rec = CaptureLab(lab);
                    return rec?.DataHash ?? string.Empty;
                }
            }
            catch { }
            return string.Empty;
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

