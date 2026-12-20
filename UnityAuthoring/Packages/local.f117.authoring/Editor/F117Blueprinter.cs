using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Blueprinter;
using UnityEditor;
using UnityEngine;

// Everything that touches the Blueprinter Editor toolkit (package com.nikkorap.blueprinter):
// the mod folder, lookup and copying of _PLACEHOLDER game assets, the hangar op asset,
// version stamping and the hand-off to the toolkit's Mod Builder.
internal static class F117Blueprinter
{
    // The toolkit names the AssetBundle after the mod folder, lower-cased. Blueprinter groups
    // .nobp files by that name and loads only the highest modVersion of a group, so keeping the
    // published bundle name makes a new version replace the installed one instead of loading beside it.
    internal const string ModName = "blacknight2u.f117a.nighthawk.nobp";
    internal const string ModRoot = BlueprinterSettings.ModRootFolder + "/" + ModName;
    internal const string GeneratedRoot = ModRoot + "/Generated";
    internal const string DisplayName = "F-117A Nighthawk";

    // Blueprinter compares only major.minor of the manifest gameVersion with the running game.
    internal const int RequiredGameMajor = 0;
    internal const int RequiredGameMinor = 35;

    private const string HangarOpPath = GeneratedRoot + "/OpAddAircraftToHangars.asset";

    internal static void RequireToolkit()
    {
        if (!GameAssemblies.IsInstalled)
            throw new InvalidOperationException("Blueprinter > Project Setup has not imported the game assemblies.");
        if (!AssetDatabase.IsValidFolder(BlueprinterSettings.GameAssetRootFolder))
            throw new InvalidOperationException("Blueprinter > Project Setup has not imported the game assets (" +
                BlueprinterSettings.GameAssetRootFolder + " is missing).");
        string installed = GameAssemblies.InstalledGameVersion;
        if (!System.Version.TryParse(installed, out System.Version game) ||
            game.Major != RequiredGameMajor || game.Minor != RequiredGameMinor)
            throw new InvalidOperationException("The Blueprinter project is set up for game version '" + installed +
                "'; the F-117 needs " + RequiredGameMajor + "." + RequiredGameMinor + ".x.");
        if (!AssetDatabase.IsValidFolder(ModRoot))
            throw new InvalidOperationException("The F-117 mod folder is missing: " + ModRoot);
    }

