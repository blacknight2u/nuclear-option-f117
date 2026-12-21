using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using static F117AuthoringUtil;

// The F-117 exterior as the game expects it: one material on the stock AircraftSkin shader in
// material slot 0 of every airframe renderer, and liveries as LiveryData assets with a texture.
//
// UnitPart.SetLivery and UnitPart.ApplyDamage write _Livery, _Glossiness and _HitPoints to slot 0
// of each damage renderer and nothing else, and a livery is one texture for the whole aircraft.
// The model is painted on seven 1024 texture pages (F117_EXTERNAL_1..7), so the pages are packed
// into one 4096x2048 atlas (4 columns, 2 rows), the meshes get atlas UVs, and all exterior
// triangles of a renderer are merged into its first submesh.
internal static class F117Skin
{
    // Build inputs. Nothing here ships; only what is written below SkinRoot does.
    internal const string SourceRoot = "Assets/F117Source/Textures";
    internal const string SkinRoot = F117Blueprinter.ModRoot + "/Skin";
    internal const string MeshRoot = SkinRoot + "/Meshes";
    internal const string StockShaderName = "Shader Graphs/AircraftSkin";
    internal const string SkinMaterialPath = SkinRoot + "/F117_Skin.mat";
    internal const string AccessoryMaterialPath = SkinRoot + "/F117_SkinAccessory.mat";

    internal const int PageCount = 7;
    internal const int Tile = 1024;
    internal const int Columns = 4;
    internal const int Rows = 2;

    internal const string BasePath = SkinRoot + "/F117_Skin_B.png";
    internal const string NormalPath = SkinRoot + "/F117_Skin_N.png";
    internal const string FinishPath = SkinRoot + "/F117_Skin_MS.png";
    internal const string OcclusionPath = SkinRoot + "/F117_Skin_AO.png";
    internal const string DamagePath = SkinRoot + "/F117_Skin_Dmg_B.png";
    internal const string ChromePath = SkinRoot + "/F117_Livery_SmokedChrome_Flat.png";

    // The linear tint the plugin gave the whole airframe for Smoked Chrome.
    internal static readonly Color ChromeTintLinear = new Color(0.35f, 0.39f, 0.45f, 1f);

    internal sealed class LiverySpec
    {
        internal string AssetName;      // also the name the plugin switches the underside flag on
        internal string DisplayName;    // shown in the livery dropdown
        internal string TexturePath;
        internal float Glossiness;
        internal string Faction;        // game Faction asset name, or null for every faction
    }

    // Same names, same order, same availability (no faction) as the published bundle. Builtin
    // liveries are saved and networked by index (LiveryKey.Index), so the order is part of the data.
    internal static readonly LiverySpec[] Liveries =
    {
        // Glossiness 0 and Faction null (every faction) are the values these liveries always had;
        // they are written out so the data is explicit.
        new LiverySpec { AssetName = "F117A_Nighthawk_Livery", DisplayName = "Nighthawk Black", TexturePath = BasePath,
            Glossiness = 0f, Faction = null },
        new LiverySpec { AssetName = "F117A_ParadeFlag_SmokedChrome_Livery", DisplayName = "Farewell Flag - Smoked Chrome", TexturePath = ChromePath,
            Glossiness = 0f, Faction = null },
        new LiverySpec { AssetName = "F117A_ParadeFlag_MatteBlack_Livery", DisplayName = "Farewell Flag - Matte Black", TexturePath = BasePath,
            Glossiness = 0f, Faction = null }
    };

    internal static string LiveryPath(LiverySpec spec) => F117Blueprinter.GeneratedRoot + "/" + spec.AssetName + ".asset";

    private enum Group { Keep, Skin, Accessory }

    // ---------------------------------------------------------------- textures and materials

