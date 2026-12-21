using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using static F117AuthoringUtil;

// The F-117's own bay racks for the "Left/Right Weapon Bay Extended" sets (jammer out). Each rack is a
// WeaponMount in the generated folder whose prefab repeats the stores of a stock bay mount in a
// grid: copies across (x), extra layers below (y) and copies in tandem (z). The stores are clones
// of the stock store objects, so mesh, material, sound and WeaponInfo stay references to the
// game's assets (patched by the Mod Builder). The game names each mount "<weapon> xN" from its
// store count. Stacks release the lower layer first (Weapon.priority; WeaponStation.SortWeapons
// ignores height).
internal static class F117CustomRacks
{
    internal const string KeyPrefix = "F117_";

    // Bay envelope per hardpoint (what already ships): width, height, length in metres.
    internal const float MaxWidth = 0.87f;
    // Door opening; only racks marked Borderline may use the band up to it.
    internal const float MaxBorderlineWidth = 0.90f;
    internal const float MaxHeight = 0.84f;
    internal const float MaxLength = 4.64f;

    internal sealed class RackSpec
    {
        internal readonly string Key;
        internal readonly string SourceMount;
        internal readonly int Across;
        internal readonly int Stacked;
        internal readonly int Tandem;
        internal readonly Vector3 Spacing;
        internal readonly bool Borderline;
        // Optional rail override (direction, length, speed, delay); null keeps the stock rails.
        internal readonly Vector4? Rail;

        internal RackSpec(string key, string sourceMount, int across, int stacked, int tandem, Vector3 spacing,
            bool borderline = false, Vector4? rail = null)
        {
            Key = key;
            SourceMount = sourceMount;
            Across = across;
            Stacked = stacked;
            Tandem = tandem;
            Spacing = spacing;
            Borderline = borderline;
            Rail = rail;
        }

        internal int Copies => Across * Stacked * Tandem;
        internal string AssetPath => F117Blueprinter.GeneratedRoot + "/" + Key + ".asset";
        internal string PrefabPath => F117Blueprinter.GeneratedRoot + "/" + Key + ".prefab";
    }

    // Down, 2 m, 4 m/s, 0.55 s: the rear AGM-48 quad must clear the front one, so the stock
    // forward launch from the rack is replaced (PROPOSAL section 4).
    private static readonly Vector4 DownRail = new Vector4(1f, 2f, 4f, 0.55f);

    // Per bay; per aircraft is twice these. Spacing from the single-store sizes in PROPOSAL.txt.
    internal static readonly RackSpec[] Racks =
    {
        new RackSpec("F117_AGM48_x8_internal", "AGM1_quad_internal", 1, 1, 2, new Vector3(0f, 0f, 1.62f), rail: DownRail),
        new RackSpec("F117_PAB250_x4_internal", "bomb_250_internalx2", 1, 2, 1, new Vector3(0f, 0.30f, 0f)),
        new RackSpec("F117_MMRS3_x4_internal", "AAM1_double_internal", 1, 2, 1, new Vector3(0f, 0.35f, 0f)),
        new RackSpec("F117_AAM29_x4_internal", "AAM2_double_internal", 1, 2, 1, new Vector3(0f, 0.33f, 0f)),
        new RackSpec("F117_PAB250LR_x4_internal", "bomb_250_glide_internalx2", 1, 2, 1, new Vector3(0f, 0.34f, 0f)),
        new RackSpec("F117_GBM500LR_x2_internal", "bomb_500_glide_internalx1", 2, 1, 1, new Vector3(0.44f, 0f, 0f), borderline: true),
        new RackSpec("F117_CBO400_x2_internal", "bomb_cluster1_single_internal", 2, 1, 1, new Vector3(0.44f, 0f, 0f), borderline: true),
        new RackSpec("F117_ARAD45_x2_internal", "ARM2_single_internal", 2, 1, 1, new Vector3(0.37f, 0f, 0f))
    };

    internal static bool IsCustom(string assetName) =>
        assetName != null && assetName.StartsWith(KeyPrefix, StringComparison.Ordinal) &&
        Racks.Any(rack => rack.Key == assetName);

    internal static UnityEngine.Object Mount(string key)
    {
        RackSpec rack = Racks.Single(spec => spec.Key == key);
        UnityEngine.Object mount = AssetDatabase.LoadMainAssetAtPath(rack.AssetPath);
        if (mount == null || mount.GetType().Name != "WeaponMount")
            throw new InvalidOperationException("The F-117 rack " + rack.AssetPath + " does not exist; F117CustomRacks.CreateAll must run first.");
        return mount;
    }

