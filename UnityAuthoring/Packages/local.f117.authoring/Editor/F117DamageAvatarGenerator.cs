using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

// The F-117's damage diagram (bottom-right status display), drawn from the built aircraft in the style
// of the stock diagrams: a black panel with light outline art of every damage section (black is
// invisible under the stock additive UI material), and one filled shape per damage part that
// StatusDisplay tints yellow to red and fades in as the part is damaged.
//   F117_Damage.png              the panel: section outlines in white, engine bays in grey
//   DamageSections/<part>.png    one filled shape per AeroPart (F117NativeUi.SectionPath)
// The planform is the parts' own exterior triangles seen from above, at one uniform scale (nose up,
// pilot's left on the left). The two engine parts have no exterior mesh: their shape is the engine
// installation (intake duct, F404, exhaust duct) placed from the engine part's damage collider.
public static class F117DamageAvatarGenerator
{
    private const string BuiltPrefabPath = F117Blueprinter.GeneratedRoot + "/F117A_Nighthawk.prefab";
    private const string BackgroundPath = F117NativeUi.DamagePath;
    private const string OutputRoot = F117NativeUi.DamageSectionsRoot;
    private const int OutputSize = 512;
    private const int Supersample = 4;
    // Margin and outline width were tuned on a 256 px image; they scale with it.
    private const int Margin = 6 * OutputSize / 256;
    private const int OutlineWidth = OutputSize / 256;
    private const float MinimumProjectedTriangleArea = 0.0000001f;
    // Status-display units per image pixel: the image fills the 260 x 260 status root.
    private const float StatusUnitsPerPixel = 260f / OutputSize;

    // Engine installation relative to the centre of the engine part's box collider (the F404 core),
    // in metres: from the intake lip forward to the exhaust slot aft, and the duct width, whose centre
    // lies slightly inboard of the core. Measured on the production model (cockpit-polish damage notes).
    private const float EngineForward = 8.15f;
    private const float EngineAft = 2.25f;
    private const float EngineInboard = 0.145f;
    private const float EngineHalfWidth = 0.575f;

    private static readonly Color32 SectionFill = new Color32(230, 230, 230, 255);
    private static readonly Color32 PanelColour = new Color32(0, 0, 0, 255);
    private static readonly Color32 OutlineColour = new Color32(235, 235, 235, 255);
    private static readonly Color32 EngineOutlineColour = new Color32(150, 150, 150, 255);

    private static readonly string[] PartNames =
    {
        "F117_CentralBody", "F117_Wing_Left", "F117_Wing_Right",
        "F117_Elevon_L_Inner", "F117_Elevon_L_Outer",
        "F117_Elevon_R_Inner", "F117_Elevon_R_Outer",
        "F117_Rudder_L", "F117_Rudder_R",
        "F117_Engine_Left", "F117_Engine_Right"
    };
    private static readonly string[] EngineParts = { "F117_Engine_Left", "F117_Engine_Right" };

    // Where the two engine-fire lamps go (status-display units from the centre, y up): over each
    // engine core, left engine first. Set by Generate; F117NativeUi.CreateStatusDisplay places them.
    internal static Vector2[] EngineFirePositions { get; private set; }

    private readonly struct PlanformTriangle
    {
        internal readonly Vector2 A;
        internal readonly Vector2 B;
        internal readonly Vector2 C;

        internal PlanformTriangle(Vector2 a, Vector2 b, Vector2 c)
        {
            A = a;
            B = b;
            C = c;
        }
    }

    private sealed class DamageSection
    {
        internal readonly string Name;
        internal readonly bool Engine;
        internal readonly List<PlanformTriangle> Triangles = new List<PlanformTriangle>();
        internal Vector2 Min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
        internal Vector2 Max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
        internal Vector2 Core;

        internal DamageSection(string name)
        {
            Name = name;
            Engine = EngineParts.Contains(name);
        }

