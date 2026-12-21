using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using static F117AuthoringUtil;

// Loadouts, weapon options, autopilot bank limit and engine audio, written in the form the
// Nuclear Option 0.35 classes read.
internal static class F117GameData035
{
    // The player's default loadout carries bayWeapons[1].
    internal const int DefaultPlayerLoadoutIndex = 1;

    // AutopilotPlane.bankLimit, degrees.
    internal const float AutopilotBankLimit = 135f;

    // Stock jets whose engine sound set is copied, first complete one wins (Fighter1 = FS-12 Revoker).
    private static readonly string[] AudioDonorPrefabs = { "Fighter1", "Multirole1", "trainer" };

    private static readonly string[] AircraftAudioSources =
    {
        "turbineAirAudio", "intakeAirAudio", "intakeAirDistantAudio",
        "exhaustAirMinAudio", "exhaustAirMaxAudio", "exhaustAirDistantAudio"
    };

    private static readonly string[] AircraftAudioValues =
    {
        "turbineAirInteriorSound", "turbineAirExteriorSound",
        "turbineAirBasePitch", "turbineAirPitchRange", "flightSoundVolume"
    };

    private static readonly string[] TurbojetAudioValues =
    {
        "interiorSpoolSound", "exteriorSpoolSound",
        "turbineAudioBasePitch", "turbineAudioPitchRange", "turbineAudioVolume"
    };

    // A game mount, or one of the F-117's own racks (F117CustomRacks, written earlier in the build).
    internal static UnityEngine.Object WeaponMount(string assetName)
    {
        if (F117CustomRacks.IsCustom(assetName))
            return F117CustomRacks.Mount(assetName);
        return F117Blueprinter.GameAsset(assetName, "WeaponMount");
    }

    // Loadout._mounts: one entry per hardpoint set (left bay, right bay, jammer station with the
    // pod preselected, both extended sets Empty). The weapon manager discards a loadout whose
    // mount count differs from the hardpoint-set count.
    internal static void ConfigureLoadout(SerializedProperty loadout, UnityEngine.Object bayWeapon)
    {
        SerializedProperty mounts = Require(loadout, "_mounts");
        mounts.arraySize = F117Jammer.HardpointSetCount;
        SetMount(mounts.GetArrayElementAtIndex(0), bayWeapon);
        SetMount(mounts.GetArrayElementAtIndex(1), bayWeapon);
        SetMount(mounts.GetArrayElementAtIndex(F117Jammer.StationIndex), F117Jammer.Mount());
        SetEmpty(mounts.GetArrayElementAtIndex(F117Jammer.LeftExtendedIndex));
        SetEmpty(mounts.GetArrayElementAtIndex(F117Jammer.RightExtendedIndex));
    }

    // An extended preset: both bays and the jammer station Empty, the same extended mount in both
    // extended sets.
    internal static void ConfigureExtendedLoadout(SerializedProperty loadout, UnityEngine.Object extendedWeapon)
    {
        SerializedProperty mounts = Require(loadout, "_mounts");
        mounts.arraySize = F117Jammer.HardpointSetCount;
        SetEmpty(mounts.GetArrayElementAtIndex(0));
        SetEmpty(mounts.GetArrayElementAtIndex(1));
        SetEmpty(mounts.GetArrayElementAtIndex(F117Jammer.StationIndex));
        SetMount(mounts.GetArrayElementAtIndex(F117Jammer.LeftExtendedIndex), extendedWeapon);
        SetMount(mounts.GetArrayElementAtIndex(F117Jammer.RightExtendedIndex), extendedWeapon);
    }

    private static void SetMount(SerializedProperty mount, UnityEngine.Object weaponMount)
    {
        if (weaponMount == null)
            throw new InvalidOperationException("An F-117 loadout mount has no weapon.");
        Set(mount, "WeaponMount", weaponMount);
        Size(Require(mount, "CargoLoad"), "Units", 0);
    }

    // Empty is a serialized Mount with no WeaponMount (Loadout.SavedMount.CreateMount -> Mount.Empty).
    private static void SetEmpty(SerializedProperty mount)
    {
        Set(mount, "WeaponMount", null);
        Size(Require(mount, "CargoLoad"), "Units", 0);
    }

    // WeaponManager.hardpointSets[].weaponOptions as direct references to the game's mounts.
    // Option 0 of each bay and each extended set is Empty, as in every stock option list.
    // The jammer station's options are written by F117Jammer.ConfigureStation.
    internal static void ConfigureWeaponOptions(GameObject aircraftRoot, UnityEngine.Object[] bayWeapons,
        UnityEngine.Object[] extendedWeapons)
    {
        Component manager = FindComponent(aircraftRoot, "WeaponManager");
        if (manager == null)
            throw new InvalidOperationException("The F-117 prefab has no WeaponManager.");
        SerializedObject data = new SerializedObject(manager);
        SerializedProperty sets = Require(data, "hardpointSets");
        if (sets.arraySize != F117Jammer.HardpointSetCount)
            throw new InvalidOperationException("The F-117 WeaponManager must have exactly " +
                F117Jammer.HardpointSetCount + " hardpoint sets: the two bays, the jammer station and the two extended bays.");
        for (int bay = 0; bay < 2; bay++)
        {
            SetOptions(Require(sets.GetArrayElementAtIndex(bay), "weaponOptions"), bayWeapons);
            SetOptions(Require(sets.GetArrayElementAtIndex(F117Jammer.ExtendedIndex(bay)), "weaponOptions"), extendedWeapons);
        }
        data.ApplyModifiedPropertiesWithoutUndo();
    }

