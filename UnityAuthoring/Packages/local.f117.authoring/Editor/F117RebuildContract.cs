using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

// Build-time checks: nothing comes from another mod, the jammer is a stock weapon station,
// every hinged part is moved by a stock component, the published flight values are unchanged and
// no component type that every stock aircraft carries is missing without a recorded reason.
internal static class F117RebuildContract
{
    private static readonly string[] ForeignMarkers = { "aryx", "f16m", "kingviper" };

    internal static void Check(GameObject prefab, List<string> failures)
    {
        void Report(string area, IEnumerable<string> problems)
        {
            foreach (string problem in problems)
                failures.Add(area + ": " + problem);
        }

        Report("third-party reference", ForeignReferences(prefab));
        Report("game reference", F117StockBase.GameReferenceProblems(prefab));
        Report("published value", F117StockBase.ShippedValueProblems(prefab));
        Report("jammer", F117Jammer.Problems(prefab));
        Report("hinge", F117Hinges.Problems(prefab));
        Report("stock system", F117StockSystems.Problems(prefab));
        Report("weapon station", WeaponStationProblems(prefab));
        Report("cockpit screen", CockpitScreenProblems(prefab));
        Report("skin", F117Skin.Validate(prefab));
    }

    // The two internal bays are stations 0 and 1 of the cockpit station diagram
    // (Hardpoint.HardpointIndex; read only by WeaponManager.RegisterWeapon and PylonIndicator);
    // the jammer station stays off it; each extended set uses its bay's slot (RegisterWeapon appends
    // to a list per slot; a bay and its extended set never load together).
    private static IEnumerable<string> WeaponStationProblems(GameObject prefab)
    {
        Component manager = F117AuthoringUtil.FindComponent(prefab, "WeaponManager");
        if (manager == null)
        {
            yield return "no WeaponManager";
            yield break;
        }
        SerializedProperty sets = new SerializedObject(manager).FindProperty("hardpointSets");
        int left = F117AircraftAssembler.LeftBayHardpointIndex;
        int right = F117AircraftAssembler.RightBayHardpointIndex;
        // Per set, one expected HardpointIndex per hardpoint.
        int[][] expected =
        {
            new[] { left }, new[] { right }, new[] { F117Jammer.HardpointIndex }, new[] { left }, new[] { right }
        };
        if (sets == null || sets.arraySize != expected.Length || F117Jammer.HardpointSetCount != expected.Length ||
            F117Jammer.StationIndex != 2 || F117Jammer.LeftExtendedIndex != 3 || F117Jammer.RightExtendedIndex != 4)
        {
            yield return "expected " + expected.Length + " hardpoint sets (two bays, the jammer, the two extended bays)";
            yield break;
        }
        for (int set = 0; set < expected.Length; set++)
        {
            SerializedProperty hardpoints = sets.GetArrayElementAtIndex(set).FindPropertyRelative("hardpoints");
            if (hardpoints == null || hardpoints.arraySize != expected[set].Length)
            {
                yield return "hardpoint set " + set + " has " + (hardpoints == null ? "no" : hardpoints.arraySize.ToString()) +
                             " hardpoints, expected " + expected[set].Length;
                continue;
            }
            for (int index = 0; index < hardpoints.arraySize; index++)
            {
                SerializedProperty value = hardpoints.GetArrayElementAtIndex(index).FindPropertyRelative("HardpointIndex");
                if (value == null || value.intValue != expected[set][index])
                    yield return "hardpoint set " + set + " hardpoint " + index + " has HardpointIndex " +
                                 (value == null ? "missing" : value.intValue.ToString()) + ", expected " + expected[set][index];
            }
        }
    }

    // Cockpit.tacScreenUIPrefab is the F-117's own copy of the stock screen with the panels baked
    // onto the three displays (replaces the interim plugin's run-time arrangement).
    private static IEnumerable<string> CockpitScreenProblems(GameObject prefab)
    {
        GameObject screen = AssetDatabase.LoadAssetAtPath<GameObject>(F117NativeUi.TacScreenPath);
        Component cockpit = F117AuthoringUtil.FindComponent(prefab, "Cockpit");
        UnityEngine.Object bound = cockpit == null
            ? null
            : new SerializedObject(cockpit).FindProperty("tacScreenUIPrefab")?.objectReferenceValue;
        if (screen == null || bound != screen)
            yield return "Cockpit.tacScreenUIPrefab is not " + F117NativeUi.TacScreenPath;
        foreach (string problem in F117NativeUi.ScreenLayoutProblems(screen))
            yield return problem;
        foreach (string problem in F117NativeUi.CockpitScreenMaterialProblems(prefab))
            yield return problem;
    }

    // Every asset the mod folder depends on must be inside the mod folder, a game placeholder or
    // a Unity built-in, and nothing may carry the former third-party aircraft's name.
    private static IEnumerable<string> ForeignReferences(GameObject prefab)
    {
        foreach (Transform transform in prefab.GetComponentsInChildren<Transform>(true))
            if (IsForeign(transform.name))
                yield return "object '" + transform.name + "' keeps a third-party name";

        string modRoot = F117Blueprinter.ModRoot + "/";
        string[] modAssets = AssetDatabase.FindAssets(string.Empty, new[] { F117Blueprinter.ModRoot })
            .Select(AssetDatabase.GUIDToAssetPath)
            .Where(path => !AssetDatabase.IsValidFolder(path))
            .Distinct()
            .ToArray();
        foreach (string asset in modAssets)
        {
            if (IsForeign(Path.GetFileNameWithoutExtension(asset)))
                yield return "mod asset " + asset + " keeps a third-party name";
            foreach (string dependency in AssetDatabase.GetDependencies(asset, false))
            {
                bool allowed = dependency.StartsWith(modRoot, StringComparison.Ordinal) ||
                               Blueprinter.BlueprinterAssets.IsGameAssetPath(dependency) ||
                               dependency.StartsWith("Packages/", StringComparison.Ordinal) ||
                               dependency.StartsWith("Resources/", StringComparison.Ordinal) ||
                               dependency.StartsWith("Library/", StringComparison.Ordinal) ||
                               dependency.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);
                if (!allowed || IsForeign(dependency.Substring(dependency.LastIndexOf('/') + 1)))
                    yield return asset + " depends on " + dependency;
            }
        }
    }

    private static bool IsForeign(string name)
    {
        return ForeignMarkers.Any(marker => name.IndexOf(marker, StringComparison.OrdinalIgnoreCase) >= 0);
    }
}
