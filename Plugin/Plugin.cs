using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;
using UnityEngine.Rendering;

namespace Blacknight2u.F117Nighthawk
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    [BepInDependency("com.nikkorap.blueprinter", "2.2.1")]
    [BepInProcess("NuclearOption.exe")]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "blacknight2u.f117a.nighthawk";
        public const string PluginName = "F-117A Nighthawk";
        public const string PluginVersion = "0.9.0";
        internal const float DefaultFuelRatio = 0.25f;
        internal const string AircraftKey = "blacknight2u_F117A_Nighthawk";
        internal const string LightweightAgmMountKey = "AGM1_quad_internal";
        internal const string SingleAugerMountKey = "bomb_penetrator1_mount";
        internal const string SingleAradMountKey = "ARM1_single";
        internal const string SingleTuskoMountKey = "AShM3_single";
        internal const string Cbo400MountKey = "bomb_cluster1_single_internal";
        internal const string Arad45MountKey = "ARM2_single_internal";
        internal const string ParadeFlagSmokedChromeLiveryName =
            "F117A_ParadeFlag_SmokedChrome_Livery";
        internal const string ParadeFlagMatteBlackLiveryName =
            "F117A_ParadeFlag_MatteBlack_Livery";
        internal const string ParadeFlagOverlayPrefix = "F117_ParadeFlagOverlay_";
        internal const string NativeAircraftSkinShaderName = "Shader Graphs/AircraftSkin";
        // The aircraft file's one exterior material, in slot 0 of every airframe renderer.
        internal const string SkinMaterialName = "F117_Skin";
        // The two Farewell Flag colour maps, under the asset paths the Mod Builder gives the
        // aircraft file's Skin folder: f117_paradeflag_purechrome.png and _smokedchrome.png.
        internal const string ParadeFlagTextureAssetPrefix =
            "assets/blueprinter/mods/blacknight2u.f117a.nighthawk.nobp/skin/f117_paradeflag_";
        internal static readonly string[] ParadeFlagOverlayNames =
        {
            ParadeFlagOverlayPrefix + "F117_Exterior_Mesh",
            ParadeFlagOverlayPrefix + "F117_Exterior_LeftWing_Mesh",
            ParadeFlagOverlayPrefix + "F117_Exterior_RightWing_Mesh",
            ParadeFlagOverlayPrefix + "F117_BayDoor_Left_Mesh",
            ParadeFlagOverlayPrefix + "F117_BayDoor_Right_Mesh",
            ParadeFlagOverlayPrefix + "F117_Elevon_L_Inner_Mesh",
            ParadeFlagOverlayPrefix + "F117_Elevon_L_Outer_Mesh",
            ParadeFlagOverlayPrefix + "F117_Elevon_R_Inner_Mesh",
            ParadeFlagOverlayPrefix + "F117_Elevon_R_Outer_Mesh",
            ParadeFlagOverlayPrefix + "F117_GearDoor_Nose_Mesh",
            ParadeFlagOverlayPrefix + "F117_GearDoor_Left_Outer_Mesh",
            ParadeFlagOverlayPrefix + "F117_GearDoor_Left_Inner_Mesh",
            ParadeFlagOverlayPrefix + "F117_GearDoor_Right_Outer_Mesh",
            ParadeFlagOverlayPrefix + "F117_GearDoor_Right_Inner_Mesh"
        };
        private static readonly string[] NativeAircraftSkinTextureProperties =
        {
            "_Basecolor", "_BasecolorDmg", "_Normal", "_NormalDmg",
            "_Metallic", "_AO", "_Livery"
        };

        private static readonly FieldInfo MissileRailDirection =
            AccessTools.Field(typeof(MountedMissile), "railDirection");
        private static readonly FieldInfo MissileRailLength =
            AccessTools.Field(typeof(MountedMissile), "railLength");
        private static readonly FieldInfo MissileRailSpeed =
            AccessTools.Field(typeof(MountedMissile), "railSpeed");
        private static readonly FieldInfo MissileRailDelay =
            AccessTools.Field(typeof(MountedMissile), "railDelay");
        private static readonly FieldInfo LiveryAircraft =
            AccessTools.Field(typeof(LiveryBehaviour), "aircraft");
        private static readonly FieldInfo UnitPartDamageMaterial =
            AccessTools.Field(typeof(UnitPart), "damageMaterial");
        private static readonly Dictionary<string, Texture2D> ParadeFlagTextures =
            new Dictionary<string, Texture2D>(StringComparer.Ordinal);
        private static bool loggedLightweightAgmAdapter;
        private static readonly HashSet<string> LoggedInternalSingleAdapters =
            new HashSet<string>(StringComparer.Ordinal);
        private static readonly HashSet<string> LoggedUnlockedStockMounts =
            new HashSet<string>(StringComparer.Ordinal);

        private Harmony harmony;
        internal static ManualLogSource Log { get; private set; }

        private void Awake()
        {
            Log = Logger;
            harmony = new Harmony(PluginGuid);
            // The bay-store RCS and drag prefixes go on first. Hardpoint.ModifyRCS/ModifyDrag are
            // one-line forwarders; a patched caller (Hardpoint.SpawnMount,
            // MountedMissile.AttachToHardpoint) compiled before them could carry an inlined copy
            // that never reaches the prefix, so an internal store would keep its external RCS.
            Type[] first = { typeof(InternalStoreRcsPatch), typeof(InternalStoreDragPatch) };
            foreach (Type type in first)
                harmony.CreateClassProcessor(type).Patch();
            foreach (Type type in AccessTools.GetTypesFromAssembly(typeof(Plugin).Assembly))
                if (Array.IndexOf(first, type) < 0)
                    harmony.CreateClassProcessor(type).Patch();
            Logger.LogInfo(PluginName + " " + PluginVersion + " runtime systems loaded; build " +
                typeof(Plugin).Assembly.ManifestModule.ModuleVersionId.ToString("D") + ".");
        }

        private void OnDestroy()
        {
            harmony?.UnpatchSelf();
            ParadeFlagTextures.Clear();
        }

        // The game identifies a unit by the definition serialized on its prefab. Every
        // instance has it from Awake: host spawns, network clients, hangar previews and
        // the unit prefab itself. Hooks that run for every aircraft in a mission call
        // this, so it reads no object name (reading one allocates a string).
        internal static bool IsF117(Aircraft aircraft)
        {
            if (aircraft == null)
                return false;
            UnitDefinition definition = ((Unit)aircraft).definition;
            return definition != null && definition.jsonKey == AircraftKey;
        }

        // An F-117 bay station is a hardpoint that lists bay doors.
        internal static bool IsF117BayStation(Hardpoint hardpoint)
        {
            Aircraft aircraft = hardpoint != null && hardpoint.part != null
                ? hardpoint.part.parentUnit as Aircraft
                : null;
            return IsF117(aircraft) && hardpoint.bayDoors != null && hardpoint.bayDoors.Length > 0;
        }

        internal static void AttachRuntime(Aircraft aircraft)
        {
            if (!IsF117(aircraft))
                return;
            F117RuntimeController controller = aircraft.GetComponent<F117RuntimeController>() ??
                aircraft.gameObject.AddComponent<F117RuntimeController>();
            controller.Initialize(aircraft);
            controller.RefreshLoadAwareCenterOfMass();
            F117JammerPowerHudRegistration.Attach(aircraft);
        }

        // Runs after the game has written the livery to the aircraft's parts. A livery
        // carries one colour texture; the two things it cannot carry are added here: the
        // Smoked Chrome metal finish and the Farewell Flag underside overlays.
        internal static void ApplyLiveryFinish(LiveryBehaviour behaviour, LiveryData livery)
        {
            Aircraft aircraft = behaviour == null || LiveryAircraft == null
                ? null
                : LiveryAircraft.GetValue(behaviour) as Aircraft;
            if (!IsF117(aircraft) || livery == null)
                return;

            bool paradeFlag = TryGetParadeFlagFinish(livery, out string finishName);
            Renderer[] discovered = GetAircraftRenderers(aircraft)
                .Where(renderer => renderer.name.StartsWith(ParadeFlagOverlayPrefix,
                    StringComparison.Ordinal))
                .ToArray();
            SetParadeFlagEnabled(discovered, false);

            F117LiveryFinish finish = aircraft.GetComponent<F117LiveryFinish>() ??
                aircraft.gameObject.AddComponent<F117LiveryFinish>();
            HashSet<Renderer> listed = DamageListedRenderers(aircraft);
            try
            {
                finish.ApplyAirframe(aircraft, livery, finishName == "Smoked Chrome", listed);
            }
            catch (Exception exception)
            {
                Log.LogError("F-117 " + finishName + " airframe finish failed: " + exception);
            }
            if (!paradeFlag)
                return;

            if (!TryGetExactParadeFlagOverlays(discovered, out Renderer[] overlays,
                    out string contractFailure))
            {
                Log.LogError("F-117 farewell-flag overlays remain disabled: " + contractFailure);
                return;
            }
            try
            {
                if (!finish.ApplyOverlays(overlays, finishName, listed))
                    return;
                SetParadeFlagEnabled(overlays, true);
                Log.LogDebug("F-117 enabled the " + ParadeFlagOverlayNames.Length +
                    "-owner Farewell Flag underside with the " + finishName + " finish.");
            }
            catch (Exception exception)
            {
                SetParadeFlagEnabled(overlays, false);
                Log.LogError("F-117 farewell-flag material application failed; the overlays stay off: " +
                    exception);
            }
        }

        // The renderers the game writes the livery and the hit points to: the lists of the
        // aircraft's parts (UnitPart.SetLivery and UnitPart.ApplyDamage).
        internal static HashSet<Renderer> DamageListedRenderers(Aircraft aircraft)
        {
            var listed = new HashSet<Renderer>();
            if (aircraft == null || aircraft.partLookup == null || UnitPartDamageMaterial == null)
                return listed;
            foreach (UnitPart part in aircraft.partLookup)
            {
                DamageMaterial damage = part == null ? null : UnitPartDamageMaterial.GetValue(part) as DamageMaterial;
                if (damage?.renderers == null)
                    continue;
                foreach (Renderer renderer in damage.renderers)
                    if (renderer != null)
                        listed.Add(renderer);
            }
            return listed;
        }

        private static bool TryGetExactParadeFlagOverlays(Renderer[] discovered,
            out Renderer[] ordered, out string failure)
        {
            ordered = Array.Empty<Renderer>();
            if (discovered == null)
            {
                failure = "renderer discovery returned null.";
                return false;
            }
            var groups = discovered
                .Where(renderer => renderer != null)
                .GroupBy(renderer => renderer.name, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.ToArray(),
                    StringComparer.Ordinal);
            string[] unexpected = groups.Keys
                .Except(ParadeFlagOverlayNames, StringComparer.Ordinal)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            string[] missing = ParadeFlagOverlayNames
                .Where(name => !groups.TryGetValue(name, out Renderer[] matches) ||
                    matches.Length != 1)
                .ToArray();
            if (discovered.Length != ParadeFlagOverlayNames.Length ||
                unexpected.Length != 0 || missing.Length != 0)
            {
                failure = "expected exactly " + ParadeFlagOverlayNames.Length +
                    " unique owners, found " + discovered.Length +
                    (missing.Length == 0 ? string.Empty :
                        "; missing/duplicate: " + string.Join(", ", missing)) +
                    (unexpected.Length == 0 ? string.Empty :
                        "; unexpected: " + string.Join(", ", unexpected)) + ".";
                return false;
            }
            ordered = ParadeFlagOverlayNames.Select(name => groups[name][0]).ToArray();
            failure = null;
            return true;
        }

        private static void SetParadeFlagEnabled(IEnumerable<Renderer> overlays, bool enabled)
        {
            if (overlays == null)
                return;
            foreach (Renderer overlay in overlays)
                if (overlay != null)
                    overlay.enabled = enabled;
        }

        private static bool TryGetParadeFlagFinish(LiveryData livery, out string finishName)
        {
            finishName = "Nighthawk Black";
            if (livery == null)
                return false;

            switch (livery.name)
            {
                case ParadeFlagSmokedChromeLiveryName:
                    finishName = "Smoked Chrome";
                    return true;
                case ParadeFlagMatteBlackLiveryName:
                    finishName = "Matte Black";
                    return true;
                default:
                    return false;
            }
        }

        internal static Renderer[] GetAircraftRenderers(Aircraft aircraft)
        {
            var renderers = new HashSet<Renderer>();
            if (aircraft == null)
                return Array.Empty<Renderer>();
            foreach (Renderer renderer in aircraft.GetComponentsInChildren<Renderer>(true))
                if (renderer != null)
                    renderers.Add(renderer);
            if (aircraft.partLookup != null)
            {
                foreach (UnitPart part in aircraft.partLookup)
                {
                    if (part == null)
                        continue;
                    foreach (Renderer renderer in part.GetComponentsInChildren<Renderer>(true))
                        if (renderer != null)
                            renderers.Add(renderer);
                }
            }
            return renderers.ToArray();
        }

        internal static Texture ParadeFlagTexture(string finishName)
        {
            string key = ParadeFlagFinishAssetKey(finishName);
            if (key == null)
                return null;
            if (ParadeFlagTextures.TryGetValue(key, out Texture2D cached) && cached != null)
                return cached;
            string path = ParadeFlagAssetPath(key);
            Texture2D texture = LoadBundledTexture(path);
            if (texture == null)
            {
                Log.LogError("F-117 bundled " + finishName + " farewell-flag texture is unavailable at " +
                    path + ".");
                return null;
            }
            ParadeFlagTextures[key] = texture;
            return texture;
        }

        internal static string ParadeFlagAssetPath(string key)
        {
            return ParadeFlagTextureAssetPrefix + key.ToLowerInvariant() + ".png";
        }

        internal static string ParadeFlagFinishAssetKey(string finishName)
        {
            switch (finishName)
            {
                case "Smoked Chrome": return "SmokedChrome";
                // Matte Black changes only the material response. Reuse the exact
                // untinted flag albedo instead of bundling a duplicate 4K texture.
                case "Matte Black": return "PureChrome";
                default: return null;
            }
        }

        // The Mod Builder names every asset of the mod folder by its lowercased project path.
        private static Texture2D LoadBundledTexture(string assetPath)
        {
            AssetBundle bundle = AssetBundle.GetAllLoadedAssetBundles().FirstOrDefault(candidate =>
                candidate != null && !candidate.isStreamedSceneAssetBundle && candidate.Contains(assetPath));
            return bundle == null ? null : bundle.LoadAsset<Texture2D>(assetPath);
        }

        internal static bool IsTextureProperty(Material material, string property)
        {
            if (material == null || material.shader == null || !material.HasProperty(property))
                return false;
            int index = material.shader.FindPropertyIndex(property);
            return index >= 0 && material.shader.GetPropertyType(index) == ShaderPropertyType.Texture;
        }

        internal static bool HasNativeAircraftSkinContract(Material material)
        {
            return material != null && material.shader != null &&
                material.shader.name == NativeAircraftSkinShaderName &&
                NativeAircraftSkinTextureProperties.All(property =>
                    IsTextureProperty(material, property)) &&
                material.HasProperty("_HitPoints") && material.HasProperty("_Glossiness");
        }

        private static bool MountMatches(WeaponMount mount, params string[] identities)
        {
            if (mount == null)
                return false;
            return identities.Any(identity =>
                string.Equals(mount.jsonKey, identity, StringComparison.Ordinal) ||
                string.Equals(mount.name, identity, StringComparison.Ordinal));
        }

        internal static bool IsF117UnlockedStockMount(WeaponMount mount)
        {
            return MountMatches(mount, Cbo400MountKey, Arad45MountKey);
        }

        internal static bool TryRegisterUnlockedStockMounts(Encyclopedia encyclopedia)
        {
            if (Encyclopedia.Lookup == null ||
                !Encyclopedia.Lookup.TryGetValue(AircraftKey, out UnitDefinition definition) ||
                definition == null || definition.unitPrefab == null)
                return false;

            Aircraft aircraftPrefab = definition.unitPrefab.GetComponent<Aircraft>();
            WeaponManager manager = aircraftPrefab == null ? null : aircraftPrefab.weaponManager;
            if (manager == null || manager.hardpointSets == null)
                return false;

            WeaponMount[] mounts = manager.hardpointSets
                .Where(set => set != null && set.weaponOptions != null)
                .SelectMany(set => set.weaponOptions)
                .Where(IsF117UnlockedStockMount)
                .Distinct()
                .OrderBy(mount => mount.jsonKey ?? mount.name, StringComparer.Ordinal)
                .ToArray();
            if (!mounts.Any(mount => MountMatches(mount, Arad45MountKey)))
                return false;

            if (encyclopedia == null || encyclopedia.weaponMounts == null ||
                encyclopedia.IndexLookup == null || Encyclopedia.WeaponLookup == null)
                return false;

            foreach (WeaponMount mount in mounts)
            {
                string key = mount.jsonKey;
                if (string.IsNullOrWhiteSpace(key) ||
                    Encyclopedia.WeaponLookup.TryGetValue(key, out WeaponMount existing) &&
                    existing != mount)
                {
                    Log.LogError("F-117 cannot register stock weapon mount '" + key +
                        "': missing key or another mount already owns it. Registry unchanged.");
                    return false;
                }
            }

            foreach (WeaponMount mount in mounts)
            {
                if (!encyclopedia.weaponMounts.Contains(mount))
                {
                    mount.Initialize();
                    encyclopedia.weaponMounts.Add(mount);
                }

                string key = mount.jsonKey;
                Encyclopedia.WeaponLookup[key] = mount;

                int index = encyclopedia.IndexLookup.IndexOf(mount);
                if (index < 0)
                {
                    index = encyclopedia.IndexLookup.Count;
                    encyclopedia.IndexLookup.Add(mount);
                }
                ((INetworkDefinition)mount).LookupIndex = index;
                Log.LogInfo("F-117 registered stock-disabled weapon mount '" +
                    (key ?? mount.name) + "' at network definition index " + index + ".");
            }

            // After every mount, so the mount indices above keep their positions.
            foreach (WeaponMount mount in mounts)
                RegisterWeaponDefinition(encyclopedia, mount);
            return true;
        }

        // A launched weapon is a networked unit. The host's mission statistics write its
        // definition by registry index on every sync, and throw for one the registry
        // does not list, as the stock registry does not list the ARAD-45 missile.
        private static void RegisterWeaponDefinition(Encyclopedia encyclopedia, WeaponMount mount)
        {
            GameObject weaponPrefab = mount.info == null ? null : mount.info.weaponPrefab;
            Unit weapon = weaponPrefab == null ? null : weaponPrefab.GetComponent<Unit>();
            UnitDefinition definition = weapon == null ? null : weapon.definition;
            if (definition == null || encyclopedia.IndexLookup.Contains(definition))
                return;

            string key = definition.jsonKey;
            if (!string.IsNullOrWhiteSpace(key) && Encyclopedia.Lookup != null &&
                !Encyclopedia.Lookup.ContainsKey(key))
                Encyclopedia.Lookup.Add(key, definition);

            int index = encyclopedia.IndexLookup.Count;
            encyclopedia.IndexLookup.Add(definition);
            ((INetworkDefinition)definition).LookupIndex = index;
            Log.LogInfo("F-117 registered the weapon definition '" + (key ?? definition.name) +
                "' of mount '" + (mount.jsonKey ?? mount.name) + "' at network definition index " +
                index + ".");
        }

        // The left and right bays and their extended stations: one hardpoint each, on a bay socket.
        internal static bool IsF117InternalWeaponSet(HardpointSet set)
        {
            if (set == null || set.hardpoints == null || set.hardpoints.Count != 1 ||
                !string.Equals(set.name, "Left Weapon Bay", StringComparison.Ordinal) &&
                !string.Equals(set.name, "Right Weapon Bay", StringComparison.Ordinal) &&
                !string.Equals(set.name, F117BayCapacity.LeftExtendedStationName, StringComparison.Ordinal) &&
                !string.Equals(set.name, F117BayCapacity.RightExtendedStationName, StringComparison.Ordinal))
                return false;

            Hardpoint hardpoint = set.hardpoints[0];
            if (hardpoint == null || hardpoint.transform == null ||
                !string.Equals(hardpoint.transform.name, "LOC_Weapon_Left", StringComparison.Ordinal) &&
                !string.Equals(hardpoint.transform.name, "LOC_Weapon_Right", StringComparison.Ordinal))
                return false;

            Aircraft owner = hardpoint.part == null ? null : hardpoint.part.parentUnit as Aircraft;
            if (owner != null)
                return IsF117(owner);
            // A hardpoint set read from the unit prefab, where parts have no parent unit yet.
            return hardpoint.transform.root.TryGetComponent(out Aircraft prefab) && IsF117(prefab);
        }

        internal static void LogUnlockedStockMount(WeaponMount mount)
        {
            string identity = mount == null ? string.Empty : mount.jsonKey ?? mount.name;
            if (!string.IsNullOrEmpty(identity) && LoggedUnlockedStockMounts.Add(identity))
                Log.LogDebug("F-117 exposed stock-disabled internal mount '" + identity +
                    "' without changing its native weapon behavior or other aircraft.");
        }

        private static bool TryGetInternalSinglePosition(WeaponMount mount, out Vector3 position)
        {
            if (MountMatches(mount, SingleAugerMountKey, "bomb_penetrator1"))
            {
                position = Vector3.zero;
                return true;
            }
            if (MountMatches(mount, SingleAradMountKey))
            {
                position = new Vector3(0f, -0.174f, -0.03f);
                return true;
            }
            if (MountMatches(mount, SingleTuskoMountKey))
            {
                position = new Vector3(0f, -0.3f, 0f);
                return true;
            }
            position = Vector3.zero;
            return false;
        }

        internal static void InternalizeSingleStore(
            Weapon weapon, Aircraft aircraft, Hardpoint hardpoint, WeaponMount mount)
        {
            if (weapon == null || !IsF117(aircraft) || hardpoint == null ||
                hardpoint.bayDoors == null || hardpoint.bayDoors.Length == 0 ||
                !TryGetInternalSinglePosition(mount, out Vector3 position))
                return;

            // Stock one-store mount in the bay: move the store to the bay position and hide its external pylon.
            weapon.transform.localPosition = position;
            foreach (Transform item in hardpoint.transform.GetComponentsInChildren<Transform>(true))
            {
                if (!string.Equals(item.name, "pylon", StringComparison.OrdinalIgnoreCase))
                    continue;
                foreach (Renderer renderer in item.GetComponentsInChildren<Renderer>(true))
                    renderer.enabled = false;
                foreach (Collider collider in item.GetComponentsInChildren<Collider>(true))
                    collider.enabled = false;
            }

            string identity = mount.jsonKey ?? mount.name;
            if (LoggedInternalSingleAdapters.Add(identity))
                Log.LogDebug("F-117 internalized native single-store mount '" + identity + "'.");
        }

        internal static void ConfigureBayMissileRelease(
            MountedMissile missile, Aircraft aircraft, Hardpoint hardpoint, WeaponMount mount)
        {
            if (missile == null || !IsF117(aircraft) || hardpoint == null ||
                hardpoint.bayDoors == null || hardpoint.bayDoors.Length == 0)
                return;

            bool lightweightAgm = MountMatches(mount, LightweightAgmMountKey);
            bool internalizedSingle = TryGetInternalSinglePosition(mount, out _);
            if (!lightweightAgm && !internalizedSingle)
                return;

            // External single mounts and AGM1_quad_internal use donor-aircraft launch
            // paths. On an internal F-117 hardpoint they use the stock heavy internal
            // release motion: lower 2 m at 4 m/s while the matching bay door opens.
            MissileRailDirection.SetValue(missile, MountedMissile.RailDirection.Down);
            MissileRailLength.SetValue(missile, 2f);
            MissileRailSpeed.SetValue(missile, 4f);
            MissileRailDelay.SetValue(missile, 0f);

            if (lightweightAgm && !loggedLightweightAgmAdapter)
            {
                loggedLightweightAgmAdapter = true;
                Log.LogDebug("F-117 adapted AGM1_quad_internal to the native 2 m downward bay-release path.");
            }
        }
    }

    // The aircraft file carries the exterior the stock way: one AircraftSkin material
    // (F117_Skin) in slot 0 of every airframe renderer, and three LiveryData assets. The
    // game writes a livery's texture into _Livery of every renderer a part lists, on a
    // material instance it makes for that renderer (UnitPart.SetLivery), and later writes
    // the part's hit points to the same instance (UnitPart.ApplyDamage). This component
    // adds, on those same instances, the two things a livery cannot carry:
    //
    //   Smoked Chrome  the whole airframe takes the livery's tint in _Basecolor as well as
    //                  _Livery, and a metallic finish (metallic 1, smoothness 0.82) in
    //                  _Metallic. Any other livery, a player's own included,
    //                  gets the aircraft file's _Basecolor and _Metallic back.
    //   Farewell Flag  the 14 underside overlays of Smoked Chrome and Matte Black show the
    //                  flag artwork with the chrome or a matte finish.
    //
    // A skin renderer that no part lists never receives a livery from the game; for Smoked
    // Chrome it is given the livery here too, on a material instance this component owns.
    internal sealed class F117LiveryFinish : MonoBehaviour
    {
        private sealed class SkinSlot
        {
            internal bool Listed;
            internal Texture BaseColor;
            internal Texture Livery;
            internal Texture Finish;
        }

        // Linear values of the published finishes: metallic in R, smoothness in A.
        private static readonly Color ChromeFinishValue = new Color(1f, 1f, 1f, 0.82f);
        private static readonly Color MatteFlagFinishValue = new Color(0f, 0f, 0f, 0.18f);
        private static bool reportedUnlisted;

        private readonly Dictionary<Renderer, SkinSlot> skins = new Dictionary<Renderer, SkinSlot>();
        private readonly HashSet<Material> ownedMaterials = new HashSet<Material>();
        private Texture2D chromeFinish;
        private Texture2D matteFlagFinish;

        internal static bool IsSkinMaterial(Material material)
        {
            if (material == null)
                return false;
            string name = material.name ?? string.Empty;
            const string instance = " (Instance)";
            while (name.EndsWith(instance, StringComparison.Ordinal))
                name = name.Substring(0, name.Length - instance.Length);
            return string.Equals(name, Plugin.SkinMaterialName, StringComparison.Ordinal);
        }

        internal void ApplyAirframe(Aircraft aircraft, LiveryData livery, bool chrome,
            HashSet<Renderer> listed)
        {
            EnsureFinishTextures();
            int changed = 0;
            var unlisted = new List<string>();
            foreach (Renderer renderer in Plugin.GetAircraftRenderers(aircraft))
            {
                if (renderer.name.StartsWith(Plugin.ParadeFlagOverlayPrefix, StringComparison.Ordinal))
                    continue;
                Material[] slots = renderer.sharedMaterials;
                if (slots.Length == 0 || !IsSkinMaterial(slots[0]))
                    continue;
                bool isListed = listed.Contains(renderer);
                if (!isListed)
                    unlisted.Add(renderer.name);
                if (!skins.TryGetValue(renderer, out SkinSlot slot))
                {
                    // Nothing to put back on a renderer this component never changed.
                    if (!chrome)
                        continue;
                    Material first = Instance(renderer, isListed);
                    slot = new SkinSlot
                    {
                        Listed = isListed,
                        BaseColor = first.GetTexture("_Basecolor"),
                        Livery = first.GetTexture("_Livery"),
                        Finish = first.GetTexture("_Metallic")
                    };
                    skins.Add(renderer, slot);
                }

                Material material = Instance(renderer, slot.Listed);
                if (chrome)
                {
                    if (livery.Texture != null)
                    {
                        material.SetTexture("_Basecolor", livery.Texture);
                        if (!slot.Listed)
                            material.SetTexture("_Livery", livery.Texture);
                    }
                    if (!slot.Listed)
                        material.SetFloat("_Glossiness", livery.Glossiness);
                    material.SetTexture("_Metallic", chromeFinish);
                }
                else
                {
                    material.SetTexture("_Basecolor", slot.BaseColor);
                    material.SetTexture("_Metallic", slot.Finish);
                    if (!slot.Listed)
                        material.SetTexture("_Livery", slot.Livery);
                }
                changed++;
            }

            if (unlisted.Count > 0 && !reportedUnlisted)
            {
                reportedUnlisted = true;
                Plugin.Log.LogInfo("F-117 skin renderers no part lists, so the game gives them no livery " +
                    "and no damage; Smoked Chrome is applied to them here: " + string.Join(", ", unlisted) + ".");
            }
            if (changed > 0)
                Plugin.Log.LogDebug("F-117 " + (chrome
                    ? "applied the Smoked Chrome finish to "
                    : "restored the aircraft file's finish on ") + changed + " skin renderer(s).");
        }

        internal bool ApplyOverlays(Renderer[] overlays, string finishName, HashSet<Renderer> listed)
        {
            Texture flag = Plugin.ParadeFlagTexture(finishName);
            if (flag == null)
                return false;
            Shader skinShader = Shader.Find(Plugin.NativeAircraftSkinShaderName);
            if (skinShader == null)
            {
                Plugin.Log.LogError("F-117 Farewell Flag needs the game's " +
                    Plugin.NativeAircraftSkinShaderName + " shader, which is not loaded.");
                return false;
            }
            EnsureFinishTextures();
            Texture finish = finishName == "Smoked Chrome" ? chromeFinish : matteFlagFinish;

            var materials = new List<Material>(overlays.Length);
            foreach (Renderer overlay in overlays)
            {
                Material material = Instance(overlay, listed.Contains(overlay));
                // The aircraft file stores this material with a stand-in shader, which
                // Blueprinter replaces with the game's AircraftSkin when it loads the file.
                if (material.shader != skinShader)
                    material.shader = skinShader;
                if (!Plugin.HasNativeAircraftSkinContract(material))
                {
                    Plugin.Log.LogError("F-117 Farewell Flag overlay " + overlay.name +
                        " does not expose the native AircraftSkin properties; the overlays stay off.");
                    return false;
                }
                materials.Add(material);
            }
            foreach (Material material in materials)
            {
                material.SetTexture("_Basecolor", flag);
                // AircraftSkin mixes _Basecolor and _Livery; the game has just written the
                // livery's airframe texture into _Livery of these listed renderers.
                material.SetTexture("_Livery", flag);
                // The overlay's planform UVs match no relief or occlusion map. Damage keeps
                // the aircraft file's _BasecolorDmg.
                material.SetTexture("_Normal", Texture2D.normalTexture);
                material.SetTexture("_NormalDmg", Texture2D.normalTexture);
                material.SetTexture("_AO", Texture2D.whiteTexture);
                material.SetTexture("_Metallic", finish);
                material.SetFloat("_Glossiness", 0f);
            }
            return true;
        }

        // The renderer's own material instance: the one the game made for a listed renderer,
        // or a new one this component owns and destroys.
        private Material Instance(Renderer renderer, bool listed)
        {
            Material material = renderer.material;
            if (!listed)
                ownedMaterials.Add(material);
            return material;
        }

        private void EnsureFinishTextures()
        {
            if (chromeFinish == null)
                chromeFinish = ConstantTexture("F117 Smoked Chrome MS", ChromeFinishValue);
            if (matteFlagFinish == null)
                matteFlagFinish = ConstantTexture("F117 Matte Flag MS", MatteFlagFinishValue);
        }

        private static Texture2D ConstantTexture(string name, Color value)
        {
            // Linear float values, without sRGB conversion or 8-bit quantization.
            var texture = new Texture2D(1, 1, TextureFormat.RGBAFloat, false, true) { name = name };
            texture.SetPixel(0, 0, value);
            texture.Apply(false, true);
            return texture;
        }

        private void OnDestroy()
        {
            foreach (Material material in ownedMaterials)
                if (material != null)
                    Destroy(material);
            ownedMaterials.Clear();
            skins.Clear();
            if (chromeFinish != null) Destroy(chromeFinish);
            if (matteFlagFinish != null) Destroy(matteFlagFinish);
        }
    }

    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.Awake))]
    internal static class AircraftAwakePatch
    {
        [HarmonyPostfix]
        private static void Postfix(Aircraft __instance)
        {
            Plugin.AttachRuntime(__instance);
        }
    }

    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SpawnedInPosition))]
    internal static class AircraftSpawnedPatch
    {
        [HarmonyPostfix]
        private static void Postfix(Aircraft __instance)
        {
            Plugin.AttachRuntime(__instance);
        }
    }

    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetComplexPhysics))]
    internal static class F117ComplexPhysicsCenterOfMassPatch
    {
        [HarmonyPostfix]
        private static void Postfix(Aircraft __instance)
        {
            Plugin.AttachRuntime(__instance);
        }
    }

    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetSimplePhysics))]
    internal static class F117SimplePhysicsCenterOfMassPatch
    {
        [HarmonyPostfix]
        private static void Postfix(Aircraft __instance)
        {
            Plugin.AttachRuntime(__instance);
        }
    }

    [HarmonyPatch(typeof(UnitPart), nameof(UnitPart.ModifyMass))]
    internal static class F117CentralMassCenterOfMassPatch
    {
        [HarmonyPostfix]
        private static void Postfix(UnitPart __instance)
        {
            Aircraft aircraft = __instance == null ? null : __instance.parentUnit as Aircraft;
            if (!Plugin.IsF117(aircraft))
                return;
            AeroPart centralPart = aircraft.GetComponent<AeroPart>();
            if (centralPart == null || !ReferenceEquals(__instance, centralPart))
                return;
            // UnitPart.ModifyMass rewrites rb.centerOfMass even for a zero delta, so the
            // correction must be restored for every native mass event, not only changed totals.
            Plugin.AttachRuntime(aircraft);
        }
    }

    [HarmonyPatch]
    internal static class F117LiveryPatch
    {
        private static MethodBase TargetMethod()
        {
            return AccessTools.Method(typeof(LiveryBehaviour), "SetLivery");
        }

        [HarmonyPostfix]
        private static void Postfix(LiveryBehaviour __instance, LiveryData livery)
        {
            Plugin.ApplyLiveryFinish(__instance, livery);
        }
    }

    [HarmonyPatch(typeof(MountedMissile), nameof(MountedMissile.AttachToHardpoint))]
    internal static class F117BayMissileReleasePatch
    {
        [HarmonyPrefix]
        private static void Prefix(
            MountedMissile __instance, Aircraft aircraft, Hardpoint hardpoint,
            WeaponMount weaponMount)
        {
            // AttachToHardpoint derives its cached rail vector inside the original method,
            // so the direction must be set before that calculation runs.
            Plugin.ConfigureBayMissileRelease(__instance, aircraft, hardpoint, weaponMount);
            AryxWeaponIntegration.ConfigureRelease(__instance, aircraft, hardpoint, weaponMount);
        }
    }

    [HarmonyPatch(typeof(Weapon), nameof(Weapon.AttachToHardpoint))]
    internal static class F117InternalSingleStorePatch
    {
        [HarmonyPostfix]
        private static void Postfix(
            Weapon __instance, Aircraft aircraft, Hardpoint hardpoint, WeaponMount weaponMount)
        {
            // Derived stock weapons call this base method before caching their mounted
            // position, so the normalized bay placement remains authoritative.
            Plugin.InternalizeSingleStore(__instance, aircraft, hardpoint, weaponMount);
        }
    }

    [HarmonyPatch(typeof(WeaponChecker), nameof(WeaponChecker.GetAvailableWeaponsNonAlloc))]
    internal static class F117DisabledWeaponOptionsPatch
    {
        [HarmonyPostfix]
        private static void Postfix(Player player, HardpointSet hardpointSet, Airbase airbase,
            FactionHQ hq, bool allowEmpty, List<WeaponMount> outAvailable)
        {
            if (!Plugin.IsF117InternalWeaponSet(hardpointSet) ||
                hardpointSet.weaponOptions == null || outAvailable == null)
                return;

            bool added = false;
            foreach (WeaponMount mount in hardpointSet.weaponOptions)
            {
                if (!Plugin.IsF117UnlockedStockMount(mount) || outAvailable.Contains(mount) ||
                    hq != null && hq.restrictedWeapons != null && hq.restrictedWeapons.Contains(mount.name) ||
                    !WeaponChecker.MountAllowedAirbase(mount, airbase) ||
                    !WeaponChecker.MountAllowedNuclear(mount, hardpointSet, airbase, player, hq))
                    continue;
                outAvailable.Add(mount);
                Plugin.LogUnlockedStockMount(mount);
                added = true;
            }
            if (added && allowEmpty && outAvailable.Count > 1)
                outAvailable.RemoveAll(mount => mount == null);
        }
    }

    [HarmonyPatch(typeof(WeaponChecker), nameof(WeaponChecker.VetWeapon))]
    internal static class F117DisabledWeaponValidationPatch
    {
        // Mirrors the native 0.35 VetWeapon checks and resource accounting; only the
        // stock "disabled" flag is not applied to the two unlocked internal mounts.
        [HarmonyPrefix]
        private static bool Prefix(ref WeaponChecker.LoadoutResources resources,
            WeaponMount requestedMount, HardpointSet hardpointSet, Loadout requestedLoadout,
            Player player, FactionHQ hq, Airbase airbase, ref string failReason,
            ref int failCost, ref bool __result)
        {
            if (!Plugin.IsF117InternalWeaponSet(hardpointSet) ||
                !Plugin.IsF117UnlockedStockMount(requestedMount))
                return true;

            if (!WeaponChecker.MountAllowedConflict(hardpointSet, requestedLoadout))
                return Fail("Mount has conflict", ref failReason, ref failCost, ref __result);
            if (hq != null && hq.restrictedWeapons != null &&
                hq.restrictedWeapons.Contains(requestedMount.name))
                return Fail("Mount is restricted by faction", ref failReason, ref failCost, ref __result);
            if (!WeaponChecker.MountAllowedAirbase(requestedMount, airbase))
                return Fail("Mount unavailable at airbase", ref failReason, ref failCost, ref __result);
            if (!WeaponChecker.MountAllowedHardpoint(requestedMount, hardpointSet))
                return Fail("Mount is not in hardpointSet's options", ref failReason, ref failCost,
                    ref __result, 5);
            float mountCost = WeaponChecker.GetMountCost(requestedMount, hardpointSet);
            if (mountCost > resources.Budget)
                return Fail("Mount exceeds player budget", ref failReason, ref failCost, ref __result);
            if (!WeaponChecker.MountAllowedNuclear(requestedMount, hardpointSet, airbase, player, hq))
                return Fail("Mount fails nuclear restrictions or warhead supply", ref failReason,
                    ref failCost, ref __result);
            int mountWarheads = WeaponChecker.GetMountWarheads(requestedMount, hardpointSet);
            if (mountWarheads > resources.Warheads)
                return Fail("Mount exceeds warheads left at airbase", ref failReason, ref failCost,
                    ref __result);

            resources.Budget -= mountCost;
            resources.Warheads -= mountWarheads;
            failReason = null;
            failCost = 0;
            __result = true;
            Plugin.LogUnlockedStockMount(requestedMount);
            return false;
        }

        private static bool Fail(string reason, ref string failReason, ref int failCost,
            ref bool result, int cost = 1)
        {
            failReason = reason;
            failCost = cost;
            result = false;
            return false;
        }
    }

    // Nuclear Option 0.35 applies the stock "disabled" flag a second time when the
    // weapon manager spawns a vetted loadout, which would leave the bay empty.
    [HarmonyPatch]
    internal static class F117DisabledWeaponSpawnPatch
    {
        private static MethodBase TargetMethod()
        {
            return AccessTools.Method(typeof(WeaponManager), "LoadHardpointSet")
                ?? throw new MissingMethodException("WeaponManager.LoadHardpointSet");
        }

        [HarmonyPrefix]
        private static bool Prefix(HardpointSet hardpointSet, Loadout.Mount mount, Aircraft ___aircraft)
        {
            // An unvetted loadout (a hand-made mission file) can fill stations that preclude
            // each other; the station that gives way spawns empty.
            if (___aircraft != null && mount.MountType != MountType.Empty && Plugin.IsF117(___aircraft) &&
                ___aircraft.weaponManager != null)
            {
                HardpointSet[] sets = ___aircraft.weaponManager.hardpointSets;
                int index = sets == null ? -1 : Array.IndexOf(sets, hardpointSet);
                bool[] blocked = F117BayCapacity.BlockedStations(sets, ___aircraft.loadout);
                if (index >= 0 && index < blocked.Length && blocked[index])
                {
                    hardpointSet.RemoveMounts();
                    return false;
                }
            }

            if (___aircraft == null || mount.MountType != MountType.Weapon ||
                !Plugin.IsF117InternalWeaponSet(hardpointSet) ||
                !Plugin.IsF117UnlockedStockMount(mount.WeaponMount))
                return true;

            // A faction restriction still applies; the game then clears the station.
            FactionHQ hq = ___aircraft.NetworkHQ;
            if (hq != null && hq.restrictedWeapons != null &&
                hq.restrictedWeapons.Contains(mount.WeaponMount.name))
                return true;

            hardpointSet.SpawnMounts(___aircraft, mount);
            return false;
        }
    }

    [HarmonyPatch]
    internal static class F117LocalPlayerSetupPatch
    {
        private static MethodBase TargetMethod()
        {
            return AccessTools.Method(typeof(Aircraft), "SetupLocalPlayerAndUI");
        }

        [HarmonyPostfix]
        private static void Postfix(Aircraft __instance)
        {
            if (!Plugin.IsF117(__instance))
                return;
            F117RuntimeController controller = __instance.GetComponent<F117RuntimeController>();
            controller?.ScheduleInitialCockpitCameraRefresh();
        }
    }

    [HarmonyPatch(typeof(CameraCockpitState), nameof(CameraCockpitState.EnterState))]
    internal static class CockpitCameraEnterPatch
    {
        private static readonly FieldInfo RelativePosition =
            AccessTools.Field(typeof(CameraCockpitState), "camRelativePos");
        private static readonly FieldInfo RelativeVelocity =
            AccessTools.Field(typeof(CameraCockpitState), "camRelativeVel");

        [HarmonyPrefix]
        private static void Prefix(CameraCockpitState __instance, CameraStateManager cam)
        {
            Aircraft aircraft = cam == null ? null : cam.followingUnit as Aircraft;
            if (!Plugin.IsF117(aircraft))
                return;

            // CameraCockpitState is reused for replacement aircraft, so clear
            // crash/inertia offsets that EnterState does not reset.
            RelativePosition?.SetValue(__instance, Vector3.zero);
            RelativeVelocity?.SetValue(__instance, Vector3.zero);
        }
    }

    [DisallowMultipleComponent]
    public sealed class F117RuntimeController : MonoBehaviour
    {
        internal const float DryCentralMassKg = 10250f;
        internal const float DryCentralCenterOfMassZ = 0.657403290f;
        internal const float VariableLoadCenterOfMassZ = -0.344007939f;

        // T.O. 1F-117A-1 limits drag-chute deployment to 215 KCAS, requires the
        // nose gear on the runway and the aircraft aligned, and calls for
        // jettison at approximately 20 knots ground speed.
        private const float MaximumChuteDeploymentSpeed = 110.61f; // 215 knots
        private const float ChuteJettisonSpeed = 10.29f;            // 20 knots
        private const float MinimumLandingTouchdownSpeed = 25f;     // excludes taxi/bump events
        private const float AirborneEvidenceDuration = 0.75f;
        private const float WheelLoadThreshold = 0f;                // any positive suspension compression
        private const float MaximumDeploymentSinkRate = 6f;
        private const float MaximumRunwayAlignmentAngle = 12f;
        private const float ChuteDragArea = 24f;              // effective CdA in square metres
        private const float MaximumChuteForce = 120000f;
        // RCS = clean value + each bay by its open amount + gear by its deployment.
        private const float CleanRcs = 0.0000005f;
        private const float FullyOpenBayRcs = 0.04f;
        private const float FullyDeployedGearRcs = 0.05f;
        // BayDoor closes by itself once its open timer lapses, so the chute doors are held
        // open by renewing a short timer every frame while the chute is out.
        private const float ChuteDoorHoldSeconds = 0.25f;
        internal static readonly string[] ChuteDoorNames = { "F117_ChuteDoor_Left", "F117_ChuteDoor_Right" };
        // Read every frame, so ref accessors; null when the field is missing.
        // Literal type and field name: the compatibility audit reads them.
        private static readonly AccessTools.FieldRef<BayDoor, float> BayOpenAmount =
            FloatFieldRef<BayDoor>(AccessTools.Field(typeof(BayDoor), "openAmount"));
        private static readonly AccessTools.FieldRef<LandingGear, float> GearFoldAmount =
            FloatFieldRef<LandingGear>(AccessTools.Field(typeof(LandingGear), "foldAmount"));
        private Aircraft aircraft;
        private Rigidbody body;
        private Transform chute;
        private BayDoor[] chuteDoors;
        // The weapon-bay doors, one group per bay, as the bay hardpoints list them. The
        // chute doors are BayDoors too but no hardpoint lists them.
        private BayDoor[][] weaponBays;
        private LandingGear[] landingGears;
        private LandingGear noseGear;
        private LandingGear[] mainGears;
        private Vector3 chuteFullScale = Vector3.one;
        private bool initialized;
        // Set when Initialize found neither chute nor bays; AttachRuntime runs every physics step, so give up once.
        private bool initializationFailed;
        private bool chuteAvailable;
        private bool stealthAvailable;
        private bool deployed;
        private bool spent;
        private bool wasAirborne;
        private bool landingRollArmed;
        private bool previousMainGearContact;
        private bool noseGearBroken;
        private int brokenMainGearCount;
        private bool brokenGearTouchdown;
        private Coroutine initialCameraRefresh;
        private float airborneEvidenceTime;

        // True while any weapon-bay door is open; read by the THREATS card.
        internal bool BaysOpen { get; private set; }

        public void Initialize(Aircraft owner)
        {
            if (initialized || initializationFailed)
                return;
            aircraft = owner;
            body = owner.GetComponent<Rigidbody>();
            chute = FindDeep(owner.transform, "F117_DragChute");
            HashSet<BayDoor> listedDoors;
            weaponBays = FindWeaponBays(owner, out listedDoors);
            chuteDoors = ChuteDoorNames
                .Select(doorName => FindDeep(owner.transform, doorName))
                .Select(node => node == null ? null : node.GetComponent<BayDoor>())
                .ToArray();
            bool chuteDoorsValid = chuteDoors.All(door => door != null && !listedDoors.Contains(door));
            landingGears = owner.GetComponentsInChildren<LandingGear>(true);
            noseGear = landingGears.FirstOrDefault(gear =>
                gear != null && gear.name.IndexOf("Nose", StringComparison.OrdinalIgnoreCase) >= 0);
            mainGears = landingGears.Where(gear => gear != null && gear != noseGear).ToArray();
            RestoreCockpitTransparentSurfaces(owner);

            chuteAvailable = chute != null && chuteDoorsValid && BayOpenAmount != null &&
                body != null && noseGear != null && mainGears.Length == 2;
            stealthAvailable = weaponBays.Length == 2 && BayOpenAmount != null;

            if (!chuteAvailable && !stealthAvailable)
            {
                Plugin.Log.LogError("F-117 runtime geometry is incomplete; runtime systems disabled on " + owner.name + ".");
                initializationFailed = true;
                enabled = false;
                return;
            }

            if (chuteAvailable)
            {
                chuteFullScale = chute.localScale;
                chute.gameObject.SetActive(false);
                previousMainGearContact = MainGearCarryWeight();
                foreach (LandingGear gear in landingGears)
                    gear.onGearBreak += OnLandingGearBreak;
            }
            else
            {
                Plugin.Log.LogWarning("F-117 drag-chute geometry is incomplete (" +
                    (chute == null ? "no F117_DragChute; " : string.Empty) +
                    (chuteDoorsValid ? string.Empty
                        : "chute doors need a BayDoor that no hardpoint lists; ") +
                    "gear " + (noseGear == null ? 0 : 1) + " nose + " + mainGears.Length +
                    " main); stealth remains active on " + owner.name + ".");
            }

            initialized = true;
            if (stealthAvailable)
            {
                UpdateStealthSignature();
                Plugin.Log.LogDebug("F-117 low-observable controller active: clean RCS " + CleanRcs.ToString("0.########") +
                    ", each fully open bay +" + FullyOpenBayRcs.ToString("0.00") +
                    ", fully deployed gear +" + FullyDeployedGearRcs.ToString("0.00") + ".");
            }
            else
            {
                Plugin.Log.LogError("F-117 weapon-bay state is unavailable (found " + weaponBays.Length +
                    " bays with listed doors, need 2); dynamic stealth disabled on " + owner.name + ".");
            }
        }

        // Doors listed by the bay hardpoints, grouped per hardpoint set. The extended bays come
        // after the left and right bays and reuse their doors, so they add no third bay.
        internal static BayDoor[][] FindWeaponBays(Aircraft owner, out HashSet<BayDoor> listed)
        {
            listed = new HashSet<BayDoor>();
            var bays = new List<BayDoor[]>();
            HardpointSet[] sets = owner.weaponManager == null ? null : owner.weaponManager.hardpointSets;
            if (sets == null)
                return bays.ToArray();
            foreach (HardpointSet set in sets)
            {
                if (set?.hardpoints == null)
                    continue;
                BayDoor[] doors = set.hardpoints
                    .Where(hardpoint => hardpoint?.bayDoors != null)
                    .SelectMany(hardpoint => hardpoint.bayDoors)
                    .Where(door => door != null)
                    .Distinct()
                    .ToArray();
                if (doors.Length == 0)
                    continue;
                foreach (BayDoor door in doors)
                    listed.Add(door);
                if (!bays.Any(bay => bay.Intersect(doors).Any()))
                    bays.Add(doors);
            }
            return bays.ToArray();
        }

        private void Start()
        {
            // Every BayDoor has run Awake by now, so the closed pose it records is the authored one.
            if (chuteAvailable)
                foreach (BayDoor door in chuteDoors)
                    door.SetOpenInstant(false);
        }

        internal static float CalculateWeightedCentralCenterOfMassZ(float liveCentralMass)
        {
            double extraMass = Math.Max(0d, (double)liveCentralMass - DryCentralMassKg);
            double weightedMoment = DryCentralMassKg * (double)DryCentralCenterOfMassZ +
                extraMass * VariableLoadCenterOfMassZ;
            return (float)(weightedMoment / (DryCentralMassKg + extraMass));
        }

        internal void RefreshLoadAwareCenterOfMass()
        {
            if (aircraft == null)
                return;

            AeroPart currentCentralPart = aircraft.GetComponent<AeroPart>();
            if (currentCentralPart == null || currentCentralPart.CenterOfMass == null)
                return;
            Rigidbody currentBody = currentCentralPart.rb != null
                ? currentCentralPart.rb
                : aircraft.rb;
            float liveCentralMass = currentCentralPart.mass;
            if (currentBody == null || float.IsNaN(liveCentralMass) ||
                float.IsInfinity(liveCentralMass) || liveCentralMass <= 0f)
                return;

            Vector3 dryCentralPoint = aircraft.transform.InverseTransformPoint(
                currentCentralPart.CenterOfMass.position);
            dryCentralPoint.z = DryCentralCenterOfMassZ;
            Vector3 targetCenterOfMass;
            if (aircraft.simplePhysics)
            {
                if (!TryCalculateMergedCenterOfMass(currentCentralPart, liveCentralMass,
                        dryCentralPoint, out targetCenterOfMass))
                    return;
            }
            else
            {
                targetCenterOfMass = dryCentralPoint;
                targetCenterOfMass.z = CalculateWeightedCentralCenterOfMassZ(liveCentralMass);
            }

            currentBody.centerOfMass = targetCenterOfMass;
            body = currentBody;
        }

        private bool TryCalculateMergedCenterOfMass(AeroPart currentCentralPart,
            float liveCentralMass, Vector3 dryCentralPoint, out Vector3 result)
        {
            Vector3 variableLoadPoint = dryCentralPoint;
            variableLoadPoint.z = VariableLoadCenterOfMassZ;
            double extraMass = Math.Max(0d, (double)liveCentralMass - DryCentralMassKg);
            double totalMass = DryCentralMassKg + extraMass;
            double momentX = DryCentralMassKg * (double)dryCentralPoint.x +
                extraMass * variableLoadPoint.x;
            double momentY = DryCentralMassKg * (double)dryCentralPoint.y +
                extraMass * variableLoadPoint.y;
            double momentZ = DryCentralMassKg * (double)dryCentralPoint.z +
                extraMass * variableLoadPoint.z;

            List<UnitPart> parts = aircraft.GetAllParts();
            if (parts == null)
            {
                result = default(Vector3);
                return false;
            }
            foreach (UnitPart part in parts)
            {
                if (part == null || ReferenceEquals(part, currentCentralPart) || part.IsDetached())
                    continue;
                Transform massPoint = part.CenterOfMass;
                float partMass = part.mass;
                if (massPoint == null || float.IsNaN(partMass) || float.IsInfinity(partMass) ||
                    partMass < 0f)
                {
                    result = default(Vector3);
                    return false;
                }
                Vector3 localPoint = aircraft.transform.InverseTransformPoint(massPoint.position);
                totalMass += partMass;
                momentX += partMass * (double)localPoint.x;
                momentY += partMass * (double)localPoint.y;
                momentZ += partMass * (double)localPoint.z;
            }

            if (totalMass <= 0d)
            {
                result = default(Vector3);
                return false;
            }
            result = new Vector3(
                (float)(momentX / totalMass),
                (float)(momentY / totalMass),
                (float)(momentZ / totalMass));
            return true;
        }

        private static void RestoreCockpitTransparentSurfaces(Aircraft owner)
        {
            var restored = new HashSet<Material>();
            int restoredCount = 0;
            foreach (Renderer renderer in owner.GetComponentsInChildren<Renderer>(true))
            {
                foreach (Material material in renderer.sharedMaterials)
                {
                    if (material == null || !restored.Add(material))
                        continue;
                    string name = material.name ?? string.Empty;
                    bool hudGlass = name.IndexOf("F117_int_glass_hud_front", StringComparison.OrdinalIgnoreCase) >= 0;
                    bool hudProjection = name.EndsWith("_HUD", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(name, "HUD", StringComparison.OrdinalIgnoreCase);
                    if (!hudGlass && !hudProjection)
                        continue;

                    // Blueprinter replaces the editor placeholder shader at load time,
                    // so assert the HUD's transparent state on the runtime material.
                    Color tint = new Color(0.45f, 0.45f, 0.45f, hudProjection ? 0.005f : 0.02f);
                    material.SetColor("_BaseColor", tint);
                    material.SetColor("_Color", tint);
                    material.SetFloat("_Surface", 1f);
                    material.SetFloat("_Blend", 0f);
                    material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                    material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                    material.SetFloat("_ZWrite", 0f);
                    material.SetFloat("_Metallic", 0f);
                    material.SetFloat("_Smoothness", 0.1f);
                    material.SetFloat("_EnvironmentReflections", 0f);
                    material.SetOverrideTag("RenderType", "Transparent");
                    material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                    material.SetShaderPassEnabled("ShadowCaster", false);
                    material.renderQueue = (int)RenderQueue.Transparent;
                    restoredCount++;
                }
            }
            if (restoredCount > 0)
                Plugin.Log.LogDebug("F-117 restored runtime transparency on " + restoredCount +
                    " HUD combiner material(s).");
        }

        public void ScheduleInitialCockpitCameraRefresh()
        {
            if (initialCameraRefresh != null)
                StopCoroutine(initialCameraRefresh);
            initialCameraRefresh = StartCoroutine(RefreshInitialCockpitCamera());
        }

        private IEnumerator RefreshInitialCockpitCamera()
        {
            // Initial player setup enters orbit and cockpit in one frame. Re-enter
            // the cockpit state after spawn so it consumes the settled eye transform.
            yield return null;
            yield return new WaitForEndOfFrame();
            CameraStateManager camera = SceneSingleton<CameraStateManager>.i;
            if (camera != null && camera.followingUnit == aircraft && camera.currentState == camera.cockpitState)
            {
                camera.SwitchState(camera.cockpitState);
                Plugin.Log.LogDebug("F-117 initial cockpit camera state refreshed after spawn.");
            }
            initialCameraRefresh = null;
        }

        private void Update()
        {
            if (!initialized || aircraft == null)
                return;

            if (!chuteAvailable || body == null)
                return;

            float speed = body.linearVelocity.magnitude;
            bool gearLocked = aircraft.gearState == LandingGear.GearState.LockedExtended;
            bool mainGearOnGround = MainGearCarryWeight();
            bool noseOnGround = noseGear != null && noseGear.WeightOnWheel(WheelLoadThreshold);
            // Broken wheels no longer expose suspension compression. Once their native break event
            // has confirmed this touchdown, do not reinterpret the missing components as a new
            // airborne interval and cancel the landing roll 0.75 seconds later.
            bool noGearWeight = !mainGearOnGround && !noseOnGround && !brokenGearTouchdown;
            if (noGearWeight && speed >= MinimumLandingTouchdownSpeed)
                airborneEvidenceTime += Time.deltaTime;
            else
                airborneEvidenceTime = 0f;
            if (aircraft.radarAlt > 10f ||
                aircraft.gearState == LandingGear.GearState.LockedRetracted ||
                airborneEvidenceTime >= AirborneEvidenceDuration)
            {
                wasAirborne = true;
                landingRollArmed = false;
                brokenGearTouchdown = false;
            }

            // A landing roll begins on the main-gear contact edge after genuine
            // airborne evidence.
            if (wasAirborne && !previousMainGearContact && mainGearOnGround &&
                gearLocked && speed >= MinimumLandingTouchdownSpeed)
            {
                wasAirborne = false;
                landingRollArmed = true;
                Plugin.Log.LogDebug("F-117 landing roll armed drag chute at " +
                    (speed * 3.6f).ToString("0") + " km/h; waiting for nose-wheel contact and alignment.");
            }
            previousMainGearContact = mainGearOnGround;

            Vector3 groundVelocity = Vector3.ProjectOnPlane(body.linearVelocity, Vector3.up);
            Vector3 groundForward = Vector3.ProjectOnPlane(aircraft.transform.forward, Vector3.up);
            float alignmentAngle = groundVelocity.sqrMagnitude > 1f && groundForward.sqrMagnitude > 0.01f
                ? Vector3.Angle(groundForward, groundVelocity)
                : 180f;
            // A wheel that breaks on touchdown destroys its LandingGear component before Update can
            // sample WeightOnWheel. Preserve that native break event as contact evidence for this
            // landing, rather than making a hard landing permanently fail the all-gear test.
            bool mainGearSupported = mainGearOnGround || (brokenGearTouchdown && brokenMainGearCount > 0);
            bool noseGearSupported = noseOnGround || (brokenGearTouchdown && noseGearBroken);
            bool landingGearConfigurationValid = gearLocked || brokenGearTouchdown;
            bool validLandingRoll = landingRollArmed && landingGearConfigurationValid &&
                mainGearSupported && noseGearSupported &&
                aircraft.radarAlt <= 4f && Mathf.Abs(body.linearVelocity.y) <= MaximumDeploymentSinkRate &&
                alignmentAngle <= MaximumRunwayAlignmentAngle;

            // Deploy once the touchdown, contact, alignment and speed checks pass.
            if (!deployed && !spent && validLandingRoll &&
                speed <= MaximumChuteDeploymentSpeed && speed > ChuteJettisonSpeed)
            {
                deployed = true;
                landingRollArmed = false;
                Plugin.Log.LogDebug("F-117 drag chute automatically deployed at " + (speed * 3.6f).ToString("0") +
                    " km/h with landing contact confirmed" +
                    (brokenGearTouchdown ? " after gear damage" : " on all gear") +
                    " and runway alignment " + alignmentAngle.ToString("0.0") + " degrees.");
            }

            if (deployed && speed <= ChuteJettisonSpeed)
            {
                deployed = false;
                spent = true;
                Plugin.Log.LogDebug("F-117 drag chute jettisoned at " + (speed * 3.6f).ToString("0") + " km/h.");
            }
            else if (!deployed && landingRollArmed && speed <= ChuteJettisonSpeed)
            {
                // Once the aircraft has slowed to taxi speed, that landing's
                // deployment window is over. A new airborne/touchdown cycle is
                // required, so later taxi braking cannot release the chute.
                landingRollArmed = false;
                Plugin.Log.LogDebug("F-117 drag-chute landing window closed at taxi speed without deployment.");
            }

            // The doors are the game's BayDoor: it swings each one about its hinge and closes
            // it again once the hold lapses after the chute is jettisoned.
            if (deployed)
                foreach (BayDoor door in chuteDoors)
                    if (door != null)
                        door.OpenDoor(ChuteDoorHoldSeconds);
            float openAmount = ChuteDoorOpenAmount();

            bool showChute = deployed && openAmount > 0.18f;
            if (chute.gameObject.activeSelf != showChute)
                chute.gameObject.SetActive(showChute);
            if (showChute)
            {
                float scale = Mathf.SmoothStep(0.08f, 1f, openAmount);
                chute.localScale = chuteFullScale * scale;
            }
        }

        private void OnLandingGearBreak(LandingGear brokenGear)
        {
            if (brokenGear == null)
                return;

            bool isNoseGear = ReferenceEquals(brokenGear, noseGear);
            if (isNoseGear)
                noseGearBroken = true;
            else if (mainGears != null && mainGears.Any(gear => ReferenceEquals(gear, brokenGear)))
                brokenMainGearCount = Mathf.Min(mainGears.Length, brokenMainGearCount + 1);
            else
                return;

            float speed = body != null ? body.linearVelocity.magnitude : 0f;
            bool extendedForLanding = aircraft != null &&
                aircraft.gearState == LandingGear.GearState.LockedExtended;
            bool lowEnoughForTouchdown = aircraft != null && aircraft.radarAlt <= 4f;
            if (wasAirborne && extendedForLanding && lowEnoughForTouchdown &&
                speed >= MinimumLandingTouchdownSpeed)
            {
                wasAirborne = false;
                landingRollArmed = true;
                brokenGearTouchdown = true;
                Plugin.Log.LogDebug("F-117 landing gear broke on touchdown at " +
                    (speed * 3.6f).ToString("0") +
                    " km/h; preserving contact evidence for drag-chute deployment.");
            }
            else if (landingRollArmed)
            {
                // The main-gear edge may have armed the landing roll one physics step before the
                // nose or remaining main gear failed. Keep that failure as valid support evidence.
                brokenGearTouchdown = true;
                Plugin.Log.LogDebug("F-117 landing gear broke during the armed landing roll; " +
                    "drag-chute contact evidence retained.");
            }
        }

        private void OnDestroy()
        {
            if (landingGears != null)
                foreach (LandingGear gear in landingGears)
                    if (gear != null)
                        gear.onGearBreak -= OnLandingGearBreak;
        }

        private void LateUpdate()
        {
            if (!initialized || aircraft == null)
                return;
            if (!stealthAvailable)
                return;

            // BayDoor moves in FixedUpdate. Applying the signature in LateUpdate observes the latest
            // door position for this frame and also wins over any other ordinary per-frame writes.
            UpdateStealthSignature();
        }

        private float ChuteDoorOpenAmount()
        {
            float amount = 0f;
            foreach (BayDoor door in chuteDoors)
                amount = Mathf.Max(amount, OpenAmount(door));
            return amount;
        }

        private static float OpenAmount(BayDoor door)
        {
            return door != null ? Mathf.Clamp01(BayOpenAmount(door)) : 0f;
        }

        private static AccessTools.FieldRef<TOwner, float> FloatFieldRef<TOwner>(FieldInfo field) where TOwner : class
        {
            if (field == null || field.IsStatic || field.FieldType != typeof(float))
                return null;
            try
            {
                return AccessTools.FieldRefAccess<TOwner, float>(field);
            }
            catch (Exception exception)
            {
                Plugin.Log?.LogWarning("F-117 cannot read " + typeof(TOwner).Name + "." + field.Name + ": " + exception.Message);
                return null;
            }
        }

        private void UpdateStealthSignature()
        {
            // Each bay counts once, by its widest-open door, however many door, rod and
            // actuator parts its hardpoint lists.
            float bayPenalty = 0f;
            bool baysOpen = false;
            foreach (BayDoor[] bay in weaponBays)
            {
                float bayOpen = 0f;
                foreach (BayDoor door in bay)
                    bayOpen = Mathf.Max(bayOpen, OpenAmount(door));
                bayPenalty += FullyOpenBayRcs * bayOpen;
                baysOpen |= bayOpen > 0f;
            }
            BaysOpen = baysOpen;

            float gearDeployment = aircraft.gearState == LandingGear.GearState.LockedRetracted ? 0f : 1f;
            if (GearFoldAmount != null && landingGears != null && landingGears.Length > 0)
            {
                float deploymentSum = 0f;
                int validGearCount = 0;
                foreach (LandingGear gear in landingGears)
                {
                    if (gear == null)
                        continue;
                    deploymentSum += 1f - Mathf.Clamp01(GearFoldAmount(gear));
                    validGearCount++;
                }
                if (validGearCount > 0)
                    gearDeployment = deploymentSum / validGearCount;
            }
            float gearPenalty = FullyDeployedGearRcs * gearDeployment;
            // This is the complete signature, not an additive modifier.
            aircraft.RCS = CleanRcs + bayPenalty + gearPenalty;
        }

        private void FixedUpdate()
        {
            if (!initialized || aircraft == null || body == null || aircraft.remoteSim)
                return;

            if (!chuteAvailable || !deployed)
                return;

            Vector3 velocity = body.linearVelocity;
            float speedSquared = velocity.sqrMagnitude;
            if (speedSquared < 1f)
                return;
            float density = Mathf.Max(0.2f, aircraft.GetAirDensity());
            float force = Mathf.Min(MaximumChuteForce, 0.5f * density * ChuteDragArea * speedSquared);
            body.AddForce(-velocity.normalized * force, ForceMode.Force);
        }

        private bool MainGearCarryWeight()
        {
            return mainGears != null && mainGears.Length == 2 &&
                mainGears.All(gear => gear != null && gear.WeightOnWheel(WheelLoadThreshold));
        }

        private static Transform FindDeep(Transform root, string objectName)
        {
            foreach (Transform item in root.GetComponentsInChildren<Transform>(true))
                if (item.name == objectName)
                    return item;
            return null;
        }
    }

    [HarmonyPatch(typeof(AircraftSelectionMenu), "UpdateReadouts")]
    internal static class F117SelectionRcsPatch
    {
        private static readonly FieldInfo PreviewAircraft =
            AccessTools.Field(typeof(AircraftSelectionMenu), "previewAircraft");
        private static readonly FieldInfo RcsLabel =
            AccessTools.Field(typeof(AircraftSelectionMenu), "RCS");

        [HarmonyPostfix]
        private static void Postfix(AircraftSelectionMenu __instance)
        {
            Aircraft preview = PreviewAircraft?.GetValue(__instance) as Aircraft;
            if (!Plugin.IsF117(preview) || preview.definition == null)
                return;

            object label = RcsLabel?.GetValue(__instance);
            PropertyInfo text = label?.GetType().GetProperty("text", BindingFlags.Instance | BindingFlags.Public);
            text?.SetValue(label, preview.definition.radarSize.ToString("F4"), null);
        }
    }

    // The stock capacitor bar shows only while PowerSupply.Users > 0 and JammingPod never adds a user:
    // count a loaded pod as one. Changes only the bar's visibility.
    [DisallowMultipleComponent]
    internal sealed class F117JammerPowerHudRegistration : MonoBehaviour
    {
        private Aircraft aircraft;
        private WeaponManager weaponManager;
        private PowerSupply powerSupply;

        internal static void Attach(Aircraft aircraft)
        {
            if (!Plugin.IsF117(aircraft) || aircraft.weaponManager == null ||
                aircraft.GetComponent<F117JammerPowerHudRegistration>() != null)
                return;
            aircraft.gameObject.AddComponent<F117JammerPowerHudRegistration>().Bind(aircraft);
        }

        private void Bind(Aircraft owner)
        {
            aircraft = owner;
            weaponManager = owner.weaponManager;
            weaponManager.OnWeaponsLoaded += Refresh;
            Refresh();
        }

        private void Refresh()
        {
            PowerSupply supply = JammerLoaded() && aircraft != null ? aircraft.GetPowerSupply() : null;
            if (supply == powerSupply)
                return;
            if (powerSupply != null)
                powerSupply.RemoveUser();
            powerSupply = supply;
            if (powerSupply != null)
            {
                powerSupply.AddUser();
                Plugin.Log.LogDebug("F-117 registered its loaded jammer pod with the stock capacitor HUD.");
            }
        }

        private bool JammerLoaded()
        {
            HardpointSet[] sets = weaponManager == null ? null : weaponManager.hardpointSets;
            return sets != null && sets.Any(set => set != null && set.mount.WeaponMount != null &&
                set.mount.WeaponMount.info != null && set.mount.WeaponMount.info.jammer);
        }

        private void OnDestroy()
        {
            if (weaponManager != null)
                weaponManager.OnWeaponsLoaded -= Refresh;
            if (powerSupply != null)
                powerSupply.RemoveUser();
            powerSupply = null;
        }
    }

    [HarmonyPatch(typeof(Hardpoint), nameof(Hardpoint.ModifyRCS))]
    internal static class InternalStoreRcsPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(Hardpoint __instance)
        {
            // Stores in the bays add no RCS; the jammer pod's own mount has none.
            return !Plugin.IsF117BayStation(__instance);
        }
    }

    [HarmonyPatch(typeof(Hardpoint), nameof(Hardpoint.ModifyDrag))]
    internal static class InternalStoreDragPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(Hardpoint __instance)
        {
            return !Plugin.IsF117BayStation(__instance);
        }
    }
}