        internal void Add(Vector2 a, Vector2 b, Vector2 c)
        {
            if (Mathf.Abs(Cross(b - a, c - a)) <= MinimumProjectedTriangleArea)
                return;
            Triangles.Add(new PlanformTriangle(a, b, c));
            Min = Vector2.Min(Min, Vector2.Min(a, Vector2.Min(b, c)));
            Max = Vector2.Max(Max, Vector2.Max(a, Vector2.Max(b, c)));
        }
    }

    // Planform metres (x right, y forward) to supersampled image pixels (y up, nose at the top).
    private sealed class Mapping
    {
        internal float PixelsPerMetre;
        internal Vector2 Centre;

        internal Vector2 ToPixel(Vector2 metres) =>
            new Vector2(OutputSize * 0.5f + (metres.x - Centre.x) * PixelsPerMetre,
                        OutputSize * 0.5f + (metres.y - Centre.y) * PixelsPerMetre);

        internal Vector2 ToHigh(Vector2 metres) => ToPixel(metres) * Supersample;

        internal Vector2 ToStatus(Vector2 metres) =>
            (ToPixel(metres) - new Vector2(OutputSize * 0.5f, OutputSize * 0.5f)) * StatusUnitsPerPixel;
    }

    [MenuItem("F-117A Nighthawk/Generate Exact Damage Avatar")]
    public static void GenerateFromBuiltPrefab()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(BuiltPrefabPath);
        if (prefab == null)
            throw new FileNotFoundException("Build the F-117 prefab before generating its damage avatar.", BuiltPrefabPath);
        GameObject instance = PrefabUtility.LoadPrefabContents(BuiltPrefabPath);
        try
        {
            Generate(instance);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(instance);
        }
    }

    public static void Generate(GameObject aircraft)
    {
        if (aircraft == null)
            throw new ArgumentNullException(nameof(aircraft));

        DamageSection[] sections = PartNames.Select(name => BuildSection(aircraft.transform, name)).ToArray();
        DamageSection[] exterior = sections.Where(section => !section.Engine).ToArray();
        Vector2 min = exterior.Aggregate(new Vector2(float.PositiveInfinity, float.PositiveInfinity), (m, s) => Vector2.Min(m, s.Min));
        Vector2 max = exterior.Aggregate(new Vector2(float.NegativeInfinity, float.NegativeInfinity), (m, s) => Vector2.Max(m, s.Max));
        Vector2 span = max - min;
        if (!Finite(span.x) || !Finite(span.y) || span.x < 1f || span.y < 1f)
            throw new InvalidOperationException("The F-117 damage planform is invalid: " + min.ToString("F3") + ".." + max.ToString("F3") + ".");
        var mapping = new Mapping
        {
            PixelsPerMetre = (OutputSize - 2 * Margin) / Mathf.Max(span.x, span.y),
            Centre = (min + max) * 0.5f
        };

        Directory.CreateDirectory(OutputRoot);
        RemoveObsoleteMasks();

        int high = OutputSize * Supersample;
        var coverage = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (DamageSection section in exterior)
        {
            var target = new byte[high * high];
            foreach (PlanformTriangle triangle in section.Triangles)
                RasterizeTriangle(target, high, mapping.ToHigh(triangle.A), mapping.ToHigh(triangle.B), mapping.ToHigh(triangle.C));
            coverage[section.Name] = target;
        }
        byte[] body = coverage["F117_CentralBody"];
        foreach (DamageSection engine in sections.Where(section => section.Engine))
        {
            var target = new byte[high * high];
            foreach (PlanformTriangle triangle in EngineInstallation(engine))
                RasterizeTriangle(target, high, mapping.ToHigh(triangle.A), mapping.ToHigh(triangle.B), mapping.ToHigh(triangle.C));
            // Inside the fuselage outline only: the installation is buried in the central body.
            for (int index = 0; index < target.Length; index++)
                if (body[index] == 0)
                    target[index] = 0;
            coverage[engine.Name] = target;
        }

        var counts = new Dictionary<string, int[]>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, byte[]> pair in coverage)
            counts[pair.Key] = Downsample(pair.Value);

        var visible = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (string name in PartNames)
        {
            int[] covered = counts[name];
            var pixels = new Color32[OutputSize * OutputSize];
            int lit = 0;
            for (int index = 0; index < pixels.Length; index++)
            {
                if (covered[index] == 0)
                    continue;
                byte alpha = (byte)Mathf.RoundToInt(255f * covered[index] / (Supersample * Supersample));
                pixels[index] = new Color32(SectionFill.r, SectionFill.g, SectionFill.b, alpha);
                if (covered[index] * 2 >= Supersample * Supersample)
                    lit++;
            }
            visible[name] = lit;
            if (lit < 12)
                throw new InvalidOperationException(name + " damage shape covers only " + lit + " pixels of the diagram.");
            WritePng(OutputRoot + "/" + name + ".png", pixels);
        }

        WritePng(BackgroundPath, Panel(counts));

        EngineFirePositions = sections.Where(section => section.Engine)
            .Select(section => mapping.ToStatus(section.Core)).ToArray();

        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        foreach (string name in PartNames)
            F117NativeUi.ConfigureDiagramSprite(OutputRoot + "/" + name + ".png");
        F117NativeUi.ConfigureDiagramSprite(BackgroundPath);
        AssetDatabase.SaveAssets();
        Debug.Log("F-117 damage diagram generated: planform " + min.ToString("F2") + ".." + max.ToString("F2") +
            " m at " + mapping.PixelsPerMetre.ToString("F3") + " px/m; " +
            string.Join(", ", sections.Select(section => section.Name + "=" + section.Triangles.Count + "t/" + visible[section.Name] + "px")) +
            "; engine-fire lamps at " + string.Join(", ", EngineFirePositions.Select(position => position.ToString("F1"))));
    }

    private static void RemoveObsoleteMasks()
    {
        var expected = new HashSet<string>(PartNames.Select(name => name + ".png"), StringComparer.OrdinalIgnoreCase);
        foreach (string file in Directory.GetFiles(OutputRoot, "*.png", SearchOption.TopDirectoryOnly))
        {
            if (expected.Contains(Path.GetFileName(file)))
                continue;
            string assetPath = file.Replace('\\', '/');
            int assetsIndex = assetPath.IndexOf("Assets/", StringComparison.OrdinalIgnoreCase);
            if (assetsIndex < 0 || !AssetDatabase.DeleteAsset(assetPath.Substring(assetsIndex)))
                throw new IOException("Could not remove obsolete damage mask: " + file);
        }
    }

    // Black panel; the outline of every exterior section (where the topmost section changes, in
    // PartNames order: wings over the body, elevons over the wings, rudders last) in white; the two
    // engine installations outlined in grey underneath.
    private static Color32[] Panel(Dictionary<string, int[]> counts)
    {
        int half = Supersample * Supersample / 2;
        var label = new int[OutputSize * OutputSize];
        for (int part = 0; part < PartNames.Length; part++)
        {
            if (EngineParts.Contains(PartNames[part]))
                continue;
            int[] covered = counts[PartNames[part]];
            for (int index = 0; index < label.Length; index++)
                if (covered[index] >= half)
                    label[index] = part + 1;
        }
        var pixels = Enumerable.Repeat(PanelColour, OutputSize * OutputSize).ToArray();
        foreach (string engine in EngineParts)
        {
            int[] covered = counts[engine];
            for (int y = 0; y < OutputSize; y++)
            for (int x = 0; x < OutputSize; x++)
                if (covered[y * OutputSize + x] >= half && Neighbours(x, y).Any(n => n < 0 || counts[engine][n] < half))
                    pixels[y * OutputSize + x] = EngineOutlineColour;
        }
        for (int y = 0; y < OutputSize; y++)
        for (int x = 0; x < OutputSize; x++)
        {
            int own = label[y * OutputSize + x];
            if (own != 0 && Neighbours(x, y).Any(n => (n < 0 ? 0 : label[n]) != own))
                pixels[y * OutputSize + x] = OutlineColour;
        }
        return pixels;
    }

    // The pixels up to OutlineWidth away along each axis (-1 past the edge), so outlines keep the
    // same width on screen at any OutputSize.
    private static IEnumerable<int> Neighbours(int x, int y)
    {
        for (int d = 1; d <= OutlineWidth; d++)
        {
            yield return x + d < OutputSize ? y * OutputSize + x + d : -1;
            yield return x - d >= 0 ? y * OutputSize + x - d : -1;
            yield return y + d < OutputSize ? (y + d) * OutputSize + x : -1;
            yield return y - d >= 0 ? (y - d) * OutputSize + x : -1;
        }
    }

    private static int[] Downsample(byte[] high)
    {
        int size = OutputSize * Supersample;
        var result = new int[OutputSize * OutputSize];
        for (int y = 0; y < OutputSize; y++)
        for (int x = 0; x < OutputSize; x++)
        {
            int covered = 0;
            for (int sy = 0; sy < Supersample; sy++)
            for (int sx = 0; sx < Supersample; sx++)
                if (high[(y * Supersample + sy) * size + x * Supersample + sx] != 0)
                    covered++;
            result[y * OutputSize + x] = covered;
        }
        return result;
    }

    private static IEnumerable<PlanformTriangle> EngineInstallation(DamageSection engine)
    {
        float inward = engine.Core.x < 0f ? 1f : -1f;
        float centreX = engine.Core.x + inward * EngineInboard;
        var a = new Vector2(centreX - EngineHalfWidth, engine.Core.y - EngineAft);
        var b = new Vector2(centreX + EngineHalfWidth, engine.Core.y - EngineAft);
        var c = new Vector2(centreX + EngineHalfWidth, engine.Core.y + EngineForward);
        var d = new Vector2(centreX - EngineHalfWidth, engine.Core.y + EngineForward);
        yield return new PlanformTriangle(a, b, c);
        yield return new PlanformTriangle(a, c, d);
    }

    private static DamageSection BuildSection(Transform aircraftRoot, string name)
    {
        Transform part = name == "F117_CentralBody" &&
                         (aircraftRoot.name == "F117_CentralBody" ||
                          aircraftRoot.name.StartsWith("F117A_Nighthawk", StringComparison.Ordinal))
            ? aircraftRoot
            : aircraftRoot.GetComponentsInChildren<Transform>(true)
                .FirstOrDefault(transform => transform.name == name);
        if (part == null)
            throw new InvalidOperationException("Cannot draw the damage diagram; missing part " + name + ".");

        var section = new DamageSection(name);
        if (section.Engine)
        {
            BoxCollider collider = part.GetComponent<BoxCollider>();
            if (collider == null)
                throw new InvalidOperationException(name + " has no box damage collider to place its engine installation from.");
            Vector3 core = aircraftRoot.InverseTransformPoint(part.TransformPoint(collider.center));
            section.Core = new Vector2(core.x, core.z);
            foreach (PlanformTriangle triangle in EngineInstallation(section))
                section.Add(triangle.A, triangle.B, triangle.C);
            return section;
        }
        foreach (Renderer renderer in DamageRenderers(part))
            AddRenderer(section, renderer, aircraftRoot);
        if (section.Triangles.Count == 0)
            throw new InvalidOperationException(name + " has no exterior damage geometry to draw.");
        return section;
    }

    private static IEnumerable<Renderer> DamageRenderers(Transform part)
    {
        foreach (Component component in part.GetComponents<Component>())
        {
            if (component == null)
                continue;
            SerializedObject data = new SerializedObject(component);
            SerializedProperty damageMaterial = data.FindProperty("damageMaterial");
            SerializedProperty renderers = damageMaterial?.FindPropertyRelative("renderers");
            if (renderers == null || !renderers.isArray)
                continue;
            for (int index = 0; index < renderers.arraySize; index++)
                if (renderers.GetArrayElementAtIndex(index).objectReferenceValue is Renderer renderer && renderer != null)
                    yield return renderer;
            yield break;
        }
    }

    private static void AddRenderer(DamageSection section, Renderer renderer, Transform aircraftRoot)
    {
        Mesh mesh = null;
        bool temporary = false;
        MeshFilter filter = renderer.GetComponent<MeshFilter>();
        if (filter != null)
            mesh = filter.sharedMesh;
        else if (renderer is SkinnedMeshRenderer skinned)
        {
            mesh = new Mesh { name = renderer.name + "_DamageAvatarBake" };
            skinned.BakeMesh(mesh);
            temporary = true;
        }
        if (mesh == null)
            throw new InvalidOperationException(section.Name + " owns renderer " + renderer.name +
                " without mesh geometry.");

        try
        {
            Vector3[] vertices = mesh.vertices;
            Matrix4x4 toAircraft = aircraftRoot.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
            Material[] materials = renderer.sharedMaterials;
            for (int subMesh = 0; subMesh < mesh.subMeshCount; subMesh++)
            {
                // Structural caps inside the airframe are not part of the outside shape.
                if (subMesh < materials.Length && materials[subMesh] != null &&
                    materials[subMesh].name.IndexOf("AircraftStructure", StringComparison.OrdinalIgnoreCase) >= 0)
                    continue;
                int[] triangles = mesh.GetTriangles(subMesh);
                for (int index = 0; index < triangles.Length; index += 3)
                {
                    Vector3 a = toAircraft.MultiplyPoint3x4(vertices[triangles[index]]);
                    Vector3 b = toAircraft.MultiplyPoint3x4(vertices[triangles[index + 1]]);
                    Vector3 c = toAircraft.MultiplyPoint3x4(vertices[triangles[index + 2]]);
                    section.Add(new Vector2(a.x, a.z), new Vector2(b.x, b.z), new Vector2(c.x, c.z));
                }
            }
        }
        finally
        {
            if (temporary)
                UnityEngine.Object.DestroyImmediate(mesh);
        }
    }

    private static void RasterizeTriangle(byte[] target, int size, Vector2 a, Vector2 b, Vector2 c)
    {
        float area = Cross(b - a, c - a);
        if (Mathf.Abs(area) < 0.0001f)
            return;
        int minX = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x))), 0, size - 1);
        int maxX = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(a.x, Mathf.Max(b.x, c.x))), 0, size - 1);
        int minY = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(a.y, Mathf.Min(b.y, c.y))), 0, size - 1);
        int maxY = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(a.y, Mathf.Max(b.y, c.y))), 0, size - 1);
        bool positive = area > 0f;
        for (int y = minY; y <= maxY; y++)
        for (int x = minX; x <= maxX; x++)
        {
            Vector2 point = new Vector2(x + 0.5f, y + 0.5f);
            float first = Cross(b - a, point - a);
            float second = Cross(c - b, point - b);
            float third = Cross(a - c, point - c);
            if (positive ? first >= -0.0001f && second >= -0.0001f && third >= -0.0001f
                         : first <= 0.0001f && second <= 0.0001f && third <= 0.0001f)
                target[y * size + x] = 255;
        }
    }

    // Writes only when the pixels changed, so a rebuild leaves identical files untouched.
    private static void WritePng(string path, Color32[] pixels)
    {
        Texture2D texture = new Texture2D(OutputSize, OutputSize, TextureFormat.RGBA32, false, true)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };
        try
        {
            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            byte[] png = texture.EncodeToPNG();
            byte[] existing = File.Exists(path) ? File.ReadAllBytes(path) : null;
            if (existing == null || !existing.SequenceEqual(png))
                File.WriteAllBytes(path, png);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(texture);
        }
    }

    private static float Cross(Vector2 first, Vector2 second) =>
        first.x * second.y - first.y * second.x;

    private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
}
