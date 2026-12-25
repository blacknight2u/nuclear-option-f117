# F-117A Nighthawk for Nuclear Option

Fly the F-117A Nighthawk into defended airspace with an exceptionally low radar
signature and two internal weapon bays. Choose a precision strike, an
anti-radar payload or a mixed loadout, then use passive sensors and the
built-in laser designator to work your target.

## Requirements

- Nuclear Option 0.35.4
- BepInEx 5
- Blueprinter 2.2.2
- Optional: [Aryx Weaponry Pack 1.1.4](https://github.com/Aryx3D/AryxWeaponryPack/releases/tag/1.1.4)
  for 11 more presets

## Install

**With NOMM:** install and enable **F-117A Nighthawk**. Blueprinter is listed as
its dependency. Restart the game.

**By hand:** extract the download into
`BepInEx/plugins/blacknight2u.f117a.nighthawk`, replacing every file from an
earlier version. The plugin and the aircraft file must come from the same
download. Restart the game.

The F-117 is available at **rank 4** for **$120 million**.

## Stealth

Keep the gear and bays closed for the smallest radar signature. Each bay door
and the landing gear make the aircraft easier to see as they open, so when you
open them is part of the attack.

## Loadouts

There are **34 base loadout presets**: guided bombs, anti-radar missiles,
anti-ship weapons, defensive missiles and nuclear strike. Each bay is set
separately.

The radar jammer has its own internal slot and is fitted by default. Set it to
Empty and either bay can be swapped for **Left** or **Right Weapon Bay
Extended**. An extended bay takes every bay weapon and carries more of most,
such as 8× AGM-48, 6× PAB-125 or 4× PAB-250. It replaces only its own side, so
the other bay can still carry a different weapon. AI-flown F-117s keep the jammer and the normal
bays.

Weapons lower clear of the bays after the doors open.

### With Aryx Weaponry Pack

Aryx Weaponry Pack 1.1.4, installed separately, adds **11 more presets**:

| Role | Full-aircraft payload |
| --- | --- |
| Stealth strike | 2 PGM-400LR stealth glide bombs |
| Anti-armor | 8 or 12 AGM-27 Pyre missiles |
| Laser strike | 4 AGR-37 Jester laser-guided rockets, or 6 in the extended bays |
| Standoff strike | 8 AGM-76 Atlatl cruise missiles |
| Air defense | 6 MRM-S4 Broadsword or 4 IRM-S5 Gladius missiles |
| Mixed strike | 1 PGM-400LR + 6 Pyre |
| Defensive strike | 1 PGM-400LR + 3 Broadsword or 2 Gladius |

Weapons that need the extra room appear in the extended bays. For Jester, keep
the built-in laser on the target until impact; it designates one target at a
time. Blueprinter lists the pack as outdated on 0.35, but its F-117 presets
work. The F-117 works without the pack.

## The aircraft

- Twin non-afterburning engines with a high-subsonic top speed.
- Passive electro-optical targeting, laser designation and radar warning.
- Optional internal radar jammer, 64 chaff and 32 infrared flares.
- Cockpit screens with engine and weapon-bay pages, the targeting-camera
  picture, a damage diagram and a THREATS list of the enemy air defences that
  will see you first.
- Animated landing gear, weapon bays, canopy and automatic drag chute.
- Three finishes: **Nighthawk Black**, **Farewell Flag / Matte Black** and
  **Farewell Flag / Smoked Chrome**.

## Flying and landing

**Fuel starts at 25%** of 8,250 kg. Choose more for longer missions. A fuel
amount the hangar remembers from an earlier flight can override this.

With stability assist on and the gear down, the aircraft gets extra pitch and
roll help on slow approaches: strongest below about 155 knots and gone by 214
knots. Angle-of-attack protection stays on. These are assist limits, not
touchdown speeds.

**The drag chute deploys by itself** on a settled, straight landing roll, once
the main and nose wheels are down and the speed is between 20 and 215 knots.
It jettisons at about 20 knots. There is no chute button, and the wheel brakes
work as normal.

**One chute per aircraft.** Rearming does not repack it, so a second takeoff
has no chute. A fresh aircraft has a fresh chute.

## Multiplayer

The host and every player need the same F-117 version and, if used, the same
Aryx Weaponry Pack version.

## License and credits

The mod's code is under the [MIT License](LICENSE). The aircraft model is
[“F-117 Nighthawk” by Ricardo3D](https://sketchfab.com/3d-models/f-117-nighthawk-e0f9202b54b2474d926585723ce8d47a), adapted for Nuclear Option under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/).

## Development

- [Development and release process](DEVELOPMENT.md)
- [Aircraft modding guide](AIRCRAFT_MODDING_GUIDE.md)