    // The stores the game counts (WeaponMount.Initialize: Weapon components under the prefab).
    internal static int StoreCount(UnityEngine.Object weaponMount)
    {
        GameObject prefab = Require(new SerializedObject(weaponMount), "prefab").objectReferenceValue as GameObject;
        return prefab == null ? 0 : prefab.GetComponentsInChildren(FindRuntimeType("Weapon"), true).Length;
    }

    // Writes every rack into the generated folder (after F117Builder.Build recreates it).
    internal static void CreateAll()
    {
        if (Racks.Select(rack => rack.Key).Distinct(StringComparer.Ordinal).Count() != Racks.Length)
            throw new InvalidOperationException("Two F-117 racks share a key.");
        foreach (RackSpec rack in Racks)
            Create(rack);
        AssetDatabase.SaveAssets();
        string[] problems = Problems().ToArray();
        if (problems.Length > 0)
            throw new InvalidOperationException("F-117 racks are wrong: " + string.Join("; ", problems));
    }

    private static void Create(RackSpec rack)
    {
        UnityEngine.Object source = F117GameData035.WeaponMount(rack.SourceMount);
        GameObject sourcePrefab = Require(new SerializedObject(source), "prefab").objectReferenceValue as GameObject;
        if (sourcePrefab == null)
            throw new InvalidOperationException(rack.SourceMount + " has no prefab.");
        Type weaponType = FindRuntimeType("Weapon");

        // An unlinked clone of the stock rack, so the saved prefab is a plain prefab of our own.
        GameObject root = UnityEngine.Object.Instantiate(sourcePrefab);
        try
        {
            root.name = rack.Key;
            Transform[] layer = root.GetComponentsInChildren(weaponType, true)
                .Select(weapon => weapon.transform).ToArray();
            if (layer.Length == 0)
                throw new InvalidOperationException(rack.SourceMount + " has no stores.");
            foreach (Transform store in layer)
                if (store.parent != root.transform)
                    throw new InvalidOperationException(rack.SourceMount + " has a store below the rack's top level.");

            // Every copy is cloned from the untouched stock store, then the stock stores are removed.
            int index = 0;
            for (int x = 0; x < rack.Across; x++)
            for (int y = 0; y < rack.Stacked; y++)
            for (int z = 0; z < rack.Tandem; z++)
            {
                Vector3 offset = new Vector3(
                    (x - (rack.Across - 1) * 0.5f) * rack.Spacing.x,
                    -y * rack.Spacing.y,
                    (z - (rack.Tandem - 1) * 0.5f) * rack.Spacing.z);
                // Layers above the lowest fire later and travel further down to clear the bay.
                int layersBelow = rack.Stacked - 1 - y;
                foreach (Transform store in layer)
                {
                    Transform copy = UnityEngine.Object.Instantiate(store.gameObject, root.transform).transform;
                    // Unique names: Blueprinter finds a patch target by its path, first match only.
                    copy.name = store.name + "_" + index++;
                    copy.localPosition = store.localPosition + offset;
                    copy.localRotation = store.localRotation;
                    SetStore(copy.GetComponent(weaponType), rack, layersBelow);
                }
            }
            foreach (Transform store in layer)
                UnityEngine.Object.DestroyImmediate(store.gameObject);
            MakeSiblingNamesUnique(root.transform);

            if (AssetDatabase.LoadMainAssetAtPath(rack.PrefabPath) != null)
                AssetDatabase.DeleteAsset(rack.PrefabPath);
            if (PrefabUtility.SaveAsPrefabAsset(root, rack.PrefabPath) == null)
                throw new InvalidOperationException("Unity did not save " + rack.PrefabPath + ".");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }

        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(rack.PrefabPath);
        if (AssetDatabase.LoadMainAssetAtPath(rack.AssetPath) != null)
            AssetDatabase.DeleteAsset(rack.AssetPath);
        ScriptableObject mount = ScriptableObject.CreateInstance(FindType("WeaponMount"));
        EditorUtility.CopySerialized(source, mount);
        mount.name = rack.Key;
        SerializedObject data = new SerializedObject(mount);
        SerializedObject sourceData = new SerializedObject(source);
        int sourceAmmo = Mathf.Max(1, StoreCount(source));
        int ammo = sourceAmmo * rack.Copies;
        float emptyMass = Require(sourceData, "emptyMass").floatValue;
        float perRound = (Require(sourceData, "mass").floatValue - emptyMass) / Mathf.Max(1, Require(sourceData, "ammo").intValue);
        Set(data, "prefab", prefab);
        SetString(data, "jsonKey", rack.Key);
        SetString(data, "mountName", WeaponName(Require(sourceData, "mountName").stringValue) + " x" + ammo);
        Set(data, "ammo", ammo);
        Set(data, "mass", emptyMass + perRound * ammo);
        Set(data, "disabled", false);
        Set(data, "isEventContent", false);
        Set(data, "dontAutomaticallyAddToEncyclopedia", false);
        Set(data, "sortWeapons", true);
        data.ApplyModifiedPropertiesWithoutUndo();
        AssetDatabase.CreateAsset(mount, rack.AssetPath);
    }

