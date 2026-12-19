using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

namespace Blacknight2u.F117Nighthawk
{
    // The aircraft bundle is the unchanged asset published for Nuclear Option 0.34.
    // Nuclear Option 0.35 changed three pieces of serialized data that the bundle
    // still stores in the old form:
    //
    //   Loadouts   Loadout.weapons and AircraftParameters.loadouts were replaced by
    //              Loadout.mounts and AircraftParameters.DefaultPlayerLoadout.
    //   Autopilot  AutopilotPlane.preventInvertedFlight became bankLimit.
    //   Audio      Turbojet.turbineAudio and JetNozzle.thrustAudio were replaced by
    //              per-engine spool/intake sources and an aircraft-level sound set.
    //              The game dereferences the new sources on every physics tick.
    //
    // This class moves the old data to the new layout at load time, so the same
    // bundle keeps working. A bundle rebuilt for 0.35 makes every step a no-op.
    internal static class F117BundleMigration
    {
        private const string ParametersAssetName = "F117A_Nighthawk_Parameters";

        // Nuclear Option 0.34 read aircraftParameters.loadouts[1] as the player default.
        private const int LegacyPlayerLoadoutIndex = 1;

        // 0.34 capped the autopilot at 135 degrees of bank when preventInvertedFlight
        // was set, as it is in the bundle.
        private const float LegacyNonInvertedBankLimit = 135f;

        // Turbojet.turbineMaxPitch stored in the bundle. Used only without a donor.
        private const float LegacyTurbineMaxPitch = 1.35f;

        // The bundle borrowed the FS-12 Revoker engine clips; borrow its 0.35 sound set.
        private static readonly string[] PreferredAudioDonorPrefabs = { "Fighter1", "Multirole1", "trainer" };

        // Private serialized fields added in Nuclear Option 0.35. They are listed as
        // literal lookups so Tools/Audits/Test-GameCompatibility.ps1 checks each one.
        private static readonly FieldInfo AutopilotBankLimit = AccessTools.Field(typeof(AutopilotPlane), "bankLimit");
        private static readonly FieldInfo UseDirectionalAudio = AccessTools.Field(typeof(Aircraft), "useDirectionalAudio");
        private static readonly FieldInfo DistantAudio = AccessTools.Field(typeof(Aircraft), "distantAudio");
        private static readonly FieldInfo AircraftNozzles = AccessTools.Field(typeof(Aircraft), "nozzles");
        private static readonly FieldInfo TurbineAirInteriorSound = AccessTools.Field(typeof(Aircraft), "turbineAirInteriorSound");
        private static readonly FieldInfo TurbineAirExteriorSound = AccessTools.Field(typeof(Aircraft), "turbineAirExteriorSound");
        private static readonly FieldInfo SpoolAudio = AccessTools.Field(typeof(Turbojet), "turbineSpoolAudio");
        private static readonly FieldInfo IntakeAudio = AccessTools.Field(typeof(Turbojet), "turbineIntakeAudio");
        private static readonly FieldInfo InteriorSpoolSound = AccessTools.Field(typeof(Turbojet), "interiorSpoolSound");
        private static readonly FieldInfo ExteriorSpoolSound = AccessTools.Field(typeof(Turbojet), "exteriorSpoolSound");
        private static readonly FieldInfo SpoolBasePitch = AccessTools.Field(typeof(Turbojet), "turbineAudioBasePitch");
        private static readonly FieldInfo SpoolPitchRange = AccessTools.Field(typeof(Turbojet), "turbineAudioPitchRange");

        private static readonly FieldInfo[] AircraftAudioSources =
        {
            AccessTools.Field(typeof(Aircraft), "turbineAirAudio"),
            AccessTools.Field(typeof(Aircraft), "intakeAirAudio"),
            AccessTools.Field(typeof(Aircraft), "intakeAirDistantAudio"),
            AccessTools.Field(typeof(Aircraft), "exhaustAirMinAudio"),
            AccessTools.Field(typeof(Aircraft), "exhaustAirMaxAudio"),
            AccessTools.Field(typeof(Aircraft), "exhaustAirDistantAudio")
        };

        private static readonly FieldInfo[] AircraftAudioValues =
        {
            TurbineAirInteriorSound, TurbineAirExteriorSound,
            AccessTools.Field(typeof(Aircraft), "turbineAirBasePitch"),
            AccessTools.Field(typeof(Aircraft), "turbineAirPitchRange"),
            AccessTools.Field(typeof(Aircraft), "flightSoundVolume")
        };

