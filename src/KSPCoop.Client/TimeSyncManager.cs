using System;
using System.Reflection;
using UnityEngine;
using KSPCoop.Shared;

namespace KSPCoop.Client
{
    /// <summary>
    /// Synchronizes global UTC time and coordinates consensus-based TimeWarp.
    /// Prevents time dilation desyncs across clients and allows safe physical and on-rails warp.
    /// </summary>
    public class TimeSyncManager
    {
        private readonly CoopNetworkClient _net;
        private double _serverUtc = 100.0;
        private float _serverWarpRate = 1.0f;
        private WarpStatePacket _latestWarpState = new WarpStatePacket();
        private bool _applyingWarpFromNetwork = false;
        private float _ignoreWarpChangesUntil = 0f;
        private float _warpProposalCooldownUntil = 0f;
        private float _lastUtCorrectionTime = -10f;
        private int _lastObservedWarpIndex = 0;
        private bool _votedInCurrentPoll = false;
        private int _lastProposedIndexSent = -1;
        private double _warpToPointTargetUt = -1.0;
        private int _warpToPointIndex = 0;

        private static readonly FieldInfo _autoWarpEngagedField = typeof(TimeWarp).GetField(
            "autoWarpEngaged", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        private static bool IsAutoWarpEngaged()
        {
            if (TimeWarp.fetch == null || _autoWarpEngagedField == null) return false;
            try { return (bool)_autoWarpEngagedField.GetValue(TimeWarp.fetch); }
            catch { return false; }
        }
        private float _lastEmergencyDropUnscaledTime = -10f;
        private float _lastFlightDriftWarnUnscaledTime = -30f;
        private bool _wasActivePacked = true;

        public Func<double, bool> IsAnyRemoteVesselWithin { get; set; }
        public Func<bool> IsHostFunc { get; set; }
        public bool AutoAcceptWarp { get; set; }

        public double EstimatedServerUtc => _serverUtc;
        public WarpStatePacket CurrentWarpState => _latestWarpState;
        public bool IsVotingActive =>
            _latestWarpState != null
            && _latestWarpState.VoteStatus == WarpVoteStatus.Voting
            && _latestWarpState.VotesRequired > 1;

        public TimeSyncManager(CoopNetworkClient net)
        {
            _net = net;
        }

        public void ResetSceneState()
        {
            _lastObservedWarpIndex = 0;
            _lastProposedIndexSent = -1;
            _warpToPointTargetUt = -1.0;
            _ignoreWarpChangesUntil = Time.unscaledTime + 1.5f;
            _warpProposalCooldownUntil = Time.unscaledTime + 1.5f;
            _votedInCurrentPoll = false;
        }

        public void Update()
        {
            if (!_net.IsConnected) return;

            // Advance local estimate of server UTC using simulation deltaTime in Flight (avoid false drift during yellow-clock FPS lag)
            float dtAdvance = (HighLogic.LoadedScene == GameScenes.FLIGHT && TimeWarp.CurrentRateIndex == 0 && !FlightDriver.Pause)
                ? Time.deltaTime
                : Time.unscaledDeltaTime;
            _serverUtc += dtAdvance * _serverWarpRate;

            // Never manipulate TimeWarp or UT in MainMenu or VAB/SPH editors
            if (HighLogic.LoadedScene == GameScenes.MAINMENU || HighLogic.LoadedSceneIsEditor || HighLogic.CurrentGame == null)
                return;

            // NEVER jump UT with Planetarium.SetUniversalTime while in Flight scene!
            // In Flight, jumping UT breaks physics integration, joint solvers, and terrain colliders (rocket freezes).
            // Only hard-set UT when in SpaceCenter or TrackingStation, and only on substantial drift (> 1.0s).
            if (HighLogic.LoadedScene != GameScenes.FLIGHT)
            {
                if (TimeWarp.fetch != null && TimeWarp.CurrentRateIndex == 0 && Time.unscaledTime - _lastUtCorrectionTime > 2.0f)
                {
                    double localUt = Planetarium.GetUniversalTime();
                    double drift = _serverUtc - localUt;
                    if (Math.Abs(drift) > 1.0)
                    {
                        _lastUtCorrectionTime = Time.unscaledTime;
                        Planetarium.SetUniversalTime(_serverUtc);
                    }
                }
            }
            else if ((IsHostFunc == null || !IsHostFunc())
                && TimeWarp.fetch != null
                && TimeWarp.CurrentRateIndex == 0)
            {
                double flightDrift = Math.Abs(_serverUtc - Planetarium.GetUniversalTime());
                if (!FlightDriver.Pause && flightDrift > 15.0
                    && Time.unscaledTime - _lastUtCorrectionTime > 15.0f)
                {
                    // Correct only large drift. A 5 second threshold kept triggering
                    // corrections and showed the sync warning all the time.
                    _lastUtCorrectionTime = Time.unscaledTime;
                    Planetarium.SetUniversalTime(_serverUtc);
                    if (Time.unscaledTime - _lastFlightDriftWarnUnscaledTime > 60f)
                    {
                        _lastFlightDriftWarnUnscaledTime = Time.unscaledTime;
                        ScreenMessages.PostScreenMessage(CoopL10n.Tr("MSG_TIME_DRIFT", flightDrift), 4f, ScreenMessageStyle.UPPER_CENTER);
                    }
                }
                else if (FlightDriver.Pause && flightDrift > 15.0
                    && Time.unscaledTime - _lastFlightDriftWarnUnscaledTime > 30f)
                {
                    _lastFlightDriftWarnUnscaledTime = Time.unscaledTime;
                    ScreenMessages.PostScreenMessage(CoopL10n.Tr("MSG_TIME_DRIFT", flightDrift), 4f, ScreenMessageStyle.UPPER_CENTER);
                }
            }

            // Emergency drop to 1x if local vessel enters atmosphere, physics proximity (<2.5km), unpacks, or nears SOI transition
            Vessel active = FlightGlobals.ActiveVessel;
            if (active != null && Time.unscaledTime - _lastEmergencyDropUnscaledTime > 0.5f)
            {
                bool justUnpacked = _wasActivePacked && !active.packed;
                _wasActivePacked = active.packed;

                if (_serverWarpRate > 1f && _latestWarpState != null && !_latestWarpState.IsPhysicsWarp)
                {
                    bool inAtmo = IsInAtmosphere(active);
                    bool nearRemote = IsAnyRemoteVesselWithin != null && IsAnyRemoteVesselWithin(2500.0);
                    double timeToSoi = active.orbit != null ? (active.orbit.EndUT - Planetarium.GetUniversalTime()) : double.MaxValue;
                    bool nearSoi = active.orbit != null
                        && active.orbit.patchEndTransition != Orbit.PatchTransitionType.FINAL
                        && timeToSoi > 0
                        && timeToSoi < 30.0
                        && _serverWarpRate > 5f;

                    if (inAtmo || nearRemote || nearSoi || (justUnpacked && nearRemote))
                    {
                        _lastEmergencyDropUnscaledTime = Time.unscaledTime;
                        ProposeWarp(0, false);
                    }
                }
            }

            // Stop the coop warp once the captured "warp to here" target UT is reached.
            if (_warpToPointTargetUt > 0.0 && Planetarium.GetUniversalTime() >= _warpToPointTargetUt - 0.5)
            {
                _warpToPointTargetUt = -1.0;
                if (TimeWarp.CurrentRateIndex > 0)
                    ProposeWarp(0, false);
            }

            // Keyboard shortcuts for quick warp voting (only when not typing into GUI fields and not already voted)
            if (IsVotingActive && GUIUtility.keyboardControl == 0 && !_votedInCurrentPoll && _latestWarpState.ProposerPlayerId != _net.LocalPlayerId)
            {
                if (Input.GetKeyDown(KeyCode.Y))
                {
                    CastVote(true);
                }
                else if (Input.GetKeyDown(KeyCode.N))
                {
                    CastVote(false);
                }
            }

            // Check if local player initiated manual TimeWarp change in KSP UI
            CheckLocalTimeWarpInput();
        }

        private void CheckLocalTimeWarpInput()
        {
            if (_applyingWarpFromNetwork || TimeWarp.fetch == null) return;
            if (Time.unscaledTime < _ignoreWarpChangesUntil) return;

            int currentLocalIndex = TimeWarp.CurrentRateIndex;

            // Stock "warp to here" on the trajectory engages KSP auto-warp. Reverting the
            // index here used to cancel it instantly. Capture the target UT instead, cancel
            // KSP's own coroutine and drive the warp through the coop consensus, then stop
            // at the target UT.
            if (IsAutoWarpEngaged() && _warpToPointTargetUt <= 0.0)
            {
                double targetUt = TimeWarp.fetch.warpToUT;
                if (targetUt > Planetarium.GetUniversalTime() + 1.0)
                {
                    _warpToPointTargetUt = targetUt;
                    Vessel av = FlightGlobals.ActiveVessel;
                    int maxIdx = 1;
                    if (av != null && av.mainBody != null && TimeWarp.fetch.warpRates != null)
                    {
                        try { maxIdx = TimeWarp.fetch.GetMaxRateForAltitude(av.altitude, av.mainBody); }
                        catch { maxIdx = 1; }
                    }
                    _warpToPointIndex = Math.Max(1, Math.Min(maxIdx, TimeWarp.fetch.warpRates.Length - 1));
                    try { TimeWarp.fetch.CancelAutoWarp(TimeWarp.CurrentRateIndex, true); } catch { }
                    _lastObservedWarpIndex = TimeWarp.CurrentRateIndex;
                    _ignoreWarpChangesUntil = Time.unscaledTime + 0.5f;
                    if (!IsVotingActive && _lastProposedIndexSent != _warpToPointIndex)
                    {
                        _lastProposedIndexSent = _warpToPointIndex;
                        ProposeWarp(_warpToPointIndex, false);
                    }
                    return;
                }
            }

            if (currentLocalIndex != _lastObservedWarpIndex)
            {
                // In KSP: TimeWarp.Modes.LOW is physics warp (1x-4x in atmosphere), Modes.HIGH is on-rails warp
                bool isPhys = TimeWarp.WarpMode == TimeWarp.Modes.LOW;
                if (currentLocalIndex == 0 || currentLocalIndex < _lastObservedWarpIndex)
                {
                    // Instant warp down: permitted immediately without a vote
                    _lastObservedWarpIndex = currentLocalIndex;
                    _lastProposedIndexSent = -1;
                    if (currentLocalIndex == 0) _warpToPointTargetUt = -1.0;
                    ProposeWarp(currentLocalIndex, isPhys);
                }
                else
                {
                    // If warp proposal is on cooldown (e.g. after rejection), instantly revert warp and don't propose
                    if (Time.unscaledTime < _warpProposalCooldownUntil)
                    {
                        _applyingWarpFromNetwork = true;
                        try { TimeWarp.SetRate(_lastObservedWarpIndex, true); }
                        finally { _applyingWarpFromNetwork = false; }
                        _ignoreWarpChangesUntil = Time.unscaledTime + 0.5f;
                        return;
                    }

                    // Warp up: revert local index immediately back to _lastObservedWarpIndex pending vote
                    _applyingWarpFromNetwork = true;
                    try
                    {
                        TimeWarp.SetRate(_lastObservedWarpIndex, true);
                    }
                    finally
                    {
                        _applyingWarpFromNetwork = false;
                    }
                    _ignoreWarpChangesUntil = Time.unscaledTime + 0.5f;

                    // Avoid spamming duplicate proposals if a vote for this target is already active or just proposed
                    if (!IsVotingActive && _lastProposedIndexSent != currentLocalIndex)
                    {
                        _lastProposedIndexSent = currentLocalIndex;
                        ProposeWarp(currentLocalIndex, isPhys);
                    }
                }
            }
        }

        private static bool IsInAtmosphere(Vessel vessel)
        {
            if (vessel == null || vessel.mainBody == null || !vessel.mainBody.atmosphere) return false;
            if (double.IsNaN(vessel.altitude)) return false;
            return vessel.altitude < vessel.mainBody.atmosphereDepth;
        }

        public void ProposeWarp(int targetIndex, bool isPhysics)
        {
            if (!_net.IsConnected) return;

            // Block proposing standard on-rails warp if local vessel is in atmosphere
            if (!isPhysics && targetIndex > 0)
            {
                if (IsInAtmosphere(FlightGlobals.ActiveVessel))
                {
                    ScreenMessages.PostScreenMessage(CoopL10n.Tr("MSG_ATMO_WARP_BLOCKED"), 4f, ScreenMessageStyle.UPPER_CENTER);
                    return;
                }
            }

            _net.Send(PacketSerializer.FramePacket(PacketType.WarpVotePropose, bw =>
            {
                bw.Write(targetIndex);
                bw.Write(isPhysics);
            }));
        }

        public void CastVote(bool approve)
        {
            if (!_net.IsConnected || !IsVotingActive) return;

            _votedInCurrentPoll = true;
            _net.Send(PacketSerializer.FramePacket(PacketType.WarpVoteCast, bw =>
            {
                bw.Write(approve);
            }));

            ScreenMessages.PostScreenMessage(
                approve ? CoopL10n.Tr("MSG_VOTED_YES") : CoopL10n.Tr("MSG_VOTED_NO"),
                2.5f, ScreenMessageStyle.UPPER_CENTER);
        }

        public void HandleTimeSync(double serverUtc, float warpRate)
        {
            _serverUtc = serverUtc;
            _serverWarpRate = warpRate;
        }

        public void HandleWarpStateUpdate(WarpStatePacket state)
        {
            _latestWarpState = state;
            _serverUtc = state.ServerUtc;
            _serverWarpRate = state.CurrentWarpRate;

            switch (state.VoteStatus)
            {
                case WarpVoteStatus.Voting:
                    _votedInCurrentPoll = (state.ProposerPlayerId == _net.LocalPlayerId);
                    if (state.VotesRequired > 1)
                    {
                        // Auto-reject if proposing standard warp while local vessel is in atmosphere, docking (<200m), or near SOI transition!
                        bool inAtmo = IsInAtmosphere(FlightGlobals.ActiveVessel);
                        bool nearDock = IsAnyRemoteVesselWithin != null && IsAnyRemoteVesselWithin(200.0);
                        double voteTimeToSoi = FlightGlobals.ActiveVessel?.orbit != null ? (FlightGlobals.ActiveVessel.orbit.EndUT - Planetarium.GetUniversalTime()) : double.MaxValue;
                        bool nearSoi = FlightGlobals.ActiveVessel?.orbit != null
                            && FlightGlobals.ActiveVessel.orbit.patchEndTransition != Orbit.PatchTransitionType.FINAL
                            && voteTimeToSoi > 0
                            && voteTimeToSoi < 30.0;

                        if (!state.ProposedIsPhysicsWarp && (inAtmo || nearDock || nearSoi))
                        {
                            string why = inAtmo ? "atmosphere" : nearDock ? "rendezvous / docking" : "SOI transition";
                            ScreenMessages.PostScreenMessage(CoopL10n.Tr("MSG_WARP_REJECTED", why), 4f, ScreenMessageStyle.UPPER_CENTER);
                            CastVote(false);
                            break;
                        }

                        float proposedRate = WarpConsensusManager.GetRate(state.ProposedWarpIndex, state.ProposedIsPhysicsWarp);
                        ScreenMessages.PostScreenMessage(
                            CoopL10n.Tr("MSG_WARP_PROPOSAL", state.ProposerPlayerId, proposedRate),
                            5f, ScreenMessageStyle.UPPER_CENTER);

                        if (AutoAcceptWarp && !_votedInCurrentPoll)
                        {
                            CastVote(true);
                        }
                    }
                    break;

                case WarpVoteStatus.Approved:
                    _votedInCurrentPoll = false;
                    _lastProposedIndexSent = -1;
                    ApplyWarpRate(state.CurrentWarpIndex, state.IsPhysicsWarp);
                    if (state.CurrentWarpIndex > 0)
                    {
                        ScreenMessages.PostScreenMessage(
                            CoopL10n.Tr("MSG_WARP_STARTED", state.CurrentWarpRate),
                            3f, ScreenMessageStyle.UPPER_CENTER);
                    }
                    break;

                case WarpVoteStatus.Rejected:
                    _votedInCurrentPoll = false;
                    _lastProposedIndexSent = -1;
                    _warpToPointTargetUt = -1.0;
                    _warpProposalCooldownUntil = Time.unscaledTime + 5.0f;
                    ApplyWarpRate(0, false);
                    ScreenMessages.PostScreenMessage(
                        CoopL10n.Tr("MSG_WARP_DECLINED_ALL"),
                        3f, ScreenMessageStyle.UPPER_CENTER);
                    break;
            }
        }

        public void ApplyInitialServerWarp(int warpIndex, bool isPhysics)
        {
            if (warpIndex > 0)
            {
                ApplyWarpRate(warpIndex, isPhysics);
            }
        }

        private void ApplyWarpRate(int warpIndex, bool isPhysics)
        {
            if (TimeWarp.fetch == null || HighLogic.LoadedScene == GameScenes.MAINMENU || HighLogic.LoadedSceneIsEditor)
                return;

            _applyingWarpFromNetwork = true;
            _ignoreWarpChangesUntil = Time.unscaledTime + 0.5f;
            try
            {
                _lastObservedWarpIndex = warpIndex;
                TimeWarp.SetRate(warpIndex, true);
                if (TimeWarp.CurrentRateIndex != warpIndex)
                {
                    // The request was rejected (for example normal warp in atmosphere).
                    // Keep the last applied index so the next key press is not swallowed.
                    _lastObservedWarpIndex = TimeWarp.CurrentRateIndex;
                }
            }
            finally
            {
                _applyingWarpFromNetwork = false;
            }
        }
    }
}
