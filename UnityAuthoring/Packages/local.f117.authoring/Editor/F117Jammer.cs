using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using static F117AuthoringUtil;

// The F-117's radar jammer is its own weapon mount, F117_JammingPod: a WeaponMount asset in the mod
// folder (written by CreateMount on every build) whose prefab and weapon info are the game's Radar
// Jamming Pod (JammingPod1: a JammingPod weapon, 13-unit draw, "JAMMER POD"). The Mod Builder adds
// it to OpAddToEncyclopedia and patches its prefab and info to the game's objects, so the game
// itself handles the loadout, the hangar, the network, the AI and the weapon display:
//   - the player selects it as a weapon, designates a radar and holds fire (JammingPod.Fire);
//   - it draws 13 units from the aircraft's PowerSupply (the 60 kJ bus ConfigureRuntimeSystems
//     builds) and jams one tracked radar out to 50 km (rangeFalloff reaches 0 at 80 km);
//   - it is a loadout item like the bay stores: preselected in the player default and the 19 bay
//     presets (F117GameData035.ConfigureLoadout), offered in the hangar as Empty or the pod, and
//     counted in the loadout cost (emptyCost 0.75, millions).
//   - it weighs 136 kg (emptyMass; 300 lb, an AN/ALQ-135-class internal jammer). Those 136 kg are
//     carved out of the central structure (F117AircraftAssembler.CentralAirframeMass) and the pod's
//     hardpoint puts them back on the same part, so with the pod the aircraft weighs and balances
//     exactly as it always did; set to Empty it is 136 kg lighter.
//   - it is internal: drag, emptyDrag, RCS and emptyRCS are all 0 on the mount itself.
//   - the reason to remove it: sets 3 and 4, "Left/Right Weapon Bay Extended", load one bay each
//     with a larger pack. Each precludes its own bay and the jammer, and they preclude it back, so
//     the game greys the blocked side in the hangar and editor and the server empties it. The
//     extended presets load only sets 3 and 4, so the AI still has valid presets when a faction
//     restricts F117_JammingPod (Loadout.AllowedByHQ, by asset name).
//
// The pod model is an external store (a 4.1 m capsule hanging 0.37 m below its socket). The socket
// sits at the aircraft origin inside the central body's collision box and is scaled to 1/1000, so
// the stock prefab is instantiated unchanged but measures about 4 mm: it cannot be seen from any
// view and its collision capsule cannot catch a bullet. Scale does not change the jamming: the pod
// aims and traces from its transmitter's position, which is still the socket point.
// There is no RadarJammer countermeasure on the F-117.
internal static class F117Jammer
{
    // jsonKey and asset name of the F-117's own mount. Faction restrictions use the asset name.
    internal const string MountKey = "F117_JammingPod";
    internal const string MountPath = F117Blueprinter.GeneratedRoot + "/" + MountKey + ".asset";
    // The game mount whose prefab and WeaponInfo the F-117's mount uses.
    internal const string StockMount = "JammingPod1";
    // Shown in the hangar dropdown (WeaponMount.mountName).
    internal const string MountName = "Internal Jamming Pod";
    internal const float MountCost = 0.75f;
    // Shown in the hangar and mission editor as the station's label (WeaponSelector.hardpointName).
    internal const string StationName = "Internal Jammer";
    // The pod's hidden socket. Nothing outside the builder matches it: the pod adds no drag and no
    // RCS because its own mount's values are 0 (MountProblems fails the build otherwise).
    internal const string SocketName = "F117_JammerSocket";
    // Third set, as in every published version: saved hangar loadouts and mission loadouts are
    // stored by set index.
    internal const int StationIndex = 2;
    internal const int HardpointSetCount = 5;
    // Sets 3 and 4: the left and right bay with the larger extended mounts, on the bay's own
    // socket, doors and diagram slot. Listed after the jammer so sets 0-2 keep their saved meaning.
    internal const int LeftExtendedIndex = 3;
    internal const int RightExtendedIndex = 4;
    internal static readonly string[] BayNames = { "Left Weapon Bay", "Right Weapon Bay" };
    internal static readonly string[] ExtendedNames = { "Left Weapon Bay Extended", "Right Weapon Bay Extended" };
    // precludingHardpointSets per set. The game greys only the set that lists a loaded one
    // (HardpointSet.BlockedByOtherHardpoint), so every pair is listed both ways.
    internal static readonly int[][] Preclusions =
    {
        new[] { LeftExtendedIndex },
        new[] { RightExtendedIndex },
        new[] { LeftExtendedIndex, RightExtendedIndex },
        new[] { 0, StationIndex },
        new[] { 1, StationIndex }
    };
    // The extended set of bay 0 or 1.
    internal static int ExtendedIndex(int bay) => bay == 0 ? LeftExtendedIndex : RightExtendedIndex;
    // Hardpoint.HardpointIndex -1 keeps the station off the cockpit station diagram (PylonIndicator).
    // Only WeaponManager.RegisterWeapon and PylonIndicator read it.
    internal const int HardpointIndex = -1;
    internal const float SocketScale = 0.001f;
    // JammingPod1's JammingPod.power. PowerSupply.maxPower must cover it for the full jamming power.
    internal const float PodPower = 13f;
    // The pod prefab's longest extent (CapsuleCollider height 4.08 m plus its 0.37 m hang).
    private const float PodExtent = 4.5f;

