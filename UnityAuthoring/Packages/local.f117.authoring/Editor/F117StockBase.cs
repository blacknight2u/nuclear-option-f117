using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Audio;
using static F117AuthoringUtil;

// The stock aircraft the F-117 is assembled on, and the stock values and references the build
// uses. Nothing in the build reads a file outside the game placeholders and the F-117 mod folder.
internal static class F117StockBase
{
    // FS-12 Revoker. Of the stock jets it is the only one whose prefab holds exactly one of every
    // system the assembler keeps: one Pilot, Canopy, Radar, RadarLocator, LaserDesignator,
    // TargetCam, TargetDetector, PowerSupply, FlareEjector, WeaponManager, Cockpit, ControlsFilter,
    // AutopilotPlane, NetworkIdentity and AircraftNetworkTransform. The T/A-30 has no RadarLocator
    // and two pilots and canopies; the SFB-81 has no LaserDesignator, two pilots and three canopies.
    internal const string ScaffoldAircraft = "Fighter1";

    internal static readonly string[] SingleSystems =
    {
        "Aircraft", "NetworkIdentity", "AircraftNetworkTransform", "TargetCam", "TargetDetector",
        "AutopilotPlane", "ControlsFilter", "LaserDesignator", "WeaponManager", "RadarLocator",
        "Cockpit", "Canopy", "Pilot", "PowerSupply", "FlareEjector"
    };

    private const string SkinShaderName = "Shader Graphs/AircraftSkin";
    private const string EffectsMixerGroupName = "Effects_General";

    private sealed class GameReference
    {
        internal readonly string Component;
        internal readonly string Field;
        internal readonly string Asset;
        internal readonly string AssetType;

        internal GameReference(string component, string field, string asset, string assetType)
        {
            Component = component;
            Field = field;
            Asset = asset;
            AssetType = assetType;
        }
    }

    // The references the published bundle received through hand-copied manifest patches.
    private static readonly GameReference[] GameReferences =
    {
        new GameReference("Aircraft", "scrapeSound", "runway scrape", "AudioClip"),
        new GameReference("FuelTank", "leakEffect", "fuelLeak", "GameObject"),
        new GameReference("FuelTank", "fireEffect", "fire_med", "GameObject"),
        new GameReference("FuelTank", "fireball", "fireball_large", "GameObject"),
        new GameReference("Canopy", "ejectSound", "ejectionSeat", "AudioClip"),
        new GameReference("FlareEjector", "displayImage", "weaponicon_flares", "Sprite"),
        new GameReference("FlareEjector", "flarePrefab", "IRFlare", "GameObject"),
        new GameReference("FlareEjector", "ejectionSound", "flare1", "AudioClip"),
        new GameReference("ChaffEjector", "displayImage", "weaponicon_radarJammer", "Sprite"),
        new GameReference("ChaffEjector", "ejectionSound", "flare1", "AudioClip"),
        new GameReference("LandingGear", "foldSound", "gearfold", "AudioClip"),
        new GameReference("LandingGear", "latchSound", "latch1", "AudioClip"),
        new GameReference("JetNozzle", "failureEffect", "turbineFIre", "GameObject")
    };

    internal static GameObject Scaffold()
    {
        Type aircraftType = FindRuntimeType("Aircraft");
        GameObject prefab = F117Blueprinter.GameAsset<GameObject>(ScaffoldAircraft,
            candidate => candidate.GetComponent(aircraftType) != null);
        string[] problems = SingleSystems
            .Select(type => type + "=" + FindComponents(prefab, type).Length)
            .Where(entry => !entry.EndsWith("=1", StringComparison.Ordinal))
            .ToArray();
        if (problems.Length > 0)
            throw new InvalidOperationException("The stock " + ScaffoldAircraft +
                " prefab no longer holds exactly one of each kept system: " + string.Join(", ", problems));
        if (FindComponents(prefab, "FuelTank").Length == 0 || FindComponents(prefab, "LandingGear").Length == 0)
            throw new InvalidOperationException("The stock " + ScaffoldAircraft + " prefab has no fuel tank or landing gear.");
        return prefab;
    }