    // A game asset imported by the toolkit: <name>_PLACEHOLDER.<ext> somewhere under _donotship.
    // The Mod Builder only accepts references to the main object of a placeholder file (audio mixer
    // groups excepted), so anything else is rejected here with the candidates listed.
    internal static UnityEngine.Object GameAsset(string name, string typeName,
        Func<UnityEngine.Object, bool> accept = null)
    {
        string fileStem = name + BlueprinterSettings.PlaceholderSuffix;
        var matches = new List<UnityEngine.Object>();
        var rejected = new List<string>();
        foreach (string guid in AssetDatabase.FindAssets(fileStem, new[] { BlueprinterSettings.GameAssetRootFolder }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (!string.Equals(Path.GetFileNameWithoutExtension(path), fileStem, StringComparison.Ordinal) ||
                !BlueprinterAssets.IsGameAssetPath(path))
                continue;
            UnityEngine.Object main = AssetDatabase.LoadMainAssetAtPath(path);
            if (main == null || !IsType(main, typeName) || (accept != null && !accept(main)))
            {
                rejected.Add(path + " (" + (main == null ? "unloadable" : main.GetType().Name) + ")");
                continue;
            }
            matches.Add(main);
        }

        // The importer moves a second export of the same file name into a __dedupe folder.
        if (matches.Count > 1)
        {
            List<UnityEngine.Object> primary = matches
                .Where(asset => AssetDatabase.GetAssetPath(asset).IndexOf("/__dedupe/", StringComparison.Ordinal) < 0)
                .ToList();
            if (primary.Count == 1)
                matches = primary;
        }
        if (matches.Count != 1)
            throw new InvalidOperationException("Expected exactly one game " + typeName + " named '" + name +
                "' under " + BlueprinterSettings.GameAssetRootFolder + ", found " + matches.Count + ": " +
                string.Join(", ", matches.Select(AssetDatabase.GetAssetPath)) +
                (rejected.Count > 0 ? "; rejected: " + string.Join(", ", rejected) : string.Empty));
        return matches[0];
    }

    internal static T GameAsset<T>(string name, Func<T, bool> accept = null) where T : UnityEngine.Object
    {
        return (T)GameAsset(name, typeof(T).Name, accept == null
            ? (Func<UnityEngine.Object, bool>)null
            : asset => accept((T)asset));
    }

    private static bool IsType(UnityEngine.Object asset, string typeName)
    {
        for (Type type = asset.GetType(); type != null; type = type.BaseType)
            if (type.Name == typeName)
                return true;
        return false;
    }

    // Copies a placeholder prefab into the mod folder so it can be edited. The copy keeps every
    // reference the stock prefab has to other placeholders; the Mod Builder turns those into
    // manifest patches, and only the copy is written into the bundle.
    internal static GameObject CopyGamePrefab(string gameName, string destinationPath,
        Func<GameObject, bool> accept = null)
    {
        GameObject source = GameAsset(gameName, accept);
        string sourcePath = AssetDatabase.GetAssetPath(source);
        if (AssetDatabase.LoadMainAssetAtPath(destinationPath) != null)
            AssetDatabase.DeleteAsset(destinationPath);
        if (!AssetDatabase.CopyAsset(sourcePath, destinationPath))
            throw new InvalidOperationException("Unity could not copy " + sourcePath + " to " + destinationPath + ".");
        AssetDatabase.ImportAsset(destinationPath,
            ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
        GameObject copy = AssetDatabase.LoadAssetAtPath<GameObject>(destinationPath);
        if (copy == null)
            throw new InvalidOperationException("Unity did not import the copied prefab " + destinationPath + ".");
        if (PrefabUtility.GetPrefabAssetType(copy) == PrefabAssetType.Variant)
            throw new InvalidOperationException(destinationPath + " was copied as a prefab variant; " +
                "the F-117 UI prefabs must be self-contained.");
        return copy;
    }

    internal static GameObject EditPrefab(string path, Action<GameObject> edit)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            edit(root);
            if (PrefabUtility.SaveAsPrefabAsset(root, path) == null)
                throw new InvalidOperationException("Unity did not save " + path + ".");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
        return AssetDatabase.LoadAssetAtPath<GameObject>(path);
    }

    internal sealed class HangarSpec
    {
        internal readonly string UnitJsonKey;
        internal readonly string[] HangarNames;

        internal HangarSpec(string unitJsonKey, params string[] hangarNames)
        {
            UnitJsonKey = unitJsonKey;
            HangarNames = hangarNames;
        }
    }

    // Replaces the hand-written OpAddToHangar manifest entry. OpAddToEncyclopedia needs no asset:
    // the Mod Builder adds every AircraftDefinition (and WeaponMount) found in the mod folder.
    internal static void CreateHangarOp(string aircraftJsonKey, IEnumerable<HangarSpec> hangars)
    {
        OpAddAircraftToHangars op = ScriptableObject.CreateInstance<OpAddAircraftToHangars>();
        op.name = "OpAddAircraftToHangars";
        op.aircraftJsonKey = aircraftJsonKey;
        op.hangars = hangars.Select(spec => new OpAddAircraftToHangars.HangarTarget
        {
            hangarUnitJsonKey = spec.UnitJsonKey,
            hangarNames = spec.HangarNames.ToList()
        }).ToList();
        if (op.IsEmpty || op.BuildPayload() == null)
            throw new InvalidOperationException("The F-117 hangar op is not valid for the Mod Builder.");
        AssetDatabase.CreateAsset(op, HangarOpPath);
    }

    // Stamps modinfo.json and runs the toolkit's own Mod Builder. ModBuilder.Build reports failure
    // only through the console, so its error log is captured and the produced file is re-opened.
    internal static string BuildMod(string version, string outputFolder)
    {
        RequireToolkit();
        if (!ModBuilder.ValidateVersion(version, out string normalized) ||
            !string.Equals(normalized, version, StringComparison.Ordinal))
            throw new InvalidOperationException("'" + version + "' is not a Blueprinter mod version (1.2.3).");
        string fullOutput = Path.GetFullPath(outputFolder);
        if (BlueprinterAssets.IsPathInsideAssets(fullOutput))
            throw new InvalidOperationException("The build output folder must be outside Assets: " +
                F117AuthoringUtil.LogPath(fullOutput));

        ModInfo.Save(ModName, DisplayName, version);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

        var errors = new List<string>();
        Application.LogCallback capture = (condition, stackTrace, type) =>
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
                errors.Add(condition);
        };
        Application.logMessageReceived += capture;
        try
        {
            ModBuilder.Build(ModName, DisplayName, version, fullOutput);
        }
        finally
        {
            Application.logMessageReceived -= capture;
        }
        if (errors.Count > 0)
            throw new InvalidOperationException("The Blueprinter Mod Builder reported errors: " +
                string.Join(" | ", errors));

        string bundlePath = Path.Combine(fullOutput,
            BlueprinterAssets.SanitizeFileName(DisplayName + "_" + version) + ".nobp");
        if (!File.Exists(bundlePath))
            throw new InvalidOperationException("The Blueprinter Mod Builder did not produce " +
                F117AuthoringUtil.LogPath(bundlePath) + ".");
        VerifyBuiltMod(bundlePath, version);
        return bundlePath;
    }

