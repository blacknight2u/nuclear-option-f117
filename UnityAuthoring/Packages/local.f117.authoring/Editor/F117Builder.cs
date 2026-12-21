using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using static F117AuthoringUtil;

public static class F117Builder
{
    private const string ModRoot = F117Blueprinter.ModRoot;
    // SWITCH POINT: the project's model file keeps this path and its existing .meta (GUID and
    // import settings). The approved model (the file F117ContractValidator.ActiveModel names) is
    // copied OVER this file; the .meta is never replaced. Which model it must be is pinned by
    // F117ContractValidator.ActiveModel (byte hash, checked in EnsureAssets), and its hinge file is
    // F117Hinges.HingesPath.
    internal const string ModelPath = ModRoot + "/Models/F117_Production.fbx";
    private const string IconPath = ModRoot + "/UI/F117_Icon.png";
    private const string TexturesRoot = ModRoot + "/Textures";
    // Shipped finish texture still read from the mod folder (Farewell Flag _Metallic).
    private static readonly string[] FinishTexturePaths = { TexturesRoot + "/F117_Mirror_MS.png" };
    // Build inputs, outside the mod folder (the Mod Builder ships everything under it): the seven
    // exterior pages the skin atlas is packed from, and the Farewell Flag artwork the two tinted
    // flag textures are made from.
    private static readonly string[] BuildInputPaths = Enumerable.Range(1, F117Skin.PageCount)
        .SelectMany(index => new[] { "_albedo", "_normal", "_occlusion", "_ms" }
            .Select(suffix => F117Skin.SourceRoot + "/f117_ext_" + index + suffix + ".png"))
        .Concat(new[] { F117AircraftAssembler.ParadeFlagSourcePath, F117Skin.SourceRoot + "/F117_ParadeFlag.png" })
        .ToArray();
    private const string GeneratedRoot = F117Blueprinter.GeneratedRoot;
    private const string MaterialsRoot = GeneratedRoot + "/Materials";
    private const string PrefabPath = GeneratedRoot + "/F117A_Nighthawk.prefab";
    private const string DefinitionPath = GeneratedRoot + "/F117A_Nighthawk_Definition.asset";
    private const string ParametersPath = GeneratedRoot + "/F117A_Nighthawk_Parameters.asset";
    private const string AircraftKey = "blacknight2u_F117A_Nighthawk";
    private const string AircraftName = F117Blueprinter.DisplayName;
    // The bundle's mod version; the plugin ships the same version.
    private const string Version = "0.9.0";
    internal const float DefaultFuelRatio = 0.25f;

    // The stock engine-fire lamps on the damage diagram.
    internal static readonly bool EngineFireIndicators = true;

    private static readonly F117Blueprinter.HangarSpec[] Hangars =
    {
        // shelter1 spawns before opening its doors. Its 19.54 m closed
        // interior cannot contain this mesh's 20.65 m nose-to-tail span;
        // at the stock spawn point the rudders intersect the rear door.
        new F117Blueprinter.HangarSpec("revetment1", "revetment1"),
        new F117Blueprinter.HangarSpec("hangar_med", "hangar_med"),
        new F117Blueprinter.HangarSpec("fleetCarrier1", "hangar_R1", "hangar_R2", "hangar_R3"),
        new F117Blueprinter.HangarSpec("AssaultCarrier1", "hangar_R1", "hangar_R2", "hangar_R3")
    };

    private sealed class WeaponLoadoutSpec
    {
        internal readonly string AssetName;
        internal readonly string DisplayName;
        internal readonly float FuelRatio;
        // Extended mounts only: the normal bay mount this one carries more than.
        internal readonly string Replaces;

        internal WeaponLoadoutSpec(string assetName, string displayName, float fuelRatio = DefaultFuelRatio,
            string replaces = null)
        {
            AssetName = assetName;
            DisplayName = displayName;
            FuelRatio = fuelRatio;
            Replaces = replaces;
        }
    }