    // The published hierarchy carries the electrical bus on its own object. The stock scaffold
    // keeps PowerSupply on the aircraft root, where the later renaming would hit the root itself.
    internal static void PrepareInstance(GameObject instance)
    {
        Component power = FindComponent(instance, "PowerSupply");
        Component aircraft = FindComponent(instance, "Aircraft");
        if (power == null || aircraft == null)
            throw new InvalidOperationException("The stock scaffold instance has no PowerSupply or Aircraft.");
        if (power.transform != instance.transform)
            return;
        GameObject host = Child(instance.transform, "F117_Electrical", Vector3.zero);
        Component moved = AddRuntimeComponent(host, "PowerSupply");
        EditorUtility.CopySerialized(power, moved);
        UnityEngine.Object.DestroyImmediate(power, true);
        SerializedObject data = new SerializedObject(aircraft);
        Set(data, "powerSupply", moved);
        data.ApplyModifiedPropertiesWithoutUndo();
    }

    // A stock material that uses the game's AircraftSkin shader, taken from the scaffold itself.
    internal static Material AircraftSkinTemplate()
    {
        Material template = Scaffold().GetComponentsInChildren<Renderer>(true)
            .SelectMany(renderer => renderer.sharedMaterials)
            .Where(material => material != null && material.shader != null &&
                               material.shader.name == SkinShaderName && IsGameMainAsset(material))
            .OrderBy(material => AssetDatabase.GetAssetPath(material), StringComparer.Ordinal)
            .FirstOrDefault();
        if (template == null)
            throw new InvalidOperationException("The stock " + ScaffoldAircraft + " prefab has no " + SkinShaderName +
                " material that is the main object of a game placeholder.");
        return template;
    }

    internal static AudioMixerGroup EffectsMixerGroup()
    {
        Component power = FindComponent(Scaffold(), "PowerSupply");
        AudioSource source = power == null
            ? null
            : new SerializedObject(power).FindProperty("source")?.objectReferenceValue as AudioSource;
        AudioMixerGroup group = source == null ? null : source.outputAudioMixerGroup;
        if (group == null || group.name != EffectsMixerGroupName)
            throw new InvalidOperationException("The stock " + ScaffoldAircraft + " power supply does not play through " +
                EffectsMixerGroupName + ".");
        return group;
    }

    internal static Sprite HudAircraftIcon()
    {
        return (Sprite)F117Blueprinter.GameAsset("hudIcon_aircraft", "Sprite");
    }