        private static readonly FieldInfo[] TurbojetAudioValues =
        {
            InteriorSpoolSound, ExteriorSpoolSound, SpoolBasePitch, SpoolPitchRange,
            AccessTools.Field(typeof(Turbojet), "turbineAudioVolume")
        };

        private static readonly Regex LegacyPresetPath = new Regex(
            @"^StandardLoadouts\[(\d+)\]\.loadout\.weapons\[(\d+)\]$", RegexOptions.CultureInvariant);

        private static readonly Regex LegacyLoadoutPath = new Regex(
            @"^loadouts\[(\d+)\]\.weapons\[(\d+)\]$", RegexOptions.CultureInvariant);

        private static int presetReferences;
        private static int playerReferences;
        private static int duplicateReferences;
        private static bool loggedPathFailure;

        // Returns true when the path is one of the bundle's 0.34 loadout references.
        // "applied" is then the result Blueprinter should report for the location.
        internal static bool TryApplyLegacyLoadoutPath(object target, string memberPath, object asset,
            out bool applied)
        {
            applied = false;
            if (memberPath == null || memberPath.IndexOf(".weapons[", StringComparison.Ordinal) < 0)
                return false;
            AircraftParameters parameters = target as AircraftParameters;
            if (parameters == null ||
                !string.Equals(parameters.name, ParametersAssetName, StringComparison.Ordinal))
                return false;

            Match match = LegacyPresetPath.Match(memberPath);
            bool preset = match.Success;
            if (!preset)
            {
                match = LegacyLoadoutPath.Match(memberPath);
                if (!match.Success)
                    return false;
            }

            WeaponMount mount = asset as WeaponMount;
            if (mount == null ||
                !int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int index) ||
                !int.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int slot) ||
                slot >= Loadout.MAX_MOUNTS)
                return true;

