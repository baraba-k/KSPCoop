using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using KSPCoop.Shared;

namespace KSPCoop.Client
{
    /// <summary>
    /// Synchronizes all vessels, physics authority, and kinematics across players.
    /// Handles both orbital rails (Keplerian) and loaded physics bubbles (< 2.5km).
    /// </summary>
    public class VesselSyncManager
    {
        private readonly CoopNetworkClient _net;
        private float _lastStateSendUnscaledTime = 0f;
        private const float StateSendInterval = 0.0333f; // 30 Hz
        private bool _applyingRemote;
        private bool _isSceneTransitioning;
        private string _coPilotVesselId = string.Empty;

        // Authorities: VesselGuid -> OwnerPlayerId
        private readonly Dictionary<string, int> _authorities = new Dictionary<string, int>();
        private readonly Dictionary<string, string> _remoteLandedAt = new Dictionary<string, string>();
        private readonly Dictionary<string, int> _remoteOwners = new Dictionary<string, int>();
        private readonly Dictionary<string, double> _lastProtoModifiedUtc = new Dictionary<string, double>();
        private readonly Dictionary<string, float> _pendingProtoSendAt = new Dictionary<string, float>();
        private readonly Dictionary<string, (float lf, float ox, float ec, float mp, float time)> _resourceRatioCache =
            new Dictionary<string, (float, float, float, float, float)>();
        private readonly Dictionary<string, (float throttle, int stage)> _lastAppliedEngineState =
            new Dictionary<string, (float, int)>();
        private readonly Dictionary<string, Vessel.Situations> _lastSentSituation =
            new Dictionary<string, Vessel.Situations>();
        private readonly Dictionary<string, (double sma, double ecc, double inc, float time)> _lastOrbitSync =
            new Dictionary<string, (double, double, double, float)>();

        public float SuppressSpawnPopupsUntil { get; set; } = 0f;

        // Docking merge tracking
        private string _pendingDockVidA = string.Empty;
        private string _pendingDockVidB = string.Empty;
        private float _dockSuppressUntil = 0f;

        // Kinematic interpolation cache for remote vessels in local physics bubble (body-relative to survive FloatingOrigin shifts)
        private class InterpolationTarget
        {
            public CelestialBody Body;
            public Vector3d BodyRelPos;
            public Quaternion BodyRelRot;
            public Vector3d BodyRelVel;
            public Vector3 BodyRelAngVel;
            public int OwnerPlayerId;
            public long SequenceNumber;
            public double PacketUt;
            public float PingSec;
            public float ReceivedUnscaledTime;
            public float Throttle;
            public string Situation = string.Empty;
            public Orbit KspOrbit;
            public bool HasOrbit;
            public double Latitude;
            public double Longitude;
            public double Altitude;
            public bool Landed;
            public bool Splashed;
            public Quaternion SrfRelRotation;
            public InterpolationTarget Prev;

            public Vector3d GetRenderWorldPos()
            {
                if (Body == null) return GetWorldPos();
                double renderTime = Time.unscaledTime - 0.1;
                InterpolationTarget newer = null;
                for (InterpolationTarget cur = this; cur != null; cur = cur.Prev)
                {
                    if (cur.ReceivedUnscaledTime <= renderTime)
                    {
                        if (newer == null) return cur.GetWorldPos();
                        double span = newer.ReceivedUnscaledTime - cur.ReceivedUnscaledTime;
                        if (span <= 0.0001) return newer.GetWorldPos();
                        double f = (renderTime - cur.ReceivedUnscaledTime) / span;
                        return Body.position + Body.bodyTransform.rotation * Vector3d.Lerp(cur.BodyRelPos, newer.BodyRelPos, f);
                    }
                    newer = cur;
                }
                return GetWorldPosAt(Math.Min(0.1, Math.Max(0.0, renderTime - ReceivedUnscaledTime)));
            }

            public Quaternion GetRenderWorldRot()
            {
                if (Body == null) return GetWorldRot();
                double renderTime = Time.unscaledTime - 0.1;
                InterpolationTarget newer = null;
                for (InterpolationTarget cur = this; cur != null; cur = cur.Prev)
                {
                    if (cur.ReceivedUnscaledTime <= renderTime)
                    {
                        if (newer == null) return cur.GetWorldRot();
                        double span = newer.ReceivedUnscaledTime - cur.ReceivedUnscaledTime;
                        if (span <= 0.0001) return newer.GetWorldRot();
                        double f = (renderTime - cur.ReceivedUnscaledTime) / span;
                        return Quaternion.Slerp(cur.GetWorldRot(), newer.GetWorldRot(), (float)f);
                    }
                    newer = cur;
                }
                return GetWorldRotAt(Math.Min(0.1, Math.Max(0.0, renderTime - ReceivedUnscaledTime)));
            }

            public Vector3d GetWorldPosAt(double dt) => Body != null ? (Body.position + Body.bodyTransform.rotation * (BodyRelPos + BodyRelVel * dt)) : (BodyRelPos + BodyRelVel * dt);
            public Vector3d GetWorldPos() => Body != null ? (Body.position + Body.bodyTransform.rotation * BodyRelPos) : BodyRelPos;
            public Quaternion GetWorldRot() => Body != null ? (Body.bodyTransform.rotation * BodyRelRot) : BodyRelRot;
            public Vector3 GetWorldAngVel() => Body != null ? (Body.bodyTransform.rotation * BodyRelAngVel) : BodyRelAngVel;
            public Quaternion GetWorldRotAt(double dt)
            {
                Quaternion baseRot = GetWorldRot();
                if (dt > 0.0001)
                {
                    Vector3 worldW = GetWorldAngVel();
                    float mag = worldW.magnitude;
                    if (mag > 0.01f)
                        return Quaternion.AngleAxis(mag * Mathf.Rad2Deg * (float)dt, worldW / mag) * baseRot;
                }
                return baseRot;
            }
            public Vector3d GetWorldSrfVel() => Body != null ? (Body.bodyTransform.rotation * BodyRelVel) : BodyRelVel;
            public Vector3d GetWorldObtVel(Vector3d worldPos)
            {
                Vector3d srfVel = GetWorldSrfVel();
                return Body != null ? (srfVel + Body.getRFrmVel(worldPos)) : srfVel;
            }
            public Vector3d GetWorldRbVel(Vector3d worldPos)
            {
                // KSP's VesselPrecalculate uses rotating-frame velocity when Body.inverseRotation is true (<100km on Kerbin),
                // and inertial velocity above that. Vessel.SetWorldVelocity writes directly to Part.rb.velocity (Krakensbane-relative).
                Vector3d vel = GetWorldSrfVel();
                if (Body != null && !Body.inverseRotation)
                {
                    vel += Body.getRFrmVel(worldPos);
                }
                return vel - Krakensbane.GetFrameVelocity();
            }
        }

        private class RemoteInterpState
        {
            public InterpolationTarget Current;
            public InterpolationTarget Target;
            public readonly Queue<InterpolationTarget> Queue = new Queue<InterpolationTarget>();
            public float Frame = 1f;
            public double Duration = 0.05;
            public double Extra;
            public double TimeDifference;

            public void Enqueue(InterpolationTarget t)
            {
                if (Current == null)
                {
                    Current = t;
                    Target = t;
                    Frame = 1f;
                    return;
                }
                Queue.Enqueue(t);
                while (Queue.Count > 8) Queue.Dequeue();
            }

            public bool TryGetInterpolated(out Vector3d pos, out Quaternion rot, out Vector3d vel,
                out Orbit currentOrbit, out Orbit targetOrbit, out float percentage)
            {
                pos = Vector3d.zero;
                rot = Quaternion.identity;
                vel = Vector3d.zero;
                currentOrbit = null;
                targetOrbit = null;
                percentage = 0f;
                if (Target == null) return false;

                if (Frame >= 1f && Queue.Count > 0)
                {
                    Current = Target;
                    Target = Queue.Dequeue();
                    double baseDuration = Target.PacketUt - Current.PacketUt;
                    if (baseDuration <= 0.001 || baseDuration > 1.0) baseDuration = 0.05;
                    double offset = Mathf.Clamp(2f * Current.PingSec, 0.25f, 2.5f);
                    TimeDifference = Planetarium.GetUniversalTime() - Current.PacketUt - offset;
                    Extra = (TimeDifference > 0 ? -1.0 : 1.0) * GetInterpolationFixFactor(TimeDifference);
                    Duration = Math.Max(0.02, Math.Min(2.5, baseDuration + Extra));
                    if (Queue.Count > 6) Duration = Math.Max(0.02, Duration * 0.6);
                    Frame = 0f;
                }

                if (Frame >= 1f)
                {
                    pos = Target.GetWorldPos();
                    rot = Target.GetWorldRot();
                    vel = Target.GetWorldObtVel(pos);
                    currentOrbit = Current != null ? Current.KspOrbit : null;
                    targetOrbit = Target.KspOrbit;
                    percentage = 1f;
                    return true;
                }

                Frame = Mathf.Clamp01(Frame + (float)(Time.fixedDeltaTime / Math.Max(0.001, Duration)));
                Vector3d currentPos = Current.GetWorldPos();
                Vector3d targetPos = Target.GetWorldPos();
                pos = Vector3d.Lerp(currentPos, targetPos, Frame);
                rot = Quaternion.Slerp(Current.GetWorldRot(), Target.GetWorldRot(), Frame);
                vel = Vector3d.Lerp(Current.GetWorldObtVel(currentPos), Target.GetWorldObtVel(targetPos), Frame);
                currentOrbit = Current.KspOrbit;
                targetOrbit = Target.KspOrbit;
                percentage = Frame;
                return true;
            }

            private static double GetInterpolationFixFactor(double timeDifference)
            {
                double errorSeconds = Math.Abs(timeDifference);
                double errorFrames = errorSeconds / Math.Max(0.001f, Time.fixedDeltaTime);
                if (errorFrames < 1.0) return 0.0;
                if (errorFrames <= 2.0) return Time.fixedDeltaTime;
                if (errorFrames <= 5.0) return Time.fixedDeltaTime * 2.0;
                if (errorSeconds <= 2.5) return Time.fixedDeltaTime * errorFrames / 2.0;
                return Time.fixedDeltaTime * errorFrames;
            }
        }

        private readonly Dictionary<string, InterpolationTarget> _interpCache =
            new Dictionary<string, InterpolationTarget>();

        private readonly Dictionary<string, RemoteInterpState> _interpStates =
            new Dictionary<string, RemoteInterpState>();

        private readonly HashSet<string> _authorityRequested = new HashSet<string>();
        private readonly List<string> _protoFlushScratch = new List<string>();
        private readonly Dictionary<string, int> _lastEmptyResourceCount = new Dictionary<string, int>();
        private readonly Dictionary<string, float> _recentlyRemovedUntil = new Dictionary<string, float>();
        private readonly Dictionary<string, float> _lastProtoRequestedAt = new Dictionary<string, float>();
        private readonly Dictionary<string, float> _lastPartRebuildAt = new Dictionary<string, float>();
        private readonly Dictionary<string, int> _lastProtoPartCount = new Dictionary<string, int>();
        private readonly Dictionary<string, float> _lastProtoSentAt = new Dictionary<string, float>();
        private readonly Dictionary<string, float> _invalidProtoBackoffUntil = new Dictionary<string, float>();
        private readonly HashSet<string> _recoveredVids = new HashSet<string>();
        private readonly HashSet<string> _forceProtoSyncVids = new HashSet<string>();
        private readonly HashSet<string> _localEvaVids = new HashSet<string>();
        private string _lastLocalReadyVid = string.Empty;
        private string _lastOwnedVesselId = string.Empty;
        private string _lastScienceSig = null;

        public string LastOwnedVesselId => _lastOwnedVesselId;
        private float _lastScienceCheckTime = 0f;

        public bool IsLocalVesselUsable(string vesselId)
        {
            if (string.IsNullOrEmpty(vesselId)) return false;
            if (IsActingAsCoPilotOn(vesselId) || IsRemoteOwned(vesselId)) return false;

            Vessel v = FlightGlobals.Vessels != null
                ? FlightGlobals.Vessels.Find(x => x != null && x.id.ToString() == vesselId)
                : null;
            if (v != null)
                return v.state != Vessel.State.DEAD && (v.parts == null || v.parts.Count > 0);

            if (HighLogic.CurrentGame?.flightState?.protoVessels != null && Guid.TryParse(vesselId, out Guid g))
            {
                return HighLogic.CurrentGame.flightState.protoVessels.Exists(p => p != null && p.vesselID == g);
            }
            return false;
        }

        public void ForgetLocalVessel(string vesselId)
        {
            if (string.IsNullOrEmpty(vesselId)) return;
            if (_lastOwnedVesselId == vesselId) _lastOwnedVesselId = string.Empty;
            if (_lastLocalReadyVid == vesselId) _lastLocalReadyVid = string.Empty;
            if (_coPilotVesselId == vesselId) SetCoPilotTarget(string.Empty);
            _interpCache.Remove(vesselId);
            _lastVisibleCheck.Remove(vesselId);
            _remoteCollisionPairs.Remove(vesselId);
        }

        private float _lastDebrisSendUnscaledTime = 0f;
        private float _lastDedupeTime = 0f;
        private string _selectedDebrisVid = string.Empty;
        private readonly Dictionary<string, float> _lastVisibleCheck = new Dictionary<string, float>();
        // Ignore incoming state/proto for a short window after a local topology change
        // (EVA, decouple, dock, undock). This prevents stale packets from recreating a
        // vessel that is already being mutated locally.
        private readonly Dictionary<string, float> _localQuarantineUntil = new Dictionary<string, float>();
        // Pose-driven remote ships remain kinematic. Their colliders must not transfer
        // impulses to the locally simulated ship while the models overlap.
        private readonly Dictionary<string, (string activeVesselId, bool ignored)> _remoteCollisionPairs =
            new Dictionary<string, (string, bool)>();
        private long _stateSequenceNumber = 0;

        public void ResetSessionState()
        {
            _applyingRemote = false;
            _isSceneTransitioning = false;
            _coPilotVesselId = string.Empty;
            _pendingDockVidA = string.Empty;
            _pendingDockVidB = string.Empty;
            _authorities.Clear();
            _remoteLandedAt.Clear();
            _remoteOwners.Clear();
            _lastProtoModifiedUtc.Clear();
            _pendingProtoSendAt.Clear();
            _resourceRatioCache.Clear();
            _lastAppliedEngineState.Clear();
            _lastSentSituation.Clear();
            _lastOrbitSync.Clear();
            _interpCache.Clear();
            _interpStates.Clear();
            _authorityRequested.Clear();
            _lastEmptyResourceCount.Clear();
            _recentlyRemovedUntil.Clear();
            _lastProtoRequestedAt.Clear();
            _lastPartRebuildAt.Clear();
            _lastProtoPartCount.Clear();
            _lastProtoSentAt.Clear();
            _invalidProtoBackoffUntil.Clear();
            _recoveredVids.Clear();
            _forceProtoSyncVids.Clear();
            _localEvaVids.Clear();
            _lastVisibleCheck.Clear();
            _localQuarantineUntil.Clear();
            _remoteCollisionPairs.Clear();
            _lastLocalReadyVid = string.Empty;
            _lastOwnedVesselId = string.Empty;
            _lastScienceSig = null;
            _stateSequenceNumber = 0;
            try
            {
                Vessel active = SafeActiveVessel();
                if (active != null) SetVesselPartsKinematic(active, false);
            }
            catch { }
        }

        private static Vessel SafeActiveVessel()
        {
            try { return FlightGlobals.ActiveVessel; }
            catch { return null; }
        }

        private static Vessel FindVesselByGuid(Guid guid)
        {
            var list = FlightGlobals.Vessels;
            if (list == null) return null;
            for (int i = 0; i < list.Count; i++)
            {
                Vessel v = list[i];
                if (v != null && v.id == guid) return v;
            }
            return null;
        }

        public VesselSyncManager(CoopNetworkClient net)
        {
            _net = net;
        }

        public void RegisterHooks()
        {
            GameEvents.onVesselCreate.Add(OnVesselCreate);
            GameEvents.onVesselWillDestroy.Add(OnVesselWillDestroy);
            GameEvents.onVesselDestroy.Add(OnVesselDestroyed);
            GameEvents.onVesselRecovered.Add(OnVesselRecovered);
            GameEvents.onVesselTerminated.Add(OnVesselTerminated);
            GameEvents.onFlightReady.Add(OnFlightReady);
            GameEvents.onGameSceneLoadRequested.Add(OnSceneLoadRequested);
            GameEvents.onLevelWasLoadedGUIReady.Add(OnLevelLoaded);
            GameEvents.onPartDeCoupleNewVesselComplete.Add(OnNewVesselFromDecouple);
            GameEvents.onVesselPartCountChanged.Add(OnVesselPartCountChanged);
            GameEvents.onVesselWasModified.Add(OnVesselWasModified);
            GameEvents.onVesselCrewWasModified.Add(OnVesselCrewWasModified);
            GameEvents.onCrewTransferred.Add(OnCrewTransferred);
            GameEvents.onPartCouple.Add(OnPartCouple);
            GameEvents.onDockingComplete.Add(OnDockingComplete);
            GameEvents.onVesselsUndocking.Add(OnVesselsUndocking);
            GameEvents.onPartRepaired.Add(OnPartRepaired);
            GameEvents.onPartFailure.Add(OnPartFailed);
            GameEvents.onWheelRepaired.Add(OnPartRepaired);
            GameEvents.onCrewOnEva.Add(OnCrewOnEva);
            GameEvents.onCrewBoardVessel.Add(OnCrewBoardVessel);
            GameEvents.OnRevertToLaunchFlightState.Add(OnRevertFlightState);
            GameEvents.OnRevertToPrelaunchFlightState.Add(OnRevertFlightState);
            GameEvents.onStageActivate.Add(OnStageActivate);
            GameEvents.OnTriggeredDataTransmission.Add(OnScienceEvent);
        }

        public void UnregisterHooks()
        {
            GameEvents.onVesselCreate.Remove(OnVesselCreate);
            GameEvents.onVesselWillDestroy.Remove(OnVesselWillDestroy);
            GameEvents.onVesselDestroy.Remove(OnVesselDestroyed);
            GameEvents.onVesselRecovered.Remove(OnVesselRecovered);
            GameEvents.onVesselTerminated.Remove(OnVesselTerminated);
            GameEvents.onFlightReady.Remove(OnFlightReady);
            GameEvents.onGameSceneLoadRequested.Remove(OnSceneLoadRequested);
            GameEvents.onLevelWasLoadedGUIReady.Remove(OnLevelLoaded);
            GameEvents.onPartDeCoupleNewVesselComplete.Remove(OnNewVesselFromDecouple);
            GameEvents.onVesselPartCountChanged.Remove(OnVesselPartCountChanged);
            GameEvents.onVesselWasModified.Remove(OnVesselWasModified);
            GameEvents.onVesselCrewWasModified.Remove(OnVesselCrewWasModified);
            GameEvents.onCrewTransferred.Remove(OnCrewTransferred);
            GameEvents.onPartCouple.Remove(OnPartCouple);
            GameEvents.onDockingComplete.Remove(OnDockingComplete);
            GameEvents.onVesselsUndocking.Remove(OnVesselsUndocking);
            GameEvents.onPartRepaired.Remove(OnPartRepaired);
            GameEvents.onPartFailure.Remove(OnPartFailed);
            GameEvents.onWheelRepaired.Remove(OnPartRepaired);
            GameEvents.onCrewOnEva.Remove(OnCrewOnEva);
            GameEvents.onCrewBoardVessel.Remove(OnCrewBoardVessel);
            GameEvents.OnRevertToLaunchFlightState.Remove(OnRevertFlightState);
            GameEvents.OnRevertToPrelaunchFlightState.Remove(OnRevertFlightState);
            GameEvents.onStageActivate.Remove(OnStageActivate);
            GameEvents.OnTriggeredDataTransmission.Remove(OnScienceEvent);
        }

        private void OnScienceEvent(ScienceData data, Vessel origin, bool xmit)
        {
            if (!_net.IsConnected || HighLogic.LoadedScene != GameScenes.FLIGHT || origin == null) return;
            string vid = origin.id.ToString();
            if (!HasAuthority(vid))
            {
                // A Co-Pilot must not create a second copy of the same experiment report.
                RemoveScienceDataLocally(origin, data);
                ScreenMessages.PostScreenMessage(CoopL10n.Tr("MSG_SCIENCE_MAIN_PILOT"), 3f, ScreenMessageStyle.UPPER_CENTER);
                return;
            }
            _pendingProtoSendAt[vid] = Time.unscaledTime + 0.1f;
        }

        private static void RemoveScienceDataLocally(Vessel origin, ScienceData data)
        {
            if (origin?.parts == null || data == null) return;
            string subject = data.subjectID ?? string.Empty;
            for (int i = 0; i < origin.parts.Count; i++)
            {
                Part p = origin.parts[i];
                if (p?.Modules == null) continue;
                for (int m = 0; m < p.Modules.Count; m++)
                {
                    PartModule mod = p.Modules[m];
                    if (mod is ModuleScienceExperiment mse)
                    {
                        ScienceData[] local = mse.GetData();
                        if (local == null) continue;
                        for (int d = 0; d < local.Length; d++)
                        {
                            if (local[d] != null && string.Equals(local[d].subjectID, subject, StringComparison.Ordinal))
                            {
                                try { _mseExperimentDataField?.SetValue(mse, null); } catch { }
                                try { mse.Deployed = false; } catch { }
                                try { mse.Inoperable = true; } catch { }
                            }
                        }
                    }
                    else if (mod is ModuleScienceContainer msc)
                    {
                        ScienceData[] local = msc.GetData();
                        if (local == null) continue;
                        for (int d = 0; d < local.Length; d++)
                        {
                            if (local[d] != null && string.Equals(local[d].subjectID, subject, StringComparison.Ordinal))
                            {
                                try { msc.RemoveData(local[d]); } catch { }
                            }
                        }
                    }
                }
            }
            try { MonoUtilities.RefreshPartContextWindow(origin.rootPart); } catch { }
        }

        private static void SetScienceEventsEnabled(Vessel v, bool enabled)
        {
            if (v?.parts == null) return;
            for (int i = 0; i < v.parts.Count; i++)
            {
                Part p = v.parts[i];
                if (p?.Modules == null) continue;
                for (int m = 0; m < p.Modules.Count; m++)
                {
                    PartModule mod = p.Modules[m];
                    if (mod is ModuleScienceExperiment)
                    {
                        SetEventEnabled(mod, "DeployExperiment", enabled);
                        SetEventEnabled(mod, "CollectDataExternalEvent", enabled);
                        SetEventEnabled(mod, "ResetExperiment", enabled);
                    }
                    else if (mod is ModuleScienceContainer)
                    {
                        SetEventEnabled(mod, "CollectAllEvent", enabled);
                        SetEventEnabled(mod, "CollectDataExternalEvent", enabled);
                    }
                }
            }
        }

        private static void SetEventEnabled(PartModule module, string eventName, bool enabled)
        {
            try
            {
                if (module.Events == null || !module.Events.Contains(eventName)) return;
                BaseEvent ev = module.Events[eventName];
                if (ev == null) return;
                ev.active = enabled;
                ev.guiActive = enabled;
            }
            catch { }
        }

        private void OnStageActivate(int stage)
        {
            if (_applyingRemote || !_net.IsConnected || HighLogic.LoadedScene != GameScenes.FLIGHT) return;
            Vessel active = FlightGlobals.ActiveVessel;
            if (active != null && IsActingAsCoPilotOn(active.id.ToString()))
            {
                OnCoPilotStagePressed?.Invoke();
            }
        }

        private void OnSceneLoadRequested(GameScenes scene)
        {
            _isSceneTransitioning = true;
            _authorityRequested.Clear();
            if (scene == GameScenes.FLIGHT)
            {
                PrepareProtoVesselsForSceneSwitch();
            }
        }

        // Remove duplicate / NaN ProtoVessels before FlightDriver.StartAndFocusVessel.
        // KSP drops NaN-orbit vessels during scene load, which shifts FocusVesselAfterLoad
        // to a different craft and made "switch back to my ship" load the wrong vessel.
        public void SanitizeProtoVesselsForSwitch()
        {
            var pList = HighLogic.CurrentGame?.flightState?.protoVessels;
            if (pList == null) return;

            var seen = new HashSet<Guid>();
            for (int i = pList.Count - 1; i >= 0; i--)
            {
                ProtoVessel pv = pList[i];
                if (pv == null)
                {
                    pList.RemoveAt(i);
                    continue;
                }
                if (!seen.Add(pv.vesselID))
                {
                    pList.RemoveAt(i);
                    continue;
                }

                pv.landedAt = string.Empty;
                pv.displaylandedAt = string.Empty;

                if (!TryRepairProtoVesselOrbit(pv, pv.vesselID.ToString(), out _))
                {
                    bool isActiveProto = FlightGlobals.ActiveVessel != null
                        && pv.vesselID == FlightGlobals.ActiveVessel.id;
                    if (!isActiveProto)
                    {
                        CoopDiagnostics.Info("ProtoSanitize", 0, pv.vesselID.ToString(),
                            "Removed ProtoVessel with invalid orbit before switch/load.");
                        pList.RemoveAt(i);
                    }
                }
            }
        }

        public void PrepareProtoVesselsForSceneSwitch()
        {
            // Refresh protoVessels with live telemetry BEFORE FlightDriver loads vessels on Frame 1
            if (HighLogic.CurrentGame?.flightState?.protoVessels != null)
            {
                var pList = HighLogic.CurrentGame.flightState.protoVessels;
                for (int i = pList.Count - 1; i >= 0; i--)
                {
                    var pv = pList[i];
                    if (pv == null) continue;
                    pv.vesselRef = null;
                    string pvid = pv.vesselID.ToString();
                    if (_interpCache.TryGetValue(pvid, out var ft) && ft.Body != null
                        && Time.unscaledTime - ft.ReceivedUnscaledTime <= 2.5f)
                    {
                        Vector3d fw = ft.GetWorldPos();
                        ft.Body.GetLatLonAlt(fw, out double lat, out double lon, out double alt);
                        if (IsFinite(lat) && IsFinite(lon) && IsFinite(alt))
                        {
                            pv.latitude = lat;
                            pv.longitude = lon;
                            pv.altitude = alt;
                        }
                        if (Enum.TryParse(ft.Situation, out Vessel.Situations fsit))
                        {
                            bool isF = fsit == Vessel.Situations.FLYING || fsit == Vessel.Situations.SUB_ORBITAL || fsit == Vessel.Situations.ORBITING || fsit == Vessel.Situations.ESCAPING;
                            if (isF)
                            {
                                try
                                {
                                    Vector3d wVel = ft.GetWorldObtVel(fw);
                                    if (IsValidVector3d(wVel) && wVel.sqrMagnitude > 1.0)
                                    {
                                        var lo = new Orbit();
                                        lo.UpdateFromStateVectors((fw - ft.Body.position).xzy, wVel.xzy, ft.Body, Planetarium.GetUniversalTime());
                                        if (IsValidOrbit(lo.semiMajorAxis, lo.eccentricity, lo.inclination, lo.LAN, lo.argumentOfPeriapsis, lo.meanAnomalyAtEpoch, lo.epoch))
                                        {
                                            pv.orbitSnapShot = new OrbitSnapshot(lo);
                                            pv.situation = fsit;
                                            pv.landed = false;
                                            pv.splashed = false;
                                        }
                                    }
                                }
                                catch { }
                            }
                            else
                            {
                                pv.situation = fsit;
                                pv.landed = (fsit == Vessel.Situations.LANDED || fsit == Vessel.Situations.PRELAUNCH);
                                pv.splashed = (fsit == Vessel.Situations.SPLASHED);
                            }
                        }
                    }
                }
            }

            SanitizeProtoVesselsForSwitch();
        }

        private void OnLevelLoaded(GameScenes scene)
        {
            _isSceneTransitioning = false;
            if (scene == GameScenes.FLIGHT)
            {
                DedupeVesselsByGuid();
            }
            // Do not clear the co-pilot target during GameScenes.LOADING: a FLIGHT -> FLIGHT
            // reload would forget the target and then mark the friend's ship as "my vessel",
            // producing the stale return button and Pilot hijack attempts.
            if (scene != GameScenes.FLIGHT && scene != GameScenes.LOADING)
            {
                _coPilotVesselId = string.Empty;
                // Sanitize protoVessels on non-Flight scenes so stale VesselRefs or NaN orbits never crash FlightDriver
                if (HighLogic.CurrentGame?.flightState?.protoVessels != null)
                {
                    var pList = HighLogic.CurrentGame.flightState.protoVessels;
                    for (int i = pList.Count - 1; i >= 0; i--)
                    {
                        var pv = pList[i];
                        if (pv == null)
                        {
                            pList.RemoveAt(i);
                            continue;
                        }
                        pv.vesselRef = null;
                        bool pvFlying = pv.situation == Vessel.Situations.FLYING || pv.situation == Vessel.Situations.SUB_ORBITAL || pv.situation == Vessel.Situations.ORBITING || pv.situation == Vessel.Situations.ESCAPING;
                        if (pvFlying && (pv.orbitSnapShot == null || !IsValidOrbit(pv.orbitSnapShot.semiMajorAxis, pv.orbitSnapShot.eccentricity, pv.orbitSnapShot.inclination, pv.orbitSnapShot.LAN, pv.orbitSnapShot.argOfPeriapsis, pv.orbitSnapShot.meanAnomalyAtEpoch, pv.orbitSnapShot.epoch)))
                        {
                            pv.situation = Vessel.Situations.LANDED;
                            pv.landed = true;
                        }
                    }
                }
            }
        }

