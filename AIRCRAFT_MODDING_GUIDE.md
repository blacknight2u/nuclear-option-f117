# Building a Nuclear Option aircraft mod

Game-specific traps found while building the F-117A as a new Blueprinter
aircraft. Recheck them after game updates; serialized fields change.

## Identity

Build a new, uniquely named aircraft and strip every donor name and reference.
A replaced stock aircraft or leftover donor identity breaks missions, the
selection screen, multiplayer sync, damage displays and cached loadouts.

## Parts, mass and colliders

- Give each detachable or force-producing section its own AeroPart and joint,
  and don't let child part init overwrite the root mass.
- The game can reparent AeroParts away from the aircraft transform at runtime.
  Find parts through the aircraft's part lookup, not by walking its children.
- Part masses add up to dry mass; the game adds fuel and stores. Measure CG from
  the serialized mass references, not object origins, and keep it ahead of the
  mains without overloading the nose gear.
- Joint each part to its real parent (elevons to their wing, rudders to the
  tail). A joint to an unrelated part fails the attachment-distance check or
  kicks the aircraft as the graph initializes.
- Keep colliders inside the visible part, and keep control-surface colliders off
  the fixed wing and tail. Oversized boxes cause spawn explosions and tipping.

## Export

- Apply one model-to-Unity axis conversion to everything: vertices, transforms,
  hinge axes, camera frame, lift normals, gear forward, release direction and
  locators. The same angle about the flipped axis reverses a hinge while the
  degrees still look right. Check the endpoint, not the angle.
- Export control surfaces at true aerodynamic neutral. A source animation's rest
  frame can already contain trim, deflection or suspension travel.

## Control surfaces

The hinge pivot, the ControlSurface signed input ranges, the AeroPart lift axis
and center of lift, the parent joint and the neutral pose all have to agree.

- Rotate a child pivot, never the detachable AeroPart. Rotating the part's
  rigidbody spins panels like fan blades, hits the airframe or tears them off.
- Elevons mix pitch and roll; keep combined deflection inside the real limit.
- On canted rudders, take the hinge and yaw sign from the model. A sign copied
  from a vertical tail gives a fishtail that grows with speed.

## Landing gear

- Deployed is the game's zero pose. The gear transform's forward must give
  positive runway speed, and the tire radius must match the visible tire.
- The native gear fold value is a staged animation value, not a percentage. It
  goes past 1.0 while the outer doors close. Clamp it only where you need a
  normalized strut position and leave the door phase alone.

## Cockpit, HUD and screens

- Put the cockpit-eye locator at the pilot's eye line with the aircraft's
  forward and up. Camera state carries offsets over from the previous aircraft,
  so test first spawn, a replacement aircraft and cycling views.
- Use the game's own HUD and tactical-screen logic; a copied UI mesh has no
  scripts or render textures. If a display fails, disable it, not the aircraft.
- Cockpit screens sample regions of a shared render-texture atlas. Collapsed
  (0,0) UVs show one pixel, mapping the whole atlas to every MFD stretches or
  mixes panels, and a UV axis rotated the wrong way turns a 90-degree error
  into an upside-down image. Check each screen island's bounds, aspect and axes.
- Canopy frame and glass need separate materials, with only the window polygons
  transparent. Recheck after Blueprinter rebinds materials.

## Weapon bays

- Give each door a native BayDoor, separate from the fixed bay cavity.
- A forward-launch rack can spawn a missile inside the fuselage. Set rail or
  drop motion on an aircraft-specific clone of the mount, never on the global
  weapon. The live projectile, not the decorative store, has to clear the bay
  before the motor or guidance starts.
- Keep store counts, mass and MTOW consistent. Test hangar, cached,
  mission-given and networked loadouts.

## Signatures and systems

- Use native detection. A stealth aircraft can have a small nonzero clean radar
  signature with penalties for open bays and gear. Clamp the fold value before
  turning it into a 0-1 penalty.
- Don't add an emitting radar just to fill the tactical screen. Shared friendly
  tracks, the warning receiver and optical targeting work without one.
- Point engine IR sources the right way so aspect matters.

## Damage and materials

- Missing particle materials or copied effects show up as pink geometry and log
  spam only after movement or damage. Check the packaged bundle.
- `Shader Graphs/AircraftSkin` is not URP/Lit. `_Basecolor` and `_Livery` blend,
  then get multiplied by `_BasecolorDmg` as hit points drop. Damage-map alpha
  drives the cutouts; a full recolored image is not a damage mask. Metallic is
  the metallic map's red channel; smoothness uses its alpha and the
  `_Glossiness` override, so keep that at zero when the map is authoritative.
  For baked art, bind the same texture to base and livery so no donor livery
  shows, and check the live material after the livery applies, not the editor
  placeholder.
  `Tools/Audits/inspect_native_aircraftskin.py` reads the installed shader.

## Runtime code and multiplayer

- Mass, CG, colliders, areas, lift axes and control travel belong in the asset.
  Every Harmony patch checks it is on your aircraft and exits otherwise; no
  global changes to weapons, airfoils, cameras, UI or detection.
- Blueprinter 2.2.1 registers its sorted network definitions inside
  `PatchRunner.ApplyAllOps`. Register yours there, synchronously, not from a
  startup coroutine, or clients can end up with a different order.
- In telemetry, filtered input includes stability assist after the pilot lets
  go; a steady filtered command with a low rate isn't a dead surface.

## Symptoms

| Symptom | Inspect first |
| --- | --- |
| Aircraft spawns tilted, tips, or slides | tire contacts, spawn height, CG versus mains, collider overlap |
| Camera appears beside or misaligned with aircraft | cockpit locator frame, reused camera-state offsets, aircraft identity |
| Parts explode or fall off on spawn | joint parent, attachment distance, sibling collider overlap, hinge rest pose |
| Control panels spin or bounce | rotating AeroPart instead of child pivot, collider containment, hinge axis |
| Little or no lift/control authority | lift normal, area, center of lift, control sign, controller handoff |
| Fishtail worsens with speed | rudder feedback sign, yaw moment, wheel alignment, CG, asymmetric drag |
| Gear folds backward or doors/linkages clip | signed axis conversion, wrong source frame, welded moving pieces, staged timing |
| Pink or missing geometry appears after movement | packaged material/shader/effect reference, hidden moving renderer |
| MFD is blank, stretched, rotated, or intermittent | render texture, material binding, UV island and axis orientation |
| Internal missile clips through the aircraft | mount rail/drop path, bay clearance, ignition timing |
| Missions fail after enabling the mod | stock asset replacement, duplicate identity, missing required component, startup exception |
| FPS collapses during logging | transition promotion, lifecycle/UI churn, dynamic snapshot rate, logger self-cost |