    private static void SetStore(Component weapon, RackSpec rack, int layersBelow)
    {
        SerializedObject data = new SerializedObject(weapon);
        SerializedProperty direction = Require(data, "railDirection");
        SerializedProperty length = Require(data, "railLength");
        if (rack.Rail.HasValue)
        {
            direction.intValue = (int)rack.Rail.Value.x;
            length.floatValue = rack.Rail.Value.y;
            Require(data, "railSpeed").floatValue = rack.Rail.Value.z;
            Require(data, "railDelay").floatValue = rack.Rail.Value.w;
        }
        Require(data, "priority").intValue += layersBelow;
        // Down rail (1): an upper store drops through the layers below it before release.
        if (direction.intValue == 1 && length.floatValue > 0f)
            length.floatValue += layersBelow * rack.Spacing.y;
        data.ApplyModifiedPropertiesWithoutUndo();
    }

    // Renames repeated sibling names (fins, casings) to name_0, name_1, ... at every level.
    private static void MakeSiblingNamesUnique(Transform parent)
    {
        foreach (IGrouping<string, Transform> group in parent.Cast<Transform>().GroupBy(child => child.name).Where(g => g.Count() > 1).ToArray())
        {
            int index = 0;
            foreach (Transform child in group.ToArray())
                child.name = group.Key + "_" + index++;
        }
        foreach (Transform child in parent)
            MakeSiblingNamesUnique(child);
    }

    // Paths below the rack root that more than one object shares.
    internal static IEnumerable<string> DuplicatePaths(Transform root)
    {
        return root.GetComponentsInChildren<Transform>(true)
            .Where(node => node != root)
            .Select(node => AnimationUtility.CalculateTransformPath(node, root))
            .GroupBy(path => path, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key);
    }

