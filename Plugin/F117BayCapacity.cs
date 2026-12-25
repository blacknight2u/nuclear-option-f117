using HarmonyLib;
using NuclearOption.SavedMission;

namespace Blacknight2u.F117Nighthawk
{
    // Stations 3 and 4, the left and right "Weapon Bay Extended", carry the larger rack of one bay
    // with the jammer out. The aircraft file has 0 and 3, 1 and 4, and 2 with 3 and 4 precluding
    // each other, so the game greys them in the hangar and editor and VetLoadout empties them.
    // Two paths ignore preclusion: the AI's random loadout and a loadout spawned without vetting
    // (a hand-made mission file). Both are handled here.
    internal static class F117BayCapacity
    {
        internal const string JammerStationName = "Internal Jammer";
        internal const string JammingPodKey = "F117_JammingPod";
        internal const int JammerStationIndex = 2;
        internal const string LeftExtendedStationName = "Left Weapon Bay Extended";
        internal const string RightExtendedStationName = "Right Weapon Bay Extended";

        // Walks the stations in index order. A filled station is flagged when a station kept
        // before it precludes it, so the extended bays (last) give way to the bays and jammer.
        internal static bool[] BlockedStations(HardpointSet[] sets, Loadout loadout)
        {
            if (sets == null || loadout?.mounts == null)
                return new bool[0];
            int count = System.Math.Min(sets.Length, loadout.mounts.Count);
            var blocked = new bool[count];
            var kept = new Loadout();
            for (int i = 0; i < count; i++)
            {
                Loadout.Mount mount = loadout.mounts[i];
                if (mount.MountType != MountType.Empty && sets[i]?.precludingHardpointSets != null &&
                    sets[i].BlockedByOtherHardpoint(kept))
                {
                    blocked[i] = true;
                    mount = Loadout.Mount.Empty;
                }
                kept.mounts.Add(mount);
            }
            return blocked;
        }

        // The extended bays use their bay's own socket, doors and diagram slot, so every weapon
        // the bay takes also fits there. The aircraft file lists only the larger racks on them;
        // this adds the rest of the bay's weapons (stock and optional Aryx) after those, so with
        // the jammer out either side can carry any bay weapon. Runs after AryxWeaponIntegration.
        internal static void OfferBayWeaponsInExtendedBays()
        {
            if (Encyclopedia.Lookup == null ||
                !Encyclopedia.Lookup.TryGetValue(Plugin.AircraftKey, out UnitDefinition unit) ||
                !(unit is AircraftDefinition definition) || definition.unitPrefab == null)
                return;
            HardpointSet[] sets = definition.unitPrefab.GetComponent<Aircraft>()?.weaponManager?.hardpointSets;
            if (sets == null)
                return;
            int added = 0;
            added += CopyWeapons(sets, "Left Weapon Bay", LeftExtendedStationName);
            added += CopyWeapons(sets, "Right Weapon Bay", RightExtendedStationName);
            if (added > 0)
                Plugin.Log.LogInfo("F-117 extended bays now also take the " + added / 2 +
                    " bay weapons that have no larger rack.");
        }

        private static int CopyWeapons(HardpointSet[] sets, string bayName, string extendedName)
        {
            HardpointSet bay = System.Array.Find(sets, set => set != null && set.name == bayName);
            HardpointSet extended = System.Array.Find(sets, set => set != null && set.name == extendedName);
            if (!Plugin.IsF117InternalWeaponSet(bay) || !Plugin.IsF117InternalWeaponSet(extended) ||
                bay.weaponOptions == null || extended.weaponOptions == null)
                return 0;
            int added = 0;
            foreach (WeaponMount mount in bay.weaponOptions)
            {
                if (mount == null || extended.weaponOptions.Contains(mount))
                    continue;
                extended.weaponOptions.Add(mount);
                added++;
            }
            return added;
        }

        internal static int ClearBlockedStations(HardpointSet[] sets, Loadout loadout)
        {
            bool[] blocked = BlockedStations(sets, loadout);
            int cleared = 0;
            for (int i = 0; i < blocked.Length; i++)
            {
                if (!blocked[i])
                    continue;
                loadout.mounts[i] = Loadout.Mount.Empty;
                cleared++;
            }
            return cleared;
        }
    }

    // The AI fills every station on its own; keep the normal bays and jammer, empty the extended bays.
    [HarmonyPatch(typeof(WeaponManager), nameof(WeaponManager.SelectAIAircraftWeapons))]
    internal static class F117AiLoadoutPatch
    {
        private static readonly AccessTools.FieldRef<WeaponManager, Aircraft> AircraftField =
            AccessTools.FieldRefAccess<WeaponManager, Aircraft>("aircraft");

        [HarmonyPostfix]
        private static void Postfix(WeaponManager __instance, Loadout __result)
        {
            if (__instance == null || !Plugin.IsF117(AircraftField(__instance)))
                return;
            F117BayCapacity.ClearBlockedStations(__instance.hardpointSets, __result);
        }
    }
}