        public void SetCoPilotTarget(string vesselId)
        {
            string newTarget = vesselId ?? string.Empty;
            if (_coPilotVesselId == newTarget) return;
            _coPilotVesselId = newTarget;
            if (string.IsNullOrEmpty(_coPilotVesselId) && FlightGlobals.ActiveVessel != null)
            {
                SetVesselPartsKinematic(FlightGlobals.ActiveVessel, false);
            }
            CoopDiagnostics.Info("CoPilot", _net.LocalPlayerId, _coPilotVesselId, $"SetCoPilotTarget -> '{_coPilotVesselId}'");
        }

        public bool IsActingAsCoPilotOn(string vesselId)
        {
            return !string.IsNullOrEmpty(_coPilotVesselId) && _coPilotVesselId == vesselId;
        }

        // A scene switch may only load a remote vessel when its live pose is recent.
        // Loading a stale ProtoVessel spawned the friend's flying ship on the ground,
        // where it exploded three seconds later.
        public bool HasFreshInterpolationTarget(string vesselId, float maxAgeSeconds)
        {
            return !string.IsNullOrEmpty(vesselId)
                && _interpCache.TryGetValue(vesselId, out InterpolationTarget t)
                && t != null
                && t.Body != null
                && (Time.unscaledTime - t.ReceivedUnscaledTime) <= maxAgeSeconds;
        }

        public bool IsRemoteOwned(string vesselId)
        {
            if (_authorities.TryGetValue(vesselId, out int owner))
            {
                return owner != 0 && owner != _net.LocalPlayerId;
            }
            return false;
        }

        public bool HasAuthority(string vesselId)
        {
            if (string.IsNullOrEmpty(vesselId) || IsActingAsCoPilotOn(vesselId))
                return false;

            if (_authorities.TryGetValue(vesselId, out int owner))
            {
                if (owner == _net.LocalPlayerId) return true;
                if (owner != 0) return false;

                if (_localEvaVids.Contains(vesselId) && !_remoteOwners.ContainsKey(vesselId))
                    return true;

                // When owner == 0 (unclaimed / disconnected owner), only our active vessel that wasn't owned remotely can auto-claim
                return FlightGlobals.ActiveVessel != null
                    && FlightGlobals.ActiveVessel.id.ToString() == vesselId
                    && !_remoteOwners.ContainsKey(vesselId);
            }

            if (_localEvaVids.Contains(vesselId) && !_remoteOwners.ContainsKey(vesselId))
                return true;

            // Unknown vessel: only claimable by default if it's our active vessel and not from another player
            return FlightGlobals.ActiveVessel != null
                && FlightGlobals.ActiveVessel.id.ToString() == vesselId
                && !_remoteOwners.ContainsKey(vesselId);
        }

        public bool IsAnyRemoteVesselWithin(double maxMeters)
        {
            if (HighLogic.LoadedScene != GameScenes.FLIGHT || FlightGlobals.ActiveVessel == null) return false;
            Vector3d myPos = FlightGlobals.ActiveVessel.GetWorldPos3D();
            double sqrMax = maxMeters * maxMeters;
            foreach (var kv in _interpCache)
            {
                if (kv.Key == FlightGlobals.ActiveVessel.id.ToString()) continue;
                if (kv.Value.Body != FlightGlobals.ActiveVessel.mainBody) continue;
                if ((kv.Value.GetWorldPos() - myPos).sqrMagnitude <= sqrMax)
                    return true;
            }
            return false;
        }

        public void RequestAuthority(string vesselId, bool claim)
        {
            if (!_net.IsConnected || string.IsNullOrEmpty(vesselId)) return;
            _net.Send(PacketSerializer.FramePacket(PacketType.VesselAuthorityRequest, bw =>
            {
                PacketSerializer.WriteString(bw, vesselId);
                bw.Write(claim);
            }));
        }

        public void SetAuthority(string vesselId, int ownerPlayerId)
        {
            _authorities[vesselId] = ownerPlayerId;
            if (ownerPlayerId == _net.LocalPlayerId || ownerPlayerId == 0)
            {
                _interpCache.Remove(vesselId);
            }
        }

        private static bool IsSyncableVesselType(VesselType vt)
        {
            return vt != VesselType.SpaceObject && vt != VesselType.Unknown;
        }

        // Spent boosters and upper stages are often VesselType.Debris. They must still
        // be synced while flying so the other player sees the rocket and its plume.
        private static bool IsFlyingDebris(Vessel v)
        {
            if (v == null || v.vesselType != VesselType.Debris) return false;
            bool flying = v.situation == Vessel.Situations.FLYING
                || v.situation == Vessel.Situations.SUB_ORBITAL
                || v.situation == Vessel.Situations.ORBITING
                || v.situation == Vessel.Situations.ESCAPING;
            if (!flying) return false;
            if (v.parts != null)
            {
                for (int i = 0; i < v.parts.Count; i++)
                {
                    Part p = v.parts[i];
                    if (p != null && p.FindModuleImplementing<ModuleEngines>() != null)
                        return true;
                }
            }
            return false;
        }

        private static bool IsFlyingDebrisProto(ProtoVessel pv)
        {
            if (pv == null || pv.vesselType != VesselType.Debris) return false;
            return pv.situation == Vessel.Situations.FLYING
                || pv.situation == Vessel.Situations.SUB_ORBITAL
                || pv.situation == Vessel.Situations.ORBITING
                || pv.situation == Vessel.Situations.ESCAPING;
        }

        public bool IsLaunchSiteOccupied(string siteName, out string occupiedBy)
        {
            occupiedBy = string.Empty;
            if (HighLogic.CurrentGame == null) return false;

            string normSite = string.IsNullOrEmpty(siteName) ? "LaunchPad" : siteName;
            CelestialBody home = FlightGlobals.GetHomeBody();

            double siteLat = normSite.IndexOf("Runway", StringComparison.OrdinalIgnoreCase) >= 0 ? -0.0486 : -0.097207;
            double siteLon = normSite.IndexOf("Runway", StringComparison.OrdinalIgnoreCase) >= 0 ? -74.7243 : -74.557677;
            if (PSystemSetup.Instance != null)
            {
                var ls = PSystemSetup.Instance.GetLaunchSite(normSite);
                if (ls != null && ls.Body != null)
                {
                    home = ls.Body;
                    var sp = ls.GetSpawnPoint(normSite);
                    if (sp != null)
                    {
                        siteLat = sp.latitude;
                        siteLon = sp.longitude;
                    }
                }
            }

            Vector3d sitePos = home != null ? home.GetWorldSurfacePosition(siteLat, siteLon, 68.0) : Vector3d.zero;

            if (HighLogic.CurrentGame.flightState?.protoVessels != null)
            {
                for (int i = 0; i < HighLogic.CurrentGame.flightState.protoVessels.Count; i++)
                {
                    ProtoVessel pv = HighLogic.CurrentGame.flightState.protoVessels[i];
                    if (pv == null || !IsSyncableVesselType(pv.vesselType)) continue;
                    string vid = pv.vesselID.ToString();

                    bool isGround = pv.situation == Vessel.Situations.PRELAUNCH || pv.situation == Vessel.Situations.LANDED || pv.situation == Vessel.Situations.SPLASHED;
                    if (!isGround) continue;

                    if (string.Equals(pv.landedAt, normSite, StringComparison.OrdinalIgnoreCase) ||
                        (_remoteLandedAt.TryGetValue(vid, out string rSite) && string.Equals(rSite, normSite, StringComparison.OrdinalIgnoreCase)))
                    {
                        occupiedBy = pv.vesselName;
                        return true;
                    }

                    if (home != null && pv.orbitSnapShot != null && pv.orbitSnapShot.ReferenceBodyIndex == FlightGlobals.Bodies.IndexOf(home) && pv.altitude < 250.0)
                    {
                        Vector3d pvPos = home.GetWorldSurfacePosition(pv.latitude, pv.longitude, pv.altitude);
                        if ((pvPos - sitePos).magnitude < 150.0)
                        {
                            occupiedBy = pv.vesselName;
                            return true;
                        }
                    }
                }
            }
            return false;
        }

        public List<VesselProtoPacket> CaptureAllLocalProtoVessels()
        {
            var result = new List<VesselProtoPacket>();
            if (HighLogic.CurrentGame?.flightState?.protoVessels == null)
                return result;

            foreach (ProtoVessel pv in HighLogic.CurrentGame.flightState.protoVessels)
            {
                if (pv == null || !IsSyncableVesselType(pv.vesselType)) continue;
                // Never seed prelaunch editor vessels from local save to the multiplayer server!
                if (pv.situation == Vessel.Situations.PRELAUNCH && pv.vesselType != VesselType.Station && pv.vesselType != VesselType.Base)
                    continue;

                var node = new ConfigNode("VESSEL");
                pv.Save(node);
                result.Add(new VesselProtoPacket
                {
                    VesselId = pv.vesselID.ToString(),
                    VesselName = pv.vesselName,
                    VesselType = pv.vesselType.ToString(),
                    ModifiedUtc = Planetarium.GetUniversalTime(),
                    ProtoNodeText = node.ToString()
                });
            }
            return result;
        }

        public Func<bool> IsLocalCoPilotAdjustingThrottle { get; set; }
        public Action<float> ApplyAuthoritativeThrottleToInput { get; set; }

        public void Update()
        {
            if (!_net.IsConnected || _isSceneTransitioning) return;
            UpdateSelectedDebrisOrbit();

            if (HighLogic.LoadedScene == GameScenes.TRACKSTATION)
            {
                if (FlightGlobals.Vessels != null)
                {
                    for (int i = 0; i < FlightGlobals.Vessels.Count; i++)
                    {
                        Vessel rv = FlightGlobals.Vessels[i];
                        if (rv != null && rv.precalc != null)
                        {
                            SetRemotePrecalcEnabled(rv, false);
                        }
                    }
                }
                // ScaledMovement (the Tracking Station icon and camera target) reads
                // Vessel.GetWorldPos3D() -> CoMD every LateUpdate. OrbitDriver only refreshes
                // driverTransform, not CoMD, so without this the icon flies away from its own
                // trajectory line while the orbit itself stays correct.
                UpdateUnloadedVesselAnchors(true);
                return;
            }

            if (HighLogic.LoadedScene != GameScenes.FLIGHT) return;

            // Map-view icons and the Tracking Station camera use CoMD as well. Keep
            // unloaded remote vessels glued to their authoritative orbit / surface point.
            UpdateUnloadedVesselAnchors(false);
            ApplyRemoteTelemetryForTrackedVessels();

            // Duplicate Vessel instances and leftover remote debris each render their own
            // orbit line, which showed up as a third/flickering trajectory on the map.
            if (Time.unscaledTime - _lastDedupeTime > 5.0f)
            {
                _lastDedupeTime = Time.unscaledTime;
                DedupeVesselsByGuid();
                DedupeProtoVessels();
                PurgeRemoteDebrisTrajectories();
            }

            Vessel active = FlightGlobals.ActiveVessel;
            if (active != null)
            {
                string vid = active.id.ToString();

                // Detect if locally owned active vessel died/exploded in flight (even if FlightResultsDialog is open)
                if ((active.state == Vessel.State.DEAD || (active.loaded && active.parts != null && active.parts.Count == 0))
                    && HasAuthority(vid) && !IsActingAsCoPilotOn(vid) && Time.unscaledTime > _dockSuppressUntil
                    && !IsRecentlyRemoved(vid))
                {
                    ForgetLocalVessel(vid);
                    SendRemoveById(vid, isDestroyed: active.vesselType != VesselType.EVA);
                }
                else if (active.loaded && active.state != Vessel.State.DEAD)
                {
                    if (!string.IsNullOrEmpty(_coPilotVesselId) && _coPilotVesselId != vid)
                    {
                        _coPilotVesselId = string.Empty;
                    }

                    // T2 Auto-Join: if player switched to a remote-owned vessel via Tracking Station or '[' / ']'
                    if (IsRemoteOwned(vid) && !IsActingAsCoPilotOn(vid))
                    {
                        SetCoPilotTarget(vid);
                        RequestFreshProto(vid);
                        OnAutoJoinedRemoteVessel?.Invoke(vid);
                    }

                    if (!IsActingAsCoPilotOn(vid) && !IsRemoteOwned(vid) && _lastLocalReadyVid != vid)
                    {
                        _lastLocalReadyVid = vid;
                        _lastOwnedVesselId = vid;
                        _lastScienceSig = null;
                        _coPilotVesselId = string.Empty;
                        active.gravityMultiplier = 1.0;
                        if (active.situation != Vessel.Situations.PRELAUNCH)
                            SetVesselPartsKinematic(active, false);
                        SetScienceEventsEnabled(active, true);
                        OnLocalPilotReady?.Invoke();
                    }
                    else if (IsActingAsCoPilotOn(vid))
                    {
                        _lastLocalReadyVid = string.Empty;
                        _lastScienceSig = null;

                        // Runs after FixedUpdate (Vessel.UpdatePosVel) and before LateUpdate (AltitudeTumbler)
                        if (active.mainBody?.pqsController != null && active.mainBody.pqsController.target != active.vesselTransform)
                        {
                            try { active.mainBody.pqsController.SetTarget(active.vesselTransform); } catch { }
                        }
                        if (!active.Splashed && active.mainBody != null && Math.Abs(active.radarAltitude - active.altitude) < 0.01)
                        {
                            double terrainAlt = active.mainBody.TerrainAltitude(active.latitude, active.longitude, false);
                            if (IsFinite(terrainAlt) && terrainAlt > 0.0)
                            {
                                active.radarAltitude = Math.Max(0.0, active.altitude - terrainAlt);
                                if (active.heightFromTerrain < 0f)
                                {
                                    active.terrainAltitude = terrainAlt;
                                    active.pqsAltitude = terrainAlt;
                                }
                            }
                        }

                        // Parts are kinematic on the Co-Pilot client, so KSP's physics-derived
                        // speed fields would otherwise read zero. Keep the navball/speed readouts
                        // fed from the authoritative packet.
                        if (_interpCache.TryGetValue(vid, out var cpTelemetry) && cpTelemetry.Body != null)
                        {
                            ApplyCoPilotTelemetry(active, cpTelemetry);
                        }

                        SetScienceEventsEnabled(active, false);
                    }

                    if (!IsActingAsCoPilotOn(vid) && (!_authorities.TryGetValue(vid, out int owner) || owner == 0))
                    {
                        if (_authorityRequested.Add(vid))
                        {
                            RequestAuthority(vid, true);
                        }
                    }

                    if (HasAuthority(vid))
                    {
                        float now = Time.unscaledTime;

                        if (!IsActingAsCoPilotOn(vid) && now - _lastScienceCheckTime >= 1.0f)
                        {
                            _lastScienceCheckTime = now;
                            string sciSig = ComputePartStateSignature(active);
                            if (_lastScienceSig != null && sciSig != _lastScienceSig && !_pendingProtoSendAt.ContainsKey(vid))
                            {
                                _pendingProtoSendAt[vid] = now + 0.15f;
                            }
                            _lastScienceSig = sciSig;
                        }
                    }
                }
            }

            // Flush debounced ProtoVessel updates (from staging/part breaks/EVA/science) at most once per 0.25s per vessel
            if (_pendingProtoSendAt.Count > 0)
            {
                float nowT = Time.unscaledTime;
                _protoFlushScratch.Clear();
                foreach (var kv in _pendingProtoSendAt)
                {
                    if (nowT >= kv.Value) _protoFlushScratch.Add(kv.Key);
                }
                for (int i = 0; i < _protoFlushScratch.Count; i++)
                {
                    string pvid = _protoFlushScratch[i];
                    _pendingProtoSendAt.Remove(pvid);
                    bool forced = _forceProtoSyncVids.Remove(pvid);
                    if (Guid.TryParse(pvid, out Guid pguid))
                    {
                        Vessel pvV = FindVesselByGuid(pguid);
                        if (pvV != null && pvV.state != Vessel.State.DEAD && (forced || HasAuthority(pvid)))
                        {
                            SendVesselProto(pvV, forced);
                        }
                    }
                }
            }

            // Sync owned debris and secondary stages (4 Hz while local player is on EVA, 1 Hz otherwise)
            float curTime = Time.unscaledTime;
            float secondaryInterval = (active != null && active.vesselType == VesselType.EVA) ? 0.25f : 1.0f;
            if (curTime - _lastDebrisSendUnscaledTime >= secondaryInterval)
            {
                _lastDebrisSendUnscaledTime = curTime;
                if (FlightGlobals.Vessels != null)
                {
                    for (int i = 0; i < FlightGlobals.Vessels.Count; i++)
                    {
                        Vessel otherV = FlightGlobals.Vessels[i];
                        if (otherV == null || otherV == active || otherV.state == Vessel.State.DEAD) continue;
                        if (!IsSyncableVesselType(otherV.vesselType)) continue;
                        string otherId = otherV.id.ToString();
                        if (HasAuthority(otherId))
                        {
                            SendActiveVesselState(otherV);
                        }
                    }
                }
            }
        }

        public void LateUpdate()
        {
            if (HighLogic.LoadedScene != GameScenes.FLIGHT) return;
            if (_isSceneTransitioning || _net == null || !_net.IsConnected) return;
            Vessel active = FlightGlobals.ActiveVessel;
            if (active == null || active.state == Vessel.State.DEAD || !active.loaded) return;
            string vid = active.id.ToString();
            if (!HasAuthority(vid)) return;

            bool nearby = false;
            if (FlightGlobals.VesselsLoaded != null)
            {
                for (int i = 0; i < FlightGlobals.VesselsLoaded.Count; i++)
                {
                    Vessel other = FlightGlobals.VesselsLoaded[i];
                    if (other != null && other != active) { nearby = true; break; }
                }
            }

            float targetInterval = nearby ? 0.05f : 0.15f;
            float fixedDt = Math.Max(0.001f, Time.fixedDeltaTime);
            float interval = Mathf.Max(fixedDt, Mathf.Floor(targetInterval / fixedDt) * fixedDt);
            if (active.parts != null && active.parts.Count > 150)
                interval = Mathf.Max(interval, fixedDt * 5f);

            float now = Time.unscaledTime;
            if (now - _lastStateSendUnscaledTime < interval) return;
            _lastStateSendUnscaledTime = now;
            SendActiveVesselState(active);
        }

        private static CelestialBody FindBodyByName(string bodyName)
        {
            if (string.IsNullOrEmpty(bodyName) || FlightGlobals.Bodies == null) return null;
            for (int i = 0; i < FlightGlobals.Bodies.Count; i++)
            {
                CelestialBody body = FlightGlobals.Bodies[i];
                if (body != null && string.Equals(body.bodyName, bodyName, StringComparison.OrdinalIgnoreCase))
                    return body;
            }
            return null;
        }

        private static void ApplyBodyNameToProto(ProtoVessel proto, string bodyName)
        {
            if (proto?.orbitSnapShot == null) return;
            CelestialBody body = FindBodyByName(bodyName);
            if (body != null)
                proto.orbitSnapShot.ReferenceBodyIndex = FlightGlobals.Bodies.IndexOf(body);
        }

        private static CelestialBody GetVesselBody(Vessel v)
        {
            if (v == null) return null;
            try
            {
                if (v.orbit != null && v.orbit.referenceBody != null) return v.orbit.referenceBody;
            }
            catch { }
            try
            {
                if (v.orbitDriver != null)
                {
                    if (v.orbitDriver.orbit != null && v.orbitDriver.orbit.referenceBody != null)
                        return v.orbitDriver.orbit.referenceBody;
                    if (v.orbitDriver.referenceBody != null)
                        return v.orbitDriver.referenceBody;
                }
            }
            catch { }
            try
            {
                return v.mainBody;
            }
            catch { }
            return null;
        }

        private void ApplyRemoteTelemetryForTrackedVessels()
        {
            if (FlightGlobals.Vessels == null) return;
            Vessel active = FlightGlobals.ActiveVessel;
            for (int i = 0; i < FlightGlobals.Vessels.Count; i++)
            {
                Vessel v = FlightGlobals.Vessels[i];
                if (v == null || v == active) continue;
                if (!_interpCache.TryGetValue(v.id.ToString(), out InterpolationTarget t) || t == null || t.Body == null)
                    continue;
                if (Time.unscaledTime - t.ReceivedUnscaledTime > 2.5f) continue;
                ApplyCoPilotTelemetry(v, t);
            }
        }

        private void UpdateUnloadedVesselAnchors(bool includeAllVessels)
        {
            if (FlightGlobals.Vessels == null) return;
            Vessel active = FlightGlobals.ActiveVessel;

            if (includeAllVessels)
            {
                for (int i = 0; i < FlightGlobals.Vessels.Count; i++)
                {
                    Vessel v = FlightGlobals.Vessels[i];
                    if (v == null || v == active) continue;
                    UpdateUnloadedVesselAnchor(v);
                }
                return;
            }

            // Flight/Map view: include every remote vessel, even before the first state packet
            // has populated _interpCache, otherwise its map icon stays at the planet center.
            for (int i = 0; i < FlightGlobals.Vessels.Count; i++)
            {
                Vessel v = FlightGlobals.Vessels[i];
                if (v == null || v == active) continue;
                string vid = v.id.ToString();
                if (!_interpCache.ContainsKey(vid) && !IsRemoteOwned(vid)) continue;
                UpdateUnloadedVesselAnchor(v);
            }
        }

        private void UpdateUnloadedVesselAnchor(Vessel v)
        {
            if (v == null || v.state == Vessel.State.DEAD) return;

            Vessel active = FlightGlobals.ActiveVessel;
            if (v == active) return;

            string vid = v.id.ToString();
            bool hasInterpTarget = _interpCache.ContainsKey(vid);
            // Loaded vessels are driven either by their own physics (local authority) or by
            // InterpolateRemoteVessels from live packets. Anchoring them from the orbit as
            // well made CoMD and the mesh disagree, so the map icon and the ship itself
            // showed up at different distances. Only anchor loaded vessels without a live
            // interpolation target (stale telemetry fallback).
            if (v.loaded)
            {
                if (HasAuthority(vid)) return;
                if (hasInterpTarget
                    && Time.unscaledTime - _interpCache[vid].ReceivedUnscaledTime <= 2.5f)
                    return;
            }

            CelestialBody body = GetVesselBody(v);
            if (body == null) return;

            bool flying = v.situation == Vessel.Situations.FLYING
                || v.situation == Vessel.Situations.SUB_ORBITAL
                || v.situation == Vessel.Situations.ORBITING
                || v.situation == Vessel.Situations.ESCAPING;

            Vector3d world;
            Orbit orbit = v.orbit;
            if (orbit == null && v.orbitDriver != null) orbit = v.orbitDriver.orbit;
            if (orbit != null && orbit.referenceBody == null) orbit.referenceBody = body;
            if (flying && orbit != null
                && IsValidOrbit(orbit.semiMajorAxis, orbit.eccentricity, orbit.inclination,
                    orbit.LAN, orbit.argumentOfPeriapsis, orbit.meanAnomalyAtEpoch, orbit.epoch))
            {
                world = body.position + orbit.getRelativePositionAtUT(Planetarium.GetUniversalTime()).xzy;
            }
            else
            {
                world = body.GetWorldSurfacePosition(v.latitude, v.longitude, v.altitude);
            }

            if (!IsValidVector3d(world)) return;

            if (v.loaded && v.parts != null && v.parts.Count > 0)
            {
                Quaternion rot = v.vesselTransform != null ? v.vesselTransform.rotation : v.transform.rotation;
                SetVesselWorldPose(v, world, rot);
            }
            else
            {
                v.CoMD = world;
                v.CoM = (Vector3)world;
                if (v.vesselTransform != null)
                {
                    v.vesselTransform.position = world - (Vector3d)(v.vesselTransform.rotation * v.localCoM);
                }
            }

            if (v.orbitDriver != null)
            {
                if (v.orbitDriver.referenceBody != body) v.orbitDriver.referenceBody = body;
                v.orbitDriver.pos = world - body.position;
            }
        }

        public void FixedUpdate()
        {
            if (!_net.IsConnected || HighLogic.LoadedScene != GameScenes.FLIGHT || _isSceneTransitioning) return;
            InterpolateRemoteVessels();
        }

        private void SendActiveVesselState(Vessel v)
        {
            CelestialBody body = v.mainBody;
            if (body == null || !IsSyncableVesselType(v.vesselType)) return;

            string vid = v.id.ToString();
            if (_lastSentSituation.TryGetValue(vid, out var prevSit) && prevSit == Vessel.Situations.PRELAUNCH && v.situation != Vessel.Situations.PRELAUNCH)
            {
                _pendingProtoSendAt[vid] = Time.unscaledTime + 0.1f;
            }
            _lastSentSituation[vid] = v.situation;

            Quaternion invBodyRot = Quaternion.Inverse(body.bodyTransform.rotation);
            Vector3d relPos = invBodyRot * (v.GetWorldPos3D() - body.position);
            Vector3d relVel = invBodyRot * v.srf_velocity;
            Orbit o = v.orbit;
            bool orbitValid = o != null && IsValidOrbit(o.semiMajorAxis, o.eccentricity, o.inclination, o.LAN, o.argumentOfPeriapsis, o.meanAnomalyAtEpoch, o.epoch);
            if (!IsValidVector3d(relPos)) relPos = Vector3d.zero;
            if (!IsValidVector3d(relVel)) relVel = Vector3d.zero;
            Quaternion rawWorldRot = (v.vesselTransform != null) ? (invBodyRot * v.vesselTransform.rotation) : v.srfRelRotation;
            Quaternion srfRot = IsValidQuaternion(rawWorldRot) ? rawWorldRot : Quaternion.identity;
            Vector3 worldAngVel = (v.rootPart != null && v.rootPart.rb != null)
                ? v.rootPart.rb.angularVelocity
                : ((v.vesselTransform != null) ? (v.vesselTransform.rotation * v.angularVelocity) : v.angularVelocity);
            Vector3 relAngVel = invBodyRot * worldAngVel;
            if (!IsFinite(relAngVel.x) || !IsFinite(relAngVel.y) || !IsFinite(relAngVel.z))
                relAngVel = Vector3.zero;

            var pkt = new VesselStatePacket
            {
                VesselId = v.id.ToString(),
                VesselName = v.vesselName,
                OwnerPlayerId = _net.LocalPlayerId,
                SequenceNumber = ++_stateSequenceNumber,
                UniversalTime = Planetarium.GetUniversalTime(),
                MissionTime = v.missionTime,
                SyncMode = v.packed ? VesselSyncMode.OrbitalRails : VesselSyncMode.PhysicsBubble,
                BodyIndex = FlightGlobals.Bodies.IndexOf(body),
                Situation = v.situation.ToString(),
                LandedAt = v.landedAt ?? string.Empty,
                Latitude = IsFinite(v.latitude) ? v.latitude : 0.0,
                Longitude = IsFinite(v.longitude) ? v.longitude : 0.0,
                Altitude = IsFinite(v.altitude) ? v.altitude : 0.0,

                SemiMajorAxis = orbitValid ? o.semiMajorAxis : 0,
                Eccentricity = orbitValid ? o.eccentricity : 0,
                Inclination = orbitValid ? o.inclination : 0,
                LongitudeOfAscendingNode = orbitValid ? o.LAN : 0,
                ArgumentOfPeriapsis = orbitValid ? o.argumentOfPeriapsis : 0,
                MeanAnomalyAtEpoch = orbitValid ? o.meanAnomalyAtEpoch : 0,
                Epoch = orbitValid ? o.epoch : 0,

                PosX = relPos.x, PosY = relPos.y, PosZ = relPos.z,
                VelX = relVel.x, VelY = relVel.y, VelZ = relVel.z,
                RotX = srfRot.x, RotY = srfRot.y, RotZ = srfRot.z, RotW = srfRot.w,
                AngVelX = relAngVel.x, AngVelY = relAngVel.y, AngVelZ = relAngVel.z,

                MainThrottle = v.ctrlState.mainThrottle,
                CurrentStage = v.currentStage,
                SasEnabled = v.ActionGroups[KSPActionGroup.SAS],
                RcsEnabled = v.ActionGroups[KSPActionGroup.RCS],
                GearDown = v.ActionGroups[KSPActionGroup.Gear],
                LightsOn = v.ActionGroups[KSPActionGroup.Light],
                BrakesOn = v.ActionGroups[KSPActionGroup.Brakes]
            };

            ComputeResourceRatios(v, pkt);
            _net.Send(PacketSerializer.SerializeVesselState(pkt));
        }