    // The F-117's own mount, written by CreateMount earlier in the same build.
    internal static UnityEngine.Object Mount()
    {
        UnityEngine.Object mount = AssetDatabase.LoadMainAssetAtPath(MountPath);
        if (mount == null || mount.GetType().Name != "WeaponMount")
            throw new InvalidOperationException("The F-117 jamming pod mount " + MountPath +
                " does not exist; F117Jammer.CreateMount must run first.");
        return mount;
    }

    // Writes the F-117's own WeaponMount into the generated folder (F117Builder.Build deletes and
    // recreates that folder, then calls this before the aircraft is assembled). Every serialized
    // field is written explicitly; the flags the F-117 does not change are JammingPod1's own values
    // (game data: colorable 1, sortWeapons 1, GearSafety 0, GroundSafety 0, all others 0).
    internal static UnityEngine.Object CreateMount()
    {
        UnityEngine.Object prefab = F117Blueprinter.GameAsset(StockMount, "GameObject");
        UnityEngine.Object info = F117Blueprinter.GameAsset(StockMount, "WeaponInfo");
        if (AssetDatabase.LoadMainAssetAtPath(MountPath) != null)
            AssetDatabase.DeleteAsset(MountPath);
        ScriptableObject mount = ScriptableObject.CreateInstance(FindType("WeaponMount"));
        mount.name = MountKey;
        SerializedObject data = new SerializedObject(mount);
        Set(data, "prefab", prefab);
        SetString(data, "jsonKey", MountKey);
        Set(data, "info", info);
        SetString(data, "mountName", MountName);
        SetString(data, "description", string.Empty);
        Set(data, "ammo", 1);
        foreach (string flag in new[]
                 {
                     "turret", "missileBay", "radar", "tailHook", "slingloadHook", "countermeasure",
                     "Cargo", "Troops", "GearSafety", "GroundSafety", "GunAmmo",
                     "disabled", "isEventContent", "dontAutomaticallyAddToEncyclopedia"
                 })
            Set(data, flag, false);
        Set(data, "colorable", true);
        Set(data, "sortWeapons", true);
        Set(data, "emptyCost", MountCost);
        Set(data, "emptyMass", F117AircraftAssembler.JammerPodMass);
        Set(data, "mass", F117AircraftAssembler.JammerPodMass);
        // Internal: no drag and no radar return from the mount (Hardpoint reads the empty values).
        Set(data, "drag", 0f);
        Set(data, "emptyDrag", 0f);
        Set(data, "RCS", 0f);
        Set(data, "emptyRCS", 0f);
        data.ApplyModifiedPropertiesWithoutUndo();
        AssetDatabase.CreateAsset(mount, MountPath);
        AssetDatabase.SaveAssets();
        UnityEngine.Object created = Mount();
        string[] problems = MountProblems(created).ToArray();
        if (problems.Length > 0)
            throw new InvalidOperationException("The F-117 jamming pod mount is wrong: " + string.Join("; ", problems));
        return created;
    }