            if (preset)
            {
                StandardLoadout[] presets = parameters.StandardLoadouts;
                if (presets == null || index >= presets.Length || presets[index] == null)
                    return true;
                if (presets[index].loadout == null)
                    presets[index].loadout = new Loadout(new List<Loadout.Mount>());
                SetMount(presets[index].loadout, slot, mount);
                presetReferences++;
            }
            else if (index == LegacyPlayerLoadoutIndex)
            {
                if (parameters.DefaultPlayerLoadout == null)
                    parameters.DefaultPlayerLoadout = new Loadout(new List<Loadout.Mount>());
                SetMount(parameters.DefaultPlayerLoadout, slot, mount);
                playerReferences++;
            }
            else
            {
                // The other 0.34 loadouts[] entries repeat the standard presets and
                // have no counterpart in 0.35.
                duplicateReferences++;
            }
            applied = true;
            return true;
        }

        internal static void ReportPathFailure(Exception exception)
        {
            if (loggedPathFailure)
                return;
            loggedPathFailure = true;
            Plugin.Log.LogError("F-117 legacy loadout migration failed; Blueprinter's own handling was used. " +
                exception);
        }

        // Runs after Blueprinter has applied every reference patch and registry op.
        internal static void Apply(Encyclopedia encyclopedia)
        {
            if (Encyclopedia.Lookup == null ||
                !Encyclopedia.Lookup.TryGetValue(Plugin.AircraftKey, out UnitDefinition unit) ||
                !(unit is AircraftDefinition definition) || definition.unitPrefab == null ||
                definition.aircraftParameters == null)
            {
                Plugin.Log.LogError("F-117 definition is not registered; the 0.35 bundle migration did not run.");
                return;
            }
            Aircraft prefab = definition.unitPrefab.GetComponent<Aircraft>();
            if (prefab == null)
            {
                Plugin.Log.LogError("F-117 prefab has no Aircraft component; the 0.35 bundle migration did not run.");
                return;
            }

            Run("loadout", () => NormalizeLoadouts(definition.aircraftParameters, prefab));
            Run("autopilot", () => MigrateAutopilot(prefab));
            Run("engine audio", () => MigrateEngineAudio(encyclopedia, definition, prefab));
        }

        private static void Run(string stage, Action action)
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                Plugin.Log.LogError("F-117 " + stage + " migration failed: " + exception);
            }
        }

        private static void SetMount(Loadout loadout, int slot, WeaponMount mount)
        {
            List<Loadout.Mount> mounts = loadout.mounts;
            while (mounts.Count <= slot)
                mounts.Add(Loadout.Mount.Empty);
            mounts[slot] = Loadout.Mount.FromWeaponMountSafe(mount);
        }

        private static bool IsArmed(Loadout loadout)
        {
            return loadout != null && loadout.mounts.Any(mount => mount.MountType != MountType.Empty);
        }

        private static void Resize(Loadout loadout, int count)
        {
            List<Loadout.Mount> mounts = loadout.mounts;
            while (mounts.Count < count)
                mounts.Add(Loadout.Mount.Empty);
            if (mounts.Count > count)
                mounts.RemoveRange(count, mounts.Count - count);
        }

        // The 0.35 weapon manager discards any loadout whose mount count differs from
        // the number of hardpoint sets, and the AI skips presets that are shorter.
        private static void NormalizeLoadouts(AircraftParameters parameters, Aircraft prefab)
        {
            WeaponManager manager = prefab.weaponManager;
            if (manager == null || manager.hardpointSets == null)
                throw new InvalidOperationException("the prefab has no weapon manager");
            int sets = manager.hardpointSets.Length;

            StandardLoadout[] presets = parameters.StandardLoadouts ?? new StandardLoadout[0];
            int armed = 0;
            foreach (StandardLoadout preset in presets)
            {
                if (preset == null)
                    continue;
                if (preset.loadout == null)
                    preset.loadout = new Loadout(new List<Loadout.Mount>());
                Resize(preset.loadout, sets);
                if (IsArmed(preset.loadout))
                    armed++;
            }

            if (parameters.DefaultPlayerLoadout == null)
                parameters.DefaultPlayerLoadout = new Loadout(new List<Loadout.Mount>());
            if (!IsArmed(parameters.DefaultPlayerLoadout))
            {
                StandardLoadout source =
                    presets.Skip(LegacyPlayerLoadoutIndex).FirstOrDefault(preset => preset != null && IsArmed(preset.loadout)) ??
                    presets.FirstOrDefault(preset => preset != null && IsArmed(preset.loadout));
                if (source != null)
                    parameters.DefaultPlayerLoadout = source.loadout.Clone();
            }
            Resize(parameters.DefaultPlayerLoadout, sets);

            if (presets.Length > 0 && armed == 0)
            {
                Plugin.Log.LogError("F-117 standard loadouts are empty after loading: the 0.34 loadout " +
                    "references were not migrated. Blueprinter 2.2.1 or later is required.");
                return;
            }
            Plugin.Log.LogInfo("F-117 loadouts migrated to the 0.35 mount layout: " + armed + " of " +
                presets.Length + " presets armed, " + sets + " mounts each (" + presetReferences +
                " preset and " + playerReferences + " default references moved, " + duplicateReferences +
                " duplicate 0.34 entries dropped).");
        }

        private static void MigrateAutopilot(Aircraft prefab)
        {
            AutopilotPlane autopilot = prefab.GetComponentInChildren<AutopilotPlane>(true);
            if (autopilot == null)
                return;
            if (AutopilotBankLimit == null)
                throw new MissingFieldException(nameof(AutopilotPlane), "bankLimit");
            if ((float)AutopilotBankLimit.GetValue(autopilot) < 180f)
                return;
            AutopilotBankLimit.SetValue(autopilot, LegacyNonInvertedBankLimit);
        }

        private static void RequireAudioFields()
        {
            IEnumerable<FieldInfo> fields = new[] { UseDirectionalAudio, DistantAudio, AircraftNozzles, SpoolAudio, IntakeAudio }
                .Concat(AircraftAudioSources).Concat(AircraftAudioValues).Concat(TurbojetAudioValues);
            if (fields.Any(field => field == null))
                throw new MissingFieldException("Nuclear Option's engine audio fields changed; " +
                    "the F-117 audio migration must be updated for this game version.");
        }

        private static AudioSource Source(FieldInfo field, object owner)
        {
            return field.GetValue(owner) as AudioSource;
        }

        private static bool HasClip(FieldInfo field, object owner)
        {
            AudioSource source = Source(field, owner);
            return source != null && source.clip != null;
        }

        private static bool IsSet(FieldInfo field, object owner)
        {
            // Unity objects compare equal to null once destroyed or never assigned.
            return field.GetValue(owner) as UnityEngine.Object != null;
        }

        private static void CopyFields(object from, object to, FieldInfo[] fields)
        {
            foreach (FieldInfo field in fields)
                field.SetValue(to, field.GetValue(from));
        }

        private static bool IsAudioWired(Aircraft aircraft, Turbojet[] engines)
        {
            if (engines.Any(engine => Source(SpoolAudio, engine) == null || Source(IntakeAudio, engine) == null))
                return false;
            if (!(bool)UseDirectionalAudio.GetValue(aircraft))
                return Source(DistantAudio, aircraft) != null;
            JetNozzle[] nozzles = AircraftNozzles.GetValue(aircraft) as JetNozzle[];
            return nozzles != null && nozzles.Length > 0 &&
                   AircraftAudioSources.All(field => Source(field, aircraft) != null);
        }

        private static Turbojet FindDonorEngine(Aircraft aircraft)
        {
            if (aircraft == null || !(bool)UseDirectionalAudio.GetValue(aircraft) ||
                AircraftAudioSources.Any(field => !HasClip(field, aircraft)) ||
                !IsSet(TurbineAirInteriorSound, aircraft) || !IsSet(TurbineAirExteriorSound, aircraft))
                return null;
            return aircraft.GetComponentsInChildren<Turbojet>(true).FirstOrDefault(engine =>
                HasClip(SpoolAudio, engine) && HasClip(IntakeAudio, engine) &&
                IsSet(InteriorSpoolSound, engine) && IsSet(ExteriorSpoolSound, engine));
        }

        private static Aircraft FindAudioDonor(Encyclopedia encyclopedia, AircraftDefinition self,
            out Turbojet donorEngine)
        {
            IEnumerable<AircraftDefinition> definitions = encyclopedia != null && encyclopedia.aircraft != null
                ? encyclopedia.aircraft
                : Encyclopedia.Lookup.Values.OfType<AircraftDefinition>();
            List<Aircraft> candidates = definitions
                .Where(definition => definition != null && definition != self && definition.unitPrefab != null)
                .Select(definition => definition.unitPrefab.GetComponent<Aircraft>())
                .Where(aircraft => aircraft != null)
                .Distinct()
                .OrderBy(aircraft =>
                {
                    int rank = Array.IndexOf(PreferredAudioDonorPrefabs, aircraft.name);
                    return rank < 0 ? PreferredAudioDonorPrefabs.Length : rank;
                })
                .ThenBy(aircraft => aircraft.name, StringComparer.Ordinal)
                .ToList();
            foreach (Aircraft candidate in candidates)
            {
                donorEngine = FindDonorEngine(candidate);
                if (donorEngine != null)
                    return candidate;
            }
            donorEngine = null;
            return null;
        }

        private static AudioSource[] EngineSources(Turbojet engine)
        {
            // The bundle carries two sources per engine: 0.34 turbine and thrust audio.
            while (engine.GetComponents<AudioSource>().Length < 2)
                engine.gameObject.AddComponent<AudioSource>();
            return engine.GetComponents<AudioSource>();
        }

        private static void MigrateEngineAudio(Encyclopedia encyclopedia, AircraftDefinition definition,
            Aircraft prefab)
        {
            Turbojet[] engines = prefab.GetComponentsInChildren<Turbojet>(true);
            JetNozzle[] nozzles = prefab.GetComponentsInChildren<JetNozzle>(true);
            if (engines.Length == 0 || nozzles.Length == 0)
                throw new InvalidOperationException("the prefab has no jet engines or nozzles");
            RequireAudioFields();
            if (IsAudioWired(prefab, engines))
                return;

            Aircraft donor = FindAudioDonor(encyclopedia, definition, out Turbojet donorEngine);
            if (donor == null)
            {
                WireLegacyAudio(prefab, engines);
                Plugin.Log.LogWarning("F-117 found no stock jet sound set to borrow; engine audio uses " +
                    "the 0.34 clips on the 0.35 audio system.");
                return;
            }

            AudioSource donorSpool = Source(SpoolAudio, donorEngine);
            AudioSource donorIntake = Source(IntakeAudio, donorEngine);
            foreach (Turbojet engine in engines)
            {
                AudioSource[] sources = EngineSources(engine);
                CopyAudioSource(donorSpool, sources[0]);
                CopyAudioSource(donorIntake, sources[1]);
                SpoolAudio.SetValue(engine, sources[0]);
                IntakeAudio.SetValue(engine, sources[1]);
                CopyFields(donorEngine, engine, TurbojetAudioValues);
            }

            foreach (FieldInfo field in AircraftAudioSources)
            {
                AudioSource source = prefab.gameObject.AddComponent<AudioSource>();
                CopyAudioSource(Source(field, donor), source);
                field.SetValue(prefab, source);
            }
            CopyFields(donor, prefab, AircraftAudioValues);
            AircraftNozzles.SetValue(prefab, nozzles);
            UseDirectionalAudio.SetValue(prefab, true);

            Plugin.Log.LogInfo("F-117 engine audio migrated to the 0.35 audio system with the stock '" +
                donor.name + "' sound set (" + engines.Length + " engines, " + nozzles.Length + " nozzles).");
        }

        // No stock sound set is available: keep the bundle's own clips and reproduce the
        // 0.34 turbine pitch (rpm / maxRPM * turbineMaxPitch) with the 0.35 formula
        // (basePitch + (rpm / maxRPM - 0.3) / 0.7 * pitchRange).
        private static void WireLegacyAudio(Aircraft prefab, Turbojet[] engines)
        {
            AudioSource distant = null;
            foreach (Turbojet engine in engines)
            {
                AudioSource[] sources = EngineSources(engine);
                AudioSource spool = sources[0];
                AudioSource intake = sources[1];
                if (distant == null)
                {
                    distant = prefab.gameObject.AddComponent<AudioSource>();
                    CopyAudioSource(intake, distant);
                    LoopSilently(distant);
                }
                intake.clip = spool.clip;
                LoopSilently(spool);
                LoopSilently(intake);
                SpoolAudio.SetValue(engine, spool);
                IntakeAudio.SetValue(engine, intake);
                InteriorSpoolSound.SetValue(engine, spool.clip);
                ExteriorSpoolSound.SetValue(engine, spool.clip);
                SpoolBasePitch.SetValue(engine, 0.3f * LegacyTurbineMaxPitch);
                SpoolPitchRange.SetValue(engine, 0.7f * LegacyTurbineMaxPitch);
            }
            DistantAudio.SetValue(prefab, distant);
            UseDirectionalAudio.SetValue(prefab, false);
        }

        // 0.35 never calls Play on these sources: it enables looping play-on-awake
        // sources and drives their volume.
        private static void LoopSilently(AudioSource source)
        {
            source.playOnAwake = true;
            source.loop = true;
            source.volume = 0f;
        }

        private static void CopyAudioSource(AudioSource from, AudioSource to)
        {
            to.clip = from.clip;
            to.outputAudioMixerGroup = from.outputAudioMixerGroup;
            to.mute = from.mute;
            to.bypassEffects = from.bypassEffects;
            to.bypassListenerEffects = from.bypassListenerEffects;
            to.bypassReverbZones = from.bypassReverbZones;
            to.playOnAwake = from.playOnAwake;
            to.loop = from.loop;
            to.priority = from.priority;
            to.volume = from.volume;
            to.pitch = from.pitch;
            to.panStereo = from.panStereo;
            to.spatialBlend = from.spatialBlend;
            to.reverbZoneMix = from.reverbZoneMix;
            to.dopplerLevel = from.dopplerLevel;
            to.spread = from.spread;
            to.minDistance = from.minDistance;
            to.maxDistance = from.maxDistance;
            to.spatialize = from.spatialize;
            to.spatializePostEffects = from.spatializePostEffects;
            to.velocityUpdateMode = from.velocityUpdateMode;
            to.ignoreListenerPause = from.ignoreListenerPause;
            to.ignoreListenerVolume = from.ignoreListenerVolume;
            // Scalar setters above replace a curve with a constant, so curves go last.
            CopyCurve(from, to, AudioSourceCurveType.SpatialBlend);
            CopyCurve(from, to, AudioSourceCurveType.ReverbZoneMix);
            CopyCurve(from, to, AudioSourceCurveType.Spread);
            if (from.rolloffMode == AudioRolloffMode.Custom)
                CopyCurve(from, to, AudioSourceCurveType.CustomRolloff);
            to.rolloffMode = from.rolloffMode;
            to.enabled = from.enabled;
        }

        private static void CopyCurve(AudioSource from, AudioSource to, AudioSourceCurveType type)
        {
            AnimationCurve curve = from.GetCustomCurve(type);
            if (curve != null && curve.length > 0)
                to.SetCustomCurve(type, curve);
        }
    }

    // Blueprinter resolves each bundle reference by walking a serialized member path.
    // The bundle's weapon references use the 0.34 loadout paths, which no longer exist.
    [HarmonyPatch]
    internal static class F117LegacyLoadoutPathPatch
    {
        private static MethodBase TargetMethod()
        {
            return AccessTools.Method("Blueprinter.MemberPathSetter:TryApply",
                       new[] { typeof(object), typeof(string), typeof(object) })
                   ?? throw new MissingMethodException("Blueprinter.MemberPathSetter.TryApply");
        }

        [HarmonyPrefix]
        private static bool Prefix(object __0, string __1, object __2, ref bool __result)
        {
            try
            {
                if (!F117BundleMigration.TryApplyLegacyLoadoutPath(__0, __1, __2, out bool applied))
                    return true;
                __result = applied;
                return false;
            }
            catch (Exception exception)
            {
                F117BundleMigration.ReportPathFailure(exception);
                return true;
            }
        }
    }
}