    private static readonly WeaponLoadoutSpec[] WeaponLoadouts =
    {
        new WeaponLoadoutSpec("bomb_125_internalx4", "8× PAB-125"),
        new WeaponLoadoutSpec("bomb_glide1_quad_internal", "8× PAB-80LR"),
        new WeaponLoadoutSpec("AGM1_quad_internal", "8× AGM-48"),
        new WeaponLoadoutSpec("bomb_250_internalx2", "4× PAB-250"),
        new WeaponLoadoutSpec("bomb_500_internal", "2× GPO-500"),
        new WeaponLoadoutSpec("bomb_penetrator1", "2× GPO-2P Auger"),
        new WeaponLoadoutSpec("AGM_heavy_internal", "2× AGM-68"),
        new WeaponLoadoutSpec("ARM1_single", "2× ARAD-116"),
        new WeaponLoadoutSpec("AAM1_double_internal", "4× MMR-S3"),
        new WeaponLoadoutSpec("AAM2_double_internal", "4× AAM-29 Scythe"),
        new WeaponLoadoutSpec("CruiseMissile1_internal", "2× ALM-C450"),
        new WeaponLoadoutSpec("nuclearBomb1_internal", "2× GPO-N (1.5 kt)"),
        new WeaponLoadoutSpec("bomb_250_glide_internalx2", "4× PAB-250LR"),
        new WeaponLoadoutSpec("bomb_500_glide_internalx1", "2× GBM-500LR"),
        new WeaponLoadoutSpec("bomb_cluster1_single_internal", "2× CBO-400"),
        new WeaponLoadoutSpec("ARM2_single_internal", "2× ARAD-45"),
        new WeaponLoadoutSpec("AShM2_internal_single", "2× AGM-99"),
        new WeaponLoadoutSpec("AShM3_single", "2× Tusko-B"),
        new WeaponLoadoutSpec("nuclearBomb1_strategic_internal", "2× GPO-N (250 kt)")
    };

    // The options of "Left/Right Weapon Bay Extended" (F117Jammer sets 3 and 4), after Empty: one
    // larger mount per weapon for one bay, used when the jammer is out. Each must carry more than
    // the normal mount it replaces (Replaces; the build checks the ammo). Each is also a preset
    // with this mount in both extended sets and nothing else, so a faction that restricts the pod
    // still leaves the AI valid presets. The display name is the total for both bays.
    private static readonly WeaponLoadoutSpec[] ExtendedBayLoadouts =
    {
        new WeaponLoadoutSpec("bomb_125_internalx6", "12× PAB-125", replaces: "bomb_125_internalx4"),
        new WeaponLoadoutSpec("bomb_glide1_six_internal", "12× PAB-80LR", replaces: "bomb_glide1_quad_internal"),
        new WeaponLoadoutSpec("F117_AGM48_x8_internal", "16× AGM-48", replaces: "AGM1_quad_internal"),
        new WeaponLoadoutSpec("F117_PAB250_x4_internal", "8× PAB-250", replaces: "bomb_250_internalx2"),
        new WeaponLoadoutSpec("bomb_500_internalx2", "4× GPO-500", replaces: "bomb_500_internal"),
        new WeaponLoadoutSpec("ARM1_internalx2", "4× ARAD-116", replaces: "ARM1_single"),
        new WeaponLoadoutSpec("F117_MMRS3_x4_internal", "8× MMR-S3", replaces: "AAM1_double_internal"),
        new WeaponLoadoutSpec("F117_AAM29_x4_internal", "8× AAM-29 Scythe", replaces: "AAM2_double_internal"),
        new WeaponLoadoutSpec("nuclearBomb1_internalx2", "4× GPO-N (1.5 kt)", replaces: "nuclearBomb1_internal"),
        new WeaponLoadoutSpec("F117_PAB250LR_x4_internal", "8× PAB-250LR", replaces: "bomb_250_glide_internalx2"),
        new WeaponLoadoutSpec("F117_GBM500LR_x2_internal", "4× GBM-500LR", replaces: "bomb_500_glide_internalx1"),
        new WeaponLoadoutSpec("F117_CBO400_x2_internal", "4× CBO-400", replaces: "bomb_cluster1_single_internal"),
        new WeaponLoadoutSpec("F117_ARAD45_x2_internal", "4× ARAD-45", replaces: "ARM2_single_internal"),
        new WeaponLoadoutSpec("AShM2_internalx2_stack", "4× AGM-99", replaces: "AShM2_internal_single"),
        new WeaponLoadoutSpec("nuclearBomb1_strategic_internalx2", "4× GPO-N (250 kt)",
            replaces: "nuclearBomb1_strategic_internal")
    };

