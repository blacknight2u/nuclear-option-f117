using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

// Exercise the shipped controller against an inactive copy of the real prefab.
// Gear compression/velocity are fixture inputs; this is not a flight simulation.
// The chute doors are the game's BayDoor; their FixedUpdate is stepped by hand
// because an inactive copy runs no physics loop.
internal static class AutomaticChuteChecks
{
    private static readonly System.Reflection.FieldInfo OpenTimer = AccessTools.Field(typeof(BayDoor), "openTimer");
    private static readonly System.Reflection.FieldInfo OpenAmount = AccessTools.Field(typeof(BayDoor), "openAmount");
    private static readonly System.Reflection.MethodInfo DoorFixedUpdate = AccessTools.Method(typeof(BayDoor), "FixedUpdate");
    private static readonly System.Reflection.FieldInfo GearFold = AccessTools.Field(typeof(LandingGear), "foldAmount");
    private static object Get(object owner, string name) => AccessTools.Field(owner.GetType(), name).GetValue(owner);
    private static void Set(object owner, string name, object value) => AccessTools.Field(owner.GetType(), name).SetValue(owner, value);
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception("Automatic chute: " + message);
    }

    internal static void Run(Aircraft source, List<string> lines)
    {
        var parent = new GameObject("InactiveF117ChuteFixture");
        parent.SetActive(false);
        var copy = UnityEngine.Object.Instantiate(source.gameObject, parent.transform);
        copy.transform.localPosition = Vector3.zero;
        copy.transform.localRotation = Quaternion.identity;
        var aircraft = copy.GetComponent<Aircraft>();
        var type = AccessTools.TypeByName("Blacknight2u.F117Nighthawk.F117RuntimeController");
        var controller = copy.GetComponent(type) ?? copy.AddComponent(type);
        AccessTools.Method(type, "Initialize").Invoke(controller, new object[] { aircraft });
        var body = FixtureBody.Create("F117ChuteFixtureBody");
        Set(controller, "body", body);
        Require((bool)Get(controller, "chuteAvailable"), "real prefab chute geometry was unavailable");
        var doors = (BayDoor[])Get(controller, "chuteDoors");
        var listed = new HashSet<BayDoor>(aircraft.weaponManager.hardpointSets
            .Where(set => set?.hardpoints != null).SelectMany(set => set.hardpoints)
            .Where(hardpoint => hardpoint?.bayDoors != null).SelectMany(hardpoint => hardpoint.bayDoors));
        Require(doors.Length == 2 && doors.All(door => door != null && !listed.Contains(door)) &&
            doors.Select(door => door.name).SequenceEqual(new[] { "F117_ChuteDoor_Left", "F117_ChuteDoor_Right" }),
            "chute doors are not two BayDoors outside every hardpoint's door list");
        var bays = (BayDoor[][])Get(controller, "weaponBays");
        Require((bool)Get(controller, "stealthAvailable") && bays.Length == 2 &&
            bays.All(bay => bay.Length > 0 && bay.All(listed.Contains)) && !bays[0].Intersect(bays[1]).Any(),
            "stealth did not find two weapon bays from the hardpoint door lists");
        // The dense no-jammer set (set 3) fires through the same two bays: each of its hardpoints lists one bay's doors.
        var dense = aircraft.weaponManager.hardpointSets.Length > 3 ? aircraft.weaponManager.hardpointSets[3] : null;
        Func<Hardpoint, int> bayOf = hardpoint => hardpoint.bayDoors == null || hardpoint.bayDoors.Length == 0 ? -1
            : hardpoint.bayDoors.All(bays[0].Contains) ? 0 : hardpoint.bayDoors.All(bays[1].Contains) ? 1 : -1;
        Require(dense != null && dense.hardpoints.Count == 2 && bayOf(dense.hardpoints[0]) >= 0 && bayOf(dense.hardpoints[1]) >= 0 &&
            bayOf(dense.hardpoints[0]) != bayOf(dense.hardpoints[1]),
            "the dense set's two hardpoints do not each fire through one of the two weapon bays");
        string stealth = CheckStealthSignature(type, controller, aircraft, bays);
        var chute = copy.GetComponentsInChildren<Transform>(true).First(item => item.name == "F117_DragChute");
        var fullScale = (Vector3)Get(controller, "chuteFullScale");
        Action physics = () => { foreach (var door in doors) DoorFixedUpdate.Invoke(door, null); };
        var nose = (LandingGear)Get(controller, "noseGear");
        var mains = (LandingGear[])Get(controller, "mainGears");
        var gears = mains.Concat(new[] { nose }).ToArray();
        var update = AccessTools.Method(type, "Update");
        Action step = () => update.Invoke(controller, null);
        Func<bool> deployed = () => (bool)Get(controller, "deployed");
        Action reset = () =>
        {
            foreach (string field in new[] { "deployed", "spent", "wasAirborne", "landingRollArmed",
                "previousMainGearContact", "noseGearBroken", "brokenGearTouchdown" }) Set(controller, field, false);
            Set(controller, "brokenMainGearCount", 0);
            Set(controller, "airborneEvidenceTime", 0f);
            aircraft.gearState = LandingGear.GearState.LockedExtended;
            aircraft.radarAlt = 0f;
            FixtureBody.SetVelocity(body, Vector3.forward * 72f);
            foreach (var gear in gears) Set(gear, "compressionDistance", .05f);
        };

        reset();
        step();
        Require(!deployed(), "spawn/taxi contact deployed the chute without prior flight");
        aircraft.radarAlt = 20f;
        foreach (var gear in gears) Set(gear, "compressionDistance", 0f);
        step();
        Require(!deployed() && (bool)Get(controller, "wasAirborne"), "airborne arming failed");
        aircraft.radarAlt = 0f;
        foreach (var gear in mains) Set(gear, "compressionDistance", .05f);
        step();
        Require(!deployed(), "main-wheel contact deployed before nose-wheel support");
        Set(nose, "compressionDistance", .05f);
        step();
        Require(deployed(), "valid touchdown failed to deploy without a brake command");
        Require(doors.All(door => door.enabled && (float)OpenTimer.GetValue(door) > 0f),
            "deployment did not call OpenDoor on both chute doors");
        // Step physics for up to 5 s of fixed time, whatever the fixed step is.
        int fixedSteps = Mathf.CeilToInt(5f / Time.fixedDeltaTime);
        for (int i = 0; i < fixedSteps && !doors.All(door => (float)OpenAmount.GetValue(door) >= 1f); i++) { physics(); step(); }
        Require(deployed() && doors.All(door => (float)OpenAmount.GetValue(door) >= 1f),
            "held chute doors did not reach fully open");
        Require(chute.gameObject.activeSelf && Vector3.Distance(chute.localScale, fullScale) < 0.0001f,
            "chute is not shown at full size behind open doors");
        FixtureBody.SetVelocity(body, Vector3.forward * 10f);
        step();
        Require(!deployed() && (bool)Get(controller, "spent"), "low-speed jettison failed");
        Require(!chute.gameObject.activeSelf, "jettisoned chute is still shown");
        for (int i = 0; i < fixedSteps && !doors.All(door => (float)OpenTimer.GetValue(door) <= 0f); i++) { physics(); step(); }
        Require(doors.All(door => (float)OpenTimer.GetValue(door) <= 0f),
            "chute doors are still held open after the jettison");
        aircraft.radarAlt = 20f;
        foreach (var gear in gears) Set(gear, "compressionDistance", 0f);
        FixtureBody.SetVelocity(body, Vector3.forward * 72f);
        step();
        aircraft.radarAlt = 0f;
        foreach (var gear in gears) Set(gear, "compressionDistance", .05f);
        step();
        Require(!deployed(), "spent chute redeployed after another touchdown");
        lines.Add("PASS automatic chute: airborne -> mains -> nose deploys without brakes; taxi excluded; jettison and single-use retained; " +
            "chute BayDoors held open while deployed and released at jettison; two weapon bays from the hardpoint door lists " +
            "(the dense set fires through both); " + stealth);

        Action arm = () => { reset(); Set(controller, "wasAirborne", true); };
        arm();
        FixtureBody.SetVelocity(body, Vector3.forward * 115f);
        step();
        Require(!deployed(), "overspeed touchdown deployed");
        FixtureBody.SetVelocity(body, Vector3.forward * 72f);
        step();
        Require(deployed(), "armed rollout did not deploy after slowing into range");
        arm();
        FixtureBody.SetVelocity(body, Quaternion.Euler(0f, 20f, 0f) * Vector3.forward * 72f);
        step();
        Require(!deployed(), "misaligned touchdown deployed");
        FixtureBody.SetVelocity(body, Vector3.forward * 72f);
        step();
        Require(deployed(), "armed rollout did not deploy after alignment");
        arm();
        FixtureBody.SetVelocity(body, new Vector3(0f, -7f, 72f));
        step();
        Require(!deployed(), "excessive sink rate deployed");
        FixtureBody.SetVelocity(body, Vector3.forward * 72f);
        step();
        Require(deployed(), "settled touchdown did not deploy");
        arm();
        aircraft.radarAlt = 5f;
        step();
        Require(!deployed(), "high radar altitude deployed despite fixture wheel contact");
        arm();
        aircraft.gearState = LandingGear.GearState.LockedRetracted;
        step();
        Require(!deployed(), "retracted gear deployed");
        arm();
        FixtureBody.SetVelocity(body, Vector3.forward * 24f);
        step();
        Require(!deployed(), "below-minimum touchdown speed armed deployment");
        arm();
        Set(mains[0], "compressionDistance", 0f);
        step();
        Require(!deployed(), "one unsupported main wheel deployed");
        lines.Add("PASS automatic chute: speed, alignment, sink-rate, altitude and gear-contact gates retained");

        arm();
        Set(nose, "compressionDistance", 0f);
        AccessTools.Method(type, "OnLandingGearBreak").Invoke(controller, new object[] { nose });
        step();
        Require(deployed(), "confirmed nose-gear break lost touchdown evidence");
        lines.Add("PASS automatic chute: damaged-gear touchdown fallback retained");
        FixtureBody.Release(body);
        // Leave the fixture inactive until the isolated test process exits.
    }

    // The stealth signature the controller writes over aircraft.RCS every LateUpdate: clean 5e-7, plus 0.04 per
    // bay by the widest-open of its parts (door, rod and actuator are separate BayDoors of one bay and count
    // once), plus 0.05 for fully deployed gear. Door and gear positions are set by hand on the inactive copy.
    private static string CheckStealthSignature(Type type, Component controller, Aircraft aircraft, BayDoor[][] bays)
    {
        const float clean = 0.0000005f, bay = 0.04f, gear = 0.05f;
        var update = AccessTools.Method(type, "UpdateStealthSignature");
        var gears = (LandingGear[])Get(controller, "landingGears");
        Require(gears != null && gears.Length == 3, "stealth: expected 3 landing gears, found " + (gears == null ? 0 : gears.Length));
        var doors = bays.SelectMany(item => item).ToArray();
        var savedFold = gears.Select(item => (float)GearFold.GetValue(item)).ToArray();
        var savedOpen = doors.Select(item => (float)OpenAmount.GetValue(item)).ToArray();
        var savedState = aircraft.gearState;
        Action<float> deployGear = amount => { foreach (var item in gears) GearFold.SetValue(item, 1f - amount); };
        Action<IEnumerable<BayDoor>, float> open = (parts, amount) => { foreach (var door in parts) OpenAmount.SetValue(door, amount); };
        Action<float, string> expect = (value, situation) =>
        {
            update.Invoke(controller, null);
            Require(Mathf.Abs(aircraft.RCS - value) < 1e-6f, "stealth: RCS with " + situation + " is " +
                aircraft.RCS.ToString("R") + ", expected " + value.ToString("R"));
        };
        try
        {
            aircraft.gearState = LandingGear.GearState.LockedRetracted;
            deployGear(0f);
            open(doors, 0f);
            expect(clean, "gear up and both bays closed");
            open(new[] { bays[0][0] }, 1f);
            expect(clean + bay, "one part of bay 1 open");
            open(bays[0], 1f);
            expect(clean + bay, "every part of bay 1 open");
            open(bays[1], 0.5f);
            expect(clean + bay + 0.5f * bay, "bay 1 open and bay 2 half open");
            open(bays[1], 1f);
            expect(clean + 2f * bay, "both bays open");
            open(doors, 0f);
            aircraft.gearState = LandingGear.GearState.LockedExtended;
            deployGear(1f);
            expect(clean + gear, "gear down and both bays closed");
        }
        finally
        {
            for (int i = 0; i < gears.Length; i++) GearFold.SetValue(gears[i], savedFold[i]);
            for (int i = 0; i < doors.Length; i++) OpenAmount.SetValue(doors[i], savedOpen[i]);
            aircraft.gearState = savedState;
        }
        return "RCS clean 5E-07, +0.04 per open bay counted once over its " + string.Join("+", bays.Select(item => item.Length)) +
            " door parts, +0.05 gear down";
    }
}
