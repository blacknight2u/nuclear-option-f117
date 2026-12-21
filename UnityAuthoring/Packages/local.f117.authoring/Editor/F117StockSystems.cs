using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using static F117AuthoringUtil;

// Components that every stock aircraft carries and that game code reaches without checking
// whether they exist. The published F-117 had none of them:
//
//   CockpitWarningLights  PhysicalTerrainWarning.Initialize subscribes to
//                         aircraft.cockpitWarningLights.OnTerrainWarningOn. Only
//                         CockpitWarningLights.Awake sets that field, so without the component
//                         the 3D HUD set-up throws and the status display is never initialised.
//   NavLights             Aircraft.ToggleNavLights fetches GetComponentInChildren<NavLights>()
//                         and calls ToggleNavLights() on the result.
//   TacScreenAudioSource  BootHandler.Start runs the cockpit start-up only when it finds this
//                         speaker. Without it the boot never runs on a runway start, so the 3D
//                         HUD's loading panel (its placeholder app name) is never hidden.
//
// The lamp materials, the terrain clip and every light number are the ones on the stock scaffold
// aircraft. The census at the end compares the component types of the finished aircraft with
// the types every stock aircraft carries, so the next missing one fails the build.
internal static class F117StockSystems
{
    // ---- cockpit warning lamps ---------------------------------------------------------------

    internal const string WarningHostName = "F117_WarningLights";
    internal const string MissileLampName = "F117_MissileWarningLamp";
    internal const string TerrainLampName = "F117_TerrainWarningLamp";
    // Game materials: black base, emission (24, 0, 0) and (24, 5.7, 0).
    internal const string MissileLampMaterial = "CockpitWarningLight";
    internal const string TerrainLampMaterial = "TerrainWarningLight";
    internal const string TerrainClip = "terrain";
    private const string CockpitBodyName = "F117_Cockpit_Mesh";
    private const string CockpitEyeName = "F117_CockpitViewPoint";

    // Two bars on the frame above the tactical display, the terrain bar nearest the glass.
    private const float LampWidthShare = 0.9f;
    private const float LampGap = 0.004f;
    private const float TerrainLampHeight = 0.006f;
    private const float MissileLampHeight = 0.010f;
    // The bars sit this far in front of whatever cockpit surface lies behind them.
    private const float LampClearance = 0.002f;
    private const float LampSearchDepth = 0.06f;
    private const float LampMaxProud = 0.04f;

    // ---- navigation and landing lights -------------------------------------------------------

    internal const string LandingLightPrefix = "F117_LandingLight_";
    internal const string NavLightPrefix = "F117_NavLight_";
    private const string AdditionalLightData = "UnityEngine.Rendering.Universal.UniversalAdditionalLightData";
    // The stock aircraft has one 1000-unit landing lamp; the F-117 model has one on each main
    // gear brace, so each carries half.
    private const float LandingLightIntensity = 500f;
    private const float LandingLightRange = 1000f;
    private const float LandingLightSpotAngle = 30f;
    private const float LandingLightPitchDown = 6f;
    private const float NavLightIntensity = 2f;
    private const float NavLightRange = 10f;
    private const float NavLightInset = 0.10f;
    private static readonly Color NavLightRed = new Color(1f, 0.0265f, 0.01f, 1f);
    private static readonly Color NavLightGreen = new Color(0f, 1f, 0f, 1f);
    // NavLights.ControlledState
    private const int ControlNever = 0;
    private const int ControlAuto = 1;

    // ---- cockpit start-up speaker -----------------------------------------------------------

    internal const string TacScreenAudioName = "F117_TacScreenAudioSource";

    // ---- census ------------------------------------------------------------------------------

    // The stock aircraft prefabs the census is taken from.
    internal static readonly string[] ReferenceAircraft =
    {
        "Fighter1", "Multirole1", "SmallFighter1", "FastBomber1", "Darkreach", "EW1", "trainer", "COIN", "CAS1"
    };

