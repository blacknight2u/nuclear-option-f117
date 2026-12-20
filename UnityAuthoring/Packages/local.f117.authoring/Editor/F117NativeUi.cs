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

    // Same pixels the plugin used to decode at run time: full-rectangle sprite, centre pivot,
    // 100 pixels per unit, RGBA32 without colour-space conversion, bilinear, clamped, no mipmaps.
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
        importer.mipmapEnabled = false;
        importer.isReadable = false;
        importer.filterMode = FilterMode.Bilinear;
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
        ScriptableObject bootSequence = F117BootScreen.CreateBootSequence();
        UnityEngine.Object bootVideo = F117BootScreen.ImportBootVideo();
        F117Blueprinter.CopyGamePrefab(StockTacScreen, TacScreenPath,
            candidate => FindComponent(candidate, "TacScreen") != null);
        return F117Blueprinter.EditPrefab(TacScreenPath, root =>
        {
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
            ConfigureStationDiagram(root, frontProfile);
            F117BootScreen.Bind(root, bootSequence, bootVideo);
        });
    }

    // The F-117's three cockpit displays each show one rectangle of the 1024 x 512 screen texture:
    //   centre  x 1..810              upright, 0.239 mm per texel across, 0.278 up
    //   left    x 811..1017, y 336..500   display up = canvas -x (0.629 mm/texel), right = canvas +y (0.812)
    //   right   x 810..1019, y 154..314   display up = canvas -x (0.620), right = canvas +y (0.832)
    // Positions are canvas units from the canvas centre (one unit per texture texel); panels on the
    // side displays are turned a quarter turn; the unequal scales undo each display's stretch, so a
    // panel keeps its proportions on the glass (scale x = 0.7746 x scale y on the side displays,
    // 1.163 x on the centre). Jobs: centre = tactical, left = engines, right = stores/defensive; the
    // HUD alone shows flight data. Side displays have about 1.6 texels per mm, so a side page holds
    // one panel at 12 texels or more; the fuel/heat/mass/TWR gauges sit on the centre display.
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
        // Centre display: tactical map at the top left, the weapon station diagram under it; the IRADS
        // window at the top of the right-hand column (BuildIradsWindow); fuel, heat, mass and
        // thrust-to-weight (StatusGauges) at the bottom of that column (frame at texels x 521..677,
        // y 250..488; FUEL/HEAT 12.3 texels, mass/TWR 14.4).
        new ScreenPanel("Canvas/FrontPanel", -253f, 115.7f, 0f, 0.8785f, 0.755f),
        new ScreenPanel("Canvas/weaponPanel", -253f, -138f, 90f, 1f, 1.163f),
        new ScreenPanel("Canvas/StatusGauges", 87f, -113f, 0f, 0.46f, 0.3955f),
        // Left display: the engine page alone, ENG L on the pilot's left (frames at texels x 814..1014,
        // y 358..478; readings 13.5 texels, titles 12.8, dial labels 11.4).
        new ScreenPanel("Canvas/Engine Panel", 402f, -162f, 90f, 0.6352f, 0.82f),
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
    //    so the engine page fills the left display's height at a readable size.
    //  - The fuel bar moves to the middle of StatusGauges, where the throttle bar left a gap.
    //  - The countermeasure page's jammer row (WeaponCMStatus EWBar) belongs to a RadarJammer
    //    countermeasure, which the F-117 does not carry, so it would only read NO JAMMER. The
    //    F-117's jammer is the internal pod, a weapon shown on the stores page: the row is hidden.
    // Panels are hidden, never deleted: TacScreen, EngineTelemetry, StatusGauges and WeaponCMStatus
    // hold references.
    private const string FlightInstrumentsPath = "Canvas/BasicFlightInstrument";
    private const string JammerRowPath = "Canvas/SystemStatus/WeaponCMStatus/EWBar";
    private const string EnginePanelPath = "Canvas/Engine Panel";
    private const string FuelGaugePath = "Canvas/StatusGauges/Fuel";
    internal static readonly string[] HiddenRepeats =
    {
        FlightInstrumentsPath, "Canvas/StatusGauges/Throttle",
        EnginePanelPath + "/engL/ThrottleGauge1", EnginePanelPath + "/engR/ThrottleGauge1"
    };
    private static readonly Vector2 EnginePanelSize = new Vector2(188f, 243.45f);
    private static readonly Vector2 FuelGaugePosition = new Vector2(0f, 130f);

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
        ((RectTransform)Need(FuelGaugePath)).anchoredPosition = FuelGaugePosition;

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
    // scope. Here both move into their own window at the top of the centre display's right-hand
    // column, so the scope stays in view while a target is locked. Window at texels x 518..788,
    // y 40..198: in the seat view the display's right bezel covers about the last 10 texels and its
    // rounded top corner more, so the window keeps clear of both. The picture is 266 x 154 texels
    // inside a 2-texel frame (3:2 on the glass, 64 x 43 mm). Each picture's two stock black bars
    // (block1, block2: they mask the stock scope above and below it) are hidden; here they would
    // sit outside the window. With no picture the window reads IRADS / NO TARGET in the scope
    // clock's font, size and colour.
    private const string IradsWindowPath = "Canvas/IradsWindow";
    private const string CameraAreaPath = "Canvas/FrontPanel/MainPanel/centerArea";
    private const string ClockPath = CameraAreaPath + "/TimePanel/TimeObject/time";
    private const string ClockFramePath = CameraAreaPath + "/TimePanel/TimeObject/TimeOutline";
    private const string IradsIdleText = "IRADS\nNO TARGET";
    private static readonly string[] IradsPictures = { "TargetCam", "LandingCam" };
    private static readonly string[] IradsPictureBars = { "block1", "block2" };
    private static readonly KeyValuePair<string, string>[] IradsDisplayFields =
    {
        new KeyValuePair<string, string>("targetCamDisplay", IradsWindowPath + "/TargetCam"),
        new KeyValuePair<string, string>("landingCamDisplay", IradsWindowPath + "/LandingCam")
    };
    private static readonly Vector2 IradsWindowPosition = new Vector2(141f, 137f);
    private static readonly Vector2 IradsWindowSize = new Vector2(270f, 158f);
    private const float IradsFrame = 2f;
    // The clock's on-glass scale (0.3895 x FrontPanel 0.8785, 0.3897 x 0.755): text 14.7 texels.
    private static readonly Vector3 IradsIdleScale = new Vector3(0.3422f, 0.2942f, 1f);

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
        var window = new GameObject("IradsWindow", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image),
            typeof(CanvasGroup));
        var rect = (RectTransform)window.transform;
        rect.SetParent(canvas, false);
        rect.SetSiblingIndex(Need("Canvas/FrontPanel").GetSiblingIndex() + 1);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = IradsWindowPosition;
        rect.sizeDelta = IradsWindowSize;
        window.GetComponent<Image>().color = Color.black;

        GameObject idle = UnityEngine.Object.Instantiate(Need(ClockPath).gameObject, rect, false);
        idle.name = "IdleLabel";
        var idleRect = (RectTransform)idle.transform;
        idleRect.anchorMin = idleRect.anchorMax = idleRect.pivot = new Vector2(0.5f, 0.5f);
        idleRect.anchoredPosition = Vector2.zero;
        idleRect.sizeDelta = new Vector2(IradsWindowSize.x / IradsIdleScale.x, IradsWindowSize.y / IradsIdleScale.y);
        idleRect.localScale = IradsIdleScale;
        SerializedObject idleText = new SerializedObject(FindTextComponent(idle.transform));
        SetString(idleText, "m_text", IradsIdleText);
        idleText.ApplyModifiedPropertiesWithoutUndo();

        foreach (string name in IradsPictures)
        {
            var picture = (RectTransform)Need(CameraAreaPath + "/" + name);
            picture.SetParent(rect, false);
            picture.anchorMin = Vector2.zero;
            picture.anchorMax = Vector2.one;
            picture.pivot = new Vector2(0.5f, 0.5f);
            picture.offsetMin = new Vector2(IradsFrame, IradsFrame);
            picture.offsetMax = new Vector2(-IradsFrame, -IradsFrame);
            picture.localEulerAngles = Vector3.zero;
            picture.localScale = Vector3.one;
            foreach (string bar in IradsPictureBars)
            {
                Transform block = picture.Find(bar);
                if (block == null)
                    throw new InvalidOperationException(StockTacScreen + " " + name + " has no " + bar +
                        "; the F-117 IRADS window no longer matches the game.");
                block.gameObject.SetActive(false);
            }
        }

        GameObject frame = UnityEngine.Object.Instantiate(Need(ClockFramePath).gameObject, rect, false);
        frame.name = "Frame";
        var frameRect = (RectTransform)frame.transform;
        frameRect.anchorMin = Vector2.zero;
        frameRect.anchorMax = Vector2.one;
        frameRect.offsetMin = frameRect.offsetMax = Vector2.zero;
        frameRect.localScale = Vector3.one;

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
            yield return "the IRADS window is not at its place on the centre display";
        Transform idle = window.Find("IdleLabel");
        Component idleText = idle == null ? null : idle.GetComponents<Component>()
            .FirstOrDefault(component => component != null && component.GetType().Name == "TextMeshProUGUI");
        if (idleText == null || !idle.gameObject.activeSelf ||
            new SerializedObject(idleText).FindProperty("m_text")?.stringValue != IradsIdleText)
            yield return "the IRADS window has no idle label";
        foreach (string name in IradsPictures)
        {
            if (screen.Find(CameraAreaPath + "/" + name) != null)
                yield return "the camera picture " + name + " still covers the scope";
            foreach (string bar in IradsPictureBars)
            {
                Transform block = window.Find(name + "/" + bar);
                if (block == null || block.gameObject.activeSelf)
                    yield return "the camera picture " + name + "'s black bar " + bar + " is not hidden";
            }
        }
        Component tacScreen = FindComponent(root, "TacScreen");
        SerializedObject tacData = new SerializedObject(tacScreen);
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
        RectTransform fuel = canvas.Find(FuelGaugePath) as RectTransform;
        if (fuel == null || (fuel.anchoredPosition - FuelGaugePosition).magnitude > 0.01f)
            yield return "the fuel bar is not in the middle of the status gauges";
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

    // The station diagram (weaponPanel, PylonIndicator) as the F-117 has it: two weapon bays side by
    // side under the fuselage, HardpointIndex 0 = left bay, 1 = right bay. The stock panel draws the
    // SFB-81's four stations; here the F-117 front profile replaces its silhouette, each bay gets a
    // marker over the bay and a line down and out to its box, the two unused boxes and stations are
    // hidden, and the two boxes are named after the bays. The colours stay the game's: PylonIndicator
    // tints every image of a hardpoint's set, so the right bay's set takes the route lines it uses.
    private const string StationRoot = "Canvas/weaponPanel";
    private const string ProfileRoot = StationRoot + "/frontProfile";
    private const string LeftBox = StationRoot + "/outerLeftWeaponBox";
    private const string RightBox = StationRoot + "/rearWeaponBayBox";

    private static readonly string[] HiddenStations =
    {
        StationRoot + "/frontWeaponBayBox", StationRoot + "/outerRightWeaponBox",
        ProfileRoot + "/hardpoint2", ProfileRoot + "/line2", ProfileRoot + "/hardpoint3", ProfileRoot + "/line3"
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

    // frontProfile keeps its stock turn and scale (270 degrees, 0.353); its rect takes the profile's
    // 1024 x 192 proportions at 0.7553 units per image pixel, so the aircraft spans about 300 texels,
    // and moves up to the top of the panel. Children are centred on the profile (units of the
    // profile: x right, y up). Bays in the image (render front_profile.json): 32.7 px either side of
    // the centre line, belly 77.8 px below the centre; boxes: centres 200 and 202 units out, tops
    // 235.8 units below the centre.
    internal static readonly StationRect[] StationRects =
    {
        new StationRect(ProfileRoot, 78f, 0.4f, 773.4f, 145f),
        new StationRect(ProfileRoot + "/hardpoint0", -24.7f, -54f, 200f, 100f, 0.08f, 0.2f),
        new StationRect(ProfileRoot + "/hardpoint1", 24.7f, -54f, 200f, 100f, 0.08f, 0.2f),
        new StationRect(ProfileRoot + "/line0", -24.7f, -110.4f, 3f, 92.8f, 1f, 1f),
        new StationRect(ProfileRoot + "/line02", -112.35f, -155.3f, 178.3f, 3f, 1f, 1f),
        new StationRect(ProfileRoot + "/line01", -200f, -194.8f, 3f, 82f, 1f, 1f),
        new StationRect(ProfileRoot + "/line1", 24.7f, -110.4f, 3f, 92.8f, 1f, 1f),
        new StationRect(ProfileRoot + "/line31", 113.35f, -155.3f, 180.3f, 3f, 1f, 1f),
        new StationRect(ProfileRoot + "/line32", 202f, -194.8f, 3f, 82f, 1f, 1f)
    };

    // Box labels: the stock text, two lines, then the arming state under it, 40 % larger (12 texels).
    private static readonly KeyValuePair<string, string>[] StationLabels =
    {
        new KeyValuePair<string, string>(LeftBox + "/Text (TMP)", "LEFT\nWEAPON BAY"),
        new KeyValuePair<string, string>(RightBox + "/Text (TMP)", "RIGHT\nWEAPON BAY")
    };
    private const float StationTextScale = 0.85f;
    private const float StationTitleX = 21f;
    private const float StationStateX = -8f;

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

        foreach (KeyValuePair<string, string> label in StationLabels)
        {
            Component text = FindTextComponent(Need(label.Key));
            SerializedObject data = new SerializedObject(text);
            SetString(data, "m_text", label.Value);
            data.ApplyModifiedPropertiesWithoutUndo();
        }
        foreach (string box in new[] { LeftBox, RightBox })
        {
            foreach (string child in new[] { "Text (TMP)", "Text (TMP) (1)" })
            {
                RectTransform rect = (RectTransform)Need(box + "/" + child);
                rect.localScale = new Vector3(StationTextScale, StationTextScale, 1f);
                rect.anchoredPosition = new Vector2(child == "Text (TMP)" ? StationTitleX : StationStateX,
                    rect.anchoredPosition.y);
            }
        }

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
        foreach (string problem in F117BootScreen.Problems(tacScreenPrefab))
            yield return problem;
    }

    // The cockpit screen meshes show the stock screen material, whose emission map is the
    // TacScreenRenderer render texture the screen camera draws into. The two cockpit warning lamps
    // (made by F117StockSystems.Install, which runs before this) are then put where the pilot sees
    // them: F117CockpitLamps.Place.
    internal static int BindCockpitScreens(GameObject aircraftRoot, GameObject tacScreenPrefab)
    {
        Material screenMaterial = F117Blueprinter.GameAsset<Material>(StockScreenMaterial);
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
