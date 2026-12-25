# Development

## Source layout

- `F117_Production_Master.blend` is the canonical model.
- `UnityAuthoring/Assets/Blueprinter/Mods/blacknight2u.f117a.nighthawk.nobp`
  is the mod folder: `Models/F117_Production.fbx` is the Unity export, and
  `Textures` and `UI` contain authored source assets.
- `UnityAuthoring/Assets/F117Source/Textures` contains the exterior source
  textures and `UnityAuthoring/Assets/F117Authoring` the hinge data.
- `UnityAuthoring/Packages/local.f117.authoring/Editor` contains the assembler,
  builder, inspector, and runtime-contract validator.
- `Plugin` contains the aircraft-scoped BepInEx runtime integration.
- `Package/blacknight2u.f117a.nighthawk` contains release metadata and the
  user-facing package README. Compiled artifacts are intentionally ignored.
- `Tools` contains the restore, export, audit, test and release scripts.

Clone with Git LFS enabled so the Blender and FBX assets are materialized.

## Restore on a new computer

```powershell
pwsh -File Tools/Build/Restore-Workspace.ps1 -GameDir "C:\Program Files (x86)\Steam\steamapps\common\Nuclear Option"
dotnet build Plugin/F117Nighthawk.csproj -c Release
```

Use PowerShell 7, Git LFS, Python 3.11 or newer, a .NET SDK, and a game installation
with BepInEx 5. Restore downloads the dependency versions in
`Build/dependencies.lock.json`, verifies SHA-256 hashes, creates a Python
environment under `artifacts/python`, and
records absolute paths in `artifacts/workspace.json`. Re-running restore verifies
and reuses the same files. It never writes into the installed game.

`Build/source-assets.json` records the authored source files and their sizes and
hashes. GitHub Actions checks this inventory with LFS materialized. Deliberate
asset edits require `python Tools/Build/check_source_assets.py --write`; review
the resulting inventory changes before committing.

What is where:

- In Git/Git LFS: the Blender file, Unity FBX, textures, UI images, import
  metadata and editor scripts.
- Downloaded by restore, hash-checked: the Blueprinter DLL listed in
  `Build/dependencies.lock.json`.
- Local only, never committed: the game and BepInEx assemblies and the
  Blueprinter authoring project with its game-owned assets.

## Local requirements

- Blender with Python support
- Unity `6000.3.28f1`, the game's editor version, for building the aircraft file
- A local Nuclear Option installation
- A Blueprinter authoring project on Unity `6000.3.28f1` containing its required
  game-owned assets
- A .NET SDK capable of building `netstandard2.1`

## Export the model

Run Blender from the repository root:

```powershell
blender --background F117_Production_Master.blend --python Tools/Export/export_f117.py -- --output UnityAuthoring/Assets/Blueprinter/Mods/blacknight2u.f117a.nighthawk.nobp/Models/F117_Production.fbx
```

The exporter validates and reapplies the three cockpit-display UV regions before
writing the FBX. It refuses to modify any Blender file other than the canonical
master. The builder accepts only the FBX pinned by SHA-256 in
`F117ContractValidator.cs`; after a new export, add its pin and point
`ActiveModel` at it.

## Build the runtime plugin

`GameDir` defaults to Steam's standard Windows installation path and may be
overridden:

```powershell
dotnet build Plugin/F117Nighthawk.csproj -c Release -p:GameDir="D:\Games\Nuclear Option"
```

The build consumes only game assemblies and BepInEx. The plugin targets `netstandard2.1`, as the game's Unity 6
assemblies require.

## Build and validate the aircraft file

Copy the `Assets` and `Packages` folders of `UnityAuthoring` into a configured
Blueprinter authoring project, close any editor that has the project open, then
run:

```powershell
& "<Unity 6000.3.28f1>\Editor\Unity.exe" -batchmode -nographics -projectPath "<authoring-project>" -logFile "<build.log>" -executeMethod F117Builder.BuildFromCommandLine
```

The builder runs `F117ContractValidator.Validate` before writing the bundle; a
failed contract fails the build and Unity exits with code 1. Validation must
report `PASS`. The same build is available in the editor menu as
**F-117A Nighthawk > Build Blueprinter Bundle**.

The builder writes the game's current data layout into the aircraft file and
stamps the manifest with `modVersion` and `gameVersion`. Blueprinter warns
players about a bundle whose `gameVersion` names another game minor version.
Generated prefabs, bundles, inventories and reports go to the builder's
`Generated` folder and must not be committed.

## Runtime patches

The plugin applies 23 Harmony patches. Each acts only on the F-117 or its own
stations; other aircraft are unchanged.

- `Aircraft.Awake`, `Aircraft.SpawnedInPosition`, `Aircraft.SetComplexPhysics`,
  `Aircraft.SetSimplePhysics`, `UnitPart.ModifyMass`: attach the runtime
  controller (automatic drag chute, bay-door stealth signature, jammer power
  bar) and restore the load-aware centre of mass, which the game rewrites on
  every mass change.
- `ControlsFilter.FlyByWire.Filter`: firmer roll and pitch response on approach,
  with gear down and assist on, fading out between 80 and 110 m/s.
