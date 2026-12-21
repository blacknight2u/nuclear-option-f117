using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

// Five weapon stations: 0 left bay, 1 right bay, 2 internal jammer (the F-117's own F117_JammingPod), 3 left bay
// extended, 4 right bay extended. Each extended set has one hardpoint on its bay's socket and doors and offers Empty +
// the larger per-bay mounts. Stock preclusion in the aircraft data: 0 <-> 3, 1 <-> 4, 2 <-> 3 and 4. The jammer presets
// carry the pod and fill both bays; the extended presets load the same mount on 3 and 4 and leave 0-2 Empty. The central
// airframe is 136 kg lighter, so the pod puts back exactly today's mass. Every loadout is spawned with the game's own
// HardpointSet.SpawnMounts on a fresh inactive copy of the real prefab; nothing is networked.
internal static class JammerStationChecks
{
    internal const string PodKey = "F117_JammingPod";
    private const string StockPodKey = "JammingPod1";
    private const int LeftSet = 0, RightSet = 1, JammerSet = 2, LeftExtendedSet = 3, RightExtendedSet = 4, StationCount = 5;
    private const int NormalMountCount = 19;
    private static readonly int[] ExtendedSets = { LeftExtendedSet, RightExtendedSet };
    private static readonly string[] StationNames =
        { "Left Weapon Bay", "Right Weapon Bay", "Internal Jammer", "Left Weapon Bay Extended", "Right Weapon Bay Extended" };
    // Each set's precludingHardpointSets as the aircraft file lists them.
    private static readonly int[][] Precludes = { new[] { 3 }, new[] { 4 }, new[] { 3, 4 }, new[] { 0, 2 }, new[] { 1, 2 } };
    // The stock mounts the extended sets offer (Aryx adds its denser ones when present).
    private static readonly string[] ExtendedKeys =
    {
        "F117_AGM48_x8_internal", "bomb_125_internalx6", "F117_PAB250_x4_internal", "bomb_500_internalx2", "ARM1_internalx2",
        "F117_MMRS3_x4_internal", "F117_AAM29_x4_internal", "nuclearBomb1_internalx2", "F117_PAB250LR_x4_internal",
        "F117_GBM500LR_x2_internal", "F117_CBO400_x2_internal", "F117_ARAD45_x2_internal", "AShM2_internalx2_stack",
        "nuclearBomb1_strategic_internalx2",
        "bomb_glide1_six_inernal" // the game's own jsonKey spelling (asset bomb_glide1_six_internal)
    };
    private const float PodMass = 136f, PodCost = 0.75f;
    // Today's (no-change) values: the delivered aircraft is 13,380 kg with a 10,250 kg central structure.
    private const float TodayDryMass = 13380f, TodayCentralMass = 10250f;
    private const string PluginNamespace = "Blacknight2u.F117Nighthawk.";