    private static void SetOptions(SerializedProperty options, UnityEngine.Object[] weapons)
    {
        if (weapons.Any(weapon => weapon == null))
            throw new InvalidOperationException("An F-117 weapon option has no game weapon mount.");
        options.arraySize = weapons.Length + 1;
        options.GetArrayElementAtIndex(0).objectReferenceValue = null;
        for (int index = 0; index < weapons.Length; index++)
            options.GetArrayElementAtIndex(index + 1).objectReferenceValue = weapons[index];
    }

    internal static void ConfigureAutopilot(GameObject aircraftRoot)
    {
        Component autopilot = FindComponent(aircraftRoot, "AutopilotPlane");
        if (autopilot == null)
            throw new InvalidOperationException("The F-117 prefab has no AutopilotPlane.");
        SerializedObject data = new SerializedObject(autopilot);
        Set(data, "bankLimit", AutopilotBankLimit);
        data.ApplyModifiedPropertiesWithoutUndo();
    }

    // Per engine: a spool and an intake source. Per aircraft: six airflow sources, the two turbine
    // air clips, pitch and volume values and the nozzle list. All copied from a stock jet's prefab,
    // so every clip and mixer group is a reference to a game asset.
    internal static string ConfigureEngineAudio(GameObject aircraftRoot)
    {
        Component aircraft = aircraftRoot.GetComponent(FindRuntimeType("Aircraft"));
        Component[] engines = FindComponents(aircraftRoot, "Turbojet");
        Component[] nozzles = FindComponents(aircraftRoot, "JetNozzle");
        if (aircraft == null || engines.Length == 0 || nozzles.Length == 0)
            throw new InvalidOperationException("The F-117 prefab has no Aircraft, jet engines or nozzles.");

        string donorName = FindAudioDonor(out SerializedObject donorAircraft, out SerializedObject donorEngine);
        foreach (Component engine in engines)
        {
            if (engine.GetComponents<AudioSource>().Length != 0)
                throw new InvalidOperationException(engine.gameObject.name + " already carries audio sources.");
            SerializedObject data = new SerializedObject(engine);
            Set(data, "turbineSpoolAudio", CopySource(donorEngine, "turbineSpoolAudio", engine.gameObject));
            Set(data, "turbineIntakeAudio", CopySource(donorEngine, "turbineIntakeAudio", engine.gameObject));
            CopyValues(donorEngine, data, TurbojetAudioValues);
            data.ApplyModifiedPropertiesWithoutUndo();
        }

        SerializedObject aircraftData = new SerializedObject(aircraft);
        foreach (string field in AircraftAudioSources)
            Set(aircraftData, field, CopySource(donorAircraft, field, aircraftRoot));
        CopyValues(donorAircraft, aircraftData, AircraftAudioValues);
        SetObjectArray(aircraftData, "nozzles", nozzles.Cast<UnityEngine.Object>().ToArray());
        Set(aircraftData, "useDirectionalAudio", true);
        Set(aircraftData, "distantAudio", null);
        aircraftData.ApplyModifiedPropertiesWithoutUndo();
        return donorName;
    }

    private static string FindAudioDonor(out SerializedObject donorAircraft, out SerializedObject donorEngine)
    {
        foreach (string name in AudioDonorPrefabs)
        {
            GameObject prefab = F117Blueprinter.GameAsset<GameObject>(name,
                candidate => candidate.GetComponent(FindRuntimeType("Aircraft")) != null);
            SerializedObject aircraft = new SerializedObject(prefab.GetComponent(FindRuntimeType("Aircraft")));
            if (!Require(aircraft, "useDirectionalAudio").boolValue ||
                AircraftAudioSources.Any(field => !HasClip(aircraft, field)) ||
                Require(aircraft, "turbineAirInteriorSound").objectReferenceValue == null ||
                Require(aircraft, "turbineAirExteriorSound").objectReferenceValue == null)
                continue;
            foreach (Component engine in FindComponents(prefab, "Turbojet"))
            {
                SerializedObject data = new SerializedObject(engine);
                if (HasClip(data, "turbineSpoolAudio") && HasClip(data, "turbineIntakeAudio") &&
                    Require(data, "interiorSpoolSound").objectReferenceValue != null &&
                    Require(data, "exteriorSpoolSound").objectReferenceValue != null)
                {
                    donorAircraft = aircraft;
                    donorEngine = data;
                    return name;
                }
            }
        }
        throw new InvalidOperationException("No stock jet with a complete 0.35 sound set was found among: " +
            string.Join(", ", AudioDonorPrefabs));
    }

    private static bool HasClip(SerializedObject owner, string field)
    {
        AudioSource source = Require(owner, field).objectReferenceValue as AudioSource;
        return source != null && source.clip != null;
    }

    private static AudioSource CopySource(SerializedObject donor, string field, GameObject host)
    {
        AudioSource source = Require(donor, field).objectReferenceValue as AudioSource;
        if (source == null)
            throw new InvalidOperationException("The stock sound set has no " + field + " source.");
        AudioSource copy = host.AddComponent<AudioSource>();
        EditorUtility.CopySerialized(source, copy);
        return copy;
    }

    private static void CopyValues(SerializedObject from, SerializedObject to, string[] fields)
    {
        foreach (string field in fields)
        {
            SerializedProperty source = Require(from, field);
            SerializedProperty target = Require(to, field);
            if (source.propertyType == SerializedPropertyType.ObjectReference)
                target.objectReferenceValue = source.objectReferenceValue;
            else if (source.propertyType == SerializedPropertyType.Float)
                target.floatValue = source.floatValue;
            else
                throw new InvalidOperationException("Unexpected serialized type for audio field '" + field + "'.");
        }
    }
}