- `LiveryBehaviour.SetLivery`: adds what a livery cannot carry, the Smoked
  Chrome metal finish and the Farewell Flag underside overlays.
- `MountedMissile.AttachToHardpoint`, `Weapon.AttachToHardpoint`,
  `Hardpoint.SpawnMount`: release direction for missiles in the bays, bay
  placement for single internal stores, and bay position for optional Aryx
  mounts.
- `Hardpoint.ModifyRCS`, `Hardpoint.ModifyDrag`: stores in the weapon bays add
  no radar cross-section or drag.
- `WeaponChecker.GetAvailableWeaponsNonAlloc`, `WeaponChecker.VetWeapon`,
  `WeaponManager.LoadHardpointSet`: offer, accept and spawn the stock ARAD-45
  and CBO-400 bay mounts, which the game flags as disabled. Faction, airbase,
  budget and warhead limits still apply.
- `Blueprinter.PatchRunner.ApplyAllOps`: registers those mounts and the ARAD-45
  missile so loadouts sync over the network, adds the optional Aryx presets,
  offers every bay weapon in the extended bays, and sets default and preset
  fuel to 25%.
- `Aircraft.SetupLocalPlayerAndUI`, `CameraCockpitState.EnterState`: refresh the
  cockpit camera on spawn and clear crash offsets when the camera is reused for
  a new aircraft.
- `AircraftSelectionMenu.UpdateReadouts`: shows the F-117's radar cross-section
  to four decimal places.
- `CountermeasureIndicator.Refresh`, `PhysicalCounterMeasureIndicator.Refresh`:
  show the chaff on the HUD as CHAFF with the rounds left. The game's panels
  label every countermeasure that is not a flare JAMMER, with the battery
  charge in percent.
- `FactionHQ.OnMissionLoad`, `Factory.Produce`: give each faction at least one
  F-117 at mission start and add one whenever its factory delivers a KR-67 or
  EW-25. Skipped when
  the Equalizer mod is loaded.

## Checks

`Tools/Audits/Test-GameCompatibility.ps1` audits the plugin's patches and
reflected members against the installed game.
`Tools/Audits/Bundle/check_bundle_compatibility.py` checks the aircraft file's
serialized fields and Blueprinter member paths against the game's schema; any
member the game no longer has fails the check.

The runtime probe loads the plugin in an isolated game copy with the base
F-117, Blueprinter and BepInEx, with and without the optional Aryx pack:

```powershell
dotnet build Tools/Tests/AryxRuntimeProbe/AryxRuntimeProbe.csproj -c Release
pwsh -File Tools/Tests/Test-AryxRuntime.ps1 -IsolatedGameDir <game-copy> -AryxDll <official-Aryx-DLL> -OutputDirectory artifacts/aryx-tests/with-pack
pwsh -File Tools/Tests/Test-AryxRuntime.ps1 -IsolatedGameDir <game-copy> -OutputDirectory artifacts/aryx-tests/without-pack
```

The runner refuses the Steam library and exits the game itself. Add
`-ReleaseZip` to test the packaged DLL and bundle. None of these checks replace
flight and multiplayer testing.

## Release package

The GitHub release ZIP downloaded by NOMM contains these files at the archive
root:

```text
blacknight2u.f117a.nighthawk.nobp
F117Nighthawk.dll
meta.json
README.md
```

Every release ships an aircraft file built by the Unity builder together with
the plugin; install both from the same release. A plugin-only release ships the
previous aircraft file unchanged, so the file keeps its own version: 0.9.1
carries the 0.9.0 aircraft file.

Before packaging, synchronize the version across `Plugin/Plugin.cs`,
`Plugin/F117Nighthawk.csproj`, the Blueprinter definition, and `meta.json`.
Update the DLL hash in `meta.json`, validate the final bundle, inspect the
archive contents, and test installation through NOMM. A `.nommpack` used for
local mod-pack import is a separate test artifact and is not the GitHub release
ZIP.

Identify a tested build by the module ID the plugin logs at startup and the DLL's
SHA-256, not by its version number, and package exactly the files you tested.

Package a release with `Tools/Release/New-F117Release.ps1 -BundlePath <built.nobp>`.
The builder emits a `.validation.json` receipt alongside the bundle. Packaging
requires that receipt's hash and version to match, verifies the DLL version,
computes its metadata hash, checks attribution, and reads back the packaged binary
hashes. Existing release ZIPs are never overwritten. This verifies packaging, not
flight behavior or runtime shader appearance.

## NOMM release submission

For this already-registered mod, publish a new GitHub release tag with one release
ZIP. NOMNOM's artifact updater follows the repository because
`autoUpdateArtifacts` is enabled. Do not submit a new manifest PR for every
version, and do not replace the ZIP of an already-published version.

Store metadata changes, including supported game version and thumbnail changes,
use the registry's dedicated update issue templates and maintainer approval.
`Store/blacknight2u.f117a.nighthawk.json` is a local submission snapshot, not the
live registry or evidence that an update has been accepted.

The store renderer writes a 512-by-512 PNG. Preview mode writes to
`artifacts/renders`, never over the published store image. After intentionally
changing the store image, update its hash and commit-pinned URL together.