        private void CacheProvisionalInterpolationTarget(VesselStatePacket pkt, CelestialBody body, Vessel.Situations sit)
        {
            if (body == null || pkt == null) return;
            if (!IsFinite(pkt.Latitude) || !IsFinite(pkt.Longitude) || !IsFinite(pkt.Altitude)) return;

            Vector3d rawRelPos = new Vector3d(pkt.PosX, pkt.PosY, pkt.PosZ);
            Vector3d worldPos;
            if (IsValidVector3d(rawRelPos) && rawRelPos.sqrMagnitude > 1.0)
            {
                worldPos = body.position + body.bodyTransform.rotation * rawRelPos;
                if (sit == Vessel.Situations.LANDED || sit == Vessel.Situations.PRELAUNCH)
                {
                    double localTerrainAlt = body.TerrainAltitude(pkt.Latitude, pkt.Longitude, true);
                    double curAlt = body.GetAltitude(worldPos);
                    if (IsFinite(localTerrainAlt) && IsFinite(curAlt) && curAlt < localTerrainAlt - 0.5)
                        worldPos = body.GetWorldSurfacePosition(pkt.Latitude, pkt.Longitude, localTerrainAlt + 0.15);
                }
            }
            else
            {
                double targetAlt = pkt.Altitude;
                if (sit == Vessel.Situations.LANDED || sit == Vessel.Situations.PRELAUNCH)
                {
                    double localTerrainAlt = body.TerrainAltitude(pkt.Latitude, pkt.Longitude, true);
                    if (IsFinite(localTerrainAlt) && targetAlt < localTerrainAlt + 0.15)
                        targetAlt = localTerrainAlt + 0.15;
                }
                worldPos = body.GetWorldSurfacePosition(pkt.Latitude, pkt.Longitude, targetAlt);
            }

            Quaternion rawRot = new Quaternion(pkt.RotX, pkt.RotY, pkt.RotZ, pkt.RotW);
            if (!IsValidQuaternion(rawRot)) rawRot = Quaternion.identity;
            Quaternion invBodyRot = Quaternion.Inverse(body.bodyTransform.rotation);
            Vector3d bodyRelPos = invBodyRot * (worldPos - body.position);
            Vector3d rawVel = new Vector3d(pkt.VelX, pkt.VelY, pkt.VelZ);
            if (!IsValidVector3d(rawVel)) rawVel = Vector3d.zero;
            if (!IsValidVector3d(worldPos) || !IsValidVector3d(bodyRelPos)) return;

            if (_interpCache.TryGetValue(pkt.VesselId, out InterpolationTarget prev) && prev != null)
            {
                if (pkt.SequenceNumber > 0 && prev.SequenceNumber > 0 && pkt.SequenceNumber <= prev.SequenceNumber) return;
                if (!(pkt.SequenceNumber > 0 && prev.SequenceNumber > 0) && pkt.UniversalTime < prev.PacketUt - 0.05) return;
            }

            Vector3 rawAngVel = new Vector3(pkt.AngVelX, pkt.AngVelY, pkt.AngVelZ);
            if (!IsFinite(rawAngVel.x) || !IsFinite(rawAngVel.y) || !IsFinite(rawAngVel.z))
                rawAngVel = Vector3.zero;

            _interpCache[pkt.VesselId] = new InterpolationTarget
            {
                Body = body,
                BodyRelPos = bodyRelPos,
                BodyRelRot = rawRot,
                BodyRelVel = rawVel,
                BodyRelAngVel = rawAngVel,
                OwnerPlayerId = pkt.OwnerPlayerId,
                SequenceNumber = pkt.SequenceNumber,
                PacketUt = pkt.UniversalTime,
                PingSec = pkt.PingSec,
                ReceivedUnscaledTime = Time.unscaledTime,
                Throttle = pkt.MainThrottle,
                Situation = pkt.Situation,
                KspOrbit = BuildOrbitFromPacket(pkt, body),
                HasOrbit = IsValidOrbit(pkt.SemiMajorAxis, pkt.Eccentricity, pkt.Inclination,
                    pkt.LongitudeOfAscendingNode, pkt.ArgumentOfPeriapsis,
                    pkt.MeanAnomalyAtEpoch, pkt.Epoch),
                Latitude = pkt.Latitude,
                Longitude = pkt.Longitude,
                Altitude = pkt.Altitude,
                Landed = string.Equals(pkt.Situation, "LANDED", StringComparison.OrdinalIgnoreCase),
                Splashed = string.Equals(pkt.Situation, "SPLASHED", StringComparison.OrdinalIgnoreCase),
                SrfRelRotation = rawRot
            };
        }

        private void ComputeResourceRatios(Vessel v, VesselStatePacket pkt)
        {
            string vid = v.id.ToString();
            float now = Time.unscaledTime;
            if (_resourceRatioCache.TryGetValue(vid, out var cached) && now - cached.time < 0.25f)
            {
                pkt.LiquidFuelRatio = cached.lf;
                pkt.OxidizerRatio = cached.ox;
                pkt.ElectricChargeRatio = cached.ec;
                pkt.MonoPropellantRatio = cached.mp;
                return;
            }

            double lfCur = 0, lfMax = 0;
            double oxCur = 0, oxMax = 0;
            double ecCur = 0, ecMax = 0;
            double mpCur = 0, mpMax = 0;

            int emptyCount = 0;
            for (int i = 0; i < v.parts.Count; i++)
            {
                Part p = v.parts[i];
                for (int r = 0; r < p.Resources.Count; r++)
                {
                    PartResource res = p.Resources[r];
                    if (res.maxAmount > 0 && res.amount <= 0.001)
                        emptyCount++;
                    if (res.info.name == "LiquidFuel") { lfCur += res.amount; lfMax += res.maxAmount; }
                    else if (res.info.name == "Oxidizer") { oxCur += res.amount; oxMax += res.maxAmount; }
                    else if (res.info.name == "ElectricCharge") { ecCur += res.amount; ecMax += res.maxAmount; }
                    else if (res.info.name == "MonoPropellant") { mpCur += res.amount; mpMax += res.maxAmount; }
                }
            }

            if (_lastEmptyResourceCount.TryGetValue(vid, out int prevEmpty) && emptyCount > prevEmpty)
            {
                // A tank or SRB just ran dry: broadcast exact per-part ProtoVessel resources immediately
                _pendingProtoSendAt[vid] = now + 0.05f;
            }
            _lastEmptyResourceCount[vid] = emptyCount;

            pkt.LiquidFuelRatio = lfMax > 0 ? (float)(lfCur / lfMax) : 0f;
            pkt.OxidizerRatio = oxMax > 0 ? (float)(oxCur / oxMax) : 0f;
            pkt.ElectricChargeRatio = ecMax > 0 ? (float)(ecCur / ecMax) : 0f;
            pkt.MonoPropellantRatio = mpMax > 0 ? (float)(mpCur / mpMax) : 0f;
            _resourceRatioCache[vid] = (pkt.LiquidFuelRatio, pkt.OxidizerRatio, pkt.ElectricChargeRatio, pkt.MonoPropellantRatio, now);
        }

        public void HandleRemoteVesselState(VesselStatePacket pkt)
        {
            if (pkt == null || string.IsNullOrEmpty(pkt.VesselId)) return;
            if (IsQuarantined(pkt.VesselId)) return;
            if (pkt.OwnerPlayerId == _net.LocalPlayerId) return;

            // Never touch Vessel objects in the Editor or Space Center. KSP's editor has no
            // flight physics, and spawning remote vessels there corrupts the craft/crew UI
            // (this was the cause of the VAB crew-tab crash). ProtoVessels are cached by
            // HandleRemoteProtoVessel instead, which is enough for pad occupancy checks.
            if (HighLogic.LoadedScene != GameScenes.FLIGHT && HighLogic.LoadedScene != GameScenes.TRACKSTATION)
                return;

            // Never override a vessel we currently control as its true Pilot / authority owner
            bool isCoPilot = IsActingAsCoPilotOn(pkt.VesselId);
            bool locallyPilotingActive = FlightGlobals.ActiveVessel != null
                && FlightGlobals.ActiveVessel.id.ToString() == pkt.VesselId
                && !isCoPilot;
            if (_authorities.TryGetValue(pkt.VesselId, out int knownOwner) && knownOwner == _net.LocalPlayerId && !isCoPilot)
                return;
            if (locallyPilotingActive && knownOwner == 0)
                return;

            if (pkt.OwnerPlayerId != 0 && pkt.OwnerPlayerId != _net.LocalPlayerId)
            {
                _authorities[pkt.VesselId] = pkt.OwnerPlayerId;
                _remoteOwners[pkt.VesselId] = pkt.OwnerPlayerId;
            }
            _remoteLandedAt[pkt.VesselId] = pkt.LandedAt ?? string.Empty;

            if (!Guid.TryParse(pkt.VesselId, out Guid guid)) return;

            CelestialBody body = FindBodyByName(pkt.BodyName);
            if (body == null && pkt.BodyIndex >= 0 && pkt.BodyIndex < FlightGlobals.Bodies.Count)
                body = FlightGlobals.Bodies[pkt.BodyIndex];
            if (body == null) return;

            Enum.TryParse(pkt.Situation, out Vessel.Situations sit);

            // Reject stale/out-of-order packets BEFORE touching ProtoVessel or Orbit.
            // Previously the orbit was updated first and the stale check happened later,
            // which made the friend's M-map trajectory flicker backwards on packet reordering.
            if (_interpCache.TryGetValue(pkt.VesselId, out InterpolationTarget stalePrev)
                && stalePrev != null && stalePrev.Body == body
                && stalePrev.OwnerPlayerId == pkt.OwnerPlayerId)
            {
                bool staleSeq = pkt.SequenceNumber > 0 && stalePrev.SequenceNumber > 0
                    && pkt.SequenceNumber <= stalePrev.SequenceNumber;
                bool staleUt = !(pkt.SequenceNumber > 0 && stalePrev.SequenceNumber > 0)
                    && pkt.UniversalTime < stalePrev.PacketUt - 0.05;
                if (staleSeq || staleUt) return;
            }

            // 1. Locate or update ProtoVessel directly in flightState (for Tracking Station, Map, and Scene Loads)
            ProtoVessel pv = null;
            if (HighLogic.CurrentGame?.flightState?.protoVessels != null)
            {
                pv = HighLogic.CurrentGame.flightState.protoVessels.Find(p => p.vesselID == guid);
                if (pv != null)
                {
                    if (IsFinite(pkt.Latitude)) pv.latitude = pkt.Latitude;
                    if (IsFinite(pkt.Longitude)) pv.longitude = pkt.Longitude;
                    if (IsFinite(pkt.Altitude)) pv.altitude = pkt.Altitude;
                    pv.situation = sit;
                    pv.landed = (sit == Vessel.Situations.LANDED || sit == Vessel.Situations.PRELAUNCH);
                    pv.splashed = (sit == Vessel.Situations.SPLASHED);

                    // Always clear landedAt on remote vessels so KSP never blocks VAB launches
                    pv.landedAt = string.Empty;
                    pv.displaylandedAt = string.Empty;

                    // Ensure orbitSnapShot is always synced for Tracking Station and scene transitions
                    if (pv.orbitSnapShot == null && body != null)
                    {
                        try { pv.orbitSnapShot = new OrbitSnapshot(body); } catch { }
                    }
                    if (pv.orbitSnapShot != null && IsValidOrbit(pkt.SemiMajorAxis, pkt.Eccentricity, pkt.Inclination, pkt.LongitudeOfAscendingNode, pkt.ArgumentOfPeriapsis, pkt.MeanAnomalyAtEpoch, pkt.Epoch))
                    {
                        pv.orbitSnapShot.semiMajorAxis = pkt.SemiMajorAxis;
                        pv.orbitSnapShot.eccentricity = pkt.Eccentricity;
                        pv.orbitSnapShot.inclination = pkt.Inclination;
                        pv.orbitSnapShot.argOfPeriapsis = pkt.ArgumentOfPeriapsis;
                        pv.orbitSnapShot.LAN = pkt.LongitudeOfAscendingNode;
                        pv.orbitSnapShot.meanAnomalyAtEpoch = pkt.MeanAnomalyAtEpoch;
                        pv.orbitSnapShot.epoch = pkt.Epoch;
                        pv.orbitSnapShot.ReferenceBodyIndex = FlightGlobals.Bodies.IndexOf(body);
                    }
                    else if (pv.orbitSnapShot != null && (sit == Vessel.Situations.FLYING || sit == Vessel.Situations.SUB_ORBITAL || sit == Vessel.Situations.ORBITING || sit == Vessel.Situations.ESCAPING)
                        && IsFinite(pkt.Latitude) && IsFinite(pkt.Longitude) && IsFinite(pkt.Altitude))
                    {
                        try
                        {
                            Quaternion invBR = Quaternion.Inverse(body.bodyTransform.rotation);
                            Vector3d wp = body.GetWorldSurfacePosition(pkt.Latitude, pkt.Longitude, pkt.Altitude);
                            Vector3d wVel = body.bodyTransform.rotation * new Vector3d(pkt.VelX, pkt.VelY, pkt.VelZ) + body.getRFrmVel(wp);
                            if (IsValidVector3d(wp) && IsValidVector3d(wVel) && wVel.sqrMagnitude > 1.0)
                            {
                                var liveO = new Orbit();
                                liveO.UpdateFromStateVectors((wp - body.position).xzy, wVel.xzy, body, Planetarium.GetUniversalTime());
                                if (IsValidOrbit(liveO.semiMajorAxis, liveO.eccentricity, liveO.inclination, liveO.LAN, liveO.argumentOfPeriapsis, liveO.meanAnomalyAtEpoch, liveO.epoch))
                                    pv.orbitSnapShot = new OrbitSnapshot(liveO);
                            }
                        }
                        catch { }
                    }
                }
            }

            Vessel v = FlightGlobals.Vessels != null ? FlightGlobals.Vessels.Find(x => x.id == guid) : null;
            if (v != null && (v.state == Vessel.State.DEAD || (v.loaded && v.parts != null && v.parts.Count == 0)) && v != FlightGlobals.ActiveVessel)
            {
                try { v.Die(); } catch { }
                v = null;
            }

            // CRITICAL: never create/load a Vessel from a state packet. ProtoVessel.Load used to
            // spawn a packed vessel at stale lat/lon (often the LaunchPad) and KSP's Vessel.Update
            // could unpack it next to the local player, causing the mysterious pad explosion.
            // The proto handler creates the Vessel only after the proto itself is sanitized, and
            // InterpolateRemoteVessels loads it at the validated live position.
            if (v == null)
            {
                CacheProvisionalInterpolationTarget(pkt, body, sit);
                if (pkt.OwnerPlayerId != 0 && (!_lastProtoRequestedAt.TryGetValue(pkt.VesselId, out float lastReq) || Time.unscaledTime - lastReq > 2.0f))
                {
                    _lastProtoRequestedAt[pkt.VesselId] = Time.unscaledTime;
                    RequestFreshProto(pkt.VesselId);
                }
                return;
            }

            // 2. Keep vessel coordinates, name, and situation consistent across all scenes
            if (!string.IsNullOrEmpty(pkt.VesselName))
            {
                v.vesselName = pkt.VesselName;
                if (v.protoVessel != null) v.protoVessel.vesselName = pkt.VesselName;
            }
            if (IsFinite(pkt.Latitude)) v.latitude = pkt.Latitude;
            if (IsFinite(pkt.Longitude)) v.longitude = pkt.Longitude;
            if (IsFinite(pkt.Altitude)) v.altitude = pkt.Altitude;
            bool situationChanged = v.situation != sit;
            v.situation = sit;
            v.Landed = (sit == Vessel.Situations.LANDED || sit == Vessel.Situations.PRELAUNCH);
            v.Splashed = (sit == Vessel.Situations.SPLASHED);

            if (v.protoVessel != null)
            {
                v.protoVessel.latitude = v.latitude;
                v.protoVessel.longitude = v.longitude;
                v.protoVessel.altitude = v.altitude;
                v.protoVessel.situation = sit;
                v.protoVessel.landed = (sit == Vessel.Situations.LANDED || sit == Vessel.Situations.PRELAUNCH);
                v.protoVessel.splashed = (sit == Vessel.Situations.SPLASHED);
                v.protoVessel.landedAt = string.Empty;
                v.protoVessel.displaylandedAt = string.Empty;
                v.landedAt = string.Empty;
                v.displaylandedAt = string.Empty;
            }

            ApplyResourceRatios(v, pkt);

            // Apply discrete stage and control states (never force-deploy parachutes in space; ensure multi-action stage parts activate cleanly)
            if (isCoPilot && v.loaded && pkt.CurrentStage < v.currentStage && v.parts != null)
            {
                int prevStage = v.currentStage;
                int steps = Math.Min(8, prevStage - pkt.CurrentStage);
                for (int s = 0; s < steps; s++)
                {
                    try { KSP.UI.Screens.StageManager.ActivateNextStage(); } catch { break; }
                }
                for (int i = 0; i < v.parts.Count; i++)
                {
                    Part p = v.parts[i];
                    if (p == null || p.inverseStage < pkt.CurrentStage || p.inverseStage >= prevStage) continue;
                    if (p.State != PartStates.IDLE) continue;
                    bool isUnsafeChute = p.FindModuleImplementing<ModuleParachute>() != null && v.staticPressurekPa < 0.04;
                    bool isClamp = p.FindModuleImplementing<LaunchClamp>() != null || p.name.Contains("launchClamp");
                    if (!isUnsafeChute && !isClamp)
                    {
                        try { p.force_activate(); } catch { }
                    }
                }
            }
            int previousStage = v.currentStage;
            v.currentStage = pkt.CurrentStage;
            if (!isCoPilot || IsLocalCoPilotAdjustingThrottle == null || !IsLocalCoPilotAdjustingThrottle())
            {
                v.ctrlState.mainThrottle = pkt.MainThrottle;
                if (isCoPilot)
                    ApplyAuthoritativeThrottleToInput?.Invoke(pkt.MainThrottle);
            }
            if (ShouldSuppressRemoteActionGroup == null || !ShouldSuppressRemoteActionGroup(KSPActionGroup.SAS))
            {
                v.ActionGroups.SetGroup(KSPActionGroup.SAS, pkt.SasEnabled);
                if (isCoPilot && v.Autopilot != null)
                {
                    if (pkt.SasEnabled && !v.Autopilot.Enabled)
                        try { v.Autopilot.Enable(); } catch { }
                    else if (!pkt.SasEnabled && v.Autopilot.Enabled)
                        try { v.Autopilot.Disable(); } catch { }
                }
            }
            if (ShouldSuppressRemoteActionGroup == null || !ShouldSuppressRemoteActionGroup(KSPActionGroup.RCS))
                v.ActionGroups.SetGroup(KSPActionGroup.RCS, pkt.RcsEnabled);
            if (ShouldSuppressRemoteActionGroup == null || !ShouldSuppressRemoteActionGroup(KSPActionGroup.Gear))
                v.ActionGroups.SetGroup(KSPActionGroup.Gear, pkt.GearDown);
            if (ShouldSuppressRemoteActionGroup == null || !ShouldSuppressRemoteActionGroup(KSPActionGroup.Light))
                v.ActionGroups.SetGroup(KSPActionGroup.Light, pkt.LightsOn);
            if (ShouldSuppressRemoteActionGroup == null || !ShouldSuppressRemoteActionGroup(KSPActionGroup.Brakes))
                v.ActionGroups.SetGroup(KSPActionGroup.Brakes, pkt.BrakesOn);
            if (isCoPilot)
                OnActionGroupsApplied?.Invoke(v);

            // Activate engine modules and plumes when throttle or stage actually changes.
            bool engineDirty = !_lastAppliedEngineState.TryGetValue(pkt.VesselId, out var prevEng)
                || Math.Abs(prevEng.throttle - pkt.MainThrottle) > 0.01f
                || prevEng.stage != pkt.CurrentStage;

            if (engineDirty && v.loaded && v.parts != null)
            {
                _lastAppliedEngineState[pkt.VesselId] = (pkt.MainThrottle, pkt.CurrentStage);
                bool noFuel = pkt.MainThrottle <= 0.001f
                    || (pkt.LiquidFuelRatio <= 0.001f && pkt.OxidizerRatio <= 0.001f && pkt.MonoPropellantRatio <= 0.001f);
                for (int i = 0; i < v.parts.Count; i++)
                {
                    Part p = v.parts[i];
                    if (p == null || p.Modules == null) continue;
                    bool stageActive = isCoPilot
                        ? (p.inverseStage == pkt.CurrentStage || (p.inverseStage > pkt.CurrentStage && p.State == PartStates.ACTIVE))
                        : (p.inverseStage >= pkt.CurrentStage);
                    for (int m = 0; m < p.Modules.Count; m++)
                    {
                        // ModuleEnginesFX derives from ModuleEngines, so this one branch covers both.
                        if (!(p.Modules[m] is ModuleEngines me)) continue;

                        if (isCoPilot)
                            me.thrustPercentage = 0f;

                        if (noFuel || !stageActive)
                        {
                            // The owner cut throttle or ran out of fuel. Shut the remote
                            // engine down instead of leaving its old plume running.
                            if (me.EngineIgnited)
                            {
                                try { me.Shutdown(); } catch { }
                            }
                            me.currentThrottle = 0f;
                        }
                        else
                        {
                            if (!me.EngineIgnited)
                            {
                                try { me.Activate(); } catch { }
                            }
                            me.currentThrottle = pkt.MainThrottle;
                        }
                    }
                }

                // A remote non-active ship cannot use the global StageManager. Force-activate
                // the parts between the old and the new stage so boosters separate and the
                // next engines ignite on this client too.
                if (!isCoPilot && pkt.CurrentStage < previousStage && v.parts != null)
                {
                    for (int i = 0; i < v.parts.Count; i++)
                    {
                        Part p = v.parts[i];
                        if (p == null || p.State != PartStates.IDLE) continue;
                        if (p.inverseStage < pkt.CurrentStage || p.inverseStage >= previousStage) continue;
                        bool isUnsafeChute = p.FindModuleImplementing<ModuleParachute>() != null && v.staticPressurekPa < 0.04;
                        bool isClamp = p.FindModuleImplementing<LaunchClamp>() != null || p.name.Contains("launchClamp");
                        if (!isUnsafeChute && !isClamp)
                        {
                            try { p.force_activate(); } catch { }
                        }
                    }
                }

                DriveRemoteEngineEffects(v, pkt.MainThrottle, pkt.CurrentStage);
            }

            // Plumes must be refreshed even when throttle/stage did not change; otherwise
            // the first FXUpdate can extinguish a plume that was just created.
            if (v.loaded)
                DriveRemoteEngineEffects(v, pkt.MainThrottle, pkt.CurrentStage);

            // Ensure discovery info and native OrbitRenderer (never manually call MapObject.Create at (0,0,0)!)
            if (IsSyncableVesselType(v.vesselType))
            {
                EnsureRemoteDiscovered(v);
            }
            bool isFlightOrOrbit = sit == Vessel.Situations.FLYING || sit == Vessel.Situations.SUB_ORBITAL || sit == Vessel.Situations.ORBITING || sit == Vessel.Situations.ESCAPING;
            bool selectedDebris = IsSelectedDebris(v);
            bool remoteDebris = v.vesselType == VesselType.Debris && pkt.OwnerPlayerId != _net.LocalPlayerId;
            bool addedRenderer = EnsureOrbitRenderer(v, !remoteDebris || selectedDebris);
            ApplyRemoteOrbitColor(v, pkt.OwnerPlayerId);
            if (v.vesselType == VesselType.EVA || (remoteDebris && !selectedDebris))
            {
                if (v.orbitDriver?.Renderer != null)
                    v.orbitDriver.Renderer.drawMode = OrbitRendererBase.DrawMode.OFF;
            }
            else if (isFlightOrOrbit && v.orbitDriver?.Renderer != null && v.orbitDriver.Renderer.drawMode == OrbitRendererBase.DrawMode.OFF)
            {
                v.orbitDriver.Renderer.drawMode = OrbitRendererBase.DrawMode.REDRAW_AND_RECALCULATE;
            }

            if (v.orbit != null && v.orbit.referenceBody == null)
            {
                v.orbit.referenceBody = body;
            }
            if (v.orbitDriver != null && v.orbitDriver.referenceBody != body)
            {
                v.orbitDriver.referenceBody = body;
            }

            // Prevent VesselPrecalculate/Vessel.CheckKill from destroying packed atmospheric vessels (<23km) in Tracking Station or outside bubble
            if (v != FlightGlobals.ActiveVessel && v.precalc != null)
            {
                bool disablePrecalc = HighLogic.LoadedScene == GameScenes.TRACKSTATION || !v.loaded || v.packed;
                SetRemotePrecalcEnabled(v, !disablePrecalc);
            }

            // 3. Orbit math for Tracking Station & Map View (throttled when coasting to prevent trajectory flickering!)
            if (isFlightOrOrbit && v.orbit != null && pkt.SemiMajorAxis > 100.0 && IsValidOrbit(pkt.SemiMajorAxis, pkt.Eccentricity, pkt.Inclination, pkt.LongitudeOfAscendingNode, pkt.ArgumentOfPeriapsis, pkt.MeanAnomalyAtEpoch, pkt.Epoch))
            {
                float nowOrb = Time.unscaledTime;
                float orbAge = _lastOrbitSync.TryGetValue(pkt.VesselId, out var prevOrb) ? (nowOrb - prevOrb.time) : 999f;
                float minActiveOrbInterval = (HighLogic.LoadedScene == GameScenes.TRACKSTATION) ? 0.15f : 0.25f;
                bool shouldUpdateOrbit = orbAge >= 1.5f
                    || (orbAge >= minActiveOrbInterval && (pkt.MainThrottle > 0.01f
                        || Math.Abs(pkt.SemiMajorAxis - prevOrb.sma) > Math.Max(50.0, Math.Abs(prevOrb.sma) * 0.001)
                        || Math.Abs(pkt.Eccentricity - prevOrb.ecc) > 0.001
                        || Math.Abs(pkt.Inclination - prevOrb.inc) > 0.05));

                if (shouldUpdateOrbit)
                {
                    _lastOrbitSync[pkt.VesselId] = (pkt.SemiMajorAxis, pkt.Eccentricity, pkt.Inclination, nowOrb);
                    if (v.orbit.referenceBody != body)
                    {
                        v.orbit.referenceBody = body;
                    }
                    bool orbitRebased = false;
                    Vector3d stRel = new Vector3d(pkt.PosX, pkt.PosY, pkt.PosZ);
                    Vector3d stVel = new Vector3d(pkt.VelX, pkt.VelY, pkt.VelZ);
                    if (IsValidVector3d(stRel) && IsValidVector3d(stVel) && stVel.sqrMagnitude > 1.0)
                    {
                        try
                        {
                            Vector3d stWorld = body.position + body.bodyTransform.rotation * stRel;
                            Vector3d stWVel = body.bodyTransform.rotation * stVel + body.getRFrmVel(stWorld);
                            var liveOrbit = new Orbit();
                            liveOrbit.UpdateFromStateVectors((stWorld - body.position).xzy, stWVel.xzy, body, Planetarium.GetUniversalTime());
                            if (IsValidOrbit(liveOrbit.semiMajorAxis, liveOrbit.eccentricity, liveOrbit.inclination, liveOrbit.LAN, liveOrbit.argumentOfPeriapsis, liveOrbit.meanAnomalyAtEpoch, liveOrbit.epoch))
                            {
                                v.orbit.SetOrbit(
                                    liveOrbit.inclination,
                                    liveOrbit.eccentricity,
                                    liveOrbit.semiMajorAxis,
                                    liveOrbit.LAN,
                                    liveOrbit.argumentOfPeriapsis,
                                    liveOrbit.meanAnomalyAtEpoch,
                                    liveOrbit.epoch,
                                    body);
                                orbitRebased = true;
                            }
                        }
                        catch { }
                    }
                    if (!orbitRebased)
                    {
                        double localUt = Planetarium.GetUniversalTime();
                        double lanFix = GetLmpLanFixFactor(v, body, pkt.UniversalTime, localUt);
                        double maFix = GetLmpMeanAnomalyFixFactor(v, pkt.UniversalTime, localUt);
                        v.orbit.SetOrbit(
                            pkt.Inclination,
                            pkt.Eccentricity,
                            pkt.SemiMajorAxis,
                            pkt.LongitudeOfAscendingNode + lanFix,
                            pkt.ArgumentOfPeriapsis,
                            pkt.MeanAnomalyAtEpoch + maFix,
                            pkt.Epoch,
                            body);
                    }

                    if (v.protoVessel != null)
                    {
                        v.protoVessel.orbitSnapShot = new OrbitSnapshot(v.orbit);
                    }

                    if (!v.loaded && v.orbitDriver != null)
                    {
                        if (v.orbitDriver.referenceBody != body)
                            v.orbitDriver.referenceBody = body;
                        if (v.orbitDriver.updateMode == OrbitDriver.UpdateMode.IDLE)
                            v.orbitDriver.SetOrbitMode(OrbitDriver.UpdateMode.UPDATE);
                        v.orbitDriver.updateFromParameters();

                        Vector3d orbWorld = body.position + v.orbit.getRelativePositionAtUT(Planetarium.GetUniversalTime()).xzy;
                        if (IsValidVector3d(orbWorld))
                        {
                            v.orbitDriver.pos = orbWorld - body.position;
                            v.CoMD = orbWorld;
                            v.CoM = (Vector3)orbWorld;
                            if (v.vesselTransform != null)
                                v.vesselTransform.position = orbWorld;
                        }
                    }
                }
            }
            else if (!isFlightOrOrbit)
            {
                // Landed / Prelaunch craft: use GetWorldSurfacePosition (includes CelestialBody rotation, unlike GetRelSurfacePosition!)
                if (v.orbitDriver != null)
                {
                    if (!v.loaded)
                        v.orbitDriver.SetOrbitMode(OrbitDriver.UpdateMode.IDLE);
                    Vector3d srfWorld = body.GetWorldSurfacePosition(v.latitude, v.longitude, v.altitude);
                    if (IsValidVector3d(srfWorld))
                    {
                        v.orbitDriver.pos = srfWorld - body.position;
                        if (!v.loaded)
                        {
                            v.CoMD = srfWorld;
                            v.CoM = (Vector3)srfWorld;
                            if (v.vesselTransform != null)
                                v.vesselTransform.position = srfWorld;
                        }
                    }
                    if (v.orbitDriver.Renderer != null)
                    {
                        v.orbitDriver.Renderer.drawMode = OrbitRendererBase.DrawMode.OFF;
                    }
                }
            }
            else if (!v.loaded && v.orbitDriver != null)
            {
                // Unloaded flying craft with initial sub-100m SMA: use GetWorldSurfacePosition with planet rotation applied
                if (v.orbitDriver.updateMode == OrbitDriver.UpdateMode.IDLE)
                    v.orbitDriver.SetOrbitMode(OrbitDriver.UpdateMode.UPDATE);
                Vector3d srfWorld = body.GetWorldSurfacePosition(v.latitude, v.longitude, v.altitude);
                if (IsValidVector3d(srfWorld))
                {
                    v.orbitDriver.pos = srfWorld - body.position;
                    v.CoMD = srfWorld;
                    v.CoM = (Vector3)srfWorld;
                    if (v.vesselTransform != null)
                        v.vesselTransform.position = srfWorld;
                }
            }

            if (addedRenderer && HighLogic.LoadedScene == GameScenes.TRACKSTATION)
            {
                RefreshTrackingStationList();
            }

            // 4. Physical Bubble Interpolation Target (body-relative to survive FloatingOrigin shifts)
            if (!IsFinite(pkt.Latitude) || !IsFinite(pkt.Longitude) || !IsFinite(pkt.Altitude)) return;
            Vector3d rawRelPos = new Vector3d(pkt.PosX, pkt.PosY, pkt.PosZ);
            Vector3d worldPos;
            if (IsValidVector3d(rawRelPos) && rawRelPos.sqrMagnitude > 1.0)
            {
                worldPos = body.position + body.bodyTransform.rotation * rawRelPos;
                if (sit == Vessel.Situations.LANDED || sit == Vessel.Situations.PRELAUNCH)
                {
                    double localTerrainAlt = body.TerrainAltitude(pkt.Latitude, pkt.Longitude, true);
                    double curAlt = body.GetAltitude(worldPos);
                    double padMargin = (v.vesselType == VesselType.EVA) ? -0.1 : 0.15;
                    if (IsFinite(localTerrainAlt) && IsFinite(curAlt) && curAlt < localTerrainAlt - 0.5)
                        worldPos = body.GetWorldSurfacePosition(pkt.Latitude, pkt.Longitude, localTerrainAlt + padMargin);
                }
            }
            else
            {
                double targetAlt = pkt.Altitude;
                if (sit == Vessel.Situations.LANDED || sit == Vessel.Situations.PRELAUNCH)
                {
                    double localTerrainAlt = body.TerrainAltitude(pkt.Latitude, pkt.Longitude, true);
                    double padMargin = (v.vesselType == VesselType.EVA) ? -0.1 : 0.15;
                    if (IsFinite(localTerrainAlt) && targetAlt < localTerrainAlt + padMargin)
                        targetAlt = localTerrainAlt + padMargin;
                }
                worldPos = body.GetWorldSurfacePosition(pkt.Latitude, pkt.Longitude, targetAlt);
            }
            Quaternion rawRot = new Quaternion(pkt.RotX, pkt.RotY, pkt.RotZ, pkt.RotW);
            if (!IsValidQuaternion(rawRot)) rawRot = Quaternion.identity;
            string vid = v.id.ToString();
            if (_lastSentSituation.TryGetValue(vid, out var prevSit) && prevSit == Vessel.Situations.PRELAUNCH && v.situation != Vessel.Situations.PRELAUNCH)
            {
                _pendingProtoSendAt[vid] = Time.unscaledTime + 0.1f;
            }
            _lastSentSituation[vid] = v.situation;

            Quaternion invBodyRot = Quaternion.Inverse(body.bodyTransform.rotation);
            Vector3d bodyRelPos = invBodyRot * (worldPos - body.position);
            Vector3d rawVel = new Vector3d(pkt.VelX, pkt.VelY, pkt.VelZ);
            if (!IsValidVector3d(rawVel)) rawVel = Vector3d.zero;
            if (!IsValidVector3d(worldPos) || !IsValidVector3d(bodyRelPos)) return;

            bool hasPrev = _interpCache.TryGetValue(pkt.VesselId, out InterpolationTarget prevTarget);
            // Reject stale/out-of-order packets on the same celestial body and owner (use monotonic SequenceNumber when available so Revert UT rewind works)
            if (hasPrev && prevTarget != null && prevTarget.Body == body && prevTarget.OwnerPlayerId == pkt.OwnerPlayerId)
            {
                bool staleBySeq = pkt.SequenceNumber > 0 && prevTarget.SequenceNumber > 0 && pkt.SequenceNumber <= prevTarget.SequenceNumber;
                bool staleByUt = !(pkt.SequenceNumber > 0 && prevTarget.SequenceNumber > 0) && pkt.UniversalTime < prevTarget.PacketUt - 0.05;
                if (staleBySeq || staleByUt)
                {
                    return;
                }
            }

            // Detect SOI change: reset interpolation & orbit sync cleanly instead of interpolating across bodies
            bool soiChanged = hasPrev && prevTarget != null && prevTarget.Body != body;
            if (soiChanged)
            {
                _lastOrbitSync.Remove(pkt.VesselId);
                CoopDiagnostics.Info("SOI", pkt.OwnerPlayerId, pkt.VesselId, $"SOI changed -> {body.name}");
            }
            bool firstPacket = !hasPrev || soiChanged;

            // W2 Kraken Jump Filter: discard physically impossible single-tick teleports (> 50km/s artifact).
            // However, a fresh EVA Kerbal / a vessel whose very first packet was saved at (0,0,0)
            // must be allowed to resync: otherwise every subsequent correct packet looks like a
            // 600km "jump" and gets discarded forever, leaving the Kerbal invisible at the origin.
            bool highWarpActive = TimeWarp.fetch != null && TimeWarp.CurrentRate > 1f && TimeWarp.WarpMode == TimeWarp.Modes.HIGH;
            if (!highWarpActive && !firstPacket && prevTarget != null && prevTarget.Body == body)
            {
                float age = Time.unscaledTime - prevTarget.ReceivedUnscaledTime;
                if (age >= 0f && age < 2.0f)
                {
                    double dt = Math.Max(0.05, age);
                    double jumpDist = (bodyRelPos - prevTarget.BodyRelPos).magnitude;
                    double maxPlausible = Math.Max(5000.0, (prevTarget.BodyRelVel.magnitude + rawVel.magnitude + 2000.0) * dt * 3.0);
                    Vector3d prevWorld = prevTarget.GetWorldPos();
                    bool prevInvalid = prevTarget.BodyRelPos.sqrMagnitude < 1.0
                        || prevWorld.sqrMagnitude < 1.0e6
                        || (prevWorld - body.position).sqrMagnitude < 1.0;
                    bool isEva = v.vesselType == VesselType.EVA;
                    if (jumpDist > maxPlausible)
                    {
                        bool acceptResync = isEva || !v.loaded || prevInvalid || age > 0.5f || prevTarget.SequenceNumber == 0;
                        if (acceptResync)
                        {
                            CoopDiagnostics.Info("W2", pkt.OwnerPlayerId, pkt.VesselId,
                                $"Accepted resync {jumpDist:F0}m (eva={isEva}, loaded={v.loaded}, prevInvalid={prevInvalid}, age={age:F2}s)");
                        }
                        else
                        {
                            CoopDiagnostics.Throttled($"jump_{pkt.VesselId}", 2f, "W2", pkt.OwnerPlayerId, pkt.VesselId, $"Discarded jump {jumpDist:F0}m");
                            return;
                        }
                    }
                }
            }
            Vector3 rawAngVel = new Vector3(pkt.AngVelX, pkt.AngVelY, pkt.AngVelZ);
            if (!IsFinite(rawAngVel.x) || !IsFinite(rawAngVel.y) || !IsFinite(rawAngVel.z))
                rawAngVel = Vector3.zero;
            var newTarget = new InterpolationTarget
            {
                Body = body,
                BodyRelPos = bodyRelPos,
                BodyRelRot = rawRot,
                BodyRelVel = rawVel,
                BodyRelAngVel = rawAngVel,
                OwnerPlayerId = pkt.OwnerPlayerId,
                SequenceNumber = pkt.SequenceNumber,
                PacketUt = pkt.UniversalTime,
                PingSec = pkt.PingSec,
                ReceivedUnscaledTime = Time.unscaledTime,
                Throttle = pkt.MainThrottle,
                Situation = pkt.Situation,
                KspOrbit = BuildOrbitFromPacket(pkt, body),
                HasOrbit = IsValidOrbit(pkt.SemiMajorAxis, pkt.Eccentricity, pkt.Inclination,
                    pkt.LongitudeOfAscendingNode, pkt.ArgumentOfPeriapsis,
                    pkt.MeanAnomalyAtEpoch, pkt.Epoch),
                Latitude = pkt.Latitude,
                Longitude = pkt.Longitude,
                Altitude = pkt.Altitude,
                Landed = string.Equals(pkt.Situation, "LANDED", StringComparison.OrdinalIgnoreCase),
                Splashed = string.Equals(pkt.Situation, "SPLASHED", StringComparison.OrdinalIgnoreCase),
                SrfRelRotation = rawRot
            };
            newTarget.Prev = (hasPrev && prevTarget != null && prevTarget.Body == body) ? prevTarget : null;
            int chainDepth = 0;
            for (InterpolationTarget node = newTarget.Prev; node != null; node = node.Prev)
            {
                chainDepth++;
                if (chainDepth >= 8)
                {
                    node.Prev = null;
                    break;
                }
            }
            _interpCache[pkt.VesselId] = newTarget;

            if (!_interpStates.TryGetValue(pkt.VesselId, out RemoteInterpState interp))
            {
                interp = new RemoteInterpState();
                _interpStates[pkt.VesselId] = interp;
            }
            interp.Enqueue(newTarget);

            // Snap immediately on very first telemetry packet if co-piloting so initial orientation & pos match
            if (firstPacket && isCoPilot && HighLogic.LoadedScene == GameScenes.FLIGHT && v.loaded)
            {
                Vector3d snapPos = newTarget.GetWorldPos();
                SetVesselWorldPose(v, snapPos, newTarget.GetWorldRot());
                v.SetWorldVelocity(newTarget.GetWorldRbVel(snapPos));
            }
        }