    // Each bay: Empty and the 19 normal mounts.
    internal static int WeaponOptionCount => WeaponLoadouts.Length + 1;
    // Each extended set: Empty and the 15 extended mounts.
    internal static int ExtendedOptionCount => ExtendedBayLoadouts.Length + 1;
    // The 19 bay presets, each with the jammer pod preselected.
    internal static int WeaponLoadoutCount => WeaponLoadouts.Length;
    internal static IReadOnlyList<string> WeaponAssetNames =>
        WeaponLoadouts.Select(spec => spec.AssetName).ToArray();
    internal static int ExtendedLoadoutCount => ExtendedBayLoadouts.Length;
    internal static IReadOnlyList<string> ExtendedAssetNames =>
        ExtendedBayLoadouts.Select(spec => spec.AssetName).ToArray();
    // Every shipped StandardLoadouts entry: the 19 jammer presets first, then the extended presets.
    internal static int StandardLoadoutCount => WeaponLoadouts.Length + ExtendedBayLoadouts.Length;

    public static void BuildFromCommandLine()
    {
        try
        {
            Build();
            EditorApplication.Exit(0);
        }
        catch (Exception exception)
        {
            Debug.LogError(exception);
            EditorApplication.Exit(1);
        }
    }

    [MenuItem("F-117A Nighthawk/Build Blueprinter Bundle")]
    public static void Build()
    {
        F117Blueprinter.RequireToolkit();
        EnsureAssets();
        ConfigureModel();
        ConfigureSprite(IconPath, 512);
        F117NativeUi.ConfigureSprites();
        // Import rules for every texture that ships (compression per kind, mips); the skin folder
        // is regenerated and imported by F117Skin.BuildAssets below.
        F117TextureImport.ApplyAll(ModRoot, path => path.StartsWith(F117Skin.SkinRoot + "/", StringComparison.Ordinal));
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

        if (AssetDatabase.IsValidFolder(GeneratedRoot))
            AssetDatabase.DeleteAsset(GeneratedRoot);
        Directory.CreateDirectory(MaterialsRoot);
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        // The exterior atlas (colour, normal, finish, occlusion, damage), the Smoked Chrome flat
        // livery texture and the two skin materials, from the build-only pages in F117Skin.SourceRoot.
        F117Skin.BuildAssets();

        // The F-117's own bay racks (F117CustomRacks) in the generated folder, before the extended
        // sets' options refer to them.
        F117CustomRacks.CreateAll();
        UnityEngine.Object[] bayWeapons = WeaponLoadouts
            .Select(spec => F117GameData035.WeaponMount(spec.AssetName))
            .ToArray();
        UnityEngine.Object[] extendedWeapons = ExtendedBayLoadouts
            .Select(spec => F117GameData035.WeaponMount(spec.AssetName))
            .ToArray();
        CheckExtendedBayLoadouts();
        // The F-117's own jamming pod mount (F117_JammingPod) in the generated folder, before the
        // jammer station (assembly) and the loadouts (parameters) refer to it.
        F117Jammer.CreateMount();

        GameObject tacScreen = F117NativeUi.CreateTacScreen();
        // The scaffold is the stock FS-12 placeholder itself: it is instantiated, never copied
        // into the mod folder, so only the assembled F-117 prefab is written into the bundle.
        GameObject scaffold = F117StockBase.Scaffold();
        GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        F117AircraftAssembler.Result assembled = F117AircraftAssembler.Assemble(
            scaffold, model, MaterialsRoot, tacScreen);
        F117DamageAvatarGenerator.Generate(assembled.Instance);
        F117GameData035.ConfigureWeaponOptions(assembled.Instance, bayWeapons, extendedWeapons);
        F117GameData035.ConfigureAutopilot(assembled.Instance);
        string soundSet = F117GameData035.ConfigureEngineAudio(assembled.Instance);
        string hinges = F117Hinges.Apply(assembled.Instance);
        string stockSystems = F117StockSystems.Install(assembled.Instance);
        F117StockBase.BindGameReferences(assembled.Instance);
        F117StockBase.ApplyShippedValues(assembled.Instance);
        int screens = F117NativeUi.BindCockpitScreens(assembled.Instance, tacScreen);
        // After everything that reads the imported submeshes by material name: one AircraftSkin
        // material in slot 0 of every airframe renderer, atlas meshes, per-page assets removed.
        string skinSummary = F117Skin.ApplyToAircraft(assembled.Instance);
        Debug.Log(F117AircraftAssembler.AddGlassDepthTwins(assembled.Instance, MaterialsRoot));
        int removedPageAssets = F117Skin.RemovePageAssets(assembled.Instance, MaterialsRoot);
        List<string> emptyDecals = F117AircraftAssembler.DropEmptyExteriorDecalSlots(assembled.Instance);
        Debug.Log("F-117 dropped empty exterior decal slots: " + (emptyDecals.Count == 0 ? "none" : string.Join(", ", emptyDecals)));
        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(assembled.Instance, PrefabPath);
        UnityEngine.Object.DestroyImmediate(assembled.Instance);
        if (prefab == null)
            throw new InvalidOperationException("Unity failed to save the F-117 aircraft prefab.");

        Sprite icon = AssetDatabase.LoadAssetAtPath<Sprite>(IconPath);
        GameObject status = F117NativeUi.CreateStatusDisplay(EngineFireIndicators);
        GameObject hudExtras = F117NativeUi.CreateHudExtras();
        GameObject physicalHudExtras = F117NativeUi.CreatePhysicalHudExtras();
        UnityEngine.Object parameters = CreateParameters(status, hudExtras, physicalHudExtras, bayWeapons, extendedWeapons);
        UnityEngine.Object definition = CreateDefinition(prefab, parameters, icon, assembled.VisualBounds);
        FinalizePrefab(definition);
        F117Blueprinter.CreateHangarOp(AircraftKey, Hangars);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        F117ContractValidator.Validate();
        BuildBundle();
        Debug.Log("F-117A Nighthawk build complete. Bounds: " + assembled.VisualBounds + "; sound set '" +
            soundSet + "'; " + screens + " cockpit screens; " + hinges + "; " + stockSystems + "; skin: " +
            skinSummary + ", " + removedPageAssets + " per-page assets removed.");
    }