    // Writes the atlas textures and both materials. Call after the mod folder's Generated folder
    // has been recreated and before the aircraft is assembled.
    internal static void BuildAssets()
    {
        foreach (string folder in new[] { SkinRoot, MeshRoot })
        {
            if (AssetDatabase.IsValidFolder(folder))
                AssetDatabase.DeleteAsset(folder);
            Directory.CreateDirectory(folder);
        }
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

        WriteAtlas(BasePath, page => LoadPage(page, "_albedo", false), new Color32(0, 0, 0, 255), true);
        WriteAtlas(NormalPath, page => LoadPage(page, "_normal", true), new Color32(128, 128, 255, 255), true);
        WriteAtlas(FinishPath, page => LoadPage(page, "_ms", true), new Color32(0, 0, 0, 0), false);
        WriteAtlas(OcclusionPath, page => LoadPage(page, "_occlusion", true), new Color32(255, 255, 255, 255), true);
        WriteAtlas(DamagePath, page => DamagePage("F117_EXTERNAL_" + page), new Color32(255, 255, 255, 255), false);
        WriteFlat(ChromePath, new Color(
            Mathf.LinearToGammaSpace(ChromeTintLinear.r), Mathf.LinearToGammaSpace(ChromeTintLinear.g),
            Mathf.LinearToGammaSpace(ChromeTintLinear.b), 1f));
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

        foreach (string path in new[] { BasePath, NormalPath, FinishPath, OcclusionPath, DamagePath, ChromePath })
            F117TextureImport.Apply(path);

        Texture2D baseColor = Load(BasePath);
        Texture2D normal = Load(NormalPath);
        Texture2D finish = Load(FinishPath);
        Texture2D occlusion = Load(OcclusionPath);
        Texture2D damage = Load(DamagePath);

        // Stock practice (Fighter1_skin): _Livery starts as the base colour, and the damaged
        // normal map is its own slot. The F-117 has no separate damaged normal map.
        Material skin = new Material(StockShader()) { name = "F117_Skin" };
        AssetDatabase.CreateAsset(skin, SkinMaterialPath);
        SetSavedTexture(skin, "_Basecolor", baseColor);
        SetSavedTexture(skin, "_Livery", baseColor);
        SetSavedTexture(skin, "_BasecolorDmg", damage);
        SetSavedTexture(skin, "_Normal", normal);
        SetSavedTexture(skin, "_NormalDmg", normal);
        SetSavedTexture(skin, "_Metallic", finish);
        SetSavedTexture(skin, "_AO", occlusion);
        SetSavedFloat(skin, "_HitPoints", 100f);
        SetSavedFloat(skin, "_Glossiness", 0f);
        EditorUtility.SetDirty(skin);

        // Gear legs, bay linkages and the drag chute are painted from the same pages but are not
        // livery or damage surfaces. They keep the matte look the plugin gave them, from the atlas.
        Shader lit = Shader.Find("Universal Render Pipeline/Lit");
        if (lit == null)
            throw new InvalidOperationException("Universal Render Pipeline/Lit is unavailable.");
        Material accessory = new Material(lit) { name = "F117_SkinAccessory" };
        accessory.SetTexture("_BaseMap", baseColor);
        accessory.SetTexture("_MainTex", baseColor);
        accessory.SetTexture("_BumpMap", normal);
        accessory.SetTexture("_MetallicGlossMap", finish);
        accessory.SetTexture("_OcclusionMap", occlusion);
        accessory.SetColor("_BaseColor", Color.white);
        accessory.SetColor("_Color", Color.white);
        accessory.SetFloat("_Metallic", 1f);
        accessory.SetFloat("_Smoothness", 1f);
        accessory.SetFloat("_SmoothnessTextureChannel", 0f);
        accessory.SetFloat("_BumpScale", 1f);
        accessory.SetFloat("_OcclusionStrength", 1f);
        accessory.EnableKeyword("_NORMALMAP");
        accessory.EnableKeyword("_METALLICSPECGLOSSMAP");
        accessory.EnableKeyword("_OCCLUSIONMAP");
        AssetDatabase.CreateAsset(accessory, AccessoryMaterialPath);
        AssetDatabase.SaveAssets();
    }

    // The game's shader, through its placeholder: the Mod Builder turns the reference into the
    // manifest patch "Shader:Shader Graphs/AircraftSkin -> Material.shader".
    internal static Shader StockShader()
    {
        Shader[] found = AssetDatabase.FindAssets("t:Shader", new[] { Blueprinter.BlueprinterSettings.GameAssetRootFolder })
            .Select(AssetDatabase.GUIDToAssetPath).Distinct()
            .Where(Blueprinter.BlueprinterAssets.IsGameAssetPath)
            .Select(path => AssetDatabase.LoadMainAssetAtPath(path) as Shader)
            .Where(shader => shader != null && shader.name == StockShaderName)
            .ToArray();
        if (found.Length != 1)
            throw new InvalidOperationException("Expected exactly one game shader named '" + StockShaderName +
                "' under " + Blueprinter.BlueprinterSettings.GameAssetRootFolder + ", found " + found.Length + ": " +
                string.Join(", ", found.Select(AssetDatabase.GetAssetPath)));
        return found[0];
    }