    // Direct references to game placeholders; the Mod Builder turns each into a manifest patch.
    internal static void BindGameReferences(GameObject root)
    {
        foreach (GameReference reference in GameReferences)
        {
            Component[] owners = FindComponents(root, reference.Component);
            if (owners.Length == 0)
                throw new InvalidOperationException("The F-117 has no " + reference.Component + " for " + reference.Field + ".");
            UnityEngine.Object asset = F117Blueprinter.GameAsset(reference.Asset, reference.AssetType);
            foreach (Component owner in owners)
            {
                SerializedObject data = new SerializedObject(owner);
                Set(data, reference.Field, asset);
                data.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        AudioMixerGroup effects = EffectsMixerGroup();
        Component power = FindComponent(root, "PowerSupply");
        AudioSource bus = power == null
            ? null
            : new SerializedObject(power).FindProperty("source")?.objectReferenceValue as AudioSource;
        if (bus == null)
            throw new InvalidOperationException("The F-117 power supply has no audio source.");
        bus.clip = (AudioClip)F117Blueprinter.GameAsset("capacitor", "AudioClip");
        bus.outputAudioMixerGroup = effects;

        foreach (Component gear in FindComponents(root, "LandingGear"))
        {
            SerializedObject data = new SerializedObject(gear);
            foreach (string field in new[] { "tireNoiseSound", "tireSkidSound" })
            {
                AudioSource tire = Require(data, field).objectReferenceValue as AudioSource;
                if (tire == null)
                    throw new InvalidOperationException(gear.name + " has no " + field + " source.");
                tire.outputAudioMixerGroup = effects;
            }
        }
    }

    internal static IEnumerable<string> GameReferenceProblems(GameObject root)
    {
        foreach (GameReference reference in GameReferences)
            foreach (Component owner in FindComponents(root, reference.Component))
            {
                UnityEngine.Object value = new SerializedObject(owner).FindProperty(reference.Field)?.objectReferenceValue;
                if (value == null || !IsGameMainAsset(value) || !NameMatches(value, reference.Asset))
                    yield return owner.name + "." + reference.Component + "." + reference.Field + " is not the game " +
                        reference.AssetType + " '" + reference.Asset + "'";
            }
    }

    // Writes the published values onto the systems that come from the scaffold, so the
    // aircraft does not depend on what the stock scaffold happens to carry.
    internal static void ApplyShippedValues(GameObject root)
    {
        foreach (IGrouping<string, F117ShippedValues.V> group in F117ShippedValues.Scaffold.GroupBy(value => value.Type))
        {
            Component component = SingleOfType(root, group.Key);
            SerializedObject data = new SerializedObject(component);
            foreach (F117ShippedValues.V value in group)
            {
                SerializedProperty property = data.FindProperty(value.Property);
                if (property == null)
                    throw new InvalidOperationException(group.Key + " has no serialized property '" + value.Property + "'.");
                Write(property, value);
            }
            data.ApplyModifiedPropertiesWithoutUndo();
        }
    }

    internal static IEnumerable<string> ShippedValueProblems(GameObject root)
    {
        foreach (F117ShippedValues.V value in F117ShippedValues.Scaffold)
        {
            Component[] found = FindComponents(root, value.Type);
            string problem = found.Length != 1
                ? value.Type + " count " + found.Length
                : Compare(found[0], value);
            if (problem != null)
                yield return problem;
        }
        // Flight entries are found by the name of the object that owns the component, not by the
        // published path: the hinged model has no _Hinge_Axis/_Hinge wrappers, so the LandingGear
        // hosts (F117_Gear_<Side>_Sprung, same name as in the table) and the bay doors sit elsewhere.
        // The table has no foldDegrees, strutRotation, hingeAngle or hingeFoldMotion rows: those
        // angles are owned by the hinge file (F117Hinges) and use a different sign convention.
        foreach (F117ShippedValues.V value in F117ShippedValues.Flight)
        {
            if (value.Type == "LandingGear" && ChangedByHingedGear.Contains(value.Property))
                continue;
            if (value.Type == "AeroPart" && ChangedByHingedRudders.Contains(value.Path + "." + value.Property))
                continue;
            if (value.Type == "AeroPart" && ChangedByJammerCarve.Contains(value.Path + "." + value.Property))
                continue;
            string owner = value.Path.Length == 0 ? null : value.Path.Substring(value.Path.LastIndexOf('/') + 1);
            if (owner != null && FlightOwnerAliases.TryGetValue(owner, out string alias))
                owner = alias;
            Component[] candidates = (owner == null
                    ? root.GetComponents<Component>()
                    : root.GetComponentsInChildren<Transform>(true).Where(item => item.name == owner)
                        .SelectMany(item => item.GetComponents<Component>()).ToArray())
                .Where(item => item != null && item.GetType().Name == value.Type)
                .ToArray();
            Component component = candidates.Length == 1 ? candidates[0] : null;
            string problem = component == null
                ? value.Type + " on '" + (owner ?? "root") + "' (published '" + value.Path + "'): found " +
                  candidates.Length + ", expected 1"
                : Compare(component, value);
            if (problem != null)
                yield return problem;
        }
    }

    // LandingGear fields the hinged model sets differently from the table (generated, not edited),
    // so those rows are not compared: wheelRadius is the Slider height above the contact plane
    // (F117Hinges.CreateSuspensionFrames), maxCompression is set by the visible leg
    // (F117AircraftAssembler.NoseMaxCompression / MainMaxCompression). Both are checked by
    // F117ContractValidator and F117Hinges instead.
    private static readonly HashSet<string> ChangedByHingedGear = new HashSet<string>(StringComparer.Ordinal)
    {
        "wheelRadius", "maxCompression"
    };

    // Rudder centre of lift (x, y): the assembler takes it from the rudder mesh's bounds in the
    // hinge node's own frame, whose local X lies on the hinge line, so x and y differ from the table.
    // z is compared; the root-space points are pinned in F117ContractValidator (rudder force point).
    private static readonly HashSet<string> ChangedByHingedRudders = new HashSet<string>(StringComparer.Ordinal)
    {
        "F117_Rudder_L.centerOfLift.x", "F117_Rudder_L.centerOfLift.y",
        "F117_Rudder_R.centerOfLift.x", "F117_Rudder_R.centerOfLift.y"
    };

    // Central root AeroPart mass (path "" + ".mass") differs from the table: the jammer pod's mass
    // is on its own mount (F117AircraftAssembler.CentralAirframeMass). Pinned by
    // F117ContractValidator's central root contract instead.
    private static readonly HashSet<string> ChangedByJammerCarve = new HashSet<string>(StringComparer.Ordinal)
    {
        ".mass"
    };

    // Published owner name -> hinged-model owner name.
    private static readonly Dictionary<string, string> FlightOwnerAliases = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        { "F117_BayDoor_Left_Hinge", "F117_BayDoor_Left" },
        { "F117_BayDoor_Right_Hinge", "F117_BayDoor_Right" }
    };

    internal static bool IsGameMainAsset(UnityEngine.Object value)
    {
        string path = AssetDatabase.GetAssetPath(value);
        return !string.IsNullOrEmpty(path) && Blueprinter.BlueprinterAssets.IsGameAssetPath(path) &&
               (AssetDatabase.IsMainAsset(value) || value is AudioMixerGroup);
    }

    private static bool NameMatches(UnityEngine.Object value, string gameName)
    {
        string stem = System.IO.Path.GetFileNameWithoutExtension(AssetDatabase.GetAssetPath(value));
        return stem == gameName + Blueprinter.BlueprinterSettings.PlaceholderSuffix;
    }

    private static Component SingleOfType(GameObject root, string type)
    {
        Component[] found = FindComponents(root, type);
        if (found.Length != 1)
            throw new InvalidOperationException("Expected exactly one " + type + " on the F-117, found " + found.Length + ".");
        return found[0];
    }

    private static void Write(SerializedProperty property, F117ShippedValues.V value)
    {
        switch (property.propertyType)
        {
            case SerializedPropertyType.Float:
                property.doubleValue = property.type == "double" ? value.Number : (float)value.Number;
                break;
            case SerializedPropertyType.Integer:
            case SerializedPropertyType.Enum:
            case SerializedPropertyType.LayerMask:
                property.longValue = (long)value.Number;
                break;
            case SerializedPropertyType.Boolean:
                property.boolValue = value.Number != 0d;
                break;
            case SerializedPropertyType.String:
                property.stringValue = value.Text ?? string.Empty;
                break;
            default:
                throw new InvalidOperationException("Unsupported serialized type " + property.propertyType +
                    " for " + value.Type + "." + value.Property + ".");
        }
    }

    private static string Compare(Component component, F117ShippedValues.V value)
    {
        SerializedProperty property = new SerializedObject(component).FindProperty(value.Property);
        string label = value.Type + (value.Path.Length == 0 ? string.Empty : "@" + value.Path) + "." + value.Property;
        if (property == null)
            return label + " is not serialized";
        switch (property.propertyType)
        {
            case SerializedPropertyType.Float:
                double actual = property.doubleValue;
                double expected = property.type == "double" ? value.Number : (float)value.Number;
                return Math.Abs(actual - expected) <= 1e-5d * Math.Max(1d, Math.Abs(expected))
                    ? null
                    : label + " is " + actual.ToString("R") + ", published " + expected.ToString("R");
            case SerializedPropertyType.Integer:
            case SerializedPropertyType.Enum:
            case SerializedPropertyType.LayerMask:
                return property.longValue == (long)value.Number
                    ? null
                    : label + " is " + property.longValue + ", published " + (long)value.Number;
            case SerializedPropertyType.Boolean:
                return property.boolValue == (value.Number != 0d)
                    ? null
                    : label + " is " + property.boolValue + ", published " + (value.Number != 0d);
            case SerializedPropertyType.String:
                return property.stringValue == (value.Text ?? string.Empty)
                    ? null
                    : label + " is '" + property.stringValue + "', published '" + value.Text + "'";
            default:
                return label + " has unsupported serialized type " + property.propertyType;
        }
    }
}