    private static void EnsureAssets()
    {
        string[] required = new[]
        {
            ModelPath, IconPath, TexturesRoot, F117Hinges.HingesPath
        }.Concat(F117NativeUi.RequiredAssets()).Concat(BuildInputPaths).Concat(FinishTexturePaths).ToArray();
        string[] missing = required.Where(path => !File.Exists(path) && !Directory.Exists(path)).ToArray();
        if (missing.Length > 0)
            throw new FileNotFoundException("F-117 authoring assets are missing: " + string.Join(", ", missing));
        // The model the hinge file and the validator pins belong to (F117ContractValidator.ActiveModel).
        string modelProblem = F117ContractValidator.ModelFileProblem();
        if (modelProblem != null)
            throw new InvalidOperationException(modelProblem + ". Copy that FBX over the project model and keep its .meta.");
        // Build-only images must not be in the mod folder, or they ship unused (G of the skin merge).
        string[] buildOnlyInModFolder = Directory.GetFiles(ModRoot, "*.png", SearchOption.AllDirectories)
            .Select(path => path.Replace('\\', '/'))
            .Where(path => !path.StartsWith(F117Skin.SkinRoot + "/", StringComparison.Ordinal))
            .Where(IsBuildOnlyImage)
            .ToArray();
        if (buildOnlyInModFolder.Length > 0)
            throw new InvalidOperationException("Build-only images are inside the mod folder and would ship; move them to " +
                F117Skin.SourceRoot + ": " + string.Join(", ", buildOnlyInModFolder));
    }

