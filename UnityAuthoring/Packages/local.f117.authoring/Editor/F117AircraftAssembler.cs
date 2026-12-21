using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using static F117AuthoringUtil;

internal static class F117AircraftAssembler
{
    // Shipped textures: the mod folder.
    private const string TexturesRoot = F117Blueprinter.ModRoot + "/Textures/";
    // Build input outside the mod folder: the 4032x2688 Farewell Flag artwork. Only the two tinted
    // PNGs made from it ship (F117Skin.SkinRoot).
    internal const string ParadeFlagSourcePath = F117Skin.SourceRoot + "/F117_ParadeFlag_Wrap.png";
    internal const string MirrorFinishTexturePath = TexturesRoot + "F117_Mirror_MS.png";
    internal const string ParadeFlagOverlayPrefix = "F117_ParadeFlagOverlay_";
    internal const string ParadeFlagMaterialName = "F117_ParadeFlag_Underside";
    internal static readonly string[] ParadeFlagFinishKeys =
    {
        // PureChrome is retained only as the untinted flag-albedo source used by
        // Matte Black. It is not exposed as a selectable livery.
        "PureChrome", "SmokedChrome"
    };
    private static readonly Color[] ParadeFlagFinishTints =
    {
        Color.white,
        new Color(0.35f, 0.39f, 0.45f, 1f)
    };
    // The nearest measured underside emblem is 0.232 mm above its airframe skin.
    // Keep the wrap below that authored decal layer while still separating it from
    // the base surface enough to avoid coincident depth values.
    internal const float ParadeFlagSurfaceOffset = 0.0001f;
    internal const float ParadeFlagWeldTolerance = 0.00001f;
    internal const float ParadeFlagVisibilityClearance = 0.00002f;
    // The flag owns the actual underside, not steep tail, side, or edge facets.
    // A 0.75 minimum downward dot excludes every measured high-tail facet near
    // the rudders while retaining the faceted lower wing, bay-door, and elevon skins.
    internal const double ParadeFlagMinimumDownwardDot = 0.75d;
    // Keep length and projected-area tolerances dimensionally separate. Comparing
    // a squared 3D cross magnitude with a linear tolerance discarded more than
    // half of the measured source triangles and produced zero-normal occluders.
    private const float ParadeFlagCoordinateEpsilon = 0.0000001f;
    // This projected-area epsilon is used only to clean already clipped polygons;
    // source projection eligibility is separately derived from the 10 um weld.
    private const float ParadeFlagAreaEpsilon = 0.00000001f;
    private const float ParadeFlagSpatialCell = 0.5f;
    internal static readonly string[] ParadeFlagSurfaceNames =
    {
        "F117_Exterior_Mesh",
        "F117_Exterior_LeftWing_Mesh", "F117_Exterior_RightWing_Mesh",
        "F117_BayDoor_Left_Mesh", "F117_BayDoor_Right_Mesh",
        "F117_Elevon_L_Inner_Mesh", "F117_Elevon_L_Outer_Mesh",
        "F117_Elevon_R_Inner_Mesh", "F117_Elevon_R_Outer_Mesh",
        "F117_GearDoor_Nose_Mesh",
        "F117_GearDoor_Left_Outer_Mesh", "F117_GearDoor_Left_Inner_Mesh",
        "F117_GearDoor_Right_Outer_Mesh", "F117_GearDoor_Right_Inner_Mesh"
    };
    // Measured from Unity's configured import of the pinned canonical FBX. Unity
    // welds coincident vertices and removes collapsed source faces before the game
    // sees the mesh; the validator separately hash-locks the raw FBX identity.
    // These counts are never copied from generated overlay meshes.
    internal static readonly int[] ParadeFlagEligibleSourceTriangleCounts =
    {
        79288, 619, 609, 516, 516, 40, 36, 42, 36,
        489, 964, 260, 956, 260
    };
    internal static readonly int[] ParadeFlagDownwardSourceTriangleCounts =
    {
        11873, 136, 131, 81, 81, 5, 6, 7, 6,
        10, 8, 5, 8, 7
    };
    internal const int ParadeFlagUniqueOccluderFaceCount = 84625;
    // Both face counts measured from Unity's import of the pinned model; the build stops on drift.
    internal const int ParadeFlagProjectedOccluderFaceCount = 77734;
    private static readonly string[] ParadeFlagOccluderNames =
    {
        "F117_Exterior_Mesh",
        "F117_Exterior_LeftWing_Mesh", "F117_Exterior_RightWing_Mesh",
        "F117_BayDoor_Left_Mesh", "F117_BayDoor_Right_Mesh",
        "F117_Elevon_L_Inner_Mesh", "F117_Elevon_L_Outer_Mesh",
        "F117_Elevon_R_Inner_Mesh", "F117_Elevon_R_Outer_Mesh",
        "F117_GearDoor_Nose_Mesh",
        "F117_GearDoor_Left_Outer_Mesh", "F117_GearDoor_Left_Inner_Mesh",
        "F117_GearDoor_Right_Outer_Mesh", "F117_GearDoor_Right_Inner_Mesh"
    };
    internal const float InternalStoreMountHeight = 0.45f;
    internal const float FlightControlGLimit = 6f;
    internal const float FlightControlCornerSpeed = 150f;
    internal const float FlightControlTakeoffSpeed = 72f;
    internal const float FlightControlMaxPitchRate = 0.45f;
    internal const float FlightControlMaxRollRate = 1.75f;
    internal const float FlightControlAlphaLimit = 18f;
    internal const float FlightControlPitchDamping = 2.8f;
    internal const float FlightControlYawTightness = 1.0f;
    // Keep the fly-by-wire controller active continuously, including ground roll.
    internal const float FlightControlMinimumSpeed = 0f;
    internal const float FlightControlMinimumAltitude = 0f;
    // Negative servo travel produces the opposing tail moment expected by ControlsFilter.
    internal const float RudderYawTravel = -18f;
    // Rudder hinge axes in aircraft space, measured from the published 0.7.0 aircraft file.
    // The model's rudder nodes have local X =
    // -left axis but +right axis, so with one yawRange on both the rudders would deflect opposite
    // to each other if the servo used the node X. The servo child's X is pinned to these instead.
    internal static readonly Vector3 PublishedRudderAxisLeft = new Vector3(-0.339940f, 0.436672f, -0.832922f);
    internal static readonly Vector3 PublishedRudderAxisRight = new Vector3(0.340148f, 0.436398f, -0.832981f);
    // The imported control animation has 22.53 degrees from neutral to its usable stop.
    internal const float ElevonPitchTravel = 15f;
    internal const float ElevonRollTravel = 7.5f;
    // Projected from the canonical mesh and averaged left/right for symmetric physics.
    internal const float InnerElevonArea = 2.991705f;
    internal const float OuterElevonArea = 2.418405f;
    internal const float CentralBodyLiftArea = 5.6667f;
    internal const float NoseLiftArea = 2f;
    internal const float RearBodyLiftArea = 6f;
    // Keep total horizontal planform at the established 73.0 m2. Increasing the
    // moving share to its measured geometry subtracts the same area from the fixed
    // wing share, so this restores control authority without inventing lift area.
    internal const float MainWingLiftArea = 24.25654f;
    // Keep the neutral horizontal lift centre a small, explicit distance behind
    // the dry centre of mass. The 0.28 m target is five percent of the aircraft's
    // approximately 5.6 m reference mean chord: stable enough for the native FBW,
    // without making it spend most of the elevon travel holding pitch trim.
    internal const float TargetPitchStaticMargin = 0.28f;
    // LandingGear uses suspensionTravel as both suspension stroke and the length
    // of its single ground line probe. Working aircraft use 0.60 m on every leg;
    // shorter probes can miss runway seams or uneven terrain between physics frames.
    internal const float NoseSuspensionTravel = 0.60f;
    internal const float MainSuspensionTravel = 0.60f;
    // maxCompression: the gear breaks (LandingGear.cs:624) once the compression exceeds it. The
    // model shows the compression (the Slider rises by it), so each limit is set just short of the
    // first visible clash found by stepping the model's suspension through its travel:
    //   nose  0.40 m: upper torque link vs collar at 420 mm (fork crown vs collar 470 mm).
    //   mains 0.37 m: with the main inner gear doors placed by hingeOrigin and closedAngle in hinges3.json.
    // Loads (springs 452,308 / 1,153,366 N/m, dampers 83,950 / 110,300 N s/m): static compression
    // at the measured 16.8 kN nose / 82.3 kN per main is 37 mm / 71 mm. A main touchdown at sink
    // rate v adds about 0.047 m per m/s (9.2 t per main, natural 11.2 rad/s, damping ratio 0.53,
    // overshoot 0.53), plus at most 89 mm once the wing lift is gone: 1.5 m/s (300 ft/min, normal)
    // peaks below 0.16 m, 3.05 m/s (600 ft/min, the usual limit sink rate) below 0.24 m, and the
    // mains break only beyond about 5.5 m/s (1,080 ft/min). The nose (about 4 t effective at
    // derotation, close to critically damped) peaks near 0.035 m per m/s above its 37 mm: 0.14 m
    // at a 3 m/s slam.
    internal const float NoseMaxCompression = 0.40f;
    internal const float MainMaxCompression = 0.37f;
    // All three deployed tire contacts share one authored plane. Spawn gives every
    // probe a small positive preload; unequal nose/main equilibrium deflections then
    // settle the aircraft onto its real tricycle load distribution.
    internal const float GearContactPlaneY = -2.34363496f;
    internal const float GearSpawnCompression = 0.03538486f;
    internal const float GroundSpawnHeight = 2.30825010f;
    internal const float MainGearContactZ = -0.76365989f;
    // Balance the authored 13,380 kg dry mass about the measured 5.80390971 m
    // wheelbase and the 0.50 m dry-CG margin below. At the 25/52 mm
    // equilibrium compressions this puts 8.6149 percent of the static load on
    // the nose wheel and divides the remainder equally between the mains.
    internal const float NoseGearDryCompression = 0.025f;
    internal const float MainGearDryCompression = 0.052f;
    internal const float NoseGearSpringRate = 452308.21f;
    internal const float MainGearSpringRate = 1153366.30f;
    // Flight-tested damping; the static load split depends only on the spring rates.
    internal const float NoseGearDampingRate = 83950f;
    internal const float MainGearDampingRate = 110300f;
    internal const float NoseTireResponse = 0.33f;
    internal const float MainTireResponse = 1f;
    internal const float TireRollingResistance = 0.01f;
    internal const float NoseGearContactArea = 0.06f;
    internal const float NoseSteeringLock = 45f;
    internal const float NoseSteeringSpeed = 60f;
    internal const float NoseAligningStrength = 5f;
    // About 15.9% of the full-fuel, two-missile weight on the nose wheel: light enough to rotate.
    internal const float DryCenterOfMassAheadOfMainGear = 0.50f;
    // The three-piece damage graph carries the center, nose and rear dry structure on one
    // Rigidbody. Its dry mass point (DryCentralCenterOfMassZ) stays separate from the station
    // where Nuclear Option applies fuel and payload mass (VariableLoadCenterOfMassZ).
    // The runtime controller combines these two first moments after every native
    // UnitPart.ModifyMass call; neither endpoint is a fixed loaded-aircraft CG.
    // DryCentralMass is the central structure WITH the jammer pod installed (the plugin
    // mirrors it). The pod's 136 kg (F117Jammer's own WeaponMount, emptyMass) is carved out
    // of the central part and put back on the same part by Hardpoint.SpawnMount, so the
    // aircraft with the pod weighs and balances exactly as before; without it, 136 kg less.
    internal const float DryCentralMass = 10250f;
    internal const float JammerPodMass = 136f;
    internal const float CentralAirframeMass = DryCentralMass - JammerPodMass; // 10114
    // The 11-part graph without the pod (13,380 kg with it).
    internal const float AirframeMass = 13380f - JammerPodMass; // 13244
    internal const float DryCentralCenterOfMassZ = 0.657403290f;
    internal const float VariableLoadCenterOfMassZ = -0.344007939f;
    internal const float ControlSurfaceColliderInset = 0.96f;
    internal const float ControlSurfaceColliderMinSize = 0.08f;
    // The moving-rudder geometry averages 5.318495 m2 projected area while its
    // adjacent fixed-fin geometry averages 3.131796 m2. Preserve the established
    // 1.4 m2 moving-rudder calibration and include the missing fixed-fin fraction:
    // 1.4 * (5.318495 + 3.131796) / 5.318495 = 2.2245 m2 per full vertical tail.
    internal const float FullVerticalTailArea = 2.2245f;
    // Each engine lives inside the blended fuselage, so a broad box at its
    // center penetrates both CentralBody and RearBody. Represent the externally
    // hittable aft nozzle section instead: it remains joint-suppressed against
    // its RearBody parent and sits aft of CentralCollider with a safety gap.
    internal static readonly Vector3 EngineDamageColliderCenter = new Vector3(0f, 0f, -0.75f);
    internal static readonly Vector3 EngineDamageColliderSize = new Vector3(0.5f, 0.35f, 0.5f);
    internal const float InnerElevonLeftNeutralCorrection = -2.649f;
    internal const float InnerElevonRightNeutralCorrection = -2.087f;
    private const string ControlColliderRoot = F117Blueprinter.GeneratedRoot + "/Colliders";
    private const string DamageMeshRoot = F117Blueprinter.GeneratedRoot + "/DamageMeshes";
    private const string RadarChaffPrefabPath = F117Blueprinter.GeneratedRoot + "/F117_RadarChaff.prefab";
    private const string RadarChaffMaterialPath = F117Blueprinter.GeneratedRoot + "/Materials/F117_RadarChaff.mat";
    private const string RadarChaffTexturePath = F117Blueprinter.GeneratedRoot + "/Materials/F117_RadarChaff_Glint.asset";
    internal const float CockpitCameraRearwardOffset = 0.52f;
    // Eye raised 3 cm above the authored 1.39 m so the HUD's lower rows (FLARE count, -10 ladder
    // bars in level flight) sit over the windshield, not the panel. Glass now ends about 10.4 degrees
    // below the boresight (was 7.0); head room to the canopy frame is 0.33 m.
    internal const float CockpitEyeRaise = 0.03f;
    internal const float JammerBusCapacityKj = 60f;
    internal const float JammerNominalPower = 13f;
    internal const float JammerChargePerEngineRpm = 0.0002f;
    private static readonly HashSet<string> KeptScaffoldComponentTypes = new HashSet<string>(StringComparer.Ordinal)
    {
        "Aircraft", "AeroPart", "FuelTank", "NetworkIdentity", "AircraftNetworkTransform", "TargetCam", "TargetDetector",
        "AutopilotPlane", "ControlsFilter", "LaserDesignator", "WeaponManager", "RadarLocator", "Radar",
        "Cockpit", "Canopy", "Pilot", "PowerSupply", "FlareEjector", "ChaffEjector"
    };
    private static readonly Dictionary<string, string> TextureStems = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        { "F117_ext_glass", "windshield" }, { "F117_ext_glass_no_tint", "windshield" },
        { "F117_ext_weapons", "f117_ext_weapons" },
        { "F117_EXTERNAL_1", "f117_ext_1" }, { "F117_EXTERNAL_2", "f117_ext_2" },
        { "F117_EXTERNAL_3", "f117_ext_3" }, { "F117_EXTERNAL_4", "f117_ext_4" },
        { "F117_EXTERNAL_5", "f117_ext_5" }, { "F117_EXTERNAL_6", "f117_ext_6" },
        { "F117_EXTERNAL_7", "f117_ext_7" },
        { "F117_int_1", "f117_int_1" }, { "F117_int_2", "f117_int_2" },
        { "F117_int_2_landing_gear_knob", "f117_int_2" }, { "F117_int_3", "f117_int_3" },
        { "F117_int_4", "f117_int_4" }, { "F117_int_5", "f117_int_5" },
        { "F117_int_6", "f117_int_6" }, { "F117_int_7", "f117_int_7" },
        { "F117_int_8", "f117_int_8" }, { "F117_int_9", "f117_int_9" },
        { "F117_int_decal_1", "f117_int_decal_1" },
        { "F117_int_decal_1_GREEN", "f117_int_decal_1" },
        { "F117_int_decal_1_WHITE", "f117_int_decal_1" },
        { "F117_int_Gauges_1", "f117_int_gauges_1" },
        { "F117_int_Gauges_2", "f117_int_gauges_2" },
        { "F117_Tires", "f117_tires" }, { "F117A_external_decals_new", "f117_ext_decals" },
        { "gauge_glass", "gauge_glass" }, { "INT_CockpitFrame", "metal_paint02" },
        { "LIGHTS", "f117_lights" }, { "FORGOTTOTEXTURE", "f117_ext_6" }
    };

    internal static bool UsesAircraftSkin(string materialName)
    {
        string canonical = CanonicalMaterialName(materialName);
        return canonical != null && canonical.IndexOf("F117_EXTERNAL_", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    internal sealed class Result
    {
        internal GameObject Instance;
        internal Bounds VisualBounds;
        internal Component Aircraft;
        internal Component CentralPart;
    }

    private sealed class TireAudioProfile
    {
        internal bool BypassEffects;
        internal bool BypassListenerEffects;
        internal bool BypassReverbZones;
        internal int Priority;
        internal float DopplerLevel;
        internal float Spread;
        internal float MinDistance;
        internal float MaxDistance;
        internal AudioRolloffMode RolloffMode;
        internal AnimationCurve CustomRolloff;

        internal static TireAudioProfile Capture(GameObject scaffold)
        {
            Component stockGear = scaffold.GetComponentsInChildren<Component>(true)
                .FirstOrDefault(component => component != null && component.GetType().Name == "LandingGear");
            SerializedProperty sourceProperty = stockGear == null
                ? null
                : new SerializedObject(stockGear).FindProperty("tireNoiseSound");
            AudioSource source = sourceProperty?.objectReferenceValue as AudioSource;
            if (source == null)
                throw new InvalidOperationException("The Blueprinter reference aircraft has no stock tire audio profile.");

            AnimationCurve customRolloff = source.GetCustomCurve(AudioSourceCurveType.CustomRolloff);
            return new TireAudioProfile
            {
                BypassEffects = source.bypassEffects,
                BypassListenerEffects = source.bypassListenerEffects,
                BypassReverbZones = source.bypassReverbZones,
                Priority = source.priority,
                DopplerLevel = source.dopplerLevel,
                Spread = source.spread,
                MinDistance = source.minDistance,
                MaxDistance = source.maxDistance,
                RolloffMode = source.rolloffMode,
                CustomRolloff = customRolloff == null ? null : new AnimationCurve(customRolloff.keys)
            };
        }

        internal void Apply(AudioSource source)
        {
            source.bypassEffects = BypassEffects;
            source.bypassListenerEffects = BypassListenerEffects;
            source.bypassReverbZones = BypassReverbZones;
            source.priority = Priority;
            source.dopplerLevel = DopplerLevel;
            source.spread = Spread;
            source.minDistance = MinDistance;
            source.maxDistance = MaxDistance;
            source.rolloffMode = RolloffMode;
            if (RolloffMode == AudioRolloffMode.Custom && CustomRolloff != null)
                source.SetCustomCurve(AudioSourceCurveType.CustomRolloff, new AnimationCurve(CustomRolloff.keys));
        }
    }

    internal static Result Assemble(GameObject sourcePrefab, GameObject modelPrefab, string materialsRoot,
        GameObject tacScreenPrefab)
    {
        GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(sourcePrefab);
        PrefabUtility.UnpackPrefabInstance(instance, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        // Stock AI taxi code requires the aircraft root itself to be a UnitPart.
        // Make the authoritative central AeroPart the prefab root and keep its name
        // aligned with the damage/status contract.
        instance.name = "F117_CentralBody";
        F117StockBase.PrepareInstance(instance);

        Component aircraft = FindComponent(instance, "Aircraft");
        Component weaponManager = FindComponent(instance, "WeaponManager");
        Rigidbody rigidbody = instance.GetComponent<Rigidbody>();
        if (aircraft == null || weaponManager == null || rigidbody == null)
            throw new InvalidOperationException("The Blueprinter reference aircraft is missing required runtime components.");
        TireAudioProfile tireAudioProfile = TireAudioProfile.Capture(instance);

        StripReferenceArtwork(instance);
        RepairCrewMaterials(instance, materialsRoot);
        StripReferencePhysics(instance);

        GameObject visual = (GameObject)PrefabUtility.InstantiatePrefab(modelPrefab);
        PrefabUtility.UnpackPrefabInstance(visual, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        visual.name = "F117_Visual";
        visual.transform.SetParent(instance.transform, false);
        visual.transform.localPosition = Vector3.zero;
        visual.transform.localRotation = Quaternion.identity;
        visual.transform.localScale = Vector3.one;
        ConvertMaterials(visual, materialsRoot);
        F117CanopyPaint.Apply(visual, materialsRoot);
        MeshRenderer cockpitScreenRenderer = CreateCockpitScreenRenderer(visual, materialsRoot);

        Material gearDustMaterial = CreateGearDustMaterial(materialsRoot);
        Component centralPart = ConfigurePhysics(instance, visual, aircraft, rigidbody, gearDustMaterial,
            tireAudioProfile);
        ConfigureRuntimeSystems(instance, visual, aircraft, centralPart);
        ConfigureCrewAndSensors(instance, visual, aircraft, centralPart, tacScreenPrefab, cockpitScreenRenderer);
        ConfigureCanopy(instance, visual, aircraft, centralPart, materialsRoot);
        ConfigureWeapons(instance, visual, weaponManager, centralPart);
        ConfigureRendererLists(instance, aircraft);
        PruneScaffold(instance, visual);
        CreateParadeFlagOverlays(instance, visual, materialsRoot);
        BindParadeFlagDamageRenderers(instance, centralPart);

        Transform chute = FindDeep(instance.transform, "F117_DragChute");
        Renderer[] allVisualRenderers = instance.GetComponentsInChildren<Renderer>(true)
            .Where(renderer => !IsPilot(renderer.transform))
            .Where(renderer => !(renderer is ParticleSystemRenderer))
            .Where(renderer => chute == null ||
                               (renderer.transform != chute && !renderer.transform.IsChildOf(chute)))
            .ToArray();
        Bounds visualBounds = LocalBounds(instance.transform, allVisualRenderers);
        if (visualBounds.size.sqrMagnitude < 100f)
            throw new InvalidOperationException("The production F-117 model imported at an invalid scale.");

        SerializedObject aircraftData = new SerializedObject(aircraft);
        Set(aircraftData, "weaponManager", weaponManager);
        Set(aircraftData, "cockpit", centralPart);
        Set(aircraftData, "fuelCapacity", 8250f);
        Set(aircraftData, "RCS", 0.0000005f);
        Size(aircraftData, "groundEquipment", 0);
        aircraftData.ApplyModifiedPropertiesWithoutUndo();

        return new Result
        {
            Instance = instance,
            VisualBounds = visualBounds,
            Aircraft = aircraft,
            CentralPart = centralPart
        };
    }

    private static void StripReferenceArtwork(GameObject root)
    {
        foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            if (IsPilot(renderer.transform))
            {
                renderer.enabled = true;
                continue;
            }
            renderer.enabled = false;
            if (renderer is SkinnedMeshRenderer skinned)
                skinned.sharedMesh = null;
            else
                renderer.sharedMaterials = Array.Empty<Material>();
        }
        foreach (MeshFilter filter in root.GetComponentsInChildren<MeshFilter>(true))
            if (!IsPilot(filter.transform))
                filter.sharedMesh = null;
        foreach (LODGroup lod in root.GetComponentsInChildren<LODGroup>(true))
            lod.enabled = false;
    }

    private static void PruneScaffold(GameObject root, GameObject visual)
    {
        bool IsProduction(Transform transform)
        {
            if (transform == visual.transform || transform.IsChildOf(visual.transform))
                return true;

            // The two authored whole-wing meshes and moving aerodynamic surfaces are
            // reparented to the AeroPart that physically owns them. Admit only objects
            // below a real AeroPart; broad F117 name matching also preserves renamed
            // scaffold cockpit widgets and defeats the cleanup audit.
            for (Transform current = transform; current != null && current != root.transform;
                 current = current.parent)
                if (current.GetComponent("AeroPart") != null)
                    return true;

            // Central parade overlays have no intermediate AeroPart transform.
            return transform.parent == root.transform &&
                   transform.name.StartsWith(ParadeFlagOverlayPrefix, StringComparison.Ordinal);
        }

        Component powerSupply = FindComponent(root, "PowerSupply");
        Transform pilotRoot = FindComponent(root, "Pilot")?.transform;
        if (powerSupply == null || pilotRoot == null)
            throw new InvalidOperationException("The stock scaffold is missing the retained power or pilot system.");

        foreach (Component component in root.GetComponentsInChildren<Component>(true).Reverse())
        {
            if (component == null || component is Transform || IsProduction(component.transform))
                continue;

            string typeName = component.GetType().Name;
            bool keep = KeptScaffoldComponentTypes.Contains(typeName) ||
                        (component.transform == root.transform &&
                         (typeName == "AeroPart" || component is Collider)) ||
                        (component is Rigidbody && component.transform == root.transform) ||
                        (component is AudioSource && component.transform == powerSupply.transform) ||
                        (IsPilot(component.transform) &&
                         (component is Renderer || component is MeshFilter || component is Animator || component is Collider));
            if (!keep)
                UnityEngine.Object.DestroyImmediate(component, true);
        }

        var required = new HashSet<Transform> { root.transform };
        void KeepAncestors(Transform transform)
        {
            for (Transform current = transform; current != null; current = current.parent)
            {
                required.Add(current);
                if (current == root.transform)
                    break;
            }
        }
        void KeepSubtree(Transform transform)
        {
            foreach (Transform child in transform.GetComponentsInChildren<Transform>(true))
                required.Add(child);
            KeepAncestors(transform);
        }

        KeepSubtree(pilotRoot);
        Component[] retainedSystems = root.GetComponentsInChildren<Component>(true)
            .Where(component => component != null && KeptScaffoldComponentTypes.Contains(component.GetType().Name))
            .ToArray();
        foreach (Component component in retainedSystems)
        {
            KeepAncestors(component.transform);
            SerializedObject data = new SerializedObject(component);
            SerializedProperty iterator = data.GetIterator();
            bool enterChildren = true;
            while (iterator.Next(enterChildren))
            {
                enterChildren = true;
                if (iterator.propertyType != SerializedPropertyType.ObjectReference)
                    continue;
                UnityEngine.Object referenced = iterator.objectReferenceValue;
                Transform referencedTransform = referenced as Transform;
                if (referencedTransform == null && referenced is Component referencedComponent)
                    referencedTransform = referencedComponent.transform;
                else if (referencedTransform == null && referenced is GameObject referencedObject)
                    referencedTransform = referencedObject.transform;
                if (referencedTransform != null && referencedTransform.IsChildOf(root.transform) && !IsProduction(referencedTransform))
                    KeepAncestors(referencedTransform);
            }
        }

        Transform[] scaffoldTransforms = root.GetComponentsInChildren<Transform>(true)
            .Where(transform => transform != root.transform && !IsProduction(transform))
            .OrderByDescending(Depth)
            .ToArray();
        foreach (Transform transform in scaffoldTransforms)
            if (transform != null && !required.Contains(transform))
                UnityEngine.Object.DestroyImmediate(transform.gameObject, true);

        Transform avionics = FindComponent(root, "WeaponManager")?.transform;
        Transform electrical = FindComponent(root, "PowerSupply")?.transform;
        Transform sensorLocator = FindComponent(root, "RadarLocator")?.transform;
        Transform canopy = FindComponent(root, "Canopy")?.transform;
        if (avionics == null || electrical == null || sensorLocator == null || canopy == null)
            throw new InvalidOperationException("A required retained system disappeared during scaffold pruning.");
        avionics.name = "F117_Avionics";
        electrical.name = "F117_Electrical";
        sensorLocator.name = "F117_SensorLocator";
        canopy.name = "Canopy";
        // ConfigureCanopy hangs the Canopy on the production hinge F117_Canopy; never rename that.
        if (canopy.parent != null && canopy.parent != avionics && canopy.parent != root.transform &&
            !IsProduction(canopy.parent))
            canopy.parent.name = "F117_CanopySystems";
    }

    private static int Depth(Transform transform)
    {
        int depth = 0;
        for (Transform current = transform; current != null; current = current.parent)
            depth++;
        return depth;
    }

    private static bool IsPilot(Transform transform)
    {
        for (Transform current = transform; current != null; current = current.parent)
            if (string.Equals(current.name, "pilot", StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    private static void RepairCrewMaterials(GameObject root, string materialsRoot)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
            throw new InvalidOperationException("Universal Render Pipeline/Lit is unavailable for crew materials.");

        Material flightSuit = CreateFlatMaterial(shader, "F117_Crew", new Color(0.18f, 0.20f, 0.17f, 1f), 0.05f, 0.28f,
            materialsRoot + "/F117_Crew.mat");
        Material ejectionSeat = CreateFlatMaterial(shader, "F117_EjectionSeat", new Color(0.055f, 0.06f, 0.065f, 1f), 0.2f, 0.22f,
            materialsRoot + "/F117_EjectionSeat.mat");

        foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true).Where(item => item.enabled && IsPilot(item.transform)))
        {
            Material[] slots = renderer.sharedMaterials;
            Material replacement = renderer.name.IndexOf("seat", StringComparison.OrdinalIgnoreCase) >= 0
                ? ejectionSeat : flightSuit;
            for (int index = 0; index < slots.Length; index++)
                if (slots[index] == null)
                    slots[index] = replacement;
            renderer.sharedMaterials = slots;
        }
    }

    private static Material CreateFlatMaterial(Shader shader, string name, Color color, float metallic, float smoothness, string path)
    {
        Material material = new Material(shader) { name = name };
        material.SetColor("_BaseColor", color);
        material.SetColor("_Color", color);
        material.SetFloat("_Metallic", metallic);
        material.SetFloat("_Smoothness", smoothness);
        AssetDatabase.CreateAsset(material, path);
        return material;
    }

    private static void StripReferencePhysics(GameObject root)
    {
        string[] componentTypes =
        {
            "AeroPart", "ControlSurface", "LandingGear", "GearPart", "Turbojet", "JetNozzle",
            "Airbrake", "BayDoor", "NavLights", "HighLiftDevice", "BuildingLights",
            "CockpitWarningLights", "RadarJammer", "VaporEffect", "SetGlobalParticles",
            "UniversalAdditionalLightData"
        };
        foreach (string typeName in componentTypes)
            foreach (Component component in FindComponents(root, typeName))
                UnityEngine.Object.DestroyImmediate(component, true);

        foreach (Collider collider in root.GetComponentsInChildren<Collider>(true))
        {
            if (collider is CapsuleCollider && IsPilot(collider.transform))
                continue;
            UnityEngine.Object.DestroyImmediate(collider, true);
        }
        foreach (AudioSource source in root.GetComponentsInChildren<AudioSource>(true))
            UnityEngine.Object.DestroyImmediate(source, true);
        foreach (ParticleSystem particles in root.GetComponentsInChildren<ParticleSystem>(true))
            UnityEngine.Object.DestroyImmediate(particles, true);
        foreach (Light light in root.GetComponentsInChildren<Light>(true))
            UnityEngine.Object.DestroyImmediate(light, true);
    }

    private static void ConvertMaterials(GameObject visual, string materialsRoot)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
            throw new InvalidOperationException("Universal Render Pipeline/Lit is unavailable.");

        Dictionary<Material, Material> converted = new Dictionary<Material, Material>();
        int index = 0;
        int exteriorSlots = 0;
        foreach (Renderer renderer in visual.GetComponentsInChildren<Renderer>(true))
        {
            Material[] slots = renderer.sharedMaterials;
            for (int slot = 0; slot < slots.Length; slot++)
            {
                Material source = slots[slot];
                if (source == null)
                    continue;
                // The seven exterior pages (F117_EXTERNAL_1..7) are not converted: their slots keep the
                // imported material, which still names its page for the steps that read submeshes by
                // material name (canopy paint, cockpit screen, Farewell Flag), and F117Skin.ApplyToAircraft
                // replaces every one of them with the atlas skin material before the prefab is saved.
                // So no per-page material, no raw damage texture and no AircraftSkin template is made.
                if (UsesAircraftSkin(CanonicalMaterialName(source.name)))
                {
                    exteriorSlots++;
                    continue;
                }
                if (!converted.TryGetValue(source, out Material target))
                {
                    string canonicalMaterialName = CanonicalMaterialName(source.name);
                    target = new Material(shader);
                    target.name = "F117_" + SafeName(source.name);
                    Color color = source.HasProperty("_BaseColor")
                        ? source.GetColor("_BaseColor")
                        : source.HasProperty("_Color") ? source.GetColor("_Color") : Color.white;
                    target.SetColor("_BaseColor", color);
                    target.SetFloat("_Metallic", source.HasProperty("_Metallic") ? source.GetFloat("_Metallic") : 0.15f);
                    float smoothness = source.HasProperty("_Smoothness")
                        ? source.GetFloat("_Smoothness")
                        : source.HasProperty("_Glossiness") ? source.GetFloat("_Glossiness") : 0.35f;
                    target.SetFloat("_Smoothness", smoothness);
                    ApplyProductionTextures(target, canonicalMaterialName, materialsRoot);
                    ConfigureSurface(target, canonicalMaterialName);
                    string path = materialsRoot + "/" + index.ToString("D2") + "_" + SafeName(source.name) + ".mat";
                    AssetDatabase.CreateAsset(target, path);
                    converted.Add(source, target);
                    index++;
                }
                slots[slot] = target;
            }
            renderer.sharedMaterials = slots;
        }
        if (converted.Count == 0 || exteriorSlots == 0)
            throw new InvalidOperationException("No F-117 materials were converted, or the model has no exterior page slot.");
    }

    private static MeshRenderer CreateCockpitScreenRenderer(GameObject visual, string materialsRoot)
    {
        Transform cockpit = FindDeep(visual.transform, "F117_Cockpit_Mesh");
        MeshRenderer cockpitRenderer = cockpit == null ? null : cockpit.GetComponent<MeshRenderer>();
        MeshFilter cockpitFilter = cockpit == null ? null : cockpit.GetComponent<MeshFilter>();
        if (cockpitRenderer == null || cockpitFilter == null || cockpitFilter.sharedMesh == null)
            throw new InvalidOperationException("The F-117 cockpit mesh is unavailable for tactical-screen extraction.");

        Material[] materials = cockpitRenderer.sharedMaterials;
        int screenIndex = Array.FindIndex(materials, material => material != null &&
            material.name.IndexOf("MFD_Left", StringComparison.OrdinalIgnoreCase) >= 0);
        if (screenIndex < 0 || screenIndex >= cockpitFilter.sharedMesh.subMeshCount)
            throw new InvalidOperationException("The F-117 MFD_Left submesh is missing.");

        Mesh imported = cockpitFilter.sharedMesh;
        int[] screenTriangles = imported.GetTriangles(screenIndex);
        if (screenTriangles.Length < 3)
            throw new InvalidOperationException("The F-117 MFD_Left submesh contains no display geometry.");

        // Stock aircraft reference one dedicated renderer from both Cockpit and
        // TargetCam. Split the display out of the combined cockpit mesh so the
        // native render-texture material has one unambiguous output surface.
        Mesh bodyMesh = UnityEngine.Object.Instantiate(imported);
        bodyMesh.name = "F117_Cockpit_WithoutScreen";
        bodyMesh.SetTriangles(Array.Empty<int>(), screenIndex, false);
        bodyMesh.RecalculateBounds();
        AssetDatabase.CreateAsset(bodyMesh, materialsRoot + "/F117_Cockpit_WithoutScreen.asset");
        cockpitFilter.sharedMesh = bodyMesh;

        Mesh screenMesh = ExtractMeshSubset(imported, screenTriangles, "F117_Tacscreen_Mesh");
        MapCompleteCockpitAtlas(screenMesh, screenMesh.triangles);
        AssetDatabase.CreateAsset(screenMesh, materialsRoot + "/F117_Tacscreen_Mesh.asset");

        GameObject screen = new GameObject("F117_Tacscreen");
        screen.layer = cockpit.gameObject.layer;
        screen.transform.SetParent(cockpit.parent, false);
        screen.transform.localPosition = cockpit.localPosition;
        screen.transform.localRotation = cockpit.localRotation;
        screen.transform.localScale = cockpit.localScale;
        MeshFilter filter = screen.AddComponent<MeshFilter>();
        filter.sharedMesh = screenMesh;
        MeshRenderer renderer = screen.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = materials[screenIndex];
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.enabled = true;
        return renderer;
    }

    private static Mesh ExtractMeshSubset(Mesh source, int[] sourceTriangles, string name)
    {
        int[] usedVertices = sourceTriangles.Distinct().OrderBy(index => index).ToArray();
        var remap = usedVertices.Select((sourceIndex, targetIndex) => new { sourceIndex, targetIndex })
            .ToDictionary(item => item.sourceIndex, item => item.targetIndex);
        Mesh mesh = new Mesh
        {
            name = name,
            indexFormat = usedVertices.Length > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16
        };
        Vector3[] sourceVertices = source.vertices;
        mesh.SetVertices(usedVertices.Select(index => sourceVertices[index]).ToList());
        Vector3[] sourceNormals = source.normals;
        if (sourceNormals != null && sourceNormals.Length == source.vertexCount)
            mesh.SetNormals(usedVertices.Select(index => sourceNormals[index]).ToList());
        Vector4[] sourceTangents = source.tangents;
        if (sourceTangents != null && sourceTangents.Length == source.vertexCount)
            mesh.SetTangents(usedVertices.Select(index => sourceTangents[index]).ToList());
        Color[] sourceColors = source.colors;
        if (sourceColors != null && sourceColors.Length == source.vertexCount)
            mesh.SetColors(usedVertices.Select(index => sourceColors[index]).ToList());
        for (int channel = 0; channel < 8; channel++)
        {
            var sourceUvs = new List<Vector4>();
            source.GetUVs(channel, sourceUvs);
            if (sourceUvs.Count == source.vertexCount)
                mesh.SetUVs(channel, usedVertices.Select(index => sourceUvs[index]).ToList());
        }
        mesh.SetTriangles(sourceTriangles.Select(index => remap[index]).ToArray(), 0, true);
        if (mesh.normals == null || mesh.normals.Length != mesh.vertexCount)
            mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    private readonly struct CockpitAtlasRect
    {
        internal readonly float MinU;
        internal readonly float MinV;
        internal readonly float MaxU;
        internal readonly float MaxV;

        internal CockpitAtlasRect(float minU, float minV, float maxU, float maxV)
        {
            MinU = minU;
            MinV = minV;
            MaxU = maxU;
            MaxV = maxV;
        }
    }

    private static void MapCompleteCockpitAtlas(Mesh mesh, int[] triangles)
    {
        Vector3[] vertices = mesh.vertices;
        Vector2[] uvs = mesh.uv;
        if (uvs == null || uvs.Length != vertices.Length)
            throw new InvalidOperationException("The F-117 tactical-screen mesh has no complete UV channel.");

        var trianglesByVertex = new Dictionary<int, List<int>>();
        for (int triangle = 0; triangle < triangles.Length / 3; triangle++)
            for (int corner = 0; corner < 3; corner++)
            {
                int vertex = triangles[triangle * 3 + corner];
                if (!trianglesByVertex.TryGetValue(vertex, out List<int> connected))
                {
                    connected = new List<int>();
                    trianglesByVertex.Add(vertex, connected);
                }
                connected.Add(triangle);
            }
        var remaining = new HashSet<int>(Enumerable.Range(0, triangles.Length / 3));
        var components = new List<HashSet<int>>();
        while (remaining.Count > 0)
        {
            int seed = remaining.First();
            remaining.Remove(seed);
            var component = new HashSet<int>();
            var pending = new Queue<int>();
            pending.Enqueue(seed);
            while (pending.Count > 0)
            {
                int triangle = pending.Dequeue();
                for (int corner = 0; corner < 3; corner++)
                {
                    int vertex = triangles[triangle * 3 + corner];
                    component.Add(vertex);
                    foreach (int neighbor in trianglesByVertex[vertex])
                        if (remaining.Remove(neighbor))
                            pending.Enqueue(neighbor);
                }
            }
            components.Add(component);
        }
        if (components.Count != 3)
            throw new InvalidOperationException("The F-117 tactical screen requires exactly three display islands.");

        foreach (HashSet<int> component in components)
        {
            float minU = component.Min(vertex => uvs[vertex].x);
            float minV = component.Min(vertex => uvs[vertex].y);
            float maxU = component.Max(vertex => uvs[vertex].x);
            float maxV = component.Max(vertex => uvs[vertex].y);
            bool camera = minU < 0.2f;
            CockpitAtlasRect full = camera
                ? new CockpitAtlasRect(0.00110f, 0.00011f, 0.79063f, 0.99989f)
                : maxV < 0.36f
                    ? new CockpitAtlasRect(0.79230f, 0.02251f, 0.99359f, 0.34329f)
                    : new CockpitAtlasRect(0.79073f, 0.38727f, 0.99510f, 0.69994f);
            foreach (int vertex in component)
            {
                float normalizedU = Mathf.InverseLerp(minU, maxU, uvs[vertex].x);
                float normalizedV = Mathf.InverseLerp(minV, maxV, uvs[vertex].y);
                uvs[vertex] = new Vector2(
                    Mathf.Lerp(full.MinU, full.MaxU, normalizedU),
                    Mathf.Lerp(full.MinV, full.MaxV, normalizedV));
            }
        }
        mesh.vertices = vertices;
        mesh.uv = uvs;
        mesh.RecalculateBounds();
    }

    private static Material CreateGearDustMaterial(string materialsRoot)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
            throw new InvalidOperationException("Universal Render Pipeline/Lit is unavailable for the gear dust fallback.");

        Material material = new Material(shader) { name = "F117_GearDust_Invisible" };
        Color clear = new Color(0.25f, 0.20f, 0.14f, 0f);
        material.SetColor("_BaseColor", clear);
        material.SetColor("_Color", clear);
        material.SetFloat("_Surface", 1f);
        material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        material.SetFloat("_ZWrite", 0f);
        material.SetOverrideTag("RenderType", "Transparent");
        EnableLocalKeyword(material, "_SURFACE_TYPE_TRANSPARENT");
        material.renderQueue = (int)RenderQueue.Transparent;
        AssetDatabase.CreateAsset(material, materialsRoot + "/F117_GearDust_Invisible.mat");
        return material;
    }

    private static void CreateParadeFlagOverlays(GameObject root, GameObject visual, string materialsRoot)
    {
        // Hinged model: at the imported zero pose the nose and outer doors are closed and the inner
        // doors open. Generate against the clean-flight lower envelope: every gear-door node at its
        // measured closed angle (hinges.json), then put the imported pose back.
        Dictionary<Transform, Quaternion> saved = F117Hinges.PoseGearDoorsClosed(visual.transform);
        try
        {
            CreateParadeFlagOverlaysClosed(root, visual, materialsRoot);
        }
        finally
        {
            F117Hinges.RestorePose(saved);
        }
    }

    private static void CreateParadeFlagOverlaysClosed(GameObject root, GameObject visual,
        string materialsRoot)
    {
        if (!File.Exists(ParadeFlagSourcePath))
            throw new InvalidOperationException("The F-117 Farewell Flag source artwork is missing: " + ParadeFlagSourcePath);

        MeshFilter[] allFilters = root.GetComponentsInChildren<MeshFilter>(true);
        MeshFilter[] filters = ParadeFlagSurfaceNames
            .Select(name => RequireParadeFlagFilter(allFilters, name))
            .ToArray();
        MeshFilter[] occluderFilters = ParadeFlagOccluderNames
            .Select(name => RequireParadeFlagFilter(allFilters, name))
            .ToArray();

        Bounds planform;
        List<ParadeSourceTriangle> candidates =
            GatherParadeFlagCandidates(visual.transform, filters, out planform);
        if (planform.size.x < 10f || planform.size.z < 15f)
            throw new InvalidOperationException("The F-117 parade projection has invalid exterior-skin bounds.");
        List<ParadeSourceTriangle> occluders =
            GatherParadeFlagOccluders(visual.transform, occluderFilters);
        ParadeSpatialIndex spatialIndex = new ParadeSpatialIndex(occluders);
        var builders = ParadeFlagSurfaceNames.ToDictionary(
            name => name, name => new ParadeMeshBuilder(name), StringComparer.Ordinal);

        // Lower-envelope clipping is pure geometry: every candidate reads the
        // immutable candidate/occluder lists and writes only its own result slot.
        // Run that expensive stage across all available logical processors, then
        // merge in canonical candidate order so generated meshes remain bit-for-bit
        // deterministic and all Unity object creation stays on the editor thread.
        var visibleByCandidate = new List<List<Vector2>>[candidates.Count];
        int workerCount = Math.Max(1, Environment.ProcessorCount);
        Debug.Log("F-117 Farewell Flag: clipping " + candidates.Count +
            " underside candidates across " + workerCount + " logical processors.");
        Parallel.For(0, candidates.Count,
            new ParallelOptions { MaxDegreeOfParallelism = workerCount },
            candidateIndex =>
        {
            ParadeSourceTriangle candidate = candidates[candidateIndex];
            int[] nearbyOccluderIndices = spatialIndex.Query(candidate).ToArray();
            List<List<Vector2>> visible = new List<List<Vector2>>
            {
                candidate.ProjectedTriangle()
            };
            foreach (int occluderIndex in nearbyOccluderIndices)
            {
                ParadeSourceTriangle occluder = occluders[occluderIndex];
                // Every candidate already belongs to the approved exterior-skin
                // material of its owner. Do not subtract other facets from that
                // same authored surface; self-clipping is redundant, can carve
                // legitimate door panels, and dominated build time on the dense
                // central mesh. Separate moving owners still clip one another in
                // the closed-airframe pose.
                if (string.Equals(candidate.OwnerName, occluder.OwnerName,
                        StringComparison.Ordinal))
                    continue;
                double blockingThreshold = ParadeBlockingHeightThreshold(
                    candidate, occluder);
                if (candidate.FaceKey.Equals(occluder.FaceKey) ||
                    occluder.MinY >= candidate.MaxY - blockingThreshold ||
                    !candidate.ProjectionOverlaps(occluder))
                    continue;
                List<Vector2> blocking = ParadeBlockingPolygon(candidate, occluder);
                if (blocking.Count < 3)
                    continue;

                var remainder = new List<List<Vector2>>();
                foreach (List<Vector2> polygon in visible)
                    remainder.AddRange(SubtractConvexPolygon(polygon, blocking));
                visible = remainder;
                if (visible.Count == 0)
                    break;
            }

            var resolved = new List<List<Vector2>>();
            foreach (List<Vector2> rawPolygon in visible)
            {
                // Repeated float intersections can accumulate sub-micrometre drift
                // beyond the authored source edge.  Reclip once to the exact welded
                // source triangle before emission so every generated point remains
                // on its declared exterior face and cannot form an external sliver.
                List<Vector2> polygon = IntersectConvexPolygons(
                    rawPolygon, candidate.ProjectedTriangle());
                if (!ParadePolygonAreaIsResolved(polygon))
                    continue;
                EnsureParadePolygonVisible(candidate, polygon, occluders,
                    nearbyOccluderIndices);
                resolved.Add(polygon);
            }
            visibleByCandidate[candidateIndex] = resolved;
        });

        for (int candidateIndex = 0; candidateIndex < candidates.Count; candidateIndex++)
        {
            ParadeSourceTriangle candidate = candidates[candidateIndex];
            foreach (List<Vector2> polygon in visibleByCandidate[candidateIndex])
                builders[candidate.OwnerName].AddPolygon(candidate, polygon,
                    occluders, spatialIndex);
        }

        Shader previewShader = Shader.Find("Universal Render Pipeline/Lit");
        if (previewShader == null)
            throw new InvalidOperationException("Universal Render Pipeline/Lit is unavailable for the parade livery.");
        Texture2D mirrorFinish = AssetDatabase.LoadAssetAtPath<Texture2D>(MirrorFinishTexturePath);
        if (mirrorFinish == null)
            throw new InvalidOperationException("Farewell Flag requires the mirror finish " + MirrorFinishTexturePath + ".");
        if (ParadeFlagFinishTints.Length != ParadeFlagFinishKeys.Length)
            throw new InvalidOperationException("Farewell Flag finish keys and authored tints are out of sync.");

        // The two tinted flags are written as PNG files under the skin folder and imported through
        // F117TextureImport (BC7 with mips). The damage map is the skin's shared one
        // (F117Skin.DamagePath): RGB multiplies the clean colour as hit points fall, alpha cuts out.
        var cleanVariants = new Dictionary<string, Texture2D>(StringComparer.Ordinal);
        Texture2D source = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
        try
        {
            if (!source.LoadImage(File.ReadAllBytes(ParadeFlagSourcePath), false))
                throw new InvalidOperationException(ParadeFlagSourcePath + " is not a readable PNG.");
            for (int index = 0; index < ParadeFlagFinishKeys.Length; index++)
            {
                string key = ParadeFlagFinishKeys[index];
                cleanVariants.Add(key, WriteTintedParadeFlag(source, key, ParadeFlagFinishTints[index]));
            }
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(source);
        }
        Texture2D sharedDamage = AssetDatabase.LoadAssetAtPath<Texture2D>(F117Skin.DamagePath);
        if (sharedDamage == null)
            throw new InvalidOperationException("Farewell Flag needs the skin damage map " + F117Skin.DamagePath +
                "; F117Skin.BuildAssets has not run.");

        Texture2D defaultClean = cleanVariants[ParadeFlagFinishKeys[0]];
        Texture2D defaultDamage = sharedDamage;
        // A copy of the stock scaffold's AircraftSkin material (its saved properties), stored with
        // the URP Lit shader below and switched per livery by the plugin's flag block. Every
        // texture slot holds an asset of this mod.
        Material aircraftSkin = F117StockBase.AircraftSkinTemplate();
        Material material = new Material(aircraftSkin) { name = ParadeFlagMaterialName };
        SetSavedTexture(material, "_Basecolor", defaultClean);
        SetSavedTexture(material, "_BasecolorDmg", defaultDamage);
        SetSavedTexture(material, "_Metallic", mirrorFinish);
        // The template's normal, damaged-normal, AO and livery slots hold stock fighter textures.
        // Shipped as they are, each becomes a manifest texture patch, and on a server without a
        // graphics device (where Material.HasProperty is false) Blueprinter logs one warning per
        // patch. The plugin's flag block writes all four slots before it enables an overlay
        // (flat normal, white AO, the flag in _Livery), so what is stored here never renders:
        // store the F-117's own skin maps and the flag instead, which keeps the slots filled
        // (the contract validator requires that) with assets inside the aircraft file.
        // Not Texture2D.normalTexture/whiteTexture: those are transient built-ins that
        // serialize as fileID 0 and would empty the slots when the material is reloaded.
        Texture2D skinNormal = AssetDatabase.LoadAssetAtPath<Texture2D>(F117Skin.NormalPath);
        Texture2D skinOcclusion = AssetDatabase.LoadAssetAtPath<Texture2D>(F117Skin.OcclusionPath);
        if (skinNormal == null || skinOcclusion == null)
            throw new InvalidOperationException("Farewell Flag needs the skin maps " + F117Skin.NormalPath + " and " +
                F117Skin.OcclusionPath + "; F117Skin.BuildAssets has not run.");
        SetSavedTexture(material, "_Normal", skinNormal);
        SetSavedTexture(material, "_NormalDmg", skinNormal);
        SetSavedTexture(material, "_AO", skinOcclusion);
        SetSavedTexture(material, "_Livery", defaultClean);
        material.SetFloat("_HitPoints", 100f);
        material.SetFloat("_Glossiness", 0f);
        // The URP Lit slots below are only the editor preview. They are
        // written under URP Lit and then the material is stored with the game's AircraftSkin
        // placeholder shader, like F117_Skin: the Mod Builder only writes a Shader patch for a
        // reference to a game placeholder, so a URP Lit material would reach the game as URP Lit
        // and depend on the plugin's runtime swap. Unity keeps saved properties across a shader
        // change (the AircraftSkin slots above survived the switch to URP Lit the same way).
        material.shader = previewShader;
        material.SetTexture("_BaseMap", defaultClean);
        material.SetTexture("_MainTex", defaultClean);
        material.SetTexture("_MetallicGlossMap", mirrorFinish);
        material.SetColor("_BaseColor", Color.white);
        material.SetColor("_Color", Color.white);
        material.SetFloat("_Metallic", 1f);
        material.SetFloat("_Smoothness", 1f);
        material.SetFloat("_AlphaClip", 0f);
        if (material.HasProperty("_Cull"))
            material.SetFloat("_Cull", (float)CullMode.Back);
        material.DisableKeyword("_ALPHATEST_ON");
        material.SetOverrideTag("RenderType", "Opaque");
        material.renderQueue = -1;
        material.shader = F117Skin.StockShader();
        AssetDatabase.CreateAsset(material, materialsRoot + "/" + ParadeFlagMaterialName + ".mat");

        int overlayCount = 0;
        for (int index = 0; index < filters.Length; index++)
            if (CreateParadeFlagOverlay(visual.transform, filters[index], material, planform,
                builders[filters[index].transform.name], materialsRoot, index))
                overlayCount++;
        if (overlayCount != ParadeFlagSurfaceNames.Length)
            throw new InvalidOperationException("The F-117 parade livery generated " +
                overlayCount + " of " + ParadeFlagSurfaceNames.Length +
                " required exterior underside overlays.");
    }

    // F117_ParadeFlag_PureChrome.png / F117_ParadeFlag_SmokedChrome.png under the skin folder.
    internal static string ParadeFlagTexturePath(string key) => F117Skin.SkinRoot + "/F117_ParadeFlag_" + key + ".png";

    private static Texture2D WriteTintedParadeFlag(Texture2D source, string key, Color tint)
    {
        string outputPath = ParadeFlagTexturePath(key);
        Color32[] pixels = source.GetPixels32();
        for (int index = 0; index < pixels.Length; index++)
        {
            Color32 pixel = pixels[index];
            float red = Mathf.LinearToGammaSpace(Mathf.GammaToLinearSpace(pixel.r / 255f) * tint.r);
            float green = Mathf.LinearToGammaSpace(Mathf.GammaToLinearSpace(pixel.g / 255f) * tint.g);
            float blue = Mathf.LinearToGammaSpace(Mathf.GammaToLinearSpace(pixel.b / 255f) * tint.b);
            pixels[index] = new Color(Mathf.Clamp01(red), Mathf.Clamp01(green),
                Mathf.Clamp01(blue), pixel.a / 255f);
        }
        Texture2D output = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false, false);
        try
        {
            output.SetPixels32(pixels);
            output.Apply(false, false);
            File.WriteAllBytes(outputPath, output.EncodeToPNG());
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(output);
        }
        AssetDatabase.ImportAsset(outputPath, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
        // ColorAlpha rule: sRGB, BC7, 4096 max, mips (ApplyAll skips the skin folder).
        F117TextureImport.Apply(outputPath);
        Texture2D imported = AssetDatabase.LoadAssetAtPath<Texture2D>(outputPath);
        if (imported == null)
            throw new InvalidOperationException("Unity did not import " + outputPath + ".");
        return imported;
    }

    private static MeshFilter RequireParadeFlagFilter(MeshFilter[] allFilters, string name)
    {
        MeshFilter[] matches = allFilters
            .Where(filter => filter != null && filter.sharedMesh != null &&
                filter.GetComponent<Renderer>() != null &&
                string.Equals(filter.transform.name, name, StringComparison.Ordinal))
            .ToArray();
        if (matches.Length != 1)
            throw new InvalidOperationException("Farewell Flag requires exactly one mesh named " +
                name + "; found " + matches.Length + ".");
        return matches[0];
    }

    internal static string ParadeFlagMaterialFamily(Material material)
    {
        if (material == null || string.IsNullOrEmpty(material.name))
            return null;
        string name = material.name;
        if (name.StartsWith("F117_F117_EXTERNAL_", StringComparison.OrdinalIgnoreCase))
            name = name.Substring("F117_".Length);
        string canonical = CanonicalMaterialName(name);
        for (int family = 1; family <= 7; family++)
            if (string.Equals(canonical, "F117_EXTERNAL_" + family,
                    StringComparison.OrdinalIgnoreCase))
                return "F117_EXTERNAL_" + family;
        return null;
    }

    internal static bool IsParadeFlagMaterial(Material material, string ownerName)
    {
        string family = ParadeFlagMaterialFamily(material);
        if (family == null)
            return false;
        switch (ownerName)
        {
            case "F117_Exterior_Mesh":
                return family != "F117_EXTERNAL_7";
            case "F117_Exterior_LeftWing_Mesh":
            case "F117_Elevon_L_Inner_Mesh":
            case "F117_Elevon_L_Outer_Mesh":
                return family == "F117_EXTERNAL_3";
            case "F117_Exterior_RightWing_Mesh":
            case "F117_Elevon_R_Inner_Mesh":
            case "F117_Elevon_R_Outer_Mesh":
                return family == "F117_EXTERNAL_4";
            case "F117_BayDoor_Left_Mesh":
            case "F117_BayDoor_Right_Mesh":
                // EXTERNAL_7 and EXTERNAL_7.001 are coincident internal door
                // shells. The authored outward-visible door skin is EXTERNAL_5.
                return family == "F117_EXTERNAL_5";
            case "F117_GearDoor_Nose_Mesh":
            case "F117_GearDoor_Left_Outer_Mesh":
            case "F117_GearDoor_Left_Inner_Mesh":
            case "F117_GearDoor_Right_Outer_Mesh":
            case "F117_GearDoor_Right_Inner_Mesh":
                // EXTERNAL_2 is the door's external skin. EXTERNAL_6 on the
                // inner doors is linkage/mechanism geometry inside the well.
                return family == "F117_EXTERNAL_2";
            default:
                return false;
        }
    }

    private static List<ParadeSourceTriangle> GatherParadeFlagCandidates(Transform visualRoot,
        MeshFilter[] filters, out Bounds planform)
    {
        planform = new Bounds();
        bool initialized = false;
        var candidates = new Dictionary<ParadeOwnedFaceKey, ParadeSourceTriangle>();
        var eligibleCounts = new int[ParadeFlagSurfaceNames.Length];
        var downwardCounts = new int[ParadeFlagSurfaceNames.Length];
        for (int ownerIndex = 0; ownerIndex < filters.Length; ownerIndex++)
        {
            MeshFilter filter = filters[ownerIndex];
            Mesh mesh = filter.sharedMesh;
            Vector3[] vertices = mesh.vertices;
            Material[] materials = filter.GetComponent<Renderer>().sharedMaterials;
            for (int subMesh = 0; subMesh < mesh.subMeshCount; subMesh++)
            {
                if (subMesh >= materials.Length ||
                    !IsParadeFlagMaterial(materials[subMesh], filter.transform.name))
                    continue;
                int[] triangles = mesh.GetTriangles(subMesh);
                eligibleCounts[ownerIndex] += triangles.Length / 3;
                for (int triangle = 0; triangle + 2 < triangles.Length; triangle += 3)
                {
                    Vector3 a = ParadeRootPoint(visualRoot, filter, vertices[triangles[triangle]]);
                    Vector3 b = ParadeRootPoint(visualRoot, filter, vertices[triangles[triangle + 1]]);
                    Vector3 c = ParadeRootPoint(visualRoot, filter, vertices[triangles[triangle + 2]]);
                    foreach (Vector3 point in new[] { a, b, c })
                    {
                        Vector3 measured = ParadePointKey.From(point).ToVector3();
                        if (!initialized)
                        {
                            planform = new Bounds(measured, Vector3.zero);
                            initialized = true;
                        }
                        else
                            planform.Encapsulate(measured);
                    }

                    ParadeSourceTriangle candidate =
                        new ParadeSourceTriangle(filter.transform.name, a, b, c);
                    Vector3 weldedCross = Vector3.Cross(
                        candidate.B - candidate.A, candidate.C - candidate.A);
                    double weldedMagnitude = ParadeMagnitude(weldedCross);
                    // The built mesh uses the intentional 10 um welded vertices.
                    // Classify direction on that exact geometry as well; raw FBX
                    // normals can select a face whose welded game-space facet is no
                    // longer downward, allowing a fan triangle to bridge across it.
                    if (weldedMagnitude == 0d ||
                        -weldedCross.y / weldedMagnitude < ParadeFlagMinimumDownwardDot)
                        continue;
                    downwardCounts[ownerIndex]++;
                    if (!candidate.HasProjection)
                        continue;
                    var ownedKey = new ParadeOwnedFaceKey(
                        filter.transform.name, candidate.FaceKey);
                    if (candidates.ContainsKey(ownedKey))
                        throw new InvalidOperationException("Farewell Flag source contains duplicate eligible face " +
                            ownedKey + ".");
                    candidates.Add(ownedKey, candidate);
                }
            }
        }
        if (!initialized)
            throw new InvalidOperationException("Farewell Flag has no eligible source planform.");
        var sourceDrift = new List<string>();
        for (int owner = 0; owner < ParadeFlagSurfaceNames.Length; owner++)
        {
            if (eligibleCounts[owner] != ParadeFlagEligibleSourceTriangleCounts[owner] ||
                downwardCounts[owner] != ParadeFlagDownwardSourceTriangleCounts[owner])
                sourceDrift.Add(
                    ParadeFlagSurfaceNames[owner] + ": expected eligible/downward " +
                    ParadeFlagEligibleSourceTriangleCounts[owner] + "/" +
                    ParadeFlagDownwardSourceTriangleCounts[owner] + ", found " +
                    eligibleCounts[owner] + "/" + downwardCounts[owner]);
        }
        if (sourceDrift.Count != 0)
            throw new InvalidOperationException("Farewell Flag source drift: " +
                string.Join("; ", sourceDrift) + ".");
        return candidates.Values
            .OrderBy(candidate => Array.IndexOf(ParadeFlagSurfaceNames, candidate.OwnerName))
            .ThenBy(candidate => candidate.FaceKey)
            .ToList();
    }

    private static List<ParadeSourceTriangle> GatherParadeFlagOccluders(Transform visualRoot,
        MeshFilter[] filters)
    {
        var occluders = new Dictionary<ParadeFaceKey, ParadeSourceTriangle>();
        var uniqueFaces = new HashSet<ParadeFaceKey>();
        foreach (MeshFilter filter in filters)
        {
            Mesh mesh = filter.sharedMesh;
            Vector3[] vertices = mesh.vertices;
            Material[] materials = filter.GetComponent<Renderer>().sharedMaterials;
            for (int subMesh = 0; subMesh < mesh.subMeshCount; subMesh++)
            {
                // Only the same authored exterior-skin families that can receive
                // the flag may block it. Internal shells, linkages, wells, and
                // decal cards are not part of the closed exterior envelope.
                if (subMesh >= materials.Length ||
                    !IsParadeFlagMaterial(materials[subMesh], filter.transform.name))
                    continue;
                int[] triangles = mesh.GetTriangles(subMesh);
                for (int triangle = 0; triangle + 2 < triangles.Length; triangle += 3)
                {
                    ParadeSourceTriangle occluder = new ParadeSourceTriangle(
                        filter.transform.name,
                        ParadeRootPoint(visualRoot, filter, vertices[triangles[triangle]]),
                        ParadeRootPoint(visualRoot, filter, vertices[triangles[triangle + 1]]),
                        ParadeRootPoint(visualRoot, filter, vertices[triangles[triangle + 2]]));
                    if (!uniqueFaces.Add(occluder.FaceKey) || !occluder.HasProjection)
                        continue;
                    occluders.Add(occluder.FaceKey, occluder);
                }
            }
        }
        if (uniqueFaces.Count != ParadeFlagUniqueOccluderFaceCount ||
            occluders.Count != ParadeFlagProjectedOccluderFaceCount)
            throw new InvalidOperationException("Farewell Flag occluder manifest drift: expected " +
                ParadeFlagUniqueOccluderFaceCount + " unique / " +
                ParadeFlagProjectedOccluderFaceCount + " projected faces, found " +
                uniqueFaces.Count + " / " + occluders.Count + ".");
        return occluders.Values.OrderBy(occluder => occluder.FaceKey).ToList();
    }

    private static Vector3 ParadeRootPoint(Transform visualRoot, MeshFilter filter,
        Vector3 localPoint)
    {
        return visualRoot.InverseTransformPoint(filter.transform.TransformPoint(localPoint));
    }

    private static List<Vector2> ParadeBlockingPolygon(ParadeSourceTriangle candidate,
        ParadeSourceTriangle occluder)
    {
        List<Vector2> intersection = IntersectConvexPolygons(
            candidate.ProjectedTriangle(), occluder.ProjectedTriangle());
        return intersection.Count < 3
            ? new List<Vector2>()
            : ClipParadeHeight(intersection, candidate, occluder);
    }

    private static List<Vector2> IntersectConvexPolygons(List<Vector2> subject,
        List<Vector2> clip)
    {
        List<Vector2> result = CleanParadePolygon(subject);
        clip = CleanParadePolygon(clip);
        for (int edge = 0; edge < clip.Count && result.Count >= 3; edge++)
            result = ClipParadeEdge(result, clip[edge], clip[(edge + 1) % clip.Count], true);
        return CleanParadePolygon(result);
    }

    private static IEnumerable<List<Vector2>> SubtractConvexPolygon(List<Vector2> subject,
        List<Vector2> clip)
    {
        var outsidePieces = new List<List<Vector2>>();
        List<Vector2> remainder = CleanParadePolygon(subject);
        clip = CleanParadePolygon(clip);
        for (int edge = 0; edge < clip.Count && remainder.Count >= 3; edge++)
        {
            Vector2 a = clip[edge];
            Vector2 b = clip[(edge + 1) % clip.Count];
            List<Vector2> outside = ClipParadeEdge(remainder, a, b, false);
            if (outside.Count >= 3)
                outsidePieces.Add(outside);
            remainder = ClipParadeEdge(remainder, a, b, true);
        }
        return outsidePieces;
    }

    private static List<Vector2> ClipParadeEdge(List<Vector2> polygon, Vector2 a,
        Vector2 b, bool keepInside)
    {
        var result = new List<Vector2>();
        if (polygon.Count == 0)
            return result;
        Vector2 previous = polygon[polygon.Count - 1];
        double previousValue = ParadeCrossDouble(b - a, previous - a);
        bool previousInside = keepInside
            ? previousValue >= 0d
            : previousValue <= 0d;
        foreach (Vector2 current in polygon)
        {
            double currentValue = ParadeCrossDouble(b - a, current - a);
            bool currentInside = keepInside
                ? currentValue >= 0d
                : currentValue <= 0d;
            if (currentInside != previousInside)
            {
                double denominator = previousValue - currentValue;
                if (denominator != 0d)
                    result.Add(ParadeInterpolate(previous, current,
                        previousValue / denominator));
            }
            if (currentInside)
                result.Add(current);
            previous = current;
            previousValue = currentValue;
            previousInside = currentInside;
        }
        return CleanParadePolygon(result);
    }

    private static List<Vector2> ClipParadeHeight(List<Vector2> polygon,
        ParadeSourceTriangle candidate, ParadeSourceTriangle occluder)
    {
        var result = new List<Vector2>();
        if (polygon.Count == 0)
            return result;
        Vector2 previous = polygon[polygon.Count - 1];
        double blockingThreshold = ParadeBlockingHeightThreshold(candidate, occluder);
        double previousValue = candidate.HeightAtPrecise(previous) -
            blockingThreshold - occluder.HeightAtPrecise(previous);
        bool previousInside = previousValue >= 0d;
        foreach (Vector2 current in polygon)
        {
            double currentValue = candidate.HeightAtPrecise(current) -
                blockingThreshold - occluder.HeightAtPrecise(current);
            bool currentInside = currentValue >= 0d;
            if (currentInside != previousInside)
            {
                double denominator = previousValue - currentValue;
                if (denominator != 0d)
                    result.Add(ParadeInterpolate(previous, current,
                        previousValue / denominator));
            }
            if (currentInside)
                result.Add(current);
            previous = current;
            previousValue = currentValue;
            previousInside = currentInside;
        }
        return CleanParadePolygon(result);
    }

    private static double ParadeBlockingHeightThreshold(ParadeSourceTriangle candidate,
        ParadeSourceTriangle occluder)
    {
        // Clipping happens before X/Z and the reconstructed candidate Y are welded
        // to the 10 um output grid.  Propagate that measured half-cell displacement
        // through the relative height plane so quantization cannot move a fragment
        // back underneath a steep exterior/door facet after it was clipped.
        double halfCell = ParadeFlagWeldTolerance * 0.5d;
        double relativeX = candidate.HeightGradientX - occluder.HeightGradientX;
        double relativeZ = candidate.HeightGradientZ - occluder.HeightGradientZ;
        double maximumWeldError = halfCell *
            (Math.Abs(relativeX) + Math.Abs(relativeZ));
        maximumWeldError += halfCell; // reconstructed candidate-Y rounding
        // Blocking begins earlier by the maximum displacement, so no point that
        // survives clipping can cross the validator's physical clearance after weld.
        return ParadeFlagVisibilityClearance - maximumWeldError;
    }

    private static Vector2 ParadeInterpolate(Vector2 from, Vector2 to, double amount)
    {
        // Vector2.Lerp performs both the ratio conversion and multiplication in
        // float, which displaced metre-scale mesh intersections by up to 0.5 um.
        // Preserve double precision until the final Vector2 storage operation.
        amount = Math.Max(0d, Math.Min(1d, amount));
        return new Vector2(
            (float)((double)from.x + ((double)to.x - from.x) * amount),
            (float)((double)from.y + ((double)to.y - from.y) * amount));
    }

    private static List<Vector2> CleanParadePolygon(IEnumerable<Vector2> points)
    {
        var result = new List<Vector2>();
        foreach (Vector2 point in points)
        {
            if (result.Count == 0 ||
                (result[result.Count - 1] - point).sqrMagnitude >
                ParadeFlagCoordinateEpsilon * ParadeFlagCoordinateEpsilon)
                result.Add(point);
        }
        if (result.Count > 1 &&
            (result[0] - result[result.Count - 1]).sqrMagnitude <=
            ParadeFlagCoordinateEpsilon * ParadeFlagCoordinateEpsilon)
            result.RemoveAt(result.Count - 1);

        bool changed;
        do
        {
            changed = false;
            for (int index = 0; index < result.Count && result.Count >= 3; index++)
            {
                Vector2 previous = result[(index + result.Count - 1) % result.Count];
                Vector2 current = result[index];
                Vector2 next = result[(index + 1) % result.Count];
                if (Math.Abs(ParadeCrossDouble(
                        current - previous, next - current)) >
                    ParadeFlagAreaEpsilon)
                    continue;
                result.RemoveAt(index);
                changed = true;
                break;
            }
        } while (changed);

        double area = ParadeSignedArea(result);
        if (result.Count < 3 || Math.Abs(area) <= ParadeFlagAreaEpsilon)
            return new List<Vector2>();
        if (area < 0f)
            result.Reverse();
        return result;
    }

    private static double ParadeSignedArea(IReadOnlyList<Vector2> polygon)
    {
        if (polygon.Count < 3)
            return 0d;
        Vector2 origin = polygon[0];
        double twiceArea = 0d;
        for (int index = 1; index + 1 < polygon.Count; index++)
            twiceArea += ParadeCrossDouble(
                polygon[index] - origin, polygon[index + 1] - origin);
        return twiceArea * 0.5d;
    }

    internal static bool ParadePolygonAreaIsResolved(IReadOnlyList<Vector2> polygon)
    {
        if (polygon.Count < 3)
            return false;
        double perimeter = 0d;
        for (int index = 0; index < polygon.Count; index++)
            perimeter += Vector2.Distance(polygon[index],
                polygon[(index + 1) % polygon.Count]);
        double twiceArea = Math.Abs(ParadeSignedArea(polygon)) * 2d;
        // Each welded endpoint can move by sqrt(2) * tolerance in projection.
        // Propagate that coordinate uncertainty around the measured perimeter;
        // faces below this bound are indistinguishable from a line at 10 um.
        double weldAreaUncertainty =
            2d * Math.Sqrt(2d) * ParadeFlagWeldTolerance * perimeter +
            4d * polygon.Count * ParadeFlagWeldTolerance * ParadeFlagWeldTolerance;
        return twiceArea > weldAreaUncertainty;
    }

    private static double ParadeCrossDouble(Vector2 a, Vector2 b)
    {
        return (double)a.x * b.y - (double)a.y * b.x;
    }

    private static void EnsureParadePolygonVisible(ParadeSourceTriangle candidate,
        List<Vector2> polygon, List<ParadeSourceTriangle> occluders,
        IReadOnlyList<int> nearbyOccluderIndices)
    {
        if (polygon.Count < 3)
            return;
        Vector2 centroid = Vector2.zero;
        foreach (Vector2 point in polygon)
            centroid += point;
        centroid /= polygon.Count;
        foreach (int index in nearbyOccluderIndices)
        {
            ParadeSourceTriangle occluder = occluders[index];
            if (string.Equals(candidate.OwnerName, occluder.OwnerName,
                    StringComparison.Ordinal))
                continue;
            double blockingThreshold = ParadeBlockingHeightThreshold(
                candidate, occluder);
            if (candidate.FaceKey.Equals(occluder.FaceKey) ||
                occluder.MinY >= candidate.MaxY - blockingThreshold ||
                !occluder.ContainsProjectedPoint(centroid))
                continue;
            double candidateHeight = candidate.HeightAtPrecise(centroid);
            double occluderHeight = occluder.HeightAtPrecise(centroid);
            if (occluderHeight >= candidateHeight - blockingThreshold -
                ParadeFlagCoordinateEpsilon)
                continue;
            // The inexpensive point/height test can conservatively flag overlap
            // inside its tolerance band. Only suspicious fragments pay for the
            // exact resolved candidate/occluder blocking intersection below.
            List<Vector2> blocking = ParadeBlockingPolygon(candidate, occluder);
            bool centroidInBlocking = blocking.Count >= 3 &&
                Enumerable.Range(0, blocking.Count).All(edge =>
                    ParadeCrossDouble(blocking[(edge + 1) % blocking.Count] - blocking[edge],
                        centroid - blocking[edge]) >= -ParadeFlagAreaEpsilon);
            if (!centroidInBlocking)
                continue;
            List<List<Vector2>> recut = SubtractConvexPolygon(polygon, blocking).ToList();
            throw new InvalidOperationException("Farewell Flag lower-envelope clipping left a hidden " +
                candidate.OwnerName + " fragment beneath " + occluder.OwnerName +
                "; candidate face=" + candidate.FaceKey +
                "; occluder face=" + occluder.FaceKey +
                "; centroid=" + centroid.ToString("R") +
                "; polygon area=" + ParadeSignedArea(polygon).ToString("R") +
                "; candidate Y=" + candidateHeight.ToString("R") +
                "; occluder Y=" + occluderHeight.ToString("R") +
                "; hidden depth=" + (candidateHeight - occluderHeight).ToString("R") +
                "; blocking vertices=" + blocking.Count +
                "; blocking area=" + Math.Abs(ParadeSignedArea(blocking)).ToString("R") +
                "; recut areas=" + string.Join(",", recut.Select(piece =>
                    Math.Abs(ParadeSignedArea(piece)).ToString("R"))) + ".");
        }
    }

    private static bool CreateParadeFlagOverlay(Transform visualRoot, MeshFilter filter,
        Material material, Bounds planform, ParadeMeshBuilder builder,
        string materialsRoot, int assetIndex)
    {
        if (builder.TriangleCount == 0)
            return false;

        // Only the center remains on the visual root. Every wing, bay door, and
        // elevon overlay follows the exact owner that moves or detaches it.
        bool anchorToVisualRoot = string.Equals(filter.transform.name,
            "F117_Exterior_Mesh", StringComparison.Ordinal);
        Transform movingAnchor = filter.transform.parent != null
            ? filter.transform.parent
            : filter.transform;
        Transform overlayAnchor = anchorToVisualRoot ? visualRoot : movingAnchor;
        List<Vector3> rootVertices = builder.RootVertices;
        List<Vector3> rootNormals = builder.RootNormals;
        var vertices = new List<Vector3>(rootVertices.Count);
        var normals = new List<Vector3>(rootVertices.Count);
        var uvs = new List<Vector2>(rootVertices.Count);
        for (int index = 0; index < rootVertices.Count; index++)
        {
            Vector3 rootPoint = rootVertices[index];
            Vector3 offsetPoint = rootPoint + Vector3.down * ParadeFlagSurfaceOffset;
            vertices.Add(overlayAnchor.InverseTransformPoint(
                visualRoot.TransformPoint(offsetPoint)));
            normals.Add(overlayAnchor.InverseTransformDirection(
                visualRoot.TransformDirection(rootNormals[index])).normalized);
            uvs.Add(new Vector2(
                Mathf.InverseLerp(planform.max.z, planform.min.z, rootPoint.z),
                Mathf.InverseLerp(planform.min.x, planform.max.x, rootPoint.x)));
        }

        Mesh overlayMesh = new Mesh
        {
            name = ParadeFlagOverlayPrefix + filter.transform.name,
            indexFormat = vertices.Count > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16
        };
        overlayMesh.SetVertices(vertices);
        overlayMesh.SetNormals(normals);
        overlayMesh.SetUVs(0, uvs);
        overlayMesh.SetTriangles(builder.Triangles, 0, true);
        string safeName = assetIndex.ToString("D2") + "_" + SafeName(filter.transform.name);
        AssetDatabase.CreateAsset(overlayMesh, materialsRoot + "/" + safeName + "_ParadeFlag.asset");

        GameObject overlay = new GameObject(ParadeFlagOverlayPrefix + filter.transform.name);
        overlay.transform.SetParent(overlayAnchor, false);
        MeshFilter overlayFilter = overlay.AddComponent<MeshFilter>();
        overlayFilter.sharedMesh = overlayMesh;
        MeshRenderer overlayRenderer = overlay.AddComponent<MeshRenderer>();
        overlayRenderer.sharedMaterial = material;
        overlayRenderer.shadowCastingMode = ShadowCastingMode.Off;
        overlayRenderer.receiveShadows = true;
        overlayRenderer.enabled = false;
        return true;
    }

    private readonly struct ParadePointKey : IEquatable<ParadePointKey>,
        IComparable<ParadePointKey>
    {
        internal readonly long X;
        internal readonly long Y;
        internal readonly long Z;

        private ParadePointKey(long x, long y, long z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        internal static ParadePointKey From(Vector3 point)
        {
            return new ParadePointKey(
                ParadeQuantize(point.x),
                ParadeQuantize(point.y),
                ParadeQuantize(point.z));
        }

        internal Vector3 ToVector3()
        {
            return new Vector3(
                (float)(X * ParadeFlagWeldTolerance),
                (float)(Y * ParadeFlagWeldTolerance),
                (float)(Z * ParadeFlagWeldTolerance));
        }

        public int CompareTo(ParadePointKey other)
        {
            int comparison = X.CompareTo(other.X);
            if (comparison != 0)
                return comparison;
            comparison = Y.CompareTo(other.Y);
            return comparison != 0 ? comparison : Z.CompareTo(other.Z);
        }

        public bool Equals(ParadePointKey other)
        {
            return X == other.X && Y == other.Y && Z == other.Z;
        }

        public override bool Equals(object obj)
        {
            return obj is ParadePointKey other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = 17;
                hash = hash * 31 + X.GetHashCode();
                hash = hash * 31 + Y.GetHashCode();
                hash = hash * 31 + Z.GetHashCode();
                return hash;
            }
        }

        public override string ToString()
        {
            return X + "," + Y + "," + Z;
        }
    }

    private readonly struct ParadeFaceKey : IEquatable<ParadeFaceKey>,
        IComparable<ParadeFaceKey>
    {
        internal readonly ParadePointKey A;
        internal readonly ParadePointKey B;
        internal readonly ParadePointKey C;

        internal ParadeFaceKey(ParadePointKey a, ParadePointKey b, ParadePointKey c)
        {
            var points = new[] { a, b, c };
            Array.Sort(points);
            A = points[0];
            B = points[1];
            C = points[2];
        }

        public int CompareTo(ParadeFaceKey other)
        {
            int comparison = A.CompareTo(other.A);
            if (comparison != 0)
                return comparison;
            comparison = B.CompareTo(other.B);
            return comparison != 0 ? comparison : C.CompareTo(other.C);
        }

        public bool Equals(ParadeFaceKey other)
        {
            return A.Equals(other.A) && B.Equals(other.B) && C.Equals(other.C);
        }

        public override bool Equals(object obj)
        {
            return obj is ParadeFaceKey other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = A.GetHashCode();
                hash = hash * 31 + B.GetHashCode();
                hash = hash * 31 + C.GetHashCode();
                return hash;
            }
        }

        public override string ToString()
        {
            return A + "|" + B + "|" + C;
        }
    }

    private readonly struct ParadeOwnedFaceKey : IEquatable<ParadeOwnedFaceKey>
    {
        private readonly string owner;
        private readonly ParadeFaceKey face;

        internal ParadeOwnedFaceKey(string owner, ParadeFaceKey face)
        {
            this.owner = owner;
            this.face = face;
        }

        public bool Equals(ParadeOwnedFaceKey other)
        {
            return string.Equals(owner, other.owner, StringComparison.Ordinal) &&
                face.Equals(other.face);
        }

        public override bool Equals(object obj)
        {
            return obj is ParadeOwnedFaceKey other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                return (owner == null ? 0 : owner.GetHashCode()) * 397 ^ face.GetHashCode();
            }
        }

        public override string ToString()
        {
            return owner + ":" + face;
        }
    }

    private sealed class ParadeSourceTriangle
    {
        internal readonly string OwnerName;
        internal readonly Vector3 A;
        internal readonly Vector3 B;
        internal readonly Vector3 C;
        internal readonly ParadeFaceKey FaceKey;
        internal readonly Vector3 Normal;
        internal readonly bool HasProjection;
        private readonly List<Vector2> projection;
        internal readonly float MinX;
        internal readonly float MaxX;
        internal readonly float MinY;
        internal readonly float MaxY;
        internal readonly float MinZ;
        internal readonly float MaxZ;
        internal readonly double HeightGradientX;
        internal readonly double HeightGradientZ;

        internal ParadeSourceTriangle(string ownerName, Vector3 a, Vector3 b, Vector3 c)
        {
            OwnerName = ownerName;
            ParadePointKey keyA = ParadePointKey.From(a);
            ParadePointKey keyB = ParadePointKey.From(b);
            ParadePointKey keyC = ParadePointKey.From(c);
            A = keyA.ToVector3();
            B = keyB.ToVector3();
            C = keyC.ToVector3();
            FaceKey = new ParadeFaceKey(keyA, keyB, keyC);
            Vector3 cross = Vector3.Cross(B - A, C - A);
            Normal = cross.sqrMagnitude <= ParadeFlagAreaEpsilon * ParadeFlagAreaEpsilon
                ? Vector3.zero
                : cross.normalized;
            // A face is a valid lower-envelope height field only when its X/Z
            // projection is resolvable at the same 10 um precision used to weld it.
            // An absolute cross.y floor is mesh-scale dependent and admitted nearly
            // vertical slivers whose height-plane extrapolation reached kilometres.
            projection = CleanParadePolygon(new[]
            {
                new Vector2(A.x, A.z),
                new Vector2(B.x, B.z),
                new Vector2(C.x, C.z)
            });
            HasProjection = ParadePolygonAreaIsResolved(projection);
            double abx = B.x - A.x;
            double aby = B.y - A.y;
            double abz = B.z - A.z;
            double acx = C.x - A.x;
            double acy = C.y - A.y;
            double acz = C.z - A.z;
            double normalX = aby * acz - abz * acy;
            double normalY = abz * acx - abx * acz;
            double normalZ = abx * acy - aby * acx;
            HeightGradientX = HasProjection ? -normalX / normalY : 0d;
            HeightGradientZ = HasProjection ? -normalZ / normalY : 0d;
            MinX = Mathf.Min(A.x, Mathf.Min(B.x, C.x));
            MaxX = Mathf.Max(A.x, Mathf.Max(B.x, C.x));
            MinY = Mathf.Min(A.y, Mathf.Min(B.y, C.y));
            MaxY = Mathf.Max(A.y, Mathf.Max(B.y, C.y));
            MinZ = Mathf.Min(A.z, Mathf.Min(B.z, C.z));
            MaxZ = Mathf.Max(A.z, Mathf.Max(B.z, C.z));
        }

        internal List<Vector2> ProjectedTriangle()
        {
            // The welded source triangle is immutable. IntersectConvexPolygons
            // cleans into new lists before clipping, so sharing this cached source
            // projection cannot mutate it.
            return projection;
        }

        internal float HeightAt(Vector2 point)
        {
            return (float)HeightAtPrecise(point);
        }

        internal double HeightAtPrecise(Vector2 point)
        {
            return A.y + HeightGradientX * (point.x - A.x) +
                HeightGradientZ * (point.y - A.z);
        }

        internal bool ProjectionOverlaps(ParadeSourceTriangle other)
        {
            return MaxX >= other.MinX - ParadeFlagCoordinateEpsilon &&
                other.MaxX >= MinX - ParadeFlagCoordinateEpsilon &&
                MaxZ >= other.MinZ - ParadeFlagCoordinateEpsilon &&
                other.MaxZ >= MinZ - ParadeFlagCoordinateEpsilon;
        }

        internal bool ContainsProjectedPoint(Vector2 point)
        {
            for (int edge = 0; edge < projection.Count; edge++)
                if (ParadeCrossDouble(projection[(edge + 1) % projection.Count] - projection[edge],
                        point - projection[edge]) < -ParadeFlagAreaEpsilon)
                    return false;
            return projection.Count == 3;
        }
    }

    private readonly struct ParadeGridKey : IEquatable<ParadeGridKey>
    {
        internal readonly int X;
        internal readonly int Z;

        internal ParadeGridKey(int x, int z)
        {
            X = x;
            Z = z;
        }

        public bool Equals(ParadeGridKey other)
        {
            return X == other.X && Z == other.Z;
        }

        public override bool Equals(object obj)
        {
            return obj is ParadeGridKey other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                return X * 397 ^ Z;
            }
        }
    }

    private sealed class ParadeSpatialIndex
    {
        private readonly Dictionary<ParadeGridKey, List<int>> cells =
            new Dictionary<ParadeGridKey, List<int>>();

        internal ParadeSpatialIndex(IReadOnlyList<ParadeSourceTriangle> triangles)
        {
            for (int index = 0; index < triangles.Count; index++)
            {
                ParadeSourceTriangle triangle = triangles[index];
                int minX = ParadeCell(triangle.MinX);
                int maxX = ParadeCell(triangle.MaxX);
                int minZ = ParadeCell(triangle.MinZ);
                int maxZ = ParadeCell(triangle.MaxZ);
                for (int x = minX; x <= maxX; x++)
                for (int z = minZ; z <= maxZ; z++)
                {
                    var key = new ParadeGridKey(x, z);
                    if (!cells.TryGetValue(key, out List<int> values))
                    {
                        values = new List<int>();
                        cells.Add(key, values);
                    }
                    values.Add(index);
                }
            }
        }

        internal IEnumerable<int> Query(ParadeSourceTriangle triangle)
        {
            var matches = new HashSet<int>();
            for (int x = ParadeCell(triangle.MinX); x <= ParadeCell(triangle.MaxX); x++)
            for (int z = ParadeCell(triangle.MinZ); z <= ParadeCell(triangle.MaxZ); z++)
                if (cells.TryGetValue(new ParadeGridKey(x, z), out List<int> values))
                    foreach (int value in values)
                        matches.Add(value);
            return matches.OrderBy(value => value);
        }

        internal IEnumerable<int> Query(Vector2 point)
        {
            return cells.TryGetValue(new ParadeGridKey(
                    ParadeCell(point.x), ParadeCell(point.y)), out List<int> values)
                ? values
                : Enumerable.Empty<int>();
        }
    }

    private sealed class ParadeMeshBuilder
    {
        private readonly string ownerName;
        private readonly Dictionary<ParadePointKey, int> vertexIndices =
            new Dictionary<ParadePointKey, int>();
        private readonly List<ParadePointKey> vertexKeys = new List<ParadePointKey>();
        private readonly List<Vector3> normalSums = new List<Vector3>();
        private readonly Dictionary<ParadeFaceKey, ParadeFaceKey> faces =
            new Dictionary<ParadeFaceKey, ParadeFaceKey>();
        internal readonly List<int> Triangles = new List<int>();

        internal ParadeMeshBuilder(string ownerName)
        {
            this.ownerName = ownerName;
        }

        internal int TriangleCount => Triangles.Count / 3;

        internal List<Vector3> RootVertices =>
            vertexKeys.Select(key => key.ToVector3()).ToList();

        internal List<Vector3> RootNormals =>
            normalSums.Select(normal => normal.sqrMagnitude <=
                    ParadeFlagAreaEpsilon * ParadeFlagAreaEpsilon
                ? Vector3.down
                : ParadeNormalize(normal, Vector3.down)).ToList();

        internal void AddPolygon(ParadeSourceTriangle source, List<Vector2> polygon,
            IReadOnlyList<ParadeSourceTriangle> occluders,
            ParadeSpatialIndex spatialIndex)
        {
            polygon = CleanParadePolygon(polygon);
            if (polygon.Count < 3)
                return;
            int first = 0;
            for (int index = 1; index < polygon.Count; index++)
                if (ParadeProjectedPoint(source, polygon[index])
                    .CompareTo(ParadeProjectedPoint(source, polygon[first])) < 0)
                    first = index;
            if (first != 0)
                polygon = polygon.Skip(first).Concat(polygon.Take(first)).ToList();

            for (int index = 1; index + 1 < polygon.Count; index++)
            {
                ParadePointKey a = ParadeProjectedPoint(source, polygon[0]);
                ParadePointKey b = ParadeProjectedPoint(source, polygon[index]);
                ParadePointKey c = ParadeProjectedPoint(source, polygon[index + 1]);
                Vector3 firstPoint = a.ToVector3();
                Vector3 secondPoint = b.ToVector3();
                Vector3 thirdPoint = c.ToVector3();
                Vector2 projectedAb = new Vector2(secondPoint.x - firstPoint.x,
                    secondPoint.z - firstPoint.z);
                Vector2 projectedAc = new Vector2(thirdPoint.x - firstPoint.x,
                    thirdPoint.z - firstPoint.z);
                double projectedTwiceArea = Math.Abs(
                    ParadeCrossDouble(projectedAb, projectedAc));
                double projectedWeldUncertainty =
                    2d * Math.Sqrt(2d) * ParadeFlagWeldTolerance *
                    (projectedAb.magnitude + projectedAc.magnitude) +
                    4d * ParadeFlagWeldTolerance * ParadeFlagWeldTolerance;
                // Adjacent source faces can independently emit a shared-edge sliver.
                // After the 10 um weld, reject it only when its projected area is
                // indistinguishable from that edge within the quantified weld error.
                if (projectedTwiceArea <= projectedWeldUncertainty)
                    continue;
                Vector3 cross = Vector3.Cross(secondPoint - firstPoint,
                    thirdPoint - firstPoint);
                if (cross.sqrMagnitude <=
                    ParadeFlagAreaEpsilon * ParadeFlagAreaEpsilon)
                    continue;
                // Unity returns Vector3.zero when Normalize sees a vector shorter
                // than 1e-5.  Clipped overlay facets are legitimately much smaller,
                // so use the exact cross-Y sign instead of normalization for winding.
                if (cross.y > 0f)
                {
                    ParadePointKey swap = b;
                    b = c;
                    c = swap;
                    secondPoint = b.ToVector3();
                    thirdPoint = c.ToVector3();
                    cross = Vector3.Cross(secondPoint - firstPoint,
                        thirdPoint - firstPoint);
                }
                if (!ParadeOutputFaceIsValid(source, firstPoint, secondPoint,
                        thirdPoint, occluders, spatialIndex))
                    continue;

                var face = new ParadeFaceKey(a, b, c);
                if (faces.TryGetValue(face, out ParadeFaceKey firstSource))
                {
                    // Polygon subtraction may partition one source face into pieces
                    // that become the same triangle after the intentional 10 um weld.
                    // Canonicalize that single-source result, but continue to reject
                    // coincident output produced by different authored source faces.
                    if (firstSource.Equals(source.FaceKey))
                        continue;
                    throw new InvalidOperationException("Farewell Flag generated duplicate face on " +
                        ownerName + ": " + face + "; first source=" + firstSource +
                        "; duplicate source=" + source.FaceKey + ".");
                }
                faces.Add(face, source.FaceKey);
                Vector3 weightedNormal = cross;
                int ia = AddVertex(a, weightedNormal);
                int ib = AddVertex(b, weightedNormal);
                int ic = AddVertex(c, weightedNormal);
                Triangles.Add(ia);
                Triangles.Add(ib);
                Triangles.Add(ic);
            }
        }

        private int AddVertex(ParadePointKey key, Vector3 normal)
        {
            if (!vertexIndices.TryGetValue(key, out int index))
            {
                index = vertexKeys.Count;
                vertexIndices.Add(key, index);
                vertexKeys.Add(key);
                normalSums.Add(Vector3.zero);
            }
            normalSums[index] += normal;
            return index;
        }
    }

    private static bool ParadeOutputFaceIsValid(ParadeSourceTriangle source,
        Vector3 a, Vector3 b, Vector3 c,
        IReadOnlyList<ParadeSourceTriangle> occluders,
        ParadeSpatialIndex spatialIndex)
    {
        const float sourceTolerance = 0.00003f;
        Vector3 centroid = (a + b + c) / 3f;
        foreach (Vector3 point in new[] { a, b, c, centroid })
            if (ParadePointTriangleDistance(point, source.A, source.B, source.C) >
                sourceTolerance)
                return false;

        Vector3[] visibilitySamples =
        {
            centroid,
            a * 0.6f + b * 0.2f + c * 0.2f,
            a * 0.2f + b * 0.6f + c * 0.2f,
            a * 0.2f + b * 0.2f + c * 0.6f
        };
        foreach (Vector3 point in visibilitySamples)
        {
            Vector2 projected = new Vector2(point.x, point.z);
            foreach (int index in spatialIndex.Query(projected))
            {
                ParadeSourceTriangle occluder = occluders[index];
                if (string.Equals(source.OwnerName, occluder.OwnerName,
                        StringComparison.Ordinal))
                    continue;
                if (point.x < occluder.MinX || point.x > occluder.MaxX ||
                    point.z < occluder.MinZ || point.z > occluder.MaxZ ||
                    !occluder.ContainsProjectedPoint(projected))
                    continue;
                if (occluder.HeightAtPrecise(projected) <
                    point.y - ParadeFlagVisibilityClearance -
                    ParadeFlagCoordinateEpsilon)
                    return false;
            }
        }
        return true;
    }

    private static double ParadePointTriangleDistance(Vector3 point,
        Vector3 a, Vector3 b, Vector3 c)
    {
        Vector3 ab = b - a;
        Vector3 ac = c - a;
        Vector3 ap = point - a;
        double d1 = ParadeDot(ab, ap);
        double d2 = ParadeDot(ac, ap);
        if (d1 <= 0d && d2 <= 0d)
            return ParadeMagnitude(ap);

        Vector3 bp = point - b;
        double d3 = ParadeDot(ab, bp);
        double d4 = ParadeDot(ac, bp);
        if (d3 >= 0d && d4 <= d3)
            return ParadeMagnitude(bp);

        double vc = d1 * d4 - d3 * d2;
        if (vc <= 0d && d1 >= 0d && d3 <= 0d)
        {
            double denominator = d1 - d3;
            return denominator == 0d ? ParadeMagnitude(ap) :
                ParadeMagnitude(point - (a + ab * (float)(d1 / denominator)));
        }

        Vector3 cp = point - c;
        double d5 = ParadeDot(ab, cp);
        double d6 = ParadeDot(ac, cp);
        if (d6 >= 0d && d5 <= d6)
            return ParadeMagnitude(cp);

        double vb = d5 * d2 - d1 * d6;
        if (vb <= 0d && d2 >= 0d && d6 <= 0d)
        {
            double denominator = d2 - d6;
            return denominator == 0d ? ParadeMagnitude(ap) :
                ParadeMagnitude(point - (a + ac * (float)(d2 / denominator)));
        }

        double va = d3 * d6 - d5 * d4;
        if (va <= 0d && d4 - d3 >= 0d && d5 - d6 >= 0d)
        {
            Vector3 bc = c - b;
            double numerator = d4 - d3;
            double denominator = numerator + d5 - d6;
            return denominator == 0d ? ParadeMagnitude(bp) :
                ParadeMagnitude(point - (b + bc * (float)(numerator / denominator)));
        }

        Vector3 cross = Vector3.Cross(ab, ac);
        double crossMagnitude = ParadeMagnitude(cross);
        return crossMagnitude == 0d
            ? Math.Min(ParadePointSegmentDistance(point, a, b),
                Math.Min(ParadePointSegmentDistance(point, b, c),
                    ParadePointSegmentDistance(point, c, a)))
            : Math.Abs(ParadeDot(ap, cross)) / crossMagnitude;
    }

    private static double ParadePointSegmentDistance(Vector3 point,
        Vector3 a, Vector3 b)
    {
        Vector3 edge = b - a;
        double lengthSquared = ParadeDot(edge, edge);
        if (lengthSquared == 0d)
            return ParadeMagnitude(point - a);
        double amount = Math.Max(0d, Math.Min(1d,
            ParadeDot(point - a, edge) / lengthSquared));
        return ParadeMagnitude(point - (a + edge * (float)amount));
    }

    private static double ParadeDot(Vector3 a, Vector3 b)
    {
        return (double)a.x * b.x + (double)a.y * b.y + (double)a.z * b.z;
    }

    private static double ParadeMagnitude(Vector3 value)
    {
        return Math.Sqrt(ParadeDot(value, value));
    }

    private static ParadePointKey ParadeProjectedPoint(ParadeSourceTriangle source,
        Vector2 point)
    {
        return ParadePointKey.From(new Vector3(point.x, source.HeightAt(point), point.y));
    }

    private static Vector3 ParadeNormalize(Vector3 value, Vector3 fallback)
    {
        double magnitude = Math.Sqrt((double)value.x * value.x +
            (double)value.y * value.y + (double)value.z * value.z);
        return magnitude == 0d
            ? fallback
            : new Vector3((float)(value.x / magnitude),
                (float)(value.y / magnitude), (float)(value.z / magnitude));
    }

    private static long ParadeQuantize(float value)
    {
        return (long)Math.Round(value / ParadeFlagWeldTolerance,
            MidpointRounding.AwayFromZero);
    }

    private static int ParadeCell(float value)
    {
        return Mathf.FloorToInt(value / ParadeFlagSpatialCell);
    }

    private static void ApplyProductionTextures(Material target, string materialName, string materialsRoot)
    {
        if (!TextureStems.TryGetValue(materialName, out string stem))
            return;
        // Only non-page materials arrive here: ConvertMaterials skips every exterior page slot
        // (UsesAircraftSkin), which F117Skin replaces with the atlas skin.

        string albedoName = materialName.IndexOf("decal", StringComparison.OrdinalIgnoreCase) >= 0
            ? stem : stem + "_albedo";
        Texture2D albedo = LoadTexture(albedoName);
        Texture2D normal = LoadTexture(stem + "_normal") ?? LoadTexture(stem + "_norm");
        Texture2D mask = LoadTexture(stem + "_mask");
        Texture2D occlusion = LoadTexture(stem + "_occlusion");

        string emissionStem = stem;
        if (materialName.EndsWith("_GREEN", StringComparison.OrdinalIgnoreCase))
            emissionStem += "_green";
        else if (materialName.EndsWith("_WHITE", StringComparison.OrdinalIgnoreCase))
            emissionStem += "_white";
        Texture2D emission = LoadTexture(emissionStem + "_emissive") ?? LoadTexture(emissionStem + "_emis");

        if (albedo != null)
        {
            if (target.HasProperty("_BaseMap"))
                target.SetTexture("_BaseMap", albedo);
            // The extracted editor shader is a deliberately minimal stand-in. It previews
            // _MainTex, while Nuclear Option's runtime URP shader consumes _BaseMap.
            // Bind both so the material is correct in the builder and after runtime remap.
            if (target.HasProperty("_MainTex"))
                target.SetTexture("_MainTex", albedo);
            target.SetColor("_BaseColor", Color.white);
            target.SetColor("_Color", Color.white);
        }
        if (normal != null)
        {
            if (target.HasProperty("_BumpMap"))
            {
                target.SetTexture("_BumpMap", normal);
                target.SetFloat("_BumpScale", 1f);
                EnableLocalKeyword(target, "_NORMALMAP");
            }
        }
        if (mask != null)
        {
            bool tireRubber = string.Equals(materialName, "F117_Tires", StringComparison.OrdinalIgnoreCase);
            bool nonMetallicCockpit = materialName.StartsWith("F117_int_", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(materialName, "INT_CockpitFrame", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(materialName, "LIGHTS", StringComparison.OrdinalIgnoreCase);
            if (tireRubber)
            {
                if (target.HasProperty("_MetallicGlossMap"))
                    target.SetTexture("_MetallicGlossMap", null);
                target.DisableKeyword("_METALLICSPECGLOSSMAP");
                if (target.HasProperty("_Metallic"))
                    target.SetFloat("_Metallic", 0f);
                if (target.HasProperty("_Smoothness"))
                    target.SetFloat("_Smoothness", 0.12f);
                if (target.HasProperty("_EnvironmentReflections"))
                    target.SetFloat("_EnvironmentReflections", 0f);
            }
            else if (target.HasProperty("_MetallicGlossMap"))
            {
                target.SetTexture("_MetallicGlossMap", mask);
                // Packed cockpit maps provide detail, but the authored FBX materials are
                // non-metallic with 0.5 roughness. Treating their mask like exterior chrome
                // made the tub and canopy frame react sharply to every lighting/reflection
                // change instead of retaining the source matte finish.
                target.SetFloat("_Metallic", nonMetallicCockpit ? 0f : 1f);
                target.SetFloat("_Smoothness", nonMetallicCockpit ? 0.5f : 1f);
                target.SetFloat("_SmoothnessTextureChannel", 0f);
                EnableLocalKeyword(target, "_METALLICSPECGLOSSMAP");
            }
        }
        if (occlusion != null)
        {
            if (target.HasProperty("_OcclusionMap"))
            {
                target.SetTexture("_OcclusionMap", occlusion);
                target.SetFloat("_OcclusionStrength", 1f);
                EnableLocalKeyword(target, "_OCCLUSIONMAP");
            }
        }
        if (emission != null)
        {
            target.SetTexture("_EmissionMap", emission);
            // Emission 1 for every map, panel lettering included. At 2 the green label plates
            // (lit green field, letters only slightly brighter) clip to flat green and the white
            // letters bloom, so both lose contrast.
            target.SetColor("_EmissionColor", Color.white);
            EnableLocalKeyword(target, "_EMISSION");
            target.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        }
        if (target.HasProperty("_HitPoints"))
            target.SetFloat("_HitPoints", 100f);
    }

    private static void SetSavedTexture(Material material, string propertyName, Texture texture)
    {
        SerializedObject serialized = new SerializedObject(material);
        SerializedProperty textures = serialized.FindProperty("m_SavedProperties.m_TexEnvs");
        if (textures == null || !textures.isArray)
            throw new InvalidOperationException(material.name + " has no serialized texture property table.");
        SerializedProperty entry = null;
        for (int index = 0; index < textures.arraySize; index++)
        {
            SerializedProperty candidate = textures.GetArrayElementAtIndex(index);
            SerializedProperty key = candidate.FindPropertyRelative("first");
            if (key != null && string.Equals(key.stringValue, propertyName, StringComparison.Ordinal))
            {
                entry = candidate;
                break;
            }
        }
        if (entry == null)
        {
            int index = textures.arraySize;
            textures.InsertArrayElementAtIndex(index);
            entry = textures.GetArrayElementAtIndex(index);
            entry.FindPropertyRelative("first").stringValue = propertyName;
            SerializedProperty scale = entry.FindPropertyRelative("second.m_Scale");
            SerializedProperty offset = entry.FindPropertyRelative("second.m_Offset");
            if (scale != null)
                scale.vector2Value = Vector2.one;
            if (offset != null)
                offset.vector2Value = Vector2.zero;
        }
        SerializedProperty value = entry.FindPropertyRelative("second.m_Texture");
        if (value == null)
            throw new InvalidOperationException(material.name + "." + propertyName + " has no serialized texture value.");
        value.objectReferenceValue = texture;
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }

    internal static string CanonicalMaterialName(string materialName)
    {
        if (string.IsNullOrEmpty(materialName) || TextureStems.ContainsKey(materialName))
            return materialName;

        // AssetDatabase.CreateAsset adopts the deterministic NN_<source> filename as
        // the material object's name. Strip that build-order prefix only when the
        // remainder is an exact production material. This keeps the underside and
        // damage whitelists strict while allowing them to survive a real Unity build.
        if (materialName.Length > 3 && char.IsDigit(materialName[0]) &&
            char.IsDigit(materialName[1]) && materialName[2] == '_')
        {
            string unnumbered = materialName.Substring(3);
            if (TextureStems.ContainsKey(unnumbered))
                return unnumbered;
            materialName = unnumbered;
        }

        // Blender appends .001, .002, ... when distinct source slots share a name.
        // Unity's generated asset name uses underscores, so accept that spelling too.
        // Only remove a suffix when doing so resolves to a known production material;
        // legitimate authored names that happen to end in digits remain untouched.
        string candidate = materialName;
        while (candidate.Length > 4)
        {
            int suffix = candidate.Length - 4;
            char separator = candidate[suffix];
            if ((separator != '.' && separator != '_') ||
                !char.IsDigit(candidate[suffix + 1]) ||
                !char.IsDigit(candidate[suffix + 2]) ||
                !char.IsDigit(candidate[suffix + 3]))
                break;
            candidate = candidate.Substring(0, suffix);
            if (TextureStems.ContainsKey(candidate))
                return candidate;
        }
        return materialName;
    }

    // An exterior decal slot whose faces only cover transparent atlas texels draws nothing in
    // color but still hides the skin behind it in game (the dark box on the nose-gear door).
    // Drops such a slot when it is the renderer's last one; Unity then skips that submesh.
    // Call after F117Skin.ApplyToAircraft. Returns the renderer names it changed.
    internal static List<string> DropEmptyExteriorDecalSlots(GameObject root)
    {
        var dropped = new List<string>();
        var atlas = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        atlas.LoadImage(File.ReadAllBytes(TexturesRoot + "f117_ext_decals.png"));
        try
        {
            foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                MeshFilter filter = renderer.GetComponent<MeshFilter>();
                Material[] slots = renderer.sharedMaterials;
                int last = slots.Length - 1;
                for (int slot = 0; slot < slots.Length; slot++)
                {
                    if (slots[slot] == null || !slots[slot].name.EndsWith("F117A_external_decals_new", StringComparison.OrdinalIgnoreCase) ||
                        filter == null || filter.sharedMesh == null || slot >= filter.sharedMesh.subMeshCount ||
                        !DecalFacesAllTransparent(filter.sharedMesh, slot, atlas))
                        continue;
                    if (slot != last)
                        throw new InvalidOperationException(renderer.name + " has an empty exterior decal slot that is not its last slot.");
                    renderer.sharedMaterials = slots.Take(last).ToArray();
                    dropped.Add(renderer.name);
                }
            }
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(atlas);
        }
        return dropped;
    }

    // True when no texel with alpha >= 0.1 lies in the UV box of any face of the submesh.
    internal static bool DecalFacesAllTransparent(Mesh mesh, int subMesh, Texture2D atlas)
    {
        var uv = new List<Vector2>();
        mesh.GetUVs(0, uv);
        int[] triangles = mesh.GetTriangles(subMesh);
        for (int index = 0; index + 2 < triangles.Length; index += 3)
        {
            Vector2 a = uv[triangles[index]], b = uv[triangles[index + 1]], c = uv[triangles[index + 2]];
            int x0 = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(a.x, b.x, c.x) * atlas.width), 0, atlas.width - 1);
            int x1 = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(a.x, b.x, c.x) * atlas.width), 0, atlas.width - 1);
            int y0 = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(a.y, b.y, c.y) * atlas.height), 0, atlas.height - 1);
            int y1 = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(a.y, b.y, c.y) * atlas.height), 0, atlas.height - 1);
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                    if (atlas.GetPixel(x, y).a >= 0.1f)
                        return false;
        }
        return true;
    }

    private static Texture2D LoadTexture(string stem)
    {
        return AssetDatabase.LoadAssetAtPath<Texture2D>(TexturesRoot + stem + ".png");
    }

    private static void EnableLocalKeyword(Material material, string keywordName)
    {
        // The project ships an AssetRipper placeholder for URP/Lit, so its editor-side
        // keyword space is empty. Preserve the intended runtime keyword by name; the
        // real game shader resolves it when Blueprinter loads the bundle.
        material.EnableKeyword(keywordName);
    }

    private static void ConfigureSurface(Material target, string materialName)
    {
        bool structure = materialName.IndexOf("AircraftStructure",
            StringComparison.OrdinalIgnoreCase) >= 0;
        bool glass = materialName.IndexOf("glass", StringComparison.OrdinalIgnoreCase) >= 0 ||
            materialName.Equals("HUD", StringComparison.OrdinalIgnoreCase);
        bool decal = materialName.IndexOf("decal", StringComparison.OrdinalIgnoreCase) >= 0;
        bool exteriorDecal = string.Equals(materialName, "F117A_external_decals_new",
            StringComparison.OrdinalIgnoreCase);
        bool cutout = materialName.IndexOf("landing_gear_knob", StringComparison.OrdinalIgnoreCase) >= 0;

        if (structure)
        {
            // Each real root interface has two coincident, oppositely wound owner faces.
            // Back-face culling renders the correct mate from either detached side and
            // prevents intact co-planar faces from double-rendering or bleeding through.
            if (target.HasProperty("_Cull"))
                target.SetFloat("_Cull", (float)CullMode.Back);
            target.SetFloat("_Surface", 0f);
            target.SetFloat("_AlphaClip", 0f);
            target.SetFloat("_SrcBlend", (float)BlendMode.One);
            target.SetFloat("_DstBlend", (float)BlendMode.Zero);
            target.SetFloat("_ZWrite", 1f);
            target.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
            target.DisableKeyword("_ALPHATEST_ON");
            target.SetOverrideTag("RenderType", "Opaque");
            target.renderQueue = -1;
            return;
        }

        // The source model uses a single detailed shell instead of separate interior and
        // exterior meshes. Render both faces so looking through the canopy cannot reveal
        // a hollow, transparent aircraft.
        if (target.HasProperty("_Cull"))
            target.SetFloat("_Cull", (float)CullMode.Off);

        if (exteriorDecal)
        {
            // Painted insignia on cards that sit on the skin. Drawn as opaque alpha-test
            // with depth write, the game's renderer streaks the lettering in game 0.35.
            // Blend them after the skin instead, without depth write or shadows, and keep
            // the alpha clip so empty atlas texels never draw.
            target.SetColor("_BaseColor", Color.white);
            target.SetColor("_Color", Color.white);
            if (target.HasProperty("_MetallicGlossMap"))
                target.SetTexture("_MetallicGlossMap", null);
            target.SetFloat("_Metallic", 0f);
            target.SetFloat("_Smoothness", 0.25f);
            if (target.HasProperty("_EnvironmentReflections"))
                target.SetFloat("_EnvironmentReflections", 0f);
            target.SetFloat("_Surface", 1f);
            target.SetFloat("_Blend", 0f);
            // URP turns "preserve specular" alpha blending into premultiplied blending.
            if (target.HasProperty("_BlendModePreserveSpecular"))
                target.SetFloat("_BlendModePreserveSpecular", 0f);
            target.SetFloat("_AlphaClip", 1f);
            target.SetFloat("_Cutoff", 0.1f);
            if (target.HasProperty("_AlphaToMask"))
                target.SetFloat("_AlphaToMask", 0f);
            target.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            target.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            if (target.HasProperty("_SrcBlendAlpha"))
                target.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
            if (target.HasProperty("_DstBlendAlpha"))
                target.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
            target.SetFloat("_ZWrite", 0f);
            if (target.HasProperty("_CastShadows"))
                target.SetFloat("_CastShadows", 0f);
            target.SetShaderPassEnabled("ShadowCaster", false);
            target.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            target.DisableKeyword("_ALPHAMODULATE_ON");
            target.DisableKeyword("_METALLICSPECGLOSSMAP");
            EnableLocalKeyword(target, "_SURFACE_TYPE_TRANSPARENT");
            EnableLocalKeyword(target, "_ALPHATEST_ON");
            target.SetOverrideTag("RenderType", "Transparent");
            target.renderQueue = (int)RenderQueue.Transparent;
        }
        else if (glass || decal)
        {
            bool exteriorGlass = materialName.IndexOf("ext_glass", StringComparison.OrdinalIgnoreCase) >= 0;
            Color tint = decal
                ? Color.white
                : exteriorGlass
                ? new Color(0.35f, 0.35f, 0.35f, 0.08f)
                : target.GetColor("_BaseColor");
            if (!exteriorGlass && !decal)
            {
                // The physical HUD combiner glass ("...hud_front") and the emissive
                // HUD display ("HUD") must read as nearly clear, not a bright
                // semi-opaque pane that blocks the forward view.
                bool hudGlass = materialName.IndexOf("HUD", StringComparison.OrdinalIgnoreCase) >= 0;
                tint.a = hudGlass ? 0.02f : 0.28f;
                if (hudGlass)
                {
                    tint.r = 0.45f;
                    tint.g = 0.45f;
                    tint.b = 0.45f;
                }
            }
            target.SetColor("_BaseColor", tint);
            target.SetColor("_Color", tint);
            if (exteriorGlass)
            {
                // The source canopy was authored as fully metallic glass, which
                // mirrors the blue sky and makes the whole canopy read as a blue
                // solid. Keep the windows optically neutral and nearly clear.
                target.SetTexture("_BaseMap", null);
                target.SetTexture("_MainTex", null);
                target.SetTexture("_BumpMap", null);
                target.SetTexture("_MetallicGlossMap", null);
                target.SetTexture("_OcclusionMap", null);
                target.SetTexture("_EmissionMap", null);
                target.DisableKeyword("_NORMALMAP");
                target.DisableKeyword("_METALLICSPECGLOSSMAP");
                target.DisableKeyword("_OCCLUSIONMAP");
                target.DisableKeyword("_EMISSION");
                target.SetFloat("_Metallic", 0f);
                target.SetFloat("_Smoothness", 0.35f);
                target.SetFloat("_EnvironmentReflections", 0f);
                target.SetColor("_EmissionColor", Color.black);
            }
            target.SetFloat("_Surface", 1f);
            target.SetFloat("_Blend", 0f);
            target.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            target.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            target.SetFloat("_ZWrite", 0f);
            target.SetOverrideTag("RenderType", "Transparent");
            EnableLocalKeyword(target, "_SURFACE_TYPE_TRANSPARENT");
            target.renderQueue = (int)RenderQueue.Transparent;
            if (decal)
            {
                // Cockpit placards: straight alpha, so emission and specular add no light where
                // the sheet is empty (URP turns "preserve specular" into premultiplied), and a
                // matte finish without sky reflections.
                if (target.HasProperty("_BlendModePreserveSpecular"))
                    target.SetFloat("_BlendModePreserveSpecular", 0f);
                if (target.HasProperty("_SrcBlendAlpha"))
                    target.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
                if (target.HasProperty("_DstBlendAlpha"))
                    target.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
                target.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                target.DisableKeyword("_ALPHAMODULATE_ON");
                target.SetFloat("_Smoothness", 0.15f);
                if (target.HasProperty("_EnvironmentReflections"))
                    target.SetFloat("_EnvironmentReflections", 0f);
                if (target.HasProperty("_SpecularHighlights"))
                    target.SetFloat("_SpecularHighlights", 0f);
                EnableLocalKeyword(target, "_ENVIRONMENTREFLECTIONS_OFF");
                EnableLocalKeyword(target, "_SPECULARHIGHLIGHTS_OFF");
            }
        }
        else if (cutout)
        {
            target.SetFloat("_AlphaClip", 1f);
            target.SetFloat("_Cutoff", 0.2f);
            target.SetOverrideTag("RenderType", "TransparentCutout");
            EnableLocalKeyword(target, "_ALPHATEST_ON");
            target.renderQueue = (int)RenderQueue.AlphaTest;
        }
    }

    private static string SafeName(string value)
    {
        string result = new string(value.Select(character =>
            char.IsLetterOrDigit(character) || character == '-' || character == '_' ? character : '_').ToArray()).Trim('_');
        return string.IsNullOrEmpty(result) ? "Material" : result;
    }
    private static Component ConfigurePhysics(GameObject root, GameObject visual, Component aircraft, Rigidbody rigidbody,
        Material gearDustMaterial, TireAudioProfile tireAudioProfile)
    {
        rigidbody.mass = 1f;
        rigidbody.drag = 0f;
        rigidbody.angularDrag = 0.025f;
        rigidbody.interpolation = RigidbodyInterpolation.Interpolate;
        rigidbody.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        rigidbody.automaticCenterOfMass = true;
        rigidbody.ResetCenterOfMass();
        rigidbody.ResetInertiaTensor();

        // The model contains one continuous center body and two authored whole-wing
        // islands. Preserve every established mass/lift/drag total and let the existing
        // CG/static-margin solvers position their result on that real three-part graph.
        Component central = ConfigureAeroPart(root, CentralAirframeMass,
            CentralBodyLiftArea + NoseLiftArea + RearBodyLiftArea, 0.78f,
            0, aircraft, rigidbody, Locator(visual, "LOC_CenterOfMass"), null, 0f);
        AddDirectBoxCollider(central, new Vector3(0f, 0.08f, 0.4f),
            new Vector3(3.4f, 1.05f, 10.2f));
        AddDirectBoxCollider(central, new Vector3(0f, 0.02f, 5.5f),
            new Vector3(2.2f, 0.78f, 4.1f));
        AddDirectBoxCollider(central, new Vector3(0f, 0.16f, -4.55f),
            new Vector3(2.8f, 0.7f, 1.5f));

        // This is the area/mass-weighted centroid of the prior three wing nodes.
        // Consolidation therefore preserves each whole wing's first moment exactly.
        Component leftWing = AddPart(central.transform, "F117_Wing_Left",
            new Vector3(-3.4160013f, -0.02f, -2.087698f), 785f,
            MainWingLiftArea, 0.08f, 0, aircraft, rigidbody, central, 360000f);
        Component rightWing = AddPart(central.transform, "F117_Wing_Right",
            new Vector3(3.4160013f, -0.02f, -2.087698f), 785f,
            MainWingLiftArea, 0.08f, 0, aircraft, rigidbody, central, 360000f);

        BindFixedLiftAxis(central, visual.transform);
        BindFixedLiftAxis(leftWing, visual.transform);
        BindFixedLiftAxis(rightWing, visual.transform);
        Component[] fixedLiftParts = { central, leftWing, rightWing };

        BindAuthoredDamageSections(visual, central, leftWing, rightWing);

        Vector3[] elevonHingeAxes = CalculateMirroredElevonHingeAxes(visual);
        AddControlSurface(visual, "F117_Elevon_L_Inner", 40f, InnerElevonArea,
            -ElevonPitchTravel, -ElevonRollTravel, 0f, aircraft, rigidbody, leftWing, false,
            InnerElevonLeftNeutralCorrection, elevonHingeAxes[0]);
        AddControlSurface(visual, "F117_Elevon_R_Inner", 40f, InnerElevonArea,
            -ElevonPitchTravel, ElevonRollTravel, 0f, aircraft, rigidbody, rightWing, false,
            InnerElevonRightNeutralCorrection, elevonHingeAxes[1]);
        AddControlSurface(visual, "F117_Elevon_L_Outer", 40f, OuterElevonArea,
            -ElevonPitchTravel, -ElevonRollTravel, 0f, aircraft, rigidbody, leftWing, false, 0f,
            elevonHingeAxes[0]);
        AddControlSurface(visual, "F117_Elevon_R_Outer", 40f, OuterElevonArea,
            -ElevonPitchTravel, ElevonRollTravel, 0f, aircraft, rigidbody, rightWing, false, 0f,
            elevonHingeAxes[1]);
        SymmetrizeElevonForcePoints(root, visual);

        AddControlSurface(visual, "F117_Rudder_L", 25f, FullVerticalTailArea,
            0f, 0f, RudderYawTravel, aircraft, rigidbody, central, true, 0f, PublishedRudderAxisLeft);
        AddControlSurface(visual, "F117_Rudder_R", 25f, FullVerticalTailArea,
            0f, 0f, RudderYawTravel, aircraft, rigidbody, central, true, 0f, PublishedRudderAxisRight);

        ConfigureEngines(central.transform, visual, aircraft, rigidbody, central);
        ConfigureLandingGear(visual, aircraft, central, gearDustMaterial, tireAudioProfile);
        float dryCenterOfMassZ = BalanceDryCenterOfMass(root, visual, central);
        BalancePitchStaticMargin(root, visual, dryCenterOfMassZ, fixedLiftParts);
        RequireDirectAeroPartColliders(root);
        return central;
    }

    private static float BalanceDryCenterOfMass(GameObject root, GameObject visual, Component centralPart)
    {
        Transform leftContact = Locator(visual, "LOC_Gear_Left_Contact");
        Transform rightContact = Locator(visual, "LOC_Gear_Right_Contact");
        float mainContactZ = (visual.transform.InverseTransformPoint(leftContact.position).z +
                              visual.transform.InverseTransformPoint(rightContact.position).z) * 0.5f;
        float targetCenterZ = mainContactZ + DryCenterOfMassAheadOfMainGear;

        float totalMass = 0f;
        float otherMomentZ = 0f;
        float centralMass = 0f;
        Transform centralMassPoint = null;
        foreach (Component part in root.GetComponentsInChildren<Component>(true)
                     .Where(component => component != null && component.GetType().Name == "AeroPart"))
        {
            SerializedObject data = new SerializedObject(part);
            float partMass = data.FindProperty("mass").floatValue;
            // The installed jammer pod's mass sits on the central part's mass point, so the
            // balance is solved for the aircraft as delivered (pod in, 10,250 / 13,380 kg).
            if (part == centralPart)
                partMass += JammerPodMass;
            Transform massPoint = data.FindProperty("centerOfMass").objectReferenceValue as Transform;
            if (massPoint == null)
                throw new InvalidOperationException(part.name + " has no centerOfMass transform.");
            totalMass += partMass;
            if (part == centralPart)
            {
                centralMass = partMass;
                centralMassPoint = massPoint;
            }
            else
            {
                otherMomentZ += visual.transform.InverseTransformPoint(massPoint.position).z * partMass;
            }
        }

        if (centralMassPoint == null || centralMass <= 0f || totalMass <= centralMass)
            throw new InvalidOperationException("Cannot balance the F-117 dry center of mass.");

        float centralPointZ = (targetCenterZ * totalMass - otherMomentZ) / centralMass;
        Vector3 centralPointLocal = visual.transform.InverseTransformPoint(centralMassPoint.position);
        centralPointLocal.z = centralPointZ;
        centralMassPoint.position = visual.transform.TransformPoint(centralPointLocal);
        return targetCenterZ;
    }

    private static void BalancePitchStaticMargin(GameObject root, GameObject visual, float dryCenterOfMassZ,
        Component[] fixedLiftParts)
    {
        Component[] pitchControlParts = FindComponents(root, "ControlSurface")
            .Where(control =>
            {
                SerializedObject controlData = new SerializedObject(control);
                return Mathf.Abs(controlData.FindProperty("pitchRange").floatValue) > 0.001f;
            })
            .Select(control => control.GetComponent("AeroPart"))
            .Where(part => part != null)
            .ToArray();

        float fixedArea = 0f;
        float totalArea = 0f;
        float liftMomentZ = 0f;
        foreach (Component part in fixedLiftParts.Concat(pitchControlParts))
        {
            SerializedObject data = new SerializedObject(part);
            float wingArea = data.FindProperty("wingArea").floatValue;
            Transform liftNormal = data.FindProperty("liftNormal").objectReferenceValue as Transform;
            SerializedProperty centerProperty = data.FindProperty("centerOfLift");
            if (wingArea <= 0f || liftNormal == null || centerProperty == null)
                throw new InvalidOperationException(part.name + " cannot contribute to pitch-balance calculation.");
            Vector3 forcePoint = liftNormal.TransformPoint(centerProperty.vector3Value);
            float forcePointZ = visual.transform.InverseTransformPoint(forcePoint).z;
            totalArea += wingArea;
            liftMomentZ += forcePointZ * wingArea;
            if (fixedLiftParts.Contains(part))
                fixedArea += wingArea;
        }

        if (fixedArea <= 0f || totalArea <= fixedArea)
            throw new InvalidOperationException("Cannot balance the F-117 horizontal lift distribution.");

        float targetLiftCenterZ = dryCenterOfMassZ - TargetPitchStaticMargin;
        float forwardCorrection = (targetLiftCenterZ * totalArea - liftMomentZ) / fixedArea;
        foreach (Component part in fixedLiftParts)
        {
            SerializedObject data = new SerializedObject(part);
            Transform liftNormal = data.FindProperty("liftNormal").objectReferenceValue as Transform;
            SerializedProperty centerProperty = data.FindProperty("centerOfLift");
            Vector3 worldPoint = liftNormal.TransformPoint(centerProperty.vector3Value) +
                                 visual.transform.forward * forwardCorrection;
            centerProperty.vector3Value = liftNormal.InverseTransformPoint(worldPoint);
            data.ApplyModifiedPropertiesWithoutUndo();
        }

        Debug.Log("F-117 neutral horizontal lift centre balanced " +
                  TargetPitchStaticMargin.ToString("0.00") + " m behind dry CG; fixed lift shifted " +
                  forwardCorrection.ToString("0.000") + " m forward from its authored part origins.");
    }

    private static void RequireDirectAeroPartColliders(GameObject visual)
    {
        foreach (Component part in visual.GetComponentsInChildren<Component>(true))
        {
            if (part == null || part.GetType().Name != "AeroPart")
                continue;
            Collider collider = part.GetComponent<Collider>();
            if (collider == null || collider.gameObject != part.gameObject)
                throw new InvalidOperationException(part.name +
                    " has no directly owned collider for native projectile/explosion damage routing.");
        }
    }

    private static Component AddPart(Transform parent, string name, Vector3 localPosition, float mass,
        float wingArea, float dragArea, int airfoil, Component aircraft, Rigidbody rigidbody,
        Component connectedPart, float breakStrength)
    {
        GameObject gameObject = Child(parent, name, localPosition);
        return ConfigureAeroPart(gameObject, mass, wingArea, dragArea, airfoil, aircraft, rigidbody,
            gameObject.transform, connectedPart, breakStrength);
    }

    private static Component ConfigureAeroPart(GameObject gameObject, float mass, float wingArea,
        float dragArea, int airfoil, Component aircraft, Rigidbody rigidbody,
        Transform centerOfMass, Component connectedPart, float breakStrength)
    {
         // Native aircraft leave fixed liftNormal unset; AeroPart.Awake then binds
         // it to the part transform. Keep explicit lift pivots only for controls.
         Transform liftNormal = null;
        Component part = AddRuntimeComponent(gameObject, "AeroPart");
        SerializedObject data = new SerializedObject(part);
        // Aircraft AeroParts are not instant-kill components in the stock damage graph.
        // Engine failure and pilot/system damage already provide the normal kill paths.
        Set(data, "criticalPart", false);
        Set(data, "parentUnit", aircraft);
        Set(data, "mass", mass);
        Set(data, "rb", rigidbody);
        Set(data, "centerOfMass", centerOfMass);
        // UnitPart.Awake resets every part to 100 HP. Durability is therefore authored
        // through ArmorProperties, as on stock aircraft, rather than ineffective HP values.
        Set(data, "hitPoints", 100f);
        Set(data, "structuralThreshold", -25f);
        Set(data, "integrityThreshold", float.MinValue);
        SerializedProperty armor = Require(data, "armorProperties");
        // Exact common FastBomber1 structural profile. The F-117 uses 11 coherent
        // AeroParts versus a stock jet's 35, so this restores stock-scale survivability without
        // inventing extra hit points or making the aircraft unusually armored.
        Set(armor, "pierceArmor", 20f);
        Set(armor, "blastArmor", 60f);
        Set(armor, "fireArmor", 0f);
        Set(armor, "pierceTolerance", 5f);
        Set(armor, "blastTolerance", 6f);
        Set(armor, "fireTolerance", 1f);
        Set(armor, "overpressureLimit", 5f);
        Set(data, "hitSound", null);
        Size(data, "damageEffects", 0);
        Size(data, "disintegrationEffects", 0);
        Size(data, "disintegrateObjects", 0);
        SerializedProperty joints = Require(data, "joints");
        joints.arraySize = connectedPart == null ? 0 : 1;
        if (connectedPart != null)
        {
            SerializedProperty joint = joints.GetArrayElementAtIndex(0);
            Set(joint, "connectedPart", connectedPart);
            Set(joint, "tensor", null);
            Set(joint, "solverIterations", 8);
            Set(joint, "breakForce", breakStrength);
            Set(joint, "breakTorque", breakStrength);
            Set(joint, "anchor", null);
            Set(joint, "breakSound", null);
            Set(joint, "joint", null);
        }
        Set(data, "wingArea", wingArea);
        Set(data, "dragArea", dragArea);
         Set(data, "liftNormal", liftNormal);
        Set(data, "connectedAnchor", null);
        Set(data, "centerOfLift", Vector3.zero);
        Set(data, "buoyancy", 2f);
         // Use the actual lift-transform orientation rather than artificially rotating
         // the airflow toward the fuselage.
         Set(data, "airflowChanneling", 0f);
        Set(data, "airfoil", airfoil);
        data.ApplyModifiedPropertiesWithoutUndo();
        return part;
    }

    private static void BindFixedLiftAxis(Component part, Transform aircraftRoot)
    {
        Transform liftAxis = Child(part.transform, "F117_FixedLiftAxis", Vector3.zero).transform;
        // Working Shrike and FS-41 fixed lifting surfaces are aircraft-aligned.
        liftAxis.rotation = aircraftRoot.rotation;
        SerializedObject partData = new SerializedObject(part);
        Set(partData, "liftNormal", liftAxis);
        Set(partData, "centerOfLift", Vector3.zero);
        partData.ApplyModifiedPropertiesWithoutUndo();
    }

    private static BoxCollider AddDirectBoxCollider(Component part, Vector3 center, Vector3 size)
    {
        BoxCollider collider = part.gameObject.AddComponent<BoxCollider>();
        collider.center = center;
        collider.size = size;
        return collider;
    }

    private static void BindAuthoredDamageSections(GameObject visual, Component central,
        Component leftWing, Component rightWing)
    {
        Renderer centralRenderer = RequireAuthoredDamageRenderer(visual,
            "F117_Exterior_Mesh", 15);
        Renderer leftRenderer = RequireAuthoredDamageRenderer(visual,
            "F117_Exterior_LeftWing_Mesh", 7);
        Renderer rightRenderer = RequireAuthoredDamageRenderer(visual,
            "F117_Exterior_RightWing_Mesh", 8);

        // The source model owns these three real geometric islands. Reparent only
        // the two wings, preserving their authored world pose, so detachment follows
        // the measured root contours instead of a generated plane cut.
        leftRenderer.transform.SetParent(leftWing.transform, true);
        rightRenderer.transform.SetParent(rightWing.transform, true);

        ConfigureDamageRenderers(central, new[] { centralRenderer });
        ConfigureDamageRenderers(leftWing, new[] { leftRenderer });
        ConfigureDamageRenderers(rightWing, new[] { rightRenderer });
        AddDirectPlanformDamageCollider(leftWing, new[] { leftRenderer });
        AddDirectPlanformDamageCollider(rightWing, new[] { rightRenderer });
    }

    private static void BindParadeFlagDamageRenderers(GameObject root, Component central)
    {
        if (root == null || central == null)
            throw new InvalidOperationException("Farewell Flag damage ownership requires the F-117 root and central AeroPart.");

        Renderer BaseRenderer(string name)
        {
            Renderer renderer = RequireUniqueNamedComponent<Renderer>(root, name);
            if (!renderer.sharedMaterials.Any(material => material != null &&
                    UsesAircraftSkin(material.name)))
                throw new InvalidOperationException(name +
                    " must retain an AircraftSkin exterior material for native damage blending.");
            return renderer;
        }

        Renderer OverlayRenderer(string sourceName)
        {
            Renderer renderer = RequireUniqueNamedComponent<Renderer>(root,
                ParadeFlagOverlayPrefix + sourceName);
            if (renderer.sharedMaterials.Length != 1 || renderer.sharedMaterial == null ||
                !string.Equals(renderer.sharedMaterial.name, ParadeFlagMaterialName,
                    StringComparison.Ordinal))
                throw new InvalidOperationException(renderer.name +
                    " must retain the single native Farewell Flag material.");
            return renderer;
        }

        Component Owner(string name)
        {
            Transform ownerTransform = RequireUniqueNamedComponent<Transform>(root, name);
            Component owner = ownerTransform.GetComponent("AeroPart");
            if (owner == null)
                throw new InvalidOperationException(name + " has no AeroPart damage owner.");
            return owner;
        }

        AppendDamageRenderers(central, new[]
        {
            BaseRenderer("F117_BayDoor_Left_Mesh"),
            BaseRenderer("F117_BayDoor_Right_Mesh"),
            BaseRenderer("F117_GearDoor_Nose_Mesh"),
            BaseRenderer("F117_GearDoor_Left_Outer_Mesh"),
            BaseRenderer("F117_GearDoor_Left_Inner_Mesh"),
            BaseRenderer("F117_GearDoor_Right_Outer_Mesh"),
            BaseRenderer("F117_GearDoor_Right_Inner_Mesh"),
            OverlayRenderer("F117_Exterior_Mesh"),
            OverlayRenderer("F117_BayDoor_Left_Mesh"),
            OverlayRenderer("F117_BayDoor_Right_Mesh"),
            OverlayRenderer("F117_GearDoor_Nose_Mesh"),
            OverlayRenderer("F117_GearDoor_Left_Outer_Mesh"),
            OverlayRenderer("F117_GearDoor_Left_Inner_Mesh"),
            OverlayRenderer("F117_GearDoor_Right_Outer_Mesh"),
            OverlayRenderer("F117_GearDoor_Right_Inner_Mesh")
        });
        // The game writes the livery and the hit points only to slot 0 of the renderers a part
        // lists (UnitPart.SetLivery / ApplyDamage), and plugin 0.8.0 expects every F117_Skin
        // renderer to be listed. The canopy frame and the two drag-chute doors carry F117_Skin in
        // slot 0 and sit on the fuselage, so the central body lists them too. The ejected canopy is
        // destroyed 10 s after ejection (Canopy.EjectionSequence). ApplyDamage skips null entries;
        // UnitPart.SetLivery does not, so a livery applied after that (LiveryBehaviour.Load) would
        // throw - the game only loads liveries at spawn or on a livery change. DisableMaterialCleanup
        // (also unguarded) is called only by EscapeCapsule, which the F-117 does not have.
        AppendDamageRenderers(central, new[]
        {
            BaseRenderer(CanopyFrameName),
            BaseRenderer("F117_ChuteDoor_Left_Mesh"),
            BaseRenderer("F117_ChuteDoor_Right_Mesh")
        });
        AppendDamageRenderers(Owner("F117_Wing_Left"), new[]
        {
            OverlayRenderer("F117_Exterior_LeftWing_Mesh")
        });
        AppendDamageRenderers(Owner("F117_Wing_Right"), new[]
        {
            OverlayRenderer("F117_Exterior_RightWing_Mesh")
        });

        string[] controlOwners =
        {
            "F117_Elevon_L_Inner", "F117_Elevon_L_Outer",
            "F117_Elevon_R_Inner", "F117_Elevon_R_Outer"
        };
        foreach (string ownerName in controlOwners)
            AppendDamageRenderers(Owner(ownerName), new[]
            {
                OverlayRenderer(ownerName + "_Mesh")
            });
    }

    private static T RequireUniqueNamedComponent<T>(GameObject root, string name)
        where T : Component
    {
        T[] matches = root.GetComponentsInChildren<T>(true)
            .Where(component => component != null &&
                string.Equals(component.transform.name, name, StringComparison.Ordinal))
            .ToArray();
        if (matches.Length != 1)
            throw new InvalidOperationException("Expected exactly one " + typeof(T).Name +
                " named " + name + "; found " + matches.Length + ".");
        return matches[0];
    }

    private static void AppendDamageRenderers(Component part, IEnumerable<Renderer> additions)
    {
        if (part == null)
            throw new InvalidOperationException("Cannot append damage renderers to a missing UnitPart.");
        Renderer[] appended = additions.Where(renderer => renderer != null).Distinct().ToArray();
        foreach (Renderer renderer in appended)
            if (renderer.transform != part.transform && !renderer.transform.IsChildOf(part.transform))
                throw new InvalidOperationException(renderer.name + " is not owned by " + part.name + ".");

        SerializedObject data = new SerializedObject(part);
        SerializedProperty damageMaterial = Require(data, "damageMaterial");
        SerializedProperty rendererArray = Require(damageMaterial, "renderers");
        var combined = new List<Renderer>();
        for (int index = 0; index < rendererArray.arraySize; index++)
        {
            Renderer renderer = rendererArray.GetArrayElementAtIndex(index).objectReferenceValue as Renderer;
            if (renderer != null && !combined.Contains(renderer))
                combined.Add(renderer);
        }
        foreach (Renderer renderer in appended)
            if (!combined.Contains(renderer))
                combined.Add(renderer);

        rendererArray.arraySize = combined.Count;
        for (int index = 0; index < combined.Count; index++)
            rendererArray.GetArrayElementAtIndex(index).objectReferenceValue = combined[index];
        data.ApplyModifiedPropertiesWithoutUndo();
    }

    private static Renderer RequireAuthoredDamageRenderer(GameObject visual, string objectName,
        int expectedStructuralTriangles)
    {
        Transform transform = FindDeep(visual.transform, objectName);
        MeshFilter filter = transform == null ? null : transform.GetComponent<MeshFilter>();
        Renderer renderer = transform == null ? null : transform.GetComponent<Renderer>();
        Mesh mesh = filter == null ? null : filter.sharedMesh;
        if (transform == null || filter == null || renderer == null || mesh == null)
            throw new InvalidOperationException(objectName +
                " is missing from the authored three-piece exterior.");

        Material[] materials = renderer.sharedMaterials;
        if (materials.Length != mesh.subMeshCount)
            throw new InvalidOperationException(objectName +
                " has a renderer/material count that does not match its authored submeshes.");
        int[] structureSlots = Enumerable.Range(0, materials.Length)
            .Where(index => materials[index] != null &&
                materials[index].name.IndexOf("AircraftStructure",
                    StringComparison.OrdinalIgnoreCase) >= 0)
            .ToArray();
        if (structureSlots.Length != 1)
            throw new InvalidOperationException(objectName +
                " must contain exactly one authored aircraft-structure material slot.");
        Material structureMaterial = materials[structureSlots[0]];
        if (!structureMaterial.HasProperty("_Cull") ||
            !structureMaterial.HasProperty("_Surface") ||
            !structureMaterial.HasProperty("_ZWrite") ||
            Mathf.Abs(structureMaterial.GetFloat("_Cull") - (float)CullMode.Back) > 0.001f ||
            Mathf.Abs(structureMaterial.GetFloat("_Surface")) > 0.001f ||
            Mathf.Abs(structureMaterial.GetFloat("_ZWrite") - 1f) > 0.001f)
            throw new InvalidOperationException(objectName +
                " aircraft structure must be opaque, depth-writing and back-face culled.");
        int structureTriangles = mesh.GetTriangles(structureSlots[0]).Length / 3;
        if (structureTriangles != expectedStructuralTriangles)
            throw new InvalidOperationException(objectName + " has " + structureTriangles +
                " structural root triangles; expected " + expectedStructuralTriangles + ".");
        return renderer;
    }

    private static void AddDirectPlanformDamageCollider(Component part, IEnumerable<Renderer> renderers)
    {
        var points = new List<Vector2>();
        float minY = float.PositiveInfinity;
        float maxY = float.NegativeInfinity;
        foreach (Renderer renderer in renderers.Where(value => value != null))
        {
            MeshFilter filter = renderer.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null)
                continue;
            Matrix4x4 toPart = part.transform.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
            foreach (Vector3 sourceVertex in filter.sharedMesh.vertices)
            {
                Vector3 vertex = toPart.MultiplyPoint3x4(sourceVertex);
                points.Add(new Vector2(vertex.x, vertex.z));
                minY = Mathf.Min(minY, vertex.y);
                maxY = Mathf.Max(maxY, vertex.y);
            }
        }
        List<Vector2> hull = ConvexHull(points);
        if (hull.Count < 3 || float.IsNaN(minY) || float.IsInfinity(minY) ||
            float.IsNaN(maxY) || float.IsInfinity(maxY))
            throw new InvalidOperationException(part.name + " cannot produce a planform damage collider.");

        Vector2 center = hull.Aggregate(Vector2.zero, (sum, point) => sum + point) / hull.Count;
        for (int index = 0; index < hull.Count; index++)
            hull[index] = center + (hull[index] - center) * 0.985f;
        float middleY = (minY + maxY) * 0.5f;
        float halfHeight = Mathf.Max((maxY - minY) * 0.485f, 0.09f);
        var vertices = new List<Vector3>(hull.Count * 2);
        foreach (Vector2 point in hull)
            vertices.Add(new Vector3(point.x, middleY - halfHeight, point.y));
        foreach (Vector2 point in hull)
            vertices.Add(new Vector3(point.x, middleY + halfHeight, point.y));
        var triangles = new List<int>();
        for (int index = 1; index < hull.Count - 1; index++)
        {
            triangles.Add(0);
            triangles.Add(index + 1);
            triangles.Add(index);
            triangles.Add(hull.Count);
            triangles.Add(hull.Count + index);
            triangles.Add(hull.Count + index + 1);
        }
        for (int index = 0; index < hull.Count; index++)
        {
            int next = (index + 1) % hull.Count;
            triangles.Add(index);
            triangles.Add(next);
            triangles.Add(hull.Count + next);
            triangles.Add(index);
            triangles.Add(hull.Count + next);
            triangles.Add(hull.Count + index);
        }

        string meshName = part.name + "_DamageCollider";
        var mesh = new Mesh { name = meshName, indexFormat = IndexFormat.UInt16 };
        mesh.SetVertices(vertices);
        mesh.SetTriangles(triangles, 0, true);
        mesh.RecalculateBounds();
        mesh.RecalculateNormals();
        Directory.CreateDirectory(DamageMeshRoot);
        string assetPath = DamageMeshRoot + "/" + meshName + ".asset";
        if (AssetDatabase.LoadAssetAtPath<Mesh>(assetPath) != null)
            AssetDatabase.DeleteAsset(assetPath);
        AssetDatabase.CreateAsset(mesh, assetPath);

        MeshCollider collider = part.gameObject.AddComponent<MeshCollider>();
        collider.sharedMesh = mesh;
        collider.convex = true;
        collider.cookingOptions = MeshColliderCookingOptions.CookForFasterSimulation |
            MeshColliderCookingOptions.EnableMeshCleaning |
            MeshColliderCookingOptions.WeldColocatedVertices |
            MeshColliderCookingOptions.UseFastMidphase;
    }

    private static List<Vector2> ConvexHull(IEnumerable<Vector2> source)
    {
        List<Vector2> sorted = source
            .OrderBy(point => point.x)
            .ThenBy(point => point.y)
            .ToList();
        var unique = new List<Vector2>();
        foreach (Vector2 point in sorted)
            if (unique.Count == 0 || (point - unique[unique.Count - 1]).sqrMagnitude > 0.00000001f)
                unique.Add(point);
        if (unique.Count <= 3)
            return unique;

        float Cross(Vector2 origin, Vector2 first, Vector2 second)
        {
            Vector2 a = first - origin;
            Vector2 b = second - origin;
            return a.x * b.y - a.y * b.x;
        }

        var lower = new List<Vector2>();
        foreach (Vector2 point in unique)
        {
            while (lower.Count >= 2 && Cross(lower[lower.Count - 2], lower[lower.Count - 1], point) <= 0.000001f)
                lower.RemoveAt(lower.Count - 1);
            lower.Add(point);
        }
        var upper = new List<Vector2>();
        for (int index = unique.Count - 1; index >= 0; index--)
        {
            Vector2 point = unique[index];
            while (upper.Count >= 2 && Cross(upper[upper.Count - 2], upper[upper.Count - 1], point) <= 0.000001f)
                upper.RemoveAt(upper.Count - 1);
            upper.Add(point);
        }
        lower.RemoveAt(lower.Count - 1);
        upper.RemoveAt(upper.Count - 1);
        lower.AddRange(upper);
        if (lower.Count > 64)
            lower = lower.Where((point, index) => index % Mathf.CeilToInt(lower.Count / 64f) == 0).ToList();
        return lower;
    }

    private static void ConfigureDamageRenderers(Component part, IEnumerable<Renderer> renderers)
    {
        Renderer[] owned = renderers.Where(renderer => renderer != null).Distinct().ToArray();
        if (owned.Length == 0)
            throw new InvalidOperationException(part.name + " has no owned damage renderers.");
        SerializedObject data = new SerializedObject(part);
        SerializedProperty damageMaterial = Require(data, "damageMaterial");
        Set(damageMaterial, "threshold", 50f);
        SerializedProperty rendererArray = Require(damageMaterial, "renderers");
        rendererArray.arraySize = owned.Length;
        for (int index = 0; index < owned.Length; index++)
            rendererArray.GetArrayElementAtIndex(index).objectReferenceValue = owned[index];
        Size(damageMaterial, "indices", 0);
        data.ApplyModifiedPropertiesWithoutUndo();
    }

    private static Vector3[] CalculateMirroredElevonHingeAxes(GameObject visual)
    {
        string[] leftNames = { "F117_Elevon_L_Inner", "F117_Elevon_L_Outer" };
        string[] rightNames = { "F117_Elevon_R_Inner", "F117_Elevon_R_Outer" };
        Vector3 sum = Vector3.zero;
        foreach (string name in leftNames)
        {
            Transform source = FindDeep(visual.transform, name);
            if (source == null)
                throw new InvalidOperationException("Missing production control surface " + name + ".");
            sum += visual.transform.InverseTransformDirection(source.right).normalized;
        }
        foreach (string name in rightNames)
        {
            Transform source = FindDeep(visual.transform, name);
            if (source == null)
                throw new InvalidOperationException("Missing production control surface " + name + ".");
            Vector3 axis = visual.transform.InverseTransformDirection(source.right).normalized;
            sum += new Vector3(axis.x, -axis.y, -axis.z);
        }
        Vector3 left = sum.normalized;
        if (left.sqrMagnitude < 0.99f)
            throw new InvalidOperationException("Cannot derive the F-117 canonical elevon hinge axis.");
        Vector3 right = new Vector3(left.x, -left.y, -left.z);
        return new[] { left, right };
    }

    private static void SymmetrizeElevonForcePoints(GameObject root, GameObject visual)
    {
        foreach (string section in new[] { "Inner", "Outer" })
        {
            Component left = FindDeep(root.transform, "F117_Elevon_L_" + section)?.GetComponent("AeroPart");
            Component right = FindDeep(root.transform, "F117_Elevon_R_" + section)?.GetComponent("AeroPart");
            if (left == null || right == null)
                throw new InvalidOperationException("Cannot symmetrize the F-117 " + section + " elevon force points.");

            SerializedObject leftData = new SerializedObject(left);
            SerializedObject rightData = new SerializedObject(right);
            Transform leftLift = leftData.FindProperty("liftNormal").objectReferenceValue as Transform;
            Transform rightLift = rightData.FindProperty("liftNormal").objectReferenceValue as Transform;
            Vector3 leftCenter = leftData.FindProperty("centerOfLift").vector3Value;
            Vector3 rightCenter = rightData.FindProperty("centerOfLift").vector3Value;
            Vector3 leftPoint = visual.transform.InverseTransformPoint(leftLift.TransformPoint(leftCenter));
            Vector3 rightPoint = visual.transform.InverseTransformPoint(rightLift.TransformPoint(rightCenter));
            float halfSpan = (Mathf.Abs(leftPoint.x) + Mathf.Abs(rightPoint.x)) * 0.5f;
            float height = (leftPoint.y + rightPoint.y) * 0.5f;
            float longitudinal = (leftPoint.z + rightPoint.z) * 0.5f;
            Vector3 leftTarget = visual.transform.TransformPoint(new Vector3(-halfSpan, height, longitudinal));
            Vector3 rightTarget = visual.transform.TransformPoint(new Vector3(halfSpan, height, longitudinal));
            leftData.FindProperty("centerOfLift").vector3Value = leftLift.InverseTransformPoint(leftTarget);
            rightData.FindProperty("centerOfLift").vector3Value = rightLift.InverseTransformPoint(rightTarget);
            leftData.ApplyModifiedPropertiesWithoutUndo();
            rightData.ApplyModifiedPropertiesWithoutUndo();
        }
    }

    private static void AddControlSurface(GameObject visual, string name, float mass, float area,
        float pitch, float roll, float yaw, Component aircraft, Rigidbody rigidbody,
        Component connectedPart, bool vertical, float neutralCorrection, Vector3? hingeAxisAircraft)
    {
        Transform transform = FindDeep(visual.transform, name);
        if (transform == null)
            throw new InvalidOperationException("Missing production control surface " + name + ".");

        // UnitPart.Awake only discovers an attachment through its parent or grandparent.
        // Keep every detachable aerodynamic child directly under the root AeroPart so
        // complex-physics startup cannot treat a control surface as another root body.
        // Match the native Shrike/FS-41 graph: the transform parent and serialized
        // FixedJoint target must be the same physical part. This also makes Unity's
        // enableCollision=false joint suppress contact at the control-surface seam.
        transform.SetParent(connectedPart.transform, true);

        // ControlSurface rotates visibleMesh every physics frame. Keep that visual
        // pivot below the AeroPart so only rendered geometry is animated.
        Transform visualPivot = Child(transform, name + "_VisualPivot", Vector3.zero).transform;
        // The game always animates visibleMesh around its local X axis (ControlSurface keeps the
        // servo's resting rotation). Every control node, rudders included, has its hinge line on
        // local X. The servo child's X is pinned to an explicit aircraft-space axis for all six
        // surfaces: the mirrored elevon axes and the rudder axes in PublishedRudderAxis. F117Hinges checks that
        // each servo X lies along the measured hinge line within 0.1 degree.
        if (hingeAxisAircraft.HasValue)
        {
            Vector3 desiredWorldAxis = visual.transform.TransformDirection(hingeAxisAircraft.Value).normalized;
            // Quaternion.FromToRotation intentionally snaps extremely small rotations to
            // identity. The imported outer-right hinge differs by only hundredths of a
            // degree, which is small enough to be snapped but large enough to leave a
            // speed-amplified asymmetric pitch moment. Construct the orthonormal frame
            // directly so the driven local-X axis is the canonical mirrored axis exactly.
            Vector3 preservedUp = Vector3.ProjectOnPlane(visualPivot.up, desiredWorldAxis).normalized;
            if (preservedUp.sqrMagnitude < 0.99f)
                preservedUp = Vector3.ProjectOnPlane(visual.transform.up, desiredWorldAxis).normalized;
            Vector3 forward = Vector3.Cross(desiredWorldAxis, preservedUp).normalized;
            preservedUp = Vector3.Cross(forward, desiredWorldAxis).normalized;
            visualPivot.rotation = Quaternion.LookRotation(forward, preservedUp);
        }
        Transform renderHost = visualPivot;
        if (!vertical && Mathf.Abs(neutralCorrection) > 0.001f)
            renderHost = Child(visualPivot, name + "_MeshCorrection", Vector3.zero).transform;
        Transform[] renderRoots = transform.Cast<Transform>()
            .Where(child => child != visualPivot && child.GetComponentInChildren<Renderer>(true) != null)
            .ToArray();
        foreach (Transform renderRoot in renderRoots)
            renderRoot.SetParent(renderHost, true);

        // The approved production mesh carries a small up-elevon bias on only the two
        // inner panels. Measurements from the matching Blender master show the exact
        // signed hinge corrections needed to match each already-correct outer panel.
        // Keep this cosmetic correction below the clean native servo pivot. Parenting
        // F117_LiftAxis under the corrected pivot made the 0.562-degree left/right
        // visual difference into a real aerodynamic bias and seeded an uncommanded
        // roll during rotation even with rollInput=0 and yawInput=0.
        if (!vertical && Mathf.Abs(neutralCorrection) > 0.001f)
            renderHost.localRotation = Quaternion.AngleAxis(neutralCorrection, Vector3.right);

        Renderer[] surfaceRenderers = visualPivot.GetComponentsInChildren<Renderer>(true);
        if (surfaceRenderers.Length == 0)
            throw new InvalidOperationException("Control surface " + name + " has no rendered geometry.");
        // Build the hitbox in the control surface's own hinge space. Using Renderer.bounds
        // here produced a world-axis AABB and then applied that already-expanded size in
        // the canted rudder frame a second time. The two tail boxes overlapped, violently
        // separated the sibling rigidbodies at spawn and pulled the rear body off with them.
        Bounds surfaceLocalBounds = CalculateRendererGeometryBounds(transform, surfaceRenderers);
        AddControlSurfaceCollider(transform, surfaceRenderers, surfaceLocalBounds, name);
        // AeroJob applies force at the rigidbody centre unless centerOfLift is non-zero.
        // Use the actual mesh centroid relative to the authored hinge. This gives every
        // elevon and rudder a physical aerodynamic moment arm instead of a magic tuning
        // torque, and remains correct if the approved mesh is rebuilt at the same pivots.
        // Visible servo stays on the imported hinge. Aero uses a separate aircraft-aligned
        // lift axis so Cross(vel, Right) is up (elevon) or sideways (rudder).
        // Make the aerodynamic axis a child of the native servo pivot. The control job
        // now moves the visible geometry and physical lift axis together at servoSpeed.
        Transform liftAxis = Child(visualPivot, "F117_LiftAxis", Vector3.zero).transform;
        Quaternion liftWorld = visual.transform.rotation;
        if (vertical)
            liftWorld *= Quaternion.FromToRotation(Vector3.right, Vector3.up);
        liftAxis.rotation = liftWorld;
        Vector3 surfaceWorldCenter = transform.TransformPoint(surfaceLocalBounds.center);
        Vector3 centerOfLift = Quaternion.Inverse(liftAxis.rotation) *
            (surfaceWorldCenter - liftAxis.position);

        Component part = ConfigureAeroPart(transform.gameObject, mass, area, 0.025f, 1, aircraft,
            rigidbody, transform, connectedPart, 120000f);
        ConfigureDamageRenderers(part, surfaceRenderers);
        Transform generatedLiftNormal = FindDeep(transform, name + "_LiftNormal");
        SerializedObject partData = new SerializedObject(part);
        // Match the native control-surface durability used by Shrike and FS-41.
        Set(partData, "hitPoints", 100f);
        Set(partData, "liftNormal", liftAxis);
        Set(partData, "centerOfLift", centerOfLift);
        partData.ApplyModifiedPropertiesWithoutUndo();
        if (generatedLiftNormal != null)
            UnityEngine.Object.DestroyImmediate(generatedLiftNormal.gameObject, true);

        Component control = AddRuntimeComponent(transform.gameObject, "ControlSurface");
        SerializedObject controlData = new SerializedObject(control);
        Set(controlData, "pitchRange", pitch);
        Set(controlData, "rollRange", roll);
        Set(controlData, "yawRange", yaw);
        Set(controlData, "brakeRange", 0f);
        Set(controlData, "attachedSurface", part);
        Set(controlData, "visibleMesh", visualPivot.gameObject);
        Set(controlData, "flap", false);
        Set(controlData, "servoSpeed", 55f);
        Set(controlData, "splitDrag", 0f);
        Set(controlData, "splitUpper", null);
        Set(controlData, "splitLower", null);
        Set(controlData, "maxSplit", 0f);
        Set(controlData, "yawSplitFactor", 0f);
        Set(controlData, "splitSound", null);
        Set(controlData, "splitVolumeMultiplier", 0f);
        Set(controlData, "maxVolumeSpeed", 315f);
        Set(controlData, "splitPitchMin", 0.5f);
        Set(controlData, "splitPitchMax", 2f);
        controlData.ApplyModifiedPropertiesWithoutUndo();
    }

    private static void AddControlSurfaceCollider(Transform root, Renderer[] renderers, Bounds geometryBounds, string name)
    {
        var vertices = new List<Vector3>();
        var triangles = new List<int>();
        foreach (Renderer renderer in renderers)
        {
            MeshFilter filter = renderer == null ? null : renderer.GetComponent<MeshFilter>();
            Mesh source = filter == null ? null : filter.sharedMesh;
            if (source == null)
                throw new InvalidOperationException("Control surface " + name + " has a renderer without a readable mesh.");

            int vertexOffset = vertices.Count;
            Matrix4x4 toRoot = root.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
            foreach (Vector3 vertex in source.vertices)
            {
                Vector3 local = toRoot.MultiplyPoint3x4(vertex);
                vertices.Add(geometryBounds.center +
                    (local - geometryBounds.center) * ControlSurfaceColliderInset);
            }

            int[] sourceTriangles = source.triangles;
            bool mirrored = toRoot.determinant < 0f;
            for (int index = 0; index < sourceTriangles.Length; index += 3)
            {
                int first = sourceTriangles[index] + vertexOffset;
                int second = sourceTriangles[index + 1] + vertexOffset;
                int third = sourceTriangles[index + 2] + vertexOffset;
                triangles.Add(first);
                triangles.Add(mirrored ? third : second);
                triangles.Add(mirrored ? second : third);
            }
        }

        if (vertices.Count == 0 || triangles.Count == 0)
            throw new InvalidOperationException("Control surface " + name + " produced an empty collision mesh.");
        if (vertices.Count > 255)
            throw new InvalidOperationException("Control surface " + name + " exceeds Unity's convex-collider vertex limit.");

        var collisionMesh = new Mesh
        {
            name = name + "_CollisionMesh",
            indexFormat = vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16
        };
        collisionMesh.SetVertices(vertices);
        collisionMesh.SetTriangles(triangles, 0, true);
        collisionMesh.RecalculateBounds();
        collisionMesh.RecalculateNormals();

        Directory.CreateDirectory(ControlColliderRoot);
        string assetPath = ControlColliderRoot + "/" + name + "_CollisionMesh.asset";
        if (AssetDatabase.LoadAssetAtPath<Mesh>(assetPath) != null)
            AssetDatabase.DeleteAsset(assetPath);
        AssetDatabase.CreateAsset(collisionMesh, assetPath);

        MeshCollider collider = root.gameObject.AddComponent<MeshCollider>();
        collider.sharedMesh = collisionMesh;
        collider.convex = true;
        collider.cookingOptions = MeshColliderCookingOptions.CookForFasterSimulation |
            MeshColliderCookingOptions.EnableMeshCleaning |
            MeshColliderCookingOptions.WeldColocatedVertices |
            MeshColliderCookingOptions.UseFastMidphase;
    }

    internal static Bounds CalculateRendererGeometryBounds(Transform root, IEnumerable<Renderer> renderers)
    {
        bool started = false;
        Bounds result = new Bounds(Vector3.zero, Vector3.zero);
        foreach (Renderer renderer in renderers)
        {
            if (renderer == null)
                continue;

            void EncapsulatePoint(Vector3 rendererLocalPoint)
            {
                Vector3 localPoint = root.InverseTransformPoint(renderer.transform.TransformPoint(rendererLocalPoint));
                if (!started)
                {
                    result = new Bounds(localPoint, Vector3.zero);
                    started = true;
                }
                else
                {
                    result.Encapsulate(localPoint);
                }
            }

            MeshFilter filter = renderer.GetComponent<MeshFilter>();
            if (filter != null && filter.sharedMesh != null)
            {
                foreach (Vector3 vertex in filter.sharedMesh.vertices)
                    EncapsulatePoint(vertex);
                continue;
            }

            if (renderer is SkinnedMeshRenderer skinned)
            {
                Bounds geometryBounds = skinned.localBounds;
                Vector3 min = geometryBounds.min;
                Vector3 max = geometryBounds.max;
                EncapsulatePoint(new Vector3(min.x, min.y, min.z));
                EncapsulatePoint(new Vector3(min.x, min.y, max.z));
                EncapsulatePoint(new Vector3(min.x, max.y, min.z));
                EncapsulatePoint(new Vector3(min.x, max.y, max.z));
                EncapsulatePoint(new Vector3(max.x, min.y, min.z));
                EncapsulatePoint(new Vector3(max.x, min.y, max.z));
                EncapsulatePoint(new Vector3(max.x, max.y, min.z));
                EncapsulatePoint(new Vector3(max.x, max.y, max.z));
                continue;
            }

            throw new InvalidOperationException(
                "Cannot author a local collider for renderer " + renderer.name + " without mesh geometry.");
        }

        if (!started)
            throw new InvalidOperationException("Cannot author a control-surface collider without rendered geometry.");
        return result;
    }
    private static void ConfigureEngines(Transform physicsRoot, GameObject visual, Component aircraft,
        Rigidbody rigidbody, Component connectedPart)
    {
        ConfigureEngine("Left", Locator(visual, "LOC_Engine_Left"));
        ConfigureEngine("Right", Locator(visual, "LOC_Engine_Right"));

        void ConfigureEngine(string side, Transform locator)
        {
            Vector3 localPosition = physicsRoot.InverseTransformPoint(locator.position);
            Component part = AddPart(physicsRoot, "F117_Engine_" + side, localPosition,
                675f, 0f, 0.05f, -1, aircraft, rigidbody, connectedPart, 300000f);
            BoxCollider engineDamageCollider = part.gameObject.AddComponent<BoxCollider>();
            engineDamageCollider.center = EngineDamageColliderCenter;
            engineDamageCollider.size = EngineDamageColliderSize;
            Component engine = AddRuntimeComponent(part.gameObject, "Turbojet");
            Component nozzle = AddRuntimeComponent(part.gameObject, "JetNozzle");

            SerializedObject nozzleData = new SerializedObject(nozzle);
            Set(nozzleData, "part", part);
            Set(nozzleData, "turbojet", engine);
            Set(nozzleData, "engine", null);
            Set(nozzleData, "failureEffect", null);
            Set(nozzleData, "thrustTransform", part.transform);
            Set(nozzleData, "thrustProportion", 1f);
            Set(nozzleData, "pitchThrust", 0f);
            Set(nozzleData, "rollThrust", 0f);
            Set(nozzleData, "thrustAudioVolume", 0.58f);
            Set(nozzleData, "IRMin", 0.5f);
            Set(nozzleData, "IRMax", 2.2f);
            Set(nozzleData, "glow", null);
            Size(nozzleData, "vectorTransforms", 0);
            Size(nozzleData, "afterburners", 0);
            nozzleData.ApplyModifiedPropertiesWithoutUndo();

            SerializedObject data = new SerializedObject(engine);
            Set(data, "maxThrust", 47150f);
            Set(data, "damageFactor", 1f);
            Set(data, "engineFire", false);
            Set(data, "thrustVectoring", Vector3.zero);
            Set(data, "thrustVectoringGain", Vector3.zero);
            Set(data, "throttleRemap", new Vector2(0f, 1f));
            Set(data, "thrustVectoringMaxAirspeed", 0f);
            Set(data, "minDensity", 0.15f);
            Set(data, "splitThrustFactor", 0f);
            SetCurve(data, "altitudeThrust", new AnimationCurve(
                new Keyframe(0f, 1f), new Keyframe(13716f, 0.56f), new Keyframe(18000f, 0.32f)));
            SetObjectArray(data, "nozzles", new UnityEngine.Object[] { nozzle });
            Size(data, "vectoringTransforms", 0);
            Set(data, "minRPM", 900f);
            Set(data, "maxRPM", 2900f);
            Set(data, "maxSpeed", 255f);
            Set(data, "spoolRate", 1150f);
            Set(data, "startupRate", 180f);
            Set(data, "fuelConsumptionMin", 0.12f);
            Set(data, "fuelConsumptionMax", 0.68f);
            Set(data, "damageThreshold", 55f);
            SetObjectArray(data, "criticalParts", new UnityEngine.Object[] { part });
            SetString(data, "failureMessage", side.ToUpperInvariant() + " ENGINE FIRE");
            Set(data, "failureMessageAudio", null);
            data.ApplyModifiedPropertiesWithoutUndo();
        }
    }
    private static void ConfigureLandingGear(GameObject visual, Component aircraft, Component attachedPart,
        Material gearDustMaterial, TireAudioProfile tireAudioProfile)
    {
        F117Hinges.HingeSet hinges = F117Hinges.Load();
        ConfigureGear("Nose", 100f, true, false);
        ConfigureGear("Left", 150f, false, true);
        ConfigureGear("Right", 150f, false, true);

        // Hinged model: LandingGear.gearHinge IS the model's leg node F117_Gear_<Side> (identity
        // under its static F117_Gear_<Side>_Mount at gear down, local X on the fold line). The build
        // adds no hinge frame of its own. The LandingGear object F117_Gear_<Side>_Sprung is a child
        // of that node, aircraft-aligned. LandingGear.unsprung is the model's own
        // F117_Gear_<Side>_Slider; bumpStop, castPoint and the axle are placed from it by
        // F117Hinges.CreateSuspensionFrames (see there for the wheel radius). Braces, doors, the nose
        // strut twist, the wheels, the Slider and the torque-link IK are bound later by F117Hinges.Apply.
        void ConfigureGear(string side, float gearMass, bool steering, bool braked)
        {
            string legName = "F117_Gear_" + side;
            Transform leg = FindDeep(visual.transform, legName);
            if (leg == null)
                throw new InvalidOperationException("Missing production landing gear node " + legName + ".");
            if (!hinges.ByName.TryGetValue(legName, out F117Hinges.HingePart legPart) || legPart.role != "leg")
                throw new InvalidOperationException(F117Hinges.HingesPath + " lists no leg " + legName + ".");
            GameObject sprung = Child(leg, "F117_Gear_" + side + "_Sprung", Vector3.zero);
            // LandingGear derives signed ground speed from transform.forward: keep the physics
            // frame aircraft-forward whatever the leg node's own frame is.
            sprung.transform.SetPositionAndRotation(leg.position, visual.transform.rotation);

            float suspensionTravel = side == "Nose" ? NoseSuspensionTravel : MainSuspensionTravel;
            F117Hinges.SuspensionFrames frames = F117Hinges.CreateSuspensionFrames(
                hinges, side, visual.transform, sprung.transform, suspensionTravel);
            float wheelRadius = frames.WheelRadius;
            GameObject unsprung = frames.Unsprung.gameObject;
            GameObject bumpStop = frames.BumpStop;
            Transform castPoint = frames.CastPoint;
            Transform axle = frames.Axle;
            // Holds the tyre audio and the dust system; it rides with the Slider and steers with it.
            Transform wheelProxy = Child(axle, "WheelProxy", Vector3.zero).transform;
            AudioSource rollingAudio = CreateTireAudio(wheelProxy.gameObject);
            AudioSource skidAudio = CreateTireAudio(wheelProxy.gameObject);
            ParticleSystem dust = wheelProxy.gameObject.AddComponent<ParticleSystem>();
            ParticleSystem.MainModule dustMain = dust.main;
            dustMain.playOnAwake = false;
            dustMain.loop = true;
            dustMain.maxParticles = 0;
            dustMain.startLifetime = 0f;
            dustMain.startSpeed = 0f;
            dustMain.startSize = 0f;
            ParticleSystem.EmissionModule dustEmission = dust.emission;
            dustEmission.enabled = false;
            dust.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            ParticleSystemRenderer dustRenderer = dust.GetComponent<ParticleSystemRenderer>();
            if (dustRenderer != null)
            {
                dustRenderer.sharedMaterial = gearDustMaterial;
                dustRenderer.enabled = false;
                dustRenderer.forceRenderingOff = true;
            }
            BoxCollider gearCollider = sprung.AddComponent<BoxCollider>();
            gearCollider.center = sprung.transform.InverseTransformPoint(axle.position);
            gearCollider.size = new Vector3(wheelRadius * 1.2f, wheelRadius * 2f, wheelRadius * 1.2f);
            gearCollider.enabled = false;

            Component gear = AddRuntimeComponent(sprung, "LandingGear");
            SerializedObject data = new SerializedObject(gear);
            Set(data, "attachedPart", attachedPart);
            Set(data, "extendedDrag", side == "Nose" ? 0.75f : 1.1f);
            Set(data, "bumpStop", bumpStop);
            Set(data, "unsprung", unsprung);
            Set(data, "suspensionTravel", suspensionTravel);
            Set(data, "springRate", side == "Nose" ? NoseGearSpringRate : MainGearSpringRate);
            Set(data, "dampingRate", side == "Nose" ? NoseGearDampingRate : MainGearDampingRate);
            Set(data, "castPoint", castPoint);
            Set(data, "wheelRadius", wheelRadius);
            SetObjectArray(data, "wheels", new UnityEngine.Object[] { wheelProxy });
            Set(data, "axle", axle);
            Set(data, "frictionCoef", side == "Nose" ? 0.82f : 0.88f);
            Set(data, "contactArea", side == "Nose" ? NoseGearContactArea : 0.045f);
            Set(data, "response", side == "Nose" ? NoseTireResponse : MainTireResponse);
            Set(data, "rollingResistance", TireRollingResistance);
            Set(data, "aircraft", aircraft);
            Set(data, "tireNoiseSound", rollingAudio);
            Set(data, "tireSkidSound", skidAudio);
            // The wheel and axle frames are aircraft-forward, so the native slip
            // calculation is valid and can retain its stock audio response.
            Set(data, "skidVolumeFloor", -0.4f);
            Set(data, "skidPitchMult", 1f);
            // The probe keeps the full 0.60 m; the break point is set by the visible geometry
            // (see NoseMaxCompression / MainMaxCompression).
            Set(data, "maxCompression", side == "Nose" ? NoseMaxCompression : MainMaxCompression);
            Set(data, "mass", gearMass);
            Set(data, "gearCollider", gearCollider);
            Set(data, "breakSound", null);
            Set(data, "foldSound", null);
            Set(data, "foldVolume", 0.3f);
            Set(data, "latchSound", null);
            Set(data, "latchVolume", 0.3f);
            // The leg node itself; fold about its local X by the measured angle (negative folds are
            // stock use). No translation during the fold: the model's leg turns about a fixed line.
            Set(data, "gearHinge", leg);
            Set(data, "hingeFoldMotion", Vector3.zero);
            Set(data, "foldDegrees", legPart.closedAngle);
            Set(data, "foldSpeed", 28f);
            // No strut twist here: null makes LandingGear use the Slider itself with angle 0
            // (Awake, LandingGear.cs:269). The nose twist node F117_Gear_Nose_Strut and its -180 are
            // written by F117Hinges.Apply from the hinge file.
            Require(data, "strutRotationTransform").objectReferenceValue = null;
            Set(data, "strutRotation", 0f);
            // Braces and leg-linked doors (movingParts), sequenced doors (gearDoors), the wheel
            // nodes and the torque-link IKJoint (joints, F117Hinges.BindSuspensionNode) are bound by
            // F117Hinges.Apply. No residual-pose locators remain in the model.
            Size(data, "movingParts", 0);
            Size(data, "joints", 0);
            Size(data, "gearDoors", 0);

            Set(data, "steering", steering);
            Set(data, "braked", braked);
            Set(data, "steeringLock", steering ? NoseSteeringLock : 0f);
            Set(data, "steeringSpeed", steering ? NoseSteeringSpeed : 0f);
            Set(data, "aligningStrength", steering ? NoseAligningStrength : 0f);
            Set(data, "differentialBrakeFactor",
                side == "Left" ? -1f : side == "Right" ? 1f : 0f);
            Set(data, "dust", dust);
            data.ApplyModifiedPropertiesWithoutUndo();
        }

        AudioSource CreateTireAudio(GameObject host)
        {
            AudioSource source = host.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = true;
            source.spatialBlend = 1f;
            source.volume = 0f;
            tireAudioProfile.Apply(source);
            return source;
        }
    }

    private static void ConfigureRuntimeSystems(GameObject root, GameObject visual, Component aircraft, Component centralPart)
    {
        SerializedObject aircraftNetworkData = new SerializedObject(aircraft);
        SetEnum(aircraftNetworkData, "SyncSettings.From", "Server");
        SetEnum(aircraftNetworkData, "SyncSettings.To", "Owner And Observers");
        SetEnum(aircraftNetworkData, "SyncSettings.Timing", "Variable");
        Set(aircraftNetworkData, "SyncSettings.Interval", 0.1f);
        SetString(aircraftNetworkData, "MapUniqueName", string.Empty);
        Set(aircraftNetworkData, "MapHQ", null);
        Set(aircraftNetworkData, "MapAirbase", null);
        Size(aircraftNetworkData, "weaponStations", 0);
        Set(aircraftNetworkData, "obstacleTopTransform", null);
        Set(aircraftNetworkData, "HasRequestedRearm", false);
        Size(aircraftNetworkData, "dopplerSounds", 0);
        // Aircraft.ThrowSparks dereferences scrapeSound before starting the scrape source;
        // F117StockBase.BindGameReferences points it at the game's runway scrape clip.
        // The control law lives in ControlsFilter, configured below.
        Set(aircraftNetworkData, "flightAssist", false);
        GameObject sparksObject = Child(visual.transform, "F117_SparksEmitter", Vector3.zero);
        ParticleSystem sparks = sparksObject.AddComponent<ParticleSystem>();
        ParticleSystem.MainModule sparksMain = sparks.main;
        sparksMain.playOnAwake = false;
        sparks.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystemRenderer sparksRenderer = sparks.GetComponent<ParticleSystemRenderer>();
        if (sparksRenderer != null)
        {
            sparksRenderer.enabled = false;
            sparksRenderer.forceRenderingOff = true;
        }
        Set(aircraftNetworkData, "sparksEmitter", sparks);
        Size(aircraftNetworkData, "groundEquipment", 0);
        Set(aircraftNetworkData, "ecmIntensity", 0f);
        SerializedProperty countermeasures = Require(aircraftNetworkData, "countermeasureManager");
        Size(countermeasures, "countermeasureStations", 0);
        Set(countermeasures, "aircraft", aircraft);
        aircraftNetworkData.ApplyModifiedPropertiesWithoutUndo();

        Component networkTransform = FindComponent(root, "AircraftNetworkTransform");
        Component networkIdentity = FindComponent(root, "NetworkIdentity");
        if (networkTransform == null || networkIdentity == null)
            throw new InvalidOperationException("The reference aircraft is missing required multiplayer networking behavior.");
        SerializedObject transformNetworkData = new SerializedObject(networkTransform);
        SetEnum(transformNetworkData, "SyncSettings.From", "Server");
        SetEnum(transformNetworkData, "SyncSettings.To", "Owner And Observers");
        SetEnum(transformNetworkData, "SyncSettings.Timing", "Variable");
        Set(transformNetworkData, "SyncSettings.Interval", 0.1f);
        Set(transformNetworkData, "extrapolationFactor", 1f);
        Set(transformNetworkData, "Aircraft", aircraft);
        Set(transformNetworkData, "SendInputsInterval", 4);
        transformNetworkData.ApplyModifiedPropertiesWithoutUndo();
        SerializedObject identityData = new SerializedObject(networkIdentity);
        Set(identityData, "SpawnSettings.SendPosition", true);
        Set(identityData, "SpawnSettings.SendRotation", true);
        Set(identityData, "SpawnSettings.SendScale", false);
        Set(identityData, "SpawnSettings.SendName", false);
        SetEnum(identityData, "SpawnSettings.SendActive", "Force Enable");
        identityData.ApplyModifiedPropertiesWithoutUndo();

        Component[] tanks = FindComponents(root, "FuelTank");
        Component fuelTank = tanks.FirstOrDefault(tank => tank.transform == root.transform) ?? tanks.FirstOrDefault();
        if (fuelTank == null)
            throw new InvalidOperationException("The reference aircraft has no reusable fuel-tank behavior.");
        foreach (Component tank in tanks)
            if (tank != fuelTank)
                UnityEngine.Object.DestroyImmediate(tank, true);
        SerializedObject tankData = new SerializedObject(fuelTank);
        Set(tankData, "fuelCapacity", 8250f);
        Set(tankData, "fuelMass", 0f);
        Size(tankData, "connectedTanks", 0);
        // One aggregate, protected internal tank.  These are explicit gameplay
        // damage values, not inherited scaffold defaults.
        Set(tankData, "leakThreshold", 50f);
        Set(tankData, "leakPerHP", 0.2f);
        Set(tankData, "maxLeakRate", 50f);
        Set(tankData, "ruptureGMin", 50f);
        Set(tankData, "ruptureGMax", 500f);
        Set(tankData, "ignitionGMin", 50f);
        Set(tankData, "ignitionGMax", 500f);
        Set(tankData, "ignitionPierceMin", 2f);
        Set(tankData, "ignitionPierceMax", 6f);
        Set(tankData, "ignitionBlastMin", 2f);
        Set(tankData, "ignitionBlastMax", 6f);
        Set(tankData, "fireIntensity", 3f);
        Set(tankData, "leakEffect", null);
        Set(tankData, "fireEffect", null);
        Set(tankData, "fireball", null);
        Set(tankData, "part", centralPart);
        tankData.ApplyModifiedPropertiesWithoutUndo();

        Component[] engines = FindComponents(root, "Turbojet");
        if (engines.Length != 2)
            throw new InvalidOperationException("The assembled F-117 must have exactly two engines before system wiring.");
        UnityEngine.Object[] engineHosts = engines.Select(engine => (UnityEngine.Object)engine.gameObject).ToArray();

        Component power = FindComponent(root, "PowerSupply");
        if (power == null)
            throw new InvalidOperationException("The reference aircraft has no reusable power-supply behavior.");
        AudioSource powerAudio = power.gameObject.AddComponent<AudioSource>();
        powerAudio.playOnAwake = false;
        powerAudio.loop = true;
        powerAudio.spatialBlend = 1f;
        powerAudio.minDistance = 4f;
        powerAudio.maxDistance = 100f;
        powerAudio.volume = 0f;
        SerializedObject powerData = new SerializedObject(power);
        SetObjectArray(powerData, "powerSources", engineHosts);
        Set(powerData, "maxCharge", JammerBusCapacityKj);
        Set(powerData, "maxPower", JammerNominalPower);
        // The jamming pod weapon (F117Jammer) keeps the published 13-unit draw. This
        // dedicated 60 kJ bus supplies about five seconds of strong jamming from
        // full charge. Two engines at 2,900 RPM replenish about 1.16 kJ/s, making
        // a full recovery take roughly 52 seconds at maximum RPM and much longer
        // at idle. The jammer is therefore a critical-moment burst tool.
        Set(powerData, "chargePerRPM", JammerChargePerEngineRpm);
        Set(powerData, "pitchMin", 0.8f);
        Set(powerData, "pitchMax", 1.25f);
        Set(powerData, "volumeMultiplier", 0f);
        SetCurve(powerData, "supplyAtCharge", new AnimationCurve(
            new Keyframe(0f, 0f), new Keyframe(0.1f, 0.65f), new Keyframe(1f, 1f)));
        Set(powerData, "source", powerAudio);
        Set(powerData, "aircraft", aircraft);
        powerData.ApplyModifiedPropertiesWithoutUndo();

        ConfigureCountermeasures(root, centralPart, aircraft);

        Component noseGear = FindComponents(root, "LandingGear")
            .FirstOrDefault(gear => gear.name.IndexOf("Nose", StringComparison.OrdinalIgnoreCase) >= 0);
        Component controls = FindComponent(root, "ControlsFilter");
        if (controls == null || noseGear == null)
            throw new InvalidOperationException("The F-117 controls or nose gear are missing during system wiring.");
        SerializedObject controlsData = new SerializedObject(controls);
        Set(controlsData, "minSpeed", FlightControlMinimumSpeed);
        Set(controlsData, "minAlt", FlightControlMinimumAltitude);
        SetString(controlsData, "flightAssistName", "F-117 Stability Assist");
        SerializedProperty flyByWire = Require(controlsData, "flyByWire");
        Set(flyByWire, "Enabled", true);
        Set(flyByWire, "gLimitPositive", FlightControlGLimit);
        Set(flyByWire, "opacity", 1f);
        Set(flyByWire, "cornerSpeed", FlightControlCornerSpeed);
        Set(flyByWire, "postStallManeuverSpeed", 90f);
        Set(flyByWire, "maxRollSpeed", 180f);
        Set(flyByWire, "takeoffSpeed", FlightControlTakeoffSpeed);
        Set(flyByWire, "pidTransitionSpeed", 220f);
        Set(flyByWire, "maxPitchAngularVel", FlightControlMaxPitchRate);
        Set(flyByWire, "maxRollAngularVel", FlightControlMaxRollRate);
        Set(flyByWire, "alphaLimiter", FlightControlAlphaLimit);
        Set(flyByWire, "alphaLimiterStrength", 0.1f);
        Set(flyByWire, "pFactorFast", 10f);
        Set(flyByWire, "iFactor", 0.01f);
        Set(flyByWire, "dFactorFast", FlightControlPitchDamping);
        Set(flyByWire, "rollTrimRate", 0.04f);
        Set(flyByWire, "rollTrimLimit", 0.3f);
        Set(flyByWire, "yawTightness", FlightControlYawTightness);
        Set(flyByWire, "yawWeathervaning", 0f);
        Set(flyByWire, "rollTightness", 0.65f);
        Set(flyByWire, "inputSmoothing", Vector3.zero);
        Set(flyByWire, "noseGear", noseGear);
        SerializedProperty autoHover = Require(controlsData, "autoHover");
        Set(autoHover, "Enabled", false);
        Set(autoHover, "Active", false);
        Set(autoHover, "setFlightAssistOff", false);
        Set(autoHover, "customAxis1Position", 0f);
        Set(autoHover, "errorGain", 0f);
        Set(autoHover, "sensitivity", 0f);
        Set(autoHover, "hoverBaseThrottle", 0f);
        Set(autoHover, "climbSensitivity", 0f);
        Set(autoHover, "customAxisSlowDown", 0f);
        Set(autoHover, "correctionStrength", 0f);
        Set(autoHover, "maxSpeed", 0f);
        Set(Require(autoHover, "attitudePIDFactors"), "PID", Vector3.zero);
        Set(Require(autoHover, "altitudePIDFactors"), "PID", Vector3.zero);
        Set(autoHover, "lastShipCheck", 0f);
        Set(autoHover, "storedFlightAssistState", false);
        SerializedProperty aimAssist = Require(controlsData, "aimAssist");
        Set(aimAssist, "Enabled", false);
        Set(Require(aimAssist, "pitchPID"), "PID", Vector3.zero);
        Set(Require(aimAssist, "yawPID"), "PID", Vector3.zero);
        Set(Require(aimAssist, "rollPID"), "PID", Vector3.zero);
        Set(controlsData, "flightAssistDefault", true);
        Set(controlsData, "ReverseThrust", false);
        controlsData.ApplyModifiedPropertiesWithoutUndo();

        Component autopilot = FindComponent(root, "AutopilotPlane");
        if (autopilot == null)
            throw new InvalidOperationException("The F-117 autopilot behavior is missing during system wiring.");
        SerializedObject autopilotData = new SerializedObject(autopilot);
        Set(autopilotData, "aircraft", aircraft);
        SerializedProperty forward = Require(autopilotData, "forwardFlightController");
        Set(forward, "Enabled", true);
        Set(forward, "referenceAirspeed", FlightControlCornerSpeed);
        Set(Require(forward, "pitchFlightPID"), "PID", new Vector3(0.06f, 0.002f, 0.04f));
        Set(Require(forward, "yawFlightPID"), "PID", new Vector3(0.045f, 0f, 0.03f));
        Set(Require(forward, "rollFlightPID"), "PID", new Vector3(0.012f, 0.0005f, 0.06f));
        SerializedProperty hover = Require(autopilotData, "hoverController");
        Set(hover, "Enabled", false);
        Set(Require(hover, "pitchHoverPID"), "PID", Vector3.zero);
        Set(Require(hover, "yawHoverPID"), "PID", Vector3.zero);
        Set(Require(hover, "rollHoverPID"), "PID", Vector3.zero);
        Set(hover, "hoverThrottle", 0f);
        Set(autopilotData, "bankLimit", F117GameData035.AutopilotBankLimit);
        // The alpha limit is the ControlsFilter fly-by-wire alphaLimiter set above.
        autopilotData.ApplyModifiedPropertiesWithoutUndo();

        Component locator = FindComponent(root, "RadarLocator");
        if (locator != null)
        {
            SerializedObject locatorData = new SerializedObject(locator);
            Set(locatorData, "aircraft", aircraft);
            SetObjectArray(locatorData, "essentialParts", new UnityEngine.Object[] { centralPart });
            Set(locatorData, "onlySurface", false);
            locatorData.ApplyModifiedPropertiesWithoutUndo();
        }

        SerializedObject aircraftData = new SerializedObject(aircraft);
        Set(aircraftData, "powerSupply", power);
        Set(aircraftData, "controlsFilter", controls);
        aircraftData.ApplyModifiedPropertiesWithoutUndo();
    }

    private static void ConfigureCountermeasures(GameObject root, Component centralPart, Component aircraft)
    {
        Component flare = FindComponent(root, "FlareEjector");
        if (flare == null)
            flare = root.AddComponent(FindType("FlareEjector"));
        Component chaff = root.AddComponent(FindType("ChaffEjector"));

        Transform stationRoot = Child(centralPart.transform, "F117_Countermeasures", new Vector3(0f, 0.05f, -4.8f)).transform;
        Transform left = Child(stationRoot, "Countermeasure_Left", new Vector3(-0.55f, 0f, 0f)).transform;
        Transform right = Child(stationRoot, "Countermeasure_Right", new Vector3(0.55f, 0f, 0f)).transform;
        left.localRotation = Quaternion.Euler(15f, 180f, -8f);
        right.localRotation = Quaternion.Euler(15f, 180f, 8f);

        ConfigureCountermeasureEjector(flare, aircraft, centralPart, left, right,
            "IR Flares", "flarePrefab", null, 32, 20f, 0.12f);
        ConfigureCountermeasureEjector(chaff, aircraft, centralPart, left, right,
            "Radar Chaff", "chaffPrefab", CreateRadarChaffPrefab(), 64, 18f, 0.12f);
    }

    private static void ConfigureCountermeasureEjector(Component ejector, Component aircraft, Component part,
        Transform left, Transform right, string displayName, string prefabField, GameObject payloadPrefab,
        int ammo, float ejectionVelocity, float ejectionInterval)
    {
        SerializedObject data = new SerializedObject(ejector);
        SetString(data, "displayName", displayName);
        Set(data, "displayImage", null);
        Set(data, "chargeable", false);
        Set(data, "ammo", ammo);
        Set(data, "aircraft", aircraft);
        Set(data, prefabField, payloadPrefab);
        Set(data, "ejectionVelocity", ejectionVelocity);
        Set(data, "ejectionVelocityVariance", 0.15f);
        SerializedProperty points = Require(data, "ejectionPoints");
        points.arraySize = 2;
        foreach (var entry in new[] { new { Index = 0, Transform = left }, new { Index = 1, Transform = right } })
        {
            SerializedProperty point = points.GetArrayElementAtIndex(entry.Index);
            Set(point, "part", part);
            Set(point, "transform", entry.Transform);
        }
        Size(data, "flareDoors", 0);
        Set(data, "ejectionInterval", ejectionInterval);
        Set(data, "ejectionGrouping", 2);
        Set(data, "ejectionSound", null);
        Set(data, "ejectionVolume", 0.8f);
        data.ApplyModifiedPropertiesWithoutUndo();
    }

    private static GameObject CreateRadarChaffPrefab()
    {
        AssetDatabase.DeleteAsset(RadarChaffPrefabPath);
        GameObject root = new GameObject("F117_RadarChaff");
        Component chaff = root.AddComponent(FindType("RadarChaff"));
        GameObject particleObject = Child(root.transform, "ChaffParticles", Vector3.zero);
        ParticleSystem particles = particleObject.AddComponent<ParticleSystem>();
        ParticleSystem.MainModule main = particles.main;
        main.playOnAwake = true;
        main.loop = true;
        main.duration = 8f;
        main.startLifetime = 1.4f;
        main.startSpeed = 0.35f;
        main.startSize = new ParticleSystem.MinMaxCurve(0.035f, 0.085f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = new ParticleSystem.MinMaxGradient(
            new Color(0.62f, 0.68f, 0.72f, 0.7f),
            new Color(1f, 1f, 1f, 0.95f));
        main.maxParticles = 128;
        ParticleSystem.EmissionModule emission = particles.emission;
        emission.rateOverTime = 45f;
        ParticleSystem.ColorOverLifetimeModule colorOverLifetime = particles.colorOverLifetime;
        colorOverLifetime.enabled = true;
        Gradient fade = new Gradient();
        fade.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(0.72f, 0.78f, 0.82f), 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.08f),
                new GradientAlphaKey(0.75f, 0.72f), new GradientAlphaKey(0f, 1f) });
        colorOverLifetime.color = fade;
        ParticleSystemRenderer renderer = particles.GetComponent<ParticleSystemRenderer>();
        if (renderer != null)
        {
            AssetDatabase.DeleteAsset(RadarChaffTexturePath);
            Texture2D glint = new Texture2D(16, 4, TextureFormat.RGBA32, false, true)
            {
                name = "F117_RadarChaff_Glint",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            for (int y = 0; y < glint.height; y++)
            for (int x = 0; x < glint.width; x++)
            {
                float along = 1f - Mathf.Abs((x + 0.5f) / glint.width * 2f - 1f);
                float across = 1f - Mathf.Abs((y + 0.5f) / glint.height * 2f - 1f);
                float alpha = Mathf.Pow(Mathf.Clamp01(along), 0.45f) * Mathf.Pow(Mathf.Clamp01(across), 1.8f);
                glint.SetPixel(x, y, new Color(0.92f, 0.97f, 1f, alpha));
            }
            glint.Apply(false, true);
            AssetDatabase.CreateAsset(glint, RadarChaffTexturePath);

            // The AssetRipper authoring project exposes the verified game-compatible
            // URP/Lit placeholder used by every production F-117 material, but not the
            // package's particle-specific shaders. ParticleSystemRenderer still supplies
            // ordinary billboard geometry, so the known Lit shader is the safe runtime path.
            Shader particleShader = Shader.Find("Universal Render Pipeline/Lit");
            if (particleShader == null)
                throw new InvalidOperationException("No runtime-compatible URP shader is available for radar chaff.");
            AssetDatabase.DeleteAsset(RadarChaffMaterialPath);
            Material material = new Material(particleShader) { name = "F117_RadarChaff" };
            if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", glint);
            if (material.HasProperty("_MainTex")) material.SetTexture("_MainTex", glint);
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", Color.white);
            if (material.HasProperty("_Color")) material.SetColor("_Color", Color.white);
            if (material.HasProperty("_Surface")) material.SetFloat("_Surface", 1f);
            if (material.HasProperty("_ZWrite")) material.SetFloat("_ZWrite", 0f);
            if (material.HasProperty("_SrcBlend")) material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (material.HasProperty("_DstBlend")) material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.renderQueue = (int)RenderQueue.Transparent;
            AssetDatabase.CreateAsset(material, RadarChaffMaterialPath);

            renderer.sharedMaterial = material;
            renderer.renderMode = ParticleSystemRenderMode.Stretch;
            renderer.velocityScale = 0.08f;
            renderer.lengthScale = 0.7f;
            renderer.cameraVelocityScale = 0f;
            renderer.enabled = true;
            renderer.forceRenderingOff = false;
        }
        SerializedObject data = new SerializedObject(chaff);
        Set(data, "chaffTime", 8f);
        Set(data, "drag", 0.0025f);
        Set(data, "chaffParticles", particles);
        Set(data, "emitFrequency", 45f);
        Set(data, "minSpeed", 20f);
        data.ApplyModifiedPropertiesWithoutUndo();
        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, RadarChaffPrefabPath);
        UnityEngine.Object.DestroyImmediate(root);
        if (prefab == null)
            throw new InvalidOperationException("Unity failed to create the F-117 RadarChaff prefab.");
        return prefab;
    }

    private static void ConfigureCrewAndSensors(GameObject root, GameObject visual, Component aircraft,
        Component cockpitPart, GameObject tacScreenPrefab, MeshRenderer cockpitScreenRenderer)
    {
        Component cockpitController = FindComponent(root, "Cockpit");
        // The pilot rig is the object that carries the stock Pilot component (FS-12: fuselage/cockpit/pilot).
        Transform pilot = FindComponent(root, "Pilot")?.transform;
        if (pilot == null)
            throw new InvalidOperationException("The reference pilot is missing.");
        pilot.position = Locator(visual, "LOC_PilotSeat").position;
        pilot.rotation = root.transform.rotation;
        Transform helmetCamera = FindDeep(pilot, "helmetCamPoint");
        if (helmetCamera == null)
            throw new InvalidOperationException("The retained pilot rig is missing helmetCamPoint.");
        Transform authoredCamera = Locator(visual, "LOC_CockpitCamera");
        Transform cameraPoint = Child(root.transform, "F117_CockpitViewPoint", Vector3.zero).transform;
        // The model locator sits 0.52 m ahead of the seat origin, against the glare
        // shield. Move it back onto the seat line and raise it by CockpitEyeRaise.
        cameraPoint.position = authoredCamera.position - root.transform.forward * CockpitCameraRearwardOffset +
            root.transform.up * CockpitEyeRaise;
        cameraPoint.rotation = root.transform.rotation;

        Component radar = FindComponent(root, "Radar");
        Component radarLocator = FindComponent(root, "RadarLocator");
        if (radarLocator == null)
            throw new InvalidOperationException("The reference passive radar-warning receiver is missing.");
        Component eots = root.GetComponentsInChildren<Component>(true)
            .FirstOrDefault(component => component != null && component.GetType().Name == "TargetDetector");

        if (eots != null)
        {
            SerializedObject eotsData = new SerializedObject(eots);
            Set(eotsData, "attachedUnit", aircraft);
            Set(eotsData, "scanner", cameraPoint);
            Set(eotsData, "part", cockpitPart);
            Set(eotsData, "checkInterval", 0.2f);
            Set(eotsData, "alertCheckInterval", 0.1f);
            Set(eotsData, "visualRange", 15000f);
            Set(eotsData, "magnification", 3f);
            Set(eotsData, "maxSpeed", 1000f);
            Size(eotsData, "rotators", 0);
            Set(eotsData, "shared", false);
            Size(eotsData, "detectedTargets", 0);
            eotsData.ApplyModifiedPropertiesWithoutUndo();
        }
        else
        {
            throw new InvalidOperationException("The passive F-117 EOTS detector is missing.");
        }

        // The native TacScreen has an explicit radar-null optical path. Remove the inherited
        // emitting search radar and let the retained TargetDetector, RWR and shared contacts do
        // their normal jobs without advertising this aircraft through Radar.HasRadarEmission().
        if (radar != null)
            UnityEngine.Object.DestroyImmediate(radar, true);

        Component targetCam = FindComponent(root, "TargetCam");
        if (targetCam != null)
        {
            // The mounts the stock TargetCam itself references (FS-12: nose/targetCamForward,
            // targetCamRear, landingCamPoint).
            SerializedObject stockTargetCam = new SerializedObject(targetCam);
            Transform forwardMount = Require(stockTargetCam, "camMountForward").objectReferenceValue as Transform;
            Transform rearMount = Require(stockTargetCam, "camMountRear").objectReferenceValue as Transform;
            Transform landingMount = Require(stockTargetCam, "camMountLanding").objectReferenceValue as Transform;
            if (forwardMount == null || rearMount == null || landingMount == null)
                throw new InvalidOperationException("The reference target-camera mounts are missing.");
            forwardMount.name = "F117_TargetCamera_Forward";
            rearMount.name = "F117_TargetCamera_Rear";
            landingMount.name = "F117_TargetCamera_Landing";
            forwardMount.SetParent(root.transform, false);
            rearMount.SetParent(root.transform, false);
            landingMount.SetParent(root.transform, false);
            forwardMount.localPosition = new Vector3(0f, 0.2f, 9.8f);
            forwardMount.localRotation = Quaternion.identity;
            rearMount.localPosition = new Vector3(0f, 0.65f, -9.2f);
            rearMount.localRotation = Quaternion.identity;
            landingMount.localPosition = new Vector3(0f, -1.65f, -3.2f);
            landingMount.localRotation = Quaternion.Euler(7f, 0f, 0f);
            SerializedObject targetCamData = new SerializedObject(targetCam);
            Set(targetCamData, "currentMount", forwardMount);
            Set(targetCamData, "camMountForward", forwardMount);
            Set(targetCamData, "camMountRear", rearMount);
            Set(targetCamData, "camMountLanding", landingMount);
            Set(targetCamData, "attachedPart", cockpitPart);
            if (cockpitScreenRenderer == null || !cockpitScreenRenderer.enabled)
                throw new InvalidOperationException("The target camera requires the visible F-117 tactical-screen renderer.");
            Set(targetCamData, "targetScreenRenderer", cockpitScreenRenderer);
            Set(targetCamData, "landingCamFoV", 90f);
            Set(targetCamData, "vtolLandingCam", false);
            targetCamData.ApplyModifiedPropertiesWithoutUndo();
        }

        Component laser = FindComponent(root, "LaserDesignator");
        if (laser != null)
        {
            SerializedObject laserData = new SerializedObject(laser);
            Set(laserData, "unitPart", cockpitPart);
            Set(laserData, "aircraft", aircraft);
            Set(laserData, "maxTargets", 1);
            Set(laserData, "range", 20000f);
            laserData.ApplyModifiedPropertiesWithoutUndo();
        }

        Component pilotComponent = FindComponent(root, "Pilot");
        if (pilotComponent == null)
            throw new InvalidOperationException("The reference pilot behavior is missing.");
        SerializedObject pilotData = new SerializedObject(pilotComponent);
        CapsuleCollider pilotCollider = pilotComponent.GetComponent<CapsuleCollider>();
        SkinnedMeshRenderer pilotRenderer = pilotComponent.GetComponentInChildren<SkinnedMeshRenderer>(true);
        Animator pilotAnimator = pilotComponent.GetComponentInChildren<Animator>(true);
        if (pilotCollider == null || pilotRenderer == null || pilotAnimator == null)
            throw new InvalidOperationException("The retained game-native pilot rig is incomplete.");
        SetEnum(pilotData, "pilotType", "Plane");
        SetEnum(pilotData, "exitDirection", "Left");
        Set(pilotData, "playerControlled", false);
        Set(pilotData, "dead", false);
        Set(pilotData, "ejected", false);
        Set(pilotData, "aircraft", aircraft);
        Set(pilotData, "player", null);
        Set(pilotData, "pilotCollider", pilotCollider);
        Set(pilotData, "skinnedMeshRenderer", pilotRenderer);
        Set(pilotData, "animator", pilotAnimator);
        Set(pilotData, "unitPart", cockpitPart);
        Set(pilotData, "ejectionSeat", true);
        Set(pilotData, "accel", Vector3.zero);
        Set(pilotData, "velocityPrev", Vector3.zero);
        Set(pilotData, "gForce", 0f);
        SerializedProperty armor = Require(pilotData, "armorProperties");
        Set(armor, "pierceArmor", 0f);
        Set(armor, "blastArmor", 100f);
        Set(armor, "fireArmor", 0f);
        Set(armor, "pierceTolerance", 0.5f);
        Set(armor, "blastTolerance", 1f);
        Set(armor, "fireTolerance", 1f);
        Set(armor, "overpressureLimit", 10f);
        Set(pilotData, "autoTrimmer", FindComponent(root, "ControlsFilter"));
        pilotData.ApplyModifiedPropertiesWithoutUndo();

        if (cockpitController == null || cockpitScreenRenderer == null)
            throw new InvalidOperationException("The native cockpit controller or dedicated F-117 tactical screen is missing.");
        SerializedObject cockpitData = new SerializedObject(cockpitController);
        if (tacScreenPrefab == null)
            throw new InvalidOperationException("The F-117 tactical-screen prefab is missing.");
        Set(cockpitData, "tacScreenUIPrefab", tacScreenPrefab);
        Set(cockpitData, "tacScreenRender", cockpitScreenRenderer);
        Set(cockpitData, "aircraft", aircraft);
        UnityEngine.Object[] engineSources = new[] { "Left", "Right" }
            .Select(side => (UnityEngine.Object)FindDeep(root.transform, "F117_Engine_" + side)?.gameObject)
            .ToArray();
        if (engineSources.Any(source => source == null))
            throw new InvalidOperationException("The cockpit controller could not find both F-117 engines.");
        SetObjectArray(cockpitData, "engineSources", engineSources);
        Size(cockpitData, "joysticks", 0);
        Size(cockpitData, "throttles", 0);
        cockpitData.ApplyModifiedPropertiesWithoutUndo();
        cockpitController.transform.name = "F117_CockpitController";

        SerializedObject data = new SerializedObject(aircraft);
        Set(data, "cockpitViewPoint", cameraPoint);
        Set(data, "cockpit", cockpitPart);
        Set(data, "radar", null);
        if (eots != null)
            Set(data, "EOTS", eots);
        if (targetCam != null)
            Set(data, "targetCam", targetCam);
        SetObjectArray(data, "pilots", new UnityEngine.Object[] { pilotComponent });
        data.ApplyModifiedPropertiesWithoutUndo();
    }

    private static void ConfigureCanopy(GameObject root, GameObject visual, Component aircraft, Component attachedPart,
        string materialsRoot)
    {
        Component[] canopies = FindComponents(root, "Canopy");
        Component canopy = canopies.FirstOrDefault();
        Transform canopyVisual = FindDeep(visual.transform, "F117_Canopy");
        if (canopy == null || canopyVisual == null)
            throw new InvalidOperationException("The canopy behavior or production canopy is missing.");
        foreach (Component extra in canopies.Skip(1))
            UnityEngine.Object.DestroyImmediate(extra, true);

        // Hinged model: F117_Canopy is the hinge node (local X on the hinge line, identity when
        // closed); F117Hinges.Apply makes it canopyHinges[0] with hingeAngle -40 from hinges.json.
        // Canopy.cs:145-147/198 detaches ejectionTransform, gives it a Rigidbody and pushes it along
        // its OWN forward and up from its own origin, so the ejection frame is not the node (whose
        // up/forward are the model's) but a child frame, a half turn about aircraft up:
        // up = aircraft up, forward = aircraft aft, so ejectionForce (0, 8000, 1100) throws the
        // canopy up and aft. The frame sits at the middle of the canopy mesh, like the FS-12's
        // canopyFrame, so the push, the centre of mass and the collider all meet there and the
        // canopy leaves without a flip. The meshes move under that frame (world pose kept).
        Renderer[] canopyRenderers = canopyVisual.GetComponentsInChildren<Renderer>(true);
        Bounds canopyBounds = CalculateRendererGeometryBounds(canopyVisual, canopyRenderers);
        Transform ejectionFrame = Child(canopyVisual, "F117_Canopy_EjectionFrame", canopyBounds.center).transform;
        ejectionFrame.rotation = visual.transform.rotation * Quaternion.AngleAxis(180f, Vector3.up);
        foreach (Transform child in canopyVisual.Cast<Transform>().Where(child => child != ejectionFrame).ToArray())
            child.SetParent(ejectionFrame, true);
        // Canopy.EjectionSequence (Canopy.cs:132/151) moves the thrown body to the Canopy component's
        // own position. Stock keeps that component on the thrown frame; ours was on the FS-12
        // canopy node, metres away, so the canopy jumped there on ejection. A fresh component on a
        // node under the hinge at the frame origin matches it at any open amount and stays on the
        // aircraft when the frame is thrown (and destroyed 10 s later). Only Aircraft.canopies
        // points at a Canopy (set below); the old FS-12 node is then pruned as empty scaffold.
        GameObject canopyNode = Child(canopyVisual, "Canopy", canopyBounds.center);
        Component freshCanopy = canopyNode.AddComponent(canopy.GetType());
        UnityEngine.Object.DestroyImmediate(canopy, true);
        canopy = freshCanopy;
        // Unity puts the centre of mass of a body added at run time at its collider's centre.
        Bounds frameBounds = CalculateRendererGeometryBounds(ejectionFrame, canopyRenderers);
        BoxCollider ejectionCollider = ejectionFrame.gameObject.AddComponent<BoxCollider>();
        ejectionCollider.center = frameBounds.center;
        ejectionCollider.size = frameBounds.size;
        ejectionCollider.enabled = false;
        SerializedObject canopyData = new SerializedObject(canopy);
        Set(canopyData, "ejectionTransform", ejectionFrame);
        Set(canopyData, "attachedPart", attachedPart);
        Set(canopyData, "mass", 90f);
        Set(canopyData, "ejectionCollider", ejectionCollider);
        Set(canopyData, "ejectionForce", new Vector3(0f, 8000f, 1100f));
        Set(canopyData, "forcePosition", Vector3.zero);
        SerializedProperty hinges = Require(canopyData, "canopyHinges");
        hinges.arraySize = 1;
        SerializedProperty entry = hinges.GetArrayElementAtIndex(0);
        Set(entry, "transform", canopyVisual);
        // CanopyHinge turns its transform about local X; the measured angle comes from hinges.json.
        Set(entry, "hingeAngle", F117Hinges.Load().ByName["F117_Canopy"].openAngle);
        Set(canopyData, "openSpeed", 0.5f);
        Set(canopyData, "fireTime", 0.25f);
        Set(canopyData, "ejectSound", null);
        Set(canopyData, "glassDamageThreshold", 80f);
        Set(canopyData, "glassDamageLimit", 10f);
        // Split after the collider so its bounds stay those of the whole canopy.
        Renderer[] glass = SplitCanopyRenderer(canopyVisual, materialsRoot);
        SetObjectArray(canopyData, "glassRenderers", glass);
        canopyData.ApplyModifiedPropertiesWithoutUndo();

        SerializedObject aircraftData = new SerializedObject(aircraft);
        SetObjectArray(aircraftData, "canopies", new UnityEngine.Object[] { canopy });
        aircraftData.ApplyModifiedPropertiesWithoutUndo();
    }

    private static void ConfigureWeapons(GameObject root, GameObject visual, Component manager, Component centralPart)
    {
        Component leftDoor = ConfigureBayDoor(visual, "F117_BayDoor_Left");
        Component rightDoor = ConfigureBayDoor(visual, "F117_BayDoor_Right");
        Transform leftSocket = Locator(visual, "LOC_Weapon_Left");
        Transform rightSocket = Locator(visual, "LOC_Weapon_Right");
        if (Mathf.Abs(leftSocket.localPosition.y - InternalStoreMountHeight) > 0.01f ||
            Mathf.Abs(rightSocket.localPosition.y - InternalStoreMountHeight) > 0.01f)
            throw new InvalidOperationException("The production internal-store locators are not on the audited bay mount plane.");

        SerializedObject data = new SerializedObject(manager);
        SerializedProperty sets = Require(data, "hardpointSets");
        sets.arraySize = F117Jammer.HardpointSetCount;
        // Hardpoint.HardpointIndex is the station diagram slot. Its only readers are
        // WeaponManager.RegisterWeapon (fills HardpointsIndexes when >= 0) and PylonIndicator
        // (the cockpit-screen station diagram, pylonElementSets[index]); no AI, loadout or network
        // code reads it. -1 keeps a bay off the diagram.
        // Preclusions are F117Jammer.Preclusions, listed both ways: the game greys the blocked side
        // in the hangar and editor and the server empties a conflicting station.
        ConfigureWeaponSet(sets.GetArrayElementAtIndex(0), F117Jammer.BayNames[0], F117Builder.WeaponOptionCount,
            leftSocket, centralPart, F117Jammer.Preclusions[0], LeftBayHardpointIndex, leftDoor);
        ConfigureWeaponSet(sets.GetArrayElementAtIndex(1), F117Jammer.BayNames[1], F117Builder.WeaponOptionCount,
            rightSocket, centralPart, F117Jammer.Preclusions[1], RightBayHardpointIndex, rightDoor);

        // Sets 3 and 4, the extended bays: each on its bay's own socket, door and station-diagram
        // slot, written after the jammer index so sets 0-2 keep their meaning. Options are filled by
        // F117GameData035.ConfigureWeaponOptions; F117Hinges.Apply copies each bay's finished door
        // list (rod and actuator nodes included) onto these hardpoints.
        ConfigureWeaponSet(sets.GetArrayElementAtIndex(F117Jammer.LeftExtendedIndex), F117Jammer.ExtendedNames[0],
            F117Builder.ExtendedOptionCount, leftSocket, centralPart, F117Jammer.Preclusions[F117Jammer.LeftExtendedIndex],
            LeftBayHardpointIndex, leftDoor);
        ConfigureWeaponSet(sets.GetArrayElementAtIndex(F117Jammer.RightExtendedIndex), F117Jammer.ExtendedNames[1],
            F117Builder.ExtendedOptionCount, rightSocket, centralPart, F117Jammer.Preclusions[F117Jammer.RightExtendedIndex],
            RightBayHardpointIndex, rightDoor);
        // ConfigureHardpoint leaves editorCameraPoint as the scaffold had it; use the bay's.
        for (int bay = 0; bay < 2; bay++)
            Set(Require(sets.GetArrayElementAtIndex(F117Jammer.ExtendedIndex(bay)), "hardpoints").GetArrayElementAtIndex(0),
                "editorCameraPoint",
                Require(Require(sets.GetArrayElementAtIndex(bay), "hardpoints").GetArrayElementAtIndex(0), "editorCameraPoint")
                    .objectReferenceValue);

        data.ApplyModifiedPropertiesWithoutUndo();

        // Set 2 is the jammer station: the F-117's own jamming pod mount (F117_JammingPod, the
        // game's JammingPod1 prefab and weapon info) on its own internal socket (F117Jammer).
        // The pod draws from the PowerSupply bus ConfigureRuntimeSystems built.
        F117Jammer.ConfigureStation(root, visual, manager, centralPart);
    }

    internal const int LeftBayHardpointIndex = 0;
    internal const int RightBayHardpointIndex = 1;

    private static void ConfigureWeaponSet(SerializedProperty set, string name, int optionCount,
        Transform socket, Component centralPart, int[] precludedSets, int hardpointIndex, params Component[] bayDoors)
    {
        SetString(set, "name", name);
        SetString(set, "SymmetryName", string.Empty);
        Set(set, "SymmetryWithPrev", false);
        SerializedProperty preclusions = Require(set, "precludingHardpointSets");
        preclusions.arraySize = precludedSets.Length;
        for (int index = 0; index < precludedSets.Length; index++)
            preclusions.GetArrayElementAtIndex(index).intValue = precludedSets[index];
        SerializedProperty options = Require(set, "weaponOptions");
        options.arraySize = optionCount;
        for (int index = 0; index < options.arraySize; index++)
            options.GetArrayElementAtIndex(index).objectReferenceValue = null;
        // dimensions / massLimit are cargo limits (Hardpoint.cs:109, WeaponChecker.cs:112) and the
        // F-117 carries no cargo, so they are written as zero instead of keeping the FS-12 values.
        Set(set, "dimensions", Vector3.zero);
        Set(set, "massLimit", 0f);

        SerializedProperty hardpoints = Require(set, "hardpoints");
        hardpoints.arraySize = 1;
        ConfigureHardpoint(hardpoints.GetArrayElementAtIndex(0), socket, centralPart, bayDoors);
        // Written explicitly: the array element is resized from the Fighter1 scaffold and would
        // otherwise keep whatever index the stock hardpoint carried.
        Set(hardpoints.GetArrayElementAtIndex(0), "HardpointIndex", hardpointIndex);
    }

    // Hinged model: the BayDoor goes on the door's hinge node F117_BayDoor_<Side> (local Z on the
    // hinge line, identity when closed). F117Hinges.Apply adds the rod and actuator nodes of the
    // same bay to this hardpoint's door list and gives the bay its audio.
    private static Component ConfigureBayDoor(GameObject visual, string visualName)
    {
        Transform doorNode = FindDeep(visual.transform, visualName);
        if (doorNode == null)
            throw new InvalidOperationException("Missing production weapon-bay door node " + visualName + ".");
        string side = visualName.EndsWith("_Left", StringComparison.Ordinal) ? "Left" : "Right";
        Transform bayPanel = FindDeep(visual.transform, "F117_Bay_" + side);
        if (bayPanel == null)
            throw new InvalidOperationException("Missing production weapon-bay panel F117_Bay_" + side + ".");
        // F117_Bay_Left/Right are the fixed five-sided cavity meshes created by
        // build_production_model.py, not door liners. They remain on the fuselage;
        // moving them with the door produces the huge rectangular slabs seen in game.
        if (bayPanel.IsChildOf(doorNode))
            throw new InvalidOperationException("The fixed bay cavity F117_Bay_" + side + " is under the moving door node.");
        Component door = AddRuntimeComponent(doorNode.gameObject, "BayDoor");
        SerializedObject data = new SerializedObject(door);
        // BayDoor writes localEuler.z = openAmount * hingeAngle; the measured angle is in hinges.json.
        Set(data, "hingeAngle", F117Hinges.Load().ByName[visualName].openAngle);
        Set(data, "openSpeed", F117Hinges.DoorOpenSpeed);
        Set(data, "closeSpeed", F117Hinges.DoorCloseSpeed);
        Set(data, "doorAudioSource", null);
        Set(data, "openStartSound", null);
        Set(data, "closeStartSound", null);
        data.ApplyModifiedPropertiesWithoutUndo();
        return door;
    }

    private static void ConfigureHardpoint(SerializedProperty hardpoint, Transform socket, Component part, params Component[] bayDoorComponents)
    {
        Set(hardpoint, "transform", socket);
        Set(hardpoint, "part", part);
        SerializedProperty doors = Require(hardpoint, "bayDoors");
        doors.arraySize = bayDoorComponents.Length;
        for (int index = 0; index < bayDoorComponents.Length; index++)
            doors.GetArrayElementAtIndex(index).objectReferenceValue = bayDoorComponents[index];
        Set(hardpoint, "doorOpenDuration", 1.2f);
        Size(hardpoint, "pylonOptions", 0);
        Set(hardpoint, "Pylon", null);
        Set(hardpoint, "Plug", null);
        Size(hardpoint, "BuiltInWeapons", 0);
        Size(hardpoint, "BuiltInTurrets", 0);
    }

    private static void ConfigureRendererLists(GameObject visual, Component aircraft)
    {
        Transform cockpitGroup = FindDeep(visual.transform, "F117_Cockpit");
        Transform chuteGroup = FindDeep(visual.transform, "F117_DragChute");
        Renderer[] cockpit = cockpitGroup == null
            ? Array.Empty<Renderer>()
            : cockpitGroup.GetComponentsInChildren<Renderer>(true)
                .Where(renderer => renderer.name != "F117_Cockpit_Mesh")
                .ToArray();
        // The tub and canopy are shared by both views. Exterior-only renderers are
        // disabled by Aircraft.SetCockpitRenderers when entering the cockpit.
        foreach (Renderer renderer in visual.GetComponentsInChildren<Renderer>(true))
            if (!(renderer is ParticleSystemRenderer))
                renderer.enabled = true;
        if (chuteGroup != null)
            chuteGroup.gameObject.SetActive(false);

        Renderer interiorGlass = RequireUniqueNamedComponent<Renderer>(visual, CanopyGlassInteriorName);
        Renderer exteriorGlass = RequireUniqueNamedComponent<Renderer>(visual, CanopyGlassExteriorName);
        SerializedObject data = new SerializedObject(aircraft);
        SetObjectArray(data, "cockpitRenderers", cockpit.Append(interiorGlass).Cast<UnityEngine.Object>().ToArray());
        SetObjectArray(data, "exteriorRenderers", new UnityEngine.Object[] { exteriorGlass });
        data.ApplyModifiedPropertiesWithoutUndo();
    }

    // Cockpit view: the main camera clips at 0.2 m and leaves out layer 3; an overlay camera
    // (near 0.01 m, depth cleared) draws layers 3 and 14. The interior glass is on 3, so it is never
    // clipped when the head leans; frame and cockpit stay on 0 (see AddGlassDepthTwins).
    internal const string CanopyFrameName = "F117_Canopy_Frame";
    internal const string CanopyGlassExteriorName = "F117_Canopy_Glass_Exterior";
    internal const string CanopyGlassInteriorName = "F117_Canopy_Glass_Interior";
    internal const int CockpitLayer = 3;
    internal const int CockpitAndExternalLayer = 14;

    // One canopy renderer becomes frame, exterior glass and interior glass (same materials).
    private static Renderer[] SplitCanopyRenderer(Transform canopyVisual, string materialsRoot)
    {
        MeshRenderer source = canopyVisual.GetComponentsInChildren<MeshRenderer>(true)
            .Single(renderer => renderer.name == "F117_Canopy_Mesh");
        MeshFilter sourceFilter = source.GetComponent<MeshFilter>();
        Mesh mesh = sourceFilter.sharedMesh;
        Material[] materials = source.sharedMaterials;
        int[] glassSlots = Enumerable.Range(0, materials.Length).Where(slot => materials[slot] != null &&
            materials[slot].name.IndexOf("ext_glass", StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
        int[] frameSlots = Enumerable.Range(0, materials.Length).Except(glassSlots).ToArray();
        if (mesh == null || mesh.subMeshCount != materials.Length || glassSlots.Length != 2 || frameSlots.Length != 1)
            throw new InvalidOperationException("The canopy is not one frame and two glass submeshes.");
        if (source.GetComponents<Component>().Any(component => component is Collider || component is Rigidbody || component is Joint))
            throw new InvalidOperationException("The canopy mesh shares its object with physics.");

        Mesh frameMesh = SubmeshCopy(mesh, frameSlots, "F117_Canopy_Frame_Mesh");
        Mesh glassMesh = SubmeshCopy(mesh, glassSlots, "F117_Canopy_Glass_Mesh");
        AssetDatabase.CreateAsset(frameMesh, materialsRoot + "/F117_Canopy_Frame_Mesh.asset");
        AssetDatabase.CreateAsset(glassMesh, materialsRoot + "/F117_Canopy_Glass_Mesh.asset");
        Material[] glassMaterials = glassSlots.Select(slot => materials[slot]).ToArray();

        MeshRenderer Glass(string name, int layer)
        {
            GameObject glassObject = new GameObject(name) { layer = layer };
            glassObject.transform.SetParent(source.transform.parent, false);
            glassObject.transform.localPosition = source.transform.localPosition;
            glassObject.transform.localRotation = source.transform.localRotation;
            glassObject.transform.localScale = source.transform.localScale;
            glassObject.AddComponent<MeshFilter>().sharedMesh = glassMesh;
            MeshRenderer renderer = glassObject.AddComponent<MeshRenderer>();
            EditorUtility.CopySerialized(source, renderer);
            renderer.sharedMaterials = glassMaterials;
            renderer.enabled = true;
            return renderer;
        }

        MeshRenderer exterior = Glass(CanopyGlassExteriorName, source.gameObject.layer);
        MeshRenderer interior = Glass(CanopyGlassInteriorName, CockpitLayer);
        interior.shadowCastingMode = ShadowCastingMode.Off;

        sourceFilter.sharedMesh = frameMesh;
        source.sharedMaterials = frameSlots.Select(slot => materials[slot]).ToArray();
        source.gameObject.name = CanopyFrameName;
        source.gameObject.layer = 0;
        return new Renderer[] { exterior, interior };
    }

    // Same vertex buffer, only the listed submeshes, in order.
    private static Mesh SubmeshCopy(Mesh source, int[] slots, string name)
    {
        Mesh mesh = UnityEngine.Object.Instantiate(source);
        mesh.name = name;
        int[][] triangles = slots.Select(slot => source.GetTriangles(slot)).ToArray();
        mesh.subMeshCount = slots.Length;
        for (int index = 0; index < slots.Length; index++)
            mesh.SetTriangles(triangles[index], index, false);
        mesh.RecalculateBounds();
        return mesh;
    }

    internal static bool IsPhysicsObject(GameObject gameObject) =>
        gameObject.GetComponents<Component>().Any(component =>
            component is Collider || component is Rigidbody || component is Joint ||
            component is CharacterController);

    // Solid cockpit parts stay on layer 0, so the main camera draws them with its SSAO and hull
    // shading. The overlay camera (layers 3 + 14, depth cleared) draws the interior glass on top;
    // a depth-only child on layer 3 of each part hides the glass that lies behind it.
    internal static readonly string[] GlassDepthSourceNames =
    {
        CanopyFrameName, "F117_Cockpit_Mesh", "F117_Tacscreen",
        F117StockSystems.MissileLampName, F117StockSystems.TerrainLampName
    };
    internal const string GlassDepthSuffix = "_GlassDepth";
    internal const string GlassDepthMaterialName = "F117_Canopy_GlassDepth";
    internal const string GlassDepthTemplateMaterialName = "ext_glass_clear_B";
    internal const int GlassDepthRenderQueue = (int)RenderQueue.Transparent - 10;

    // Call after F117Skin.ApplyToAircraft, once every source renderer has its final materials.
    internal static string AddGlassDepthTwins(GameObject root, string materialsRoot)
    {
        string[] physicsOnCockpitLayer = root.GetComponentsInChildren<Transform>(true)
            .Where(t => t.gameObject.layer == CockpitLayer && IsPhysicsObject(t.gameObject))
            .Select(t => t.name).ToArray();
        if (physicsOnCockpitLayer.Length != 0)
            throw new InvalidOperationException("Physics objects on the cockpit-only layer 3: " + string.Join(", ", physicsOnCockpitLayer));

        Renderer exteriorGlass = RequireUniqueNamedComponent<Renderer>(root, CanopyGlassExteriorName);
        Material[] templates = exteriorGlass.sharedMaterials
            .Where(material => material != null &&
                material.name.EndsWith(GlassDepthTemplateMaterialName, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (templates.Length != 1)
            throw new InvalidOperationException("The exterior canopy glass has no single " + GlassDepthTemplateMaterialName +
                " material (" + string.Join(", ", exteriorGlass.sharedMaterials.Select(m => m == null ? "null" : m.name)) + ").");
        Material depthMaterial = CreateGlassDepthMaterial(templates[0], materialsRoot);

        Component aircraft = root.GetComponent(FindRuntimeType("Aircraft"))
            ?? throw new InvalidOperationException("The F-117 root has no Aircraft.");
        var twins = new List<UnityEngine.Object>();
        var summary = new List<string>();
        foreach (string name in GlassDepthSourceNames)
        {
            Renderer source = RequireUniqueNamedComponent<Renderer>(root, name);
            if (source.gameObject.layer != 0)
                throw new InvalidOperationException(name + " is on layer " + source.gameObject.layer + "; the main camera draws it only on layer 0.");
            twins.Add(AddGlassDepthTwin(source, depthMaterial, materialsRoot, out string excluded));
            summary.Add(name + (excluded.Length == 0 ? string.Empty : " without " + excluded));
        }

        SerializedObject data = new SerializedObject(aircraft);
        SerializedProperty cockpit = data.FindProperty("cockpitRenderers")
            ?? throw new InvalidOperationException("Aircraft has no cockpitRenderers.");
        UnityEngine.Object[] listed = Enumerable.Range(0, cockpit.arraySize)
            .Select(index => cockpit.GetArrayElementAtIndex(index).objectReferenceValue).ToArray();
        SetObjectArray(data, "cockpitRenderers", listed.Concat(twins).ToArray());
        data.ApplyModifiedPropertiesWithoutUndo();
        return "F-117 glass depth twins on layer 3: " + string.Join("; ", summary) + ".";
    }

    // A copy of the exterior glass material (same shader and keywords, so no new variant) that
    // writes depth and no colour: Blend Zero One, ZWrite on, back faces culled, queue below the glass.
    internal const string GlassDepthShaderName = "F117/CanopyGlassDepth";

    // Depth only, no colour, drawn just before the glass by the cockpit overlay camera. It is our
    // own shader, not URP/Lit: URP/Lit's material validation runs on every load and turns depth
    // writing off for any transparent material, which would let the glass show through again.
    private const string GlassDepthShaderSource =
@"Shader ""F117/CanopyGlassDepth""
{
    SubShader
    {
        Tags { ""RenderPipeline"" = ""UniversalPipeline"" ""RenderType"" = ""Transparent"" ""Queue"" = ""Transparent-10"" ""IgnoreProjector"" = ""True"" }
        Pass
        {
            Name ""GlassDepth""
            Tags { ""LightMode"" = ""UniversalForward"" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include ""Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl""

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                return 0;
            }
            ENDHLSL
        }
    }
}
";

    private static Material CreateGlassDepthMaterial(Material glass, string materialsRoot)
    {
        string shaderPath = materialsRoot + "/F117_CanopyGlassDepth.shader";
        File.WriteAllText(Path.GetFullPath(shaderPath), GlassDepthShaderSource.Replace("\r\n", "\n"));
        AssetDatabase.ImportAsset(shaderPath, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
        Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
        if (shader == null || shader.name != GlassDepthShaderName || ShaderUtil.ShaderHasError(shader) || !shader.isSupported)
            throw new InvalidOperationException(GlassDepthShaderName + " did not compile.");

        string path = materialsRoot + "/" + GlassDepthMaterialName + ".mat";
        var material = new Material(shader) { name = GlassDepthMaterialName, renderQueue = GlassDepthRenderQueue };
        AssetDatabase.CreateAsset(material, path);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
        material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (!IsGlassDepthMaterial(material, glass))
            throw new InvalidOperationException(GlassDepthMaterialName + " is not the depth-only material after import: shader " +
                (material == null || material.shader == null ? "none" : material.shader.name) + ", queue " +
                (material == null ? -1 : material.renderQueue) + " (glass " + glass.renderQueue + ").");
        return material;
    }

    internal static bool IsGlassDepthMaterial(Material material, Material glass) =>
        material != null && glass != null && material.shader != null && material.shader.name == GlassDepthShaderName &&
        material.renderQueue == GlassDepthRenderQueue && material.renderQueue < glass.renderQueue;

    // Opaque slots only: transparent submeshes (decals, gauge glass, HUD glass, HUD) must not write
    // depth, or the canopy tint would vanish behind them. A part with no opaque slot at all (a lamp
    // card with a blended game material) is solid as a whole and keeps every slot.
    internal static int[] GlassDepthSlots(Renderer source, int subMeshCount) =>
        Enumerable.Range(0, Math.Min(source.sharedMaterials.Length, subMeshCount))
            .Where(slot => IsOpaqueMaterial(source.sharedMaterials[slot])).ToArray() is int[] opaque && opaque.Length > 0
            ? opaque
            : Enumerable.Range(0, Math.Min(source.sharedMaterials.Length, subMeshCount)).ToArray();

    internal static bool IsOpaqueMaterial(Material material) =>
        material != null && material.renderQueue <= (int)RenderQueue.GeometryLast &&
        !material.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT") &&
        !(material.HasProperty("_Surface") && material.GetFloat("_Surface") > 0.5f);

    // Shape only, for a twin that draws no colour: positions and the kept slots' triangles, one
    // submesh per kept slot, and only the vertices those slots use (no normals, UVs or tangents).
    private static Mesh DepthOnlyCopy(Mesh source, int[] slots, string name)
    {
        Vector3[] positions = source.vertices;
        var remap = new Dictionary<int, int>();
        var vertices = new List<Vector3>();
        var submeshes = new List<int>[slots.Length];
        for (int index = 0; index < slots.Length; index++)
        {
            int[] triangles = source.GetTriangles(slots[index]);
            var mapped = new List<int>(triangles.Length);
            foreach (int vertex in triangles)
            {
                if (!remap.TryGetValue(vertex, out int target))
                {
                    target = vertices.Count;
                    remap.Add(vertex, target);
                    vertices.Add(positions[vertex]);
                }
                mapped.Add(target);
            }
            submeshes[index] = mapped;
        }
        var mesh = new Mesh
        {
            name = name,
            indexFormat = vertices.Count > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16
        };
        mesh.SetVertices(vertices);
        mesh.subMeshCount = slots.Length;
        for (int index = 0; index < slots.Length; index++)
            mesh.SetTriangles(submeshes[index], index, false);
        mesh.RecalculateBounds();
        return mesh;
    }

    private static Renderer AddGlassDepthTwin(Renderer source, Material depthMaterial, string materialsRoot, out string excluded)
    {
        MeshFilter sourceFilter = source.GetComponent<MeshFilter>();
        if (!(source is MeshRenderer) || sourceFilter == null || sourceFilter.sharedMesh == null)
            throw new InvalidOperationException(source.name + " is not a mesh renderer with a mesh.");
        if (source.transform.Cast<Transform>().Any(child => child.name == source.name + GlassDepthSuffix))
            throw new InvalidOperationException(source.name + " already has a glass depth child.");
        Mesh mesh = sourceFilter.sharedMesh;
        int[] slots = GlassDepthSlots(source, mesh.subMeshCount);
        excluded = string.Join(", ", Enumerable.Range(0, source.sharedMaterials.Length).Except(slots)
            .Select(slot => slot + " " + (source.sharedMaterials[slot] == null ? "null" : source.sharedMaterials[slot].name)));
        Mesh depthMesh = mesh;
        if (slots.Length != mesh.subMeshCount)
        {
            depthMesh = DepthOnlyCopy(mesh, slots, source.name + GlassDepthSuffix + "_Mesh");
            AssetDatabase.CreateAsset(depthMesh, materialsRoot + "/" + depthMesh.name + ".asset");
        }

        GameObject twin = new GameObject(source.name + GlassDepthSuffix) { layer = CockpitLayer };
        twin.transform.SetParent(source.transform, false);
        twin.AddComponent<MeshFilter>().sharedMesh = depthMesh;
        MeshRenderer renderer = twin.AddComponent<MeshRenderer>();
        renderer.sharedMaterials = Enumerable.Repeat(depthMaterial, depthMesh.subMeshCount).ToArray();
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
        renderer.enabled = true;
        return renderer;
    }
}
