using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace KSPCoop.Client
{
    /// <summary>
    /// Keeps MechJeb2 from fighting KSPCoop authority. The mod is optional and is
    /// discovered by reflection so KSPCoop has no compile-time dependency on it.
    /// MechJeb remains usable on the vessel this client actually controls.
    /// </summary>
    internal static class MechJebCompat
    {
        private static Type _coreType;
        private static PropertyInfo _deactivateControl;
        private static float _nextTypeSearchAt;
        private static readonly HashSet<PartModule> _blocked = new HashSet<PartModule>();

        public static void Update(VesselSyncManager vesselSync)
        {
            if (vesselSync == null) return;
            if (HighLogic.LoadedScene != GameScenes.FLIGHT) return;
            List<Vessel> vessels;
            try { vessels = FlightGlobals.Vessels; }
            catch { return; }
            if (vessels == null) return;
            if (_coreType == null)
            {
                if (Time.unscaledTime < _nextTypeSearchAt) return;
                _nextTypeSearchAt = Time.unscaledTime + 5f;
                foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    try
                    {
                        Type candidate = assembly.GetType("MuMech.MechJebCore", false);
                        if (candidate != null)
                        {
                            _coreType = candidate;
                            _deactivateControl = candidate.GetProperty(
                                "DeactivateControl",
                                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                            break;
                        }
                    }
                    catch { }
                }
            }
            if (_coreType == null || _deactivateControl == null) return;

            for (int vi = 0; vi < vessels.Count; vi++)
            {
                Vessel vessel = vessels[vi];
                if (vessel == null || vessel.parts == null) continue;
                string vesselId = vessel.id.ToString();
                bool allowed = vesselSync.HasAuthority(vesselId)
                    && !vesselSync.IsActingAsCoPilotOn(vesselId)
                    && !vesselSync.IsRemoteOwned(vesselId);

                for (int pi = 0; pi < vessel.parts.Count; pi++)
                {
                    Part part = vessel.parts[pi];
                    if (part?.Modules == null) continue;
                    for (int mi = 0; mi < part.Modules.Count; mi++)
                    {
                        PartModule module = part.Modules[mi];
                        if (module == null || !_coreType.IsInstanceOfType(module)) continue;

                        if (allowed)
                        {
                            if (_blocked.Remove(module))
                            {
                                try { _deactivateControl.SetValue(module, false, null); } catch { }
                            }
                        }
                        else if (_blocked.Add(module))
                        {
                            try { _deactivateControl.SetValue(module, true, null); } catch { }
                        }
                    }
                }
            }
        }

        public static void Reset()
        {
            _blocked.Clear();
        }
    }
}