    // The _comp images, the exterior pages (packed into the skin atlas), the weapon, windshield and
    // cockpit-frame sources and the 4032x2688 Farewell Flag source artwork.
    private static bool IsBuildOnlyImage(string path)
    {
        string stem = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
        return stem.EndsWith("_comp", StringComparison.Ordinal) ||
               System.Text.RegularExpressions.Regex.IsMatch(stem, @"^f117_ext_[1-7]_") ||
               stem.StartsWith("f117_ext_weapons", StringComparison.Ordinal) ||
               stem.StartsWith("windshield", StringComparison.Ordinal) ||
               stem.StartsWith("metal_paint02", StringComparison.Ordinal) ||
               stem == "f117_paradeflag" || stem == "f117_paradeflag_wrap";
    }

    private static void ConfigureModel()
    {
        ModelImporter importer = AssetImporter.GetAtPath(ModelPath) as ModelImporter;
        if (importer == null)
            throw new InvalidOperationException("The production F-117 FBX has no ModelImporter.");
        importer.globalScale = 1f;
        importer.useFileScale = true;
        importer.importAnimation = false;
        importer.importBlendShapes = false;
        importer.isReadable = false;
        importer.SaveAndReimport();
    }

    private static void ConfigureSprite(string path, int maxSize)
    {
        TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
        if (importer == null)
            throw new InvalidOperationException(path + " has no TextureImporter.");
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.alphaIsTransparency = true;
        importer.mipmapEnabled = false;
        importer.maxTextureSize = maxSize;
        importer.SaveAndReimport();
    }

    private static UnityEngine.Object CreateParameters(GameObject status, GameObject hudExtras,
        GameObject physicalHudExtras, UnityEngine.Object[] bayWeapons, UnityEngine.Object[] extendedWeapons)
    {
        Type parametersType = FindType("AircraftParameters");
        ScriptableObject parameters = ScriptableObject.CreateInstance(parametersType);
        parameters.name = "F117A_Nighthawk_Parameters";
        SerializedObject data = new SerializedObject(parameters);
        SetString(data, "aircraftName", AircraftName);
        Set(data, "rankRequired", 4);
        ConfigureAirfoils(data);
        Set(data, "DefaultFuelLevel", DefaultFuelRatio);
        Set(data, "StatusDisplay", status);
        Set(data, "HUDExtras", hudExtras);
        Set(data, "physicalHUDExtras", physicalHudExtras);
        Set(data, "takeoffMusic", null);
        SerializedProperty aoa = Require(data, "AoAEffects");
        Set(aoa, "AudioClip", null);
        Set(aoa, "OnsetSpeed", 60f);
        Set(aoa, "FullVolumeSpeed", 190f);
        Set(aoa, "OnsetAlpha", 7f);
        Set(aoa, "FullVolumeAlpha", 28f);
        Set(aoa, "ShakeFactor", 0.08f);
        Set(data, "aircraftGLimit", 6f);
        Set(data, "PIDReferenceAirspeed", 145f);
        Set(data, "maxSpeed", 265f);
        Set(data, "takeoffSpeed", 78f);
        Set(data, "takeoffDistance", 950f);
        Set(data, "turningRadius", 1200f);
        Set(data, "cornerSpeed", 150f);
        Set(data, "approachSpeed", 76f);
        Set(data, "landingSpeed", 72f);
        Set(data, "shortLandingSpeed", 68f);
        Set(data, "cruiseThrottle", 0.8f);
        Set(data, "minimumRadarAlt", 60f);
        Set(data, "levelBias", 0f);
        Set(data, "verticalLanding", false);
        Set(data, "hoverTiltFactor", 0f);
        Set(data, "collectivePID", Vector3.zero);
        Set(data, "hoverPID", Vector3.zero);
        Set(data, "tiltPID", Vector3.zero);
        Set(data, "groundTurningRadius", 12f);

        // Same three liveries, names and order as 0.7.0 (saved and networked by index), each
        // carrying its texture; the Farewell Flag underside stays on the overlay meshes.
        F117Skin.ConfigureLiveries(data);

        ConfigureLoadout(Require(data, "DefaultPlayerLoadout"),
            bayWeapons[F117GameData035.DefaultPlayerLoadoutIndex]);

        SerializedProperty standards = Require(data, "StandardLoadouts");
        standards.arraySize = StandardLoadoutCount;
        for (int index = 0; index < WeaponLoadouts.Length; index++)
        {
            SerializedProperty standard = standards.GetArrayElementAtIndex(index);
            Set(standard, "disabled", false);
            SetString(standard, "Name", WeaponLoadouts[index].DisplayName);
            Set(standard, "FuelRatio", WeaponLoadouts[index].FuelRatio);
            ConfigureLoadout(Require(standard, "loadout"), bayWeapons[index]);
        }
        // The extended presets after the 19: both bays and the jammer Empty, the same extended mount
        // in sets 3 and 4.
        for (int extended = 0; extended < ExtendedBayLoadouts.Length; extended++)
        {
            SerializedProperty standard = standards.GetArrayElementAtIndex(WeaponLoadouts.Length + extended);
            Set(standard, "disabled", false);
            SetString(standard, "Name", ExtendedBayLoadouts[extended].DisplayName);
            Set(standard, "FuelRatio", ExtendedBayLoadouts[extended].FuelRatio);
            F117GameData035.ConfigureExtendedLoadout(Require(standard, "loadout"), extendedWeapons[extended]);
        }
        data.ApplyModifiedPropertiesWithoutUndo();
        AssetDatabase.CreateAsset(parameters, ParametersPath);
        return parameters;
    }