    // Read on the built manifest: every store's WeaponInfo is patched at its own path in its rack.
    internal static IEnumerable<string> ManifestProblems(IList<Blueprinter.LocationRef> allUses)
    {
        Type missileType = FindRuntimeType("MountedMissile");
        foreach (RackSpec rack in Racks)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(rack.PrefabPath);
            if (prefab == null)
            {
                yield return rack.Key + ": prefab missing";
                continue;
            }
            foreach (Component store in prefab.GetComponentsInChildren(missileType, true))
            {
                string path = AnimationUtility.CalculateTransformPath(store.transform, prefab.transform);
                if (!allUses.Any(use => use != null && use.asset != null && use.asset.locator == rack.PrefabPath &&
                                        (use.hierarchyPath ?? string.Empty) == path &&
                                        (use.memberPath == "info" || (use.memberPath ?? string.Empty).EndsWith(".info", StringComparison.Ordinal))))
                    yield return rack.Key + ": no info patch at " + path;
            }
        }
    }

    private static string WeaponName(string mountName)
    {
        string name = System.Text.RegularExpressions.Regex.Replace(mountName ?? string.Empty, @"\s*x\d+$", string.Empty);
        return string.IsNullOrWhiteSpace(name) ? "Store" : name.Trim();
    }

    // Every rack: own key and asset name, a plain prefab of real stores (MountedMissile and a mesh
    // with vertices), ammo equal to its store count, and inside the bay envelope.
    internal static IEnumerable<string> Problems()
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        Type weaponType = FindRuntimeType("Weapon");
        Type missileType = FindRuntimeType("MountedMissile");
        foreach (RackSpec rack in Racks)
        {
            if (!keys.Add(rack.Key))
                yield return rack.Key + " is listed twice";
            UnityEngine.Object mount = AssetDatabase.LoadMainAssetAtPath(rack.AssetPath);
            if (mount == null || mount.GetType().Name != "WeaponMount")
            {
                yield return rack.AssetPath + " is missing or not a WeaponMount";
                continue;
            }
            SerializedObject data = new SerializedObject(mount);
            if (mount.name != rack.Key || Require(data, "jsonKey").stringValue != rack.Key)
                yield return rack.Key + ": asset name and jsonKey must both be the key";
            GameObject prefab = Require(data, "prefab").objectReferenceValue as GameObject;
            if (prefab == null || AssetDatabase.GetAssetPath(prefab) != rack.PrefabPath)
            {
                yield return rack.Key + ": prefab is not " + rack.PrefabPath;
                continue;
            }
            if (PrefabUtility.GetPrefabAssetType(prefab) != PrefabAssetType.Regular ||
                prefab.GetComponentsInChildren<Transform>(true).Any(node => PrefabUtility.IsAnyPrefabInstanceRoot(node.gameObject)))
                yield return rack.Key + ": prefab must be a plain prefab with no nested prefab links";
            foreach (string path in DuplicatePaths(prefab.transform))
                yield return rack.Key + ": more than one object at path " + path + " (patches would reach only the first)";
            Component[] stores = prefab.GetComponentsInChildren(weaponType, true);
            int ammo = Require(data, "ammo").intValue;
            if (stores.Length != ammo)
                yield return rack.Key + ": ammo " + ammo + " but " + stores.Length + " stores";
            foreach (Component store in stores)
            {
                if (store.GetComponents(missileType).Length != 1)
                    yield return rack.Key + ": store " + store.name + " has no single MountedMissile";
                if (!store.GetComponentsInChildren<MeshFilter>(true).Any(filter => filter.sharedMesh != null && filter.sharedMesh.vertexCount > 0))
                    yield return rack.Key + ": store " + store.name + " has no real mesh (empty stand-in)";
            }
            Bounds? bounds = MeshBounds(prefab.transform);
            if (!bounds.HasValue)
            {
                yield return rack.Key + ": no mesh bounds";
                continue;
            }
            Vector3 size = bounds.Value.size;
            float maxWidth = rack.Borderline ? MaxBorderlineWidth : MaxWidth;
            if (size.x > maxWidth + 0.005f || size.y > MaxHeight + 0.005f || size.z > MaxLength + 0.005f)
                yield return rack.Key + " measures " + size.x.ToString("0.00") + " w x " + size.y.ToString("0.00") + " h x " +
                             size.z.ToString("0.00") + " long; the bay allows " + maxWidth.ToString("0.00") + " x " +
                             MaxHeight.ToString("0.00") + " x " + MaxLength.ToString("0.00");
        }
    }

    // Mesh bounds of every MeshFilter in rack-root space (prefab assets have no renderer bounds).
    internal static Bounds? MeshBounds(Transform root)
    {
        Bounds? total = null;
        Matrix4x4 toRoot = root.worldToLocalMatrix;
        foreach (MeshFilter filter in root.GetComponentsInChildren<MeshFilter>(true))
        {
            if (filter.sharedMesh == null)
                continue;
            Bounds local = filter.sharedMesh.bounds;
            Matrix4x4 matrix = toRoot * filter.transform.localToWorldMatrix;
            for (int corner = 0; corner < 8; corner++)
            {
                Vector3 point = local.center + Vector3.Scale(local.extents,
                    new Vector3((corner & 1) == 0 ? -1f : 1f, (corner & 2) == 0 ? -1f : 1f, (corner & 4) == 0 ? -1f : 1f));
                Vector3 moved = matrix.MultiplyPoint3x4(point);
                if (total.HasValue)
                {
                    Bounds grow = total.Value;
                    grow.Encapsulate(moved);
                    total = grow;
                }
                else
                    total = new Bounds(moved, Vector3.zero);
            }
        }
        return total;
    }

    internal static string Note()
    {
        return "Racks: " + string.Join(", ", Racks.Select(rack => rack.Key + " (" + rack.SourceMount + " " +
            rack.Across + " across x " + rack.Stacked + " stacked x " + rack.Tandem + " tandem)"));
    }
}