    private static void VerifyBuiltMod(string bundlePath, string version)
    {
        AssetBundle probe = AssetBundle.LoadFromFile(bundlePath);
        if (probe == null)
            throw new InvalidOperationException("Unity could not reopen the completed F-117 bundle.");
        PatchManifest manifest;
        string manifestJson;
        string bundleName;
        try
        {
            bundleName = probe.name;
            TextAsset text = probe.LoadAsset<TextAsset>("patch_manifest");
            if (text == null)
                throw new InvalidOperationException("The completed F-117 bundle has no patch_manifest.");
            manifestJson = text.text;
            manifest = JsonUtility.FromJson<PatchManifest>(manifestJson);
        }
        finally
        {
            probe.Unload(true);
        }

        var problems = new List<string>();
        if (!string.Equals(bundleName, ModName.ToLowerInvariant(), StringComparison.Ordinal))
            problems.Add("bundle name '" + bundleName + "'");
        if (manifest == null || !string.Equals(manifest.modName, DisplayName, StringComparison.Ordinal))
            problems.Add("modName");
        else
        {
            if (!string.Equals(manifest.modVersion, version, StringComparison.Ordinal))
                problems.Add("modVersion '" + manifest.modVersion + "'");
            if (!System.Version.TryParse(manifest.gameVersion, out System.Version game) ||
                game.Major != RequiredGameMajor || game.Minor != RequiredGameMinor)
                problems.Add("gameVersion '" + manifest.gameVersion + "'");
            if (manifest.schemaVersion > 4)
                problems.Add("schemaVersion " + manifest.schemaVersion);
            string[] ops = manifest.Ops.Select(op => op.opId).ToArray();
            foreach (string required in new[] { "OpAddAircraftToHangars", "OpAddToEncyclopedia" })
                if (!ops.Contains(required))
                    problems.Add("missing op " + required);

            // Member paths of serialized fields the 0.35 game classes do not have.
            string[] legacy = { ".weapons[", "turbineAudio", "thrustAudio" };
            LocationRef[] locations = manifest.Patches.SelectMany(patch => patch.PatchLocations).ToArray();
            foreach (LocationRef location in locations)
            {
                if (location.asset == null || location.asset.locator == null ||
                    !location.asset.locator.StartsWith(ModRoot + "/", StringComparison.Ordinal))
                    problems.Add("patch location outside the mod folder: " + location.id);
                else if (legacy.Any(token => (location.memberPath ?? string.Empty).IndexOf(token, StringComparison.Ordinal) >= 0))
                    problems.Add("0.34 member path " + location.id + " " + location.memberPath);
            }
            foreach (string required in new[]
            {
                "DefaultPlayerLoadout._mounts[0].WeaponMount", "StandardLoadouts[0].loadout._mounts[0].WeaponMount"
            })
                if (!locations.Any(location => location.memberPath == required))
                    problems.Add("missing patch " + required);
            // The F-117's own manifest contract (hangars, donor names, jammer, engines, weapons,
            // countermeasures, gear sounds, mixer routing, HUD icon, AircraftSkin shader, seat mesh).
            problems.AddRange(F117ContractValidator.BuiltManifestProblems(manifest, manifestJson));
        }
        if (problems.Count > 0)
            throw new InvalidOperationException("The completed F-117 bundle failed its manifest contract: " +
                string.Join("; ", problems));
    }
}