    private static void ConfigureAirfoils(SerializedObject data)
    {
        SerializedProperty airfoils = Require(data, "airfoils");
        airfoils.arraySize = 2;
        ConfigureAirfoil(airfoils.GetArrayElementAtIndex(0), "F117_DeltaWing", 1f, 1f);
        ConfigureAirfoil(airfoils.GetArrayElementAtIndex(1), "F117_ControlSurface", 1.08f, 1.12f);
    }

    private static void ConfigureAirfoil(SerializedProperty airfoil, string name, float liftScale, float dragScale)
    {
        SetString(airfoil, "name", name);
        AnimationCurve lift = SmoothPeriodicCurve(new[]
        {
            new Keyframe(-Mathf.PI, 0f), new Keyframe(-2.62f, 0.38f * liftScale),
            new Keyframe(-Mathf.PI / 2f, 0f), new Keyframe(-0.785f, -0.82f * liftScale),
            new Keyframe(-0.35f, -1.02f * liftScale), new Keyframe(-0.1745f, -0.72f * liftScale),
            new Keyframe(0f, 0f), new Keyframe(0.1745f, 0.72f * liftScale),
            new Keyframe(0.35f, 1.02f * liftScale), new Keyframe(0.785f, 0.82f * liftScale),
            new Keyframe(Mathf.PI / 2f, 0f), new Keyframe(2.62f, -0.38f * liftScale),
            new Keyframe(Mathf.PI, 0f)
        });
        AnimationCurve drag = SmoothPeriodicCurve(new[]
        {
            new Keyframe(-Mathf.PI, 0.06f * dragScale), new Keyframe(-2.62f, 0.48f * dragScale),
            new Keyframe(-Mathf.PI / 2f, 1.25f * dragScale), new Keyframe(-0.785f, 0.72f * dragScale),
            new Keyframe(-0.35f, 0.18f * dragScale), new Keyframe(-0.1745f, 0.055f * dragScale),
            new Keyframe(0f, 0.028f * dragScale), new Keyframe(0.1745f, 0.055f * dragScale),
            new Keyframe(0.35f, 0.18f * dragScale), new Keyframe(0.785f, 0.72f * dragScale),
            new Keyframe(Mathf.PI / 2f, 1.25f * dragScale), new Keyframe(2.62f, 0.48f * dragScale),
            new Keyframe(Mathf.PI, 0.06f * dragScale)
        });
        SetCurve(airfoil, "liftCoef", lift);
        SetCurve(airfoil, "dragCoef", drag);
    }

