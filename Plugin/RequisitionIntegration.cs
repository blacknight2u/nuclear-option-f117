using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Bootstrap;
using HarmonyLib;

namespace Blacknight2u.F117Nighthawk
{
    internal static class F117RequisitionIntegration
    {
        private const string EqualizerPluginGuid = "com.equalizer.unified";

        // Production follows the two stock rank-4 airframes closest in value.
        // Stock keys only, so no mod aircraft can form a production loop.
        private static readonly HashSet<string> ProductionPeerKeys =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "Multirole1", // KR-67 Ifrit
                "EW1"         // EW-25 Medusa
            };

        private static bool loggedEqualizerDelegation;
        private static string loggedSupplyProblem;

        internal static void AddInitialSupply(FactionHQ hq)
        {
            if (!CanManageSupply(hq) || IsEqualizerActive())
                return;

            AircraftDefinition f117;
            if (!TryGetF117Definition(out f117) || IsRestricted(hq, f117))
                return;

            List<int> availablePeerCounts = FindProductionPeers()
                .Select(hq.GetUnitSupply)
                .Where(count => count > 0)
                .ToList();

            // Every normal mission receives at least one requisitionable F-117.
            // When the mission already stocks rank-4 peers, match the scarcer
            // available peer rather than inventing a larger allocation.
            int targetCount = availablePeerCounts.Count == 0
                ? 1
                : availablePeerCounts.Min();
            int currentCount = hq.GetUnitSupply(f117);
            if (currentCount >= targetCount)
                return;

            int amount = targetCount - currentCount;
            hq.AddSupplyUnit(f117, amount);
            Plugin.Log.LogInfo("F-117 requisition inventory added " + amount +
                " airframe(s); target supply " + targetCount + ".");
        }

        internal static void MirrorFactoryProduction(Factory factory)
        {
            if (factory == null || IsEqualizerActive())
                return;

            FactionHQ hq = factory.attachedUnit == null
                ? null
                : factory.attachedUnit.NetworkHQ;
            if (!CanManageSupply(hq))
                return;

            AircraftDefinition produced = factory.ProductionUnit as AircraftDefinition;
            if (produced == null || !ProductionPeerKeys.Contains(produced.jsonKey))
                return;

            AircraftDefinition f117;
            if (!TryGetF117Definition(out f117) || IsRestricted(hq, f117))
                return;

            hq.AddSupplyUnit(f117, 1);
            Plugin.Log.LogDebug("F-117 production added one requisition airframe alongside stock " +
                produced.jsonKey + ".");
        }

        private static bool CanManageSupply(FactionHQ hq)
        {
            return hq != null && hq.IsServer;
        }

        private static bool IsEqualizerActive()
        {
            bool active = Chainloader.PluginInfos.ContainsKey(EqualizerPluginGuid);
            if (active && !loggedEqualizerDelegation)
            {
                loggedEqualizerDelegation = true;
                Plugin.Log.LogInfo("Equalizer is active; F-117 requisition integration is delegated " +
                    "to com.equalizer.unified to prevent duplicate inventory and production.");
            }
            return active;
        }

        private static bool TryGetF117Definition(out AircraftDefinition definition)
        {
            string problem = FindRegisteredDefinition(out definition);
            if (problem == null)
            {
                loggedSupplyProblem = null;
                return true;
            }

            // Every faction and every peer delivery asks; report a cause once.
            if (problem != loggedSupplyProblem)
            {
                loggedSupplyProblem = problem;
                Plugin.Log.LogWarning("F-117 requisition supply skipped: " + problem);
            }
            return false;
        }

        // Supply is keyed by the definition at its registry index; only the registered object at its own
        // index can be sent. Resolve on every request: Blueprinter registers the aircraft some time after
        // loading the bundle.
        private static string FindRegisteredDefinition(out AircraftDefinition definition)
        {
            definition = null;

            UnitDefinition registered;
            if (Encyclopedia.Lookup == null ||
                !Encyclopedia.Lookup.TryGetValue(Plugin.AircraftKey, out registered) ||
                registered == null || !(registered is AircraftDefinition))
            {
                return "the game's unit registry holds no aircraft under '" + Plugin.AircraftKey +
                    "'. Blueprinter has not registered it yet, or did not finish loading.";
            }

            int? index = ((INetworkDefinition)registered).LookupIndex;
            Encyclopedia encyclopedia = Encyclopedia.i;
            if (!index.HasValue || encyclopedia == null || encyclopedia.IndexLookup == null ||
                index.Value < 0 || index.Value >= encyclopedia.IndexLookup.Count ||
                !ReferenceEquals(encyclopedia.IndexLookup[index.Value], registered))
            {
                return "the registered aircraft has no valid network index (" +
                    (index.HasValue ? index.Value.ToString() : "none") +
                    "), so its supply could not be sent to players.";
            }

            definition = (AircraftDefinition)registered;
            return null;
        }

        private static IEnumerable<AircraftDefinition> FindProductionPeers()
        {
            if (Encyclopedia.Lookup == null)
                yield break;

            foreach (string key in ProductionPeerKeys)
            {
                UnitDefinition registered;
                if (Encyclopedia.Lookup.TryGetValue(key, out registered) &&
                    registered is AircraftDefinition)
                    yield return (AircraftDefinition)registered;
            }
        }

        private static bool IsRestricted(FactionHQ hq, AircraftDefinition definition)
        {
            return hq.restrictedAircraft != null && hq.restrictedAircraft.Any(key =>
                string.Equals(key, definition.jsonKey, StringComparison.OrdinalIgnoreCase));
        }
    }

    [HarmonyPatch]
    internal static class F117InitialRequisitionSupplyPatch
    {
        private static MethodBase TargetMethod()
        {
            return AccessTools.Method(typeof(FactionHQ), "OnMissionLoad");
        }

        [HarmonyPostfix]
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(FactionHQ __instance)
        {
            F117RequisitionIntegration.AddInitialSupply(__instance);
        }
    }

    [HarmonyPatch]
    internal static class F117FactoryProductionPatch
    {
        // Factory.Produce ticks once per second and sets lastProductionTime only when a unit is delivered.
        private static MethodBase TargetMethod()
        {
            return AccessTools.Method(typeof(Factory), "Produce")
                ?? throw new MissingMethodException("Factory.Produce");
        }

        [HarmonyPrefix]
        private static void Prefix(Factory __instance, out float __state)
        {
            __state = __instance.lastProductionTime;
        }

        [HarmonyPostfix]
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(Factory __instance, float __state)
        {
            if (__instance.lastProductionTime != __state)
                F117RequisitionIntegration.MirrorFactoryProduction(__instance);
        }
    }
}
