using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using static F117AuthoringUtil;

// The F-117's damage diagram, HUD extras and cockpit tactical screen as real prefab data.
// The Blueprinter Editor project compiles against the retail assemblies, so UGUI and game
// components keep their script identity in the bundle and no runtime repair is needed.
internal static class F117NativeUi
{
    internal const string UiRoot = F117Blueprinter.ModRoot + "/UI";
    internal const string DamagePath = UiRoot + "/F117_Damage.png";
    internal const string DamageSectionsRoot = UiRoot + "/DamageSections";
    // The station diagram's aircraft: the F-117 seen from the front, line art in the style of the
    // stock profiles. The image ships in the mod folder; its source sits next to this script
    // (FrontProfileSource) and is copied in on every build.
    internal const string FrontProfilePath = UiRoot + "/F117_FrontProfile.png";
    private const string FrontProfileSource = "F117_FrontProfile.png";

    internal const string StatusPath = F117Blueprinter.GeneratedRoot + "/F117A_Nighthawk_StatusDisplay.prefab";
    internal const string HudExtrasPath = F117Blueprinter.GeneratedRoot + "/F117A_Nighthawk_HUDExtras.prefab";
    internal const string PhysicalHudExtrasPath =
        F117Blueprinter.GeneratedRoot + "/F117A_Nighthawk_PhysicalHUDExtras.prefab";
    internal const string TacScreenPath = F117Blueprinter.GeneratedRoot + "/F117A_Nighthawk_TacScreen.prefab";

    // Stock sets with the F-117's layout: twin engines, no afterburner, no hover or nozzle gauges.
    private const string StockStatusDisplay = "StatusDisplay_SFB";
    private const string StockHudExtras = "SFB_HUDExtras";
    private const string StockPhysicalHudExtras = "SFB_PhysicalHUDExtras";
    private const string StockTacScreen = "tacScreen_SFB";
    private const string StockScreenMaterial = "tacScreenDisplay";
    // Every stock damage diagram draws its panel, part shapes and fire lamps with this additive UI
    // material: the black panel adds nothing, so only the outline art and the damage colours show.
    private const string StockDiagramMaterial = "Text_additive";

    internal const float RedStatusThreshold = 35f;

    // StatusDisplay matches each Image to an aircraft part by GameObject name. The central entry
    // uses the saved prefab root name, which Unity takes from F117A_Nighthawk.prefab.
    internal const string CentralPartName = "F117A_Nighthawk";
    private const string CentralSectionFile = "F117_CentralBody";
    internal static readonly string[] DamagePartNames =
    {
        CentralPartName, "F117_Wing_Left", "F117_Wing_Right",
        "F117_Elevon_L_Inner", "F117_Elevon_L_Outer",
        "F117_Elevon_R_Inner", "F117_Elevon_R_Outer",
        "F117_Rudder_L", "F117_Rudder_R",
        "F117_Engine_Left", "F117_Engine_Right"
    };

    // Turbojet.failureMessage of the two engines; StatusDisplay shows the indicator of that name.
    internal static readonly string[] FailureMessages = { "LEFT ENGINE FIRE", "RIGHT ENGINE FIRE" };
    // The stock lamp's size (status units) and its label moved to the top corner on the lamp's side
    // (the right lamp is the stock mirror image, scale x -1, so the same local offset mirrors).
    private static readonly Vector2 FireLampSize = new Vector2(17.2f, 63.8f);
    private static readonly Vector2 FireLabelOffset = new Vector2(-66.1f, 157.9f);
    // Used only when the diagram was not generated in this session (F117DamageAvatarGenerator).
    private static readonly Vector2[] FallbackFirePositions = { new Vector2(-13.9f, -52.9f), new Vector2(13.9f, -52.9f) };