    private static AnimationCurve SmoothPeriodicCurve(Keyframe[] keys)
    {
        AnimationCurve curve = new AnimationCurve(keys) { preWrapMode = WrapMode.Loop, postWrapMode = WrapMode.Loop };
        for (int index = 0; index < curve.length; index++)
            curve.SmoothTangents(index, 0f);
        return curve;
    }

    private static void ConfigureLoadout(SerializedProperty loadout, UnityEngine.Object bayWeapon)
    {
        F117GameData035.ConfigureLoadout(loadout, bayWeapon);
    }

    // Every extended mount is listed once, is not a normal mount, replaces a different normal mount
    // (one per weapon) and holds more rounds than it.
    private static void CheckExtendedBayLoadouts()
    {
        foreach (WeaponLoadoutSpec spec in ExtendedBayLoadouts)
        {
            if (WeaponLoadouts.Any(normal => normal.AssetName == spec.AssetName) ||
                ExtendedBayLoadouts.Count(other => other.AssetName == spec.AssetName) != 1)
                throw new InvalidOperationException("Extended bay mount " + spec.AssetName + " is listed twice.");
            if (string.IsNullOrEmpty(spec.Replaces) || !WeaponLoadouts.Any(normal => normal.AssetName == spec.Replaces))
                throw new InvalidOperationException("Extended bay mount " + spec.AssetName + " does not name a normal bay mount it replaces.");
            if (ExtendedBayLoadouts.Count(other => other.Replaces == spec.Replaces) != 1)
                throw new InvalidOperationException("Two extended bay mounts replace " + spec.Replaces + ".");
            // Stores in the prefab, as the game counts them (bomb_glide1_six_internal serializes ammo 3).
            int extendedAmmo = F117CustomRacks.StoreCount(F117GameData035.WeaponMount(spec.AssetName));
            int normalAmmo = F117CustomRacks.StoreCount(F117GameData035.WeaponMount(spec.Replaces));
            if (extendedAmmo <= normalAmmo)
                throw new InvalidOperationException("Extended bay mount " + spec.AssetName + " holds " + extendedAmmo +
                    ", not more than " + spec.Replaces + " (" + normalAmmo + ").");
        }
    }
    private static UnityEngine.Object CreateDefinition(GameObject prefab, UnityEngine.Object parameters, Sprite icon, Bounds bounds)
    {
        Type definitionType = FindType("AircraftDefinition");
        ScriptableObject definition = ScriptableObject.CreateInstance(definitionType);
        definition.name = "F117A_Nighthawk_Definition";
        SerializedObject data = new SerializedObject(definition);
        SerializedProperty typeIdentity = Require(data, "typeIdentity");
        Set(typeIdentity, "surface", 0f);
        Set(typeIdentity, "air", 1f);
        Set(typeIdentity, "missile", 0f);
        Set(typeIdentity, "radar", 0f);
        Set(typeIdentity, "strategic", 0.2f);
        SerializedProperty roleIdentity = Require(data, "roleIdentity");
        Set(roleIdentity, "antiSurface", 1f);
        Set(roleIdentity, "antiAir", 0.35f);
        Set(roleIdentity, "antiMissile", 0f);
        Set(roleIdentity, "antiRadar", 1f);
        SetString(data, "jsonKey", AircraftKey);
        SetString(data, "unitName", AircraftName);
        SetString(data, "bogeyName", "Nighthawk");
        SetString(data, "code", "F-117A");
        SetString(data, "description", Description());
        Set(data, "visibleRange", 2500f);
        Set(data, "iconRange", 1f);
        Set(data, "radarSize", 0.0000005f);
        Set(data, "mapOrient", true);
        Set(data, "IsObstacle", true);
        Set(data, "iconSize", 1f);
        Set(data, "mapIconSize", 1.30f);
        Set(data, "captureCapacity", 0);
        Set(data, "captureStrength", 0f);
        Set(data, "captureDefense", 0f);
        Set(data, "length", 20.09f);
        Set(data, "width", 13.21f);
        Set(data, "height", 3.78f);
        Set(data, "value", 120f);
        // The airframe without the jammer pod (13,380 kg with it). The game replaces this at load
        // with the prefab's part sum (UnitDefinition.CacheMass), which is the same 13,244 kg.
        Set(data, "mass", F117AircraftAssembler.AirframeMass);
        Set(data, "manpower", 1f);
        Set(data, "armorTier", 0f);
        Set(data, "damageTolerance", 1f);
        Set(data, "CanSlingLoad", false);
        // Keep placement tied to the assembled landing gear's ground clearance.
        Set(data, "spawnOffset", new Vector3(0f, F117AircraftAssembler.GroundSpawnHeight, 0f));
        Set(data, "disabled", false);
        Set(data, "isEventContent", false);
        Set(data, "dontAutomaticallyAddToEncyclopedia", false);
        Set(data, "minEditorHeight", 0f);
        Set(data, "maxEditorHeight", 10000f);
        Set(data, "unitPrefab", prefab);
        Set(data, "aircraftParameters", parameters);
        // The published bundle points both HUD icons at the game's own aircraft icon.
        Sprite hudIcon = F117StockBase.HudAircraftIcon();
        Set(data, "friendlyIcon", hudIcon);
        Set(data, "hostileIcon", hudIcon);
        Set(data, "mapIcon", icon);

        SerializedProperty info = Require(data, "aircraftInfo");
        Set(info, "emptyWeight", F117AircraftAssembler.AirframeMass);
        Set(info, "maxSpeed", 1000f);
        Set(info, "stallSpeed", 285f);
        Set(info, "maneuverability", 5f);
        Set(info, "maxWeight", 23814f);
        Set(data, "restRotation", Vector3.zero);
        data.ApplyModifiedPropertiesWithoutUndo();
        AssetDatabase.CreateAsset(definition, DefinitionPath);
        return definition;
    }

