using System;
using System.Collections.Generic;
using System.Reflection;
using Contracts;
using KSPCoop.Shared;
using UnityEngine;

namespace KSPCoop.Client
{
    /// <summary>
    /// Synchronizes Career Mode progression: Funds, Science, TechTree, Reputation,
    /// Contracts, Facilities, and KerbalRoster.
    /// </summary>
    public class CareerSyncManager
    {
        private readonly CoopNetworkClient _net;
        private bool _applyingRemote;
        private bool _isSceneTransitioning;
        private long _currentRevision = 1;
        private double _lastTrackedFunds;
        private float _lastTrackedScience;
        private float _lastTrackedReputation;
        private readonly Dictionary<string, float> _lastTrackedFacilities = new Dictionary<string, float>();
        private readonly Dictionary<string, float> _pendingFacilityLevels = new Dictionary<string, float>();
        private readonly HashSet<string> _lastTrackedTechs = new HashSet<string>();
        private readonly Dictionary<string, string> _lastTrackedContractStates = new Dictionary<string, string>();
        private readonly Dictionary<string, string> _lastTrackedContractNodes = new Dictionary<string, string>();
        private float _nextContractProgressCheckAt;
        private bool _contractArchiveFlushPending;
        private static MethodInfo _updateContractsMethod;
        private static bool _updateContractsMethodSearched;
        private static readonly MethodInfo _parameterSetComplete = typeof(ContractParameter).GetMethod(
            "SetComplete", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private static readonly MethodInfo _parameterSetFailed = typeof(ContractParameter).GetMethod(
            "SetFailed", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private string _lastTrackedKerbalHash = string.Empty;
        private float _lastRosterBroadcastAt;
        private readonly HashSet<string> _completedMilestones = new HashSet<string>();
        private float _lastChecksumLogAt;
        private bool _editorCrewSanitizePending;
        private float _editorCrewSanitizeAt;
        private bool _editorCrewSanitizing;

        public long CurrentRevision => _currentRevision;

        public CareerSyncManager(CoopNetworkClient net)
        {
            _net = net;
        }

        public void RegisterHooks()
        {
            GameEvents.OnFundsChanged.Add(OnFundsChanged);
            GameEvents.OnScienceChanged.Add(OnScienceChanged);
            GameEvents.OnTechnologyResearched.Add(OnTechnologyResearched);
            GameEvents.OnReputationChanged.Add(OnReputationChanged);
            GameEvents.Contract.onAccepted.Add(OnContractAccepted);
            GameEvents.Contract.onCompleted.Add(OnContractCompleted);
            GameEvents.Contract.onFailed.Add(OnContractFailed);
            GameEvents.Contract.onCancelled.Add(OnContractCancelled);
            GameEvents.OnKSCFacilityUpgraded.Add(OnFacilityUpgraded);
            GameEvents.onKerbalAdded.Add(OnKerbalChanged);
            GameEvents.onKerbalRemoved.Add(OnKerbalChanged);
            GameEvents.onKerbalStatusChanged.Add(OnKerbalStatusChanged);
            GameEvents.onKerbalTypeChanged.Add(OnKerbalTypeChanged);
            GameEvents.onKerbalLevelUp.Add(OnKerbalChanged);
            GameEvents.onEditorStarted.Add(OnEditorRefreshCrew);
            GameEvents.onEditorScreenChange.Add(OnEditorScreenChange);
            GameEvents.onEditorShipCrewModified.Add(OnEditorCrewModified);
            GameEvents.onGameSceneLoadRequested.Add(OnSceneLoadRequested);
            GameEvents.onLevelWasLoadedGUIReady.Add(OnLevelLoaded);
            GameEvents.OnProgressComplete.Add(OnProgressComplete);
            GameEvents.OnScienceRecieved.Add(OnScienceReceived);

            RefreshTrackedBaselines();
        }

        public void UnregisterHooks()
        {
            GameEvents.OnFundsChanged.Remove(OnFundsChanged);
            GameEvents.OnScienceChanged.Remove(OnScienceChanged);
            GameEvents.OnTechnologyResearched.Remove(OnTechnologyResearched);
            GameEvents.OnReputationChanged.Remove(OnReputationChanged);
            GameEvents.Contract.onAccepted.Remove(OnContractAccepted);
            GameEvents.Contract.onCompleted.Remove(OnContractCompleted);
            GameEvents.Contract.onFailed.Remove(OnContractFailed);
            GameEvents.Contract.onCancelled.Remove(OnContractCancelled);
            GameEvents.OnKSCFacilityUpgraded.Remove(OnFacilityUpgraded);
            GameEvents.onKerbalAdded.Remove(OnKerbalChanged);
            GameEvents.onKerbalRemoved.Remove(OnKerbalChanged);
            GameEvents.onKerbalStatusChanged.Remove(OnKerbalStatusChanged);
            GameEvents.onKerbalTypeChanged.Remove(OnKerbalTypeChanged);
            GameEvents.onKerbalLevelUp.Remove(OnKerbalChanged);
            GameEvents.onEditorStarted.Remove(OnEditorRefreshCrew);
            GameEvents.onEditorScreenChange.Remove(OnEditorScreenChange);
            GameEvents.onEditorShipCrewModified.Remove(OnEditorCrewModified);
            GameEvents.onGameSceneLoadRequested.Remove(OnSceneLoadRequested);
            GameEvents.onLevelWasLoadedGUIReady.Remove(OnLevelLoaded);
            GameEvents.OnProgressComplete.Remove(OnProgressComplete);
            GameEvents.OnScienceRecieved.Remove(OnScienceReceived);
        }

        private void OnSceneLoadRequested(GameScenes scene)
        {
            _isSceneTransitioning = true;
        }

        private void OnLevelLoaded(GameScenes scene)
        {
            _isSceneTransitioning = false;
            RefreshTrackedBaselines();
            if (HighLogic.LoadedSceneIsEditor)
            {
                RequestEditorCrewSanitize();
            }
        }

        private void OnEditorRefreshCrew()
        {
            RequestEditorCrewSanitize();
        }

        private void OnEditorScreenChange(EditorScreen screen)
        {
            if (screen == EditorScreen.Crew)
                RequestEditorCrewSanitize();
        }

        private void OnEditorCrewModified(VesselCrewManifest manifest)
        {
            RequestEditorCrewSanitize();
        }

        // CrewAssignmentDialog.RefreshCrewLists fires onCrewDialogChange and mutates the
        // editor manifest. Calling it directly from onEditorShipCrewModified / screen-change
        // callbacks re-enters KSP's editor UI and was crashing the game on the Crew tab.
        // All sanitation is therefore deferred to the next frame and guarded.
        private void RequestEditorCrewSanitize()
        {
            if (!HighLogic.LoadedSceneIsEditor) return;
            _editorCrewSanitizePending = true;
            _editorCrewSanitizeAt = Time.unscaledTime + 0.05f;
        }

        public void Update()
        {
            if (_contractArchiveFlushPending) FlushCompletedContracts();

            if (!_applyingRemote && !_isSceneTransitioning && _net.IsConnected &&
                Time.unscaledTime >= _nextContractProgressCheckAt)
            {
                _nextContractProgressCheckAt = Time.unscaledTime + 1f;
                BroadcastContractProgress();
            }

            if (!_editorCrewSanitizePending) return;
            if (HighLogic.LoadedSceneIsEditor == false)
            {
                _editorCrewSanitizePending = false;
                return;
            }
            if (Time.unscaledTime < _editorCrewSanitizeAt) return;
            _editorCrewSanitizePending = false;
            StripUnavailableCrewFromEditorDialog();
        }

        public void ResetSessionState()
        {
            _applyingRemote = false;
            _isSceneTransitioning = false;
            _currentRevision = 1;
            _pendingFacilityLevels.Clear();
            _lastTrackedFacilities.Clear();
            _lastTrackedTechs.Clear();
            _lastTrackedContractStates.Clear();
            _lastTrackedContractNodes.Clear();
            _nextContractProgressCheckAt = 0f;
            _contractArchiveFlushPending = false;
            _completedMilestones.Clear();
            _lastTrackedKerbalHash = string.Empty;
        }

        public void RefreshTrackedBaselines()
        {
            if (Funding.Instance != null) _lastTrackedFunds = Funding.Instance.Funds;
            if (ResearchAndDevelopment.Instance != null) _lastTrackedScience = ResearchAndDevelopment.Instance.Science;
            if (Reputation.Instance != null) _lastTrackedReputation = Reputation.Instance.reputation;

            if (ScenarioUpgradeableFacilities.protoUpgradeables != null)
            {
                if (_pendingFacilityLevels.Count > 0)
                {
                    _applyingRemote = true;
                    try
                    {
                        var pending = new Dictionary<string, float>(_pendingFacilityLevels);
                        _pendingFacilityLevels.Clear();
                        foreach (var kv in pending)
                            ApplyFacilityLevelLocally(kv.Key, kv.Value);
                    }
                    finally { _applyingRemote = false; }
                }

                foreach (var kv in ScenarioUpgradeableFacilities.protoUpgradeables)
                {
                    if (kv.Value != null)
                        _lastTrackedFacilities[kv.Key] = kv.Value.GetLevel();
                }
            }

            ProcessPendingTechUnlocks();

            _lastTrackedTechs.Clear();
            foreach (string tId in CollectUnlockedTechIds())
                _lastTrackedTechs.Add(tId);

            _lastTrackedContractStates.Clear();
            _lastTrackedContractNodes.Clear();
            if (ContractSystem.Instance?.Contracts != null)
            {
                foreach (Contract c in ContractSystem.Instance.Contracts)
                {
                    if (c == null) continue;
                    string cid = c.ContractGuid.ToString();
                    _lastTrackedContractStates[cid] = c.ContractState.ToString();
                    if (c.ContractState == Contract.State.Active)
                    {
                        var node = new ConfigNode("CONTRACT");
                        c.Save(node);
                        _lastTrackedContractNodes[cid] = node.ToString();
                    }
                }
            }

            _lastTrackedKerbalHash = ComputeKerbalRosterHash(CaptureKerbalRecords());
        }

        private static List<string> CollectUnlockedTechIds()
        {
            var ids = new List<string>();
            var seen = new HashSet<string>();
            if (ResearchAndDevelopment.Instance != null)
            {
                try
                {
                    var fi = typeof(ResearchAndDevelopment).GetField("protoTechNodes", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
                    if (fi != null && fi.GetValue(ResearchAndDevelopment.Instance) is Dictionary<string, ProtoTechNode> dict)
                    {
                        foreach (var kv in dict)
                        {
                            if (kv.Value != null && kv.Value.state == RDTech.State.Available && seen.Add(kv.Key))
                                ids.Add(kv.Key);
                        }
                    }
                }
                catch { }

                if (AssetBase.RnDTechTree != null)
                {
                    foreach (var proto in AssetBase.RnDTechTree.GetTreeTechs())
                    {
                        if (proto != null && ResearchAndDevelopment.GetTechnologyState(proto.techID) == RDTech.State.Available && seen.Add(proto.techID))
                            ids.Add(proto.techID);
                    }
                }
            }
            return ids;
        }

        private static string ComputeKerbalRosterHash(List<KerbalRecord> list)
        {
            if (list == null || list.Count == 0) return string.Empty;
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < list.Count; i++)
            {
                var k = list[i];
                sb.Append(k.Name).Append('|').Append(k.Trait).Append('|').Append(k.RosterStatus).Append('|').Append(k.Experience).Append('|').Append(k.ExperiencePoints).Append(';');
            }
            return sb.ToString();
        }

        /// <summary>
        /// Polls career state every ~1s so Alt+F12 debug cheats (Research All Techs, +Funds, +Science,
        /// +Reputation, Upgrade Facilities, Complete Contracts, Crew Cheats) sync cleanly across all players.
        /// </summary>
        public void PollForDirectOrCheatChanges()
        {
            if (_applyingRemote || _isSceneTransitioning || !_net.IsConnected) return;

            if (Funding.Instance != null)
            {
                double curFunds = Funding.Instance.Funds;
                double diff = curFunds - _lastTrackedFunds;
                if (Math.Abs(diff) > 0.01)
                {
                    _lastTrackedFunds = curFunds;
                    _net.Send(PacketSerializer.SerializeCareerDelta(new CareerDeltaPacket
                    {
                        BaseRevision = _currentRevision,
                        DeltaType = CareerDeltaType.FundsChanged,
                        NumericDelta = diff
                    }));
                }
            }

            if (ResearchAndDevelopment.Instance != null)
            {
                float curSci = ResearchAndDevelopment.Instance.Science;
                float sDiff = curSci - _lastTrackedScience;
                if (Math.Abs(sDiff) > 0.001f)
                {
                    _lastTrackedScience = curSci;
                    _net.Send(PacketSerializer.SerializeCareerDelta(new CareerDeltaPacket
                    {
                        BaseRevision = _currentRevision,
                        DeltaType = CareerDeltaType.ScienceChanged,
                        NumericDelta = sDiff
                    }));
                }

                List<string> unlocked = CollectUnlockedTechIds();
                for (int i = 0; i < unlocked.Count; i++)
                {
                    string techId = unlocked[i];
                    if (_lastTrackedTechs.Add(techId))
                    {
                        _net.Send(PacketSerializer.SerializeCareerDelta(new CareerDeltaPacket
                        {
                            BaseRevision = _currentRevision,
                            DeltaType = CareerDeltaType.TechResearched,
                            StringKey = techId
                        }));
                    }
                }
            }

            if (Reputation.Instance != null)
            {
                float curRep = Reputation.Instance.reputation;
                float rDiff = curRep - _lastTrackedReputation;
                if (Math.Abs(rDiff) > 0.001f)
                {
                    _lastTrackedReputation = curRep;
                    _net.Send(PacketSerializer.SerializeCareerDelta(new CareerDeltaPacket
                    {
                        BaseRevision = _currentRevision,
                        DeltaType = CareerDeltaType.ReputationChanged,
                        NumericDelta = rDiff
                    }));
                }
            }

            if (ScenarioUpgradeableFacilities.protoUpgradeables != null)
            {
                foreach (var kv in ScenarioUpgradeableFacilities.protoUpgradeables)
                {
                    if (kv.Value == null) continue;
                    float curLvl = kv.Value.GetLevel();
                    if (_lastTrackedFacilities.TryGetValue(kv.Key, out float prevLvl) && Math.Abs(curLvl - prevLvl) >= 0.01f)
                    {
                        _lastTrackedFacilities[kv.Key] = curLvl;
                        _net.Send(PacketSerializer.SerializeCareerDelta(new CareerDeltaPacket
                        {
                            BaseRevision = _currentRevision,
                            DeltaType = CareerDeltaType.FacilityUpgraded,
                            StringKey = kv.Key,
                            NumericDelta = curLvl
                        }));
                    }
                }
            }

            if (ContractSystem.Instance?.Contracts != null)
            {
                foreach (Contract c in ContractSystem.Instance.Contracts)
                {
                    if (c == null) continue;
                    string cid = c.ContractGuid.ToString();
                    string st = c.ContractState.ToString();
                    if (!_lastTrackedContractStates.TryGetValue(cid, out string prevSt) || prevSt != st)
                    {
                        _lastTrackedContractStates[cid] = st;
                        if (c.ContractState == Contract.State.Active)
                            SendContractDelta(c, CareerDeltaType.ContractAccepted);
                        else if (c.ContractState == Contract.State.Completed)
                        {
                            _contractArchiveFlushPending = true;
                            SendContractDelta(c, CareerDeltaType.ContractCompleted);
                        }
                        else if (c.ContractState == Contract.State.Failed || c.ContractState == Contract.State.Cancelled)
                            SendContractDelta(c, CareerDeltaType.ContractFailedOrCancelled);
                    }
                }
            }

            string kHash = ComputeKerbalRosterHash(CaptureKerbalRecords());
            if (!string.Equals(kHash, _lastTrackedKerbalHash, StringComparison.Ordinal))
            {
                _lastTrackedKerbalHash = kHash;
                BroadcastKerbalRoster();
            }

            // Cheat menus can change experience without firing a KSP event and sometimes
            // without changing the hash we track. Re-send the roster periodically so a
            // friend always receives the new XP and level within a couple of seconds.
            if (Time.unscaledTime - _lastRosterBroadcastAt > 2f)
            {
                _lastRosterBroadcastAt = Time.unscaledTime;
                BroadcastKerbalRoster();
            }
        }

        private readonly HashSet<string> _pendingTechUnlocks = new HashSet<string>();

        public void ProcessPendingTechUnlocks()
        {
            if (ResearchAndDevelopment.Instance == null || _pendingTechUnlocks.Count == 0) return;
            var toProcess = new List<string>(_pendingTechUnlocks);
            _pendingTechUnlocks.Clear();
            foreach (var t in toProcess)
            {
                UnlockTechLocally(t);
            }
        }

        public CareerStateSnapshot CaptureLocalSnapshot()
        {
            var snap = new CareerStateSnapshot
            {
                Revision = _currentRevision,
                Funds = Funding.Instance != null ? Funding.Instance.Funds : 0,
                Science = ResearchAndDevelopment.Instance != null ? ResearchAndDevelopment.Instance.Science : 0,
                Reputation = Reputation.Instance != null ? Reputation.Instance.reputation : 0
            };

            if (ResearchAndDevelopment.Instance != null)
            {
                try
                {
                    var fi = typeof(ResearchAndDevelopment).GetField("protoTechNodes", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
                    if (fi != null && fi.GetValue(ResearchAndDevelopment.Instance) is Dictionary<string, ProtoTechNode> dict)
                    {
                        foreach (var kv in dict)
                        {
                            if (kv.Value != null && kv.Value.state == RDTech.State.Available)
                                snap.UnlockedTechIds.Add(kv.Key);
                        }
                    }
                }
                catch { }

                if (AssetBase.RnDTechTree != null)
                {
                    foreach (var proto in AssetBase.RnDTechTree.GetTreeTechs())
                    {
                        if (ResearchAndDevelopment.GetTechnologyState(proto.techID) == RDTech.State.Available)
                            snap.UnlockedTechIds.Add(proto.techID);
                    }
                }
            }

            if (ScenarioUpgradeableFacilities.protoUpgradeables != null)
            {
                foreach (var kv in ScenarioUpgradeableFacilities.protoUpgradeables)
                {
                    snap.FacilityLevels[kv.Key] = kv.Value.GetLevel();
                }
            }

            if (ContractSystem.Instance != null)
            {
                foreach (Contract c in ContractSystem.Instance.Contracts)
                {
                    if (c == null) continue;
                    var node = new ConfigNode("CONTRACT");
                    c.Save(node);
                    snap.Contracts.Add(new ContractRecord
                    {
                        ContractId = c.ContractGuid.ToString(),
                        Title = c.Title ?? c.ContractGuid.ToString(),
                        State = c.ContractState.ToString(),
                        SerializedNode = node.ToString()
                    });
                }
            }

            snap.Kerbals = CaptureKerbalRecords();
            foreach (string m in _completedMilestones)
                snap.CompletedMilestones.Add(m);
            return snap;
        }

        private List<KerbalRecord> CaptureKerbalRecords()
        {
            var list = new List<KerbalRecord>();
            if (HighLogic.CurrentGame?.CrewRoster != null)
            {
                foreach (ProtoCrewMember pcm in HighLogic.CurrentGame.CrewRoster.Crew)
                {
                    var logNode = new ConfigNode("CAREER_LOG");
                    pcm.careerLog?.Save(logNode);
                    list.Add(new KerbalRecord
                    {
                        Name = pcm.name,
                        Trait = pcm.trait,
                        Gender = pcm.gender.ToString(),
                        RosterStatus = pcm.rosterStatus.ToString(),
                        Experience = pcm.experienceLevel,
                        ExperiencePoints = pcm.experience,
                        Courage = pcm.courage,
                        Stupidity = pcm.stupidity,
                        IsVeteran = pcm.veteran,
                        FlightLogNode = logNode.ToString()
                    });
                }
            }
            return list;
        }

        public void ApplyRemoteSnapshot(CareerStateSnapshot snap, bool authoritative = false)
        {
            _applyingRemote = true;
            try
            {
                if (authoritative)
                {
                    // For the initial join the client must reproduce the server state
                    // exactly, otherwise the checksum never converges and the old code
                    // resynced (and jumped vessels) every second.
                    _completedMilestones.Clear();
                    RemoveLocalContractsNotInSnapshot(snap);
                    RemoveLocalCrewNotInSnapshot(snap);
                }
                _currentRevision = snap.Revision;

                if (Funding.Instance != null)
                {
                    double diff = snap.Funds - Funding.Instance.Funds;
                    if (Math.Abs(diff) > 0.001)
                        Funding.Instance.AddFunds(diff, TransactionReasons.None);
                    _lastTrackedFunds = Funding.Instance.Funds;
                }

                if (ResearchAndDevelopment.Instance != null)
                {
                    float sciDiff = snap.Science - ResearchAndDevelopment.Instance.Science;
                    if (Math.Abs(sciDiff) > 0.001f)
                        ResearchAndDevelopment.Instance.AddScience(sciDiff, TransactionReasons.None);
                    _lastTrackedScience = ResearchAndDevelopment.Instance.Science;

                    foreach (string techId in snap.UnlockedTechIds)
                    {
                        UnlockTechLocally(techId);
                    }
                }

                if (Reputation.Instance != null)
                {
                    float repDiff = snap.Reputation - Reputation.Instance.reputation;
                    if (Math.Abs(repDiff) > 0.001f)
                        Reputation.Instance.AddReputation(repDiff, TransactionReasons.None);
                    _lastTrackedReputation = Reputation.Instance.reputation;
                }

                foreach (var kv in snap.FacilityLevels)
                {
                    ApplyFacilityLevelLocally(kv.Key, kv.Value);
                }

                foreach (var cr in snap.Contracts)
                {
                    ApplyContractRecordLocally(cr);
                }

                if (snap.ScienceSubjects != null)
                {
                    foreach (var subject in snap.ScienceSubjects)
                        ApplyScienceSubjectLocally(subject);
                }

                if (snap.Kerbals != null && snap.Kerbals.Count > 0)
                {
                    ApplyKerbalRosterLocally(snap.Kerbals, authoritative);
                }

                if (snap.CompletedMilestones != null)
                {
                    foreach (string m in snap.CompletedMilestones)
                        _completedMilestones.Add(m);
                }

                ScreenMessages.PostScreenMessage(
                    CoopL10n.Tr("MSG_CAREER_SYNCED", _currentRevision, snap.Funds, snap.Science),
                    3f, ScreenMessageStyle.UPPER_CENTER);
            }
            finally
            {
                _applyingRemote = false;
                RefreshTrackedBaselines();
            }
        }

        public void ApplyRemoteDelta(CareerDeltaPacket delta)
        {
            _applyingRemote = true;
            try
            {
                _currentRevision = delta.NewRevision;
                if (delta.SourcePlayerId == _net.LocalPlayerId) return;

                switch (delta.DeltaType)
                {
                    case CareerDeltaType.FundsChanged:
                        if (Funding.Instance != null)
                        {
                            Funding.Instance.AddFunds(delta.NumericDelta, TransactionReasons.None);
                            _lastTrackedFunds = Funding.Instance.Funds;
                        }
                        break;

                    case CareerDeltaType.ScienceChanged:
                        if (ResearchAndDevelopment.Instance != null)
                        {
                            ResearchAndDevelopment.Instance.AddScience((float)delta.NumericDelta, TransactionReasons.None);
                            _lastTrackedScience = ResearchAndDevelopment.Instance.Science;
                        }
                        break;

                    case CareerDeltaType.ReputationChanged:
                        if (Reputation.Instance != null)
                        {
                            Reputation.Instance.AddReputation((float)delta.NumericDelta, TransactionReasons.None);
                            _lastTrackedReputation = Reputation.Instance.reputation;
                        }
                        break;

                    case CareerDeltaType.TechResearched:
                        if (!string.IsNullOrEmpty(delta.StringKey))
                        {
                            UnlockTechLocally(delta.StringKey);
                            ScreenMessages.PostScreenMessage(CoopL10n.Tr("MSG_PARTNER_TECH", delta.StringKey), 4f, ScreenMessageStyle.UPPER_CENTER);
                        }
                        break;

                    case CareerDeltaType.FacilityUpgraded:
                        if (!string.IsNullOrEmpty(delta.StringKey))
                        {
                            ApplyFacilityLevelLocally(delta.StringKey, (float)delta.NumericDelta);
                            ScreenMessages.PostScreenMessage(CoopL10n.Tr("MSG_FACILITY_UPGRADED", delta.StringKey), 3.5f, ScreenMessageStyle.UPPER_CENTER);
                        }
                        break;

                    case CareerDeltaType.ContractProgress:
                        ApplyContractProgressLocally(delta.StringKey, delta.StringPayload);
                        break;

                    case CareerDeltaType.ScienceSubject:
                        ApplyScienceSubjectLocally(new ScienceSubjectRecord
                        {
                            SubjectId = delta.StringKey,
                            SerializedNode = delta.StringPayload
                        });
                        break;

                    case CareerDeltaType.ContractAccepted:
                    case CareerDeltaType.ContractCompleted:
                    case CareerDeltaType.ContractFailedOrCancelled:
                        string newSt = delta.DeltaType == CareerDeltaType.ContractAccepted ? "Active"
                            : delta.DeltaType == CareerDeltaType.ContractCompleted ? "Completed"
                            : "Failed";
                        ApplyContractRecordLocally(new ContractRecord
                        {
                            ContractId = delta.StringKey,
                            State = newSt,
                            SerializedNode = delta.StringPayload
                        });
                        if (!string.IsNullOrEmpty(delta.StringKey))
                        {
                            _lastTrackedContractStates[delta.StringKey] = newSt;
                            if (newSt == "Active" && !string.IsNullOrEmpty(delta.StringPayload))
                                _lastTrackedContractNodes[delta.StringKey] = delta.StringPayload;
                            else
                                _lastTrackedContractNodes.Remove(delta.StringKey);
                        }
                        break;

                    case CareerDeltaType.Milestone:
                        if (!string.IsNullOrEmpty(delta.StringKey) && _completedMilestones.Add(delta.StringKey))
                        {
                            ScreenMessages.PostScreenMessage(CoopL10n.Tr("MSG_MILESTONE", delta.StringKey), 3.5f, ScreenMessageStyle.UPPER_CENTER);
                        }
                        break;
                }
            }
            finally
            {
                _applyingRemote = false;
            }
        }

        public void ApplyRemoteKerbalRoster(List<KerbalRecord> kerbals)
        {
            _applyingRemote = true;
            try
            {
                ApplyKerbalRosterLocally(kerbals);
                _lastTrackedKerbalHash = ComputeKerbalRosterHash(CaptureKerbalRecords());
            }
            finally
            {
                _applyingRemote = false;
            }
        }

        private void UnlockTechLocally(string techId)
        {
            if (string.IsNullOrEmpty(techId)) return;
            if (ResearchAndDevelopment.Instance == null)
            {
                _pendingTechUnlocks.Add(techId);
                return;
            }

            ProtoTechNode node = ResearchAndDevelopment.Instance.GetTechState(techId);
            if (node == null)
            {
                node = new ProtoTechNode
                {
                    techID = techId,
                    state = RDTech.State.Available,
                    scienceCost = 0,
                    partsPurchased = new List<AvailablePart>()
                };
            }
            else
            {
                node.state = RDTech.State.Available;
                if (node.partsPurchased == null)
                    node.partsPurchased = new List<AvailablePart>();
            }

            // Unlock and mark all parts belonging to this tech node purchased so they appear in VAB/SPH building editor!
            if (PartLoader.LoadedPartsList != null)
            {
                for (int i = 0; i < PartLoader.LoadedPartsList.Count; i++)
                {
                    AvailablePart ap = PartLoader.LoadedPartsList[i];
                    if (ap != null && string.Equals(ap.TechRequired, techId, StringComparison.OrdinalIgnoreCase))
                    {
                        if (!node.partsPurchased.Contains(ap))
                        {
                            node.partsPurchased.Add(ap);
                            try { GameEvents.OnPartPurchased.Fire(ap); } catch { }
                        }
                    }
                }
            }

            ResearchAndDevelopment.Instance.SetTechState(techId, node);
            try
            {
                ResearchAndDevelopment.RefreshTechTreeUI();
            }
            catch { }

            if (KSP.UI.Screens.RDController.Instance != null && KSP.UI.Screens.RDController.Instance.nodes != null)
            {
                var rdNode = KSP.UI.Screens.RDController.Instance.nodes.Find(n => n != null && n.tech != null && n.tech.techID == techId);
                if (rdNode != null && rdNode.tech != null)
                {
                    GameEvents.OnTechnologyResearched.Fire(new GameEvents.HostTargetAction<RDTech, RDTech.OperationResult>(rdNode.tech, RDTech.OperationResult.Successful));
                }
            }

            _lastTrackedTechs.Add(techId);

            // Refresh building editor catalog if currently inside VAB or SPH
            if (HighLogic.LoadedSceneIsEditor && KSP.UI.Screens.EditorPanels.Instance != null)
            {
                try { KSP.UI.Screens.EditorPanels.Instance.updatePartsListMode(); } catch { }
            }
        }

        private void ApplyFacilityLevelLocally(string facilityId, float normLevel)
        {
            if (string.IsNullOrEmpty(facilityId)) return;
            _lastTrackedFacilities[facilityId] = normLevel;

            if (ScenarioUpgradeableFacilities.protoUpgradeables == null)
            {
                _pendingFacilityLevels[facilityId] = normLevel;
                return;
            }
            if (ScenarioUpgradeableFacilities.protoUpgradeables.TryGetValue(facilityId, out var proto))
            {
                if (proto.facilityRefs != null && proto.facilityRefs.Count > 0)
                {
                    foreach (var fac in proto.facilityRefs)
                    {
                        if (fac != null)
                        {
                            fac.setNormLevel(normLevel);
                            int intLevel = Mathf.RoundToInt(normLevel * fac.MaxLevel);
                            fac.SetLevel(intLevel);
                            GameEvents.OnKSCFacilityUpgraded.Fire(fac, intLevel);
                        }
                    }
                }
                else
                {
                    _pendingFacilityLevels[facilityId] = normLevel;
                }
                if (proto.configNode != null)
                {
                    proto.configNode.SetValue("lvl", normLevel.ToString("F2", System.Globalization.CultureInfo.InvariantCulture), true);
                }
            }
            else
            {
                _pendingFacilityLevels[facilityId] = normLevel;
            }
        }

        private void ApplyContractRecordLocally(ContractRecord cr)
        {
            if (ContractSystem.Instance == null || cr == null || string.IsNullOrEmpty(cr.ContractId)) return;

            Contract existing = null;
            foreach (var c in ContractSystem.Instance.Contracts)
            {
                if (c != null && c.ContractGuid.ToString() == cr.ContractId)
                {
                    existing = c;
                    break;
                }
            }
            if (existing == null && ContractSystem.Instance.ContractsFinished != null)
            {
                foreach (var c in ContractSystem.Instance.ContractsFinished)
                {
                    if (c != null && c.ContractGuid.ToString() == cr.ContractId)
                        return; // already archived, never recreate a clone
                }
            }
            if (existing == null
                && !string.Equals(cr.State, "Active", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(cr.State, "Offered", StringComparison.OrdinalIgnoreCase))
                return; // do not recreate completed/failed contracts, but share offers

            if (existing != null)
            {
                if (cr.State == "Active")
                {
                    if (existing.ContractState == Contract.State.Offered)
                        existing.Accept();
                    if (existing.ContractState == Contract.State.Active)
                        ApplyContractParameterStates(existing, cr.SerializedNode);
                    if (existing.IsFinished())
                        _contractArchiveFlushPending = true;
                }
                else if (cr.State == "Completed")
                {
                    if (existing.ContractState == Contract.State.Offered)
                        existing.Accept();
                    if (existing.ContractState == Contract.State.Active)
                        existing.Complete();
                    _contractArchiveFlushPending = true;
                }
                else if ((cr.State == "Failed" || cr.State == "Cancelled") && existing.ContractState == Contract.State.Active)
                    existing.Fail();
                return;
            }

            if (!string.IsNullOrEmpty(cr.SerializedNode))
            {
                try
                {
                    ConfigNode parsed = ConfigNode.Parse(cr.SerializedNode);
                    ConfigNode contractNode = parsed?.GetNode("CONTRACT") ?? parsed;
                    if (contractNode != null)
                    {
                        string typeName = contractNode.GetValue("type");
                        Type contractType = ContractSystem.GetContractType(typeName);
                        if (contractType != null)
                        {
                            var loaded = (Contract)Activator.CreateInstance(contractType);
                            Contract.Load(loaded, contractNode);
                            ContractSystem.Instance.Contracts.Add(loaded);
                        }
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[KSPCoop] Failed to reconstruct remote contract {cr.ContractId}: {ex.Message}");
                }
            }
        }

        private void ApplyContractProgressLocally(string contractId, string serializedNode)
        {
            if (string.IsNullOrEmpty(contractId)) return;
            ApplyContractRecordLocally(new ContractRecord
            {
                ContractId = contractId,
                State = "Active",
                SerializedNode = serializedNode
            });
            _lastTrackedContractStates[contractId] = "Active";
            if (!string.IsNullOrEmpty(serializedNode))
                _lastTrackedContractNodes[contractId] = serializedNode;
        }

        private static void ApplyContractParameterStates(Contract contract, string serializedNode)
        {
            if (contract == null || string.IsNullOrEmpty(serializedNode)) return;
            try
            {
                ConfigNode parsed = ConfigNode.Parse(serializedNode);
                ConfigNode contractNode = parsed?.GetNode("CONTRACT") ?? parsed;
                if (contractNode == null) return;
                ConfigNode[] parameters = contractNode.GetNodes("PARAM");
                for (int i = 0; i < parameters.Length && i < contract.ParameterCount; i++)
                    ApplyContractParameterNode(contract.GetParameter(i), parameters[i]);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[KSPCoop] Failed to apply contract progress {contract.ContractGuid}: {ex.Message}");
            }
        }

        private static void ApplyContractParameterNode(ContractParameter parameter, ConfigNode node)
        {
            if (parameter == null || node == null) return;

            if (Enum.TryParse(node.GetValue("state"), out ParameterState state))
            {
                if (state == ParameterState.Complete && parameter.State != ParameterState.Complete &&
                    parameter.State != ParameterState.Failed)
                {
                    try { _parameterSetComplete?.Invoke(parameter, null); } catch { }
                }
                else if (state == ParameterState.Failed && parameter.State == ParameterState.Incomplete)
                {
                    try { _parameterSetFailed?.Invoke(parameter, null); } catch { }
                }
            }

            if (node.HasValue("enabled") && bool.TryParse(node.GetValue("enabled"), out bool enabled))
                parameter.Enabled = enabled;

            ConfigNode[] children = node.GetNodes("PARAM");
            for (int i = 0; i < children.Length && i < parameter.ParameterCount; i++)
                ApplyContractParameterNode(parameter.GetParameter(i), children[i]);
        }

        private void ApplyKerbalRosterLocally(List<KerbalRecord> remoteKerbals, bool exactStatus = false)
        {
            KerbalRoster roster = HighLogic.CurrentGame?.CrewRoster;
            if (roster == null) return;

            foreach (var kr in remoteKerbals)
            {
                if (string.IsNullOrEmpty(kr.Name)) continue;

                ProtoCrewMember pcm = roster[kr.Name];
                if (pcm == null)
                {
                    pcm = roster.GetNewKerbal(ProtoCrewMember.KerbalType.Crew);
                    pcm.ChangeName(kr.Name);
                    if (roster[kr.Name] == null)
                    {
                        try { roster.Remove(pcm); } catch { }
                        continue;
                    }
                }

                KerbalRoster.SetExperienceTrait(pcm, string.IsNullOrEmpty(kr.Trait) ? "Pilot" : kr.Trait);
                if (Enum.TryParse(kr.RosterStatus, out ProtoCrewMember.RosterStatus status))
                {
                    // Never demote a living locally assigned kerbal (flying active craft) to Available,
                    // but DO enforce Dead status if kerbal died on the server!
                    if (!exactStatus && pcm.rosterStatus == ProtoCrewMember.RosterStatus.Assigned && status == ProtoCrewMember.RosterStatus.Available)
                    {
                        // keep Assigned to preserve pilot seat and SAS controls
                    }
                    else
                    {
                        pcm.rosterStatus = status;
                    }
                }
                if (Enum.TryParse(kr.Gender, out ProtoCrewMember.Gender gender))
                    pcm.gender = gender;
                pcm.courage = kr.Courage;
                pcm.stupidity = kr.Stupidity;
                pcm.veteran = kr.IsVeteran;
                pcm.experience = Math.Max(pcm.experience, kr.ExperiencePoints);
                pcm.experienceLevel = Math.Max(pcm.experienceLevel, kr.Experience);
            }

            if (HighLogic.LoadedSceneIsEditor)
            {
                RequestEditorCrewSanitize();
            }
        }

        private void RemoveLocalContractsNotInSnapshot(CareerStateSnapshot snap)
        {
            if (ContractSystem.Instance == null) return;
            var ids = new HashSet<string>(StringComparer.Ordinal);
            if (snap.Contracts != null)
            {
                foreach (var cr in snap.Contracts)
                {
                    if (cr != null && !string.IsNullOrEmpty(cr.ContractId))
                        ids.Add(cr.ContractId);
                }
            }
            foreach (Contract c in ContractSystem.Instance.Contracts)
            {
                if (c == null) continue;
                if (ids.Contains(c.ContractGuid.ToString())) continue;
                if (c.ContractState == Contract.State.Active)
                {
                    try { c.Fail(); } catch { }
                }
            }
        }

        private void RemoveLocalCrewNotInSnapshot(CareerStateSnapshot snap)
        {
            KerbalRoster roster = HighLogic.CurrentGame?.CrewRoster;
            if (roster == null || snap.Kerbals == null || snap.Kerbals.Count == 0) return;
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var kr in snap.Kerbals)
            {
                if (kr != null && !string.IsNullOrEmpty(kr.Name))
                    names.Add(kr.Name);
            }
            var toRemove = new List<ProtoCrewMember>();
            foreach (ProtoCrewMember pcm in roster.Crew)
            {
                if (pcm != null && !string.IsNullOrEmpty(pcm.name) && !names.Contains(pcm.name))
                    toRemove.Add(pcm);
            }
            foreach (var pcm in toRemove)
            {
                try { roster.Remove(pcm); } catch { }
            }
        }

        private static HashSet<string> CollectAssignedFlightCrewNames()
        {
            var assigned = new HashSet<string>(StringComparer.Ordinal);
            var pList = HighLogic.CurrentGame?.flightState?.protoVessels;
            if (pList != null)
            {
                for (int i = 0; i < pList.Count; i++)
                {
                    var pv = pList[i];
                    if (pv?.protoPartSnapshots == null) continue;
                    for (int p = 0; p < pv.protoPartSnapshots.Count; p++)
                    {
                        var names = pv.protoPartSnapshots[p]?.protoCrewNames;
                        if (names == null) continue;
                        for (int c = 0; c < names.Count; c++)
                        {
                            if (!string.IsNullOrEmpty(names[c]))
                                assigned.Add(names[c]);
                        }
                    }
                }
            }
            return assigned;
        }

        private void StripUnavailableCrewFromEditorDialog()
        {
            if (_editorCrewSanitizing || !HighLogic.LoadedSceneIsEditor) return;
            if (KSP.UI.CrewAssignmentDialog.Instance == null) return;
            _editorCrewSanitizing = true;
            try
            {
                var dialog = KSP.UI.CrewAssignmentDialog.Instance;
                var manifest = dialog.GetManifest();
                if (manifest == null) return;

                // Only remove crew that is already flying on a vessel. Do NOT remove crew
                // merely because KSP marked them Assigned while the player is selecting them:
                // that made it impossible to pick a pilot and could crash the editor.
                var flightAssigned = CollectAssignedFlightCrewNames();
                bool changed = false;
                var crewList = manifest.GetAllCrew(false);
                for (int i = 0; i < crewList.Count; i++)
                {
                    var seated = crewList[i];
                    if (seated == null || string.IsNullOrEmpty(seated.name)) continue;
                    if (!flightAssigned.Contains(seated.name)) continue;
                    var pcmPart = manifest.GetPartForCrew(seated);
                    if (pcmPart != null)
                    {
                        pcmPart.RemoveCrew(seated.name);
                        changed = true;
                    }
                }
                if (changed)
                {
                    ScreenMessages.PostScreenMessage(CoopL10n.Tr("MSG_KERBAL_IN_FLIGHT"), 4f, ScreenMessageStyle.UPPER_CENTER);
                    // Rebuild the dialog lists directly. Refresh() is protected in KSP, and
                    // updateUI=false used to leave the UI showing the removed kerbal.
                    dialog.RefreshCrewLists(manifest, true, true);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[KSPCoop] Editor crew sanitation failed: {ex.Message}");
            }
            finally
            {
                _editorCrewSanitizing = false;
            }
        }

        public void SendChecksumVerification()
        {
            if (!_net.IsConnected) return;
            var snap = CaptureLocalSnapshot();
            string hash = snap.ComputeChecksum();
            if (Time.unscaledTime - _lastChecksumLogAt > 15f)
            {
                _lastChecksumLogAt = Time.unscaledTime;
                Debug.Log($"[KSPCoop][Hash] {snap.BuildChecksumString()}");
            }
            _net.Send(PacketSerializer.FramePacket(PacketType.CareerChecksum, bw =>
            {
                bw.Write(_currentRevision);
                PacketSerializer.WriteString(bw, hash);
            }));
        }

        // --- KSP GameEvents Handlers ---

        private void OnFundsChanged(double newTotal, TransactionReasons reason)
        {
            if (_applyingRemote || _isSceneTransitioning || !_net.IsConnected || reason == TransactionReasons.None)
            {
                _lastTrackedFunds = newTotal;
                return;
            }

            // Anti-dupe guard: block recovery funds if local player is co-piloting or not authority owner of active craft
            if (reason == TransactionReasons.VesselRecovery)
            {
                var vs = CoopModMain.Instance?.VesselSync;
                Vessel active = FlightGlobals.ActiveVessel;
                if (vs != null && active != null)
                {
                    string vid = active.id.ToString();
                    if (vs.IsActingAsCoPilotOn(vid) || !vs.HasAuthority(vid))
                    {
                        // Revert local funds back to previous tracked value
                        _applyingRemote = true;
                        try
                        {
                            if (Funding.Instance != null)
                            {
                                Funding.Instance.AddFunds(_lastTrackedFunds - newTotal, TransactionReasons.None);
                            }
                        }
                        finally
                        {
                            _applyingRemote = false;
                        }
                        return;
                    }
                }
            }

            double delta = newTotal - _lastTrackedFunds;
            _lastTrackedFunds = newTotal;
            if (Math.Abs(delta) < 0.01) return;

            _net.Send(PacketSerializer.SerializeCareerDelta(new CareerDeltaPacket
            {
                BaseRevision = _currentRevision,
                DeltaType = CareerDeltaType.FundsChanged,
                NumericDelta = delta
            }));
        }

        private void OnScienceReceived(float scienceAmount, ScienceSubject subject, ProtoVessel vessel, bool reduced)
        {
            if (_applyingRemote || _isSceneTransitioning || !_net.IsConnected || subject == null ||
                string.IsNullOrEmpty(subject.id))
                return;

            var node = new ConfigNode("SUBJECT");
            subject.Save(node);
            _net.Send(PacketSerializer.SerializeCareerDelta(new CareerDeltaPacket
            {
                BaseRevision = _currentRevision,
                DeltaType = CareerDeltaType.ScienceSubject,
                StringKey = subject.id,
                StringPayload = node.ToString()
            }));
        }

        private static void ApplyScienceSubjectLocally(ScienceSubjectRecord record)
        {
            if (record == null || string.IsNullOrEmpty(record.SubjectId) ||
                string.IsNullOrEmpty(record.SerializedNode) || ResearchAndDevelopment.Instance == null)
                return;

            ScienceSubject subject = ResearchAndDevelopment.GetSubjectByID(record.SubjectId);
            if (subject == null) return;
            try
            {
                ConfigNode parsed = ConfigNode.Parse(record.SerializedNode);
                ConfigNode subjectNode = parsed?.GetNode("SUBJECT") ?? parsed;
                if (subjectNode != null) subject.Load(subjectNode);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[KSPCoop] Failed to apply science subject {record.SubjectId}: {ex.Message}");
            }
        }

        private void OnScienceChanged(float newTotal, TransactionReasons reason)
        {
            if (_applyingRemote || _isSceneTransitioning || !_net.IsConnected || reason == TransactionReasons.None)
            {
                _lastTrackedScience = newTotal;
                return;
            }
            float delta = newTotal - _lastTrackedScience;
            _lastTrackedScience = newTotal;
            if (Math.Abs(delta) < 0.001f) return;

            _net.Send(PacketSerializer.SerializeCareerDelta(new CareerDeltaPacket
            {
                BaseRevision = _currentRevision,
                DeltaType = CareerDeltaType.ScienceChanged,
                NumericDelta = delta
            }));
        }

        private void OnReputationChanged(float newTotal, TransactionReasons reason)
        {
            if (_applyingRemote || _isSceneTransitioning || !_net.IsConnected || reason == TransactionReasons.None)
            {
                _lastTrackedReputation = newTotal;
                return;
            }
            float delta = newTotal - _lastTrackedReputation;
            _lastTrackedReputation = newTotal;
            if (Math.Abs(delta) < 0.001f) return;

            _net.Send(PacketSerializer.SerializeCareerDelta(new CareerDeltaPacket
            {
                BaseRevision = _currentRevision,
                DeltaType = CareerDeltaType.ReputationChanged,
                NumericDelta = delta
            }));
        }

        private void OnTechnologyResearched(GameEvents.HostTargetAction<RDTech, RDTech.OperationResult> data)
        {
            if (_applyingRemote || _isSceneTransitioning || !_net.IsConnected) return;
            if (data.target != RDTech.OperationResult.Successful) return;

            _net.Send(PacketSerializer.SerializeCareerDelta(new CareerDeltaPacket
            {
                BaseRevision = _currentRevision,
                DeltaType = CareerDeltaType.TechResearched,
                StringKey = data.host.techID
            }));
        }

        private void FlushCompletedContracts()
        {
            _contractArchiveFlushPending = false;
            ContractSystem system = ContractSystem.Instance;
            if (system?.Contracts == null || system.ContractsFinished == null) return;

            if (!_updateContractsMethodSearched)
            {
                _updateContractsMethodSearched = true;
                _updateContractsMethod = typeof(ContractSystem).GetMethod(
                    "UpdateContracts", BindingFlags.Instance | BindingFlags.NonPublic);
            }
            if (_updateContractsMethod != null)
            {
                try { _updateContractsMethod.Invoke(system, null); }
                catch { }
            }

            // Fallback: move any finished contract that is still sitting in the active list.
            for (int i = system.Contracts.Count - 1; i >= 0; i--)
            {
                Contract c = system.Contracts[i];
                if (c == null || !c.IsFinished()) continue;
                try { c.Unregister(); } catch { }
                system.Contracts.RemoveAt(i);
                if (!system.ContractsFinished.Contains(c))
                    system.ContractsFinished.Add(c);
            }
        }

        private void OnContractAccepted(Contract c) => SendContractDelta(c, CareerDeltaType.ContractAccepted);
        private void OnContractCompleted(Contract c)
        {
            _contractArchiveFlushPending = true;
            SendContractDelta(c, CareerDeltaType.ContractCompleted);
        }
        private void OnContractFailed(Contract c) => SendContractDelta(c, CareerDeltaType.ContractFailedOrCancelled);
        private void OnContractCancelled(Contract c) => SendContractDelta(c, CareerDeltaType.ContractFailedOrCancelled);

        private void SendContractDelta(Contract c, CareerDeltaType type)
        {
            if (_applyingRemote || _isSceneTransitioning || !_net.IsConnected || c == null) return;
            var node = new ConfigNode("CONTRACT");
            c.Save(node);
            string cid = c.ContractGuid.ToString();
            string nodeText = node.ToString();
            if (type == CareerDeltaType.ContractAccepted)
                _lastTrackedContractNodes[cid] = nodeText;
            else
                _lastTrackedContractNodes.Remove(cid);

            _net.Send(PacketSerializer.SerializeCareerDelta(new CareerDeltaPacket
            {
                BaseRevision = _currentRevision,
                DeltaType = type,
                StringKey = cid,
                StringPayload = nodeText
            }));
        }

        private void BroadcastContractProgress()
        {
            if (ContractSystem.Instance?.Contracts == null) return;
            foreach (Contract c in ContractSystem.Instance.Contracts)
            {
                if (c == null || c.ContractState != Contract.State.Active) continue;
                string cid = c.ContractGuid.ToString();
                var node = new ConfigNode("CONTRACT");
                c.Save(node);
                string nodeText = node.ToString();
                if (_lastTrackedContractNodes.TryGetValue(cid, out string previous) &&
                    string.Equals(previous, nodeText, StringComparison.Ordinal))
                    continue;

                _lastTrackedContractNodes[cid] = nodeText;
                _net.Send(PacketSerializer.SerializeCareerDelta(new CareerDeltaPacket
                {
                    BaseRevision = _currentRevision,
                    DeltaType = CareerDeltaType.ContractProgress,
                    StringKey = cid,
                    StringPayload = nodeText
                }));
            }
        }

        private void OnFacilityUpgraded(Upgradeables.UpgradeableFacility facility, int level)
        {
            if (_applyingRemote || _isSceneTransitioning || !_net.IsConnected || facility == null) return;

            float newNorm = facility.GetNormLevel();
            if (_lastTrackedFacilities.TryGetValue(facility.id, out float prevNorm) && Math.Abs(prevNorm - newNorm) < 0.01f)
            {
                return;
            }
            _lastTrackedFacilities[facility.id] = newNorm;

            _net.Send(PacketSerializer.SerializeCareerDelta(new CareerDeltaPacket
            {
                BaseRevision = _currentRevision,
                DeltaType = CareerDeltaType.FacilityUpgraded,
                StringKey = facility.id,
                NumericDelta = newNorm
            }));
        }

        private void OnKerbalChanged(ProtoCrewMember pcm) => BroadcastKerbalRoster();
        private void OnKerbalStatusChanged(ProtoCrewMember pcm, ProtoCrewMember.RosterStatus prev, ProtoCrewMember.RosterStatus next) => BroadcastKerbalRoster();
        private void OnKerbalTypeChanged(ProtoCrewMember pcm, ProtoCrewMember.KerbalType prev, ProtoCrewMember.KerbalType next) => BroadcastKerbalRoster();

        public void BroadcastKerbalRosterNow() => BroadcastKerbalRoster();

        private void BroadcastKerbalRoster()
        {
            if (_applyingRemote || _isSceneTransitioning || !_net.IsConnected) return;
            _net.Send(PacketSerializer.SerializeKerbalRoster(CaptureKerbalRecords()));
        }

        private void OnProgressComplete(ProgressNode node)
        {
            if (_applyingRemote || _isSceneTransitioning || !_net.IsConnected || node == null || string.IsNullOrEmpty(node.Id))
                return;

            if (_completedMilestones.Add(node.Id))
            {
                _net.Send(PacketSerializer.SerializeCareerDelta(new CareerDeltaPacket
                {
                    BaseRevision = _currentRevision,
                    DeltaType = CareerDeltaType.Milestone,
                    Reason = CareerTransactionReason.Milestone,
                    StringKey = node.Id
                }));
            }
        }
    }
}
