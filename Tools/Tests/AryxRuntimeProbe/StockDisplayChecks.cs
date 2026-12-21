using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NuclearOption.PhysicalHUD;
using UnityEngine;
using UnityEngine.UI;

// The aircraft file carries its own cockpit screen, HUD gauges, damage diagram,
// warning lights and nav lights, wired the way stock aircraft are. The game
// instantiates the screen and HUD for a local player only, and a headless run has
// none, so these checks read the prefab data a spawn would use; nothing is drawn.
internal static class StockDisplayChecks
{
    private static readonly string[] DiagramSections =
    {
        "F117A_Nighthawk", "F117_Wing_Left", "F117_Wing_Right",
        "F117_Elevon_L_Inner", "F117_Elevon_L_Outer",
        "F117_Elevon_R_Inner", "F117_Elevon_R_Outer",
        "F117_Rudder_L", "F117_Rudder_R",
        "F117_Engine_Left", "F117_Engine_Right"
    };

    private static string Name(UnityEngine.Object value) => value == null ? "<none>" : value.name;
    private static object Get(object owner, string name) => AccessTools.Field(owner.GetType(), name).GetValue(owner);
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception("Aircraft file displays: " + message);
    }

    internal static void Run(AircraftDefinition definition, Aircraft source, List<string> lines)
    {
        var parameters = definition.aircraftParameters;
        var donor = (AircraftDefinition)Encyclopedia.Lookup["Darkreach"];
        var donorCockpit = donor.unitPrefab.GetComponentInChildren<Cockpit>(true);

        // Cockpit screen: the aircraft file's own copy, its engine readouts named for the F-117.
        var cockpit = source.GetComponentInChildren<Cockpit>(true);
        Require(cockpit != null, "the prefab has no cockpit");
        var screen = (GameObject)Get(cockpit, "tacScreenUIPrefab");
        Require(screen != null && screen.GetComponent<TacScreen>() != null,
            "cockpit screen prefab " + Name(screen) + " has no TacScreen");
        Require(screen != (GameObject)Get(donorCockpit, "tacScreenUIPrefab"),
            "cockpit screen is the stock SFB-81 prefab, not the aircraft file's own");
        var readouts = screen.GetComponentsInChildren<EngineTelemetry>(true)
            .ToDictionary(readout => readout.name, readout => (string)Get(readout, "engineName"));
        Require(readouts.Count == 2 && readouts.TryGetValue("engL", out string left) && left == "F117_Engine_Left" &&
            readouts.TryGetValue("engR", out string right) && right == "F117_Engine_Right",
            "engine readouts look for " + string.Join(", ", readouts.Select(pair => pair.Key + "=" + pair.Value)));
        // THREATS card: every object the plugin drives, and the plugin's hook on the screen.
        var threats = screen.transform.Find("Canvas/F117Threats");
        Require(threats != null, "cockpit screen has no Canvas/F117Threats");
        var threatParts = new List<string> { "Title", "Rcs", "TagBox", "Tag", "Header/Radar", "Header/Visual",
            "Header/IR", "Header/Dist", "Rule" };
        for (int i = 0; i < 4; i++)
            threatParts.AddRange(new[] { "Name", "RadarBox", "Radar", "VisualBox", "Visual", "IRBox", "IR", "Dist" }
                .Select(part => "Row" + i + "/" + part));
        var threatMissing = threatParts.Where(part => threats.Find(part) == null).ToList();
        Require(threatMissing.Count == 0, "THREATS card lacks " + string.Join(", ", threatMissing));
        var screenHook = Harmony.GetPatchInfo(AccessTools.Method(typeof(TacScreen), nameof(TacScreen.Initialize)));
        Require(screenHook != null && screenHook.Postfixes.Any(patch =>
                patch.PatchMethod.DeclaringType != null && patch.PatchMethod.DeclaringType.Name == "F117ThreatsCardPatch"),
            "the plugin's THREATS card hook is not on TacScreen.Initialize");
        lines.Add("PASS THREATS card: " + threatParts.Count + " objects present, plugin hook attached");

        foreach (string engine in new[] { "F117_Engine_Left", "F117_Engine_Right" })
            Require(source.GetComponentsInChildren<Transform>(true)
                    .Any(item => item.name == engine && item.GetComponent<IEngine>() != null),
                "no engine part named " + engine);

        // HUD gauges: own copies, without the SFB-81's airbrake indication.
        Require(parameters.HUDExtras != null && parameters.HUDExtras.GetComponent<HUDAppManager>() != null &&
            parameters.HUDExtras != donor.aircraftParameters.HUDExtras,
            "HUD gauges are " + Name(parameters.HUDExtras));
        Require(parameters.physicalHUDExtras != null &&
            parameters.physicalHUDExtras.GetComponent<PhysicalHUDAppManager>() != null &&
            parameters.physicalHUDExtras != donor.aircraftParameters.physicalHUDExtras,
            "3D HUD gauges are " + Name(parameters.physicalHUDExtras));
        var throttles = parameters.HUDExtras.GetComponentsInChildren<ThrottleGauge>(true);
        var physicalThrottles = parameters.physicalHUDExtras.GetComponentsInChildren<PhysicalThrottleGauge>(true);
        Require(throttles.All(gauge => !(bool)Get(gauge, "airbrake")) &&
            physicalThrottles.All(gauge => !(bool)Get(gauge, "airbrake")),
            "a throttle gauge still announces an airbrake");

        // Damage diagram: every section wired to the part of the same name.
        var status = parameters.StatusDisplay == null ? null : parameters.StatusDisplay.GetComponent<StatusDisplay>();
        Require(status != null, "damage diagram prefab " + Name(parameters.StatusDisplay) + " has no StatusDisplay");
        var background = (Image)Get(status, "aircraftBackground");
        Require(background != null && background.sprite != null, "damage diagram has no aircraft silhouette");
        var sections = (List<PartStatusDisplay>)Get(status, "statusDisplays");
        var partNames = new HashSet<string>(source.GetComponentsInChildren<UnitPart>(true).Select(part => part.name));
        Require(sections != null && sections.Count == DiagramSections.Length &&
            sections.Select(section => Name(section.partImage)).OrderBy(n => n, StringComparer.Ordinal)
                .SequenceEqual(DiagramSections.OrderBy(n => n, StringComparer.Ordinal)) &&
            sections.All(section => section.partImage.sprite != null && partNames.Contains(section.partImage.name) &&
                Mathf.Approximately(section.redStatusThreshold, 35f)),
            "damage diagram sections are " + (sections == null ? "<none>" :
                string.Join(", ", sections.Select(section => Name(section.partImage)))));
        var indicators = (List<GameObject>)Get(status, "failureIndicators");
        Require(indicators != null && indicators.Select(Name).Contains("LEFT ENGINE FIRE") &&
            indicators.Select(Name).Contains("RIGHT ENGINE FIRE"),
            "engine fire indicators are missing from the damage diagram");

        // Warning lights and nav lights: one of each, as on stock aircraft.
        var warnings = source.GetComponentsInChildren<CockpitWarningLights>(true);
        Require(warnings.Length == 1 && (Aircraft)Get(warnings[0], "aircraft") == source,
            "expected one CockpitWarningLights bound to the aircraft, found " + warnings.Length);
        Require(source.GetComponentsInChildren<NavLights>(true).Length == 1, "expected one NavLights component");
        // BootHandler only runs the cockpit start-up (which hides the 3D HUD loading panel) with this speaker.
        var speakers = source.GetComponentsInChildren<TacScreenAudioSource>(true);
        Require(speakers.Length == 1 && speakers[0].source != null && speakers[0].source.gameObject == speakers[0].gameObject,
            "expected one TacScreenAudioSource with its AudioSource, found " + speakers.Length);

        // Target camera: the plugin swaps the stock picture texture for its own 1080 x 720 one on
        // the camera pair and on every cockpit picture that shows the stock texture.
        var cameraPair = GameAssets.i.targetCam.GetComponentsInChildren<Camera>(true);
        var stockPicture = cameraPair.Length == 0 ? null : cameraPair[0].targetTexture;
        Require(stockPicture != null && stockPicture.width * 2 == stockPicture.height * 3,
            "target camera prefab draws into " + Name(stockPicture) + ", not a 3:2 texture");
        foreach (string field in new[] { "targetCamDisplay", "landingCamDisplay" })
        {
            var display = (GameObject)Get(screen.GetComponent<TacScreen>(), field);
            Require(display != null && display.GetComponentsInChildren<RawImage>(true)
                    .Any(picture => picture.texture == stockPicture),
                "TacScreen." + field + " shows no picture on " + Name(stockPicture));
        }

        lines.Add("PASS aircraft file displays: own cockpit screen reads F117_Engine_Left/Right; own HUD gauges " +
            "without airbrake; " + sections.Count + "-section damage diagram with engine fire indicators; " +
            "warning lights, nav lights and start-up speaker present");
    }
}
