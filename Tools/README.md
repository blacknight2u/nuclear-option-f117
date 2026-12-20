# Tools

- `Assets` builds the metal-finish and Farewell Flag textures and renders the store image; the store renderer's outside inputs are listed in `Assets/RenderEnvironment/README.md`.
- `Audits` holds read-only checks: game compatibility and schema export, built-bundle inspection (`Bundle`), damage-seam, gear-stow and wing-area checks of the model (`Blender`), renders of the moving parts (`Render`), and an AircraftSkin shader dump.
- `Build` restores the workspace and checks the source assets.
- `Export` writes the Unity FBX from `F117_Production_Master.blend`.
- `Release` packages the plugin and the aircraft bundle into the release ZIP.
- `Tests` runs the runtime probe on an isolated game copy without graphics.