    // Types that every reference aircraft carries and the F-117 deliberately does not. Each entry
    // states why the absence is safe. Anything else that is missing fails the build.
    internal static readonly Dictionary<string, string> DeliberatelyAbsent = new Dictionary<string, string>
    {
        // Wing vapour at high load. The component drives its own particle emitters and no other
        // game code looks for it. The F-117 has no vapour emitters authored.
        { "VaporEffect", "visual effect that nothing else reads" },
        // Its Start moves the listed particle systems into the floating-origin space and then
        // removes itself; nothing else reads it. The F-117's particle systems (wheel dust,
        // scrape sparks) never render. ParticleProblems below fails the build as soon as one does.
        { "SetGlobalParticles", "no rendering particle system to register" },
        // Distance-based mesh swapping. The F-117 model has one level of detail and the assembler
        // removes the scaffold's groups with the scaffold meshes. No game code reads the type.
        { "LODGroup", "single level of detail; no game code reads it" }
    };

    internal static string Install(GameObject root)
    {
        InstallWarningLights(root);
        int lights = InstallNavLights(root);
        InstallTacScreenAudio(root);
        return "cockpit warning lamps bound; " + lights + " navigation and landing lights; start-up speaker";
    }

    // The stock speaker: a child of the Cockpit object at the tactical display, carrying a copy of
    // the scaffold's own source (3D, 2-3 m, game mixer group) and TacScreenAudioSource pointing at it.
    internal static Component InstallTacScreenAudio(GameObject root)
    {
        foreach (Component stale in FindComponents(root, "TacScreenAudioSource"))
            UnityEngine.Object.DestroyImmediate(stale, true);
        Transform staleHost = FindDeep(root.transform, TacScreenAudioName);
        if (staleHost != null)
            UnityEngine.Object.DestroyImmediate(staleHost.gameObject, true);

        Component cockpit = FindComponent(root, "Cockpit");
        Renderer screen = cockpit == null
            ? null
            : Require(new SerializedObject(cockpit), "tacScreenRender").objectReferenceValue as Renderer;
        MeshFilter screenFilter = screen == null ? null : screen.GetComponent<MeshFilter>();
        if (screenFilter == null || screenFilter.sharedMesh == null)
            throw new InvalidOperationException("The start-up speaker needs the Cockpit and its tactical display mesh.");

        Component stock = FindComponent(F117StockBase.Scaffold(), "TacScreenAudioSource");
        AudioSource stockSource = stock == null
            ? null
            : Require(new SerializedObject(stock), "source").objectReferenceValue as AudioSource;
        if (stockSource == null)
            throw new InvalidOperationException("The stock " + F117StockBase.ScaffoldAircraft +
                " has no TacScreenAudioSource with a source to copy.");

        GameObject host = new GameObject(TacScreenAudioName);
        host.layer = cockpit.gameObject.layer;
        host.transform.SetParent(cockpit.transform, false);
        host.transform.SetPositionAndRotation(
            screenFilter.transform.TransformPoint(screenFilter.sharedMesh.bounds.center), cockpit.transform.rotation);
        AudioSource source = host.AddComponent<AudioSource>();
        EditorUtility.CopySerialized(stockSource, source);

        Component speaker = AddRuntimeComponent(host, "TacScreenAudioSource");
        SerializedObject data = new SerializedObject(speaker);
        Set(data, "source", source);
        data.ApplyModifiedPropertiesWithoutUndo();
        return speaker;
    }