    // The entry point, called at the end of F117AircraftAssembler.ConfigureWeapons, after the two
    // bay sets are written. hardpointSets is already HardpointSetCount long there; growing the
    // array copied another set into this element, so every field is written explicitly.
    internal static void ConfigureStation(GameObject root, GameObject visual, Component manager, Component centralPart)
    {
        if (root == null || visual == null || manager == null || centralPart == null)
            throw new InvalidOperationException("The jammer station needs the aircraft root, model, WeaponManager and central part.");
        if (FindDeep(visual.transform, SocketName) != null)
            throw new InvalidOperationException("The F-117 model already has a " + SocketName + ".");

        Transform socket = Child(visual.transform, SocketName, Vector3.zero).transform;
        socket.SetPositionAndRotation(root.transform.position, root.transform.rotation);
        socket.localScale = Vector3.one * SocketScale;

        SerializedObject data = new SerializedObject(manager);
        SerializedProperty sets = Require(data, "hardpointSets");
        if (sets.arraySize != HardpointSetCount)
            throw new InvalidOperationException("The F-117 WeaponManager has " + sets.arraySize +
                " hardpoint sets; the jammer station needs " + HardpointSetCount + ".");
        SerializedProperty set = sets.GetArrayElementAtIndex(StationIndex);
        SetString(set, "name", StationName);
        SetString(set, "SymmetryName", string.Empty);
        Set(set, "SymmetryWithPrev", false);
        SerializedProperty preclusions = Require(set, "precludingHardpointSets");
        int[] precluded = Preclusions[StationIndex];
        preclusions.arraySize = precluded.Length;
        for (int index = 0; index < precluded.Length; index++)
            preclusions.GetArrayElementAtIndex(index).intValue = precluded[index];
        // Empty first, as in every stock option list (SavedWeaponMount searches from index 1).
        SerializedProperty options = Require(set, "weaponOptions");
        options.arraySize = 2;
        options.GetArrayElementAtIndex(0).objectReferenceValue = null;
        options.GetArrayElementAtIndex(1).objectReferenceValue = Mount();
        Set(set, "dimensions", Vector3.zero);
        Set(set, "massLimit", 0f);

        SerializedProperty hardpoints = Require(set, "hardpoints");
        hardpoints.arraySize = 1;
        SerializedProperty hardpoint = hardpoints.GetArrayElementAtIndex(0);
        Set(hardpoint, "transform", socket);
        Set(hardpoint, "part", centralPart);
        // No doors: nothing opens for the jammer, and the plugin's weapon-bay stealth model counts
        // exactly the two door groups the bay hardpoints list.
        Size(hardpoint, "bayDoors", 0);
        Set(hardpoint, "doorOpenDuration", 0f);
        Set(hardpoint, "editorCameraPoint", null);
        Size(hardpoint, "pylonOptions", 0);
        Set(hardpoint, "Pylon", null);
        Set(hardpoint, "Plug", null);
        Size(hardpoint, "BuiltInWeapons", 0);
        Size(hardpoint, "BuiltInTurrets", 0);
        Set(hardpoint, "HardpointIndex", HardpointIndex);
        data.ApplyModifiedPropertiesWithoutUndo();
    }