    private static readonly System.Reflection.FieldInfo OpenTimer = AccessTools.Field(typeof(BayDoor), "openTimer");
    private static readonly System.Reflection.FieldInfo WeaponHardpoint = AccessTools.Field(typeof(Weapon), "hardpoint");
    private static Hardpoint HardpointOf(Weapon weapon) => (Hardpoint)WeaponHardpoint.GetValue(weapon);
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception("Weapon stations: " + message);
    }
    private static bool Empty(Loadout.Mount mount) => mount.WeaponMount == null;
    // The optional Aryx pack's mounts; Probe.cs checks them.
    private static bool IsAryx(WeaponMount mount) => mount != null && mount.jsonKey != null &&
        mount.jsonKey.StartsWith("aryx_", StringComparison.OrdinalIgnoreCase);
    private static string Key(WeaponMount mount) => mount == null ? "Empty" : mount.jsonKey;
    private static string Keys(Loadout loadout) => string.Join(",", loadout.mounts.Select(m => Key(m.WeaponMount)));
    private static string List(IEnumerable<int> sets) => string.Join(",", sets.OrderBy(index => index));
    // Mounts the extended sets offer.
    private static List<WeaponMount> Larger(HardpointSet[] sets) =>
        sets[LeftExtendedSet].weaponOptions.Where(m => m != null).ToList();
    // A normal bay mount with rail stores, so it can be released.
    private static WeaponMount Normal(HardpointSet[] sets) =>
        sets[LeftSet].weaponOptions.First(m => m != null && !IsAryx(m) && m.prefab != null &&
            m.prefab.GetComponentsInChildren<MountedMissile>(true).Length > 0);
    // Presets that load the same mount on both extended sets and nothing else.
    private static bool IsExtendedPreset(Loadout loadout) =>
        Empty(loadout.mounts[LeftSet]) && Empty(loadout.mounts[RightSet]) && Empty(loadout.mounts[JammerSet]) &&
        !Empty(loadout.mounts[LeftExtendedSet]) && loadout.mounts[RightExtendedSet].WeaponMount == loadout.mounts[LeftExtendedSet].WeaponMount;

    private static WeaponMount Mount(string key)
    {
        Require(Encyclopedia.WeaponLookup.TryGetValue(key, out WeaponMount mount) && mount != null, key + " is not registered");
        return mount;
    }

    private static Loadout Make(WeaponMount left, WeaponMount right, WeaponMount jammer, WeaponMount leftExtended, WeaponMount rightExtended)
    {
        Func<WeaponMount, Loadout.Mount> of = mount => mount == null ? Loadout.Mount.Empty : new Loadout.Mount(mount);
        return new Loadout(new List<Loadout.Mount> { of(left), of(right), of(jammer), of(leftExtended), of(rightExtended) });
    }
    private static Loadout Only(int set, WeaponMount mount)
    {
        var mounts = new WeaponMount[StationCount];
        mounts[set] = mount;
        return Make(mounts[0], mounts[1], mounts[2], mounts[3], mounts[4]);
    }

    private static bool HasPatch(System.Reflection.MethodBase original, string patchType)
    {
        var info = Harmony.GetPatchInfo(original);
        return info != null && info.Prefixes.Concat(info.Postfixes)
            .Any(patch => patch.PatchMethod?.DeclaringType?.FullName == PluginNamespace + patchType);
    }

    private static System.Reflection.MethodInfo PatchMethod(string patchType, string method)
    {
        Type patch = AccessTools.TypeByName(PluginNamespace + patchType);
        var found = patch == null ? null : AccessTools.Method(patch, method);
        Require(found != null, patchType + "." + method + " not found");
        return found;
    }

    internal static void Run(Aircraft source, AircraftParameters parameters, List<string> lines)
    {
        HardpointSet[] sets = source.weaponManager.hardpointSets;
        Require(sets.Length == StationCount, "expected " + StationCount + " hardpoint sets, found " + sets.Length);
        WeaponMount pod = Mount(PodKey);
        StandardLoadout[] presets = parameters.StandardLoadouts;
        CheckStations(sets, parameters, presets, pod, lines);
        CheckBlocking(sets, presets, parameters.DefaultPlayerLoadout, pod, lines);
        CheckAiFallback(source, sets, pod, lines);
        CheckSpawnGuard(source, sets, pod, lines);
        CheckExtendedRelease(source, presets, lines);
        CheckMixedLoadouts(source, sets, pod, lines);
        CheckInternalRcs(source, presets, lines);
        CheckMassAndCost(source, parameters.DefaultPlayerLoadout, pod, lines);
    }

    // Names and hardpoints per station; station 2 offers [Empty, F117_JammingPod]; the bays offer Empty + 19 normal
    // mounts; the extended sets offer Empty + the larger mounts and none of the bay mounts. Preclusion matches the table.
    // Every preset either carries the pod with both bays filled, or loads one larger mount on both extended sets only.
    private static void CheckStations(HardpointSet[] sets, AircraftParameters parameters, StandardLoadout[] presets,
        WeaponMount pod, List<string> lines)
    {
        for (int i = 0; i < StationCount; i++)
            Require(sets[i].name == StationNames[i], "set " + i + " is '" + sets[i].name + "', expected '" + StationNames[i] + "'");
        Require(sets[LeftSet].hardpoints.Count == 1 && sets[LeftSet].hardpoints[0].transform.name == "LOC_Weapon_Left" &&
            sets[RightSet].hardpoints.Count == 1 && sets[RightSet].hardpoints[0].transform.name == "LOC_Weapon_Right",
            "bay hardpoints are not the two LOC_Weapon sockets");
        for (int side = 0; side < 2; side++)
        {
            Hardpoint bay = sets[side].hardpoints[0];
            var extended = sets[ExtendedSets[side]].hardpoints;
            Require(extended.Count == 1 && extended[0].transform == bay.transform,
                "set " + ExtendedSets[side] + " is not one hardpoint on " + bay.transform.name);
            Require(extended[0].bayDoors != null && extended[0].bayDoors.Length > 0 && extended[0].bayDoors.All(door => door != null) &&
                new HashSet<BayDoor>(extended[0].bayDoors).SetEquals(bay.bayDoors),
                "set " + ExtendedSets[side] + " does not open the same doors as bay " + side);
        }
        Require(!sets[LeftSet].hardpoints[0].bayDoors.Intersect(sets[RightSet].hardpoints[0].bayDoors).Any(), "the two bays share doors");

        var options = sets[JammerSet].weaponOptions;
        Require(options.Count == 2 && options[0] == null && options[1] == pod,
            "set 2 options are not [Empty, " + PodKey + "]: " + string.Join(",", options.Select(Key)));
        Require(sets.Count(set => set.weaponOptions.Contains(pod)) == 1, "the pod is offered on more than one station");
        Require(sets.All(set => set.weaponOptions.All(m => m == null || m.jsonKey != StockPodKey)), "a station still offers the stock " + StockPodKey);
        int stockCount = sets[LeftSet].weaponOptions.Count(m => m != null && !IsAryx(m));
        Require(sets[LeftSet].weaponOptions[0] == null && stockCount == NormalMountCount,
            "bay 0 offers Empty + " + stockCount + " stock mounts, expected Empty + " + NormalMountCount);
        Require(sets[RightSet].weaponOptions.SequenceEqual(sets[LeftSet].weaponOptions), "the two bays offer different lists");
        List<WeaponMount> larger = Larger(sets);
        Require(sets[LeftExtendedSet].weaponOptions[0] == null && sets[RightExtendedSet].weaponOptions.SequenceEqual(sets[LeftExtendedSet].weaponOptions),
            "the extended sets do not offer the same list starting with Empty");
        var stockLarger = larger.Where(m => !IsAryx(m)).Select(Key).ToList();
        Require(stockLarger.Count == ExtendedKeys.Length && new HashSet<string>(stockLarger).SetEquals(ExtendedKeys),
            "the extended sets offer " + string.Join(",", stockLarger) + "; expected the " + ExtendedKeys.Length + " larger mounts");
        Require(!larger.Any(sets[LeftSet].weaponOptions.Contains), "an extended set offers a bay mount");
        for (int i = 0; i < StationCount; i++)
        {
            string listed = List((sets[i].precludingHardpointSets ?? new List<byte>()).Select(index => (int)index));
            Require(listed == List(Precludes[i]), "set " + i + " precludes [" + listed + "], expected [" + List(Precludes[i]) + "]");
        }
        Require(Mathf.Approximately(pod.emptyMass, PodMass) && Mathf.Approximately(pod.emptyCost, PodCost) &&
            pod.emptyDrag == 0f && pod.emptyRCS == 0f,
            "pod values mass=" + pod.emptyMass + " cost=" + pod.emptyCost + " drag=" + pod.emptyDrag + " RCS=" + pod.emptyRCS);

        Loadout fallback = parameters.DefaultPlayerLoadout;
        Require(fallback.mounts.Count == StationCount && fallback.mounts[JammerSet].WeaponMount == pod &&
            Empty(fallback.mounts[LeftExtendedSet]) && Empty(fallback.mounts[RightExtendedSet]) &&
            !Empty(fallback.mounts[LeftSet]) && !Empty(fallback.mounts[RightSet]),
            "default loadout does not preselect the pod with both bays filled and the extended sets Empty");
        int jammerPresets = 0;
        var extendedMounts = new List<WeaponMount>();
        for (int i = 0; i < presets.Length; i++)
        {
            var mounts = presets[i].loadout.mounts;
            Require(mounts.Count == StationCount, "preset " + i + " (" + presets[i].Name + ") has " + mounts.Count + " mounts");
            if (Empty(mounts[LeftExtendedSet]) && Empty(mounts[RightExtendedSet]))
            {
                Require(mounts[JammerSet].WeaponMount == pod && !Empty(mounts[LeftSet]) && !Empty(mounts[RightSet]),
                    "preset " + i + " (" + presets[i].Name + ") lost its pod or a bay mount");
                jammerPresets++;
            }
            else
            {
                Require(IsExtendedPreset(presets[i].loadout) && larger.Contains(mounts[LeftExtendedSet].WeaponMount),
                    "preset " + i + " (" + presets[i].Name + ") loads " + Keys(presets[i].loadout) +
                    "; expected one larger mount on sets 3 and 4 and 0-2 Empty");
                extendedMounts.Add(mounts[LeftExtendedSet].WeaponMount);
            }
        }
        Require(extendedMounts.Count == larger.Count && new HashSet<WeaponMount>(extendedMounts).SetEquals(larger),
            extendedMounts.Count + " extended presets for " + larger.Count + " larger mounts");
        lines.Add("PASS stations: " + string.Join(" / ", StationNames) + "; sets 3 and 4 = one hardpoint each on LOC_Weapon_Left/Right " +
            "with that bay's doors; preclusion 0<->3, 1<->4, 2<->3,4; set 2 [Empty, " + PodKey + "] (136 kg, cost 0.75, drag 0, RCS 0); " +
            "bays Empty + " + NormalMountCount + " stock, sets 3 and 4 Empty + " + larger.Count + " larger (" + string.Join(", ", larger.Select(Key)) +
            "); " + jammerPresets + " presets carry the pod and both bays, " + extendedMounts.Count + " load one larger mount on sets 3 and 4");
    }

    // The game's own rule, HardpointSet.BlockedByOtherHardpoint (hangar WeaponSelector, editor and WeaponChecker use it),
    // with no plugin patch on it.
    private static void CheckBlocking(HardpointSet[] sets, StandardLoadout[] presets, Loadout defaultLoadout, WeaponMount pod,
        List<string> lines)
    {
        var patches = Harmony.GetPatchInfo(AccessTools.Method(typeof(HardpointSet), nameof(HardpointSet.BlockedByOtherHardpoint)));
        Require(patches == null || !patches.Prefixes.Concat(patches.Postfixes).Concat(patches.Transpilers).Concat(patches.Finalizers)
            .Any(patch => patch.PatchMethod?.DeclaringType?.FullName?.StartsWith(PluginNamespace, StringComparison.Ordinal) == true),
            "the plugin still patches HardpointSet.BlockedByOtherHardpoint");
        WeaponMount normal = Normal(sets);
        List<WeaponMount> larger = Larger(sets);
        Func<int, WeaponMount> sample = set => set == JammerSet ? pod : set < JammerSet ? normal : larger[0];
        // Every set is blocked exactly when a set it lists is loaded.
        Action<Loadout, bool> check = (loadout, legal) =>
        {
            for (int set = 0; set < StationCount; set++)
            {
                bool expected = Precludes[set].Any(other => !Empty(loadout.mounts[other]));
                Require(sets[set].BlockedByOtherHardpoint(loadout) == expected,
                    "set " + set + (expected ? " is open" : " is blocked") + " with " + Keys(loadout));
                Require(!legal || Empty(loadout.mounts[set]) || !expected, Keys(loadout) + " loads blocked set " + set);
            }
        };
        check(Make(null, null, null, null, null), true);
        // Preclusion both ways: one set loaded alone blocks exactly the sets that list it, and those are the sets it lists.
        for (int set = 0; set < StationCount; set++)
        {
            check(Only(set, sample(set)), true);
            for (int other = 0; other < StationCount; other++)
                Require(Precludes[set].Contains(other) == Precludes[other].Contains(set), "preclusion " + set + "/" + other + " is one-way");
        }
        foreach (WeaponMount mount in larger)
        {
            check(Only(LeftExtendedSet, mount), true);
            check(Only(RightExtendedSet, mount), true);
        }
        Loadout leftExtended = Make(null, normal, null, larger[0], null), rightExtended = Make(normal, null, null, null, larger[0]);
        Loadout bays = Make(normal, normal, pod, null, null), bothExtended = Make(null, null, null, larger[0], larger[0]);
        foreach (Loadout legal in new[] { leftExtended, rightExtended, bays, bothExtended })
            check(legal, true);
        foreach (var loadout in presets.Select(p => p.loadout).Concat(new[] { defaultLoadout }))
            check(loadout, true);
        lines.Add("PASS blocking (stock BlockedByOtherHardpoint, no plugin patch): preclusion 0<->3, 1<->4, 2<->3,4 both ways, one set " +
            "at a time; each of the " + larger.Count + " larger mounts on set 3 blocks 0 and 2 only, on set 4 blocks 1 and 2 only; " +
            "left extended + right bay, right extended + left bay, both bays + pod and both extended sets are legal; no preset loads a blocked set");
    }

    // The AI's random loadout (WeaponManager.SelectAIAircraftWeapons) fills every station and ignores preclusion; the
    // plugin's postfix walks the stations in order and empties a station blocked by an earlier one, so sets 3 and 4 give way.
    private static void CheckAiFallback(Aircraft source, HardpointSet[] sets, WeaponMount pod, List<string> lines)
    {
        Require(HasPatch(AccessTools.Method(typeof(WeaponManager), nameof(WeaponManager.SelectAIAircraftWeapons)), "F117AiLoadoutPatch"),
            "the plugin's SelectAIAircraftWeapons postfix is not applied");
        var postfix = PatchMethod("F117AiLoadoutPatch", "Postfix");
        WeaponMount normal = Normal(sets);
        Action<Loadout, Loadout> expect = (input, expected) =>
        {
            string before = Keys(input);
            postfix.Invoke(null, new object[] { source.weaponManager, input });
            Require(Keys(input) == Keys(expected), "AI loadout " + before + " came back " + Keys(input) + ", expected " + Keys(expected));
        };
        foreach (WeaponMount large in Larger(sets))
        {
            expect(Make(normal, normal, pod, large, large), Make(normal, normal, pod, null, null));
            expect(Make(normal, null, null, large, large), Make(normal, null, null, null, large));
            expect(Make(null, normal, null, large, large), Make(null, normal, null, large, null));
            expect(Make(null, null, pod, large, large), Make(null, null, pod, null, null));
            expect(Make(null, null, null, large, large), Make(null, null, null, large, large));
        }
        lines.Add("PASS AI fallback (SelectAIAircraftWeapons postfix): an all-filled loadout keeps both bays and the pod and empties sets 3 " +
            "and 4; one bay keeps the other side's extended set; sets 3 and 4 alone are kept");
    }

    // Hand-made mission loadouts reach WeaponManager.LoadHardpointSet without the server's VetLoadout; the plugin's prefix
    // leaves a station that an earlier filled station blocks unspawned.
    private static void CheckSpawnGuard(Aircraft source, HardpointSet[] sets, WeaponMount pod, List<string> lines)
    {
        var prefix = PatchMethod("F117DisabledWeaponSpawnPatch", "Prefix");
        WeaponMount normal = Normal(sets), large = Larger(sets)[0];
        Loadout loadout = Make(normal, normal, pod, large, large);
        Rig rig = Spawn(source, "InactiveF117SpawnGuard", Make(null, null, null, null, null));
        AccessTools.Field(typeof(Aircraft), "loadout").SetValue(rig.Aircraft, loadout);
        foreach (int set in ExtendedSets)
        {
            HardpointSet extended = rig.Aircraft.weaponManager.hardpointSets[set];
            bool runOriginal = (bool)prefix.Invoke(null, new object[] { extended, loadout.mounts[set], rig.Aircraft });
            Require(!runOriginal && RoundsOn(rig, extended.hardpoints[0]) == 0,
                "a blocked set " + set + " in a hand-made loadout still spawned");
        }
        lines.Add("PASS spawn guard (LoadHardpointSet prefix): sets 3 and 4 behind filled bays and pod are left unspawned");
    }

    private sealed class Rig
    {
        internal Aircraft Aircraft;
        internal UnitPart[] Parts;
    }

    // A fresh inactive copy of the real prefab with the loadout spawned set by set, as WeaponManager.LoadHardpointSet does.
    private static Rig Spawn(Aircraft source, string name, Loadout loadout, Action<Rig> beforeSpawn = null)
    {
        var parent = new GameObject(name);
        parent.SetActive(false);
        var copy = UnityEngine.Object.Instantiate(source.gameObject, parent.transform);
        copy.transform.localPosition = Vector3.zero;
        copy.transform.localRotation = Quaternion.identity;
        var rig = new Rig { Aircraft = copy.GetComponent<Aircraft>(), Parts = copy.GetComponentsInChildren<UnitPart>(true) };
        Rigidbody standIn = null;
        foreach (var part in rig.Parts)
        {
            if (part.parentUnit == null) part.parentUnit = rig.Aircraft;
            // Hardpoint.ModifyMass skips a part without a body; an inactive copy may not have one yet.
            if (part.rb == null) part.rb = standIn ?? (standIn = FixtureBody.Create(name + "Body"));
        }
        // The shipped controller writes the stealth signature into aircraft.RCS once when it initializes. It is
        // initialized here, before any store, so every rig starts from the same signature and the RCS read after
        // the spawn holds only what the stores added through Hardpoint.ModifyRCS.
        var type = AccessTools.TypeByName("Blacknight2u.F117Nighthawk.F117RuntimeController");
        Require(type != null, "F117RuntimeController type not found");
        var controller = copy.GetComponent(type) ?? copy.AddComponent(type);
        AccessTools.Method(type, "Initialize").Invoke(controller, new object[] { rig.Aircraft });
        beforeSpawn?.Invoke(rig);
        HardpointSet[] sets = rig.Aircraft.weaponManager.hardpointSets;
        for (int i = 0; i < sets.Length; i++)
            if (!Empty(loadout.mounts[i]))
                sets[i].SpawnMounts(rig.Aircraft, loadout.mounts[i]);
        foreach (var station in rig.Aircraft.weaponStations) station.AccountAmmo();
        return rig;
    }
    private static float Mass(Rig rig) => rig.Parts.Sum(part => part.mass);
    private static Vector3 CentreOfMass(Rig rig)
    {
        Vector3 moment = Vector3.zero;
        Transform root = rig.Aircraft.transform;
        foreach (var part in rig.Parts)
            moment += part.mass * root.InverseTransformPoint((part.CenterOfMass != null ? part.CenterOfMass : part.transform).position);
        return moment / Mass(rig);
    }
    private static float Cost(Rig rig) => rig.Aircraft.weaponManager.GetCurrentValue(true);
    private static int Rounds(Rig rig) => rig.Aircraft.weaponStations.Sum(station => station.Ammo);
    private static int RoundsOn(Rig rig, Hardpoint hardpoint) => rig.Aircraft.weaponStations
        .SelectMany(station => station.Weapons).Where(w => w != null && HardpointOf(w) == hardpoint).Sum(w => w.ammo);
    private static bool Closed(Hardpoint hardpoint) => hardpoint.bayDoors.All(door => (float)OpenTimer.GetValue(door) <= 0f);

    // Checks each loaded set's hardpoint holds its full mount and the others nothing, then releases one store per
    // loaded hardpoint in turn: each release opens that hardpoint's bay doors while the other bay stays shut until its turn.
    private static void FullAndRelease(Rig rig, Loadout loadout, string label)
    {
        HardpointSet[] sets = rig.Aircraft.weaponManager.hardpointSets;
        var loaded = new List<Hardpoint>();
        for (int set = 0; set < StationCount; set++)
        {
            if (set == JammerSet) continue;
            Hardpoint hardpoint = sets[set].hardpoints[0];
            WeaponMount mount = loadout.mounts[set].WeaponMount;
            int expected = mount == null ? 0 : mount.ammo;
            Require(RoundsOn(rig, hardpoint) == expected, label + ": set " + set + " holds " + RoundsOn(rig, hardpoint) + " rounds, expected " + expected);
            if (mount != null) loaded.Add(hardpoint);
        }
        int before = Rounds(rig);
        Require(loaded.All(hardpoint => hardpoint.bayDoors != null && hardpoint.bayDoors.Length > 0 && hardpoint.bayDoors.All(door => door != null)),
            label + ": a loaded hardpoint lists no bay doors");
        Require(loaded.All(Closed), label + ": bay doors open before the release");
        for (int i = 0; i < loaded.Count; i++)
        {
            Hardpoint hardpoint = loaded[i];
            var station = rig.Aircraft.weaponStations.FirstOrDefault(s => s.Weapons.Any(w => w != null && HardpointOf(w) == hardpoint && w.ammo > 0));
            Require(station != null, label + ": no weapon station holds " + hardpoint.transform.name + "'s stores");
            var weapon = station.Weapons.First(w => w != null && HardpointOf(w) == hardpoint && w.ammo > 0);
            try
            {
                weapon.Fire(rig.Aircraft, null, Vector3.forward, station, default(GlobalPosition));
            }
            catch (Exception exception)
            {
                throw new Exception("Weapon stations: " + label + " release from " + hardpoint.transform.name + " threw: " + exception.Message, exception);
            }
            Require(hardpoint.bayDoors.All(door => door.enabled && (float)OpenTimer.GetValue(door) > 0f),
                label + ": release from " + hardpoint.transform.name + " did not open its bay doors");
            for (int next = i + 1; next < loaded.Count; next++)
                Require(Closed(loaded[next]), label + ": release from " + hardpoint.transform.name + " opened the other bay's doors");
        }
        foreach (var station in rig.Aircraft.weaponStations) station.AccountAmmo();
        Require(Rounds(rig) == before - loaded.Count, label + ": " + loaded.Count + " releases left " + Rounds(rig) + " of " + before + " rounds");
    }

    // Each extended preset spawns its mount full on both extended hardpoints and nothing on the bays or jammer; the
    // left and right releases each open only their own bay's doors (MountedMissile.Fire -> Hardpoint.SpringOpenBayDoors).
    private static void CheckExtendedRelease(Aircraft source, StandardLoadout[] presets, List<string> lines)
    {
        var names = new List<string>();
        for (int presetIndex = 0; presetIndex < presets.Length; presetIndex++)
        {
            if (!IsExtendedPreset(presets[presetIndex].loadout))
                continue;
            StandardLoadout preset = presets[presetIndex];
            Rig rig = Spawn(source, "InactiveF117ExtendedPreset" + presetIndex, preset.loadout);
            Require(Rounds(rig) == preset.loadout.mounts[LeftExtendedSet].WeaponMount.ammo * 2,
                "preset " + presetIndex + " (" + preset.Name + ") loaded " + Rounds(rig) + " rounds");
            FullAndRelease(rig, preset.loadout, "preset " + presetIndex + " (" + preset.Name + ")");
            names.Add(preset.Name);
        }
        lines.Add("PASS extended presets (" + string.Join(", ", names) + "): each extended set's rack full on its own bay socket, no " +
            "bay or jammer store; the left and right releases each open only their own bay's doors");
    }

    // Loadouts a player can build: left extended + right bay (jammer Empty), the mirror, and both bays + pod.
    private static void CheckMixedLoadouts(Aircraft source, HardpointSet[] sets, WeaponMount pod, List<string> lines)
    {
        WeaponMount normal = Normal(sets), large = Larger(sets)[0];
        var cases = new[]
        {
            new { Name = "left extended + right bay", Loadout = Make(null, normal, null, large, null) },
            new { Name = "right extended + left bay", Loadout = Make(normal, null, null, null, large) },
            new { Name = "both bays + jammer", Loadout = Make(normal, normal, pod, null, null) },
        };
        foreach (var item in cases)
        {
            for (int set = 0; set < StationCount; set++)
                Require(Empty(item.Loadout.mounts[set]) || !sets[set].BlockedByOtherHardpoint(item.Loadout),
                    item.Name + ": set " + set + " is blocked");
            Rig rig = Spawn(source, "InactiveF117Mixed", item.Loadout);
            FullAndRelease(rig, item.Loadout, item.Name);
        }
        lines.Add("PASS mixed loadouts (" + large.jsonKey + " / " + normal.jsonKey + "): " + string.Join(", ", cases.Select(c => c.Name)) +
            " spawn unblocked, each rack full on its own hardpoint; each release opens only its own bay's doors");
    }

    // Internal stores add no RCS: the bay preset 0 and every extended preset read the same as nothing loaded.
    private static void CheckInternalRcs(Aircraft source, StandardLoadout[] presets, List<string> lines)
    {
        float clean = Spawn(source, "InactiveF117RcsClean", new Loadout(presets[0].loadout.mounts.Select(_ => Loadout.Mount.Empty).ToList())).Aircraft.RCS;
        float bays = Spawn(source, "InactiveF117RcsBays", presets[0].loadout).Aircraft.RCS;
        Require(Mathf.Abs(bays - clean) < 1e-7f, "RCS clean=" + clean.ToString("R") + " preset 0=" + bays.ToString("R"));
        int checkedCount = 0;
        for (int i = 0; i < presets.Length; i++)
        {
            if (!IsExtendedPreset(presets[i].loadout))
                continue;
            float rcs = Spawn(source, "InactiveF117RcsExtended" + i, presets[i].loadout).Aircraft.RCS;
            Require(Mathf.Abs(rcs - clean) < 1e-7f, "RCS clean=" + clean.ToString("R") + " " + presets[i].Name + "=" + rcs.ToString("R"));
            checkedCount++;
        }
        // Info only (no PASS prefix): a bay preset whose mounts carry their own RCS, when the pack is present.
        for (int i = 0; i < presets.Length; i++)
            if (presets[i].Name == "4× Jester — Laser Strike")
                lines.Add("INFO bay RCS " + presets[i].Name + "=" +
                    Spawn(source, "InactiveF117RcsBayInfo", presets[i].loadout).Aircraft.RCS.ToString("R") + " clean=" + clean.ToString("R"));
        lines.Add("PASS internal RCS: preset 0 and all " + checkedCount + " extended presets = nothing loaded, " + clean.ToString("R"));
    }

    // With the pod the aircraft is today's: same parts mass, centre of mass and loadout cost as the stock pod on the
    // uncarved (10,250 kg) central structure. With the pod set Empty it is 136 kg lighter and 0.75 cheaper.
    private static void CheckMassAndCost(Aircraft source, Loadout defaultLoadout, WeaponMount pod, List<string> lines)
    {
        Require(Encyclopedia.WeaponLookup.TryGetValue(StockPodKey, out WeaponMount stockPod) && stockPod != null, StockPodKey + " missing");
        AeroPart central = source.GetComponent<AeroPart>();
        Require(central != null, "no central AeroPart on the aircraft root");
        float dryParts = source.GetComponentsInChildren<UnitPart>(true).Sum(part => part.mass);
        Require(Mathf.Abs(central.mass - (TodayCentralMass - PodMass)) < 0.01f && Mathf.Abs(dryParts - (TodayDryMass - PodMass)) < 0.01f,
            "airframe is central " + central.mass + " kg / parts " + dryParts + " kg, expected " + (TodayCentralMass - PodMass) + " / " + (TodayDryMass - PodMass));

        Func<WeaponMount, Loadout> withPod = mount =>
        {
            var mounts = defaultLoadout.mounts.ToList();
            mounts[JammerSet] = mount == null ? Loadout.Mount.Empty : new Loadout.Mount(mount);
            return new Loadout(mounts);
        };
        Rig loaded = Spawn(source, "InactiveF117PodLoaded", withPod(pod));
        // Today: the stock pod (0 kg) on the uncarved central structure.
        Rig today = Spawn(source, "InactiveF117Today", withPod(stockPod),
            rig => rig.Parts.First(part => part.gameObject == rig.Aircraft.gameObject).mass += PodMass);
        Rig without = Spawn(source, "InactiveF117PodEmpty", withPod(null));
        // The bay stores also sit on the central part, so compare it with today's and with the pod-less rig.
        float centralLoaded = loaded.Aircraft.GetComponent<AeroPart>().mass, centralToday = today.Aircraft.GetComponent<AeroPart>().mass,
            centralWithout = without.Aircraft.GetComponent<AeroPart>().mass;
        Require(Mathf.Abs(centralLoaded - centralToday) < 0.01f && Mathf.Abs((centralLoaded - centralWithout) - PodMass) < 0.01f,
            "pod loaded: central part " + centralLoaded + " kg, today " + centralToday + " kg, pod Empty " + centralWithout + " kg");
        float mLoaded = Mass(loaded), mToday = Mass(today), mWithout = Mass(without);
        Vector3 cLoaded = CentreOfMass(loaded), cToday = CentreOfMass(today);
        float kLoaded = Cost(loaded), kToday = Cost(today), kWithout = Cost(without);
        Require(Mathf.Abs(mLoaded - mToday) < 0.01f, "pod loaded mass " + mLoaded + " kg, today " + mToday + " kg");
        Require(Vector3.Distance(cLoaded, cToday) < 1e-4f, "pod loaded centre of mass " + cLoaded.ToString("F5") + ", today " + cToday.ToString("F5"));
        Require(Mathf.Abs(kLoaded - kToday) < 1e-4f, "pod loaded cost " + kLoaded.ToString("R") + ", today " + kToday.ToString("R"));
        lines.Add("PASS jammer pod loaded = today: parts mass " + mLoaded.ToString("F1") + " kg, centre of mass " + cLoaded.ToString("F4") +
            ", loadout cost " + kLoaded.ToString("F2") + " (central structure 10250 kg, airframe 13244 + pod 136 = 13380 kg)");
        Require(Mathf.Abs((mLoaded - mWithout) - PodMass) < 0.01f, "pod Empty is " + (mLoaded - mWithout) + " kg lighter, expected 136");
        Require(Mathf.Abs((kLoaded - kWithout) - PodCost) < 1e-4f, "pod Empty is " + (kLoaded - kWithout).ToString("R") + " cheaper, expected 0.75");
        lines.Add("PASS jammer pod Empty: 136 kg lighter (" + mWithout.ToString("F1") + " kg) and 0.75 cheaper (" + kWithout.ToString("F2") + ")");
    }
}
