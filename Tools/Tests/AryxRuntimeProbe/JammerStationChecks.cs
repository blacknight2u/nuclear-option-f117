using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

// Four weapon stations: 0 left bay, 1 right bay, 2 internal jammer (the F-117's own F117_JammingPod),
// 3 "Dense Bays (no jammer)". Sets 0-2 and set 3 block each other. Presets 0-18 carry the pod,
// presets 19-20 are the dense no-jammer loads. The central airframe is 136 kg lighter, so the pod puts
// back exactly today's mass. Every loadout is spawned with the game's own HardpointSet.SpawnMounts on a
// fresh inactive copy of the real prefab; nothing is networked and no projectile is spawned.
internal static class JammerStationChecks
{
    internal const string PodKey = "F117_JammingPod";
    private const string StockPodKey = "JammingPod1";
    private const int JammerSet = 2, DenseSet = 3, JammerPresetCount = 19, DensePresetCount = 2;
    private const float PodMass = 136f, PodCost = 0.75f;
    // Today's (no-change) values: the delivered aircraft is 13,380 kg with a 10,250 kg central structure.
    private const float TodayDryMass = 13380f, TodayCentralMass = 10250f;
    private static readonly System.Reflection.FieldInfo OpenTimer = AccessTools.Field(typeof(BayDoor), "openTimer");
    private static readonly System.Reflection.FieldInfo WeaponHardpoint = AccessTools.Field(typeof(Weapon), "hardpoint");
    private static Hardpoint HardpointOf(Weapon weapon) => (Hardpoint)WeaponHardpoint.GetValue(weapon);
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception("Jammer/dense stations: " + message);
    }
    private static bool Empty(Loadout.Mount mount) => mount.WeaponMount == null;

    internal static void Run(Aircraft source, AircraftParameters parameters, List<string> lines)
    {
        HardpointSet[] sets = source.weaponManager.hardpointSets;
        Require(sets.Length == 4, "expected 4 hardpoint sets, found " + sets.Length);
        Require(Encyclopedia.WeaponLookup.TryGetValue(PodKey, out WeaponMount pod) && pod != null, PodKey + " is not registered");
        StandardLoadout[] presets = parameters.StandardLoadouts;
        CheckJammerStation(sets, parameters, presets, pod, lines);
        CheckBlocking(sets, parameters, presets, lines);
        StandardLoadout dense500 = presets[JammerPresetCount], dense125 = presets[JammerPresetCount + 1];
        CheckDenseRelease(source, dense500.loadout, 4, dense125.loadout, 12, lines);
        CheckInternalRcs(source, presets, lines);
        CheckMassAndCost(source, parameters.DefaultPlayerLoadout, pod, lines);
    }

    // Station 2 offers [Empty, F117_JammingPod]; the default loadout and presets 0-18 preselect the pod.
    private static void CheckJammerStation(HardpointSet[] sets, AircraftParameters parameters, StandardLoadout[] presets,
        WeaponMount pod, List<string> lines)
    {
        var options = sets[JammerSet].weaponOptions;
        Require(options.Count == 2 && options[0] == null && options[1] == pod,
            "set 2 options are not [Empty, " + PodKey + "]: " + string.Join(",", options.Select(m => m == null ? "Empty" : m.jsonKey)));
        Require(sets.Count(set => set.weaponOptions.Contains(pod)) == 1, "the pod is offered on more than one station");
        Require(sets.All(set => set.weaponOptions.All(m => m == null || m.jsonKey != StockPodKey)), "a station still offers the stock " + StockPodKey);
        Require(Mathf.Approximately(pod.emptyMass, PodMass) && Mathf.Approximately(pod.emptyCost, PodCost) &&
            pod.emptyDrag == 0f && pod.emptyRCS == 0f,
            "pod values mass=" + pod.emptyMass + " cost=" + pod.emptyCost + " drag=" + pod.emptyDrag + " RCS=" + pod.emptyRCS);
        Require(parameters.DefaultPlayerLoadout.mounts[JammerSet].WeaponMount == pod && Empty(parameters.DefaultPlayerLoadout.mounts[DenseSet]),
            "default loadout does not preselect the pod with set 3 Empty");
        for (int i = 0; i < presets.Length; i++)
        {
            var mounts = presets[i].loadout.mounts;
            bool dense = i >= JammerPresetCount && i < JammerPresetCount + DensePresetCount;
            if (dense)
                Require(Empty(mounts[0]) && Empty(mounts[1]) && Empty(mounts[JammerSet]) && !Empty(mounts[DenseSet]) &&
                    sets[DenseSet].weaponOptions.Contains(mounts[DenseSet].WeaponMount),
                    "no-jammer preset " + i + " (" + presets[i].Name + ") is not sets 0-2 Empty + a dense load");
            else
                Require(mounts[JammerSet].WeaponMount == pod && Empty(mounts[DenseSet]),
                    "preset " + i + " (" + presets[i].Name + ") lost its preselected pod or loads set 3");
        }
        lines.Add("PASS jammer station: set 2 options [Empty, " + PodKey + "] (136 kg, cost 0.75, drag 0, RCS 0); preselected in the default " +
            "loadout and every preset but 19-20; presets 19-20 leave sets 0-2 Empty and load set 3; no stock " + StockPodKey);
    }

    // The game's own rule: HardpointSet.BlockedByOtherHardpoint (hangar WeaponSelector and WeaponChecker use it).
    private static void CheckBlocking(HardpointSet[] sets, AircraftParameters parameters, StandardLoadout[] presets, List<string> lines)
    {
        Func<int, Loadout> only = index =>
        {
            var mounts = Enumerable.Range(0, sets.Length).Select(_ => Loadout.Mount.Empty).ToList();
            mounts[index] = new Loadout.Mount(sets[index].weaponOptions.First(m => m != null));
            return new Loadout(mounts);
        };
        var empty = new Loadout(Enumerable.Range(0, sets.Length).Select(_ => Loadout.Mount.Empty).ToList());
        for (int set = 0; set < sets.Length; set++)
            Require(!sets[set].BlockedByOtherHardpoint(empty), "set " + set + " is blocked by an empty loadout");
        for (int loaded = 0; loaded < JammerSet + 1; loaded++)
        {
            Loadout one = only(loaded);
            Require(sets[DenseSet].BlockedByOtherHardpoint(one), "set " + loaded + " loaded does not block set 3");
            for (int other = 0; other <= JammerSet; other++)
                Require(!sets[other].BlockedByOtherHardpoint(one), "set " + loaded + " loaded blocks set " + other);
        }
        Loadout denseOnly = only(DenseSet);
        for (int set = 0; set <= JammerSet; set++)
            Require(sets[set].BlockedByOtherHardpoint(denseOnly), "set 3 loaded does not block set " + set);
        Require(!sets[DenseSet].BlockedByOtherHardpoint(denseOnly), "set 3 blocks itself");
        foreach (var loadout in presets.Select(p => p.loadout).Concat(new[] { parameters.DefaultPlayerLoadout }))
            for (int set = 0; set < sets.Length; set++)
                Require(Empty(loadout.mounts[set]) || !sets[set].BlockedByOtherHardpoint(loadout),
                    "a preset loads set " + set + " while another loaded set blocks it");
        lines.Add("PASS station blocking (HardpointSet.BlockedByOtherHardpoint): any of sets 0-2 loaded blocks set 3, set 3 loaded blocks " +
            "sets 0-2, neither blocks its own side; no preset loads a blocked set");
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

    // Presets 19 (4x GPO-500) and 20 (12x PAB-125): the stores spawn on set 3's two hardpoints, one release per
    // hardpoint takes one round off and opens that bay's doors (MountedMissile.Fire -> Hardpoint.SpringOpenBayDoors).
    private static void CheckDenseRelease(Aircraft source, Loadout gpo, int gpoRounds, Loadout pab, int pabRounds, List<string> lines)
    {
        foreach (var load in new[] { Tuple.Create(gpo, gpoRounds, "19"), Tuple.Create(pab, pabRounds, "20") })
        {
            Rig rig = Spawn(source, "InactiveF117DensePreset" + load.Item3, load.Item1);
            HardpointSet dense = rig.Aircraft.weaponManager.hardpointSets[DenseSet];
            Require(dense.hardpoints.Count == 2, "set 3 has " + dense.hardpoints.Count + " hardpoints");
            int before = Rounds(rig);
            Require(before == load.Item2, "preset " + load.Item3 + " loaded " + before + " rounds, expected " + load.Item2);
            foreach (var hardpoint in dense.hardpoints)
            {
                Require(hardpoint.bayDoors != null && hardpoint.bayDoors.Length > 0 && hardpoint.bayDoors.All(door => door != null),
                    "a dense hardpoint lists no bay doors");
                Require(hardpoint.bayDoors.All(door => (float)OpenTimer.GetValue(door) <= 0f), "bay doors open before the release");
                var station = rig.Aircraft.weaponStations.First(s => s.Weapons.Any(w => w != null && HardpointOf(w) == hardpoint));
                var weapon = station.Weapons.First(w => w != null && HardpointOf(w) == hardpoint && w.ammo > 0);
                weapon.Fire(rig.Aircraft, null, Vector3.forward, station, default(GlobalPosition));
                Require(hardpoint.bayDoors.All(door => door.enabled && (float)OpenTimer.GetValue(door) > 0f),
                    "release from " + hardpoint.transform.name + " did not open its bay doors");
            }
            foreach (var station in rig.Aircraft.weaponStations) station.AccountAmmo();
            Require(Rounds(rig) == before - 2, "two releases left " + Rounds(rig) + " of " + before + " rounds");
        }
        lines.Add("PASS dense presets: 19 loads " + gpoRounds + " and 20 loads " + pabRounds + " stores on set 3's two bay hardpoints; " +
            "one release per bay takes the count down by 2 and opens both bays' doors");
    }

    // Internal stores add no RCS: the dense set loaded reads the same as the bays (and the pod) loaded.
    private static void CheckInternalRcs(Aircraft source, StandardLoadout[] presets, List<string> lines)
    {
        float clean = Spawn(source, "InactiveF117RcsClean", new Loadout(presets[0].loadout.mounts.Select(_ => Loadout.Mount.Empty).ToList())).Aircraft.RCS;
        float bays500 = Spawn(source, "InactiveF117RcsBays500", presets[4].loadout).Aircraft.RCS;   // 2x GPO-500 + pod
        float bays125 = Spawn(source, "InactiveF117RcsBays125", presets[0].loadout).Aircraft.RCS;   // 8x PAB-125 + pod
        float dense500 = Spawn(source, "InactiveF117RcsDense500", presets[JammerPresetCount].loadout).Aircraft.RCS;
        float dense125 = Spawn(source, "InactiveF117RcsDense125", presets[JammerPresetCount + 1].loadout).Aircraft.RCS;
        Require(Mathf.Abs(dense500 - bays500) < 1e-7f && Mathf.Abs(dense125 - bays125) < 1e-7f &&
            Mathf.Abs(bays500 - clean) < 1e-7f && Mathf.Abs(bays125 - clean) < 1e-7f,
            "RCS clean=" + clean.ToString("R") + " bays500=" + bays500.ToString("R") + " dense500=" + dense500.ToString("R") +
            " bays125=" + bays125.ToString("R") + " dense125=" + dense125.ToString("R"));
        // What the same stores would add on an external station (mount RCS per hardpoint), for the record.
        HardpointSet[] sets = source.weaponManager.hardpointSets;
        Func<Loadout, float> external = loadout => Enumerable.Range(0, sets.Length).Where(i => !Empty(loadout.mounts[i]))
            .Sum(i => sets[i].hardpoints.Count * loadout.mounts[i].WeaponMount.RCS);
        lines.Add("PASS internal RCS: set 3 loaded (presets 19, 20) = bays loaded (presets 4, 0) = nothing loaded, " + clean.ToString("R") +
            " (stores hidden: external would add " + external(presets[JammerPresetCount].loadout).ToString("0.####") + " / " +
            external(presets[JammerPresetCount + 1].loadout).ToString("0.####") + ")");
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