    internal static IEnumerable<string> Problems(GameObject prefab)
    {
        Component manager = FindComponent(prefab, "WeaponManager");
        Component centralPart = prefab.GetComponent(FindRuntimeType("AeroPart"));
        if (manager == null || centralPart == null)
        {
            yield return "the prefab has no WeaponManager or central AeroPart";
            yield break;
        }
        if (FindComponents(prefab, "RadarJammer").Length != 0)
            yield return "the prefab carries a RadarJammer countermeasure; the jammer is the " + MountKey + " weapon";
        if (FindComponents(prefab, "JammingPod").Length != 0)
            yield return "a JammingPod is built into the prefab; the game spawns it from the loadout";

        SerializedProperty sets = Require(new SerializedObject(manager), "hardpointSets");
        if (sets.arraySize != HardpointSetCount)
        {
            yield return "WeaponManager has " + sets.arraySize + " hardpoint sets, expected " + HardpointSetCount;
            yield break;
        }
        for (int bay = 0; bay < 2; bay++)
            foreach (string problem in ExtendedStationProblems(sets, bay, centralPart))
                yield return problem;
        for (int blocker = 0; blocker < Preclusions.Length; blocker++)
            foreach (int blocked in Preclusions[blocker])
                if (!Preclusions[blocked].Contains(blocker))
                    yield return "hardpoint set " + blocker + " precludes set " + blocked + " but not the other way round";
        for (int other = 0; other < sets.arraySize; other++)
        {
            int[] expected = Preclusions[other];
            if (!SamePreclusions(Require(sets.GetArrayElementAtIndex(other), "precludingHardpointSets"), expected))
                yield return "hardpoint set " + other + " does not preclude exactly [" + string.Join(",", expected) + "]";
            if (other == StationIndex)
                continue;
            SerializedProperty otherOptions = Require(sets.GetArrayElementAtIndex(other), "weaponOptions");
            for (int option = 0; option < otherOptions.arraySize; option++)
                if (IsPod(otherOptions.GetArrayElementAtIndex(option).objectReferenceValue))
                    yield return "hardpoint set " + other + " offers a jamming pod; only the jammer station may (" + MountKey + ")";
        }

        SerializedProperty set = sets.GetArrayElementAtIndex(StationIndex);
        if (Require(set, "name").stringValue != StationName)
            yield return "hardpoint set " + StationIndex + " is '" + Require(set, "name").stringValue + "', expected '" + StationName + "'";
        if (Require(set, "SymmetryWithPrev").boolValue)
            yield return "the jammer station is linked to the previous station";
        SerializedProperty options = Require(set, "weaponOptions");
        if (options.arraySize != 2 || options.GetArrayElementAtIndex(0).objectReferenceValue != null ||
            !IsPod(options.GetArrayElementAtIndex(1).objectReferenceValue))
            yield return "the jammer station must offer exactly Empty then the F-117's own " + MountKey + " WeaponMount";
        foreach (string problem in MountProblems(AssetDatabase.LoadMainAssetAtPath(MountPath)))
            yield return problem;

        SerializedProperty hardpoints = Require(set, "hardpoints");
        if (hardpoints.arraySize != 1)
        {
            yield return "the jammer station has " + hardpoints.arraySize + " hardpoints, expected 1";
            yield break;
        }
        SerializedProperty hardpoint = hardpoints.GetArrayElementAtIndex(0);
        if (Require(hardpoint, "part").objectReferenceValue != centralPart)
            yield return "the jammer hardpoint is not on the central AeroPart";
        if (Require(hardpoint, "bayDoors").arraySize != 0)
            yield return "the jammer hardpoint lists bay doors (the stealth model counts door groups as bays)";
        if (Require(hardpoint, "BuiltInWeapons").arraySize != 0 || Require(hardpoint, "BuiltInTurrets").arraySize != 0 ||
            Require(hardpoint, "pylonOptions").arraySize != 0 ||
            Require(hardpoint, "Pylon").objectReferenceValue != null || Require(hardpoint, "Plug").objectReferenceValue != null)
            yield return "the jammer hardpoint carries built-in weapons, turrets or pylon geometry";
        if (Require(hardpoint, "HardpointIndex").intValue != HardpointIndex)
            yield return "the jammer hardpoint has HardpointIndex " + Require(hardpoint, "HardpointIndex").intValue +
                         ", expected " + HardpointIndex;

        Transform socket = Require(hardpoint, "transform").objectReferenceValue as Transform;
        if (socket == null || socket.name != SocketName)
        {
            yield return "the jammer hardpoint socket is not " + SocketName;
            yield break;
        }
        Vector3 scale = socket.lossyScale;
        if (Mathf.Abs(scale.x - scale.y) > 1e-6f || Mathf.Abs(scale.y - scale.z) > 1e-6f ||
            scale.x <= 0f || scale.x * PodExtent > 0.01f)
            yield return "the jammer socket's scale " + scale.ToString("G4") + " does not shrink the pod to under 1 cm";
        if (Quaternion.Angle(socket.rotation, prefab.transform.rotation) > 0.01f)
            yield return "the jammer socket is not aligned with the aircraft";
        bool enclosed = centralPart.GetComponents<BoxCollider>().Any(box =>
        {
            Vector3 local = box.transform.InverseTransformPoint(socket.position) - box.center;
            Vector3 half = box.size * 0.5f;
            return Mathf.Abs(local.x) < half.x && Mathf.Abs(local.y) < half.y && Mathf.Abs(local.z) < half.z;
        });
        if (!enclosed)
            yield return "the jammer socket is outside the central body's collision boxes";

        Component power = FindComponent(prefab, "PowerSupply");
        if (power == null || Require(new SerializedObject(power), "maxPower").floatValue < PodPower)
            yield return "PowerSupply.maxPower is below the pod's " + PodPower + "-unit draw";
        Component aircraft = prefab.GetComponent(FindRuntimeType("Aircraft"));
        if (aircraft == null || power == null ||
            Require(new SerializedObject(aircraft), "powerSupply").objectReferenceValue != power)
            yield return "Aircraft.powerSupply is not the aircraft's PowerSupply (JammingPod draws from it)";
    }