    private static readonly Dictionary<string, string> EngineNames = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        { "engine_L", "F117_Engine_Left" },
        { "engine_R", "F117_Engine_Right" }
    };

    internal static string SectionPath(string partName)
    {
        return DamageSectionsRoot + "/" + (partName == CentralPartName ? CentralSectionFile : partName) + ".png";
    }

    internal static IEnumerable<string> RequiredAssets()
    {
        return new[] { DamagePath }.Concat(DamagePartNames.Select(SectionPath));
    }

    internal static void ConfigureSprites()
    {
        foreach (string path in RequiredAssets())
            ConfigureDiagramSprite(path);
    }

    // Full-rectangle sprite, centre pivot, 100 pixels per unit, RGBA32 without colour-space
    // conversion, clamped; trilinear with mipmaps because it is shown well below full size.
    internal static void ConfigureDiagramSprite(string path)
    {
        TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
        if (importer == null)
            throw new InvalidOperationException(path + " has no TextureImporter.");
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        var settings = new TextureImporterSettings();
        importer.ReadTextureSettings(settings);
        settings.spriteMeshType = SpriteMeshType.FullRect;
        settings.spriteAlignment = (int)SpriteAlignment.Center;
        settings.spritePixelsPerUnit = 100f;
        settings.spriteExtrude = 0;
        importer.SetTextureSettings(settings);
        importer.sRGBTexture = false;
        importer.alphaIsTransparency = true;
        importer.mipmapEnabled = true;
        importer.isReadable = false;
        importer.filterMode = FilterMode.Trilinear;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.npotScale = TextureImporterNPOTScale.None;
        importer.maxTextureSize = 1024;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.SaveAndReimport();
    }

    private static Sprite LoadSprite(string path)
    {
        Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
        if (sprite == null)
            throw new InvalidOperationException(path + " was not imported as a sprite.");
        return sprite;
    }

    internal static GameObject CreateStatusDisplay(bool engineFireIndicators)
    {
        GameObject root = new GameObject("F117A_Nighthawk_StatusDisplay", typeof(RectTransform), typeof(CanvasRenderer));
        int uiLayer = LayerMask.NameToLayer("UI");
        root.layer = uiLayer >= 0 ? uiLayer : 5;
        RectTransform rootRect = root.GetComponent<RectTransform>();
        // Match the retail HUD's bottom-right StatusDisplay contract. A centered
        // pivot leaves half of a custom silhouette outside the screen edge.
        rootRect.anchorMin = rootRect.anchorMax = new Vector2(1f, 0f);
        rootRect.pivot = new Vector2(1f, -0.05f);
        rootRect.anchoredPosition = Vector2.zero;
        rootRect.sizeDelta = new Vector2(260f, 260f);
        Material additive = F117Blueprinter.GameAsset<Material>(StockDiagramMaterial);
        Image background = AddImage(root, LoadSprite(DamagePath), Color.white);
        background.material = additive;

        var partImages = new List<Image>();
        foreach (string partName in DamagePartNames)
        {
            GameObject part = new GameObject(partName, typeof(RectTransform), typeof(CanvasRenderer));
            part.layer = root.layer;
            part.transform.SetParent(root.transform, false);
            Stretch(part.GetComponent<RectTransform>());
            // Hidden until the part is damaged; StatusDisplay drives green and alpha.
            Image image = AddImage(part, LoadSprite(SectionPath(partName)), new Color(1f, 1f, 0f, 0f));
            image.material = additive;
            partImages.Add(image);
        }

        GameObject[] indicators = engineFireIndicators
            ? CloneStockFailureIndicators(root)
            : Array.Empty<GameObject>();

        Component status = AddRuntimeComponent(root, "StatusDisplay");
        SerializedObject statusData = new SerializedObject(status);
        SerializedProperty displays = Require(statusData, "statusDisplays");
        displays.arraySize = partImages.Count;
        for (int index = 0; index < partImages.Count; index++)
        {
            SerializedProperty display = displays.GetArrayElementAtIndex(index);
            Set(display, "partImage", partImages[index]);
            Set(display, "redStatusThreshold", RedStatusThreshold);
        }
        Set(statusData, "aircraftBackground", background);
        SetObjectArray(statusData, "failureIndicators", indicators.Cast<UnityEngine.Object>().ToArray());
        statusData.ApplyModifiedPropertiesWithoutUndo();

        GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, StatusPath);
        UnityEngine.Object.DestroyImmediate(root);
        if (saved == null)
            throw new InvalidOperationException("Unity did not save the F-117 status-display prefab.");
        AssetDatabase.ImportAsset(StatusPath, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(StatusPath);
        if (prefab == null)
            throw new InvalidOperationException("Unity did not persist the F-117 status-display prefab.");
        return prefab;
    }

    // The stock twin-engine warning lamps, copied with their sprite, font and material so they
    // read like every other aircraft's. Their names already equal the F-117 failure messages. Each
    // sits over its engine core in the generated diagram, its label in the top corner on its side.
    private static GameObject[] CloneStockFailureIndicators(GameObject root)
    {
        GameObject stock = F117Blueprinter.GameAsset<GameObject>(StockStatusDisplay,
            candidate => FindComponent(candidate, "StatusDisplay") != null);
        SerializedProperty stockIndicators = Require(
            new SerializedObject(FindComponent(stock, "StatusDisplay")), "failureIndicators");
        Vector2[] positions = F117DamageAvatarGenerator.EngineFirePositions;
        if (positions == null || positions.Length != FailureMessages.Length)
        {
            Debug.LogWarning("F-117 status display: the damage diagram was not generated in this session; " +
                "the engine-fire lamps use the positions measured on the production model.");
            positions = FallbackFirePositions;
        }
        var clones = new List<GameObject>();
        for (int lamp = 0; lamp < FailureMessages.Length; lamp++)
        {
            string message = FailureMessages[lamp];
            GameObject source = null;
            for (int index = 0; index < stockIndicators.arraySize; index++)
            {
                GameObject candidate = stockIndicators.GetArrayElementAtIndex(index).objectReferenceValue as GameObject;
                if (candidate != null && candidate.name == message)
                    source = candidate;
            }
            if (source == null)
                throw new InvalidOperationException(StockStatusDisplay + " has no failure indicator '" + message + "'.");
            GameObject clone = UnityEngine.Object.Instantiate(source, root.transform, false);
            clone.name = message;
            clone.SetActive(true);
            RectTransform rect = clone.GetComponent<RectTransform>();
            rect.anchoredPosition = positions[lamp];
            rect.sizeDelta = FireLampSize;
            if (clone.transform.Find("text") is RectTransform label)
                label.anchoredPosition = FireLabelOffset;
            clones.Add(clone);
        }
        return clones.ToArray();
    }

    private static Image AddImage(GameObject target, Sprite sprite, Color color)
    {
        Image image = target.AddComponent<Image>();
        image.sprite = sprite;
        image.preserveAspect = true;
        image.raycastTarget = false;
        image.color = color;
        return image;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = Vector2.zero;
    }

    // AircraftParameters.HUDExtras: the stock non-afterburning fixed-wing set, with the one
    // field that does not fit the aircraft (the SFB-81 has an airbrake) changed in the copy.
    internal static GameObject CreateHudExtras()
    {
        F117Blueprinter.CopyGamePrefab(StockHudExtras, HudExtrasPath,
            candidate => FindComponent(candidate, "HUDAppManager") != null);
        return F117Blueprinter.EditPrefab(HudExtrasPath,
            root => ConfigureThrottleGauge(root, "ThrottleGauge", HudExtrasPath));
    }

    // AircraftParameters.physicalHUDExtras: Nuclear Option 0.35's default 3D HUD.
    internal static GameObject CreatePhysicalHudExtras()
    {
        F117Blueprinter.CopyGamePrefab(StockPhysicalHudExtras, PhysicalHudExtrasPath,
            candidate => FindComponent(candidate, "PhysicalHUDAppManager") != null);
        return F117Blueprinter.EditPrefab(PhysicalHudExtrasPath, root =>
        {
            ConfigureThrottleGauge(root, "PhysicalThrottleGauge", PhysicalHudExtrasPath);
            RetargetLoadingScreenApps(root, PhysicalHudExtrasPath);
            SetLoadingScreenTitle(root, PhysicalHudExtrasPath);
            PlacePhysicalHudApps(root);
        });
    }

    // The F-117's windscreen is narrow: its centre pane is about 25 HUD units wide and the frame
    // posts stand where the SFB-81's side readouts are. The readout blocks move outwards into the
    // front quarter panes (8 units, about 0.6 degrees of view), the lowest ones up off the glare
    // shield. Positions are the apps' local x and y in the copy (HUD units, z unchanged);
    // PhysicalHUDAppManager.Initialize takes them as each app's home. Checked in a 3D HUD capture
    // from the pilot's seat.
    internal static readonly KeyValuePair<string, Vector2>[] PhysicalHudPlacement =
    {
        new KeyValuePair<string, Vector2>("PhysicalSpeedGauge", new Vector2(-26f, 2f)),          // stock -18, 2
        new KeyValuePair<string, Vector2>("PhysicalAoADisplay", new Vector2(-28f, 0f)),          // stock -20, 0
        new KeyValuePair<string, Vector2>("PhysicalMachIndicator", new Vector2(-28f, -2f)),      // stock -20, -2
        new KeyValuePair<string, Vector2>("PhysicalGIndicator", new Vector2(-28f, -4f)),         // stock -20, -4
        new KeyValuePair<string, Vector2>("PhysicalFuelGauge", new Vector2(-38f, 0f)),           // stock -30, 0
        new KeyValuePair<string, Vector2>("PhysicalAoAIndexer", new Vector2(-39f, 0f)),          // stock -31, 0
        new KeyValuePair<string, Vector2>("PhysicalCounterMeasureIndicator", new Vector2(-32f, -13f)), // stock -24, -17
        new KeyValuePair<string, Vector2>("PhysicalGameTime", new Vector2(-36f, 28f)),           // stock -28, 28
        new KeyValuePair<string, Vector2>("PhysicalAltitudeGauge", new Vector2(27f, 0f)),        // stock 19, 0
        new KeyValuePair<string, Vector2>("PhysicalClimbrateGauge", new Vector2(27f, 2f)),       // stock 19, 2
        new KeyValuePair<string, Vector2>("PhysicalThrottleGauge", new Vector2(38f, 0f)),        // stock 30, 0
        new KeyValuePair<string, Vector2>("PhysicalGearIndicator", new Vector2(31.5f, -6f)),     // stock 21.3, -6
        new KeyValuePair<string, Vector2>("PhysicalWeaponIndicator", new Vector2(27f, -13f)),    // stock 19, -17
        new KeyValuePair<string, Vector2>("PhysicalOtherTime", new Vector2(36f, 28f))            // stock 28, 28
    };

    private static void PlacePhysicalHudApps(GameObject root)
    {
        foreach (KeyValuePair<string, Vector2> app in PhysicalHudPlacement)
        {
            Transform target = root.transform.Find(app.Key);
            if (target == null)
                throw new InvalidOperationException(StockPhysicalHudExtras + " has no app " + app.Key +
                    "; the F-117 3D HUD placement no longer matches the game.");
            target.localPosition = new Vector3(app.Value.x, app.Value.y, target.localPosition.z);
        }
    }

    // The stock PhysicalLoadingScreen lists its priority apps as components inside the game's gauge
    // prefabs (PhysicalFuelGauge_PLACEHOLDER, PhysicalThrottleGauge_PLACEHOLDER, ..._AB_PLACEHOLDER).
    // The Mod Builder can only patch a reference to a game placeholder's main asset, so the build
    // failed with "Unsupported game subasset" (first Unity build). PhysicalLoadingScreen reads only
    // the entries' types (priorityAppTypes, PhysicalLoadingScreen.cs:122), so each entry is pointed
    // at the one component of the same type inside this copy: same startup order, no game reference.
    private static void RetargetLoadingScreenApps(GameObject root, string path)
    {
        foreach (Component screen in FindComponents(root, "PhysicalLoadingScreen"))
        {
            SerializedObject data = new SerializedObject(screen);
            SerializedProperty apps = Require(data, "appsToShowFirst");
            for (int index = 0; index < apps.arraySize; index++)
            {
                SerializedProperty entry = apps.GetArrayElementAtIndex(index);
                Component app = entry.objectReferenceValue as Component;
                if (app == null || app.transform.IsChildOf(root.transform))
                    continue;
                Component[] local = root.GetComponentsInChildren(app.GetType(), true);
                if (local.Length != 1)
                    throw new InvalidOperationException(path + " has " + local.Length + " " + app.GetType().Name +
                        " components; the loading screen's priority app needs exactly one.");
                entry.objectReferenceValue = local[0];
            }
            data.ApplyModifiedPropertiesWithoutUndo();
        }
    }

    // The stock app-name text holds the placeholder "VeryLongAndVeryCoolAppName" until the start-up
    // animation writes its first title, and stays up when a landed start skips the boot. Store
    // that first title instead, built as PhysicalLoadingScreen.GetDisplayTitle builds it: the
    // priority apps go first, the last one listed ahead of the others; the count leaves out the
    // loading screen itself.
    private static void SetLoadingScreenTitle(GameObject root, string path)
    {
        Type appType = FindType("NuclearOption.PhysicalHUD.PhysicalHUDApp");
        foreach (Component screen in FindComponents(root, "PhysicalLoadingScreen"))
        {
            SerializedObject data = new SerializedObject(screen);
            UnityEngine.Object text = Require(data, "appNameText").objectReferenceValue;
            if (text == null)
                throw new InvalidOperationException(path + " has a loading screen without its app-name text.");
            Component[] apps = root.GetComponentsInChildren(appType, true)
                .Where(app => app != null && app != screen).ToArray();
            SerializedProperty priority = Require(data, "appsToShowFirst");
            var priorityTypes = new HashSet<Type>();
            for (int index = 0; index < priority.arraySize; index++)
                if (priority.GetArrayElementAtIndex(index).objectReferenceValue is Component entry)
                    priorityTypes.Add(entry.GetType());
            Component first = apps.LastOrDefault(app => priorityTypes.Contains(app.GetType())) ?? apps.FirstOrDefault();
            string name = first == null ? string.Empty : first.name;
            if (name.StartsWith("Physical", StringComparison.Ordinal))
                name = name.Substring("Physical".Length);
            string title = first == null ? string.Empty : "[01/" + apps.Length.ToString("00") + "]" + name;
            SerializedObject textData = new SerializedObject(text);
            SetString(textData, "m_text", title);
            textData.ApplyModifiedPropertiesWithoutUndo();
        }
    }

    private static void ConfigureThrottleGauge(GameObject root, string gaugeType, string path)
    {
        Component[] gauges = FindComponents(root, gaugeType);
        if (gauges.Length != 1)
            throw new InvalidOperationException(path + " has " + gauges.Length + " " + gaugeType +
                " components; exactly one was expected.");
        SerializedObject data = new SerializedObject(gauges[0]);
        // Dry thrust only, and no AIRBRAKE label at idle. Display-only fields.
        Set(data, "airbrake", false);
        Set(data, "afterburner", false);
        if (Require(data, "throttleRegions").arraySize != 0)
            throw new InvalidOperationException(path + " " + gaugeType + " carries afterburner throttle regions; " +
                "the stock set copied for the F-117 must be a non-afterburning one.");
        data.ApplyModifiedPropertiesWithoutUndo();
    }

    // Cockpit.tacScreenUIPrefab: the stock twin-engine screen with its two engine panels
    // pointed at the F-117's engine parts, its panels laid out on the F-117's three displays,
    // the station diagram redrawn for the two weapon bays, and an F-117 boot sequence.
    internal static GameObject CreateTacScreen()
    {
        Sprite frontProfile = ImportFrontProfile();
        Sprite threatBox = CreateThreatBoxSprite();
        ScriptableObject bootSequence = F117BootScreen.CreateBootSequence();
        UnityEngine.Object bootVideo = F117BootScreen.ImportBootVideo();
        Material screenMaterial = CreateScreenTarget(out RenderTexture screenTexture);
        F117Blueprinter.CopyGamePrefab(StockTacScreen, TacScreenPath,
            candidate => FindComponent(candidate, "TacScreen") != null);
        return F117Blueprinter.EditPrefab(TacScreenPath, root =>
        {
            BindScreenTarget(root, screenTexture, screenMaterial);
            Component[] telemetry = FindComponents(root, "EngineTelemetry");
            var assigned = new List<string>();
            foreach (Component panel in telemetry)
            {
                SerializedObject data = new SerializedObject(panel);
                SerializedProperty engineName = Require(data, "engineName");
                if (!EngineNames.TryGetValue(engineName.stringValue, out string f117Engine))
                    throw new InvalidOperationException(StockTacScreen + " engine panel '" + panel.gameObject.name +
                        "' reads unexpected engine '" + engineName.stringValue + "'.");
                engineName.stringValue = f117Engine;
                data.ApplyModifiedPropertiesWithoutUndo();
                assigned.Add(f117Engine);
            }
            if (assigned.Count != EngineNames.Count || assigned.Distinct(StringComparer.Ordinal).Count() != assigned.Count)
                throw new InvalidOperationException(StockTacScreen + " does not have one engine panel per F-117 engine.");
            ArrangeScreenPanels(root);
            AssignScreenJobs(root);
            BuildIradsWindow(root);
            BuildThreatsCard(root, threatBox);
            ConfigureStationDiagram(root, frontProfile);
            F117BootScreen.Bind(root, bootSequence, bootVideo);
        });
    }

    // The F-117's own screen texture and material. The stock TacScreenRenderer (1024 x 512, no
    // mips, bilinear) is shared by every aircraft and leaves the side displays about 207 x 165
    // texels. This one is twice the size each way, with mips and trilinear/anisotropic filtering
    // for the angled side displays. The canvas draws at 2 texels per canvas unit (CanvasScaler
    // factor 2), so every position and size in canvas units stays as it was.
    internal const string ScreenTexturePath = F117Blueprinter.GeneratedRoot + "/F117A_Nighthawk_TacScreen.renderTexture";
    internal const string ScreenMaterialPath = F117Blueprinter.GeneratedRoot + "/F117A_Nighthawk_TacScreenDisplay.mat";
    private const string StockScreenTexture = "TacScreenRenderer";
    private const int ScreenTextureWidth = 2048;
    private const int ScreenTextureHeight = 1024;
    private const int ScreenTextureMips = 12;
    private const float ScreenCanvasScale = 2f;

    private static Material CreateScreenTarget(out RenderTexture texture)
    {
        // The stock descriptor keeps its colour format (8-bit sRGB) and its depth-stencil, which
        // the UI masks need; only size, MSAA and mips change.
        RenderTextureDescriptor descriptor = F117Blueprinter.GameAsset<RenderTexture>(StockScreenTexture).descriptor;
        descriptor.width = ScreenTextureWidth;
        descriptor.height = ScreenTextureHeight;
        descriptor.msaaSamples = 2;
        descriptor.useMipMap = true;
        descriptor.autoGenerateMips = true;
        descriptor.mipCount = ScreenTextureMips;
        texture = new RenderTexture(descriptor)
        {
            name = Path.GetFileNameWithoutExtension(ScreenTexturePath),
            filterMode = FilterMode.Trilinear,
            anisoLevel = 8,
            wrapMode = TextureWrapMode.Clamp
        };
        if (AssetDatabase.LoadMainAssetAtPath(ScreenTexturePath) != null)
            AssetDatabase.DeleteAsset(ScreenTexturePath);
        AssetDatabase.CreateAsset(texture, ScreenTexturePath);

        Material stock = F117Blueprinter.GameAsset<Material>(StockScreenMaterial);
        var material = new Material(stock) { name = Path.GetFileNameWithoutExtension(ScreenMaterialPath) };
        material.SetTexture("_EmissionMap", texture);
        if (material.GetTexture("_EmissionMap") != texture)
            throw new InvalidOperationException("The F-117 screen material copied from " + StockScreenMaterial +
                " does not take an _EmissionMap.");
        if (AssetDatabase.LoadMainAssetAtPath(ScreenMaterialPath) != null)
            AssetDatabase.DeleteAsset(ScreenMaterialPath);
        AssetDatabase.CreateAsset(material, ScreenMaterialPath);
        return material;
    }

    // The screen camera draws into the F-117 texture, and TacScreen's day/night brightness
    // (Update sets screenMaterial._EmissionColor) drives the F-117 material.
    private static void BindScreenTarget(GameObject root, RenderTexture texture, Material material)
    {
        Component screen = FindComponent(root, "TacScreen");
        SerializedObject data = new SerializedObject(screen);
        Camera camera = Require(data, "cam").objectReferenceValue as Camera;
        if (camera == null)
            throw new InvalidOperationException(StockTacScreen + " TacScreen has no screen camera.");
        Canvas[] canvases = root.GetComponentsInChildren<Canvas>(true)
            .Where(canvas => canvas.renderMode == RenderMode.ScreenSpaceCamera && canvas.worldCamera == camera &&
                             canvas.GetComponent<CanvasScaler>() != null)
            .ToArray();
        if (canvases.Length != 1)
            throw new InvalidOperationException(StockTacScreen + " has " + canvases.Length +
                " scaled camera canvases on the screen camera; exactly one was expected.");
        CanvasScaler scaler = canvases[0].GetComponent<CanvasScaler>();
        if (scaler.uiScaleMode != CanvasScaler.ScaleMode.ConstantPixelSize || Mathf.Abs(scaler.scaleFactor - 1f) > 1e-4f)
            throw new InvalidOperationException(StockTacScreen + " canvas scaler is no longer constant pixel size at 1.");
        scaler.scaleFactor = ScreenCanvasScale;
        camera.targetTexture = texture;
        Set(data, "renderTexture", texture);
        Set(data, "screenMaterial", material);
        data.ApplyModifiedPropertiesWithoutUndo();
        foreach (Camera other in root.GetComponentsInChildren<Camera>(true))
            if (other.targetTexture != null && other.targetTexture.name == StockScreenTexture)
                throw new InvalidOperationException(StockTacScreen + " camera '" + other.name +
                    "' still draws into the stock " + StockScreenTexture + ".");
    }

    // For the contract validator: the screen prefab draws into the F-117 texture at scale 2.
    private static IEnumerable<string> ScreenTargetProblems(Component screen)
    {
        var texture = AssetDatabase.LoadAssetAtPath<RenderTexture>(ScreenTexturePath);
        var material = AssetDatabase.LoadAssetAtPath<Material>(ScreenMaterialPath);
        // Check the serialized settings (what the bundle stores), not the live getters: with no
        // graphics device the texture is never created, and after Unity imports a newly created
        // asset the reloaded object's getters need not match its saved settings.
        SerializedObject saved = texture == null ? null : new SerializedObject(texture);
        int Saved(string name)
        {
            SerializedProperty property = saved?.FindProperty(name);
            if (property == null)
                return -1;
            return property.propertyType == SerializedPropertyType.Boolean ? (property.boolValue ? 1 : 0) : property.intValue;
        }
        string savedText = "m_Width=" + Saved("m_Width") + " m_Height=" + Saved("m_Height") + " m_MipMap=" + Saved("m_MipMap") +
            " m_GenerateMips=" + Saved("m_GenerateMips") + " m_AntiAliasing=" + Saved("m_AntiAliasing") +
            " m_FilterMode=" + Saved("m_TextureSettings.m_FilterMode") + " m_Aniso=" + Saved("m_TextureSettings.m_Aniso");
        if (texture != null)
            Debug.Log("F117 screen texture saved: " + savedText + "; live: " + texture.width + "x" + texture.height +
                " mips=" + texture.useMipMap + " auto=" + texture.autoGenerateMips + " msaa=" + texture.antiAliasing +
                " filter=" + texture.filterMode + " aniso=" + texture.anisoLevel);
        if (texture == null || Saved("m_Width") != ScreenTextureWidth || Saved("m_Height") != ScreenTextureHeight ||
            Saved("m_MipMap") != 1 || Saved("m_GenerateMips") != 1 || Saved("m_AntiAliasing") != 2 ||
            Saved("m_TextureSettings.m_FilterMode") != (int)FilterMode.Trilinear || Saved("m_TextureSettings.m_Aniso") != 8)
            yield return ScreenTexturePath + " is not the 2048 x 1024 mipmapped screen texture (" +
                (texture == null ? "missing" : savedText) + ")";
        if (material == null || material.GetTexture("_EmissionMap") != texture)
            yield return ScreenMaterialPath + " does not show " + ScreenTexturePath;
        SerializedObject data = new SerializedObject(screen);
        Camera camera = data.FindProperty("cam")?.objectReferenceValue as Camera;
        if (camera == null || texture == null || camera.targetTexture != texture)
            yield return "the cockpit screen camera does not draw into " + ScreenTexturePath;
        if (texture == null || data.FindProperty("renderTexture")?.objectReferenceValue != texture)
            yield return "TacScreen.renderTexture is not " + ScreenTexturePath;
        if (material == null || data.FindProperty("screenMaterial")?.objectReferenceValue != material)
            yield return "TacScreen.screenMaterial is not " + ScreenMaterialPath;
        bool scaled = screen.GetComponentsInChildren<Canvas>(true).Any(canvas =>
            canvas.worldCamera == camera && camera != null && canvas.GetComponent<CanvasScaler>() is CanvasScaler scaler &&
            scaler.uiScaleMode == CanvasScaler.ScaleMode.ConstantPixelSize &&
            Mathf.Abs(scaler.scaleFactor - ScreenCanvasScale) < 1e-4f);
        if (!scaled)
            yield return "the cockpit screen canvas does not draw at 2 texels per canvas unit";
    }

    // For the contract validator: every cockpit screen mesh shows the F-117 screen material.
    internal static IEnumerable<string> CockpitScreenMaterialProblems(GameObject aircraftPrefab)
    {
        var material = AssetDatabase.LoadAssetAtPath<Material>(ScreenMaterialPath);
        Component cockpit = aircraftPrefab == null ? null : FindComponent(aircraftPrefab, "Cockpit");
        Renderer screen = cockpit == null
            ? null
            : new SerializedObject(cockpit).FindProperty("tacScreenRender")?.objectReferenceValue as Renderer;
        if (material == null || screen == null || screen.sharedMaterial != material)
            yield return "the cockpit screen renderer does not show " + ScreenMaterialPath;
    }

    // The F-117's three cockpit displays each show one rectangle of the 1024 x 512 screen texture:
    //   centre  x 1..810              upright, 0.239 mm per texel across, 0.278 up
    //   left    x 811..1017, y 336..500   display up = canvas -x (0.629 mm/texel), right = canvas +y (0.812)
    //   right   x 810..1019, y 154..314   display up = canvas -x (0.620), right = canvas +y (0.832)
    // Positions are canvas units from the canvas centre (one unit per texture texel); panels on the
    // side displays are turned a quarter turn; the unequal scales undo each display's stretch, so a
    // panel keeps its proportions on the glass (scale x = 0.7746 x scale y on the side displays,
    // 1.163 x on the centre). Jobs: centre = engines, weapon bays and the IRADS picture, left = radar
    // scope, right = stores/defensive; the HUD alone shows flight data. Side displays have about 1.6
    // canvas units per mm, so a side page holds one panel; text there is kept at 12 texels or more
    // on the 2048-texel screen (2 texels per canvas unit).
    internal sealed class ScreenPanel
    {
        internal readonly string Path;
        internal readonly Vector2 Position;
        internal readonly float Turn;
        internal readonly Vector2 Scale;

        internal ScreenPanel(string path, float x, float y, float turn, float scaleX, float scaleY)
        {
            Path = path;
            Position = new Vector2(x, y);
            Turn = turn;
            Scale = new Vector2(scaleX, scaleY);
        }
    }

    internal static readonly ScreenPanel[] ScreenPanels =
    {
        // Centre display, one grid (CentreGrid, x 20..780, y 18..490 from the top; gutters 16 / 14).
        // Top band (y 18..208.6): the engine page (x 20..382, y 18..134.8; ENG L | ENG R, THRUST and
        // RPM side by side) over the jet outline with its bay markers (weaponPanel, y 148.8..208.6),
        // and the status box (x 398..780): FUEL | HEAT | MASS over TWR. Bottom band: the THREATS card
        // across the full width (y 222.6..490, BuildThreatsCard). Engine readings 13 canvas units
        // high, FUEL/HEAT 16.5, MASS/TWR 19.7, threat rows 26.7. ENG L's state line stays left of the
        // lever (CentreLayoutProblems). A camera picture covers the whole display (BuildIradsWindow).
        new ScreenPanel("Canvas/Engine Panel", -311.0f, 179.6f, 0f, 0.934f, 0.803f),
        new ScreenPanel("Canvas/weaponPanel", -311.0f, 77.3f, 90f, 0.945f, 1.099f),
        new ScreenPanel("Canvas/StatusGauges", 77.0f, 142.7f, 0f, 0.623f, 0.536f),
        // Left display: the radar scope alone, upright, cut to its circle and clock (AssignScreenJobs):
        // canvas x 824..1004, y 338..498 from the top.
        new ScreenPanel("Canvas/FrontPanel", 402f, -162f, 90f, 0.381f, 0.4918f),
        // Right display: selected weapon, countermeasures and system states.
        new ScreenPanel("Canvas/SystemStatus", 380.5f, 21f, 0f, 0.961f, 0.716f)
    };

    // Each display has its own job; nothing on the glass repeats the HUD's flight data.
    //  - BasicFlightInstrument (heading, speed, horizon, climb, radar altitude) is an exact copy of
    //    the HUD: hidden, and taken out of MFDAppManager.apps (no updates) and BootHandler.bootObjects
    //    (its boot pulse would SetActive it again).
    //  - The throttle bar and both engines' throttle dials repeat the HUD's THROTTLE (one lever for
    //    both engines): hidden. Without its throttle row each engine column is title, thrust and RPM;
    //    the panel is cut to that height (three rows at the stock spacing: 30 + 2 x 75 + 3 x 21.15)
    //    so the engine page fits the top left of the centre display at a readable size.
    //  - The fuel bar moves to the middle of StatusGauges, where the throttle bar left a gap.
    //  - The radar scope (FrontPanel) has the left display alone. Its NAV/RESET/VIEW/CNTR column
    //    would be 11.4 texels high there on the 2048-texel screen, under 12: the column is hidden,
    //    the scope cut to 420 wide (the circle, 364 across, with the clock moved in beside it to
    //    x 152) and scaled up to fill the display's width. Range labels 12.4 texels, clock 19.2.
    //  - The countermeasure page's jammer row (WeaponCMStatus EWBar) belongs to a RadarJammer
    //    countermeasure, which the F-117 does not carry, so it would only read NO JAMMER. The
    //    F-117's jammer is the internal pod, a weapon shown on the stores page: the row is hidden.
    // Panels are hidden, never deleted: TacScreen, EngineTelemetry, StatusGauges and WeaponCMStatus
    // hold references.
    private const string FlightInstrumentsPath = "Canvas/BasicFlightInstrument";
    private const string JammerRowPath = "Canvas/SystemStatus/WeaponCMStatus/EWBar";
    private const string EnginePanelPath = "Canvas/Engine Panel";
    internal static readonly string[] HiddenRepeats =
    {
        FlightInstrumentsPath, "Canvas/StatusGauges/Throttle",
        EnginePanelPath + "/engL/ThrottleGauge1", EnginePanelPath + "/engR/ThrottleGauge1"
    };
    // The engine page's HorizontalLayoutGroup gives both engine columns the same width and the full
    // page height with a 16-unit gutter (17.14 x 0.934). Inside a column the stock VerticalLayoutGroup
    // is off: the title sits centred at the top and the THRUST and RPM groups (reading, dial, label)
    // side by side under it with even gaps. Positions are column units from the column centre, +y up;
    // a group's position is its centre, read from the gauge and its children at build time.
    private static readonly Vector2 EnginePanelSize = new Vector2(387.8f, 145.45f);
    private const float EngineColumnSpacing = 17.14f;
    private static readonly string[] EngineColumns = { "engL", "engR" };
    private const string EngineTitle = "Title";
    private static readonly Vector2 EngineTitlePosition = new Vector2(0f, 50.9f);
    private static readonly KeyValuePair<string, Vector2>[] EngineGroups =
    {
        new KeyValuePair<string, Vector2>("ThrustGauge1", new Vector2(-43.14f, -14.1f)),
        new KeyValuePair<string, Vector2>("RPMGauge1", new Vector2(43.14f, -14.1f))
    };
    // Centre-display grid and the lever the pilot sees over its top left corner, canvas units from
    // the top left. EngineStateHalfWidth: half of INOPERABLE, the longest engine state line, in
    // panel units (88 texels at x scale 1.28, render b6).
    private static readonly Rect CentreGrid = Rect.MinMaxRect(20f, 18f, 780f, 490f);
    private static readonly Rect LeverKeepOut = Rect.MinMaxRect(160f, 0f, 205f, 46f);
    private const float EngineStateHalfWidth = 34.4f;
    private static readonly string[] CentrePanels =
        { EnginePanelPath, "Canvas/weaponPanel", "Canvas/StatusGauges", ThreatsPath };
    // Status box: FUEL | HEAT | MASS over TWR in one short wide box (panel units, from its centre).
    private const string StatusGaugesPath = "Canvas/StatusGauges";
    private static readonly Vector2 StatusGaugesSize = new Vector2(613.0f, 355.7f);
    private static readonly KeyValuePair<string, Vector2>[] StatusGaugePositions =
    {
        new KeyValuePair<string, Vector2>(StatusGaugesPath + "/Fuel", new Vector2(-239f, -15f)),
        new KeyValuePair<string, Vector2>(StatusGaugesPath + "/IRGauge", new Vector2(-99f, 13f)),
        new KeyValuePair<string, Vector2>(StatusGaugesPath + "/Mass", new Vector2(135f, 67f)),
        new KeyValuePair<string, Vector2>(StatusGaugesPath + "/TWR", new Vector2(135f, -66f))
    };
    // The jet outline's frame: local x is the canvas height after the quarter turn.
    private static readonly Vector2 WeaponPanelSize = new Vector2(63.33f, 329.48f);
    private const string ScopePanelPath = "Canvas/FrontPanel";
    private const string ScopeMainPath = ScopePanelPath + "/MainPanel";
    private const string ScopeButtonsPath = ScopeMainPath + "/Buttons";
    private const string ScopeClockPath = ScopeMainPath + "/centerArea/TimePanel";
    private const float ScopeWidth = 420f;
    private const float ScopeClockX = 152f;
    private const string ScopeRadarPath = ScopeMainPath + "/centerArea/Radar";
    private const string ScopeClipName = "ScopeClip";

    // The scope's RectMask2D clips its range labels, sweep and contacts. RectMask2D builds its rect
    // from canvas-space corners 0 and 2, so under the panel's quarter turn that rect is inverted and
    // everything it clips is culled. The clip moves to ScopeClip, turned back to sit square on the
    // canvas, and the scope's parts go into ScopeContent, turned forward again, so they draw as before.
    private static void ClipScopeUpright(RectTransform radar, float turn)
    {
        RectMask2D stock = radar.GetComponent<RectMask2D>();
        if (stock == null)
            throw new InvalidOperationException(StockTacScreen + " " + ScopeRadarPath + " has no RectMask2D.");
        List<Transform> parts = radar.Cast<Transform>().ToList();
        Vector2 size = radar.rect.size;
        bool quarter = Mathf.Abs(Mathf.DeltaAngle(turn, 90f)) < 0.01f || Mathf.Abs(Mathf.DeltaAngle(turn, -90f)) < 0.01f;
        RectTransform clip = ScopeLayer(ScopeClipName, radar, -turn, quarter ? new Vector2(size.y, size.x) : size);
        RectMask2D mask = clip.gameObject.AddComponent<RectMask2D>();
        mask.padding = stock.padding;
        mask.softness = stock.softness;
        stock.enabled = false;
        RectTransform content = ScopeLayer("ScopeContent", clip, turn, size);
        foreach (Transform part in parts)
            part.SetParent(content, false);
    }

    private static RectTransform ScopeLayer(string name, RectTransform parent, float turn, Vector2 size)
    {
        var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = size;
        rect.localEulerAngles = new Vector3(0f, 0f, turn);
        rect.localScale = Vector3.one;
        return rect;
    }

    // As UGUI computes it: a RectMask2D whose canvas-space corner 2 is not right of and above
    // corner 0 has no valid rect and culls everything it clips.
    // Built from the local transforms below the canvas root: in the prefab the root's scale is 0
    // (the canvas sets it at run time), so world corners collapse to one point. A rect stretched
    // to the canvas has no size before run time; then only the direction of its axes decides.
    private static bool RectMaskUpright(RectMask2D mask, Transform canvasRoot)
    {
        Matrix4x4 toCanvas = Matrix4x4.identity;
        for (Transform node = mask.transform; node != null && node != canvasRoot; node = node.parent)
            toCanvas = Matrix4x4.TRS(node.localPosition, node.localRotation, node.localScale) * toCanvas;
        Rect rect = mask.rectTransform.rect;
        bool sized = rect.width > 0f && rect.height > 0f;
        Vector3 span = toCanvas.MultiplyVector(sized ? new Vector3(rect.width, rect.height, 0f) : new Vector3(1f, 1f, 0f));
        return sized
            ? span.x > mask.padding.x + mask.padding.z && span.y > mask.padding.y + mask.padding.w
            : span.x > 0f && span.y > 0f;
    }

    private static void AssignScreenJobs(GameObject root)
    {
        Transform canvas = FindComponent(root, "TacScreen").transform;
        Transform Need(string path)
        {
            Transform found = canvas.Find(path);
            if (found == null)
                throw new InvalidOperationException(StockTacScreen + " has no " + path +
                    "; the F-117 display pages no longer match the game.");
            return found;
        }

        foreach (string path in HiddenRepeats)
            Need(path).gameObject.SetActive(false);
        Need(JammerRowPath).gameObject.SetActive(false);
        ((RectTransform)Need(EnginePanelPath)).sizeDelta = EnginePanelSize;
        HorizontalLayoutGroup engineColumns = Need(EnginePanelPath).GetComponent<HorizontalLayoutGroup>();
        if (engineColumns == null)
            throw new InvalidOperationException(StockTacScreen + " " + EnginePanelPath + " has no HorizontalLayoutGroup.");
        engineColumns.spacing = EngineColumnSpacing;
        engineColumns.childControlWidth = true;
        engineColumns.childForceExpandWidth = true;
        engineColumns.childControlHeight = true;
        engineColumns.childForceExpandHeight = true;
        engineColumns.padding = new RectOffset(0, 0, 0, 0);
        foreach (string name in EngineColumns)
        {
            Transform column = Need(EnginePanelPath + "/" + name);
            foreach (LayoutGroup group in column.GetComponents<LayoutGroup>())
                group.enabled = false;
            foreach (ContentSizeFitter fitter in column.GetComponents<ContentSizeFitter>())
                fitter.enabled = false;
            PlaceCentre((RectTransform)Need(EnginePanelPath + "/" + name + "/" + EngineTitle), EngineTitlePosition, Vector2.zero);
            foreach (KeyValuePair<string, Vector2> group in EngineGroups)
            {
                var gauge = (RectTransform)Need(EnginePanelPath + "/" + name + "/" + group.Key);
                PlaceCentre(gauge, group.Value, GroupCentre(gauge));
            }
        }
        ((RectTransform)Need(StatusGaugesPath)).sizeDelta = StatusGaugesSize;
        foreach (KeyValuePair<string, Vector2> gauge in StatusGaugePositions)
            ((RectTransform)Need(gauge.Key)).anchoredPosition = gauge.Value;

        Need(ScopeButtonsPath).gameObject.SetActive(false);
        var scope = (RectTransform)Need(ScopePanelPath);
        scope.sizeDelta = new Vector2(ScopeWidth, scope.sizeDelta.y);
        var scopeMain = (RectTransform)Need(ScopeMainPath);
        scopeMain.sizeDelta = new Vector2(ScopeWidth, scopeMain.sizeDelta.y);
        scopeMain.anchoredPosition = new Vector2(ScopeWidth / 2f, scopeMain.anchoredPosition.y);
        var scopeClock = (RectTransform)Need(ScopeClockPath);
        scopeClock.anchoredPosition = new Vector2(ScopeClockX, scopeClock.anchoredPosition.y);
        ClipScopeUpright((RectTransform)Need(ScopeRadarPath),
            ScreenPanels.Single(panel => panel.Path == ScopePanelPath).Turn);

        GameObject instruments = Need(FlightInstrumentsPath).gameObject;
        Component apps = FindComponent(root, "MFDAppManager");
        if (apps == null)
            throw new InvalidOperationException(StockTacScreen + " has no MFDAppManager.");
        RemoveReference(apps, "apps", instruments);
        Component boot = FindComponent(root, "BootHandler");
        if (boot == null)
            throw new InvalidOperationException(StockTacScreen + " has no BootHandler.");
        RemoveReference(boot, "bootObjects", instruments);
    }

    // Puts the point `offset` (parent units from the rect's pivot) at `target` (parent units from the
    // parent's centre); anchors move to the parent's centre, the pivot stays.
    private static void PlaceCentre(RectTransform rect, Vector2 target, Vector2 offset)
    {
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = target - offset;
    }

    private static bool CentreAnchored(RectTransform rect) =>
        (rect.anchorMin - new Vector2(0.5f, 0.5f)).sqrMagnitude < 1e-8f && (rect.anchorMax - new Vector2(0.5f, 0.5f)).sqrMagnitude < 1e-8f;

    // Offset of a gauge group's centre (dial, reading and label) from the gauge's pivot, parent units.
    private static Vector2 GroupCentre(RectTransform rect)
    {
        Rect own = rect.rect;
        Vector2 min = own.min, max = own.max;
        foreach (RectTransform child in rect.Cast<Transform>().OfType<RectTransform>().Where(child => child.gameObject.activeSelf))
        {
            Vector2 anchor = own.min + Vector2.Scale((child.anchorMin + child.anchorMax) / 2f, own.size);
            Vector2 pivot = anchor + child.anchoredPosition;
            Vector2 scale = child.localScale;
            min = Vector2.Min(min, pivot + Vector2.Scale(child.rect.min, scale));
            max = Vector2.Max(max, pivot + Vector2.Scale(child.rect.max, scale));
        }
        return Vector2.Scale((min + max) / 2f, rect.localScale);
    }

    // Rebuilds a serialized list without the entries that point at the given GameObject (or one of
    // its components); exactly one must go and none may be left empty.
    private static void RemoveReference(Component owner, string field, GameObject target)
    {
        SerializedObject data = new SerializedObject(owner);
        SerializedProperty list = Require(data, field);
        var kept = new List<UnityEngine.Object>();
        for (int index = 0; index < list.arraySize; index++)
        {
            UnityEngine.Object entry = list.GetArrayElementAtIndex(index).objectReferenceValue;
            if (entry == null)
                throw new InvalidOperationException(owner.GetType().Name + "." + field + " has an empty entry.");
            if (!PointsAt(entry, target))
                kept.Add(entry);
        }
        if (kept.Count != list.arraySize - 1)
            throw new InvalidOperationException(owner.GetType().Name + "." + field + " lists " + target.name + " " +
                (list.arraySize - kept.Count) + " times, not once.");
        list.arraySize = kept.Count;
        for (int index = 0; index < kept.Count; index++)
            list.GetArrayElementAtIndex(index).objectReferenceValue = kept[index];
        data.ApplyModifiedPropertiesWithoutUndo();
    }

    private static bool PointsAt(UnityEngine.Object entry, GameObject target)
    {
        return entry == target || (entry is Component component && component.gameObject == target);
    }

    // The IRADS window: the stock screen shows the target camera (TargetCam, and LandingCam on
    // approach; RawImages on TargetWindowRender that TacScreen switches on with the camera) over the
    // scope. Here the scope has the left display and both pictures move into a window over the
    // whole centre display (canvas x 3..788, y 3..505 from the top; the right bezel covers about the
    // display's last 10 texels). The window draws nothing itself: BootHandler turns it on and fades
    // it in after the boot, and the centre then shows its own pages until TacScreen turns a picture
    // on. It is the last panel, so a picture covers them. Each picture is 785 x 450 (3:2 on the
    // glass, 188 x 125 mm) with its stock black bars filling the 26 units above (block1) and below
    // (block2). TacScreen would hide the scope clock while a picture shows (targetCamHidesTime);
    // the picture no longer covers the scope, so that is off.
    private const string IradsWindowPath = "Canvas/IradsWindow";
    private const string CameraAreaPath = "Canvas/FrontPanel/MainPanel/centerArea";
    private static readonly string[] IradsPictures = { "TargetCam", "LandingCam" };
    private const string IradsBarAbove = "block1";
    private static readonly string[] IradsPictureBars = { IradsBarAbove, "block2" };
    private static readonly string[] IradsDroppedParts = { "IdleLabel", "Frame" };
    private static readonly KeyValuePair<string, string>[] IradsDisplayFields =
    {
        new KeyValuePair<string, string>("targetCamDisplay", IradsWindowPath + "/TargetCam"),
        new KeyValuePair<string, string>("landingCamDisplay", IradsWindowPath + "/LandingCam")
    };
    private static readonly Vector2 IradsWindowPosition = new Vector2(-116.5f, 2f);
    private static readonly Vector2 IradsWindowSize = new Vector2(785f, 502f);
    private static readonly Vector2 IradsPictureSize = new Vector2(785f, 450f);
    private const float IradsBarHeight = 26f;

    private static void BuildIradsWindow(GameObject root)
    {
        Transform screen = FindComponent(root, "TacScreen").transform;
        Transform Need(string path)
        {
            Transform found = screen.Find(path);
            if (found == null)
                throw new InvalidOperationException(StockTacScreen + " has no " + path +
                    "; the F-117 IRADS window no longer matches the game.");
            return found;
        }

        Transform canvas = Need("Canvas");
        var window = new GameObject("IradsWindow", typeof(RectTransform), typeof(CanvasGroup));
        var rect = (RectTransform)window.transform;
        rect.SetParent(canvas, false);
        rect.SetAsLastSibling();
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = IradsWindowPosition;
        rect.sizeDelta = IradsWindowSize;

        foreach (string name in IradsPictures)
        {
            var picture = (RectTransform)Need(CameraAreaPath + "/" + name);
            picture.SetParent(rect, false);
            picture.anchorMin = picture.anchorMax = picture.pivot = new Vector2(0.5f, 0.5f);
            picture.anchoredPosition = Vector2.zero;
            picture.sizeDelta = IradsPictureSize;
            picture.localEulerAngles = Vector3.zero;
            picture.localScale = Vector3.one;
            picture.gameObject.SetActive(false);
            foreach (string bar in IradsPictureBars)
            {
                var block = picture.Find(bar) as RectTransform;
                if (block == null)
                    throw new InvalidOperationException(StockTacScreen + " " + name + " has no " + bar +
                        "; the F-117 IRADS window no longer matches the game.");
                float edge = bar == IradsBarAbove ? 1f : 0f;
                block.anchorMin = new Vector2(0f, edge);
                block.anchorMax = new Vector2(1f, edge);
                block.pivot = new Vector2(0.5f, 1f - edge);
                block.anchoredPosition = Vector2.zero;
                block.sizeDelta = new Vector2(0f, IradsBarHeight);
                block.localEulerAngles = Vector3.zero;
                block.localScale = Vector3.one;
                block.gameObject.SetActive(true);
            }
        }

        SerializedObject tacData = new SerializedObject(FindComponent(root, "TacScreen"));
        Require(tacData, "targetCamHidesTime").boolValue = false;
        tacData.ApplyModifiedPropertiesWithoutUndo();

        Component boot = FindComponent(root, "BootHandler");
        if (boot == null)
            throw new InvalidOperationException(StockTacScreen + " has no BootHandler.");
        SerializedObject bootData = new SerializedObject(boot);
        SerializedProperty bootObjects = Require(bootData, "bootObjects");
        bootObjects.arraySize++;
        bootObjects.GetArrayElementAtIndex(bootObjects.arraySize - 1).objectReferenceValue = window;
        bootData.ApplyModifiedPropertiesWithoutUndo();
    }

    private static IEnumerable<string> IradsProblems(Transform screen, GameObject root)
    {
        RectTransform window = screen.Find(IradsWindowPath) as RectTransform;
        if (window == null)
        {
            yield return "the cockpit screen has no IRADS window";
            yield break;
        }
        if ((window.anchoredPosition - IradsWindowPosition).magnitude > 0.01f ||
            (window.sizeDelta - IradsWindowSize).magnitude > 0.01f || window.localScale != Vector3.one ||
            window.GetComponent<CanvasGroup>() == null)
            yield return "the IRADS window does not cover the centre display";
        if (window.GetComponents<Graphic>().Any(graphic => graphic.enabled))
            yield return "the IRADS window draws over the centre display's pages with no picture on";
        foreach (string part in IradsDroppedParts)
            if (window.Find(part) != null)
                yield return "the IRADS window still has its " + part + ", which would cover the centre display";
        foreach (ScreenPanel panel in ScreenPanels)
        {
            Transform other = screen.Find(panel.Path);
            if (other != null && other.parent == window.parent && other.GetSiblingIndex() > window.GetSiblingIndex())
                yield return panel.Path + " draws over the IRADS picture";
        }
        foreach (string name in IradsPictures)
        {
            if (screen.Find(CameraAreaPath + "/" + name) != null)
                yield return "the camera picture " + name + " still covers the scope";
            RectTransform picture = window.Find(name) as RectTransform;
            if (picture == null || picture.gameObject.activeSelf ||
                (picture.anchorMin - new Vector2(0.5f, 0.5f)).sqrMagnitude > 1e-8f ||
                (picture.anchorMax - new Vector2(0.5f, 0.5f)).sqrMagnitude > 1e-8f ||
                picture.anchoredPosition.magnitude > 0.01f || (picture.sizeDelta - IradsPictureSize).magnitude > 0.01f ||
                picture.localScale != Vector3.one)
                yield return "the camera picture " + name + " does not fill the IRADS window, or is on before its camera";
            foreach (string bar in IradsPictureBars)
            {
                RectTransform block = window.Find(name + "/" + bar) as RectTransform;
                float edge = bar == IradsBarAbove ? 1f : 0f;
                if (block == null || !block.gameObject.activeSelf || block.localScale != Vector3.one ||
                    Mathf.Abs(block.sizeDelta.y - IradsBarHeight) > 0.01f || Mathf.Abs(block.sizeDelta.x) > 0.01f ||
                    Mathf.Abs(block.anchorMin.y - edge) > 1e-4f || Mathf.Abs(block.anchorMax.y - edge) > 1e-4f ||
                    Mathf.Abs(block.pivot.y - (1f - edge)) > 1e-4f || block.anchoredPosition.magnitude > 0.01f)
                    yield return "the camera picture " + name + "'s black bar " + bar + " does not fill its strip of the window";
            }
        }
        Component tacScreen = FindComponent(root, "TacScreen");
        SerializedObject tacData = new SerializedObject(tacScreen);
        if (tacData.FindProperty("targetCamHidesTime")?.boolValue != false)
            yield return "TacScreen.targetCamHidesTime would hide the scope clock while a camera picture shows";
        foreach (KeyValuePair<string, string> field in IradsDisplayFields)
        {
            GameObject shown = tacData.FindProperty(field.Key)?.objectReferenceValue as GameObject;
            if (shown == null || shown != screen.Find(field.Value)?.gameObject)
                yield return "TacScreen." + field.Key + " does not show " + field.Value;
        }
        Component boot = FindComponent(root, "BootHandler");
        SerializedProperty bootObjects = boot == null ? null : new SerializedObject(boot).FindProperty("bootObjects");
        bool booted = false;
        for (int index = 0; bootObjects != null && index < bootObjects.arraySize; index++)
            booted |= bootObjects.GetArrayElementAtIndex(index).objectReferenceValue == window.gameObject;
        if (!booted)
            yield return "BootHandler.bootObjects does not list " + IradsWindowPath;
    }

    private static IEnumerable<string> ScreenJobProblems(Transform canvas, GameObject root)
    {
        foreach (string path in HiddenRepeats)
        {
            Transform hidden = canvas.Find(path);
            if (hidden == null || hidden.gameObject.activeSelf)
                yield return "HUD repeat " + path + " is not hidden on the cockpit displays";
        }
        Transform jammerRow = canvas.Find(JammerRowPath);
        if (jammerRow == null || jammerRow.gameObject.activeSelf)
            yield return "the countermeasure page's jammer row " + JammerRowPath + " is not hidden";
        RectTransform engines = canvas.Find(EnginePanelPath) as RectTransform;
        if (engines == null || (engines.sizeDelta - EnginePanelSize).magnitude > 0.01f)
            yield return "the engine page is not cut to its three rows";
        HorizontalLayoutGroup engineColumns = engines == null ? null : engines.GetComponent<HorizontalLayoutGroup>();
        if (engineColumns == null || Mathf.Abs(engineColumns.spacing - EngineColumnSpacing) > 0.01f ||
            !engineColumns.childControlWidth || !engineColumns.childForceExpandWidth ||
            !engineColumns.childControlHeight || !engineColumns.childForceExpandHeight ||
            engineColumns.padding.horizontal != 0 || engineColumns.padding.vertical != 0)
            yield return "the engine page does not split its width into two equal full-height engine columns";
        foreach (string name in EngineColumns)
        {
            Transform column = canvas.Find(EnginePanelPath + "/" + name);
            if (column == null)
            {
                yield return "engine column " + name + " is missing";
                continue;
            }
            if (column.GetComponents<LayoutGroup>().Any(group => group.enabled) ||
                column.GetComponents<ContentSizeFitter>().Any(fitter => fitter.enabled))
                yield return "engine column " + name + " still re-stacks its readings with a layout group";
            RectTransform title = column.Find(EngineTitle) as RectTransform;
            if (title == null || !CentreAnchored(title) || (title.anchoredPosition - EngineTitlePosition).magnitude > 0.01f)
                yield return "engine column " + name + " title is not centred at the top";
            foreach (KeyValuePair<string, Vector2> group in EngineGroups)
            {
                RectTransform gauge = column.Find(group.Key) as RectTransform;
                if (gauge == null || !gauge.gameObject.activeSelf || !CentreAnchored(gauge) ||
                    (gauge.anchoredPosition + GroupCentre(gauge) - group.Value).magnitude > 0.01f)
                    yield return "engine column " + name + " " + group.Key + " is not at its side-by-side position";
            }
        }
        foreach (string problem in CentreLayoutProblems(canvas))
            yield return problem;
        RectTransform status = canvas.Find(StatusGaugesPath) as RectTransform;
        if (status == null || (status.sizeDelta - StatusGaugesSize).magnitude > 0.01f)
            yield return "the status box is not cut to its short wide size";
        foreach (KeyValuePair<string, Vector2> gauge in StatusGaugePositions)
        {
            RectTransform rect = canvas.Find(gauge.Key) as RectTransform;
            if (rect == null || !CentreAnchored(rect) || (rect.anchoredPosition - gauge.Value).magnitude > 0.01f)
                yield return "status gauge " + gauge.Key + " is not at its FUEL | HEAT | MASS over TWR position";
        }
        foreach (string problem in ThreatsContractProblems(canvas, root))
            yield return problem;
        Transform scopeButtons = canvas.Find(ScopeButtonsPath);
        RectTransform scope = canvas.Find(ScopePanelPath) as RectTransform;
        RectTransform scopeMain = canvas.Find(ScopeMainPath) as RectTransform;
        RectTransform scopeClock = canvas.Find(ScopeClockPath) as RectTransform;
        if (scopeButtons == null || scopeButtons.gameObject.activeSelf || scope == null || scopeMain == null ||
            scopeClock == null || Mathf.Abs(scope.sizeDelta.x - ScopeWidth) > 0.01f ||
            Mathf.Abs(scopeMain.sizeDelta.x - ScopeWidth) > 0.01f ||
            Mathf.Abs(scopeMain.anchoredPosition.x - ScopeWidth / 2f) > 0.01f ||
            Mathf.Abs(scopeClock.anchoredPosition.x - ScopeClockX) > 0.01f)
            yield return "the radar scope is not cut to its circle and clock for the left display";
        Transform canvasRoot = canvas.Find("Canvas");
        foreach (RectMask2D mask in canvas.GetComponentsInChildren<RectMask2D>(true))
            if (mask.enabled && canvasRoot != null && !RectMaskUpright(mask, canvasRoot))
                yield return "the RectMask2D on " + mask.name + " is turned on the canvas, so it culls everything it clips";
        // The scope's range labels, sweep and contacts must sit under an enabled, upright clip.
        Transform radar = canvas.Find(ScopeRadarPath);
        Graphic rings = radar == null ? null : radar.GetComponent<Graphic>();
        if (radar == null || radar.GetComponent<RectMask2D>() is RectMask2D stockMask && stockMask.enabled)
            yield return "the radar scope still clips with its own RectMask2D, which the panel's turn inverts";
        else
        {
            SerializedObject tacData = new SerializedObject(FindComponent(root, "TacScreen"));
            IEnumerable<Transform> scopeParts = radar.GetComponentsInChildren<Graphic>(true)
                .Where(graphic => graphic != rings).Select(graphic => graphic.transform)
                .Concat(new[] { "iconLayer", "radarCone", "scanLine" }.Select(field =>
                    (tacData.FindProperty(field)?.objectReferenceValue as Component)?.transform)).Distinct();
            foreach (Transform part in scopeParts)
            {
                RectMask2D clip = part == null ? null : part.GetComponentsInParent<RectMask2D>(true)
                    .FirstOrDefault(mask => mask.enabled);
                if (part == null || clip == null || clip.name != ScopeClipName || !part.IsChildOf(radar))
                    yield return "radar scope part " + (part == null ? "(missing)" : part.name) +
                        " is not clipped by " + ScopeRadarPath + "/" + ScopeClipName;
            }
        }
        Transform instruments = canvas.Find(FlightInstrumentsPath);
        foreach (KeyValuePair<string, string> list in new[]
                 {
                     new KeyValuePair<string, string>("MFDAppManager", "apps"),
                     new KeyValuePair<string, string>("BootHandler", "bootObjects")
                 })
        {
            Component owner = FindComponent(root, list.Key);
            if (owner == null)
            {
                yield return "the cockpit screen has no " + list.Key;
                continue;
            }
            SerializedProperty entries = new SerializedObject(owner).FindProperty(list.Value);
            if (entries == null || !entries.isArray)
            {
                yield return list.Key + "." + list.Value + " is missing";
                continue;
            }
            for (int index = 0; index < entries.arraySize; index++)
            {
                UnityEngine.Object entry = entries.GetArrayElementAtIndex(index).objectReferenceValue;
                if (entry == null)
                    yield return list.Key + "." + list.Value + " has an empty entry";
                else if (instruments != null && PointsAt(entry, instruments.gameObject))
                    yield return list.Key + "." + list.Value + " still lists " + FlightInstrumentsPath;
            }
        }
    }

    // The centre panel's rect on the 1024 x 512 canvas, from the top left, built from its own
    // position, size, scale and turn (the prefab's root scale is 0, so world corners are no use).
    private static Rect CentreRect(RectTransform panel)
    {
        Vector2 size = new Vector2(panel.sizeDelta.x * panel.localScale.x, panel.sizeDelta.y * panel.localScale.y);
        float turn = Mathf.Abs(Mathf.DeltaAngle(panel.localEulerAngles.z, 0f));
        if (Mathf.Abs(turn - 90f) < 0.01f)
            size = new Vector2(size.y, size.x);
        Vector2 centre = new Vector2(512f + panel.anchoredPosition.x, 256f - panel.anchoredPosition.y);
        return new Rect(centre - size / 2f, size);
    }

    // Each centre panel sits inside the grid and clear of the others; only the engine page reaches
    // the lever's corner, and there each engine's state line (centred in its column) must stay
    // clear of the lever.
    private static IEnumerable<string> CentreLayoutProblems(Transform canvas)
    {
        const float slack = 0.5f;
        var rects = new List<KeyValuePair<string, Rect>>();
        foreach (string path in CentrePanels)
        {
            RectTransform panel = canvas.Find(path) as RectTransform;
            if (panel == null)
            {
                yield return "centre display panel " + path + " is missing";
                continue;
            }
            Rect rect = CentreRect(panel);
            if (rect.xMin < CentreGrid.xMin - slack || rect.xMax > CentreGrid.xMax + slack ||
                rect.yMin < CentreGrid.yMin - slack || rect.yMax > CentreGrid.yMax + slack)
                yield return "centre display panel " + path + " leaves the centre grid";
            if (path != EnginePanelPath && rect.Overlaps(LeverKeepOut))
                yield return "centre display panel " + path + " is under the lever";
            rects.Add(new KeyValuePair<string, Rect>(path, rect));
        }
        for (int first = 0; first < rects.Count; first++)
            for (int second = first + 1; second < rects.Count; second++)
                if (rects[first].Value.Overlaps(rects[second].Value))
                    yield return "centre display panels " + rects[first].Key + " and " + rects[second].Key + " overlap";
        RectTransform engines = canvas.Find(EnginePanelPath) as RectTransform;
        if (engines == null)
            yield break;
        Rect page = CentreRect(engines);
        float column = (engines.sizeDelta.x - EngineColumnSpacing) / 2f;
        float scale = engines.localScale.x;
        foreach (float centre in new[] { column / 2f, column + EngineColumnSpacing + column / 2f })
        {
            float left = page.xMin + (centre - EngineStateHalfWidth) * scale;
            float right = page.xMin + (centre + EngineStateHalfWidth) * scale;
            if (right > LeverKeepOut.xMin && left < LeverKeepOut.xMax && page.yMin < LeverKeepOut.yMax)
                yield return "an engine state line on the centre display is under the lever";
        }
    }

    private static void ArrangeScreenPanels(GameObject root)
    {
        Component screen = FindComponent(root, "TacScreen");
        if (screen == null)
            throw new InvalidOperationException(TacScreenPath + " has no TacScreen component.");
        var centre = new Vector2(0.5f, 0.5f);
        foreach (ScreenPanel panel in ScreenPanels)
        {
            RectTransform rect = screen.transform.Find(panel.Path) as RectTransform;
            if (rect == null)
                throw new InvalidOperationException(StockTacScreen + " has no panel " + panel.Path +
                    "; the F-117 cockpit layout no longer matches the game.");
            rect.anchorMin = centre;
            rect.anchorMax = centre;
            rect.pivot = centre;
            rect.anchoredPosition = panel.Position;
            rect.localEulerAngles = new Vector3(0f, 0f, panel.Turn);
            rect.localScale = new Vector3(panel.Scale.x, panel.Scale.y, 1f);
        }
    }

    // THREATS card: the full-width bottom band of the centre display (canvas x 20..780, y 222.6..490).
    // Made here as text and images in the stock screen style (the stock label's font, material and
    // green); the runtime plugin fills it. Its children use square units (x scale 1.163 on the card,
    // so text keeps its proportions on the glass), from the card's top left. Column edges, rows and
    // sizes follow the v4 layout (stealth-readout in_screen_v4.py) at a 26.7-unit row font.
    private const string ThreatsPath = "Canvas/F117Threats";
    private const string ThreatsStyleLabel = "Canvas/StatusGauges/Fuel/Title Fuel";
    private const string ThreatBoxPath = UiRoot + "/F117_ThreatBox.png";
    private const float CentreAspect = 1.163f;
    private static readonly Vector2 ThreatsPosition = new Vector2(-112f, -100.3f);
    private static readonly Vector2 ThreatsSize = new Vector2(653.5f, 267.4f);
    internal const int ThreatRowCount = 4;
    private const float ThreatRowFont = 26.7f;
    private const float ThreatTitleFont = 28.4f;
    private const float ThreatHeadFont = 19.5f;
    private const float ThreatMargin = 24.8f;
    private const float ThreatTop = 14.3f;
    private const float ThreatHeaderY = 55.3f;
    private const float ThreatRuleY = 80.2f;
    private const float ThreatRow0 = 92.7f;
    private const float ThreatRowStep = 44.56f;
    private const float ThreatCellPad = 3.56f;
    private static readonly Vector2 ThreatCellBox = new Vector2(80.1f, 35.6f);
    private static readonly Vector2 ThreatTagSize = new Vector2(160f, 26f);
    private static readonly Vector2 ThreatTagPad = new Vector2(10.7f, 7.1f);
    private static readonly string[] ThreatColumns = { "Radar", "Visual", "IR", "Dist" };
    private static readonly string[] ThreatHeaders = { "RADAR KM", "VISUAL KM", "IR KM", "DIST KM" };
    private static readonly float[] ThreatColumnEdges = { 302.0f, 426.0f, 526.2f, 628.7f };
    private static readonly string[] ThreatBoxColumns = { "Radar", "Visual", "IR" };
    private const int TmpLeft = 1, TmpCentre = 2, TmpRight = 4, TmpTop = 256, TmpConverted = 65535;

    // Cell box: white 8 x 8 sprite, sliced with a 2-pixel border, solid centre; the runtime shows the
    // outline (JAM) by turning fillCenter off.
    private static Sprite CreateThreatBoxSprite()
    {
        var texture = new Texture2D(8, 8, TextureFormat.RGBA32, false);
        texture.SetPixels32(Enumerable.Repeat(new Color32(255, 255, 255, 255), 64).ToArray());
        byte[] bytes = texture.EncodeToPNG();
        UnityEngine.Object.DestroyImmediate(texture);
        Directory.CreateDirectory(UiRoot);
        if (!File.Exists(ThreatBoxPath) || !File.ReadAllBytes(ThreatBoxPath).SequenceEqual(bytes))
            File.WriteAllBytes(ThreatBoxPath, bytes);
        AssetDatabase.ImportAsset(ThreatBoxPath, ImportAssetOptions.ForceSynchronousImport);
        TextureImporter importer = AssetImporter.GetAtPath(ThreatBoxPath) as TextureImporter;
        if (importer == null)
            throw new InvalidOperationException(ThreatBoxPath + " has no TextureImporter.");
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        var settings = new TextureImporterSettings();
        importer.ReadTextureSettings(settings);
        settings.spriteMeshType = SpriteMeshType.FullRect;
        settings.spriteAlignment = (int)SpriteAlignment.Center;
        settings.spritePixelsPerUnit = 100f;
        settings.spriteBorder = new Vector4(2f, 2f, 2f, 2f);
        settings.spriteExtrude = 0;
        importer.SetTextureSettings(settings);
        importer.mipmapEnabled = false;
        importer.isReadable = false;
        importer.filterMode = FilterMode.Point;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.SaveAndReimport();
        return LoadSprite(ThreatBoxPath);
    }

    private static RectTransform ThreatRect(string name, Transform parent, Vector2 anchor, Vector2 pivot,
        Vector2 position, Vector2 size)
    {
        var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = anchor;
        rect.pivot = pivot;
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
        rect.localEulerAngles = Vector3.zero;
        rect.localScale = Vector3.one;
        return rect;
    }

    // A game style applier (TextStyleApplier and the like) repaints its text in the theme's colour.
    private static bool IsStyleApplier(Component component)
    {
        for (Type type = component == null ? null : component.GetType(); type != null; type = type.BaseType)
            if (type.Name == "StyleApplierBase")
                return true;
        return false;
    }

    // A copy of the stock label (same font asset, material and green), retargeted. A text whose
    // colour the runtime sets (unstyled) loses the game's style applier, which would repaint it.
    private static RectTransform ThreatText(GameObject style, string name, Transform parent, Vector2 pivot,
        Vector2 position, Vector2 size, float fontSize, int horizontal, string text, bool black = false,
        bool unstyled = false)
    {
        GameObject clone = UnityEngine.Object.Instantiate(style, parent, false);
        clone.name = name;
        clone.SetActive(true);
        foreach (Transform child in clone.transform.Cast<Transform>().ToList())
            UnityEngine.Object.DestroyImmediate(child.gameObject);
        if (unstyled)
        {
            List<Component> appliers = clone.GetComponents<Component>().Where(IsStyleApplier).ToList();
            if (appliers.Count == 0)
                throw new InvalidOperationException(ThreatsStyleLabel + " has no style applier; the F-117 THREATS " +
                    name + " text no longer matches the game.");
            foreach (Component applier in appliers)
                UnityEngine.Object.DestroyImmediate(applier);
        }
        var rect = (RectTransform)clone.transform;
        rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = pivot;
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
        rect.localEulerAngles = Vector3.zero;
        rect.localScale = Vector3.one;
        SerializedObject data = new SerializedObject(FindTextComponent(clone.transform));
        SetString(data, "m_text", text);
        Set(data, "m_fontSize", fontSize);
        Set(data, "m_fontSizeBase", fontSize);
        Set(data, "m_enableAutoSizing", false);
        Set(data, "m_HorizontalAlignment", horizontal);
        Set(data, "m_VerticalAlignment", TmpTop);
        Set(data, "m_textAlignment", TmpConverted);
        if (data.FindProperty("m_TextWrappingMode") != null)
            Set(data, "m_TextWrappingMode", 0);
        else
            Set(data, "m_enableWordWrapping", false);
        Set(data, "m_overflowMode", 0);
        if (black)
        {
            Require(data, "m_fontColor").colorValue = Color.black;
            Require(data, "m_fontColor32").colorValue = Color.black;
        }
        data.ApplyModifiedPropertiesWithoutUndo();
        return rect;
    }

    private static Image ThreatImage(RectTransform rect, Sprite sprite, Color colour)
    {
        Image image = rect.gameObject.AddComponent<Image>();
        image.sprite = sprite;
        image.type = sprite != null && sprite.border != Vector4.zero ? Image.Type.Sliced : Image.Type.Simple;
        image.fillCenter = true;
        image.color = colour;
        image.raycastTarget = false;
        return image;
    }

    private static void BuildThreatsCard(GameObject root, Sprite boxSprite)
    {
        Transform canvas = FindComponent(root, "TacScreen").transform;
        Transform Need(string path)
        {
            Transform found = canvas.Find(path);
            if (found == null)
                throw new InvalidOperationException(StockTacScreen + " has no " + path +
                    "; the F-117 THREATS card no longer matches the game.");
            return found;
        }

        GameObject style = Need(ThreatsStyleLabel).gameObject;
        Color green = new SerializedObject(FindTextComponent(style.transform)).FindProperty("m_fontColor").colorValue;
        Image stockFrame = Need(StatusGaugesPath).GetComponent<Image>() ?? Need(StationRoot).GetComponent<Image>();
        if (stockFrame == null || stockFrame.sprite == null)
            throw new InvalidOperationException(StockTacScreen + " " + StatusGaugesPath + " has no framed Image to copy.");

        Transform irads = Need(IradsWindowPath);
        var card = ThreatRect("F117Threats", irads.parent, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            ThreatsPosition, ThreatsSize);
        card.localScale = new Vector3(CentreAspect, 1f, 1f);
        card.SetSiblingIndex(irads.GetSiblingIndex());
        Image frame = card.gameObject.AddComponent<Image>();
        frame.sprite = stockFrame.sprite;
        frame.type = stockFrame.type;
        frame.fillCenter = stockFrame.fillCenter;
        frame.pixelsPerUnitMultiplier = stockFrame.pixelsPerUnitMultiplier;
        frame.color = stockFrame.color;
        frame.material = stockFrame.material;
        frame.raycastTarget = false;

        float width = ThreatsSize.x;
        ThreatText(style, "Title", card, new Vector2(0.5f, 1f), new Vector2(width / 2f, -8.9f),
            new Vector2(300f, 36f), ThreatTitleFont, TmpCentre, "THREATS");
        ThreatText(style, "Rcs", card, new Vector2(0f, 1f), new Vector2(ThreatMargin, -ThreatTop),
            new Vector2(230f, 26f), ThreatHeadFont, TmpLeft, string.Empty);
        // The tag's green box is drawn first (a sibling just before the black text), right-aligned
        // with the text; the runtime sets its width to the text's plus ThreatTagPad.x.
        RectTransform tagBox = ThreatRect("TagBox", card, new Vector2(0f, 1f), new Vector2(1f, 1f),
            new Vector2(ThreatColumnEdges[3] + ThreatTagPad.x / 2f, -ThreatTop + ThreatTagPad.y / 2f),
            ThreatTagSize + ThreatTagPad);
        ThreatImage(tagBox, null, green);
        tagBox.gameObject.SetActive(false);
        RectTransform tag = ThreatText(style, "Tag", card, new Vector2(1f, 1f), new Vector2(ThreatColumnEdges[3], -ThreatTop),
            ThreatTagSize, ThreatHeadFont, TmpRight, string.Empty, black: true, unstyled: true);
        tag.gameObject.SetActive(false);

        RectTransform header = ThreatRect("Header", card, new Vector2(0f, 1f), new Vector2(0f, 1f), Vector2.zero, Vector2.zero);
        for (int column = 0; column < ThreatColumns.Length; column++)
            ThreatText(style, ThreatColumns[column], header, new Vector2(1f, 1f),
                new Vector2(ThreatColumnEdges[column], -ThreatHeaderY), new Vector2(130f, 26f), ThreatHeadFont, TmpRight,
                ThreatHeaders[column]);
        ThreatImage(ThreatRect("Rule", card, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(21.4f, -ThreatRuleY),
            new Vector2(width - 42.8f, 1.5f)), null, green);

        for (int index = 0; index < ThreatRowCount; index++)
        {
            RectTransform row = ThreatRect("Row" + index, card, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(0f, -(ThreatRow0 + ThreatRowStep * index - ThreatCellPad)), Vector2.zero);
            ThreatText(style, "Name", row, new Vector2(0f, 1f), new Vector2(ThreatMargin, -ThreatCellPad),
                new Vector2(250f, 34f), ThreatRowFont, TmpLeft, string.Empty);
            for (int column = 0; column < ThreatColumns.Length; column++)
            {
                // A highlight box is drawn first (a sibling just before its number), in the row's
                // space: top-right 7.1 right of the cell's right edge at the row top, ThreatCellBox
                // in size, so it stays clear of the neighbouring columns.
                if (ThreatBoxColumns.Contains(ThreatColumns[column]))
                {
                    RectTransform box = ThreatRect(ThreatColumns[column] + "Box", row, new Vector2(0f, 1f), Vector2.one,
                        new Vector2(ThreatColumnEdges[column] + 7.1f, 0f), ThreatCellBox);
                    ThreatImage(box, boxSprite, green);
                    box.gameObject.SetActive(false);
                }
                ThreatText(style, ThreatColumns[column], row, new Vector2(1f, 1f),
                    new Vector2(ThreatColumnEdges[column], -ThreatCellPad), new Vector2(110f, 34f), ThreatRowFont,
                    TmpRight, string.Empty, unstyled: ThreatBoxColumns.Contains(ThreatColumns[column]));
            }
        }

        // The boot hides the card with the other panels and brings it back with them.
        Component boot = FindComponent(root, "BootHandler");
        if (boot == null)
            throw new InvalidOperationException(StockTacScreen + " has no BootHandler.");
        card.gameObject.AddComponent<CanvasGroup>();
        SerializedObject bootData = new SerializedObject(boot);
        SerializedProperty bootObjects = Require(bootData, "bootObjects");
        bootObjects.arraySize++;
        bootObjects.GetArrayElementAtIndex(bootObjects.arraySize - 1).objectReferenceValue = card.gameObject;
        bootData.ApplyModifiedPropertiesWithoutUndo();
    }

    // Every object of the THREATS card contract, with its component. Each box is the sibling just
    // before its text, so the text draws over it (a child would draw over its own number).
    private static IEnumerable<string> ThreatsContractProblems(Transform canvas, GameObject root)
    {
        var needs = new List<KeyValuePair<string, string>>
        {
            new KeyValuePair<string, string>(ThreatsPath, "Image"),
            new KeyValuePair<string, string>(ThreatsPath, "CanvasGroup"),
            new KeyValuePair<string, string>(ThreatsPath + "/Title", "TextMeshProUGUI"),
            new KeyValuePair<string, string>(ThreatsPath + "/Rcs", "TextMeshProUGUI"),
            new KeyValuePair<string, string>(ThreatsPath + "/TagBox", "Image"),
            new KeyValuePair<string, string>(ThreatsPath + "/Tag", "TextMeshProUGUI"),
            new KeyValuePair<string, string>(ThreatsPath + "/Rule", "Image")
        };
        needs.AddRange(ThreatColumns.Select(column =>
            new KeyValuePair<string, string>(ThreatsPath + "/Header/" + column, "TextMeshProUGUI")));
        var boxed = new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>(ThreatsPath + "/TagBox", ThreatsPath + "/Tag") };
        for (int index = 0; index < ThreatRowCount; index++)
        {
            string row = ThreatsPath + "/Row" + index;
            needs.Add(new KeyValuePair<string, string>(row + "/Name", "TextMeshProUGUI"));
            foreach (string column in ThreatColumns)
                needs.Add(new KeyValuePair<string, string>(row + "/" + column, "TextMeshProUGUI"));
            foreach (string column in ThreatBoxColumns)
            {
                needs.Add(new KeyValuePair<string, string>(row + "/" + column + "Box", "Image"));
                boxed.Add(new KeyValuePair<string, string>(row + "/" + column + "Box", row + "/" + column));
            }
        }
        foreach (KeyValuePair<string, string> need in needs)
        {
            Transform found = canvas.Find(need.Key);
            if (found == null || !(found is RectTransform) ||
                !found.GetComponents<Component>().Any(component => component != null && component.GetType().Name == need.Value))
                yield return "THREATS card object " + need.Key + " is missing or has no " + need.Value;
        }
        foreach (KeyValuePair<string, string> pair in boxed)
        {
            Transform box = canvas.Find(pair.Key);
            Transform text = canvas.Find(pair.Value);
            if (box == null || text == null)
                continue;
            if (box.parent != text.parent || box.GetSiblingIndex() + 1 != text.GetSiblingIndex())
                yield return "THREATS card " + pair.Key + " is not the sibling just before " + pair.Value + " (it would hide the text)";
            if (box.gameObject.activeSelf)
                yield return "THREATS card " + pair.Key + " is not hidden by default";
            if (text.GetComponentsInChildren<Image>(true).Length > 0)
                yield return "THREATS card " + pair.Value + " has an Image child, which would draw over its text";
        }
        // The runtime sets these texts' colour (black on a lit box); a game style applier would
        // repaint them green on green. Every other text keeps the game's style.
        var unstyled = new List<string> { ThreatsPath + "/Tag" };
        for (int index = 0; index < ThreatRowCount; index++)
            unstyled.AddRange(ThreatBoxColumns.Select(column => ThreatsPath + "/Row" + index + "/" + column));
        foreach (string path in unstyled)
        {
            Transform text = canvas.Find(path);
            if (text != null && text.GetComponents<Component>().Any(IsStyleApplier))
                yield return "THREATS card " + path + " has a game style applier (it would repaint the runtime's colour)";
        }
        Transform tag = canvas.Find(ThreatsPath + "/Tag");
        if (tag != null && tag.gameObject.activeSelf)
            yield return "THREATS card Tag is not hidden by default";
        RectTransform tagRect = tag as RectTransform;
        RectTransform tagBoxRect = canvas.Find(ThreatsPath + "/TagBox") as RectTransform;
        if (tagRect != null && tagBoxRect != null &&
            (tagBoxRect.anchorMin != tagRect.anchorMin || tagBoxRect.anchorMax != tagRect.anchorMax ||
             Mathf.Abs(tagBoxRect.pivot.x - 1f) > 1e-4f ||
             (tagBoxRect.sizeDelta - (tagRect.sizeDelta + ThreatTagPad)).magnitude > 0.01f ||
             Mathf.Abs(tagBoxRect.anchoredPosition.x - (tagRect.anchoredPosition.x + ThreatTagPad.x / 2f)) > 0.01f))
            yield return "THREATS card TagBox is not right-aligned with the Tag, padded by " + ThreatTagPad;
        for (int index = 0; index < ThreatRowCount; index++)
            foreach (string column in ThreatBoxColumns)
            {
                Transform box = canvas.Find(ThreatsPath + "/Row" + index + "/" + column + "Box");
                Image image = box == null ? null : box.GetComponent<Image>();
                if (image == null)
                    continue;
                if (image.type != Image.Type.Sliced || image.sprite == null || image.sprite.border.x < 1f ||
                    image.sprite.border.y < 1f || image.sprite.border.z < 1f || image.sprite.border.w < 1f ||
                    !image.fillCenter)
                    yield return "THREATS card box in Row" + index + "/" + column +
                        " is not a filled 9-sliced frame (the runtime outlines it with fillCenter)";
            }
        Transform card = canvas.Find(ThreatsPath);
        Transform irads = canvas.Find(IradsWindowPath);
        if (card != null && irads != null && (card.parent != irads.parent || card.GetSiblingIndex() > irads.GetSiblingIndex()))
            yield return "THREATS card is not under the IRADS window (a camera picture must cover it)";
        Component boot = FindComponent(root, "BootHandler");
        SerializedProperty bootObjects = boot == null ? null : new SerializedObject(boot).FindProperty("bootObjects");
        bool booted = false;
        for (int index = 0; card != null && bootObjects != null && index < bootObjects.arraySize; index++)
            booted |= bootObjects.GetArrayElementAtIndex(index).objectReferenceValue == card.gameObject;
        if (!booted)
            yield return "BootHandler.bootObjects does not list " + ThreatsPath + " (it would show during the cockpit boot)";
    }

    // The station diagram (weaponPanel, PylonIndicator) as the F-117 has it: the jet outline with a
    // marker over each weapon bay (HardpointIndex 0 = left bay, 1 = right bay), in a thin frame under
    // the engine page. The F-117 front profile replaces the SFB-81's silhouette; every stock box
    // (LEFT/RIGHT WEAPON BAY, ARMED) and every route line to them is hidden: the bays' state reads
    // from the markers, whose colours stay the game's (PylonIndicator tints every image of a set).
    private const string StationRoot = "Canvas/weaponPanel";
    private const string ProfileRoot = StationRoot + "/frontProfile";
    private const string RightBox = StationRoot + "/rearWeaponBayBox";

    private static readonly string[] HiddenStations =
    {
        StationRoot + "/frontWeaponBayBox", StationRoot + "/outerRightWeaponBox",
        StationRoot + "/outerLeftWeaponBox", RightBox,
        ProfileRoot + "/hardpoint2", ProfileRoot + "/line2", ProfileRoot + "/hardpoint3", ProfileRoot + "/line3",
        ProfileRoot + "/line0", ProfileRoot + "/line02", ProfileRoot + "/line01",
        ProfileRoot + "/line1", ProfileRoot + "/line31", ProfileRoot + "/line32"
    };

    internal sealed class StationRect
    {
        internal readonly string Path;
        internal readonly Vector2 Position;
        internal readonly Vector2 Size;
        internal readonly Vector2? Scale;

        internal StationRect(string path, float x, float y, float width, float height, float scaleX = 0f, float scaleY = 0f)
        {
            Path = path;
            Position = new Vector2(x, y);
            Size = new Vector2(width, height);
            Scale = scaleX > 0f ? new Vector2(scaleX, scaleY) : (Vector2?)null;
        }
    }

    // frontProfile keeps its stock turn and scale (270 degrees, 0.353) and its rect the profile's
    // 1024 x 192 proportions (0.7553 units per image pixel); it leaves the panel's layout group and
    // sits at the frame's centre (outline 288 x 48 canvas units, 6 clear above and below). Bay
    // markers are centred on the profile (profile units, x right, y up): 32.7 image px either side of
    // the centre line, belly 77.8 px below the centre (render front_profile.json).
    internal static readonly StationRect[] StationRects =
    {
        new StationRect(ProfileRoot, 0f, 0f, 773.4f, 145f),
        new StationRect(ProfileRoot + "/hardpoint0", -24.7f, -54f, 200f, 100f, 0.08f, 0.2f),
        new StationRect(ProfileRoot + "/hardpoint1", 24.7f, -54f, 200f, 100f, 0.08f, 0.2f)
    };

    // The right bay's set (HardpointIndex 1) gets the right-hand route (stock line31/line32, from the
    // unused outer-right station's set) in place of the stock rear-bay route.
    private static readonly string[] RightBaySetImages =
    {
        ProfileRoot + "/hardpoint1", ProfileRoot + "/line1", ProfileRoot + "/line31", ProfileRoot + "/line32",
        RightBox, RightBox + "/OUTLINE"
    };
    private static readonly string[] OuterRightSetImages =
    {
        ProfileRoot + "/hardpoint3", ProfileRoot + "/line3", StationRoot + "/outerRightWeaponBox",
        StationRoot + "/outerRightWeaponBox/OUTLINE"
    };

    private static void ConfigureStationDiagram(GameObject root, Sprite frontProfile)
    {
        Component screen = FindComponent(root, "TacScreen");
        Transform canvas = screen.transform;
        Transform Need(string path)
        {
            Transform found = canvas.Find(path);
            if (found == null)
                throw new InvalidOperationException(StockTacScreen + " has no " + path +
                    "; the F-117 station diagram no longer matches the game.");
            return found;
        }

        foreach (string path in HiddenStations)
            Need(path).gameObject.SetActive(false);

        Image profile = Need(ProfileRoot).GetComponent<Image>();
        if (profile == null)
            throw new InvalidOperationException(ProfileRoot + " has no Image.");
        profile.sprite = frontProfile;

        var centre = new Vector2(0.5f, 0.5f);
        foreach (StationRect station in StationRects)
        {
            RectTransform rect = (RectTransform)Need(station.Path);
            if (station.Path != ProfileRoot)
            {
                rect.anchorMin = centre;
                rect.anchorMax = centre;
                rect.pivot = centre;
                rect.localEulerAngles = Vector3.zero;
                rect.localScale = new Vector3(station.Scale.Value.x, station.Scale.Value.y, 1f);
            }
            rect.anchoredPosition = station.Position;
            rect.sizeDelta = station.Size;
        }

        ((RectTransform)Need(StationRoot)).sizeDelta = WeaponPanelSize;
        LayoutElement profileLayout = Need(ProfileRoot).GetComponent<LayoutElement>() ??
                                      Need(ProfileRoot).gameObject.AddComponent<LayoutElement>();
        profileLayout.ignoreLayout = true;
        RectTransform profileRect = (RectTransform)Need(ProfileRoot);
        profileRect.anchorMin = profileRect.anchorMax = profileRect.pivot = centre;

        Component pylons = FindComponent(root, "PylonIndicator");
        if (pylons == null)
            throw new InvalidOperationException(StockTacScreen + " has no PylonIndicator.");
        SerializedObject pylonData = new SerializedObject(pylons);
        SerializedProperty sets = Require(pylonData, "pylonElementSets");
        if (sets.arraySize < 4)
            throw new InvalidOperationException(StockTacScreen + " PylonIndicator has " + sets.arraySize + " sets, not 4.");
        SetImages(sets.GetArrayElementAtIndex(F117AircraftAssembler.RightBayHardpointIndex), RightBaySetImages.Select(Need));
        SetImages(sets.GetArrayElementAtIndex(3), OuterRightSetImages.Select(Need));
        pylonData.ApplyModifiedPropertiesWithoutUndo();
    }

    private static void SetImages(SerializedProperty set, IEnumerable<Transform> images)
    {
        Image[] list = images.Select(transform => transform.GetComponent<Image>()).ToArray();
        if (list.Any(image => image == null))
            throw new InvalidOperationException("A station-diagram element has no Image.");
        SerializedProperty property = Require(set, "pylonImages");
        property.arraySize = list.Length;
        for (int index = 0; index < list.Length; index++)
            property.GetArrayElementAtIndex(index).objectReferenceValue = list[index];
    }

    private static Component FindTextComponent(Transform target)
    {
        Component text = target.GetComponents<Component>()
            .FirstOrDefault(component => component != null && component.GetType().Name == "TextMeshProUGUI");
        if (text == null)
            throw new InvalidOperationException(target.name + " has no TextMeshProUGUI.");
        return text;
    }

    // The front-profile image ships in the mod's UI folder; its source is the PNG next to this
    // script in the authoring package, copied over only when it changed.
    private static Sprite ImportFrontProfile()
    {
        string source = AuthoringFile(FrontProfileSource);
        byte[] bytes = File.ReadAllBytes(source);
        Directory.CreateDirectory(UiRoot);
        if (!File.Exists(FrontProfilePath) || !File.ReadAllBytes(FrontProfilePath).SequenceEqual(bytes))
            File.WriteAllBytes(FrontProfilePath, bytes);
        AssetDatabase.ImportAsset(FrontProfilePath, ImportAssetOptions.ForceSynchronousImport);
        ConfigureDiagramSprite(FrontProfilePath);
        return LoadSprite(FrontProfilePath);
    }

    internal static string AuthoringFile(string fileName)
    {
        var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(F117NativeUi).Assembly);
        var candidates = new List<string>();
        if (package != null)
        {
            candidates.Add(Path.Combine(package.resolvedPath, "Editor", fileName));
            candidates.Add(Path.Combine(package.resolvedPath, fileName));
        }
        foreach (string guid in AssetDatabase.FindAssets(Path.GetFileNameWithoutExtension(fileName)))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (Path.GetFileName(path) == fileName && !path.StartsWith(F117Blueprinter.ModRoot + "/", StringComparison.Ordinal))
                candidates.Add(Path.GetFullPath(path));
        }
        string found = candidates.FirstOrDefault(File.Exists);
        if (found == null)
            throw new FileNotFoundException("The F-117 authoring file " + fileName +
                " is missing; it belongs next to F117NativeUi.cs.");
        return found;
    }

    // Build-time proof that the saved screen carries the layout, the station diagram and the boot
    // sequence (for the contract validator).
    internal static IEnumerable<string> ScreenLayoutProblems(GameObject tacScreenPrefab)
    {
        Component screen = tacScreenPrefab == null ? null : FindComponent(tacScreenPrefab, "TacScreen");
        if (screen == null)
        {
            yield return "the F-117 cockpit screen prefab has no TacScreen";
            yield break;
        }
        foreach (ScreenPanel panel in ScreenPanels)
        {
            RectTransform rect = screen.transform.Find(panel.Path) as RectTransform;
            if (rect == null)
            {
                yield return "cockpit screen panel " + panel.Path + " is missing";
                continue;
            }
            bool placed = (rect.anchorMin - new Vector2(0.5f, 0.5f)).sqrMagnitude < 1e-8f &&
                          (rect.anchorMax - new Vector2(0.5f, 0.5f)).sqrMagnitude < 1e-8f &&
                          (rect.pivot - new Vector2(0.5f, 0.5f)).sqrMagnitude < 1e-8f &&
                          (rect.anchoredPosition - panel.Position).magnitude < 0.01f &&
                          Mathf.Abs(Mathf.DeltaAngle(rect.localEulerAngles.z, panel.Turn)) < 0.01f &&
                          Mathf.Abs(rect.localEulerAngles.x) < 0.01f && Mathf.Abs(rect.localEulerAngles.y) < 0.01f &&
                          Mathf.Abs(rect.localScale.x - panel.Scale.x) < 1e-4f &&
                          Mathf.Abs(rect.localScale.y - panel.Scale.y) < 1e-4f;
            if (!placed)
                yield return "cockpit screen panel " + panel.Path + " is not at its F-117 layout position";
        }
        foreach (string problem in ScreenJobProblems(screen.transform, tacScreenPrefab))
            yield return problem;
        foreach (string problem in IradsProblems(screen.transform, tacScreenPrefab))
            yield return problem;
        Transform profile = screen.transform.Find(ProfileRoot);
        Sprite profileSprite = profile == null ? null : profile.GetComponent<Image>()?.sprite;
        if (profileSprite == null || AssetDatabase.GetAssetPath(profileSprite) != FrontProfilePath)
            yield return "the station diagram does not show " + FrontProfilePath;
        foreach (string path in HiddenStations)
        {
            Transform hidden = screen.transform.Find(path);
            if (hidden == null || hidden.gameObject.activeSelf)
                yield return "station-diagram element " + path + " is not hidden";
        }
        RectTransform stations = screen.transform.Find(StationRoot) as RectTransform;
        if (stations == null || (stations.sizeDelta - WeaponPanelSize).magnitude > 0.01f)
            yield return "the jet outline's frame is not cut to its thin band";
        RectTransform outline = profile as RectTransform;
        LayoutElement outlineLayout = outline == null ? null : outline.GetComponent<LayoutElement>();
        if (outline == null || outlineLayout == null || !outlineLayout.ignoreLayout || !CentreAnchored(outline) ||
            outline.anchoredPosition.magnitude > 0.01f)
            yield return "the jet outline is not placed at the centre of its frame, outside the panel's layout group";
        foreach (string problem in F117BootScreen.Problems(tacScreenPrefab))
            yield return problem;
        foreach (string problem in ScreenTargetProblems(screen))
            yield return problem;
    }

    // The cockpit screen meshes show the F-117 screen material, whose emission map is the F-117
    // screen texture the screen camera draws into (CreateScreenTarget). The two cockpit warning lamps
    // (made by F117StockSystems.Install, which runs before this) are then put where the pilot sees
    // them: F117CockpitLamps.Place.
    internal static int BindCockpitScreens(GameObject aircraftRoot, GameObject tacScreenPrefab)
    {
        Material screenMaterial = AssetDatabase.LoadAssetAtPath<Material>(ScreenMaterialPath);
        if (screenMaterial == null)
            throw new InvalidOperationException(ScreenMaterialPath + " is missing; CreateTacScreen makes it.");
        Component cockpit = FindComponent(aircraftRoot, "Cockpit");
        if (cockpit == null)
            throw new InvalidOperationException("The F-117 prefab has no Cockpit component.");
        SerializedObject cockpitData = new SerializedObject(cockpit);
        Set(cockpitData, "tacScreenUIPrefab", tacScreenPrefab);
        cockpitData.ApplyModifiedPropertiesWithoutUndo();

        var screens = new HashSet<Renderer>();
        Renderer assigned = Require(cockpitData, "tacScreenRender").objectReferenceValue as Renderer;
        if (assigned == null)
            throw new InvalidOperationException("The F-117 Cockpit has no tactical-screen renderer.");
        screens.Add(assigned);
        foreach (Renderer renderer in aircraftRoot.GetComponentsInChildren<Renderer>(true))
        {
            string name = renderer.gameObject.name ?? string.Empty;
            string material = renderer.sharedMaterial != null ? renderer.sharedMaterial.name : string.Empty;
            if (name.IndexOf("Tacscreen", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("MFD", StringComparison.OrdinalIgnoreCase) >= 0 ||
                material.IndexOf("MFD", StringComparison.OrdinalIgnoreCase) >= 0 ||
                material.IndexOf("Tacscreen", StringComparison.OrdinalIgnoreCase) >= 0)
                screens.Add(renderer);
        }
        foreach (Renderer screen in screens)
        {
            if (screen.sharedMaterials.Length != 1)
                throw new InvalidOperationException("Cockpit screen '" + screen.gameObject.name +
                    "' must have exactly one material slot.");
            screen.enabled = true;
            screen.sharedMaterial = screenMaterial;
            EditorUtility.SetDirty(screen);
        }
        Debug.Log("F-117 cockpit lamps: " + F117CockpitLamps.Place(aircraftRoot));
        return screens.Count;
    }
}