    private static void FinalizePrefab(UnityEngine.Object definition)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(PrefabPath);
        try
        {
            Component aircraft = FindComponent(root, "Aircraft");
            if (aircraft == null)
                throw new InvalidOperationException("The generated F-117 prefab has no Aircraft component.");
            SerializedObject data = new SerializedObject(aircraft);
            Set(data, "definition", definition);
            data.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    private static string Description()
    {
        return "A high-subsonic, extreme-low-observable strike aircraft with two non-afterburning F404 engines, " +
               "digital fly-by-wire control, electro-optical targeting, and two internal weapon bays. A broad set of compatible " +
               "bomb and missile loadouts is available for varied play. Closed internal stores remain radar-shielded; opening a " +
               "weapon bay or lowering the landing gear increases radar signature. An internal radar jamming pod comes preselected " +
               "on its own station: select it as a weapon, designate a tracked radar target, and hold fire to jam. " +
               "Without the jammer the bays carry more: the Left and Right Weapon Bay Extended stations each load one bay " +
               "with a larger load (such as 6× PAB-125 or 2× GPO-500) in place of the jammer and that bay's normal station. " +
               "On landing, the one-use drag chute deploys automatically once all three wheels are down and the aircraft " +
               "is aligned with its travel, and is released as the aircraft slows.";
    }

    // The Blueprinter Mod Builder scans the mod folder, writes patch_manifest.json (reference
    // patches, ops, addressables, modVersion, gameVersion) and builds the bundle.
    private static void BuildBundle()
    {
        string output = Path.GetFullPath(Path.Combine(Application.dataPath, "../../artifacts/Blueprinter"));
        Directory.CreateDirectory(output);
        string bundlePath = F117Blueprinter.BuildMod(Version, output);
        Debug.Log("Built F-117 Blueprinter bundle: " + F117AuthoringUtil.LogPath(bundlePath));
        using (var sha = System.Security.Cryptography.SHA256.Create())
        {
            var receipt = new BundleValidationReceipt
            {
                version = Version,
                sha256 = BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(bundlePath))).Replace("-", "").ToLowerInvariant(),
                result = "PASS"
            };
            File.WriteAllText(bundlePath + ".validation.json", JsonUtility.ToJson(receipt, true));
        }
    }

    [Serializable]
    private sealed class BundleValidationReceipt
    {
        public string version;
        public string sha256;
        public string result;
    }
}