    // An extended set: one hardpoint on its bay's socket, opening the bay's full door list (main
    // door, rod and actuator nodes, copied by F117Hinges.Apply), on the central part, in the bay's
    // station-diagram slot (the two sets never load together). Its options are Empty and then the
    // extended mounts, each listed once and none of them a normal bay option.
    private static IEnumerable<string> ExtendedStationProblems(SerializedProperty sets, int bay, Component centralPart)
    {
        int index = ExtendedIndex(bay);
        SerializedProperty set = sets.GetArrayElementAtIndex(index);
        if (Require(set, "name").stringValue != ExtendedNames[bay])
            yield return "hardpoint set " + index + " is '" + Require(set, "name").stringValue + "', expected '" +
                         ExtendedNames[bay] + "'";
        if (Require(set, "SymmetryWithPrev").boolValue)
            yield return "hardpoint set " + index + " is linked to the previous station";
        SerializedProperty options = Require(set, "weaponOptions");
        UnityEngine.Object[] extended = Enumerable.Range(0, options.arraySize)
            .Select(option => options.GetArrayElementAtIndex(option).objectReferenceValue).ToArray();
        if (extended.Length != F117Builder.ExtendedOptionCount || extended.Length == 0 || extended[0] != null ||
            extended.Skip(1).Any(mount => mount == null || IsPod(mount)))
            yield return "hardpoint set " + index + " must offer Empty then " + (F117Builder.ExtendedOptionCount - 1) +
                         " weapon mounts";
        if (extended.Skip(1).Distinct().Count() != extended.Length - 1)
            yield return "hardpoint set " + index + " lists a mount twice";
        SerializedProperty bayOptions = Require(sets.GetArrayElementAtIndex(bay), "weaponOptions");
        for (int option = 1; option < bayOptions.arraySize; option++)
        {
            UnityEngine.Object mount = bayOptions.GetArrayElementAtIndex(option).objectReferenceValue;
            if (mount != null && extended.Contains(mount))
                yield return "hardpoint set " + index + " repeats bay " + bay + "'s option " + mount.name;
        }
        SerializedProperty hardpoints = Require(set, "hardpoints");
        SerializedProperty bayHardpoints = Require(sets.GetArrayElementAtIndex(bay), "hardpoints");
        if (hardpoints.arraySize != 1 || bayHardpoints.arraySize != 1)
        {
            yield return "hardpoint set " + index + " and bay set " + bay + " must have one hardpoint each";
            yield break;
        }
        SerializedProperty hardpoint = hardpoints.GetArrayElementAtIndex(0);
        SerializedProperty bayHardpoint = bayHardpoints.GetArrayElementAtIndex(0);
        string label = "hardpoint set " + index + "'s hardpoint";
        if (Require(hardpoint, "transform").objectReferenceValue == null ||
            Require(hardpoint, "transform").objectReferenceValue != Require(bayHardpoint, "transform").objectReferenceValue)
            yield return label + " is not on bay " + bay + "'s socket";
        if (Require(hardpoint, "part").objectReferenceValue != centralPart)
            yield return label + " is not on the central AeroPart";
        SerializedProperty doors = Require(hardpoint, "bayDoors");
        SerializedProperty bayDoors = Require(bayHardpoint, "bayDoors");
        if (doors.arraySize == 0 || doors.arraySize != bayDoors.arraySize ||
            Enumerable.Range(0, doors.arraySize).Any(door =>
                doors.GetArrayElementAtIndex(door).objectReferenceValue != bayDoors.GetArrayElementAtIndex(door).objectReferenceValue))
            yield return label + " does not open exactly bay " + bay + "'s door list";
        if (Require(hardpoint, "HardpointIndex").intValue != Require(bayHardpoint, "HardpointIndex").intValue)
            yield return label + " has HardpointIndex " + Require(hardpoint, "HardpointIndex").intValue + ", expected bay " + bay +
                         "'s " + Require(bayHardpoint, "HardpointIndex").intValue;
        if (Require(hardpoint, "BuiltInWeapons").arraySize != 0 || Require(hardpoint, "BuiltInTurrets").arraySize != 0 ||
            Require(hardpoint, "pylonOptions").arraySize != 0 ||
            Require(hardpoint, "Pylon").objectReferenceValue != null || Require(hardpoint, "Plug").objectReferenceValue != null)
            yield return label + " carries built-in weapons, turrets or pylon geometry";
    }