        private static double GetLmpLanFixFactor(Vessel v, CelestialBody body, double timestamp, double localUt)
        {
            if (v == null || body == null) return 0.0;
            if (v.situation >= Vessel.Situations.ORBITING) return 0.0;
            double dayLength = body.rotationPeriod;
            if (dayLength > 0.0 && timestamp < localUt)
                return Math.Abs((localUt - timestamp) * 360.0 / dayLength);
            return 0.0;
        }

        private static double GetLmpMeanAnomalyFixFactor(Vessel v, double timestamp, double localUt)
        {
            if (v == null || v.orbit == null) return 0.0;
            if (v.situation >= Vessel.Situations.ORBITING) return 0.0;
            if (v.loaded) return 0.0;
            if (timestamp < localUt)
            {
                try
                {
                    return (v.orbit.getObtAtUT(localUt) - v.orbit.getObtAtUT(timestamp)) * v.orbit.meanMotion;
                }
                catch { return 0.0; }
            }
            return 0.0;
        }

        private static void ApplyResourceRatios(Vessel v, VesselStatePacket pkt)
        {
            if (v == null || pkt == null) return;

            // In-flight loaded parts
            if (v.parts != null && v.loaded)
            {
                for (int i = 0; i < v.parts.Count; i++)
                {
                    Part p = v.parts[i];
                    if (p.Resources == null) continue;
                    for (int r = 0; r < p.Resources.Count; r++)
                    {
                        PartResource res = p.Resources[r];
                        if (res == null || res.maxAmount <= 0 || res.amount <= 0.0001) continue;
                        if (res.info.name == "LiquidFuel" && pkt.LiquidFuelRatio >= 0)
                            res.amount = Math.Min(res.amount, res.maxAmount * pkt.LiquidFuelRatio);
                        else if (res.info.name == "Oxidizer" && pkt.OxidizerRatio >= 0)
                            res.amount = Math.Min(res.amount, res.maxAmount * pkt.OxidizerRatio);
                        else if (res.info.name == "ElectricCharge" && pkt.ElectricChargeRatio >= 0)
                            res.amount = res.maxAmount * pkt.ElectricChargeRatio;
                        else if (res.info.name == "MonoPropellant" && pkt.MonoPropellantRatio >= 0)
                            res.amount = Math.Min(res.amount, res.maxAmount * pkt.MonoPropellantRatio);
                    }
                }
            }

            // ProtoVessel snapshots for Tracking Station and scene transitions
            if (v.protoVessel != null && v.protoVessel.protoPartSnapshots != null)
            {
                for (int i = 0; i < v.protoVessel.protoPartSnapshots.Count; i++)
                {
                    var pps = v.protoVessel.protoPartSnapshots[i];
                    if (pps == null || pps.resources == null) continue;
                    for (int r = 0; r < pps.resources.Count; r++)
                    {
                        var pres = pps.resources[r];
                        if (pres == null || pres.maxAmount <= 0 || pres.amount <= 0.0001) continue;
                        if (pres.resourceName == "LiquidFuel" && pkt.LiquidFuelRatio >= 0)
                            pres.amount = Math.Min(pres.amount, pres.maxAmount * pkt.LiquidFuelRatio);
                        else if (pres.resourceName == "Oxidizer" && pkt.OxidizerRatio >= 0)
                            pres.amount = Math.Min(pres.amount, pres.maxAmount * pkt.OxidizerRatio);
                        else if (pres.resourceName == "ElectricCharge" && pkt.ElectricChargeRatio >= 0)
                            pres.amount = pres.maxAmount * pkt.ElectricChargeRatio;
                        else if (pres.resourceName == "MonoPropellant" && pkt.MonoPropellantRatio >= 0)
                            pres.amount = Math.Min(pres.amount, pres.maxAmount * pkt.MonoPropellantRatio);
                    }
                }
            }
        }

        private static bool IsFinite(double d)
        {
            return !double.IsNaN(d) && !double.IsInfinity(d);
        }

        private static bool IsValidVector3d(Vector3d v)
        {
            return IsFinite(v.x) && IsFinite(v.y) && IsFinite(v.z);
        }

        private static bool IsValidQuaternion(Quaternion q)
        {
            return IsFinite(q.x) && IsFinite(q.y) && IsFinite(q.z) && IsFinite(q.w)
                && (q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w) > 1e-6f;
        }

        private static Orbit BuildOrbitFromPacket(VesselStatePacket pkt, CelestialBody body)
        {
            if (pkt == null || body == null) return null;
            if (!IsValidOrbit(pkt.SemiMajorAxis, pkt.Eccentricity, pkt.Inclination,
                pkt.LongitudeOfAscendingNode, pkt.ArgumentOfPeriapsis,
                pkt.MeanAnomalyAtEpoch, pkt.Epoch)) return null;
            try
            {
                var orbit = new Orbit();
                orbit.SetOrbit(pkt.Inclination, pkt.Eccentricity, pkt.SemiMajorAxis,
                    pkt.LongitudeOfAscendingNode, pkt.ArgumentOfPeriapsis,
                    pkt.MeanAnomalyAtEpoch, pkt.Epoch, body);
                return orbit;
            }
            catch
            {
                return null;
            }
        }

        private static bool IsValidOrbit(double sma, double ecc, double inc, double lan, double argPe, double mna, double epoch)
        {
            return IsFinite(sma) && Math.Abs(sma) > 1000.0
                && IsFinite(ecc) && ecc >= 0.0
                && IsFinite(inc) && IsFinite(lan) && IsFinite(argPe) && IsFinite(mna) && IsFinite(epoch);
        }

        public Action<string, bool> OnCoPilotVesselLost { get; set; }
        public Action<string> OnJoinedDockedVesselAsCoPilot { get; set; }
        public Action<string> OnAutoJoinedRemoteVessel { get; set; }
        public Action OnLocalPilotReady { get; set; }
        public Action<string> OnProtoArrived { get; set; }
        public Func<KSPActionGroup, bool> ShouldSuppressRemoteActionGroup { get; set; }
        public Action<Vessel> OnActionGroupsApplied { get; set; }
        public Action OnCoPilotStagePressed { get; set; }
        public Action OnLocalFlightStarted { get; set; }
        public Action<string> OnCoPilotExitedOnEva { get; set; }

        private static bool IsDockingMagnetActiveBetween(Vessel a, Vessel b)
        {
            if (a == null || b == null || !a.loaded || !b.loaded) return false;
            if ((a.GetWorldPos3D() - b.GetWorldPos3D()).sqrMagnitude > 225.0) return false; // > 15m

            if (HasAcquiringDockPort(a) || HasAcquiringDockPort(b))
                return true;
            return false;
        }

