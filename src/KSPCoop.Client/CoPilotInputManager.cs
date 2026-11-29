using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using KSPCoop.Shared;

namespace KSPCoop.Client
{
    /// <summary>
    /// Handles simultaneous co-piloting of a single vessel by multiple players.
    /// Intercepts FlightCtrlState in Unity's OnFlyByWire callback and mixes analog and discrete commands.
    /// </summary>
    public class CoPilotInputManager
    {
        private readonly CoopNetworkClient _net;
        private string _activeVesselId = string.Empty;
        private CoPilotRole _localRole = CoPilotRole.Pilot;
        private long _inputSequence = 0;
        private float _lastInputSentUnscaledTime = 0f;
        private float _lastLocalThrottleAdjustUnscaledTime = -10f;
        private bool _wasThrottlePressed = false;
        private bool _coPilotLocksApplied = false;
        private const string CoPilotLockId = "KSPCoop_CoPilot_Lock";

        private static readonly FieldInfo _fihThrottleField = typeof(FlightInputHandler).GetField(
            "throttle",
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        private struct RemoteInputEntry
        {
            public CoPilotRole Role;
            public VesselControlInput Input;
            public float ReceivedUnscaledTime;
        }

        // Remote inputs received from co-pilots: PlayerId -> Entry
        private readonly Dictionary<int, RemoteInputEntry> _remoteInputs =
            new Dictionary<int, RemoteInputEntry>();
        private readonly Dictionary<int, CoPilotRole> _playerRoles =
            new Dictionary<int, CoPilotRole>();

        private readonly List<int> _staleKeys = new List<int>();
        private bool _flyByWireRanThisFrame = false;
        private readonly FlightCtrlState _fallbackCtrlState = new FlightCtrlState();
        public Func<string, bool> IsVesselAuthority { get; set; }
        private readonly Dictionary<KSPActionGroup, float> _groupOverrideUntil =
            new Dictionary<KSPActionGroup, float>();
        private string _obsVesselId = string.Empty;
        private bool _obsSas, _obsRcs, _obsGear, _obsLight, _obsBrakes;

        public bool ShouldSuppressRemoteGroup(KSPActionGroup grp)
        {
            return _groupOverrideUntil.TryGetValue(grp, out float until) && Time.unscaledTime < until;
        }

        public void SyncObservedActionGroups(Vessel v)
        {
            if (v == null) return;
            _obsVesselId = v.id.ToString();
            if (!ShouldSuppressRemoteGroup(KSPActionGroup.SAS)) _obsSas = v.ActionGroups[KSPActionGroup.SAS];
            if (!ShouldSuppressRemoteGroup(KSPActionGroup.RCS)) _obsRcs = v.ActionGroups[KSPActionGroup.RCS];
            if (!ShouldSuppressRemoteGroup(KSPActionGroup.Gear)) _obsGear = v.ActionGroups[KSPActionGroup.Gear];
            if (!ShouldSuppressRemoteGroup(KSPActionGroup.Light)) _obsLight = v.ActionGroups[KSPActionGroup.Light];
            if (!ShouldSuppressRemoteGroup(KSPActionGroup.Brakes)) _obsBrakes = v.ActionGroups[KSPActionGroup.Brakes];
        }
        private readonly List<KeyValuePair<CoPilotRole, VesselControlInput>> _blendBuffer =
            new List<KeyValuePair<CoPilotRole, VesselControlInput>>();

        public CoPilotRole LocalRole => _localRole;
        public string ActiveVesselId => _activeVesselId;

        public bool IsAdjustingThrottle()
        {
            return (Time.unscaledTime - _lastLocalThrottleAdjustUnscaledTime) < 0.30f;
        }

        public void ApplyThrottleToFlightInput(float throttle)
        {
            throttle = Mathf.Clamp01(throttle);
            if (FlightInputHandler.state != null)
            {
                FlightInputHandler.state.mainThrottle = throttle;
            }
            if (FlightInputHandler.fetch != null && _fihThrottleField != null)
            {
                try { _fihThrottleField.SetValue(FlightInputHandler.fetch, throttle); } catch { }
            }
        }

        public void UpdateCoPilotHotkeys(bool isCoPilotActive)
        {
            if (!_net.IsConnected || HighLogic.LoadedScene != GameScenes.FLIGHT || FlightGlobals.ActiveVessel == null || !isCoPilotActive)
            {
                RemoveCoPilotLocks();
                return;
            }

            // Never lock SAS/RCS/Gear/Lights/Brakes on the HUD so crew can click them directly in KSP UI!
            // Only lock STAGING for roles not permitted to stage (Engineer / Observer).
            bool needStageLock = _localRole == CoPilotRole.Engineer || _localRole == CoPilotRole.Observer;
            if (needStageLock && !_coPilotLocksApplied)
            {
                InputLockManager.SetControlLock(ControlTypes.STAGING, CoPilotLockId);
                _coPilotLocksApplied = true;
            }
            else if (!needStageLock && _coPilotLocksApplied)
            {
                RemoveCoPilotLocks();
            }

            Vessel v = FlightGlobals.ActiveVessel;
            string curVid = v.id.ToString();
            if (_obsVesselId != curVid)
            {
                _obsVesselId = curVid;
                _obsSas = v.ActionGroups[KSPActionGroup.SAS];
                _obsRcs = v.ActionGroups[KSPActionGroup.RCS];
                _obsGear = v.ActionGroups[KSPActionGroup.Gear];
                _obsLight = v.ActionGroups[KSPActionGroup.Light];
                _obsBrakes = v.ActionGroups[KSPActionGroup.Brakes];
            }

            // Detect direct HUD button clicks or keybind toggles on SAS / RCS / Gear / Lights / Brakes
            HandleHudGroupDelta(v, KSPActionGroup.SAS, DiscreteVesselAction.ToggleSAS, ref _obsSas);
            HandleHudGroupDelta(v, KSPActionGroup.RCS, DiscreteVesselAction.ToggleRCS, ref _obsRcs);
            HandleHudGroupDelta(v, KSPActionGroup.Gear, DiscreteVesselAction.ToggleGear, ref _obsGear);
            HandleHudGroupDelta(v, KSPActionGroup.Light, DiscreteVesselAction.ToggleLights, ref _obsLight);
            HandleHudGroupDelta(v, KSPActionGroup.Brakes, DiscreteVesselAction.ToggleBrakes, ref _obsBrakes);
        }

        private void HandleHudGroupDelta(Vessel v, KSPActionGroup grp, DiscreteVesselAction action, ref bool observedState)
        {
            bool cur = v.ActionGroups[grp];
            if (cur == observedState) return;

            if (CoPilotInputMixer.CanPerformAction(_localRole, action))
            {
                observedState = cur;
                _groupOverrideUntil[grp] = Time.unscaledTime + 0.45f;
                SendDiscreteAction(action, 0, cur, false);
                if (grp == KSPActionGroup.SAS && v.Autopilot != null)
                {
                    if (cur && !v.Autopilot.Enabled) try { v.Autopilot.Enable(); } catch { }
                    else if (!cur && v.Autopilot.Enabled) try { v.Autopilot.Disable(); } catch { }
                }
            }
            else
            {
                v.ActionGroups.SetGroup(grp, observedState);
                ScreenMessages.PostScreenMessage(CoopL10n.Tr("MSG_ACTION_BLOCKED", CoopL10n.ActionName(action), CoopL10n.RoleName(_localRole)), 2.5f, ScreenMessageStyle.UPPER_CENTER);
            }
        }

        public void PollFallbackInputs(bool isCoPilotActive)
        {
            bool ranFbw = _flyByWireRanThisFrame;
            _flyByWireRanThisFrame = false;
            if (!isCoPilotActive || ranFbw || !_net.IsConnected || HighLogic.LoadedScene != GameScenes.FLIGHT || FlightGlobals.ActiveVessel == null)
                return;
            // Fallback in case KSP skipped OnFlyByWire while Vessel.IsControllable was false (e.g. PRELAUNCH or Observer -> CoPilot)
            if (FlightInputHandler.state != null)
            {
                _fallbackCtrlState.CopyFrom(FlightInputHandler.state);
                if (Mathf.Approximately(_fallbackCtrlState.pitch, 0f))
                {
                    if (GameSettings.PITCH_UP.GetKey(true)) _fallbackCtrlState.pitch = 1f;
                    else if (GameSettings.PITCH_DOWN.GetKey(true)) _fallbackCtrlState.pitch = -1f;
                }
                if (Mathf.Approximately(_fallbackCtrlState.yaw, 0f))
                {
                    if (GameSettings.YAW_RIGHT.GetKey(true)) _fallbackCtrlState.yaw = 1f;
                    else if (GameSettings.YAW_LEFT.GetKey(true)) _fallbackCtrlState.yaw = -1f;
                }
                if (Mathf.Approximately(_fallbackCtrlState.roll, 0f))
                {
                    if (GameSettings.ROLL_RIGHT.GetKey(true)) _fallbackCtrlState.roll = 1f;
                    else if (GameSettings.ROLL_LEFT.GetKey(true)) _fallbackCtrlState.roll = -1f;
                }
                OnFlyByWire(_fallbackCtrlState);
            }
        }

        public void RemoveCoPilotLocks()
        {
            if (_coPilotLocksApplied)
            {
                InputLockManager.RemoveControlLock(CoPilotLockId);
                _coPilotLocksApplied = false;
            }
        }

        public CoPilotInputManager(CoopNetworkClient net)
        {
            _net = net;
        }

        public void SetLocalRole(CoPilotRole role)
        {
            _localRole = role;
            if (role == CoPilotRole.Pilot || role == CoPilotRole.CoPilot)
                RemoveCoPilotLocks();
            if (_net.IsConnected && !string.IsNullOrEmpty(_activeVesselId))
            {
                _net.Send(PacketSerializer.FramePacket(PacketType.CoPilotRoleAssign, bw =>
                {
                    PacketSerializer.WriteString(bw, _activeVesselId);
                    bw.Write(_net.LocalPlayerId);
                    bw.Write((byte)_localRole);
                }));
            }
        }

        public void JoinVesselAsCoPilot(string vesselId, CoPilotRole preferredRole)
        {
            _activeVesselId = vesselId;
            _localRole = preferredRole;
            _remoteInputs.Clear();

            if (_net.IsConnected && !string.IsNullOrEmpty(vesselId))
            {
                _net.Send(PacketSerializer.FramePacket(PacketType.CoPilotJoinVessel, bw =>
                {
                    PacketSerializer.WriteString(bw, vesselId);
                }));
                _net.Send(PacketSerializer.FramePacket(PacketType.CoPilotRoleAssign, bw =>
                {
                    PacketSerializer.WriteString(bw, vesselId);
                    bw.Write(_net.LocalPlayerId);
                    bw.Write((byte)preferredRole);
                }));
            }
        }

        public void LeaveCurrentVessel()
        {
            _activeVesselId = string.Empty;
            _remoteInputs.Clear();
            _playerRoles.Clear();
            _groupOverrideUntil.Clear();
            RemoveCoPilotLocks();
        }

        /// <summary>
        /// Hooked to FlightGlobals.ActiveVessel.OnFlyByWire in the Flight scene.
        /// </summary>
        public void OnFlyByWire(FlightCtrlState state)
        {
            _flyByWireRanThisFrame = true;
            if (FlightGlobals.ActiveVessel == null || !_net.IsConnected) return;

            string currentVesselId = FlightGlobals.ActiveVessel.id.ToString();
            if (_activeVesselId != currentVesselId)
            {
                _activeVesselId = currentVesselId;
                _remoteInputs.Clear();
            }

            if (_localRole == CoPilotRole.Observer)
                return;

            float now = Time.unscaledTime;

            bool throttleKeyHeld = GameSettings.THROTTLE_UP.GetKey(true)
                || GameSettings.THROTTLE_DOWN.GetKey(true)
                || GameSettings.THROTTLE_FULL.GetKeyDown(true)
                || GameSettings.THROTTLE_CUTOFF.GetKeyDown(true)
                || Input.GetKey(KeyCode.LeftShift)
                || Input.GetKey(KeyCode.LeftControl)
                || Input.GetKey(KeyCode.Z)
                || Input.GetKey(KeyCode.X);

            if (throttleKeyHeld)
            {
                _lastLocalThrottleAdjustUnscaledTime = now;
            }

            bool sendThrottleOverride = throttleKeyHeld || _wasThrottlePressed;
            _wasThrottlePressed = throttleKeyHeld;

            // 1. Capture local analog controls
            var localInput = new VesselControlInput
            {
                PlayerId = _net.LocalPlayerId,
                VesselId = _activeVesselId,
                SequenceNumber = ++_inputSequence,
                ClientTimestampUtc = now,
                Pitch = state.pitch,
                Yaw = state.yaw,
                Roll = state.roll,
                X = state.X,
                Y = state.Y,
                Z = state.Z,
                WheelSteer = state.wheelSteer,
                WheelThrottle = state.wheelThrottle,
                MainThrottle = state.mainThrottle,
                HasThrottleOverride = sendThrottleOverride
            };

            // Send local input at ~25 Hz using monotonic unscaledTime
            if (now - _lastInputSentUnscaledTime >= 0.04f || sendThrottleOverride)
            {
                _lastInputSentUnscaledTime = now;
                _net.Send(PacketSerializer.SerializeCoPilotInput(localInput));
            }

            // On non-authoritative Co-Pilot vessels, suppress local torque/translation so local reaction wheels never fight SetRotation
            if (IsVesselAuthority != null && !IsVesselAuthority(_activeVesselId))
            {
                state.pitch = 0f;
                state.yaw = 0f;
                state.roll = 0f;
                state.X = 0f;
                state.Y = 0f;
                state.Z = 0f;
                state.wheelSteer = 0f;
                state.wheelThrottle = 0f;
                return;
            }

            // Prune stale remote inputs (> 0.35s old) so co-pilot keys never stick
            if (_remoteInputs.Count > 0)
            {
                _staleKeys.Clear();
                foreach (var kv in _remoteInputs)
                {
                    if (now - kv.Value.ReceivedUnscaledTime > 0.35f)
                        _staleKeys.Add(kv.Key);
                }
                for (int i = 0; i < _staleKeys.Count; i++)
                    _remoteInputs.Remove(_staleKeys[i]);
            }

            // 2. Mix local input with any active remote inputs from co-pilots
            if (_remoteInputs.Count > 0)
            {
                _blendBuffer.Clear();
                _blendBuffer.Add(new KeyValuePair<CoPilotRole, VesselControlInput>(_localRole, localInput));

                foreach (var entry in _remoteInputs.Values)
                {
                    if (entry.Role == CoPilotRole.Observer) continue;
                    _blendBuffer.Add(new KeyValuePair<CoPilotRole, VesselControlInput>(entry.Role, entry.Input));
                }

                if (_blendBuffer.Count > 1)
                {
                    VesselControlInput blended = CoPilotInputMixer.BlendInputs(_activeVesselId, _blendBuffer, state.mainThrottle);

                    state.pitch = blended.Pitch;
                    state.yaw = blended.Yaw;
                    state.roll = blended.Roll;
                    state.X = blended.X;
                    state.Y = blended.Y;
                    state.Z = blended.Z;
                    state.wheelSteer = blended.WheelSteer;
                    state.wheelThrottle = blended.WheelThrottle;
                    if (blended.HasThrottleOverride)
                    {
                        state.mainThrottle = blended.MainThrottle;
                        ApplyThrottleToFlightInput(blended.MainThrottle);
                    }
                }
            }
        }

        public void HandleRemoteCoPilotInput(VesselControlInput input)
        {
            if (input.VesselId != _activeVesselId || input.PlayerId == _net.LocalPlayerId) return;

            CoPilotRole role = _playerRoles.TryGetValue(input.PlayerId, out var r) ? r : CoPilotRole.CoPilot;
            if (_remoteInputs.TryGetValue(input.PlayerId, out var existing))
            {
                if (input.SequenceNumber > 0 && existing.Input.SequenceNumber > 0 && input.SequenceNumber <= existing.Input.SequenceNumber)
                    return;
                if (!_playerRoles.ContainsKey(input.PlayerId))
                    role = existing.Role;
            }

            _remoteInputs[input.PlayerId] = new RemoteInputEntry
            {
                Role = role,
                Input = input,
                ReceivedUnscaledTime = Time.unscaledTime
            };
        }

        public void HandleRemoteRoleAssign(string vesselId, int playerId, CoPilotRole role)
        {
            if (vesselId != _activeVesselId) return;

            if (playerId == _net.LocalPlayerId)
            {
                _localRole = role;
                if (role == CoPilotRole.Pilot || role == CoPilotRole.CoPilot)
                    RemoveCoPilotLocks();
                ScreenMessages.PostScreenMessage(CoopL10n.Tr("MSG_ROLE_ASSIGNED", CoopL10n.RoleName(role)), 3f, ScreenMessageStyle.UPPER_CENTER);
            }
            else
            {
                _playerRoles[playerId] = role;
                if (_remoteInputs.TryGetValue(playerId, out var existing))
                {
                    existing.Role = role;
                    _remoteInputs[playerId] = existing;
                }
                else
                {
                    _remoteInputs[playerId] = new RemoteInputEntry
                    {
                        Role = role,
                        Input = default,
                        ReceivedUnscaledTime = Time.unscaledTime
                    };
                }
            }
        }

        public void SendDiscreteAction(DiscreteVesselAction action, int parameter = 0, bool state = false, bool isVesselAuthority = true)
        {
            if (!_net.IsConnected || FlightGlobals.ActiveVessel == null) return;

            if (!CoPilotInputMixer.CanPerformAction(_localRole, action))
            {
                ScreenMessages.PostScreenMessage(CoopL10n.Tr("MSG_ACTION_BLOCKED", CoopL10n.ActionName(action), CoopL10n.RoleName(_localRole)), 2.5f, ScreenMessageStyle.UPPER_CENTER);
                return;
            }

            var pkt = new DiscreteActionPacket
            {
                PlayerId = _net.LocalPlayerId,
                VesselId = FlightGlobals.ActiveVessel.id.ToString(),
                Action = action,
                Parameter = parameter,
                State = state
            };

            // If we own physics locally, apply immediately; otherwise relay to the vessel's authority owner
            if (isVesselAuthority)
            {
                ApplyDiscreteActionLocally(FlightGlobals.ActiveVessel, pkt);
            }

            _net.Send(PacketSerializer.SerializeCoPilotAction(pkt));
        }

        public void HandleRemoteDiscreteAction(DiscreteActionPacket act, bool isVesselAuthority)
        {
            if (FlightGlobals.ActiveVessel == null || act.VesselId != FlightGlobals.ActiveVessel.id.ToString()) return;
            if (act.PlayerId == _net.LocalPlayerId) return;

            ApplyDiscreteActionLocally(FlightGlobals.ActiveVessel, act);
        }

        private void ApplyDiscreteActionLocally(Vessel v, DiscreteActionPacket act)
        {
            switch (act.Action)
            {
                case DiscreteVesselAction.Stage:
                    KSP.UI.Screens.StageManager.ActivateNextStage();
                    ScreenMessages.PostScreenMessage(CoopL10n.Tr("MSG_STAGE_ACTIVATED"), 2.5f, ScreenMessageStyle.UPPER_CENTER);
                    break;

                case DiscreteVesselAction.ToggleSAS:
                    v.ActionGroups.SetGroup(KSPActionGroup.SAS, act.State);
                    break;

                case DiscreteVesselAction.ToggleRCS:
                    v.ActionGroups.SetGroup(KSPActionGroup.RCS, act.State);
                    break;

                case DiscreteVesselAction.ToggleGear:
                    v.ActionGroups.SetGroup(KSPActionGroup.Gear, act.State);
                    break;

                case DiscreteVesselAction.ToggleLights:
                    v.ActionGroups.SetGroup(KSPActionGroup.Light, act.State);
                    break;

                case DiscreteVesselAction.ToggleBrakes:
                    v.ActionGroups.SetGroup(KSPActionGroup.Brakes, act.State);
                    break;

                case DiscreteVesselAction.ActionGroup:
                    if (act.Parameter >= 1 && act.Parameter <= 10)
                    {
                        var ag = (KSPActionGroup)(1 << (act.Parameter - 1));
                        v.ActionGroups.ToggleGroup(ag);
                    }
                    break;

                case DiscreteVesselAction.SetSASMode:
                    if (v.Autopilot != null)
                    {
                        v.Autopilot.SetMode((VesselAutopilot.AutopilotMode)act.Parameter);
                    }
                    break;
            }
        }
    }
}