    private static bool SamePreclusions(SerializedProperty preclusions, int[] expected)
    {
        return preclusions != null && preclusions.isArray && preclusions.arraySize == expected.Length &&
               Enumerable.Range(0, expected.Length).All(index => preclusions.GetArrayElementAtIndex(index).intValue == expected[index]);
    }

    // One loadout's _mounts, one entry per hardpoint set. A jammer preset (the 19 bay presets and the
    // player default) arms both bays with a normal mount, preselects the pod and leaves sets 3 and 4
    // Empty; an extended preset leaves the bays and the jammer Empty and loads the same extended
    // mount in sets 3 and 4. The caller states which kind the loadout is (F117Builder lists them in
    // that order).
    internal static IEnumerable<string> LoadoutProblems(SerializedProperty mounts, string label, bool jammerPreset)
    {
        if (mounts == null || !mounts.isArray || mounts.arraySize != HardpointSetCount)
        {
            yield return label + " does not have one mount per hardpoint set (" + HardpointSetCount + ")";
            yield break;
        }
        UnityEngine.Object MountAt(int set) =>
            mounts.GetArrayElementAtIndex(set).FindPropertyRelative("WeaponMount")?.objectReferenceValue;
        if (jammerPreset)
        {
            if (MountAt(0) == null || MountAt(1) == null)
                yield return label + " does not arm both internal bays";
            if (!IsPod(MountAt(StationIndex)))
                yield return label + " does not preselect " + MountKey + " on the jammer station";
            if (MountAt(LeftExtendedIndex) != null || MountAt(RightExtendedIndex) != null)
                yield return label + " loads an extended bay set alongside the bays";
        }
        else
        {
            if (MountAt(0) != null || MountAt(1) != null || MountAt(StationIndex) != null)
                yield return label + " is an extended preset but loads a bay or the jammer station";
            if (MountAt(LeftExtendedIndex) == null || IsPod(MountAt(LeftExtendedIndex)) ||
                MountAt(RightExtendedIndex) != MountAt(LeftExtendedIndex))
                yield return label + " does not load the same extended mount in sets " + LeftExtendedIndex + " and " +
                             RightExtendedIndex;
        }
    }