    private static Texture2D Load(string path)
    {
        Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        if (texture == null)
            throw new InvalidOperationException("Unity did not import " + path + ".");
        return texture;
    }

    private static Color32[] LoadPage(int page, string suffix, bool linear)
    {
        string path = SourceRoot + "/f117_ext_" + page + suffix + ".png";
        if (!File.Exists(path))
            throw new FileNotFoundException("F-117 exterior source page is missing: " + path);
        Texture2D decoded = new Texture2D(2, 2, TextureFormat.RGBA32, false, linear);
        try
        {
            if (!decoded.LoadImage(File.ReadAllBytes(path), false) || decoded.width != Tile || decoded.height != Tile)
                throw new InvalidOperationException(path + " is not a " + Tile + "x" + Tile + " image.");
            return decoded.GetPixels32();
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(decoded);
        }
    }

    // Page p (1-based) occupies column (p-1)%4, row (p-1)/4, rows counted from the bottom, which is
    // also how GetPixels32 orders pixels. The eighth tile is unused and holds the neutral fill.
    internal static Vector2 AtlasUv(int page, Vector2 uv)
    {
        int column = (page - 1) % Columns;
        int row = (page - 1) / Columns;
        return new Vector2((column + Mathf.Clamp01(uv.x)) / Columns, (row + Mathf.Clamp01(uv.y)) / Rows);
    }

    private static void WriteAtlas(string path, Func<int, Color32[]> loadPage, Color32 fill, bool opaque)
    {
        int width = Columns * Tile;
        int height = Rows * Tile;
        Color32[] atlas = new Color32[width * height];
        for (int index = 0; index < atlas.Length; index++)
            atlas[index] = fill;
        for (int page = 1; page <= PageCount; page++)
        {
            Color32[] pixels = loadPage(page);
            if (pixels.Length != Tile * Tile)
                throw new InvalidOperationException("Exterior page " + page + " has the wrong size for " + path + ".");
            if (opaque)
                for (int index = 0; index < pixels.Length; index++)
                    pixels[index].a = 255;
            int column = (page - 1) % Columns;
            int row = (page - 1) / Columns;
            for (int y = 0; y < Tile; y++)
                Array.Copy(pixels, y * Tile, atlas, (row * Tile + y) * width + column * Tile, Tile);
        }
        WritePng(path, atlas, width, height, opaque);
    }

    private static void WriteFlat(string path, Color color)
    {
        Color32[] pixels = Enumerable.Repeat((Color32)color, 16).ToArray();
        WritePng(path, pixels, 4, 4, true);
    }

    private static void WritePng(string path, Color32[] pixels, int width, int height, bool opaque)
    {
        Texture2D output = new Texture2D(width, height, opaque ? TextureFormat.RGB24 : TextureFormat.RGBA32, false);
        try
        {
            output.SetPixels32(pixels);
            output.Apply(false, false);
            File.WriteAllBytes(path, output.EncodeToPNG());
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(output);
        }
    }

    // The per-page damage map of the published bundle, pixel for pixel (same noise, same seeded
    // impacts per material name): RGB multiplies the clean colour as hit points fall, alpha is the
    // cut-out mask.
    private static Color32[] DamagePage(string materialName)
    {
        int width = Tile;
        int height = Tile;
        Color32[] damaged = new Color32[width * height];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            float broad = Mathf.PerlinNoise(x * 0.0217f + 11.3f, y * 0.0191f + 7.9f);
            float fine = Mathf.PerlinNoise(x * 0.113f + 31.7f, y * 0.097f + 19.1f);
            float abrasion = Mathf.SmoothStep(0.38f, 0.82f, broad * 0.72f + fine * 0.28f);
            float multiplier = Mathf.Lerp(0.72f, 0.98f, abrasion);
            damaged[y * width + x] = new Color(multiplier, multiplier, multiplier, 1f);
        }