        private static bool HasAcquiringDockPort(Vessel v)
        {
            if (v?.parts == null) return false;
            for (int i = 0; i < v.parts.Count; i++)
            {
                Part p = v.parts[i];
                if (p?.Modules == null) continue;
                for (int m = 0; m < p.Modules.Count; m++)
                {
                    if (p.Modules[m] is ModuleDockingNode dn && !string.IsNullOrEmpty(dn.state) && dn.state.StartsWith("Acquire", StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            return false;
        }

        private void InterpolateRemoteVessels()
        {
            if (HighLogic.LoadedScene != GameScenes.FLIGHT) return;

            // V1 Warp Protection: never GoOffRails or SetPosition on remote vessels during on-rails HIGH TimeWarp!
            bool highWarpActive = TimeWarp.fetch != null && TimeWarp.CurrentRate > 1f && TimeWarp.WarpMode == TimeWarp.Modes.HIGH;
            if (highWarpActive)
            {
                if (FlightGlobals.Vessels != null)
                {
                    for (int i = 0; i < FlightGlobals.Vessels.Count; i++)
                    {
                        Vessel rv = FlightGlobals.Vessels[i];
                        if (rv != null && rv != FlightGlobals.ActiveVessel && rv.loaded && !rv.packed)
                        {
                            try { rv.GoOnRails(); } catch { }
                        }
                    }
                }
                return;
            }

            Vessel activeVessel = FlightGlobals.ActiveVessel;
            string activeVid = activeVessel != null ? activeVessel.id.ToString() : string.Empty;

            foreach (var kv in _interpCache)
            {
                string vid = kv.Key;
                bool isActive = activeVessel != null && activeVid == vid;
                if (isActive)
                {
                    // Never force position/velocity on the active vessel if we are pilot/authority!
                    if (HasAuthority(vid) || !IsActingAsCoPilotOn(vid))
                        continue;
                }

                InterpolationTarget t = kv.Value;

                if (!Guid.TryParse(vid, out Guid guid)) continue;
                Vessel v = FindVesselByGuid(guid);
                if (v == null || v.state == Vessel.State.DEAD) continue;

                // Debris stays on rails and unloaded. KSP's own Vessel.Update was packing
                // and unpacking it every physics tick because its pack/unpack thresholds sat
                // exactly at the 2.5 km visual range, which produced the persistentId churn
                // and the endless crash-through-terrain explosions.
                if (!isActive && v.vesselType == VesselType.Debris && !IsFlyingDebris(v))
                {
                    TuneVesselRanges(v, false);
                    if (!v.packed) { try { v.GoOnRails(); } catch { } }
                    if (v.loaded) { try { v.Unload(); } catch { } }
                    SetRemotePrecalcEnabled(v, false);
                    continue;
                }

                // E2 Distance Guard: Load 3D mesh & engine plumes up to 50km.
                // While the local player is still on the LaunchPad we must NOT auto-load a
                // remote craft that is also sitting on the pad (stale proto coordinates can
                // spawn it on top of us and explode). A friend who is already FLYING is safe
                // to render as long as he is a little away from the pad.
                Vessel active = FlightGlobals.ActiveVessel;
                double distMeters = 0.0;
                if (!isActive)
                {
                    if (active == null)
                    {
                        TuneVesselRanges(v, false);
                        if (!v.packed) { try { v.GoOnRails(); } catch { } }
                        if (v.loaded) { try { v.Unload(); } catch { } }
                        SetRemotePrecalcEnabled(v, false);
                        continue;
                    }

                    bool targetFlying = t.Situation == "FLYING" || t.Situation == "SUB_ORBITAL"
                        || t.Situation == "ORBITING" || t.Situation == "ESCAPING";
                    bool sameBody = t.Body != null && v.mainBody == active.mainBody && t.Body == active.mainBody;
                    distMeters = sameBody ? (t.GetWorldPos() - active.GetWorldPos3D()).magnitude : double.MaxValue;

                    if (active.situation == Vessel.Situations.PRELAUNCH && v.vesselType != VesselType.EVA)
                    {
                        bool stalePadOverlap = !targetFlying || (sameBody && distMeters < 150.0);
                        if (stalePadOverlap)
                        {
                            TuneVesselRanges(v, false);
                            if (!v.packed) { try { v.GoOnRails(); } catch { } }
                            if (v.loaded) { try { v.Unload(); } catch { } }
                            SetRemotePrecalcEnabled(v, false);
                            continue;
                        }
                    }

                    if (!sameBody || distMeters > 52000.0)
                    {
                        TuneVesselRanges(v, false);
                        if (!v.packed)
                        {
                            try { v.GoOnRails(); } catch { }
                        }
                        if (v.loaded)
                        {
                            try { v.Unload(); } catch { }
                        }
                        SetRemotePrecalcEnabled(v, false);
                        continue;
                    }
                }

                // F2 Stale Telemetry Guard: if no live packets for > 2.5s (pilot exited to Tracking Station or lagged out),
                // NEVER apply stale position or halve orbital velocity! Release Co-Pilot lock or put remote craft on rails.
                if (Time.unscaledTime - t.ReceivedUnscaledTime > 2.5f)
                {
                    if (isActive && IsActingAsCoPilotOn(vid))
                    {
                        // Do not hand the ship back to native physics on a short network gap.
                        // That dropped the co-pilot ship to the ground and exploded it about
                        // three seconds after boarding. Hold the last authoritative pose and
                        // keep it kinematic until telemetry returns or the pilot really leaves.
                        v.gravityMultiplier = 0.0;
                        SetVesselPartsKinematic(v, true);
                        if (v.precalc != null) v.precalc.enabled = false;

                        double lostFor = Time.unscaledTime - t.ReceivedUnscaledTime;
                        if (lostFor > 15.0)
                        {
                            _coPilotVesselId = string.Empty;
                            v.gravityMultiplier = 1.0;
                            SetVesselPartsKinematic(v, false);
                            if (v.precalc != null) v.precalc.enabled = true;
                            CoopDiagnostics.Warn("CoPilot", _net.LocalPlayerId, vid, "Telemetry lost (>15s); released Co-Pilot.");
                        }
                        else
                        {
                            if (!_lastProtoRequestedAt.TryGetValue(vid, out float lastReq) || Time.unscaledTime - lastReq > 2.0f)
                            {
                                _lastProtoRequestedAt[vid] = Time.unscaledTime;
                                RequestFreshProto(vid);
                            }
                            continue;
                        }
                    }
                    else if (!isActive && !v.packed)
                    {
                        v.gravityMultiplier = 1.0;
                        SetVesselPartsKinematic(v, false);
                        TuneVesselRanges(v, false);
                        try { v.GoOnRails(); } catch { }
                    }
                    continue;
                }

                // Ensure remote vessel within 50km visual range is loaded at live coordinates
                if (!v.loaded && (isActive || distMeters <= 50000.0))
                {
                    try
                    {
                        Vector3d loadPos = t.GetWorldPos();
                        if (v.protoVessel != null && t.Body != null)
                        {
                            t.Body.GetLatLonAlt(loadPos, out double lLat, out double lLon, out double lAlt);
                            if (IsFinite(lLat) && IsFinite(lLon) && IsFinite(lAlt))
                            {
                                v.protoVessel.latitude = lLat;
                                v.protoVessel.longitude = lLon;
                                v.protoVessel.altitude = lAlt;
                            }
                            if (Enum.TryParse(t.Situation, out Vessel.Situations lSit))
                            {
                                v.protoVessel.situation = lSit;
                                v.protoVessel.landed = (lSit == Vessel.Situations.LANDED || lSit == Vessel.Situations.PRELAUNCH);
                                v.protoVessel.splashed = (lSit == Vessel.Situations.SPLASHED);
                            }
                        }
                        if (v.vesselTransform != null) v.vesselTransform.position = loadPos;
                        TuneVesselRanges(v, true);
                        v.Load();
                        if (v.precalc != null) v.precalc.enabled = true;
                        if (v.loaded)
                        {
                            SetRemoteCollisionIsolation(v, activeVessel, true);
                            EnsureRemoteVesselVisible(v);
                        }
                        SetVesselLmpPose(v, t, loadPos, t.GetWorldRot());
                    }
                    catch { }
                }
                if (!v.loaded) continue;
                if (v.precalc != null && !v.precalc.enabled) v.precalc.enabled = true;
                SetRemoteCollisionIsolation(v, activeVessel, true);
                if (!isActive) TuneVesselRanges(v, true);
                if (!isActive)
                {
                    // A loaded remote ship outside the physics bubble must not run native
                    // physics: it can fall through terrain or be torn apart while its pose
                    // is driven by interpolation.
                    // Re-check visibility first: Part.Unpack() can reset rigidbody flags,
                    // so kinematic state must be applied afterwards.
                    if (!_lastVisibleCheck.TryGetValue(vid, out float visAt) || Time.unscaledTime - visAt > 1.0f)
                    {
                        _lastVisibleCheck[vid] = Time.unscaledTime;
                        EnsureRemoteVesselVisible(v);
                    }

                    v.gravityMultiplier = 0.0;
                    SetVesselPartsKinematic(v, true);
                }
                if (v.vesselType == VesselType.EVA) EnsureRemoteEvaVisible(v, distMeters);

                bool remoteIsLanded = t.Situation == "LANDED" || t.Situation == "PRELAUNCH" || t.Situation == "SPLASHED";
                // Render range is always 50 km so a flying player can see a friend who is
                // landed or on the pad. Physics range still keeps landed ships packed.
                double renderRange = (v.vesselType == VesselType.EVA) ? 5000.0 : 50000.0;
                double physicsRange = isActive
                    ? 50000.0
                    : (remoteIsLanded ? 2500.0 : 50000.0);
                if (!isActive && distMeters > renderRange + 500.0)
                {
                    TuneVesselRanges(v, false);
                    if (!v.packed) { try { v.GoOnRails(); } catch { } }
                    if (v.loaded) { try { v.Unload(); } catch { } }
                    SetRemotePrecalcEnabled(v, false);
                    continue;
                }
                bool inPhysicsBubble = isActive || distMeters <= physicsRange;
                // Loaded but packed parts are not reliably rendered by KSP. Unpack remote
                // ships for the whole render range, then keep their parts kinematic.
                bool needsRenderUnpack = !isActive && v.loaded && v.packed && distMeters <= renderRange;
                bool freshlyUnpacked = false;
                if ((inPhysicsBubble || needsRenderUnpack) && v.packed)
                {
                    try
                    {
                        v.GoOffRails();
                        freshlyUnpacked = true;
                    }
                    catch { }
                    if (v.parts != null)
                    {
                        for (int pIdx = 0; pIdx < v.parts.Count; pIdx++)
                        {
                            v.parts[pIdx]?.Unpack();
                        }
                    }
                    EnsureRemoteVesselVisible(v);
                }
                else if (!inPhysicsBubble && !v.packed && !v.loaded && distMeters > 2200.0)
                {
                    try { v.GoOnRails(); } catch { }
                }

                // If remote craft is flying/in orbit or moving, unfreeze from surface clamps ONLY when unpacked!
                bool remoteIsFlying = t.Situation == "FLYING" || t.Situation == "SUB_ORBITAL" || t.Situation == "ORBITING" || t.Situation == "ESCAPING";
                if (remoteIsFlying && (v.situation == Vessel.Situations.PRELAUNCH || v.situation == Vessel.Situations.LANDED))
                {
                    v.situation = Vessel.Situations.FLYING;
                    if (!v.packed)
                        HideRemoteLaunchClamps(v);
                }

                // Bounded velocity and angular-velocity prediction from packet timestamp (eliminates rotation & position sawtooth!)
                Vector3d targetWorldPos;
                Quaternion targetWorldRot;
                Vector3d targetOrbitalVel;
                Orbit curOrbit = null;
                Orbit tgtOrbit = null;
                float lerpPct = 0f;
                if (!_interpStates.TryGetValue(vid, out RemoteInterpState interp)
                    || !interp.TryGetInterpolated(out targetWorldPos, out targetWorldRot, out targetOrbitalVel,
                        out curOrbit, out tgtOrbit, out lerpPct))
                {
                    targetWorldPos = t.GetWorldPos();
                    targetWorldRot = t.GetWorldRot();
                    targetOrbitalVel = t.GetWorldObtVel(targetWorldPos);
                }
                Vector3 targetWorldAngVel = t.GetWorldAngVel();

                if (!isActive && v.loaded && v.orbit != null && t.Body != null)
                {
                    try
                    {
                        double orbitUt = Planetarium.GetUniversalTime();
                        bool usedOrbit = false;
                        if (curOrbit != null && tgtOrbit != null)
                        {
                            // LMP: build both positions/velocities from the sent orbit
                            // parameters at the current UT, then lerp them. Interpolating
                            // world positions instead made the orbit wobble and the target
                            // marker shake as the vessel got closer.
                            Vector3d curPos = curOrbit.getRelativePositionAtUT(orbitUt);
                            Vector3d tgtPos = tgtOrbit.getRelativePositionAtUT(orbitUt);
                            Vector3d curVel = curOrbit.getOrbitalVelocityAtUT(orbitUt);
                            Vector3d tgtVel = tgtOrbit.getOrbitalVelocityAtUT(orbitUt);
                            Vector3d lerpPos = Vector3d.Lerp(curPos, tgtPos, lerpPct);
                            Vector3d lerpVel = Vector3d.Lerp(curVel, tgtVel, lerpPct);
                            v.orbit.UpdateFromStateVectors(lerpPos, lerpVel, t.Body, orbitUt);
                            usedOrbit = true;
                        }
                        else if (IsValidVector3d(targetWorldPos) && IsValidVector3d(targetOrbitalVel))
                        {
                            Vector3d relPos = targetWorldPos - t.Body.position;
                            v.orbit.UpdateFromStateVectors(relPos.xzy, targetOrbitalVel.xzy, t.Body, orbitUt);
                            usedOrbit = true;
                        }

                        if (usedOrbit)
                        {
                            if (v.situation >= Vessel.Situations.SUB_ORBITAL)
                                targetWorldPos = v.orbit.getPositionAtUT(orbitUt);
                            else if (t.Situation == "LANDED" || t.Situation == "SPLASHED" || t.Situation == "PRELAUNCH")
                                targetWorldPos = t.Body.GetWorldSurfacePosition(t.Latitude, t.Longitude, t.Altitude);

                            if (v.protoVessel != null)
                                v.protoVessel.orbitSnapShot = new OrbitSnapshot(v.orbit);
                        }
                    }
                    catch { }
                }

                Vector3d targetWorldVel = t.GetWorldRbVel(targetWorldPos);

                if (freshlyUnpacked && !isActive)
                {
                    SetVesselPartsKinematic(v, true);
                    SetVesselLmpPose(v, t, targetWorldPos, targetWorldRot);
                }

                // Between 2km and 50km (if landed/debris): keep packed (on rails) so 3D mesh renders cleanly
                if (!isActive && !inPhysicsBubble)
                {
                    SetVesselLmpPose(v, t, targetWorldPos, targetWorldRot);
                    if (v.loaded)
                        v.SetWorldVelocity(targetWorldVel);
                    v.ctrlState.mainThrottle = t.Throttle;
                    DriveRemoteEngineEffects(v, t.Throttle, v.currentStage);
                    continue;
                }

                if (isActive && IsActingAsCoPilotOn(vid))
                {
                    // Co-Pilot on active vessel: make every part kinematic so KSP/PhysX joints
                    // cannot flex greebles away from the hull while we drive the authoritative pose.
                    v.IgnoreGForces(10);
                    v.gravityMultiplier = 0.0;
                    if (Enum.TryParse(t.Situation, out Vessel.Situations targetSit))
                        v.situation = targetSit;

                    if (remoteIsFlying)
                        HideRemoteLaunchClamps(v);

                    SetVesselPartsKinematic(v, true);

                    if (v.mainBody?.pqsController != null && v.mainBody.pqsController.target != v.vesselTransform)
                    {
                        try { v.mainBody.pqsController.SetTarget(v.vesselTransform); } catch { }
                    }

                    Vector3d curPos = v.GetWorldPos3D();
                    Vector3d posError = targetWorldPos - curPos;
                    Quaternion curRot = v.vesselTransform != null ? v.vesselTransform.rotation : v.transform.rotation;
                    bool hardSnap = posError.sqrMagnitude > 250000.0 || Quaternion.Angle(curRot, targetWorldRot) > 45f;

                    if (hardSnap)
                    {
                        SetVesselWorldPose(v, targetWorldPos, targetWorldRot);
                    }
                    else
                    {
                        Quaternion smoothRot = Quaternion.Slerp(curRot, targetWorldRot, Mathf.Clamp01(Time.fixedDeltaTime * 22f));
                        Vector3d smoothPos = Vector3d.Lerp(curPos, targetWorldPos, Mathf.Clamp01(Time.fixedDeltaTime * 18f));
                        SetVesselWorldPose(v, smoothPos, smoothRot);
                    }

                    // FlightCamera extrapolates from rootPart.rb.angularVelocity even when the
                    // rigidbody is kinematic, so keep the authoritative world angular velocity.
                    if (v.rootPart != null && v.rootPart.rb != null)
                    {
                        v.rootPart.rb.angularVelocity = targetWorldAngVel;
                    }

                    // Ensure AGL radarAltitude remains accurate over land even when PQS/raycast hasn't settled on frame 1
                    if (t.Body != null && !v.Splashed && Math.Abs(v.radarAltitude - v.altitude) < 0.01)
                    {
                        double terrainAlt = t.Body.TerrainAltitude(v.latitude, v.longitude, false);
                        if (IsFinite(terrainAlt) && terrainAlt > 0.0)
                            v.radarAltitude = Math.Max(0.0, v.altitude - terrainAlt);
                    }

                    if (IsLocalCoPilotAdjustingThrottle == null || !IsLocalCoPilotAdjustingThrottle())
                    {
                        v.ctrlState.mainThrottle = t.Throttle;
                    }
                    DriveRemoteEngineEffects(v, t.Throttle, v.currentStage);
                    continue;
                }

                // Remote EVA Kerbal: drive the predicted pose directly. The generic Lerp
                // path made the Kerbal visibly jitter because ragdoll parts were chasing
                // a moving target every physics tick.
                if (v.vesselType == VesselType.EVA)
                {
                    ApplyCoPilotTelemetry(v, t);
                    SetVesselPartsKinematic(v, true);
                    SetVesselLmpPose(v, t, targetWorldPos, targetWorldRot);
                    v.SetWorldVelocity(targetWorldVel);
                    if (t.Situation == "LANDED" || t.Situation == "PRELAUNCH")
                        v.Landed = true;
                    DriveRemoteEvaAnimation(v, t);
                    EnsureRemoteEvaVisible(v, distMeters);
                    continue;
                }

                // Remote vessel inside local 50km visual bubble:
                Vector3d currentPos = v.GetWorldPos3D();
                Vector3d posDiff = targetWorldPos - currentPos;
                bool dockingActive = IsDockingMagnetActiveBetween(FlightGlobals.ActiveVessel, v);

                if (dockingActive)
                {
                    // During docking magnet capture (<15m), keep dynamic rigidbodies so docking ports couple cleanly
                    SetRemoteCollisionIsolation(v, activeVessel, false);
                    v.gravityMultiplier = 1.0;
                    SetVesselPartsKinematic(v, false);
                    if (v.rootPart != null && v.rootPart.rb != null && !v.rootPart.rb.isKinematic)
                    {
                        // LMP does not add a position correction on top of the
                        // authoritative velocity. The correction pushed the docking
                        // ports apart and made coupling fail.
                        v.SetWorldVelocity(targetWorldVel);
                    }
                }
                else
                {
                    v.gravityMultiplier = 0.0;
                    SetVesselPartsKinematic(v, true);
                    SetVesselLmpPose(v, t, targetWorldPos, targetWorldRot);
                    v.SetWorldVelocity(targetWorldVel);
                }

                v.ctrlState.mainThrottle = t.Throttle;
                DriveRemoteEngineEffects(v, t.Throttle, v.currentStage);
            }
        }

        private void SetRemoteCollisionIsolation(Vessel remote, Vessel active, bool ignore)
        {
            if (remote == null || active == null || remote == active || !remote.loaded || !active.loaded)
                return;

            string remoteId = remote.id.ToString();
            string activeId = active.id.ToString();

            // Do not disable collisions between a remote ship and the player's EVA kerbal.
            // That made the kerbal fall through the ship locally while observers still saw
            // him standing on it, and the camera shook.
            if (active.vesselType == VesselType.EVA)
            {
                if (_remoteCollisionPairs.TryGetValue(remoteId, out var evaPrev)
                    && Guid.TryParse(evaPrev.activeVesselId, out Guid evaOldId))
                {
                    Vessel evaOld = FindVesselByGuid(evaOldId);
                    if (evaOld != null) SetColliderPairsIgnored(remote, evaOld, false);
                }
                _remoteCollisionPairs.Remove(remoteId);
                return;
            }

            if (_remoteCollisionPairs.TryGetValue(remoteId, out var previous))
            {
                if (previous.activeVesselId == activeId && previous.ignored == ignore)
                    return;

                // The player may have switched vessels while a remote craft stayed loaded.
                // Restore the old pair before isolating the new active vessel.
                if (previous.activeVesselId != activeId
                    && Guid.TryParse(previous.activeVesselId, out Guid oldActiveId))
                {
                    Vessel oldActive = FindVesselByGuid(oldActiveId);
                    if (oldActive != null)
                        SetColliderPairsIgnored(remote, oldActive, false);
                }
            }

            SetColliderPairsIgnored(remote, active, ignore);
            _remoteCollisionPairs[remoteId] = (activeId, ignore);
        }

        private static void SetColliderPairsIgnored(Vessel first, Vessel second, bool ignore)
        {
            if (first == null || second == null) return;
            Collider[] firstColliders = first.GetComponentsInChildren<Collider>(true);
            Collider[] secondColliders = second.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < firstColliders.Length; i++)
            {
                Collider a = firstColliders[i];
                if (a == null) continue;
                for (int j = 0; j < secondColliders.Length; j++)
                {
                    Collider b = secondColliders[j];
                    if (b != null) Physics.IgnoreCollision(a, b, ignore);
                }
            }
        }

        private static readonly FieldInfo _evaManualAxisControlField = typeof(KerbalEVA).GetField(
            "manualAxisControl", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo _evaCurrentSpeedField = typeof(KerbalEVA).GetField(
            "currentSpd", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo _evaCommandDirectionField = typeof(KerbalEVA).GetField(
            "cmdDir", BindingFlags.Instance | BindingFlags.NonPublic);

        private static void DriveRemoteEvaAnimation(Vessel v, InterpolationTarget t)
        {
            if (v?.evaController == null || t == null) return;
            try
            {
                KerbalEVA eva = v.evaController;
                if (eva.Animations == null) eva.SetupAnimations();
                if (eva.Animations == null) return;

                Vector3 localVelocity = Quaternion.Inverse(t.GetWorldRot()) * (Vector3)t.GetWorldSrfVel();
                localVelocity.y = 0f;
                float speed = localVelocity.magnitude;
                _evaManualAxisControlField?.SetValue(eva, true);
                _evaCurrentSpeedField?.SetValue(eva, speed);
                _evaCommandDirectionField?.SetValue(eva, speed > 0.02f ? localVelocity / speed : Vector3.zero);

                object idle = GetEvaAnimationState(eva.Animations, "idle");
                object walk = GetEvaAnimationState(eva.Animations, "walkFwd");
                object run = GetEvaAnimationState(eva.Animations, "run");
                if (speed < 0.15f)
                {
                    SetEvaAnimationState(walk, false, 0f);
                    SetEvaAnimationState(run, false, 0f);
                    SetEvaAnimationState(idle, true, 1f);
                    return;
                }

                SetEvaAnimationState(idle, false, 0f);
                object movement = speed > 2.0f ? run : walk;
                object other = speed > 2.0f ? walk : run;
                SetEvaAnimationState(other, false, 0f);
                SetEvaAnimationState(movement, true,
                    Mathf.Clamp(speed / (speed > 2.0f ? 5.0f : 1.5f), 0.2f, 2.0f));
            }
            catch { }
        }

        private static object GetEvaAnimationState(KerbalAnimationManager animations, string name)
        {
            if (animations == null || string.IsNullOrEmpty(name)) return null;
            FieldInfo animationField = animations.GetType().GetField(name,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            object kerbalAnimation = animationField?.GetValue(animations);
            return kerbalAnimation?.GetType().GetProperty("State",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(kerbalAnimation, null);
        }

        private static void SetEvaAnimationState(object state, bool enabled, float speed)
        {
            if (state == null) return;
            Type stateType = state.GetType();
            stateType.GetProperty("enabled", BindingFlags.Instance | BindingFlags.Public)?.SetValue(state, enabled, null);
            stateType.GetProperty("weight", BindingFlags.Instance | BindingFlags.Public)?.SetValue(state, enabled ? 1f : 0f, null);
            if (enabled)
                stateType.GetProperty("speed", BindingFlags.Instance | BindingFlags.Public)?.SetValue(state, speed, null);
        }

        private static void EnsureRemoteVesselVisible(Vessel v)
        {
            if (v == null || !v.loaded || v.parts == null) return;
            try
            {
                if (v.gameObject != null && !v.gameObject.activeSelf)
                    v.gameObject.SetActive(true);
                if (v.rootPart != null && v.rootPart.gameObject != null && !v.rootPart.gameObject.activeSelf)
                    v.rootPart.gameObject.SetActive(true);
                EnsureRemoteDiscovered(v);
                int packedParts = 0;

                for (int i = 0; i < v.parts.Count; i++)
                {
                    Part p = v.parts[i];
                    if (p == null || p.gameObject == null) continue;
                    if (p.FindModuleImplementing<LaunchClamp>() != null || p.name.Contains("launchClamp")) continue;
                    if (p.packed)
                    {
                        packedParts++;
                        try { p.Unpack(); } catch { }
                    }
                    if (!p.gameObject.activeSelf) p.gameObject.SetActive(true);

                    Renderer[] renderers = p.GetComponentsInChildren<Renderer>(true);
                    for (int r = 0; r < renderers.Length; r++)
                    {
                        Renderer renderer = renderers[r];
                        if (renderer == null) continue;
                        if (!renderer.enabled) renderer.enabled = true;
                        if (renderer.forceRenderingOff) renderer.forceRenderingOff = false;
                    }
                }

                double visDist = -1.0;
                try
                {
                    Vessel visActive = FlightGlobals.ActiveVessel;
                    if (visActive != null && v.mainBody == visActive.mainBody)
                        visDist = (v.GetWorldPos3D() - visActive.GetWorldPos3D()).magnitude;
                }
                catch { }
                float farClip = Camera.main != null ? Camera.main.farClipPlane : -1f;

                CoopDiagnostics.Throttled($"vessel_vis_{v.id}", 5f, "Visible", 0, v.id.ToString(),
                    $"Remote vessel visible: loaded={v.loaded} packed={v.packed} parts={v.parts.Count} packedParts={packedParts} root={(v.rootPart != null && v.rootPart.gameObject != null && v.rootPart.gameObject.activeSelf)} activeInHierarchy={v.gameObject.activeInHierarchy} dist={visDist:F0}m farClip={farClip:F0}m");
            }
            catch (Exception ex)
            {
                CoopDiagnostics.Throttled($"vessel_vis_err_{v.id}", 5f, "Visible", 0, v.id.ToString(),
                    $"Remote visibility failed: {ex.GetType().Name}: {ex.Message}");
            }
        }

        private static void EnsureRemoteEvaVisible(Vessel v, double distMeters)
        {
            if (v == null || v.vesselType != VesselType.EVA) return;

            try
            {
                if (v.evaController == null)
                    v.evaController = v.GetComponent<KerbalEVA>();
                if (v.evaController != null && v.evaController.Animations == null)
                    v.evaController.SetupAnimations();
            }
            catch { }

            if (v.rootPart != null && v.rootPart.gameObject != null && !v.rootPart.gameObject.activeSelf)
            {
                v.rootPart.gameObject.SetActive(true);
            }

            EnsureRemoteDiscovered(v);

            CoopDiagnostics.Throttled($"eva_vis_{v.id}", 10f, "EVA", 0, v.id.ToString(),
                $"Remote EVA visible: dist={distMeters:F0}m loaded={v.loaded} packed={v.packed} parts={(v.parts != null ? v.parts.Count : 0)}");
        }

        private static void ApplyCoPilotTelemetry(Vessel v, InterpolationTarget t)
        {
            if (v == null || t == null || t.Body == null) return;

            Vector3d worldPos = t.GetWorldPos();
            Vector3d srfVel = t.GetWorldSrfVel();
            Vector3d obtVel = t.GetWorldObtVel(worldPos);

            if (v.orbit != null && v.orbit.referenceBody != t.Body) v.orbit.referenceBody = t.Body;
            if (v.orbitDriver != null && v.orbitDriver.referenceBody != t.Body) v.orbitDriver.referenceBody = t.Body;
            v.altitude = t.Body.GetAltitude(worldPos);

            v.srf_velocity = srfVel;
            v.obt_velocity = obtVel;
            v.rb_velocityD = t.GetWorldRbVel(worldPos);
            v.rb_velocity = (Vector3)v.rb_velocityD;

            v.obt_speed = obtVel.magnitude;
            v.speed = v.obt_speed;
            v.srfSpeed = srfVel.magnitude;

            Vector3d upDir = worldPos - t.Body.position;
            double upMag = upDir.magnitude;
            v.verticalSpeed = upMag > 1e-4 ? Vector3d.Dot(srfVel, upDir * (1.0 / upMag)) : 0.0;
            double horizontalSqr = v.srfSpeed * v.srfSpeed - v.verticalSpeed * v.verticalSpeed;
            v.horizontalSrfSpeed = horizontalSqr > 0.0 ? Math.Sqrt(horizontalSqr) : 0.0;
        }

        private static void SetVesselWorldPose(Vessel v, Vector3d worldCoM, Quaternion worldRot)
        {
            if (v == null) return;
            Vector3d rootPos = worldCoM - (Vector3d)(worldRot * v.localCoM);

            // Vessel.SetPosition(pos) on a loaded vessel with packed == false uses the
            // delta-translation path and skips parts with physicalSignificance == false.
            // That leaves greebles/antennas/solar panels behind, which is exactly what
            // looked like "slightly crooked parts" on the Co-Pilot client. Set the whole
            // pose explicitly and then push every part to its absolute pose.
            if (v.vesselTransform != null)
            {
                v.vesselTransform.rotation = worldRot;
                v.vesselTransform.position = rootPos;
            }

            v.SetRotation(worldRot, false);
            v.SetPosition(rootPos, true);

            // LMP teleports every part and rigidbody to the authoritative pose. Without
            // this the root moves while the part bodies are still pulled by joints, so the
            // mesh visibly lags and snaps back - the strong close-range jerking we saw.
            if (v.loaded && v.parts != null)
            {
                for (int i = 0; i < v.parts.Count; i++)
                {
                    Part part = v.parts[i];
                    if (part == null || part.partTransform == null) continue;

                    Quaternion partRot = worldRot * part.orgRot;
                    Vector3d partPos = worldCoM + (Vector3d)(worldRot * part.orgPos);
                    part.partTransform.rotation = partRot;

                    if (v.packed || part.physicalSignificance == Part.PhysicalSignificance.FULL)
                        part.partTransform.position = partPos;

                    if (!v.packed && part.rb != null)
                    {
                        part.rb.rotation = partRot;
                        if (part.physicalSignificance == Part.PhysicalSignificance.FULL)
                            part.rb.position = part.partTransform.position;
                    }

                    if (part.rb != null)
                    {
                        try { part.ResumeVelocity(); } catch { }
                    }
                }
            }

            if (v == FlightGlobals.ActiveVessel)
            {
                // Co-Pilot drives the local active vessel and KSP's camera reads CoMD here.
                // LMP never writes CoM for remote vessels: it produced weird commnet lines
                // and made the target marker shake as the ships got closer.
                v.CoMD = worldCoM;
                v.CoM = (Vector3)worldCoM;
            }

            if (v.mainBody != null && IsFinite(v.altitude))
                v.staticPressurekPa = FlightGlobals.getStaticPressure(v.altitude, v.mainBody);

            if (v.protoVessel != null && v != FlightGlobals.ActiveVessel)
            {
                v.protoVessel.latitude = v.latitude;
                v.protoVessel.longitude = v.longitude;
                v.protoVessel.altitude = v.altitude;
                v.protoVessel.height = v.heightFromTerrain;
                v.protoVessel.rotation = v.srfRelRotation;
                if (v.orbit != null)
                    v.protoVessel.orbitSnapShot = new OrbitSnapshot(v.orbit);
            }
        }

        private static void SetVesselLmpPose(Vessel v, InterpolationTarget t, Vector3d position, Quaternion rotation)
        {
            if (v == null) return;

            if (t != null)
            {
                if (IsFinite(t.Latitude)) v.latitude = t.Latitude;
                if (IsFinite(t.Longitude)) v.longitude = t.Longitude;
                if (IsFinite(t.Altitude)) v.altitude = t.Altitude;
                v.srfRelRotation = t.SrfRelRotation;

                Vector3d srfVel = t.GetWorldSrfVel();
                Vector3d obtVel = t.GetWorldObtVel(position);
                if (IsValidVector3d(srfVel)) v.srf_velocity = srfVel;
                if (IsValidVector3d(obtVel))
                {
                    v.obt_velocity = obtVel;
                    v.obt_speed = obtVel.magnitude;
                }
            }

            if (!v.loaded)
            {
                if (v.vesselTransform != null)
                {
                    v.vesselTransform.position = position;
                    v.vesselTransform.rotation = rotation;
                }
            }
            else if (v.parts != null)
            {
                // Exact LMP SetVesselPositionAndRotation: position is the vessel position
                // that part.orgPos is relative to. Subtracting localCoM here shifted the
                // craft above and forward and made it jump when it got within 60 m.
                for (int i = 0; i < v.parts.Count; i++)
                {
                    Part part = v.parts[i];
                    if (part == null || part.partTransform == null) continue;

                    Quaternion partRot = rotation * part.orgRot;
                    part.partTransform.rotation = partRot;

                    if (v.packed || part.physicalSignificance == Part.PhysicalSignificance.FULL)
                        part.partTransform.position = position + (Vector3d)(rotation * part.orgPos);

                    if (!v.packed && part.rb != null)
                    {
                        part.rb.rotation = partRot;
                        if (part.physicalSignificance == Part.PhysicalSignificance.FULL)
                            part.rb.position = part.partTransform.position;
                    }

                    if (part.rb != null)
                    {
                        try { part.ResumeVelocity(); } catch { }
                    }
                }
            }

            if (v.mainBody != null && IsFinite(v.altitude))
                v.staticPressurekPa = FlightGlobals.getStaticPressure(v.altitude, v.mainBody);

            if (v.protoVessel != null)
            {
                v.protoVessel.latitude = v.latitude;
                v.protoVessel.longitude = v.longitude;
                v.protoVessel.altitude = v.altitude;
                v.protoVessel.height = v.heightFromTerrain;
                v.protoVessel.rotation = v.srfRelRotation;
                if (v.orbit != null)
                    v.protoVessel.orbitSnapShot = new OrbitSnapshot(v.orbit);
            }
        }

        private static void HideRemoteLaunchClamps(Vessel v)
        {
            if (v?.parts == null) return;
            for (int i = 0; i < v.parts.Count; i++)
            {
                Part p = v.parts[i];
                if (p == null) continue;
                if (!p.name.Contains("launchClamp") && p.FindModuleImplementing<LaunchClamp>() == null) continue;
                // Keep the part in v.parts so the count still matches the authoritative
                // ProtoVessel. Removing it with Die() made partCountChanged true on every
                // sync and triggered repeated Unload/Load cycles and explosions.
                if (p.gameObject != null && p.gameObject.activeSelf)
                    p.gameObject.SetActive(false);
            }
        }

        private static void SetVesselPartsKinematic(Vessel v, bool kinematic)
        {
            if (v == null || v.parts == null) return;
            for (int i = 0; i < v.parts.Count; i++)
            {
                Part p = v.parts[i];
                if (p == null) continue;
                if (kinematic)
                {
                    p.crashTolerance = float.MaxValue;
                }
                if (p.rb != null)
                {
                    if (p.rb.isKinematic != kinematic)
                    {
                        p.rb.isKinematic = kinematic;
                    }
                    p.rb.useGravity = !kinematic;
                    if (kinematic)
                    {
                        p.rb.velocity = Vector3.zero;
                        p.rb.angularVelocity = Vector3.zero;
                    }
                }
                if (p.servoRb != null)
                {
                    if (p.servoRb.isKinematic != kinematic)
                    {
                        p.servoRb.isKinematic = kinematic;
                    }
                    p.servoRb.useGravity = !kinematic;
                    if (kinematic)
                    {
                        p.servoRb.velocity = Vector3.zero;
                        p.servoRb.angularVelocity = Vector3.zero;
                    }
                }
            }
        }

        private static void DriveRemoteEngineEffects(Vessel v, float throttle, int currentStage)
        {
            if (v == null || !v.loaded || v.parts == null) return;
            for (int i = 0; i < v.parts.Count; i++)
            {
                Part p = v.parts[i];
                if (p == null || p.Modules == null) continue;
                bool stageActive = p.inverseStage >= currentStage;
                for (int m = 0; m < p.Modules.Count; m++)
                {
                    // Effect names exist only on ModuleEnginesFX, not on the base ModuleEngines.
                    if (!(p.Modules[m] is ModuleEnginesFX mefx)) continue;

                    bool burning = throttle > 0.001f && (mefx.EngineIgnited || stageActive);
                    if (burning)
                    {
                        if (!mefx.EngineIgnited)
                        {
                            try { mefx.Activate(); } catch { }
                        }
                        mefx.currentThrottle = throttle;
                        // FX groups are created by SetupFXGroups/FXUpdate. p.Effect alone
                        // is a no-op when the group does not exist yet.
                        try { mefx.SetupFXGroups(); } catch { }
                        try { mefx.FXUpdate(); } catch { }
                    }
                    else
                    {
                        mefx.currentThrottle = 0f;
                        try { mefx.FXUpdate(); } catch { }
                    }

                    float fxPower = burning ? Mathf.Clamp01(throttle) : 0f;
                    if (!string.IsNullOrEmpty(mefx.powerEffectName)) p.Effect(mefx.powerEffectName, fxPower, -1);
                    if (!string.IsNullOrEmpty(mefx.runningEffectName)) p.Effect(mefx.runningEffectName, fxPower, -1);
                    if (!string.IsNullOrEmpty(mefx.directThrottleEffectName)) p.Effect(mefx.directThrottleEffectName, fxPower, -1);

                    Renderer[] fxRenderers = p.GetComponentsInChildren<Renderer>(true);
                    for (int r = 0; r < fxRenderers.Length; r++)
                    {
                        if (fxRenderers[r] != null && fxRenderers[r].forceRenderingOff)
                            fxRenderers[r].forceRenderingOff = false;
                    }
                }
            }
        }

        private static string ComputeScienceInventorySignature(Vessel v)
        {
            if (v == null || v.parts == null) return string.Empty;
            var sb = new System.Text.StringBuilder(128);
            for (int i = 0; i < v.parts.Count; i++)
            {
                Part p = v.parts[i];
                if (p == null || p.Modules == null) continue;
                for (int m = 0; m < p.Modules.Count; m++)
                {
                    PartModule mod = p.Modules[m];
                    if (mod is ModuleScienceExperiment mse)
                    {
                        ScienceData[] expData = mse.GetData();
                        string subId = (expData != null && expData.Length > 0 && expData[0] != null) ? (expData[0].subjectID ?? string.Empty) : string.Empty;
                        sb.Append('E').Append(i).Append(':').Append(m).Append(':')
                          .Append(mse.Deployed ? '1' : '0').Append(mse.Inoperable ? '1' : '0').Append(':')
                          .Append(subId).Append(';');
                    }
                    else if (mod is ModuleScienceContainer msc)
                    {
                        ScienceData[] cData = msc.GetData();
                        sb.Append('C').Append(i).Append(':').Append(m).Append(':');
                        if (cData != null)
                        {
                            sb.Append(cData.Length).Append(':');
                            for (int d = 0; d < cData.Length; d++)
                                sb.Append(cData[d]?.subjectID ?? string.Empty).Append(',');
                        }
                        sb.Append(';');
                    }
                    else if (mod is ModuleInventoryPart mip)
                    {
                        sb.Append('I').Append(i).Append(':').Append(m).Append(':');
                        if (mip.storedParts != null)
                        {
                            foreach (var sp in mip.storedParts.Values)
                            {
                                if (sp != null)
                                    sb.Append(sp.slotIndex).Append('=').Append(sp.partName ?? string.Empty).Append('x').Append(sp.quantity).Append(',');
                            }
                        }
                        sb.Append(';');
                    }
                }
            }
            return sb.ToString();
        }

        private static bool IsUnsafeForGenericModuleSync(string moduleName)
        {
            switch (moduleName)
            {
                case "ModuleEngines":
                case "ModuleEnginesFX":
                case "ModuleGimbal":
                case "ModuleReactionWheel":
                case "ModuleCommand":
                case "KerbalEVA":
                case "ModuleDockingNode":
                case "ModuleWheelBase":
                case "ModuleWheelMotor":
                case "ModuleWheelMotorSteering":
                case "ModuleWheelSteering":
                case "ModuleWheelBrakes":
                case "ModuleWheelSuspension":
                case "ModuleWheelBogey":
                case "ModuleWheelDamage":
                case "ModuleWheelDeployment":
                case "ModuleAeroSurface":
                case "ModuleControlSurface":
                case "ModuleLiftingSurface":
                case "ModuleSAS":
                case "ModuleDataTransmitter":
                // These three have dedicated in-place sync logic already.
                case "ModuleScienceExperiment":
                case "ModuleScienceContainer":
                case "ModuleInventoryPart":
                    return true;
                default:
                    return false;
            }
        }

        // Generic persistent-state signature over all safe PartModules. When it changes,
        // the authority sends a full ProtoVessel and the remote client applies the changed
        // module nodes in place. This covers solar panels, antennas, fairings, parachutes,
        // gear, cargo, converters, robotics and most other PAW-driven part state.
        private static string ComputePartStateSignature(Vessel v)
        {
            if (v?.parts == null) return string.Empty;
            if (v.vesselType == VesselType.Debris
                || v.vesselType == VesselType.EVA
                || v.vesselType == VesselType.Flag || v.vesselType == VesselType.SpaceObject)
                return string.Empty;
            var sb = new System.Text.StringBuilder(512);
            for (int i = 0; i < v.parts.Count; i++)
            {
                Part p = v.parts[i];
                if (p == null) continue;
                sb.Append(i).Append(':').Append((int)p.State).Append(';');
                if (p.Modules == null) continue;
                for (int m = 0; m < p.Modules.Count; m++)
                {
                    PartModule mod = p.Modules[m];
                    if (mod == null || IsUnsafeForGenericModuleSync(mod.moduleName)) continue;
                    try
                    {
                        var node = new ConfigNode("MODULE");
                        mod.Save(node);
                        sb.Append(mod.moduleName).Append('=').Append(node.ToString()).Append(';');
                    }
                    catch { }
                }
            }
            // Dedicated science and inventory modules are deliberately excluded from
            // generic Load() because they need in-place application. They still must
            // participate in change detection, including on an EVA Kerbal picking up
            // construction debris.
            sb.Append(ComputeScienceInventorySignature(v));
            return sb.ToString();
        }

        private static void SyncPartModulesGeneric(Part p, ProtoPartSnapshot pps)
        {
            if (p?.Modules == null || pps?.modules == null) return;
            bool refreshed = false;
            var ordinals = new Dictionary<string, int>();
            for (int m = 0; m < p.Modules.Count; m++)
            {
                PartModule mod = p.Modules[m];
                if (mod == null || IsUnsafeForGenericModuleSync(mod.moduleName)) continue;

                string name = mod.moduleName;
                ordinals.TryGetValue(name, out int ord);
                ordinals[name] = ord + 1;

                ProtoPartModuleSnapshot snap = FindModuleSnapshotByOrdinal(mod, pps, ord);
                ConfigNode remoteNode = snap?.moduleValues;
                if (remoteNode == null) continue;

                try
                {
                    var localNode = new ConfigNode("MODULE");
                    mod.Save(localNode);
                    // Parachute visuals must be refreshed even when the saved node looks
                    // identical: KSP keeps the canopy object inactive until the animation runs.
                    if (mod is ModuleParachute chute)
                        SyncParachuteVisual(chute, remoteNode);
                    if (string.Equals(localNode.ToString(), remoteNode.ToString(), StringComparison.Ordinal))
                        continue;
                    mod.Load(remoteNode);
                    refreshed = true;
                }
                catch { }
            }
            if (refreshed)
            {
                try { MonoUtilities.RefreshPartContextWindow(p); } catch { }
            }
        }

        private static void SyncParachuteVisual(ModuleParachute chute, ConfigNode node)
        {
            if (chute == null || node == null) return;
            string state = node.GetValue("persistentState");
            if (string.IsNullOrEmpty(state)) state = chute.persistentState;
            try
            {
                string clip = null;
                if (state == "DEPLOYED")
                {
                    chute.deploymentState = ModuleParachute.deploymentStates.DEPLOYED;
                    _chuteFullyDeployedMethod?.Invoke(chute, null);
                    clip = chute.fullyDeployedAnimation;
                }
                else if (state == "SEMIDEPLOYED" || state == "PRELAUNCHED" || state == "ACTIVE")
                {
                    chute.deploymentState = ModuleParachute.deploymentStates.SEMIDEPLOYED;
                    _chuteSemiDeployedMethod?.Invoke(chute, null);
                    clip = chute.semiDeployedAnimation;
                }
                else if (state == "CUT")
                {
                    chute.deploymentState = ModuleParachute.deploymentStates.CUT;
                }

                Part p = chute.part;
                if (p == null) return;

                // KSP keeps the canopy object inactive until the deploy animation runs.
                // Activate the named canopy transforms and play the clip directly.
                Transform[] transforms = p.GetComponentsInChildren<Transform>(true);
                for (int i = 0; i < transforms.Length; i++)
                {
                    Transform tr = transforms[i];
                    if (tr == null || tr.gameObject == null) continue;
                    string n = tr.name.ToLowerInvariant();
                    if ((n.Contains("parachute") || n.Contains("chute") || n.Contains("canopy"))
                        && !tr.gameObject.activeSelf)
                        tr.gameObject.SetActive(true);
                }

                if (!string.IsNullOrEmpty(clip))
                {
                    // UnityEngine.Animation lives in UnityEngine.AnimationModule, which is
                    // not referenced by the mod project. Play the clip through reflection.
                    try
                    {
                        Type animationType = Type.GetType("UnityEngine.Animation, UnityEngine.AnimationModule");
                        if (animationType != null)
                        {
                            Component anim = p.GetComponentInChildren(animationType, true);
                            if (anim != null)
                            {
                                MethodInfo play = animationType.GetMethod("Play", new Type[] { typeof(string) });
                                if (play != null) play.Invoke(anim, new object[] { clip });
                            }
                        }
                    }
                    catch { }
                }

                Renderer[] renderers = p.GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < renderers.Length; i++)
                {
                    Renderer r = renderers[i];
                    if (r == null) continue;
                    if (!r.enabled) r.enabled = true;
                    if (r.forceRenderingOff) r.forceRenderingOff = false;
                }
            }
            catch { }
        }

        private static ProtoPartModuleSnapshot FindModuleSnapshotByOrdinal(PartModule module, ProtoPartSnapshot pps, int targetOrdinal)
        {
            if (pps?.modules == null || module == null) return null;
            string modName = module.moduleName;
            int seen = 0;
            for (int k = 0; k < pps.modules.Count; k++)
            {
                var snap = pps.modules[k];
                if (snap != null && string.Equals(snap.moduleName, modName, StringComparison.Ordinal))
                {
                    if (seen == targetOrdinal) return snap;
                    seen++;
                }
            }
            return null;
        }

        private static void SyncPartScienceAndInventory(Part p, ProtoPartSnapshot pps)
        {
            if (p == null || p.Modules == null || pps?.modules == null) return;
            int mseIdx = 0, mscIdx = 0, mipIdx = 0;
            bool refreshed = false;
            for (int m = 0; m < p.Modules.Count; m++)
            {
                PartModule mod = p.Modules[m];
                if (mod is ModuleScienceExperiment mse)
                {
                    var snap = FindModuleSnapshotByOrdinal(mse, pps, mseIdx++);
                    ConfigNode snapNode = snap?.moduleValues;
                    if (snapNode == null) continue;
                    bool targetDep = false;
                    bool.TryParse(snapNode.GetValue("Deployed"), out targetDep);
                    bool targetInop = false;
                    bool.TryParse(snapNode.GetValue("Inoperable"), out targetInop);
                    ConfigNode targetSd = snapNode.GetNode("ScienceData");
                    string targetId = targetSd?.GetValue("id") ?? string.Empty;
                    ScienceData[] expData = mse.GetData();
                    string localId = (expData != null && expData.Length > 0 && expData[0] != null) ? (expData[0].subjectID ?? string.Empty) : string.Empty;
                    if (mse.Deployed != targetDep || mse.Inoperable != targetInop || !string.Equals(localId, targetId, StringComparison.Ordinal))
                    {
                        try
                        {
                            if (targetSd == null && expData != null)
                            {
                                for (int ed = 0; ed < expData.Length; ed++)
                                    if (expData[ed] != null) try { mse.DumpData(expData[ed]); } catch { }
                            }
                            mse.Load(snapNode);
                            mse.Deployed = targetDep;
                            mse.Inoperable = targetInop;
                            refreshed = true;
                        }
                        catch { }
                    }
                }
                else if (mod is ModuleScienceContainer msc)
                {
                    var snap = FindModuleSnapshotByOrdinal(msc, pps, mscIdx++);
                    ConfigNode snapNode = snap?.moduleValues;
                    if (snapNode == null) continue;
                    ConfigNode[] sdNodes = snapNode.GetNodes("ScienceData");
                    ScienceData[] cData = msc.GetData();
                    int localCount = cData != null ? cData.Length : 0;
                    bool changed = localCount != sdNodes.Length;
                    if (!changed && cData != null)
                    {
                        for (int d = 0; d < sdNodes.Length; d++)
                        {
                            if (!string.Equals(cData[d]?.subjectID ?? string.Empty, sdNodes[d]?.GetValue("id") ?? string.Empty, StringComparison.Ordinal))
                            {
                                changed = true;
                                break;
                            }
                        }
                    }
                    if (changed)
                    {
                        try
                        {
                            if (cData != null)
                            {
                                for (int cd = 0; cd < cData.Length; cd++)
                                    if (cData[cd] != null) try { msc.RemoveData(cData[cd]); } catch { }
                            }
                            msc.Load(snapNode);
                            refreshed = true;
                        }
                        catch { }
                    }
                }
                else if (mod is ModuleInventoryPart mip)
                {
                    var snap = FindModuleSnapshotByOrdinal(mip, pps, mipIdx++);
                    ConfigNode snapNode = snap?.moduleValues;
                    if (snapNode == null) continue;
                    try
                    {
                        var localNode = new ConfigNode("MODULE");
                        mip.Save(localNode);
                        string localInv = localNode.GetNode("STOREDPARTS")?.ToString() ?? string.Empty;
                        string remoteInv = snapNode.GetNode("STOREDPARTS")?.ToString() ?? string.Empty;
                        if (!string.Equals(localInv, remoteInv, StringComparison.Ordinal))
                        {
                            for (int sl = 0; sl < mip.InventorySlots; sl++)
                            {
                                try { mip.ClearPartAtSlot(sl); } catch { }
                            }
                            mip.Load(snapNode);
                            refreshed = true;
                        }
                    }
                    catch { }
                }
            }
            if (refreshed)
            {
                try { MonoUtilities.RefreshPartContextWindow(p); } catch { }
            }
        }

        private static readonly FieldInfo _firstStatsField = typeof(VesselPrecalculate).GetField(
            "firstStatsRunComplete",
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        private static readonly MethodInfo _chuteSemiDeployedMethod = typeof(ModuleParachute).GetMethod(
            "OnParachuteSemiDeployed",
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private static readonly MethodInfo _chuteFullyDeployedMethod = typeof(ModuleParachute).GetMethod(
            "OnParachuteFullyDeployed",
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        private static readonly FieldInfo _mseExperimentDataField = typeof(ModuleScienceExperiment).GetField(
            "experimentData",
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        private static void EnsureRemoteDiscovered(Vessel v)
        {
            if (v == null || v.DiscoveryInfo == null) return;
            // Do not grant Tracking Station map icons beyond the local facility level.
            if (ScenarioUpgradeableFacilities.GetFacilityLevel(SpaceCenterFacility.TrackingStation) < 0.5f)
                return;
            if ((v.DiscoveryInfo.Level & DiscoveryLevels.Owned) != 0) return;

            // DiscoveryInfo.SetLevel fires onKnowledgeChanged. KSP's CometVessel handler throws
            // an NRE for non-comet vessels, so only do this once, when the level really changes.
            try
            {
                v.DiscoveryInfo.SetLevel(DiscoveryLevels.Owned);
                v.DiscoveryInfo.HaveKnowledgeAbout(DiscoveryLevels.Owned);
            }
            catch { }
        }

        private static void SetRemotePrecalcEnabled(Vessel v, bool enabled)
        {
            if (v == null || v.precalc == null) return;
            if (v.precalc.enabled != enabled) v.precalc.enabled = enabled;
            if (!enabled && _firstStatsField != null)
            {
                try { _firstStatsField.SetValue(v.precalc, true); } catch { }
            }
        }

        private static readonly MethodInfo _addOrbitRendererMethod = typeof(Vessel).GetMethod(
            "AddOrbitRenderer",
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        private static readonly Color[] RemoteOrbitPalette =
        {
            new Color(1.00f, 0.23f, 0.19f), // red
            new Color(1.00f, 0.58f, 0.00f), // orange
            new Color(1.00f, 0.80f, 0.00f), // yellow
            new Color(0.20f, 0.78f, 0.35f), // green
            new Color(0.00f, 0.78f, 0.75f), // teal
            new Color(0.00f, 0.48f, 1.00f), // blue
            new Color(0.35f, 0.34f, 0.84f), // indigo
            new Color(0.69f, 0.32f, 0.87f), // purple
            new Color(1.00f, 0.18f, 0.33f), // pink
            new Color(0.64f, 0.52f, 0.36f)  // brown
        };

        private void ApplyRemoteOrbitColor(Vessel v, int ownerId)
        {
            if (v == null || ownerId == 0 || ownerId == _net.LocalPlayerId) return;
            if (v.vesselType == VesselType.Debris || v.vesselType == VesselType.EVA) return;
            var renderer = v.orbitDriver?.Renderer ?? v.orbitRenderer;
            if (renderer == null) return;
            Color color = RemoteOrbitPalette[(Math.Max(1, ownerId) - 1) % RemoteOrbitPalette.Length];
            if (renderer.orbitColor == color) return;
            renderer.orbitColor = color;
            renderer.SetColor(color);
        }

        private static Vessel GetSelectedDebris()
        {
            if (MapView.fetch == null) return null;
            MapObject target = MapView.MapCamera?.target;
            if (target == null || target.vessel == null) return null;
            return target.vessel.vesselType == VesselType.Debris ? target.vessel : null;
        }

        private static bool IsSelectedDebris(Vessel v)
        {
            return v != null && GetSelectedDebris() == v;
        }

        private void UpdateSelectedDebrisOrbit()
        {
            Vessel selected = GetSelectedDebris();
            string selectedId = selected != null ? selected.id.ToString() : string.Empty;
            if (selected != null) EnsureOrbitRenderer(selected, true);
            if (selectedId == _selectedDebrisVid) return;

            string previousId = _selectedDebrisVid;
            _selectedDebrisVid = selectedId;
            if (string.IsNullOrEmpty(previousId) || FlightGlobals.Vessels == null) return;

            Vessel previous = null;
            for (int i = 0; i < FlightGlobals.Vessels.Count; i++)
            {
                Vessel v = FlightGlobals.Vessels[i];
                if (v != null && v.id.ToString() == previousId)
                {
                    previous = v;
                    break;
                }
            }
            if (previous != null)
            {
                bool allowDebrisMap = !IsRemoteOwned(previousId) && !_remoteOwners.ContainsKey(previousId);
                EnsureOrbitRenderer(previous, allowDebrisMap);
            }
        }

        private static bool EnsureOrbitRenderer(Vessel v, bool allowDebrisMap = false)
        {
            if (v == null || !IsSyncableVesselType(v.vesselType)) return false;

            // EVA never gets a second map line. Debris gets one only when it belongs to
            // the local player: remote boosters used to add an unwanted third trajectory.
            bool mapAllowed = v.vesselType != VesselType.EVA
                && (v.vesselType != VesselType.Debris || allowDebrisMap);
            if (!mapAllowed)
            {
                if (v.orbitDriver?.Renderer != null)
                    v.orbitDriver.Renderer.drawMode = OrbitRendererBase.DrawMode.OFF;
                if (v.orbitRenderer != null)
                    v.orbitRenderer.drawMode = OrbitRendererBase.DrawMode.OFF;
                return false;
            }

            bool isFlightOrOrbit = v.situation == Vessel.Situations.FLYING
                || v.situation == Vessel.Situations.SUB_ORBITAL
                || v.situation == Vessel.Situations.ORBITING
                || v.situation == Vessel.Situations.ESCAPING;

            // LMP uses KSP's native OrbitRenderer. Prefer it and only fall back to the
            // project renderer when the driver has none, so remote orbits behave stock.
            if (v.orbitRenderer != null && v.orbitDriver != null && v.orbitDriver.Renderer != null
                && v.orbitRenderer != v.orbitDriver.Renderer)
            {
                v.orbitRenderer.drawMode = OrbitRendererBase.DrawMode.OFF;
            }

            if (v.orbitDriver != null && v.orbitDriver.Renderer != null)
            {
                var renderer = v.orbitDriver.Renderer;
                if (isFlightOrOrbit && renderer.drawMode == OrbitRendererBase.DrawMode.OFF)
                    renderer.drawMode = OrbitRendererBase.DrawMode.REDRAW_AND_RECALCULATE;
                return false;
            }

            if (v.orbitRenderer != null)
            {
                if (isFlightOrOrbit && v.orbitRenderer.drawMode == OrbitRendererBase.DrawMode.OFF)
                    v.orbitRenderer.drawMode = OrbitRendererBase.DrawMode.REDRAW_AND_RECALCULATE;
                return false;
            }
            if (MapView.fetch != null)
            {
                try
                {
                    _addOrbitRendererMethod?.Invoke(v, null);
                    return v.orbitRenderer != null;
                }
                catch { }
            }
            return false;
        }

        private static bool HasAllPartsLoaded(ConfigNode vesselNode, out string missingPartName)
        {
            missingPartName = string.Empty;
            if (vesselNode == null || PartLoader.LoadedPartsList == null) return true;
            ConfigNode[] partNodes = vesselNode.GetNodes("PART");
            for (int i = 0; i < partNodes.Length; i++)
            {
                string pName = partNodes[i].GetValue("name");
                if (string.IsNullOrEmpty(pName)) continue;
                // KSP part names in ProtoVessel use dots for underscores in AvailablePart.name or direct match
                if (PartLoader.getPartInfoByName(pName) == null && PartLoader.getPartInfoByName(pName.Replace('_', '.')) == null)
                {
                    missingPartName = pName;
                    return false;
                }
            }
            return true;
        }

        // Repair invalid / NaN orbit snapshots before KSP ever calls ProtoVessel.Load.
        // KSP removes vessels with NaN orbits during the next OrbitDriver tick, which was
        // destroying the friend's craft right after a scene switch and leaving debris at
        // the planet center. Prefer the live interpolation target; otherwise fall back to
        // a valid landed snapshot only when the proto has finite surface coordinates.
        private bool TryRepairProtoVesselOrbit(ProtoVessel proto, string vesselId, out CelestialBody body)
        {
            body = null;
            if (proto == null) return false;

            int bodyIdx = proto.orbitSnapShot != null ? proto.orbitSnapShot.ReferenceBodyIndex : -1;
            if (bodyIdx >= 0 && bodyIdx < FlightGlobals.Bodies.Count)
                body = FlightGlobals.Bodies[bodyIdx];
            if (body == null) body = FlightGlobals.GetHomeBody();
            if (body == null) return false;

            bool flying = proto.situation == Vessel.Situations.FLYING
                || proto.situation == Vessel.Situations.SUB_ORBITAL
                || proto.situation == Vessel.Situations.ORBITING
                || proto.situation == Vessel.Situations.ESCAPING;

            bool orbitValid = proto.orbitSnapShot != null && IsValidOrbit(
                proto.orbitSnapShot.semiMajorAxis, proto.orbitSnapShot.eccentricity,
                proto.orbitSnapShot.inclination, proto.orbitSnapShot.LAN,
                proto.orbitSnapShot.argOfPeriapsis, proto.orbitSnapShot.meanAnomalyAtEpoch,
                proto.orbitSnapShot.epoch);

            if (!orbitValid && _interpCache.TryGetValue(vesselId, out InterpolationTarget t) && t.Body != null)
            {
                try
                {
                    Vector3d wp = t.GetWorldPos();
                    Vector3d wv = t.GetWorldObtVel(wp);
                    if (IsValidVector3d(wp) && IsValidVector3d(wv) && wv.sqrMagnitude > 1.0)
                    {
                        var live = new Orbit();
                        live.UpdateFromStateVectors((wp - t.Body.position).xzy, wv.xzy, t.Body, Planetarium.GetUniversalTime());
                        if (IsValidOrbit(live.semiMajorAxis, live.eccentricity, live.inclination, live.LAN,
                            live.argumentOfPeriapsis, live.meanAnomalyAtEpoch, live.epoch))
                        {
                            proto.orbitSnapShot = new OrbitSnapshot(live);
                            body = t.Body;
                            if (Enum.TryParse(t.Situation, out Vessel.Situations liveSit))
                            {
                                proto.situation = liveSit;
                                proto.landed = (liveSit == Vessel.Situations.LANDED || liveSit == Vessel.Situations.PRELAUNCH);
                                proto.splashed = (liveSit == Vessel.Situations.SPLASHED);
                            }
                            orbitValid = true;
                        }
                    }
                }
                catch { }
            }

            if (orbitValid)
            {
                if (proto.orbitSnapShot != null && (proto.orbitSnapShot.ReferenceBodyIndex < 0 || proto.orbitSnapShot.ReferenceBodyIndex >= FlightGlobals.Bodies.Count))
                    proto.orbitSnapShot.ReferenceBodyIndex = FlightGlobals.Bodies.IndexOf(body);
                return true;
            }

            // No live target yet. A landed/prelaunch proto can be kept safely at its surface
            // coordinates; a flying proto with no valid orbit must wait for the next state packet.
            if (!flying && IsFinite(proto.latitude) && IsFinite(proto.longitude) && IsFinite(proto.altitude))
            {
                proto.situation = Vessel.Situations.LANDED;
                proto.landed = true;
                proto.splashed = false;
                proto.orbitSnapShot = new OrbitSnapshot(body);
                return true;
            }

            return false;
        }

        // Editor / Space Center safe path: cache the incoming ProtoVessel in flightState
        // without instantiating a Vessel. This keeps launch-pad occupancy and crew filtering
        // working while avoiding KSP editor crashes from remote Vessel.Load().
        private void StoreRemoteProtoVesselOnly(ConfigNode vesselNode, VesselProtoPacket protoPkt, Guid guid, VesselType parsedVt)
        {
            if (vesselNode == null || HighLogic.CurrentGame?.flightState?.protoVessels == null) return;
            try
            {
                var proto = new ProtoVessel(vesselNode, HighLogic.CurrentGame);
                ApplyBodyNameToProto(proto, protoPkt.BodyName);
                proto.vesselID = guid;
                if (parsedVt != VesselType.Unknown) proto.vesselType = parsedVt;
                proto.vesselRef = null;
                if (!string.IsNullOrEmpty(proto.landedAt))
                    _remoteLandedAt[protoPkt.VesselId] = proto.landedAt;
                proto.landedAt = string.Empty;
                proto.displaylandedAt = string.Empty;
                if (proto.discoveryInfo == null)
                {
                    var dNode = new ConfigNode("DISCOVERY");
                    dNode.AddValue("state", (int)DiscoveryLevels.Owned);
                    dNode.AddValue("lastState", (int)DiscoveryLevels.Owned);
                    proto.discoveryInfo = dNode;
                }

                if (!TryRepairProtoVesselOrbit(proto, protoPkt.VesselId, out _))
                {
                    _invalidProtoBackoffUntil[protoPkt.VesselId] = Time.unscaledTime + 2.0f;
                    CoopDiagnostics.Throttled($"proto_defer_{protoPkt.VesselId}", 10f, "Proto", 0,
                        protoPkt.VesselId, $"Deferred proto '{protoPkt.VesselName}': invalid orbit in {HighLogic.LoadedScene}.");
                    return;
                }
                _invalidProtoBackoffUntil.Remove(protoPkt.VesselId);
                if (parsedVt == VesselType.Debris && !IsFlyingDebrisProto(proto))
                    return;

                var pList = HighLogic.CurrentGame.flightState.protoVessels;
                int pIdx = pList.FindIndex(x => x != null && x.vesselID == guid);
                if (pIdx >= 0) pList[pIdx] = proto;
                else pList.Add(proto);

                OnProtoArrived?.Invoke(protoPkt.VesselId);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[KSPCoop] Failed to cache remote ProtoVessel '{protoPkt.VesselName}' in {HighLogic.LoadedScene}: {ex.Message}");
            }
        }

        private bool IsQuarantined(string vesselId)
        {
            return !string.IsNullOrEmpty(vesselId)
                && _localQuarantineUntil.TryGetValue(vesselId, out float until)
                && Time.unscaledTime < until;
        }

        private void QuarantineVessel(string vesselId, float seconds = 0.4f)
        {
            if (!string.IsNullOrEmpty(vesselId))
                _localQuarantineUntil[vesselId] = Time.unscaledTime + seconds;
        }

        public void HandleRemoteProtoVessel(VesselProtoPacket protoPkt)
        {
            if (protoPkt == null || string.IsNullOrEmpty(protoPkt.VesselId)) return;
            if (IsQuarantined(protoPkt.VesselId)) return;
            // A recovered/removed ship must not come back from a late proto packet.
            if (_recoveredVids.Contains(protoPkt.VesselId)) return;
            if (Enum.TryParse(protoPkt.VesselType, out VesselType parsedVt) && !IsSyncableVesselType(parsedVt))
                return;
            // Flying debris (boosters/stages) is allowed; grounded debris remains local-only
            // and is purged by PurgeRemoteDebrisTrajectories.
            if (_recentlyRemovedUntil.TryGetValue(protoPkt.VesselId, out float remUntil) && Time.unscaledTime < remUntil)
                return;

            _applyingRemote = true;
            try
            {
                ConfigNode node = ConfigNode.Parse(protoPkt.ProtoNodeText);
                if (node == null) return;

                ConfigNode vesselNode = node.GetNode("VESSEL");
                if (vesselNode == null) vesselNode = node;

                if (!Guid.TryParse(protoPkt.VesselId, out Guid protoGuid))
                    return;

                // Drop echoes of our own vessels before constructing a ProtoVessel. This was
                // the other half of the proto ping-pong loop between host and client.
                if (HasAuthority(protoPkt.VesselId) && !IsActingAsCoPilotOn(protoPkt.VesselId))
                    return;
                if (FlightGlobals.ActiveVessel != null && FlightGlobals.ActiveVessel.id == protoGuid)
                    return;

                // Backoff for protos we cannot validate yet. The old code constructed a new
                // ProtoVessel and wrote a warning for every packet, which burned tens of GB.
                if (_invalidProtoBackoffUntil.TryGetValue(protoPkt.VesselId, out float invalidUntil)
                    && Time.unscaledTime < invalidUntil)
                    return;

                // Editor and Space Center must never instantiate remote Vessels. Only update
                // the protoVessel list so the craft appears in the launch-pad occupancy check.
                if (HighLogic.LoadedScene != GameScenes.FLIGHT && HighLogic.LoadedScene != GameScenes.TRACKSTATION)
                {
                    StoreRemoteProtoVesselOnly(vesselNode, protoPkt, protoGuid, parsedVt);
                    return;
                }

                if (parsedVt != VesselType.EVA && !HasAllPartsLoaded(vesselNode, out string missingPart))
                {
                    Debug.LogWarning($"[KSPCoop] Skipping vessel '{protoPkt.VesselName}': missing part '{missingPart}' (missing mod/DLC).");
                    ScreenMessages.PostScreenMessage(CoopL10n.Tr("MSG_PART_MISSING", protoPkt.VesselName, missingPart), 5f, ScreenMessageStyle.UPPER_CENTER);
                    return;
                }

                Guid guid = protoGuid;
                Vessel existing = FlightGlobals.Vessels != null ? FlightGlobals.Vessels.Find(v => v.id == guid) : null;

                if (existing != null)
                {
                    if (FlightGlobals.ActiveVessel == existing && HasAuthority(protoPkt.VesselId))
                        return;

                    var proto = new ProtoVessel(vesselNode, HighLogic.CurrentGame);
                    ApplyBodyNameToProto(proto, protoPkt.BodyName);
                    if (Enum.TryParse(protoPkt.VesselType, out VesselType vt) && vt != VesselType.Unknown)
                    {
                        proto.vesselType = vt;
                        existing.vesselType = vt;
                    }
                    if (!string.IsNullOrEmpty(proto.landedAt))
                        _remoteLandedAt[protoPkt.VesselId] = proto.landedAt;
                    proto.landedAt = string.Empty;
                    proto.displaylandedAt = string.Empty;

                    if (!TryRepairProtoVesselOrbit(proto, protoPkt.VesselId, out _))
                    {
                        _invalidProtoBackoffUntil[protoPkt.VesselId] = Time.unscaledTime + 2.0f;
                        CoopDiagnostics.Throttled($"proto_defer_{protoPkt.VesselId}", 10f, "Proto", 0,
                            protoPkt.VesselId, $"Ignored proto update '{protoPkt.VesselName}': invalid orbit.");
                        return;
                    }
                    _invalidProtoBackoffUntil.Remove(protoPkt.VesselId);
                    if (parsedVt == VesselType.Debris && !IsFlyingDebrisProto(proto))
                        return;

                    bool partCountChanged = existing.loaded && existing.parts != null && proto.protoPartSnapshots != null
                        && proto.protoPartSnapshots.Count != existing.parts.Count;

                    if (_interpCache.TryGetValue(protoPkt.VesselId, out var freshTarget) && freshTarget.Body != null)
                    {
                        Vector3d freshWorld = freshTarget.GetWorldPos();
                        freshTarget.Body.GetLatLonAlt(freshWorld, out double fLat, out double fLon, out double fAlt);
                        if (IsFinite(fLat) && IsFinite(fLon) && IsFinite(fAlt))
                        {
                            proto.latitude = fLat;
                            proto.longitude = fLon;
                            proto.altitude = fAlt;
                        }
                        if (Enum.TryParse(freshTarget.Situation, out Vessel.Situations freshSit))
                        {
                            // Compute live Orbit from state vectors if existing.orbit is not yet valid, so FlightDriver spawns at exact live pos & vel
                            Orbit orbToSnap = existing.orbit;
                            bool hasValidOrb = orbToSnap != null && IsValidOrbit(orbToSnap.semiMajorAxis, orbToSnap.eccentricity, orbToSnap.inclination, orbToSnap.LAN, orbToSnap.argumentOfPeriapsis, orbToSnap.meanAnomalyAtEpoch, orbToSnap.epoch);
                            if (!hasValidOrb && (freshSit == Vessel.Situations.FLYING || freshSit == Vessel.Situations.SUB_ORBITAL || freshSit == Vessel.Situations.ORBITING || freshSit == Vessel.Situations.ESCAPING))
                            {
                                try
                                {
                                    Vector3d relOrbPos = freshWorld - freshTarget.Body.position;
                                    Vector3d relOrbVel = freshTarget.GetWorldObtVel(freshWorld);
                                    if (IsValidVector3d(relOrbPos) && IsValidVector3d(relOrbVel) && relOrbVel.sqrMagnitude > 1.0)
                                    {
                                        var liveOrb = new Orbit();
                                        liveOrb.UpdateFromStateVectors(relOrbPos.xzy, relOrbVel.xzy, freshTarget.Body, Planetarium.GetUniversalTime());
                                        if (IsValidOrbit(liveOrb.semiMajorAxis, liveOrb.eccentricity, liveOrb.inclination, liveOrb.LAN, liveOrb.argumentOfPeriapsis, liveOrb.meanAnomalyAtEpoch, liveOrb.epoch))
                                        {
                                            orbToSnap = liveOrb;
                                            hasValidOrb = true;
                                        }
                                    }
                                }
                                catch { }
                            }
                            if (hasValidOrb)
                            {
                                proto.orbitSnapShot = new OrbitSnapshot(orbToSnap);
                                proto.situation = freshSit;
                                proto.landed = (freshSit == Vessel.Situations.LANDED || freshSit == Vessel.Situations.PRELAUNCH);
                                proto.splashed = (freshSit == Vessel.Situations.SPLASHED);
                            }
                            else if (freshSit == Vessel.Situations.LANDED || freshSit == Vessel.Situations.PRELAUNCH || freshSit == Vessel.Situations.SPLASHED)
                            {
                                proto.situation = freshSit;
                                proto.landed = (freshSit == Vessel.Situations.LANDED || freshSit == Vessel.Situations.PRELAUNCH);
                                proto.splashed = (freshSit == Vessel.Situations.SPLASHED);
                            }
                        }
                    }

                    if (HighLogic.LoadedScene != GameScenes.TRACKSTATION)
                    {
                        proto.vesselRef = existing;
                        existing.protoVessel = proto;
                    }
                    if (HighLogic.CurrentGame?.flightState?.protoVessels != null)
                    {
                        var pList = HighLogic.CurrentGame.flightState.protoVessels;
                        int pIdx = pList.FindIndex(x => x != null && x.vesselID == guid);
                        if (pIdx >= 0) pList[pIdx] = proto;
                        else pList.Add(proto);
                    }
                    EnsureRemoteDiscovered(existing);
                    if (existing.loaded) EnsureRemoteVesselVisible(existing);
                    TuneVesselRanges(existing);
                    _authorities.TryGetValue(protoPkt.VesselId, out int existingOwner);
                    EnsureOrbitRenderer(existing, existingOwner == _net.LocalPlayerId || IsSelectedDebris(existing));
                    ApplyRemoteOrbitColor(existing, existingOwner);
                    if (HighLogic.LoadedScene == GameScenes.TRACKSTATION && partCountChanged)
                    {
                        RefreshTrackingStationList();
                    }
                    if (existing.loaded && existing.parts != null && proto.protoPartSnapshots != null && proto.protoPartSnapshots.Count == existing.parts.Count)
                    {
                        bool crewChanged = false;
                        // Sync exact per-part resources (LiquidFuel, Oxidizer, SolidFuel, MonoPropellant, EC), science/inventory, and crew without reloading vessel
                        for (int i = 0; i < existing.parts.Count; i++)
                        {
                            Part p = existing.parts[i];
                            var pps = proto.protoPartSnapshots[i];
                            if (p == null || pps == null) continue;
                            if (p.Resources != null && pps.resources != null)
                            {
                                for (int r = 0; r < pps.resources.Count; r++)
                                {
                                    var pres = pps.resources[r];
                                    if (pres == null) continue;
                                    PartResource res = p.Resources.Get(pres.resourceName);
                                    if (res != null)
                                        res.amount = pres.amount;
                                }
                            }
                            SyncPartScienceAndInventory(p, pps);
                            SyncPartModulesGeneric(p, pps);
                            if (p.protoModuleCrew != null && pps.protoCrewNames != null)
                            {
                                for (int c = p.protoModuleCrew.Count - 1; c >= 0; c--)
                                {
                                    var pcm = p.protoModuleCrew[c];
                                    if (pcm != null && !pps.protoCrewNames.Contains(pcm.name))
                                    {
                                        p.RemoveCrewmember(pcm);
                                        if (IsCrewOnAnotherVessel(pcm.name, existing.id))
                                            pcm.rosterStatus = ProtoCrewMember.RosterStatus.Assigned;
                                        crewChanged = true;
                                    }
                                }
                                if (HighLogic.CurrentGame?.CrewRoster != null)
                                {
                                    for (int c = 0; c < pps.protoCrewNames.Count; c++)
                                    {
                                        string cname = pps.protoCrewNames[c];
                                        if (string.IsNullOrEmpty(cname)) continue;
                                        if (!p.protoModuleCrew.Exists(m => m != null && m.name == cname))
                                        {
                                            ProtoCrewMember rosterKerbal = HighLogic.CurrentGame.CrewRoster[cname];
                                            if (rosterKerbal != null)
                                            {
                                                p.AddCrewmember(rosterKerbal);
                                                crewChanged = true;
                                            }
                                        }
                                    }
                                }
                            }
                        }
                        if (crewChanged)
                        {
                            try
                            {
                                existing.RebuildCrewList();
                                existing.SpawnCrew();
                                GameEvents.onVesselWasModified.Fire(existing);
                                GameEvents.onVesselCrewWasModified.Fire(existing);
                            }
                            catch { }
                        }
                    }
                    float nowRebuild = Time.unscaledTime;
                    float lastRebuild = _lastPartRebuildAt.TryGetValue(protoPkt.VesselId, out float lastRb) ? lastRb : -999f;
                    int protoPartCount = proto.protoPartSnapshots != null ? proto.protoPartSnapshots.Count : 0;
                    int lastProtoPartCount = _lastProtoPartCount.TryGetValue(protoPkt.VesselId, out int lpc) ? lpc : -1;
                    if (HighLogic.LoadedScene == GameScenes.FLIGHT && partCountChanged
                        && protoPartCount != lastProtoPartCount
                        && nowRebuild - lastRebuild > 3.0f
                        && FlightGlobals.ActiveVessel != null
                        && existing != FlightGlobals.ActiveVessel
                        && existing.mainBody == FlightGlobals.ActiveVessel.mainBody
                        && (existing.GetWorldPos3D() - FlightGlobals.ActiveVessel.GetWorldPos3D()).sqrMagnitude <= 5000.0 * 5000.0)
                    {
                        _lastProtoPartCount[protoPkt.VesselId] = protoPartCount;
                        _lastPartRebuildAt[protoPkt.VesselId] = nowRebuild;
                        _lastAppliedEngineState.Remove(protoPkt.VesselId);
                        try
                        {
                            existing.GoOnRails();
                            existing.Unload();
                            existing.Load();
                            existing.GoOffRails();
                            if (_interpCache.TryGetValue(protoPkt.VesselId, out var rebuildTarget) && rebuildTarget.Body != null)
                                SetVesselLmpPose(existing, rebuildTarget, rebuildTarget.GetWorldPos(), rebuildTarget.GetWorldRot());
                        }
                        catch { }
                    }
                    OnProtoArrived?.Invoke(protoPkt.VesselId);
                }
                else if (HighLogic.CurrentGame?.flightState != null)
                {
                    var proto = new ProtoVessel(vesselNode, HighLogic.CurrentGame);
                    ApplyBodyNameToProto(proto, protoPkt.BodyName);
                    if (Enum.TryParse(protoPkt.VesselType, out VesselType vt) && vt != VesselType.Unknown)
                    {
                        proto.vesselType = vt;
                    }
                    if (!string.IsNullOrEmpty(proto.landedAt))
                        _remoteLandedAt[protoPkt.VesselId] = proto.landedAt;
                    proto.landedAt = string.Empty;
                    proto.displaylandedAt = string.Empty;

                    if (proto.discoveryInfo == null)
                    {
                        var dNode = new ConfigNode("DISCOVERY");
                        dNode.AddValue("state", (int)DiscoveryLevels.Owned);
                        dNode.AddValue("lastState", (int)DiscoveryLevels.Owned);
                        proto.discoveryInfo = dNode;
                    }

                    // If we already have fresher live telemetry (e.g. friend already launched), apply it BEFORE proto.Load
                    // so KSP never spawns a flying friend at their old LaunchPad coordinates!
                    if (_interpCache.TryGetValue(protoPkt.VesselId, out var freshTarget) && freshTarget.Body != null)
                    {
                        Vector3d freshWorld = freshTarget.GetWorldPos();
                        freshTarget.Body.GetLatLonAlt(freshWorld, out double fLat, out double fLon, out double fAlt);
                        if (IsFinite(fLat) && IsFinite(fLon) && IsFinite(fAlt))
                        {
                            proto.latitude = fLat;
                            proto.longitude = fLon;
                            proto.altitude = fAlt;
                        }
                        if (Enum.TryParse(freshTarget.Situation, out Vessel.Situations freshSit))
                        {
                            proto.situation = freshSit;
                            proto.landed = (freshSit == Vessel.Situations.LANDED || freshSit == Vessel.Situations.PRELAUNCH);
                            proto.splashed = (freshSit == Vessel.Situations.SPLASHED);
                        }
                    }

                    if (vt == VesselType.EVA && proto.protoPartSnapshots != null && HighLogic.CurrentGame.CrewRoster != null)
                    {
                        for (int ep = 0; ep < proto.protoPartSnapshots.Count; ep++)
                        {
                            var epNames = proto.protoPartSnapshots[ep]?.protoCrewNames;
                            if (epNames == null) continue;
                            for (int ec = 0; ec < epNames.Count; ec++)
                            {
                                string cname = epNames[ec];
                                if (string.IsNullOrEmpty(cname)) continue;
                                RemoveCrewFromOtherLoadedPods(cname, guid);
                                var rPcm = HighLogic.CurrentGame.CrewRoster[cname];
                                if (rPcm != null)
                                    rPcm.rosterStatus = ProtoCrewMember.RosterStatus.Assigned;
                            }
                        }
                    }

                    if (!TryRepairProtoVesselOrbit(proto, protoPkt.VesselId, out _))
                    {
                        _invalidProtoBackoffUntil[protoPkt.VesselId] = Time.unscaledTime + 2.0f;
                        CoopDiagnostics.Throttled($"proto_defer_{protoPkt.VesselId}", 10f, "Proto", 0,
                            protoPkt.VesselId, $"Deferred proto '{protoPkt.VesselName}': invalid orbit in {HighLogic.LoadedScene}.");
                        RequestFreshProto(protoPkt.VesselId);
                        return;
                    }
                    _invalidProtoBackoffUntil.Remove(protoPkt.VesselId);
                    if (parsedVt == VesselType.Debris && !IsFlyingDebrisProto(proto))
                        return;

                    HighLogic.CurrentGame.flightState.protoVessels.Add(proto);
                    proto.Load(HighLogic.CurrentGame.flightState);

                    if (proto.vesselRef != null)
                    {
                        Vessel newV = proto.vesselRef;
                        TuneVesselRanges(newV, false);
                        SetRemotePrecalcEnabled(newV, false);
                        if (vt != VesselType.Unknown) newV.vesselType = vt;
                        if (vt == VesselType.EVA)
                        {
                            int evaOwner = _authorities.TryGetValue(protoPkt.VesselId, out int evo) ? evo : 0;
                            CoopDiagnostics.Info("EVA", evaOwner, protoPkt.VesselId,
                                $"Remote EVA proto created (loaded={newV.loaded}, packed={newV.packed})");
                        }

                        if (!FlightGlobals.Vessels.Contains(newV))
                        {
                            FlightGlobals.AddVessel(newV);
                        }
                        EnsureRemoteDiscovered(newV);
                        if (newV.loaded) EnsureRemoteVesselVisible(newV);

                        _authorities.TryGetValue(protoPkt.VesselId, out int newOwner);
                        EnsureOrbitRenderer(newV, newOwner == _net.LocalPlayerId || IsSelectedDebris(newV));
                        ApplyRemoteOrbitColor(newV, newOwner);

                        // Initialize world CoMD immediately so unloaded vessel icons never appear at planet center
                        CelestialBody protoBody = (proto.orbitSnapShot != null && proto.orbitSnapShot.ReferenceBodyIndex >= 0 && proto.orbitSnapShot.ReferenceBodyIndex < FlightGlobals.Bodies.Count)
                            ? FlightGlobals.Bodies[proto.orbitSnapShot.ReferenceBodyIndex]
                            : FlightGlobals.GetHomeBody();
                        if (_interpCache.TryGetValue(protoPkt.VesselId, out var cacheT) && cacheT.Body != null)
                        {
                            Vector3d cw = cacheT.GetWorldPos();
                            newV.CoMD = cw;
                            newV.CoM = (Vector3)cw;
                            if (newV.vesselTransform != null) newV.vesselTransform.position = cw;
                        }
                        else if (protoBody != null)
                        {
                            Vector3d pw = protoBody.GetWorldSurfacePosition(proto.latitude, proto.longitude, proto.altitude);
                            if (IsValidVector3d(pw))
                            {
                                newV.CoMD = pw;
                                newV.CoM = (Vector3)pw;
                                if (newV.vesselTransform != null) newV.vesselTransform.position = pw;
                            }
                        }

                        // Do NOT unpack/Load unconditionally here! Let InterpolateRemoteVessels Load at safe distance
                        // so a stale PRELAUNCH proto never spawns & explodes on top of the local player's LaunchPad vessel.

                        GameEvents.onVesselCreate.Fire(newV);
                        RefreshTrackingStationList(newV);
                    }
                    else
                    {
                        RefreshTrackingStationList();
                    }
                    OnProtoArrived?.Invoke(protoPkt.VesselId);
                    if (Time.unscaledTime > SuppressSpawnPopupsUntil)
                    {
                        ScreenMessages.PostScreenMessage(CoopL10n.Tr("MSG_VESSEL_APPEARED", protoPkt.VesselName), 4f, ScreenMessageStyle.UPPER_CENTER);
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"[KSPCoop] Error loading remote proto vessel: {ex.Message}");
            }
            finally
            {
                _applyingRemote = false;
            }
        }

        private static readonly FieldInfo _scaledTargetsField = typeof(KSP.UI.Screens.SpaceTracking).GetField(
            "scaledTargets",
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        private void RefreshTrackingStationList(Vessel newlyAdded = null)
        {
            if (HighLogic.LoadedScene != GameScenes.TRACKSTATION) return;
            var st = KSP.UI.Screens.SpaceTracking.Instance;
            if (st == null) return;
            try
            {
                // Ensure every vessel has a valid MapObject before SpaceTracking populates scaledTargets;
                // never call onVesselDestroyed on a live vessel because it destroys v.mapObject!
                if (FlightGlobals.Vessels != null)
                {
                    for (int i = 0; i < FlightGlobals.Vessels.Count; i++)
                    {
                        Vessel scanned = FlightGlobals.Vessels[i];
                        if (scanned == null) continue;
                        string scannedId = scanned.id.ToString();
                        bool allowDebrisMap = !IsRemoteOwned(scannedId) && !_remoteOwners.ContainsKey(scannedId);
                        EnsureOrbitRenderer(scanned, allowDebrisMap || IsSelectedDebris(scanned));
                    }
                }

                // Prune any null MapObject entries from scaledTargets so buildVesselsList rebinds valid MapObjects
                if (_scaledTargetsField != null && _scaledTargetsField.GetValue(st) is System.Collections.IDictionary dict)
                {
                    var staleKeys = new List<object>();
                    foreach (System.Collections.DictionaryEntry de in dict)
                    {
                        var vKey = de.Key as Vessel;
                        var mVal = de.Value as MapObject;
                        if (vKey == null || mVal == null || vKey.mapObject != mVal)
                        {
                            staleKeys.Add(de.Key);
                        }
                    }
                    for (int i = 0; i < staleKeys.Count; i++)
                    {
                        dict.Remove(staleKeys[i]);
                    }
                }

                BindingFlags bf = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
                MethodInfo buildMi = typeof(KSP.UI.Screens.SpaceTracking).GetMethod("buildVesselsList", bf);
                if (buildMi != null)
                {
                    // buildVesselsList internally clears UI, updates scaledTargets, and calls ConstructUIList once
                    buildMi.Invoke(st, null);
                }
            }
            catch { }
        }

        public void HandleRemoteVesselRemove(string vesselId, bool isDestroyed = false)
        {
            _applyingRemote = true;
            try
            {
                bool wasCoPilot = IsActingAsCoPilotOn(vesselId);
                ForgetLocalVessel(vesselId);
                if (wasCoPilot)
                {
                    _coPilotVesselId = string.Empty;
                }

                if (Guid.TryParse(vesselId, out Guid guid))
                {
                    Vessel v = FlightGlobals.Vessels != null ? FlightGlobals.Vessels.Find(x => x.id == guid) : null;
                    bool isActive = v != null && FlightGlobals.ActiveVessel == v;
                    if (v != null && !isActive)
                    {
                        // A remote remove is bookkeeping, not a local explosion. Calling
                        // Die() played explosion sounds next to the other player while
                        // nothing visible was destroyed.
                        try { if (v.loaded) v.Unload(); } catch { }
                        try { FlightGlobals.RemoveVessel(v); } catch { }
                        if (v.gameObject != null) UnityEngine.Object.Destroy(v.gameObject);
                    }

                    // An active vessel is never killed by a remote bookkeeping packet. That
                    // destroyed the ship under the second pilot and produced the "teleported
                    // to the ground and exploded after 3 s" report.
                    if (!isActive && HighLogic.CurrentGame?.flightState?.protoVessels != null)
                    {
                        HighLogic.CurrentGame.flightState.protoVessels.RemoveAll(p => p != null && p.vesselID == guid);
                    }
                }

                _interpCache.Remove(vesselId);
                _authorities.Remove(vesselId);
                _remoteLandedAt.Remove(vesselId);
                _remoteOwners.Remove(vesselId);
                _lastOrbitSync.Remove(vesselId);
                _lastSentSituation.Remove(vesselId);
                _lastAppliedEngineState.Remove(vesselId);
                _resourceRatioCache.Remove(vesselId);
                _lastProtoModifiedUtc.Remove(vesselId);
                _lastEmptyResourceCount.Remove(vesselId);
                _remoteCollisionPairs.Remove(vesselId);
                CoopDiagnostics.Info("VesselRemove", _net.LocalPlayerId, vesselId, $"Removed vessel (destroyed={isDestroyed})");
                RefreshTrackingStationList();

                if (wasCoPilot)
                {
                    OnCoPilotVesselLost?.Invoke(vesselId, isDestroyed);
                }
            }
            finally
            {
                _applyingRemote = false;
            }
        }

        public void HandleRemoteDockMerge(VesselDockMergePacket pkt)
        {
            if (pkt == null || string.IsNullOrEmpty(pkt.SurvivingVesselId) || string.IsNullOrEmpty(pkt.AbsorbedVesselId))
                return;
            if (HighLogic.LoadedScene != GameScenes.FLIGHT && HighLogic.LoadedScene != GameScenes.TRACKSTATION)
                return;

            _applyingRemote = true;
            _dockSuppressUntil = Time.unscaledTime + 3.0f;
            try
            {
                bool wasPilotingAbsorbed = FlightGlobals.ActiveVessel != null && FlightGlobals.ActiveVessel.id.ToString() == pkt.AbsorbedVesselId;
                bool wasCoPilotingAbsorbed = IsActingAsCoPilotOn(pkt.AbsorbedVesselId);

                // Remove absorbed craft cleanly if still present locally
                if (Guid.TryParse(pkt.AbsorbedVesselId, out Guid absGuid))
                {
                    Vessel absV = FlightGlobals.Vessels.Find(x => x.id == absGuid);
                    if (absV != null && !wasPilotingAbsorbed)
                    {
                        try { absV.Die(); } catch { }
                    }
                    if (HighLogic.CurrentGame?.flightState?.protoVessels != null)
                    {
                        HighLogic.CurrentGame.flightState.protoVessels.RemoveAll(p => p != null && p.vesselID == absGuid);
                    }
                }

                _interpCache.Remove(pkt.AbsorbedVesselId);
                _authorities.Remove(pkt.AbsorbedVesselId);
                _remoteLandedAt.Remove(pkt.AbsorbedVesselId);
                _remoteOwners.Remove(pkt.AbsorbedVesselId);

                // Apply updated merged ProtoVessel for surviving ship
                if (pkt.MergedProto != null)
                {
                    HandleRemoteProtoVessel(pkt.MergedProto);
                }

                if (wasPilotingAbsorbed || wasCoPilotingAbsorbed)
                {
                    if (Guid.TryParse(pkt.SurvivingVesselId, out Guid survGuid))
                    {
                        Vessel surv = FlightGlobals.Vessels.Find(x => x.id == survGuid);
                        if (surv != null)
                        {
                            try
                            {
                                if (!surv.loaded) surv.Load();
                                surv.GoOffRails();
                                FlightGlobals.ForceSetActiveVessel(surv);
                                FlightCamera.fetch?.SetTargetVessel(surv);
                            }
                            catch { }
                        }

                        if (!HasAuthority(pkt.SurvivingVesselId))
                        {
                            SetCoPilotTarget(pkt.SurvivingVesselId);
                            OnJoinedDockedVesselAsCoPilot?.Invoke(pkt.SurvivingVesselId);
                        }
                    }
                    ScreenMessages.PostScreenMessage(CoopL10n.Tr("MSG_DOCKING_COMPLETE"), 4f, ScreenMessageStyle.UPPER_CENTER);
                }

                RefreshTrackingStationList();
            }
            finally
            {
                _applyingRemote = false;
            }
        }

        public void SendVesselProto(Vessel v, bool force = false)
        {
            if ((!force && _applyingRemote) || _isSceneTransitioning || !_net.IsConnected || v == null) return;
            // CRITICAL FIX: NEVER broadcast vessels during VAB / SPH building or scene transitions!
            if (HighLogic.LoadedScene != GameScenes.FLIGHT) return;
            if (v.state == Vessel.State.DEAD) return;
            if (!IsSyncableVesselType(v.vesselType)) return;
            // Debris never leaves the client that created it unless it is a flying rocket
            // stage. Sending grounded debris caused the proto flood and phantom explosions.
            if (v.vesselType == VesselType.Debris && !IsFlyingDebris(v)) return;

            string vid = v.id.ToString();
            if (!force && IsActingAsCoPilotOn(vid)) return;

            // Vessel.Initialize fires onVesselCreate before the craft has a name/root part.
            // Sending that half-built proto produced "Input is null for field 'name'" and
            // empty-name ghost ProtoVessels with phantom map trajectories.
            if (string.IsNullOrEmpty(v.vesselName) || v.rootPart == null || v.parts == null || v.parts.Count == 0)
            {
                if (v.vesselType == VesselType.EVA || v.vesselType == VesselType.Debris)
                {
                    _forceProtoSyncVids.Add(vid);
                    _pendingProtoSendAt[vid] = Time.unscaledTime + 0.5f;
                }
                return;
            }

            // Hard per-vessel send limiter. OnVesselWasModified can fire many times per
            // physics frame for debris, and without this the two clients echo ProtoVessels
            // in a loop until KSP runs out of memory (the 32 GB leak in the field log).
            float nowSend = Time.unscaledTime;
            if (!force && _lastProtoSentAt.TryGetValue(vid, out float lastSend) && nowSend - lastSend < 0.5f)
            {
                if (!_pendingProtoSendAt.ContainsKey(vid))
                    _pendingProtoSendAt[vid] = nowSend + 0.5f;
                return;
            }
            _lastProtoSentAt[vid] = nowSend;

            VesselProtoPacket vp = BuildVesselProtoPacket(v);
            byte[] framed = PacketSerializer.SerializeVesselProto(vp);
            if (framed.Length > PacketSerializer.MaxPacketSize)
            {
                Debug.LogWarning($"[KSPCoop] Vessel '{v.vesselName}' proto size ({framed.Length} bytes) exceeds MaxPacketSize!");
                ScreenMessages.PostScreenMessage(CoopL10n.Tr("MSG_VESSEL_TOO_LARGE", v.vesselName, framed.Length / (1024 * 1024)), 5f, ScreenMessageStyle.UPPER_CENTER);
                return;
            }
            _net.Send(framed);
        }

        private static VesselProtoPacket BuildVesselProtoPacket(Vessel v)
        {
            var node = new ConfigNode("VESSEL");
            var proto = new ProtoVessel(v);
            proto.Save(node);

            return new VesselProtoPacket
            {
                VesselId = v.id.ToString(),
                VesselName = v.vesselName,
                VesselType = v.vesselType.ToString(),
                BodyName = v.mainBody != null ? v.mainBody.bodyName : string.Empty,
                ModifiedUtc = Planetarium.GetUniversalTime(),
                ProtoNodeText = node.ToString()
            };
        }

        public void RequestFreshProto(string vesselId)
        {
            if (!_net.IsConnected || string.IsNullOrEmpty(vesselId)) return;
            _net.Send(PacketSerializer.FramePacket(PacketType.VesselProtoRequest, bw =>
            {
                PacketSerializer.WriteString(bw, vesselId);
            }));
        }

        private static bool IsCrewOnAnotherVessel(string crewName, Guid excludeVesselId)
        {
            if (string.IsNullOrEmpty(crewName) || FlightGlobals.Vessels == null) return false;
            for (int i = 0; i < FlightGlobals.Vessels.Count; i++)
            {
                Vessel v = FlightGlobals.Vessels[i];
                if (v == null || v.id == excludeVesselId || v.state == Vessel.State.DEAD) continue;
                var crew = v.GetVesselCrew();
                if (crew != null)
                {
                    for (int c = 0; c < crew.Count; c++)
                    {
                        if (crew[c] != null && string.Equals(crew[c].name, crewName, StringComparison.Ordinal))
                            return true;
                    }
                }
            }
            return false;
        }

        private static void RemoveCrewFromOtherLoadedPods(string crewName, Guid excludeVesselId)
        {
            if (string.IsNullOrEmpty(crewName) || FlightGlobals.Vessels == null) return;
            for (int i = 0; i < FlightGlobals.Vessels.Count; i++)
            {
                Vessel v = FlightGlobals.Vessels[i];
                if (v == null || v.id == excludeVesselId || !v.loaded || v.parts == null) continue;
                bool removed = false;
                for (int pIdx = 0; pIdx < v.parts.Count; pIdx++)
                {
                    Part part = v.parts[pIdx];
                    if (part?.protoModuleCrew == null) continue;
                    for (int c = part.protoModuleCrew.Count - 1; c >= 0; c--)
                    {
                        if (part.protoModuleCrew[c] != null && string.Equals(part.protoModuleCrew[c].name, crewName, StringComparison.Ordinal))
                        {
                            part.RemoveCrewmember(part.protoModuleCrew[c]);
                            removed = true;
                        }
                    }
                }
                if (removed)
                {
                    try
                    {
                        v.RebuildCrewList();
                        GameEvents.onVesselWasModified.Fire(v);
                        GameEvents.onVesselCrewWasModified.Fire(v);
                    }
                    catch { }
                }
            }
        }

        private void OnVesselCreate(Vessel v)
        {
            if (HighLogic.LoadedScene != GameScenes.FLIGHT || v == null) return;
            if (!IsSyncableVesselType(v.vesselType)) return;
            TuneVesselRanges(v, v == FlightGlobals.ActiveVessel);
            // Never send prelaunch background / editor crafts (but always sync EVA Kerbals spawned on LaunchPad!)
            if (v != FlightGlobals.ActiveVessel && v.situation == Vessel.Situations.PRELAUNCH && v.vesselType != VesselType.EVA) return;
            if (v.vesselType == VesselType.EVA)
            {
                // Wait until FlightEVA finishes Vessel.Initialize (name, root part, crew).
                string evaVid = v.id.ToString();
                _forceProtoSyncVids.Add(evaVid);
                _pendingProtoSendAt[evaVid] = Time.unscaledTime + 0.5f;
                return;
            }
            SendVesselProto(v);
        }

        public static void TuneVesselRanges(Vessel v, bool allowBubbleLoad = false)
        {
            if (v == null || v.vesselRanges == null) return;
            try
            {
                if (allowBubbleLoad)
                {
                    // Load ships and engine plumes up to 50km (flying/orbital craft stay kinematic remotely so plumes render without PhysX Kraken)
                    v.vesselRanges.flying.load = 50000f;
                    v.vesselRanges.flying.unload = 52000f;
                    v.vesselRanges.flying.pack = 100000f;
                    v.vesselRanges.flying.unpack = 50000f;

                    v.vesselRanges.subOrbital.load = 50000f;
                    v.vesselRanges.subOrbital.unload = 52000f;
                    v.vesselRanges.subOrbital.pack = 100000f;
                    v.vesselRanges.subOrbital.unpack = 50000f;

                    v.vesselRanges.orbit.load = 50000f;
                    v.vesselRanges.orbit.unload = 52000f;
                    v.vesselRanges.orbit.pack = 100000f;
                    v.vesselRanges.orbit.unpack = 50000f;

                    v.vesselRanges.landed.load = 50000f;
                    v.vesselRanges.landed.unload = 52000f;
                    v.vesselRanges.landed.pack = 100000f;
                    v.vesselRanges.landed.unpack = 50000f;
                }
                else
                {
                    // Keep remote crafts from being auto-loaded by KSP's Vessel.Update while player is on LaunchPad / before coordinates snap!
                    v.vesselRanges.flying.load = 1f;
                    v.vesselRanges.flying.unload = 5f;
                    v.vesselRanges.flying.pack = 1f;
                    v.vesselRanges.flying.unpack = 0.5f;

                    v.vesselRanges.subOrbital.load = 1f;
                    v.vesselRanges.subOrbital.unload = 5f;
                    v.vesselRanges.subOrbital.pack = 1f;
                    v.vesselRanges.subOrbital.unpack = 0.5f;

                    v.vesselRanges.orbit.load = 1f;
                    v.vesselRanges.orbit.unload = 5f;
                    v.vesselRanges.orbit.pack = 1f;
                    v.vesselRanges.orbit.unpack = 0.5f;

                    v.vesselRanges.landed.load = 1f;
                    v.vesselRanges.landed.unload = 5f;
                    v.vesselRanges.landed.pack = 1f;
                    v.vesselRanges.landed.unpack = 0.5f;
                }
            }
            catch { }
        }

        private void OnNewVesselFromDecouple(Vessel origin, Vessel newVessel)
        {
            if (HighLogic.LoadedScene != GameScenes.FLIGHT || newVessel == null) return;
            if (origin != null && IsActingAsCoPilotOn(origin.id.ToString())) return;
            TuneVesselRanges(newVessel, true);
            string vid = newVessel.id.ToString();
            QuarantineVessel(vid);
            if (origin != null) QuarantineVessel(origin.id.ToString());
            RequestAuthority(vid, true);
            SendVesselProto(newVessel);
        }

        private void OnVesselPartCountChanged(Vessel v)
        {
            SchedulePartStateSync(v, 0.25f);
        }

        private void OnVesselWasModified(Vessel v)
        {
            // Covers decouplers, gear, solar panels, antennas, fairings, cargo and most
            // PartModule PAW actions. The remote side applies the changed module snapshots
            // in place (SyncPartModulesGeneric) without reloading the whole vessel.
            SchedulePartStateSync(v, 0.20f);
        }

        private void OnVesselCrewWasModified(Vessel v)
        {
            SchedulePartStateSync(v, 0.20f);
        }

        private void OnCrewTransferred(GameEvents.HostedFromToAction<ProtoCrewMember, Part> data)
        {
            // LMP sends the crew change for both vessels immediately. KSP does not always
            // fire onVesselCrewWasModified for the source vessel, so schedule both here.
            SchedulePartStateSync(data.from?.vessel, 0.10f);
            SchedulePartStateSync(data.to?.vessel, 0.10f);
        }

        private void SchedulePartStateSync(Vessel v, float delay)
        {
            if (_applyingRemote || _isSceneTransitioning || !_net.IsConnected) return;
            if (HighLogic.LoadedScene != GameScenes.FLIGHT || v == null) return;
            if (!IsSyncableVesselType(v.vesselType)) return;
            if (v.vesselType == VesselType.Debris
                || v.vesselType == VesselType.EVA
                || v.vesselType == VesselType.Flag || v.vesselType == VesselType.SpaceObject) return;
            string vid = v.id.ToString();
            if (!HasAuthority(vid) || IsActingAsCoPilotOn(vid)) return;
            _pendingProtoSendAt[vid] = Time.unscaledTime + delay;
        }

        private void OnPartRepaired(Part part)
        {
            SchedulePartStateSync(part?.vessel, 0.1f);
        }

        private void OnPartFailed(Part part)
        {
            SchedulePartStateSync(part?.vessel, 0.1f);
        }

        private void OnCrewOnEva(GameEvents.FromToAction<Part, Part> data)
        {
            if (HighLogic.LoadedScene != GameScenes.FLIGHT || !_net.IsConnected) return;
            Vessel parent = data.from?.vessel;
            if (parent != null)
            {
                string parentVid = parent.id.ToString();
                QuarantineVessel(parentVid);
                if (IsActingAsCoPilotOn(parentVid))
                {
                    OnCoPilotExitedOnEva?.Invoke(parentVid);
                }
                _forceProtoSyncVids.Add(parentVid);
                _pendingProtoSendAt[parentVid] = Time.unscaledTime + 0.05f;
            }
            Vessel evaV = data.to?.vessel;
            if (evaV != null)
            {
                TuneVesselRanges(evaV, true);
                string evaVid = evaV.id.ToString();
                QuarantineVessel(evaVid);
                _localEvaVids.Add(evaVid);
                RequestAuthority(evaVid, true);
                SendVesselProto(evaV, true);
                // Re-send after FlightEVA.SwitchToEVAVesselWhenReady finishes initializing EVA Lat/Lon/Alt/Situation.
                // One second also covers the case where the first proto arrived before the kerbal
                // existed on the remote client and was dropped.
                _forceProtoSyncVids.Add(evaVid);
                _pendingProtoSendAt[evaVid] = Time.unscaledTime + 1.0f;
            }
        }

        private void OnCrewBoardVessel(GameEvents.FromToAction<Part, Part> data)
        {
            if (HighLogic.LoadedScene != GameScenes.FLIGHT || !_net.IsConnected) return;
            Vessel evaV = data.from?.vessel;
            if (evaV != null && evaV.vesselType == VesselType.EVA)
            {
                string evaVid = evaV.id.ToString();
                QuarantineVessel(evaVid);
                if (_localEvaVids.Remove(evaVid) || HasAuthority(evaVid))
                {
                    _recentlyRemovedUntil[evaVid] = Time.unscaledTime + 6.0f;
                    SendRemoveById(evaVid, isDestroyed: false);
                }
            }
            Vessel target = data.to?.vessel;
            if (target != null)
            {
                string targetVid = target.id.ToString();
                QuarantineVessel(targetVid);
                _forceProtoSyncVids.Add(targetVid);
                _pendingProtoSendAt[targetVid] = Time.unscaledTime + 0.05f;
            }
        }

        private void OnFlightReady()
        {
            // onFlightReady fires before onLevelWasLoadedGUIReady; clear transition flag immediately
            // so Revert to Launch / new launch ALWAYS broadcasts the active vessel proto & pad occupancy!
            _isSceneTransitioning = false;
            DedupeVesselsByGuid();

            // Keep any remote vessels cleanly on rails, unloaded, and locked at load=1m BEFORE LaunchPad physics runs
            if (FlightGlobals.Vessels != null)
            {
                for (int i = 0; i < FlightGlobals.Vessels.Count; i++)
                {
                    Vessel rv = FlightGlobals.Vessels[i];
                    if (rv == null || rv == FlightGlobals.ActiveVessel) continue;
                    TuneVesselRanges(rv, false);
                    string rvid = rv.id.ToString();
                    SetRemotePrecalcEnabled(rv, false);
                    if (_interpCache.TryGetValue(rvid, out var rt) && rt.Body != null)
                    {
                        Vector3d rw = rt.GetWorldPos();
                        if (!rv.packed) try { rv.GoOnRails(); } catch { }
                        if (rv.loaded && rv.vesselType != VesselType.EVA) try { rv.Unload(); } catch { }
                        rv.CoMD = rw;
                        rv.CoM = (Vector3)rw;
                        if (rv.vesselTransform != null) rv.vesselTransform.position = rw;
                        if (rv.orbitDriver != null) rv.orbitDriver.pos = rw - rt.Body.position;
                    }
                    else if (rv.vesselType != VesselType.EVA)
                    {
                        if (!rv.packed) try { rv.GoOnRails(); } catch { }
                        if (rv.loaded) try { rv.Unload(); } catch { }
                    }
                }
            }

            if (FlightGlobals.ActiveVessel != null)
            {
                TuneVesselRanges(FlightGlobals.ActiveVessel, true);
                // The Tracking Station loop disables precalc on every vessel to stop CheckKill.
                // Re-enable it for the craft we are about to fly, otherwise GetWorldPos3D()
                // keeps returning stale CoMD and physics/altitude readouts misbehave.
                SetRemotePrecalcEnabled(FlightGlobals.ActiveVessel, true);
                try { FlightGlobals.ActiveVessel.mainBody?.pqsController?.SetTarget(FlightGlobals.ActiveVessel.vesselTransform); } catch { }
                // Safe launchpad spawn: DO NOT force GoOffRails on PRELAUNCH vessels unless Co-Pilot!
                // Let KSP's native 2-second physics hold settle the craft onto the pad to prevent explosions!
                string vid = FlightGlobals.ActiveVessel.id.ToString();
                if (FlightGlobals.ActiveVessel.situation != Vessel.Situations.PRELAUNCH || IsActingAsCoPilotOn(vid))
                {
                    // Never GoOffRails a just-loaded co-pilot ship before its first fresh
                    // telemetry packet: it can drop through the ground and explode.
                    if (!IsActingAsCoPilotOn(vid) || HasFreshInterpolationTarget(vid, 2.0f))
                        FlightGlobals.ActiveVessel.GoOffRails();
                }
                FlightGlobals.ActiveVessel.ResumeStaging();

                if (IsRemoteOwned(vid) && !IsActingAsCoPilotOn(vid))
                {
                    SetCoPilotTarget(vid);
                    RequestFreshProto(vid);
                    OnAutoJoinedRemoteVessel?.Invoke(vid);
                }
                else if (IsActingAsCoPilotOn(vid))
                {
                    _lastLocalReadyVid = string.Empty;
                    _lastScienceSig = null;
                    FlightGlobals.ActiveVessel.gravityMultiplier = 0.0;
                    InputLockManager.RemoveControlLock("KSPCoop_GUI_Lock");
                    if (FlightDriver.Pause)
                    {
                        try { FlightDriver.SetPause(false); } catch { }
                    }
                    if (Time.timeScale == 0f) Time.timeScale = 1f;
                    if (_interpCache.TryGetValue(vid, out var cpTarget) && cpTarget.Body != null)
                    {
                        try
                        {
                            Vector3d snapPos = cpTarget.GetWorldPos();
                            SetVesselWorldPose(FlightGlobals.ActiveVessel, snapPos, cpTarget.GetWorldRot());
                            FlightGlobals.ActiveVessel.SetWorldVelocity(cpTarget.GetWorldRbVel(snapPos));
                        }
                        catch { }
                    }
                    try
                    {
                        if (FlightCamera.fetch != null)
                        {
                            FlightCamera.fetch.SetTargetVessel(FlightGlobals.ActiveVessel);
                            FlightCamera.fetch.EnableCamera();
                        }
                    }
                    catch { }
                }
                else if (!IsActingAsCoPilotOn(vid))
                {
                    _coPilotVesselId = string.Empty;
                    _lastLocalReadyVid = vid;
                    _lastOwnedVesselId = vid;
                    _lastScienceSig = null;
                    FlightGlobals.ActiveVessel.gravityMultiplier = 1.0;
                    if (FlightGlobals.ActiveVessel.situation != Vessel.Situations.PRELAUNCH)
                    {
                        SetVesselPartsKinematic(FlightGlobals.ActiveVessel, false);
                    }
                    OnLocalPilotReady?.Invoke();
                    OnLocalFlightStarted?.Invoke();
                    InputLockManager.RemoveControlLock("KSPCoop_CoPilot_Lock");
                    InputLockManager.RemoveControlLock("KSPCoop_GUI_Lock");
                    if (FlightDriver.Pause)
                    {
                        try { FlightDriver.SetPause(false); } catch { }
                    }
                    if (Time.timeScale == 0f) Time.timeScale = 1f;
                    try
                    {
                        if (FlightCamera.fetch != null)
                        {
                            FlightCamera.fetch.SetTargetVessel(FlightGlobals.ActiveVessel);
                            FlightCamera.fetch.EnableCamera();
                        }
                    }
                    catch { }
                    SendVesselProto(FlightGlobals.ActiveVessel);
                    RequestAuthority(vid, true);
                }
            }

            if (FlightGlobals.Vessels != null)
            {
                for (int i = 0; i < FlightGlobals.Vessels.Count; i++)
                {
                    TuneVesselRanges(FlightGlobals.Vessels[i]);
                }
            }
        }

        private void OnPartCouple(GameEvents.FromToAction<Part, Part> data)
        {
            if (!_net.IsConnected || HighLogic.LoadedScene != GameScenes.FLIGHT) return;
            if (data.from?.vessel != null) _pendingDockVidA = data.from.vessel.id.ToString();
            if (data.to?.vessel != null) _pendingDockVidB = data.to.vessel.id.ToString();
            _dockSuppressUntil = Time.unscaledTime + 3.0f;
        }

        private void OnDockingComplete(GameEvents.FromToAction<Part, Part> data)
        {
            if (_applyingRemote || !_net.IsConnected || HighLogic.LoadedScene != GameScenes.FLIGHT) return;
            Vessel surviving = data.to?.vessel ?? data.from?.vessel;
            if (surviving == null) return;

            string survId = surviving.id.ToString();
            string absorbedId = (!string.IsNullOrEmpty(_pendingDockVidA) && _pendingDockVidA != survId)
                ? _pendingDockVidA
                : _pendingDockVidB;
            QuarantineVessel(survId, 1.0f);
            if (!string.IsNullOrEmpty(absorbedId)) QuarantineVessel(absorbedId, 1.0f);

            if (string.IsNullOrEmpty(absorbedId) || absorbedId == survId) return;
            _pendingDockVidA = string.Empty;
            _pendingDockVidB = string.Empty;

            if (HasAuthority(survId) || HasAuthority(absorbedId) || FlightGlobals.ActiveVessel == surviving)
            {
                TuneVesselRanges(surviving);
                var mergePkt = new VesselDockMergePacket
                {
                    SurvivingVesselId = survId,
                    AbsorbedVesselId = absorbedId,
                    InitiatorPlayerId = _net.LocalPlayerId,
                    MergedProto = BuildVesselProtoPacket(surviving)
                };
                _net.Send(PacketSerializer.SerializeVesselDockMerge(mergePkt));
                ScreenMessages.PostScreenMessage(CoopL10n.Tr("MSG_VESSELS_DOCKED", surviving.vesselName), 3.5f, ScreenMessageStyle.UPPER_CENTER);
            }
        }

        private void OnVesselsUndocking(Vessel oldV, Vessel newV)
        {
            if (HighLogic.LoadedScene != GameScenes.FLIGHT || !_net.IsConnected) return;
            if (oldV != null) QuarantineVessel(oldV.id.ToString(), 1.0f);
            if (newV != null) QuarantineVessel(newV.id.ToString(), 1.0f);

            string oldVid = oldV != null ? oldV.id.ToString() : string.Empty;
            string newVid = newV != null ? newV.id.ToString() : string.Empty;
            if (IsActingAsCoPilotOn(oldVid) || IsActingAsCoPilotOn(newVid))
            {
                SetCoPilotTarget(string.Empty);
                OnCoPilotVesselLost?.Invoke(!string.IsNullOrEmpty(oldVid) ? oldVid : newVid, false);
            }
            if (oldV != null && HasAuthority(oldV.id.ToString()))
            {
                SendVesselProto(oldV);
            }
            if (newV != null)
            {
                TuneVesselRanges(newV);
                if (!HasAuthority(newVid) || IsActingAsCoPilotOn(newVid))
                {
                    // Keep co-pilot status clear if separated
                }
                else
                {
                    RequestAuthority(newVid, true);
                    SendVesselProto(newV);
                }
            }
        }

        private void OnRevertFlightState(FlightState st)
        {
            if (!_net.IsConnected || _isSceneTransitioning) return;
            Vessel active = FlightGlobals.ActiveVessel;
            if (active != null)
            {
                string vid = active.id.ToString();
                _interpCache.Remove(vid);
                _lastSentSituation.Remove(vid);
                _lastOrbitSync.Remove(vid);
                if (IsActingAsCoPilotOn(vid))
                {
                    _coPilotVesselId = string.Empty;
                }
                else if (HasAuthority(vid))
                {
                    SendRemoveById(vid, isDestroyed: false);
                }
            }
        }

        private void OnVesselWillDestroy(Vessel v)
        {
            if (_applyingRemote || _isSceneTransitioning || !_net.IsConnected || v == null) return;
            if (HighLogic.LoadedScene != GameScenes.FLIGHT) return;
            if (Time.unscaledTime < _dockSuppressUntil) return;
            string vid = v.id.ToString();
            if (IsActingAsCoPilotOn(vid) || IsRecentlyRemoved(vid)) return;

            if (HasAuthority(vid) && IsSyncableVesselType(v.vesselType))
            {
                _localEvaVids.Remove(vid);
                ForgetLocalVessel(vid);
                SendRemoveById(vid, isDestroyed: v.vesselType != VesselType.EVA);
            }
        }

        private void OnVesselDestroyed(Vessel v)
        {
            try
            {
                if (_applyingRemote || _isSceneTransitioning || _net == null || !_net.IsConnected || v == null) return;
                if (HighLogic.LoadedScene != GameScenes.FLIGHT) return;
                if (Time.unscaledTime < _dockSuppressUntil) return;
                string vid = v.id.ToString();
                if (IsActingAsCoPilotOn(vid) || IsRecentlyRemoved(vid)) return;

                Vessel active = SafeActiveVessel();
                if ((v.state == Vessel.State.DEAD || (active != null && v == active)) && HasAuthority(vid) && IsSyncableVesselType(v.vesselType))
                {
                    _localEvaVids.Remove(vid);
                    ForgetLocalVessel(vid);
                    SendRemoveById(vid, isDestroyed: v.vesselType != VesselType.EVA);
                }
            }
            catch { }
        }

        private static void DedupeVesselsByGuid()
        {
            if (FlightGlobals.Vessels == null) return;
            var groups = new Dictionary<Guid, List<Vessel>>();
            for (int i = 0; i < FlightGlobals.Vessels.Count; i++)
            {
                Vessel v = FlightGlobals.Vessels[i];
                if (v == null) continue;
                if (!groups.TryGetValue(v.id, out var list))
                {
                    list = new List<Vessel>();
                    groups[v.id] = list;
                }
                list.Add(v);
            }

            foreach (var kv in groups)
            {
                if (kv.Value.Count <= 1) continue;
                Vessel keep = null;
                if (FlightGlobals.ActiveVessel != null && kv.Value.Contains(FlightGlobals.ActiveVessel))
                    keep = FlightGlobals.ActiveVessel;
                else
                    keep = kv.Value[0];

                for (int i = 0; i < kv.Value.Count; i++)
                {
                    Vessel dup = kv.Value[i];
                    if (dup == null || dup == keep) continue;
                    // Never destroy the vessel the player is currently flying.
                    if (dup == FlightGlobals.ActiveVessel) continue;
                    try
                    {
                        if (dup.loaded) dup.Unload();
                        FlightGlobals.RemoveVessel(dup);
                        if (dup.gameObject != null) UnityEngine.Object.Destroy(dup.gameObject);
                        CoopDiagnostics.Info("Dedupe", 0, kv.Key.ToString(), "Removed duplicate Vessel instance.");
                    }
                    catch { }
                }
            }
        }

        // Grounded debris must not draw a map trajectory or run physics, but it must NOT be
        // deleted: a rocket left without crew after EVA is Debris and used to disappear.
        private void PurgeRemoteDebrisTrajectories()
        {
            if (FlightGlobals.Vessels == null) return;
            for (int i = 0; i < FlightGlobals.Vessels.Count; i++)
            {
                Vessel dv = FlightGlobals.Vessels[i];
                if (dv == null || dv.vesselType != VesselType.Debris || dv == FlightGlobals.ActiveVessel) continue;
                if (IsFlyingDebris(dv)) continue;
                string dvid = dv.id.ToString();
                if (dvid == _selectedDebrisVid) continue;
                if (!IsRemoteOwned(dvid) && !_remoteOwners.ContainsKey(dvid)) continue;
                if (dv.orbitDriver?.Renderer != null)
                    dv.orbitDriver.Renderer.drawMode = OrbitRendererBase.DrawMode.OFF;
                if (dv.loaded)
                {
                    try { dv.Unload(); } catch { }
                }
            }
        }

        // Empty-name or duplicate ProtoVessels draw phantom map trajectories even when no
        // Vessel instance exists. Clean them up periodically, but never touch the active one.
        private static void DedupeProtoVessels()
        {
            var pList = HighLogic.CurrentGame?.flightState?.protoVessels;
            if (pList == null) return;
            Guid activeId = FlightGlobals.ActiveVessel != null ? FlightGlobals.ActiveVessel.id : Guid.Empty;
            var seen = new HashSet<Guid>();
            for (int i = pList.Count - 1; i >= 0; i--)
            {
                ProtoVessel pv = pList[i];
                if (pv == null)
                {
                    pList.RemoveAt(i);
                    continue;
                }
                if (pv.vesselID == activeId) continue;
                if (!seen.Add(pv.vesselID))
                {
                    pList.RemoveAt(i);
                    CoopDiagnostics.Info("ProtoDedupe", 0, pv.vesselID.ToString(), "Removed duplicate ProtoVessel.");
                    continue;
                }
                if (string.IsNullOrEmpty(pv.vesselName))
                {
                    bool hasVessel = FlightGlobals.Vessels != null
                        && FlightGlobals.Vessels.Exists(v => v != null && v.id == pv.vesselID);
                    if (!hasVessel)
                    {
                        pList.RemoveAt(i);
                        CoopDiagnostics.Info("ProtoDedupe", 0, pv.vesselID.ToString(), "Removed empty-name ProtoVessel.");
                    }
                }
            }
        }

        private void OnVesselRecovered(ProtoVessel pv, bool quick)
        {
            // onGameSceneLoadRequested sets _isSceneTransitioning BEFORE onVesselRecovered fires, so never guard on _isSceneTransitioning!
            if (_applyingRemote || !_net.IsConnected || pv == null) return;
            string vid = pv.vesselID.ToString();
            if (IsActingAsCoPilotOn(vid) || IsRemoteOwned(vid))
            {
                ScreenMessages.PostScreenMessage(CoopL10n.Tr("MSG_CANNOT_RECOVER_REMOTE"), 4f, ScreenMessageStyle.UPPER_CENTER);
                return;
            }
            ForgetLocalVessel(vid);
            if (!_recoveredVids.Add(vid))
            {
                ScreenMessages.PostScreenMessage(CoopL10n.Tr("MSG_ALREADY_RECOVERED"), 4f, ScreenMessageStyle.UPPER_CENTER);
                return;
            }

            // Free the seats and roster entries before removing the vessel. Otherwise the
            // crew UI keeps showing the recovered kerbals as still assigned.
            if (HighLogic.CurrentGame?.CrewRoster != null && pv.protoPartSnapshots != null)
            {
                for (int p = 0; p < pv.protoPartSnapshots.Count; p++)
                {
                    var names = pv.protoPartSnapshots[p]?.protoCrewNames;
                    if (names == null) continue;
                    for (int c = 0; c < names.Count; c++)
                    {
                        if (string.IsNullOrEmpty(names[c])) continue;
                        var pcm = HighLogic.CurrentGame.CrewRoster[names[c]];
                        if (pcm != null)
                            pcm.rosterStatus = ProtoCrewMember.RosterStatus.Available;
                    }
                }
            }

            DedupeVesselsByGuid();
            if (Guid.TryParse(vid, out Guid recGuid))
            {
                for (int i = FlightGlobals.Vessels.Count - 1; i >= 0; i--)
                {
                    Vessel rv = FlightGlobals.Vessels[i];
                    if (rv == null || rv.id != recGuid || rv == FlightGlobals.ActiveVessel) continue;
                    try
                    {
                        if (rv.loaded) rv.Unload();
                        FlightGlobals.RemoveVessel(rv);
                        if (rv.gameObject != null) UnityEngine.Object.Destroy(rv.gameObject);
                    }
                    catch { }
                }
            }
            _recentlyRemovedUntil[vid] = Time.unscaledTime + 6.0f;
            _authorities.Remove(vid);
            _interpCache.Remove(vid);
            SendRemoveById(vid, isDestroyed: false);
        }

        private void OnVesselTerminated(ProtoVessel pv)
        {
            if (_applyingRemote || !_net.IsConnected || pv == null) return;
            string vid = pv.vesselID.ToString();
            if (IsActingAsCoPilotOn(vid) || IsRemoteOwned(vid)) return;
            _recentlyRemovedUntil[vid] = Time.unscaledTime + 6.0f;
            _authorities.Remove(vid);
            _interpCache.Remove(vid);
            ForgetLocalVessel(vid);
            SendRemoveById(vid, isDestroyed: false);
        }

        private bool IsRecentlyRemoved(string vid)
        {
            return !string.IsNullOrEmpty(vid)
                && _recentlyRemovedUntil.TryGetValue(vid, out float until)
                && Time.unscaledTime < until;
        }

        private void SendRemoveById(string vid, bool isDestroyed)
        {
            ForgetLocalVessel(vid);
            _recentlyRemovedUntil[vid] = Time.unscaledTime + 8.0f;
            _net.Send(PacketSerializer.FramePacket(PacketType.VesselRemove, bw =>
            {
                PacketSerializer.WriteString(bw, vid);
                bw.Write(isDestroyed);
            }));
            _interpCache.Remove(vid);
            _authorities.Remove(vid);
            _remoteLandedAt.Remove(vid);
            _remoteOwners.Remove(vid);
        }
    }
}