    // The F-117's own mount asset: key and name, the game's JammingPod1 prefab and info, its
    // numbers (cost 0.75, 136 kg, no drag, no RCS), allowed outside events, one round.
    internal static IEnumerable<string> MountProblems(UnityEngine.Object mount)
    {
        if (mount == null || mount.GetType().Name != "WeaponMount")
        {
            yield return "the F-117 jamming pod mount " + MountPath + " is missing or not a WeaponMount";
            yield break;
        }
        SerializedObject data = new SerializedObject(mount);
        float Value(string field) => Require(data, field).floatValue;
        bool Flag(string field) => Require(data, field).boolValue;
        if (mount.name != MountKey || Require(data, "jsonKey").stringValue != MountKey)
            yield return "the jamming pod mount's asset name and jsonKey must both be " + MountKey;
        if (!IsStockAsset(Require(data, "prefab").objectReferenceValue, "GameObject"))
            yield return MountKey + ".prefab is not the game's " + StockMount + " prefab";
        if (!IsStockAsset(Require(data, "info").objectReferenceValue, "WeaponInfo"))
            yield return MountKey + ".info is not the game's " + StockMount + " WeaponInfo";
        if (string.IsNullOrWhiteSpace(Require(data, "mountName").stringValue))
            yield return MountKey + " has no display name (mountName)";
        if (Require(data, "ammo").intValue != 1)
            yield return MountKey + ".ammo is " + Require(data, "ammo").intValue + ", expected 1";
        if (Mathf.Abs(Value("emptyCost") - MountCost) > 0.0001f)
            yield return MountKey + ".emptyCost is " + Value("emptyCost") + ", expected " + MountCost;
        if (Value("emptyMass") != F117AircraftAssembler.JammerPodMass || Value("mass") != F117AircraftAssembler.JammerPodMass)
            yield return MountKey + " emptyMass/mass are " + Value("emptyMass") + "/" + Value("mass") + " kg, expected " +
                         F117AircraftAssembler.JammerPodMass + " (the mass carved out of the central structure)";
        if (Value("drag") != 0f || Value("emptyDrag") != 0f || Value("RCS") != 0f || Value("emptyRCS") != 0f)
            yield return MountKey + " has drag or RCS; the internal pod must have none";
        if (Flag("disabled") || Flag("isEventContent") || Flag("dontAutomaticallyAddToEncyclopedia"))
            yield return MountKey + " is disabled, event-only or kept out of the encyclopedia";
        if (Flag("Cargo") || Flag("countermeasure") || Flag("turret"))
            yield return MountKey + " is flagged as cargo, countermeasure or turret";
    }