    internal static Component InstallWarningLights(GameObject root)
    {
        Component aircraft = RequireAircraft(root);
        foreach (Component stale in FindComponents(root, "CockpitWarningLights"))
            UnityEngine.Object.DestroyImmediate(stale, true);
        Transform staleHost = FindDeep(root.transform, WarningHostName);
        if (staleHost != null)
            UnityEngine.Object.DestroyImmediate(staleHost.gameObject, true);

        Component cockpit = FindComponent(root, "Cockpit");
        Renderer screen = cockpit == null
            ? null
            : Require(new SerializedObject(cockpit), "tacScreenRender").objectReferenceValue as Renderer;
        MeshFilter screenFilter = screen == null ? null : screen.GetComponent<MeshFilter>();
        Transform eye = FindDeep(root.transform, CockpitEyeName);
        if (screenFilter == null || screenFilter.sharedMesh == null || eye == null)
            throw new InvalidOperationException(
                "The warning lamps need the tactical display mesh and " + CockpitEyeName + ".");

        // A frame on the display glass: x to the pilot's right, y up the glass, z away from the eye.
        Matrix4x4 screenToRoot = root.transform.worldToLocalMatrix * screenFilter.transform.localToWorldMatrix;
        Vector3[] points = screenFilter.sharedMesh.vertices.Select(v => screenToRoot.MultiplyPoint3x4(v)).ToArray();
        int[] triangles = screenFilter.sharedMesh.triangles;
        Vector3 mean = points.Aggregate(Vector3.zero, (sum, point) => sum + point) / points.Length;
        Vector3 normal = Vector3.zero;
        for (int index = 0; index + 2 < triangles.Length; index += 3)
            normal += Vector3.Cross(points[triangles[index + 1]] - points[triangles[index]],
                points[triangles[index + 2]] - points[triangles[index]]);
        if (normal.sqrMagnitude < 1e-12f)
            throw new InvalidOperationException("The tactical display mesh has no area.");
        normal.Normalize();
        if (Vector3.Dot(root.transform.InverseTransformPoint(eye.position) - mean, normal) < 0f)
            normal = -normal;
        Vector3 up = Vector3.ProjectOnPlane(Vector3.up, normal);
        if (up.sqrMagnitude < 0.01f)
            up = Vector3.ProjectOnPlane(Vector3.forward, normal);
        up.Normalize();
        Vector3 right = Vector3.Cross(up, -normal);
        float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
        foreach (Vector3 point in points)
        {
            float x = Vector3.Dot(point - mean, right), y = Vector3.Dot(point - mean, up);
            minX = Mathf.Min(minX, x);
            maxX = Mathf.Max(maxX, x);
            minY = Mathf.Min(minY, y);
            maxY = Mathf.Max(maxY, y);
        }
        float halfWidth = (maxX - minX) * 0.5f, halfHeight = (maxY - minY) * 0.5f;
        if (halfWidth < 0.02f || halfWidth > 0.5f || halfHeight < 0.02f || halfHeight > 0.5f)
            throw new InvalidOperationException("The tactical display measures " + (halfWidth * 2f).ToString("0.000") +
                " x " + (halfHeight * 2f).ToString("0.000") + " m, which is not a cockpit display.");
        Vector3 centre = mean + right * ((minX + maxX) * 0.5f) + up * ((minY + maxY) * 0.5f);

        GameObject host = new GameObject(WarningHostName);
        host.layer = screen.gameObject.layer;
        host.transform.SetParent(screen.transform.parent, false);
        host.transform.SetPositionAndRotation(root.transform.TransformPoint(centre),
            root.transform.rotation * Quaternion.LookRotation(-normal, up));

        float width = halfWidth * 2f * LampWidthShare;
        float terrainY = halfHeight + LampGap + TerrainLampHeight * 0.5f;
        float missileY = halfHeight + LampGap + TerrainLampHeight + LampGap + MissileLampHeight * 0.5f;
        Transform body = FindDeep(root.transform, CockpitBodyName);
        MeshFilter bodyFilter = body == null ? null : body.GetComponent<MeshFilter>();
        Renderer terrainLamp = CreateLamp(host.transform, bodyFilter, TerrainLampName, TerrainLampMaterial,
            width, TerrainLampHeight, terrainY);
        Renderer missileLamp = CreateLamp(host.transform, bodyFilter, MissileLampName, MissileLampMaterial,
            width, MissileLampHeight, missileY);

        Component lights = AddRuntimeComponent(host, "CockpitWarningLights");
        SerializedObject data = new SerializedObject(lights);
        SetObjectArray(data, "lightRenderers", new UnityEngine.Object[] { missileLamp });
        Set(data, "terrainWarningRenderer", terrainLamp);
        Set(data, "aircraft", aircraft);
        Set(data, "terrainWarningClip", F117Blueprinter.GameAsset(TerrainClip, "AudioClip"));
        data.ApplyModifiedPropertiesWithoutUndo();
        return lights;
    }