        uint state = 2166136261u;
        foreach (char character in materialName)
            state = (state ^ character) * 16777619u;
        int impactCount = Mathf.Clamp(Mathf.RoundToInt(Mathf.Sqrt(width * height) / 42f), 18, 48);
        int minDimension = Mathf.Min(width, height);
        for (int impact = 0; impact < impactCount; impact++)
        {
            state = state * 1664525u + 1013904223u;
            int centerX = (int)(state % (uint)width);
            state = state * 1664525u + 1013904223u;
            int centerY = (int)(state % (uint)height);
            state = state * 1664525u + 1013904223u;
            float radius = Mathf.Max(3f, minDimension * Mathf.Lerp(0.0045f, 0.011f, (state & 0xffffu) / 65535f));
            int extent = Mathf.CeilToInt(radius * 2.4f);
            for (int offsetY = -extent; offsetY <= extent; offsetY++)
            for (int offsetX = -extent; offsetX <= extent; offsetX++)
            {
                int x = centerX + offsetX;
                int y = centerY + offsetY;
                if (x < 0 || x >= width || y < 0 || y >= height)
                    continue;
                float distance = Mathf.Sqrt(offsetX * offsetX + offsetY * offsetY) / radius;
                if (distance > 2.4f)
                    continue;
                int pixel = y * width + x;
                Color baseColor = damaged[pixel];
                Color mark;
                float blend;
                if (distance < 0.42f)
                {
                    mark = new Color(0.02f, 0.02f, 0.02f, 0.48f);
                    blend = 0.98f;
                }
                else if (distance < 0.72f)
                {
                    mark = Color.white;
                    blend = 0.78f * (1f - (distance - 0.42f) / 0.30f);
                }
                else
                {
                    mark = new Color(0.28f, 0.28f, 0.28f, 1f);
                    blend = 0.62f * Mathf.Pow(1f - (distance - 0.72f) / 1.68f, 2f);
                }
                damaged[pixel] = Color.Lerp(baseColor, mark, Mathf.Clamp01(blend));
            }
        }
        return damaged;
    }

    // Material properties are written to the serialized table by name, so they are stored whether
    // or not the placeholder copy of the shader declares them.
    private static SerializedProperty SavedEntry(SerializedObject serialized, string table, string propertyName)
    {
        SerializedProperty entries = serialized.FindProperty("m_SavedProperties." + table);
        if (entries == null || !entries.isArray)
            throw new InvalidOperationException(serialized.targetObject.name + " has no serialized " + table + " table.");
        for (int index = 0; index < entries.arraySize; index++)
        {
            SerializedProperty candidate = entries.GetArrayElementAtIndex(index);
            if (candidate.FindPropertyRelative("first").stringValue == propertyName)
                return candidate;
        }
        entries.InsertArrayElementAtIndex(entries.arraySize);
        SerializedProperty entry = entries.GetArrayElementAtIndex(entries.arraySize - 1);
        entry.FindPropertyRelative("first").stringValue = propertyName;
        return entry;
    }

    private static void SetSavedTexture(Material material, string propertyName, Texture texture)
    {
        if (texture == null)
            throw new InvalidOperationException(material.name + "." + propertyName + " has no texture.");
        SerializedObject serialized = new SerializedObject(material);
        SerializedProperty entry = SavedEntry(serialized, "m_TexEnvs", propertyName);
        entry.FindPropertyRelative("second.m_Texture").objectReferenceValue = texture;
        entry.FindPropertyRelative("second.m_Scale").vector2Value = Vector2.one;
        entry.FindPropertyRelative("second.m_Offset").vector2Value = Vector2.zero;
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }

    private static void SetSavedFloat(Material material, string propertyName, float value)
    {
        SerializedObject serialized = new SerializedObject(material);
        SavedEntry(serialized, "m_Floats", propertyName).FindPropertyRelative("second").floatValue = value;
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }

    // ---------------------------------------------------------------- meshes

    private static int PageOf(Material material)
    {
        if (material == null)
            return 0;
        string canonical = F117AircraftAssembler.CanonicalMaterialName(material.name) ?? material.name;
        int marker = canonical.IndexOf("F117_EXTERNAL_", StringComparison.OrdinalIgnoreCase);
        if (marker < 0 || canonical.Length != marker + "F117_EXTERNAL_".Length + 1)
            return 0;
        int page = canonical[canonical.Length - 1] - '0';
        return page >= 1 && page <= PageCount ? page : 0;
    }

    private static bool HasAncestor(Transform transform, Func<string, bool> match)
    {
        for (Transform current = transform; current != null; current = current.parent)
            if (match(current.name ?? string.Empty))
                return true;
        return false;
    }

    // The rules the plugin applied at run time (F117LiveryMaterialProfiles.Classify), as data.
    private static Group Classify(Renderer renderer, int page)
    {
        if (page == 0)
            return Group.Keep;
        Transform t = renderer.transform;
        if (renderer.name == F117AircraftAssembler.CanopyFrameName && page == 1)
            return Group.Skin;
        // The main-gear door linkage meshes (F117_Gear_<Side>_DoorPart_00x) hang under
        // F117_GearDoor_<Side>_Outer_Frame/_Outer_Rod but are gear accessories: only the door's own
        // meshes take body paint.
        if (page == 2 && !renderer.name.StartsWith("F117_Gear_", StringComparison.OrdinalIgnoreCase) &&
            HasAncestor(t, name => name.StartsWith("F117_GearDoor_", StringComparison.OrdinalIgnoreCase)))
            return Group.Skin;
        bool accessory = HasAncestor(t, name =>
            name.StartsWith("F117_Gear", StringComparison.OrdinalIgnoreCase) ||
            name.IndexOf("_BayLink_", StringComparison.OrdinalIgnoreCase) >= 0 ||
            name.IndexOf("_BayPart_", StringComparison.OrdinalIgnoreCase) >= 0 ||
            name.StartsWith("F117_DragChute", StringComparison.OrdinalIgnoreCase));
        bool excluded = HasAncestor(t, name =>
            name.IndexOf("Cockpit", StringComparison.OrdinalIgnoreCase) >= 0 ||
            name.IndexOf("Canopy", StringComparison.OrdinalIgnoreCase) >= 0 ||
            name.IndexOf("pilot", StringComparison.OrdinalIgnoreCase) >= 0 ||
            name.IndexOf("Weapon", StringComparison.OrdinalIgnoreCase) >= 0 ||
            name.IndexOf("Hardpoint", StringComparison.OrdinalIgnoreCase) >= 0);
        return accessory || excluded ? Group.Accessory : Group.Skin;
    }

    // Rewrites every renderer that uses an exterior page. Call on the assembled aircraft after
    // everything that reads the imported submeshes by material name (canopy paint, cockpit screen
    // extraction, underside overlays) and before the prefab is saved. Returns a summary line.
    internal static string ApplyToAircraft(GameObject root)
    {
        Material skin = AssetDatabase.LoadAssetAtPath<Material>(SkinMaterialPath);
        Material accessory = AssetDatabase.LoadAssetAtPath<Material>(AccessoryMaterialPath);
        if (skin == null || accessory == null)
            throw new InvalidOperationException("F117Skin.BuildAssets has not run.");

        var cache = new Dictionary<string, Mesh>(StringComparer.Ordinal);
        int skinRenderers = 0, accessoryRenderers = 0, notFirst = 0;
        foreach (MeshFilter filter in root.GetComponentsInChildren<MeshFilter>(true))
        {
            MeshRenderer renderer = filter.GetComponent<MeshRenderer>();
            Mesh mesh = filter.sharedMesh;
            if (renderer == null || mesh == null ||
                renderer.name.StartsWith(F117AircraftAssembler.ParadeFlagOverlayPrefix, StringComparison.Ordinal))
                continue;
            Material[] slots = renderer.sharedMaterials;
            int count = Math.Min(slots.Length, mesh.subMeshCount);
            int[] pages = new int[mesh.subMeshCount];
            Group[] groups = new Group[mesh.subMeshCount];
            for (int index = 0; index < count; index++)
            {
                pages[index] = PageOf(slots[index]);
                groups[index] = Classify(renderer, pages[index]);
            }
            bool anySkin = groups.Contains(Group.Skin);
            bool anyAccessory = groups.Contains(Group.Accessory);
            if (!anySkin && !anyAccessory)
                continue;

            string key = AssetDatabase.GetAssetPath(mesh) + "|" + mesh.name + "|" +
                string.Join(",", pages) + "|" + string.Join(",", groups.Select(group => (int)group));
            if (!cache.TryGetValue(key, out Mesh remapped))
            {
                remapped = Remap(mesh, pages, groups);
                AssetDatabase.CreateAsset(remapped, MeshRoot + "/" + cache.Count.ToString("D3") + "_" +
                    Blueprinter.BlueprinterAssets.SanitizeFileName(mesh.name) + ".asset");
                cache.Add(key, remapped);
            }
            filter.sharedMesh = remapped;

            var materials = new List<Material>();
            if (anySkin) materials.Add(skin);
            if (anyAccessory) materials.Add(accessory);
            for (int index = 0; index < mesh.subMeshCount; index++)
                if (groups[index] == Group.Keep)
                    materials.Add(index < slots.Length ? slots[index] : null);
            renderer.sharedMaterials = materials.ToArray();
            if (anySkin) skinRenderers++;
            if (anyAccessory) accessoryRenderers++;
            MeshCollider collider = filter.GetComponent<MeshCollider>();
            if (collider != null && collider.sharedMesh == mesh)
                notFirst++;
        }
        if (skinRenderers == 0)
            throw new InvalidOperationException("No F-117 renderer uses an exterior page material.");

        // Livery and damage only reach slot 0 of the renderers each part lists.
        var problems = new List<string>();
        foreach (Component part in FindComponents(root, "UnitPart").Concat(FindComponents(root, "AeroPart")).Distinct())
        {
            SerializedProperty renderers = new SerializedObject(part).FindProperty("damageMaterial.renderers");
            for (int index = 0; renderers != null && index < renderers.arraySize; index++)
            {
                Renderer listed = renderers.GetArrayElementAtIndex(index).objectReferenceValue as Renderer;
                if (listed == null ||
                    listed.name.StartsWith(F117AircraftAssembler.ParadeFlagOverlayPrefix, StringComparison.Ordinal))
                    continue;
                if (listed.sharedMaterials.Contains(skin) && listed.sharedMaterials[0] != skin)
                    problems.Add(part.name + "/" + listed.name);
            }
        }
        if (problems.Count > 0)
            throw new InvalidOperationException("Skin material is not in slot 0 of: " + string.Join(", ", problems));
        return cache.Count + " atlas meshes, " + skinRenderers + " skin renderers, " + accessoryRenderers +
            " accessory renderers, " + notFirst + " mesh colliders left on the imported mesh";
    }

    // The assembler still makes one material and one raw RGBA32 damage texture per page. Once the
    // renderers use the atlas nothing refers to them, but they would ship because they are in the
    // mod folder. Call after ApplyToAircraft, with the prefab still open.
    internal static int RemovePageAssets(GameObject root, string materialsRoot)
    {
        var inUse = new HashSet<Material>(root.GetComponentsInChildren<Renderer>(true)
            .SelectMany(renderer => renderer.sharedMaterials).Where(material => material != null));
        int removed = 0;
        foreach (string path in AssetDatabase.FindAssets("t:Material", new[] { materialsRoot })
                     .Select(AssetDatabase.GUIDToAssetPath).Distinct().ToArray())
        {
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material != null && PageOf(material) != 0 && !inUse.Contains(material) && AssetDatabase.DeleteAsset(path))
                removed++;
        }
        for (int page = 1; page <= PageCount; page++)
            if (AssetDatabase.DeleteAsset(materialsRoot + "/F117_F117_EXTERNAL_" + page + "_Damage.asset"))
                removed++;
        return removed;
    }

    private static Mesh Remap(Mesh source, int[] pages, Group[] groups)
    {
        int vertexCount = source.vertexCount;
        var uv = new List<Vector2>();
        source.GetUVs(0, uv);
        // F117_Gear_Left_Part_009 and its mirror Right_Part_010 have no UV layer. A mesh without UV0
        // samples UV (0,0), the page's corner texel; zero UVs keep that same texel inside the atlas.
        bool noUv = uv.Count == 0;
        if (noUv)
            uv.AddRange(Enumerable.Repeat(Vector2.zero, vertexCount));
        if (uv.Count != vertexCount)
            throw new InvalidOperationException(source.name + " has " + uv.Count + " UVs for " + vertexCount + " vertices.");

        const int kept = -1;
        int[] owner = new int[vertexCount];           // 0 unclaimed, -1 kept submesh, else page
        var duplicateOf = new List<int>();            // source vertex of every appended vertex
        var duplicates = new Dictionary<long, int>();
        var skinTriangles = new List<int>();
        var accessoryTriangles = new List<int>();
        var keptTriangles = new List<int[]>();

        for (int subMesh = 0; subMesh < source.subMeshCount; subMesh++)
        {
            if (source.GetTopology(subMesh) != MeshTopology.Triangles)
                throw new InvalidOperationException(source.name + " submesh " + subMesh + " is not a triangle list.");
            if (groups[subMesh] != Group.Keep)
                continue;
            int[] triangles = source.GetTriangles(subMesh);
            foreach (int index in triangles)
                owner[index] = kept;
            keptTriangles.Add(triangles);
        }
        for (int subMesh = 0; subMesh < source.subMeshCount; subMesh++)
        {
            if (groups[subMesh] == Group.Keep)
                continue;
            int page = pages[subMesh];
            List<int> output = groups[subMesh] == Group.Skin ? skinTriangles : accessoryTriangles;
            foreach (int index in source.GetTriangles(subMesh))
            {
                int target = index;
                if (owner[index] == 0 || owner[index] == page)
                {
                    if (owner[index] == 0)
                    {
                        Vector2 original = uv[index];
                        // A page that tiles cannot be packed into an atlas.
                        if (original.x < -0.002f || original.x > 1.002f || original.y < -0.002f || original.y > 1.002f)
                            throw new InvalidOperationException(source.name + " uses UV " + original +
                                " outside 0..1 on exterior page " + page + ".");
                        uv[index] = AtlasUv(page, original);
                        owner[index] = page;
                    }
                }
                else
                {
                    // Shared with another page or with a submesh that keeps its own UVs.
                    long duplicateKey = ((long)index << 8) | (uint)page;
                    if (!duplicates.TryGetValue(duplicateKey, out target))
                    {
                        target = vertexCount + duplicateOf.Count;
                        duplicateOf.Add(index);
                        duplicates.Add(duplicateKey, target);
                    }
                }
                output.Add(target);
            }
        }

        // Appended vertices take the source vertex's original UV, read before it was rewritten.
        var originalUv = new List<Vector2>();
        source.GetUVs(0, originalUv);
        if (noUv)
            originalUv.AddRange(Enumerable.Repeat(Vector2.zero, vertexCount));
        foreach (KeyValuePair<long, int> entry in duplicates.OrderBy(pair => pair.Value))
            uv.Add(AtlasUv((int)(entry.Key & 0xff), originalUv[(int)(entry.Key >> 8)]));

        int total = vertexCount + duplicateOf.Count;
        Mesh mesh = new Mesh
        {
            name = source.name + "_Atlas",
            indexFormat = total > ushort.MaxValue ? IndexFormat.UInt32 : source.indexFormat
        };
        mesh.SetVertices(Extend(source.vertices, duplicateOf));
        if (source.HasVertexAttribute(VertexAttribute.Normal))
            mesh.SetNormals(Extend(source.normals, duplicateOf));
        if (source.HasVertexAttribute(VertexAttribute.Tangent))
            mesh.SetTangents(Extend(source.tangents, duplicateOf));
        if (source.HasVertexAttribute(VertexAttribute.Color))
            mesh.SetColors(Extend(source.colors32, duplicateOf));
        mesh.SetUVs(0, uv);
        for (int channel = 1; channel < 8; channel++)
        {
            VertexAttribute attribute = VertexAttribute.TexCoord0 + channel;
            if (!source.HasVertexAttribute(attribute))
                continue;
            var values = new List<Vector4>();
            source.GetUVs(channel, values);
            foreach (int index in duplicateOf)
                values.Add(values[index]);
            int dimension = source.GetVertexAttributeDimension(attribute);
            if (dimension <= 2)
                mesh.SetUVs(channel, values.Select(value => (Vector2)value).ToList());
            else if (dimension == 3)
                mesh.SetUVs(channel, values.Select(value => (Vector3)value).ToList());
            else
                mesh.SetUVs(channel, values);
        }

        var subMeshes = new List<IList<int>>();
        if (skinTriangles.Count > 0) subMeshes.Add(skinTriangles);
        if (accessoryTriangles.Count > 0) subMeshes.Add(accessoryTriangles);
        subMeshes.AddRange(keptTriangles);
        mesh.subMeshCount = subMeshes.Count;
        for (int subMesh = 0; subMesh < subMeshes.Count; subMesh++)
            mesh.SetTriangles(subMeshes[subMesh].ToArray(), subMesh, false);
        mesh.bounds = source.bounds;
        mesh.UploadMeshData(false);
        return mesh;
    }

    private static List<T> Extend<T>(T[] values, List<int> duplicateOf)
    {
        var result = new List<T>(values.Length + duplicateOf.Count);
        result.AddRange(values);
        foreach (int index in duplicateOf)
            result.Add(values[index]);
        return result;
    }

    // ---------------------------------------------------------------- liveries

    // Creates the LiveryData assets and fills AircraftParameters.liveries the way stock aircraft
    // and the other mods do: display name, optional Faction placeholder, and the livery asset's
    // GUID in assetReference (the Mod Builder lists it under the manifest's Addressables).
    internal static void ConfigureLiveries(SerializedObject parameters)
    {
        Type liveryType = FindType("LiveryData");
        if (liveryType == null || !typeof(ScriptableObject).IsAssignableFrom(liveryType))
            throw new InvalidOperationException("LiveryData is not a ScriptableObject type.");

        SerializedProperty list = Require(parameters, "liveries");
        list.arraySize = Liveries.Length;
        for (int index = 0; index < Liveries.Length; index++)
        {
            LiverySpec spec = Liveries[index];
            Texture2D texture = Load(spec.TexturePath);
            string path = LiveryPath(spec);
            if (AssetDatabase.LoadMainAssetAtPath(path) != null)
                AssetDatabase.DeleteAsset(path);

            ScriptableObject livery = ScriptableObject.CreateInstance(liveryType);
            livery.name = spec.AssetName;
            SerializedObject data = new SerializedObject(livery);
            Set(data, "Texture", texture);
            Set(data, "Glossiness", spec.Glossiness);
            // Colors stay empty (Colors[0] would tint colourable mounts,
            // WeaponManager.UpdateColorables; the F-117 carries its stores internally).
            Size(data, "Colors", 0);
            data.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.CreateAsset(livery, path);

            string guid = AssetDatabase.AssetPathToGUID(path);
            if (string.IsNullOrEmpty(guid))
                throw new InvalidOperationException(path + " has no asset GUID.");
            SerializedProperty entry = list.GetArrayElementAtIndex(index);
            SetString(entry, "name", spec.DisplayName);
            Set(entry, "faction", spec.Faction == null ? null : F117Blueprinter.GameAsset(spec.Faction, "Faction"));
            SerializedProperty reference = Require(entry, "assetReference");
            Require(reference, "m_AssetGUID").stringValue = guid;
            Require(reference, "m_SubObjectName").stringValue = string.Empty;
            Require(reference, "m_SubObjectType").stringValue = string.Empty;
        }
    }

    // ---------------------------------------------------------------- checks

    // What F117ContractValidator should assert about the skin once this is wired in.
    internal static string[] Validate(GameObject prefab)
    {
        var failures = new List<string>();
        Material skin = AssetDatabase.LoadAssetAtPath<Material>(SkinMaterialPath);
        if (skin == null || skin.shader == null || skin.shader.name != StockShaderName ||
            !Blueprinter.BlueprinterAssets.IsGameAssetPath(AssetDatabase.GetAssetPath(skin.shader)))
            failures.Add("F117_Skin does not use the game's AircraftSkin shader placeholder");
        else
        {
            SerializedProperty textures = new SerializedObject(skin).FindProperty("m_SavedProperties.m_TexEnvs");
            foreach (string slot in new[] { "_Basecolor", "_Normal", "_Metallic", "_AO", "_BasecolorDmg", "_NormalDmg", "_Livery" })
            {
                UnityEngine.Object value = null;
                for (int index = 0; index < textures.arraySize; index++)
                    if (textures.GetArrayElementAtIndex(index).FindPropertyRelative("first").stringValue == slot)
                        value = textures.GetArrayElementAtIndex(index).FindPropertyRelative("second.m_Texture").objectReferenceValue;
                if (value == null || !AssetDatabase.GetAssetPath(value).StartsWith(SkinRoot + "/", StringComparison.Ordinal))
                    failures.Add("F117_Skin " + slot + " is not a texture from " + SkinRoot);
            }
        }
        foreach (string raw in F117TextureImport.RawTextureAssets(F117Blueprinter.ModRoot))
        {
            // The 16 x 4 radar-chaff glint (F117AircraftAssembler) is a raw asset of 256 bytes; only
            // image-sized raw textures are a size problem.
            Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(raw);
            if (texture != null && texture.width * texture.height <= 64)
                continue;
            failures.Add("uncompressed raw texture asset in the mod folder: " + raw);
        }
        foreach (string key in F117AircraftAssembler.ParadeFlagFinishKeys)
            if (AssetDatabase.LoadAssetAtPath<Texture2D>(F117AircraftAssembler.ParadeFlagTexturePath(key)) == null)
                failures.Add("Farewell Flag texture " + F117AircraftAssembler.ParadeFlagTexturePath(key) + " is missing");
        foreach (LiverySpec spec in Liveries)
        {
            UnityEngine.Object livery = AssetDatabase.LoadMainAssetAtPath(LiveryPath(spec));
            SerializedProperty texture = livery == null ? null : new SerializedObject(livery).FindProperty("Texture");
            if (texture == null || texture.objectReferenceValue == null)
                failures.Add(spec.AssetName + " has no livery texture");
        }
        if (prefab != null)
            foreach (Renderer renderer in prefab.GetComponentsInChildren<Renderer>(true))
                foreach (Material material in renderer.sharedMaterials)
                    if (material != null && PageOf(material) != 0)
                        failures.Add(renderer.name + " still uses the per-page material " + material.name);
        return failures.Distinct().ToArray();
    }
}