    // Read on the manifest inside the built .nobp (F117ContractValidator.BuiltManifestProblems).
    // The pod is a mod asset, so the station's option and every loadout refer to it inside the
    // bundle (no patch). The only JammingPod1 patches are the mount's own prefab and info, and the
    // mount is in OpAddToEncyclopedia. The extended presets patch their game mount at sets 3 and 4.
    internal static IEnumerable<string> ManifestProblems(IList<Blueprinter.AssetPatch> patches, IList<Blueprinter.Op> ops,
        Blueprinter.LocationRef[] allUses, int jammerLoadoutCount, int extendedLoadoutCount)
    {
        Blueprinter.AssetPatch[] stock = (patches ?? new List<Blueprinter.AssetPatch>())
            .Where(patch => patch?.GameAsset?.asset != null &&
                            string.Equals(patch.GameAsset.asset.name, StockMount, StringComparison.Ordinal))
            .ToArray();
        Blueprinter.LocationRef[] stockUses = stock
            .SelectMany(patch => patch.PatchLocations ?? new List<Blueprinter.LocationRef>())
            .ToArray();
        foreach (string member in new[] { "prefab", "info" })
            if (stockUses.Count(use => use.memberPath == member && use.asset?.name == MountKey) != 1)
                yield return "no single " + StockMount + " patch at " + MountKey + "." + member;
        foreach (Blueprinter.LocationRef use in stockUses.Where(use => use.asset?.name != MountKey))
            yield return "a " + StockMount + " patch outside " + MountKey + ": " + use.id + " " + use.memberPath +
                         " (the station and loadouts must use the F-117's own mount)";
        if (stock.Any(patch => (patch.GameAsset.asset.type ?? string.Empty).StartsWith("WeaponMount", StringComparison.Ordinal)))
            yield return "the game's " + StockMount + " WeaponMount is patched; the F-117 uses " + MountKey;

        bool listed = (ops ?? new List<Blueprinter.Op>())
            .Where(op => op != null && op.opId == "OpAddToEncyclopedia" && !string.IsNullOrEmpty(op.payloadJson))
            .Select(op => JsonUtility.FromJson<EncyclopediaPayload>(op.payloadJson))
            .Any(payload => payload?.entries != null && payload.entries.Any(entry =>
                entry != null && entry.name == MountKey && (entry.type ?? string.Empty).StartsWith("WeaponMount", StringComparison.Ordinal)));
        if (!listed)
            yield return "OpAddToEncyclopedia does not list the " + MountKey + " WeaponMount";

        for (int index = jammerLoadoutCount; index < jammerLoadoutCount + extendedLoadoutCount; index++)
        {
            // The F-117's own racks are in the bundle, so their presets need no patch.
            if (F117CustomRacks.IsCustom(F117Builder.ExtendedAssetNames[index - jammerLoadoutCount]))
                continue;
            foreach (int set in new[] { LeftExtendedIndex, RightExtendedIndex })
            {
                string member = "StandardLoadouts[" + index + "].loadout._mounts[" + set + "].WeaponMount";
                if (!allUses.Any(use => use.memberPath == member))
                    yield return "extended preset " + index + " has no weapon patch at " + member;
            }
        }
        if (allUses.Any(use => (use.componentType ?? string.Empty).StartsWith("RadarJammer, ", StringComparison.Ordinal)))
            yield return "a RadarJammer countermeasure is patched; the jammer is the " + MountKey + " weapon";
    }

    // OpAddToEncyclopedia's payload (Blueprinter OpBuilder.EncyclopediaPayload).
    [Serializable]
    private sealed class EncyclopediaPayload
    {
        public Blueprinter.AssetRef[] entries = Array.Empty<Blueprinter.AssetRef>();
    }

    internal static string Note()
    {
        return "Jammer: own mount " + MountKey + " ('" + MountName + "', game " + StockMount + " prefab and info, cost " +
               MountCost + ", " + F117AircraftAssembler.JammerPodMass.ToString("0") + " kg carved from the central structure, " +
               "no drag, no RCS) on hardpoint set " + StationIndex +
               " '" + StationName + "' [Empty, " + MountKey + "], socket " + SocketName + " at the origin scaled " + SocketScale +
               ", HardpointIndex " + HardpointIndex + ", no doors; preselected in every jammer preset and removable; " +
               PodPower.ToString("0") + "-unit draw from the aircraft bus; no RadarJammer. Extended bays: hardpoint sets " +
               LeftExtendedIndex + " '" + ExtendedNames[0] + "' and " + RightExtendedIndex + " '" + ExtendedNames[1] +
               "' on their bay's socket and doors, " + F117Builder.ExtendedOptionCount + " options each; preclusions " +
               string.Join(" ", Preclusions.Select((sets, set) => set + ":[" + string.Join(",", sets) + "]")) +
               "; extended presets load only sets " + LeftExtendedIndex + " and " + RightExtendedIndex;
    }

    // The F-117's own mount (the mod asset CreateMount writes).
    private static bool IsPod(UnityEngine.Object value)
    {
        return value != null && value.GetType().Name == "WeaponMount" && value.name == MountKey &&
               AssetDatabase.GetAssetPath(value) == MountPath;
    }

    private static bool IsStockAsset(UnityEngine.Object value, string typeName)
    {
        if (value == null || !F117StockBase.IsGameMainAsset(value))
            return false;
        bool typeMatches = false;
        for (Type type = value.GetType(); type != null && !typeMatches; type = type.BaseType)
            typeMatches = type.Name == typeName;
        string stem = System.IO.Path.GetFileNameWithoutExtension(AssetDatabase.GetAssetPath(value));
        return typeMatches && stem == StockMount + Blueprinter.BlueprinterSettings.PlaceholderSuffix;
    }
}