    private static Renderer CreateLamp(Transform host, MeshFilter cockpitBody, string name, string material,
        float width, float height, float y)
    {
        float halfWidth = width * 0.5f, halfHeight = height * 0.5f;
        Mesh mesh = new Mesh { name = name + "_Mesh" };
        // Faces the pilot: local -z, clockwise as seen from there.
        mesh.vertices = new[]
        {
            new Vector3(-halfWidth, -halfHeight, 0f), new Vector3(-halfWidth, halfHeight, 0f),
            new Vector3(halfWidth, halfHeight, 0f), new Vector3(halfWidth, -halfHeight, 0f)
        };
        mesh.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
        mesh.uv = new[] { new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f) };
        mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
        mesh.RecalculateBounds();
        AssetDatabase.CreateAsset(mesh, F117Blueprinter.GeneratedRoot + "/Materials/" + mesh.name + ".asset");

        GameObject lamp = new GameObject(name);
        lamp.layer = host.gameObject.layer;
        lamp.transform.SetParent(host, false);
        float proud = SurfaceProud(host, cockpitBody, halfWidth, y - halfHeight, y + halfHeight);
        lamp.transform.localPosition = new Vector3(0f, y, -(proud + LampClearance));
        lamp.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer renderer = lamp.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = F117Blueprinter.GameAsset<Material>(material);
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        // Stock lamps are stored switched off; CockpitWarningLights alone turns them on.
        renderer.enabled = false;
        return renderer;
    }

    // How far the cockpit surface behind a lamp stands out of the display plane towards the
    // pilot, so the lamp is not buried in the display frame.
    private static float SurfaceProud(Transform host, MeshFilter cockpitBody, float halfWidth, float minY, float maxY)
    {
        if (cockpitBody == null || cockpitBody.sharedMesh == null)
            return 0f;
        Matrix4x4 toHost = host.worldToLocalMatrix * cockpitBody.transform.localToWorldMatrix;
        Vector3[] points = cockpitBody.sharedMesh.vertices.Select(v => toHost.MultiplyPoint3x4(v)).ToArray();
        int[] triangles = cockpitBody.sharedMesh.triangles;
        float proud = 0f;
        for (int index = 0; index + 2 < triangles.Length; index += 3)
        {
            Vector3 a = points[triangles[index]], b = points[triangles[index + 1]], c = points[triangles[index + 2]];
            if (Mathf.Min(Mathf.Abs(a.z), Mathf.Abs(b.z), Mathf.Abs(c.z)) > LampSearchDepth)
                continue;
            if (Mathf.Max(a.x, b.x, c.x) < -halfWidth || Mathf.Min(a.x, b.x, c.x) > halfWidth ||
                Mathf.Max(a.y, b.y, c.y) < minY || Mathf.Min(a.y, b.y, c.y) > maxY)
                continue;
            // Only surfaces that face the pilot.
            if (Vector3.Cross(b - a, c - a).normalized.z > -0.3f)
                continue;
            proud = Mathf.Max(proud, -Mathf.Min(a.z, b.z, c.z));
        }
        return Mathf.Min(proud, LampMaxProud);
    }

    internal static int InstallNavLights(GameObject root)
    {
        Component aircraft = RequireAircraft(root);
        foreach (Component stale in FindComponents(root, "NavLights"))
            UnityEngine.Object.DestroyImmediate(stale, true);
        foreach (Transform stale in root.GetComponentsInChildren<Transform>(true)
                     .Where(item => item.name.StartsWith(LandingLightPrefix, StringComparison.Ordinal) ||
                                    item.name.StartsWith(NavLightPrefix, StringComparison.Ordinal)).ToArray())
            if (stale != null)
                UnityEngine.Object.DestroyImmediate(stale.gameObject, true);

        Type partType = FindRuntimeType("AeroPart");
        var lamps = new List<GameObject>();
        var parts = new List<Component>();
        var gears = new List<Component>();
        var states = new List<int>();
        foreach (string side in new[] { "Left", "Right" })
        {
            // The lamp the model carries on each main gear brace: lit while the gear is down.
            Transform brace = FindDeep(root.transform, "F117_Gear_" + side + "_BraceLower");
            Component gear = FindComponents(root, "LandingGear")
                .SingleOrDefault(item => item.name == "F117_Gear_" + side + "_Sprung");
            if (brace == null || gear == null)
                throw new InvalidOperationException("The " + side + " main gear brace or LandingGear is missing.");
            Renderer[] renderers = brace.GetComponentsInChildren<Renderer>(true);
            Vector3 position = brace.position;
            if (renderers.Length > 0)
            {
                Bounds bounds = renderers[0].bounds;
                foreach (Renderer renderer in renderers)
                    bounds.Encapsulate(renderer.bounds);
                position = bounds.center;
            }
            lamps.Add(CreateLight(brace, LandingLightPrefix + side, position,
                root.transform.rotation * Quaternion.Euler(LandingLightPitchDown, 0f, 0f),
                LightType.Spot, Color.white, LandingLightIntensity, LandingLightRange));
            parts.Add(brace.GetComponentInParent(partType));
            gears.Add(gear);
            states.Add(ControlNever);
        }
        foreach (string side in new[] { "Left", "Right" })
        {
            // Position lights: lit with the gear down, and switched by the pilot's light toggle.
            Transform wing = FindDeep(root.transform, "F117_Wing_" + side);
            if (wing == null)
                throw new InvalidOperationException("F117_Wing_" + side + " is missing.");
            float sign = side == "Left" ? -1f : 1f;
            Vector3 tip = Vector3.zero;
            bool found = false;
            foreach (MeshFilter filter in wing.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null)
                    continue;
                Matrix4x4 toRoot = root.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                foreach (Vector3 vertex in filter.sharedMesh.vertices)
                {
                    Vector3 point = toRoot.MultiplyPoint3x4(vertex);
                    if (found && point.x * sign <= tip.x * sign)
                        continue;
                    tip = point;
                    found = true;
                }
            }
            if (!found)
                throw new InvalidOperationException("F117_Wing_" + side + " has no mesh to place its light on.");
            tip.x -= sign * NavLightInset;
            lamps.Add(CreateLight(wing, NavLightPrefix + side, root.transform.TransformPoint(tip),
                root.transform.rotation, LightType.Point, side == "Left" ? NavLightRed : NavLightGreen,
                NavLightIntensity, NavLightRange));
            parts.Add(wing.GetComponent(partType));
            gears.Add(null);
            states.Add(ControlAuto);
        }

        Component nav = AddRuntimeComponent(root, "NavLights");
        SerializedObject data = new SerializedObject(nav);
        Set(data, "aircraft", aircraft);
        SerializedProperty entries = Require(data, "navLights");
        entries.arraySize = lamps.Count;
        for (int index = 0; index < lamps.Count; index++)
        {
            SerializedProperty entry = entries.GetArrayElementAtIndex(index);
            // No lamp glass to re-skin: NavLight skips the material swap when renderer is empty.
            Require(entry, "renderer").objectReferenceValue = null;
            Require(entry, "litMaterial").objectReferenceValue = null;
            SerializedProperty objects = Require(entry, "objects");
            objects.arraySize = 1;
            objects.GetArrayElementAtIndex(0).objectReferenceValue = lamps[index];
            Require(entry, "part").objectReferenceValue = parts[index];
            Require(entry, "gear").objectReferenceValue = gears[index];
            Require(entry, "controlState").intValue = states[index];
        }
        data.ApplyModifiedPropertiesWithoutUndo();
        return lamps.Count;
    }

    private static GameObject CreateLight(Transform parent, string name, Vector3 position, Quaternion rotation,
        LightType type, Color color, float intensity, float range)
    {
        GameObject lamp = new GameObject(name);
        lamp.layer = parent.gameObject.layer;
        lamp.transform.SetParent(parent, false);
        lamp.transform.SetPositionAndRotation(position, rotation);
        Light light = lamp.AddComponent<Light>();
        light.type = type;
        light.color = color;
        light.intensity = intensity;
        light.range = range;
        light.spotAngle = LandingLightSpotAngle;
        light.shadows = LightShadows.None;
        // Every stock light carries the render pipeline's companion component.
        lamp.AddComponent(FindRuntimeType(AdditionalLightData));
        return lamp;
    }

    private static Component RequireAircraft(GameObject root)
    {
        Component aircraft = root.GetComponent(FindRuntimeType("Aircraft"));
        if (aircraft == null)
            throw new InvalidOperationException("The F-117 root has no Aircraft.");
        return aircraft;
    }

    // ---- build-time checks -------------------------------------------------------------------

    internal static IEnumerable<string> Problems(GameObject prefab)
    {
        Component aircraft = prefab.GetComponent(FindRuntimeType("Aircraft"));
        var switched = new HashSet<UnityEngine.Object>();
        if (aircraft != null)
        {
            SerializedObject aircraftData = new SerializedObject(aircraft);
            foreach (string list in new[] { "cockpitRenderers", "exteriorRenderers" })
            {
                SerializedProperty renderers = Require(aircraftData, list);
                for (int index = 0; index < renderers.arraySize; index++)
                    switched.Add(renderers.GetArrayElementAtIndex(index).objectReferenceValue);
            }
        }

        Component[] warning = FindComponents(prefab, "CockpitWarningLights");
        if (warning.Length != 1)
            yield return "expected one CockpitWarningLights, found " + warning.Length;
        else
        {
            SerializedObject data = new SerializedObject(warning[0]);
            if (aircraft == null || Require(data, "aircraft").objectReferenceValue != aircraft)
                yield return "CockpitWarningLights.aircraft is not the F-117 Aircraft";
            UnityEngine.Object clip = Require(data, "terrainWarningClip").objectReferenceValue;
            if (clip == null || !F117StockBase.IsGameMainAsset(clip))
                yield return "CockpitWarningLights.terrainWarningClip is not a game clip";
            var lamps = new List<Renderer>();
            SerializedProperty missile = Require(data, "lightRenderers");
            if (missile.arraySize == 0)
                yield return "CockpitWarningLights.lightRenderers is empty";
            for (int index = 0; index < missile.arraySize; index++)
                lamps.Add(missile.GetArrayElementAtIndex(index).objectReferenceValue as Renderer);
            // Update reads terrainWarningRenderer.enabled every frame for the local player.
            Renderer terrain = Require(data, "terrainWarningRenderer").objectReferenceValue as Renderer;
            if (terrain != null && lamps.Contains(terrain))
                yield return "the terrain lamp is also a missile lamp";
            lamps.Add(terrain);
            foreach (Renderer lamp in lamps)
            {
                if (lamp == null)
                {
                    yield return "CockpitWarningLights has an empty lamp renderer";
                    continue;
                }
                MeshFilter filter = lamp.GetComponent<MeshFilter>();
                if (lamp.enabled)
                    yield return lamp.name + " is stored switched on";
                if (filter == null || filter.sharedMesh == null || lamp.sharedMaterial == null)
                    yield return lamp.name + " has no mesh or material";
                if (!lamp.transform.IsChildOf(prefab.transform))
                    yield return lamp.name + " is not part of the aircraft";
                if (switched.Contains(lamp))
                    yield return lamp.name + " is also switched by the cockpit camera lists";
            }
        }

        Component[] nav = FindComponents(prefab, "NavLights");
        if (nav.Length != 1)
            yield return "expected one NavLights, found " + nav.Length;
        else
        {
            SerializedObject data = new SerializedObject(nav[0]);
            if (aircraft == null || Require(data, "aircraft").objectReferenceValue != aircraft)
                yield return "NavLights.aircraft is not the F-117 Aircraft";
            SerializedProperty entries = Require(data, "navLights");
            if (entries.arraySize == 0)
                yield return "NavLights has no lights";
            for (int index = 0; index < entries.arraySize; index++)
            {
                SerializedProperty entry = entries.GetArrayElementAtIndex(index);
                UnityEngine.Object renderer = Require(entry, "renderer").objectReferenceValue;
                SerializedProperty objects = Require(entry, "objects");
                if (renderer == null && objects.arraySize == 0)
                    yield return "NavLights entry " + index + " switches nothing";
                // NavLight.Toggle assigns litMaterial to the renderer without a check.
                if (renderer != null && Require(entry, "litMaterial").objectReferenceValue == null)
                    yield return "NavLights entry " + index + " has a renderer and no lit material";
                for (int item = 0; item < objects.arraySize; item++)
                {
                    GameObject target = objects.GetArrayElementAtIndex(item).objectReferenceValue as GameObject;
                    // NavLight.Toggle calls SetActive on every entry without a check.
                    if (target == null || !target.transform.IsChildOf(prefab.transform))
                        yield return "NavLights entry " + index + " has an empty or foreign object";
                }
            }
        }

        // TryGetLocalAudioSource throws when the speaker has no source, and CameraStateManager calls
        // it on every camera switch.
        Component[] speakers = FindComponents(prefab, "TacScreenAudioSource");
        Component cockpitSystem = FindComponent(prefab, "Cockpit");
        if (speakers.Length != 1)
            yield return "expected one TacScreenAudioSource, found " + speakers.Length;
        else
        {
            AudioSource source = Require(new SerializedObject(speakers[0]), "source").objectReferenceValue as AudioSource;
            if (source == null || source.gameObject != speakers[0].gameObject)
                yield return "TacScreenAudioSource.source is not the AudioSource beside it";
            else if (!source.enabled || source.playOnAwake || source.loop || source.outputAudioMixerGroup == null)
                yield return "the start-up speaker is not set up like the stock one";
            if (!speakers[0].gameObject.activeSelf || cockpitSystem == null ||
                speakers[0].transform.parent != cockpitSystem.transform)
                yield return "the start-up speaker is not an active child of the Cockpit object";
        }

        Type lightData = FindRuntimeType(AdditionalLightData);
        foreach (Light light in prefab.GetComponentsInChildren<Light>(true))
            if (light.GetComponent(lightData) == null)
                yield return "light " + light.name + " has no " + lightData.Name;

        foreach (string problem in ParticleProblems(prefab))
            yield return problem;
        foreach (string problem in CensusProblems(prefab))
            yield return problem;
    }

    // SetGlobalParticles is on the allow-list only while no particle system renders.
    private static IEnumerable<string> ParticleProblems(GameObject prefab)
    {
        if (FindComponents(prefab, "SetGlobalParticles").Length > 0)
            yield break;
        foreach (ParticleSystemRenderer renderer in prefab.GetComponentsInChildren<ParticleSystemRenderer>(true))
            if (renderer.enabled && !renderer.forceRenderingOff)
                yield return "particle system " + renderer.name + " renders, and the aircraft has no " +
                             "SetGlobalParticles to keep its particles in the world when the origin shifts";
    }

    // A component type that every stock aircraft carries must be on the F-117 or on the list.
    private static IEnumerable<string> CensusProblems(GameObject prefab)
    {
        HashSet<string> ours = TypeNames(prefab);
        HashSet<string> common = null;
        foreach (string name in ReferenceAircraft)
        {
            GameObject reference = ReferencePrefab(name);
            if (reference == null)
            {
                yield return "reference aircraft '" + name + "' is not among the game placeholders; " +
                             "update F117StockSystems.ReferenceAircraft";
                continue;
            }
            HashSet<string> types = TypeNames(reference);
            if (common == null)
                common = types;
            else
                common.IntersectWith(types);
        }
        if (common == null)
            yield break;
        foreach (string type in common.OrderBy(item => item, StringComparer.Ordinal))
            if (!ours.Contains(type) && !DeliberatelyAbsent.ContainsKey(type))
                yield return "every stock aircraft carries " + type + " and the F-117 does not; add it or " +
                             "record why not in F117StockSystems.DeliberatelyAbsent";
        foreach (string type in DeliberatelyAbsent.Keys.OrderBy(item => item, StringComparer.Ordinal))
            if (ours.Contains(type))
                yield return type + " is on the F-117 and still listed in F117StockSystems.DeliberatelyAbsent";
    }

    private static HashSet<string> TypeNames(GameObject root)
    {
        return new HashSet<string>(root.GetComponentsInChildren<Component>(true)
            .Where(component => component != null)
            .Select(component => component.GetType().Name), StringComparer.Ordinal);
    }

    private static GameObject ReferencePrefab(string name)
    {
        try
        {
            Type aircraftType = FindRuntimeType("Aircraft");
            return F117Blueprinter.GameAsset<GameObject>(name, candidate => candidate.GetComponent(aircraftType) != null);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }
}
