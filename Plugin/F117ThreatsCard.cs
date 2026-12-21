using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Blacknight2u.F117Nighthawk
{
    // The THREATS card on the local player's cockpit screen: our RCS, a bays-open or firing
    // tag, and the four known enemy units that will see us first among those that carry a weapon
    // able to engage an aircraft, each with the range at which it can see us by radar, by eye and
    // with an IR weapon. Only units our own side already tracks are read, so the card never shows a unit
    // the player does not know about; trucks, buildings and other unarmed units never appear.
    [DisallowMultipleComponent]
    internal sealed class F117ThreatsCard : MonoBehaviour
    {
        internal const string CardPath = "Canvas/F117Threats";
        private const int RowCount = 4;
        private const float ValueInterval = 0.25f;
        private const float ListInterval = 1f;
        private const int MaxTenths = 9999;
        private const float NeverSees = 10000000f;
        private const string NoValue = "---";
        private const string JamText = "JAM";
        private const string BaysOpenText = "BAYS OPEN";
        private const string FiringText = "FIRING";
        private static readonly string[] CellNames = { "Radar", "Visual", "IR" };
        private static readonly string[] HeaderNames = { "Header/Radar", "Header/Visual", "Header/IR", "Header/Dist" };

        private static readonly AccessTools.FieldRef<TargetDetector, float> DetectorMaxSpeed =
            FieldRef<TargetDetector, float>("maxSpeed");
        private static readonly AccessTools.FieldRef<TargetDetector, bool> DetectorDisabled =
            FieldRef<TargetDetector, bool>("disabled");

        private static readonly string[] KmText = new string[MaxTenths + 1];
        private static readonly Dictionary<int, string> RcsText = new Dictionary<int, string>();

        // What one enemy unit can detect us with. Read once per unit; components can still be
        // destroyed later, so every use checks them again.
        private sealed class Profile
        {
            internal Unit Unit;
            internal string Name;
            internal Radar Radar;
            internal readonly List<TargetDetector> Eyes = new List<TargetDetector>(2);
        }

        private sealed class Cell
        {
            internal TMP_Text Text;
            internal Image Box;
            internal string Shown;
            internal int State = -1;
        }

        private sealed class Row
        {
            internal TMP_Text Name;
            internal TMP_Text Dist;
            internal readonly Cell[] Cells = new Cell[3];
            internal Profile Threat;
            internal string NameShown;
            internal string DistShown;
        }

        private Aircraft aircraft;
        private F117RuntimeController controller;
        private TMP_Text rcs;
        private TMP_Text tagText;
        private RectTransform tagBox;
        private float tagPad;
        private string rcsShown;
        private string tagShown;
        private readonly Row[] rows = new Row[RowCount];
        private readonly Dictionary<Unit, Profile> profiles = new Dictionary<Unit, Profile>();
        private readonly List<TargetDetector> detectorScratch = new List<TargetDetector>(4);
        private readonly Profile[] best = new Profile[RowCount];
        private readonly float[] bestScore = new float[RowCount];
        private float nextValues;
        private float nextList;

        internal static void Attach(TacScreen screen, Aircraft aircraft)
        {
            if (!Plugin.IsF117(aircraft) || screen == null)
                return;
            Transform card = screen.transform.Find(CardPath);
            List<string> missing = new List<string>();
            if (card == null || DetectorMaxSpeed == null || DetectorDisabled == null)
            {
                missing.Add(card == null ? CardPath : "game detector fields");
            }
            else
            {
                F117ThreatsCard view = card.GetComponent<F117ThreatsCard>() ??
                    card.gameObject.AddComponent<F117ThreatsCard>();
                if (view.Bind(card, aircraft, missing))
                    return;
                Destroy(view);
                card.gameObject.SetActive(false);
            }
            Plugin.Log.LogWarning("F-117 THREATS card disabled; missing " + string.Join(", ", missing) + ".");
        }

        private bool Bind(Transform card, Aircraft owner, List<string> missing)
        {
            aircraft = owner;
            controller = owner.GetComponent<F117RuntimeController>();
            Need<TMP_Text>(card, "Title", missing);
            rcs = Need<TMP_Text>(card, "Rcs", missing);
            tagText = Need<TMP_Text>(card, "Tag", missing);
            Image tagImage = Need<Image>(card, "TagBox", missing);
            tagBox = tagImage == null ? null : tagImage.rectTransform;
            foreach (string header in HeaderNames)
                Need<TMP_Text>(card, header, missing);
            if (card.Find("Rule") == null)
                missing.Add("Rule");
            for (int i = 0; i < RowCount; i++)
            {
                string path = "Row" + i;
                Row row = new Row
                {
                    Name = Need<TMP_Text>(card, path + "/Name", missing),
                    Dist = Need<TMP_Text>(card, path + "/Dist", missing)
                };
                for (int c = 0; c < CellNames.Length; c++)
                {
                    Cell cell = new Cell
                    {
                        Text = Need<TMP_Text>(card, path + "/" + CellNames[c], missing),
                        Box = Need<Image>(card, path + "/" + CellNames[c] + "Box", missing)
                    };
                    row.Cells[c] = cell;
                }
                rows[i] = row;
            }
            if (missing.Count > 0)
                return false;

            // The authored box is the tag's box plus its padding; keep that padding at any text width.
            tagPad = Mathf.Max(0f, tagBox.sizeDelta.x - tagText.rectTransform.sizeDelta.x);
            foreach (Row row in rows)
            {
                ClearRow(row);
                PaintCells(row);
            }
            nextValues = 0f;
            nextList = 0f;
            Plugin.Log.LogDebug("F-117 THREATS card active.");
            return true;
        }

        private static T Need<T>(Transform card, string path, List<string> missing) where T : Component
        {
            Transform found = card.Find(path);
            T component = found == null ? null : found.GetComponent<T>();
            if (component == null)
                missing.Add(path);
            return component;
        }

        private void OnEnable()
        {
            nextValues = 0f;
            nextList = 0f;
        }

        private void Update()
        {
            if (aircraft == null)
            {
                enabled = false;
                return;
            }
            float now = Time.time;
            if (now >= nextList)
            {
                nextList = now + ListInterval;
                RefreshList();
                nextValues = 0f;
            }
            if (now >= nextValues)
            {
                nextValues = now + ValueInterval;
                RefreshValues();
            }
        }

        // Once a second: the four tracked enemy units with an air weapon that will see us first.
        private void RefreshList()
        {
            for (int i = 0; i < RowCount; i++)
            {
                best[i] = null;
                bestScore[i] = float.MaxValue;
            }
            FactionHQ ours = aircraft.NetworkHQ;
            if (ours != null && ours.trackingDatabase != null)
            {
                if (profiles.Count > 512)
                    profiles.Clear();
                GlobalPosition own = aircraft.GlobalPosition();
                float clutter = OwnClutter();
                foreach (KeyValuePair<PersistentID, TrackingInfo> entry in ours.trackingDatabase)
                {
                    if (entry.Value == null || !entry.Value.TryGetUnit(out Unit unit) || !IsEnemy(unit, ours) ||
                        !ours.TryGetKnownPosition(unit, out GlobalPosition known))
                        continue;
                    if (!HasAirWeapon(unit))
                        continue;
                    Profile profile = GetProfile(unit);
                    Insert(profile, SightScore(profile, FastMath.Distance(own, known), clutter));
                }
            }
            for (int i = 0; i < RowCount; i++)
                rows[i].Threat = best[i];
        }

        // How far we are from being seen: our distance less the farthest the unit sees us, by radar
        // (unless we jam it) or by eye, the same ranges the row shows. Below 0 it already sees us.
        // A unit that cannot see us at all ranks after every unit that can, nearest first.
        private float SightScore(Profile profile, float distance, float clutter)
        {
            float radar = RadarRange(profile, clutter, out bool jammed);
            float sight = Mathf.Max(jammed ? -1f : radar, VisualRange(profile));
            return sight > 0f ? distance - sight : NeverSees + distance;
        }

        // An air weapon is one with WeaponInfo.effectiveness.antiAir above 0 and a range, as
        // Unit.GetMaxRangeAntiAir counts them. A unit without one is no threat to an aircraft.
        private static bool HasAirWeapon(Unit unit)
        {
            List<WeaponStation> stations = unit.weaponStations;
            if (stations == null)
                return false;
            for (int i = 0; i < stations.Count; i++)
            {
                WeaponInfo info = stations[i]?.WeaponInfo;
                if (info != null && info.effectiveness.antiAir > 0f && info.targetRequirements.maxRange > 0f)
                    return true;
            }
            return false;
        }

        private void Insert(Profile profile, float score)
        {
            for (int i = 0; i < RowCount; i++)
            {
                if (score >= bestScore[i])
                    continue;
                for (int j = RowCount - 1; j > i; j--)
                {
                    best[j] = best[j - 1];
                    bestScore[j] = bestScore[j - 1];
                }
                best[i] = profile;
                bestScore[i] = score;
                return;
            }
        }

        // Four times a second: our signature and every shown range and distance.
        private void RefreshValues()
        {
            float signature = aircraft.RCS;
            SetText(rcs, RcsString(signature), ref rcsShown);

            bool baysOpen = controller != null && controller.BaysOpen;
            bool firing = aircraft.definition != null && aircraft.GetVisibility() > aircraft.definition.visibleRange;
            string tagValue = baysOpen ? BaysOpenText : firing ? FiringText : null;
            if (tagValue == null)
            {
                if (tagText.gameObject.activeSelf)
                {
                    tagText.gameObject.SetActive(false);
                    tagBox.gameObject.SetActive(false);
                }
            }
            else
            {
                if (!tagText.gameObject.activeSelf)
                {
                    tagText.gameObject.SetActive(true);
                    tagBox.gameObject.SetActive(true);
                }
                Follow(tagText, rcs, Color.black);
                if ((object)tagShown != tagValue)
                {
                    SetText(tagText, tagValue, ref tagShown);
                    // Right-aligned like the tag (pivot x 1), so only the width changes.
                    tagBox.sizeDelta = new Vector2(tagText.GetPreferredValues(tagValue).x + tagPad, tagBox.sizeDelta.y);
                }
            }

            FactionHQ ours = aircraft.NetworkHQ;
            GlobalPosition own = aircraft.GlobalPosition();
            float clutter = OwnClutter();
            foreach (Row row in rows)
            {
                Profile threat = row.Threat;
                if (threat == null || ours == null || !IsEnemy(threat.Unit, ours) ||
                    !ours.TryGetKnownPosition(threat.Unit, out GlobalPosition known))
                {
                    row.Threat = null;
                    ClearRow(row);
                    PaintCells(row);
                    continue;
                }
                float distance = FastMath.Distance(own, known);
                SetText(row.Name, threat.Name, ref row.NameShown);
                SetText(row.Dist, Km(distance), ref row.DistShown);

                float radar = RadarRange(threat, clutter, out bool jammed);
                if (jammed)
                    SetCell(row.Cells[0], JamText, 2);
                else
                    SetRangeCell(row.Cells[0], radar, distance);
                SetRangeCell(row.Cells[1], VisualRange(threat), distance);
                SetRangeCell(row.Cells[2], IrRange(threat.Unit), distance);
                PaintCells(row);
            }
        }

        // range < 0: that unit cannot detect us that way.
        private static void SetRangeCell(Cell cell, float range, float distance)
        {
            if (range < 0f)
                SetCell(cell, NoValue, 0);
            else
                SetCell(cell, Km(range), distance < range ? 1 : 0);
        }

        // State 0: green text, no box. 1: filled green box, black text. 2: green outline, green text.
        private static void SetCell(Cell cell, string value, int state)
        {
            SetText(cell.Text, value, ref cell.Shown);
            if (cell.State == state)
                return;
            cell.State = state;
            cell.Box.gameObject.SetActive(state != 0);
            cell.Box.fillCenter = state == 1;
        }

        // The tag and the range cells carry no game style applier (it would repaint them green on
        // their green boxes), so they take the look of a styled sibling as it is now: the row's
        // name, in black where a box is lit. Checked with the values; written only on a change.
        private static void PaintCells(Row row)
        {
            Color styled = row.Name.color;
            foreach (Cell cell in row.Cells)
                Follow(cell.Text, row.Name, cell.State == 1 ? Color.black : styled);
        }

        private static void Follow(TMP_Text text, TMP_Text styled, Color colour)
        {
            TMP_FontAsset font = styled.font;
            if (!ReferenceEquals(text.font, font))
                text.font = font;
            Material material = styled.fontSharedMaterial;
            if (!ReferenceEquals(text.fontSharedMaterial, material))
                text.fontSharedMaterial = material;
            if (text.color != colour)
                text.color = colour;
        }

        private static void ClearRow(Row row)
        {
            SetText(row.Name, string.Empty, ref row.NameShown);
            SetText(row.Dist, string.Empty, ref row.DistShown);
            foreach (Cell cell in row.Cells)
                SetCell(cell, string.Empty, 0);
        }

        private static void SetText(TMP_Text text, string value, ref string shown)
        {
            if ((object)shown == value)
                return;
            shown = value;
            text.text = value;
        }

        private static bool IsEnemy(Unit unit, FactionHQ ours)
        {
            return unit != null && !unit.disabled && !(unit is Missile) &&
                unit.NetworkHQ != null && unit.NetworkHQ != ours;
        }

        // Radar clutter for our own airframe at our height, as DetectorManager.RequestRadarCheck has it.
        private float OwnClutter()
        {
            float height = aircraft.radarAlt;
            if (height <= 0f)
                return float.PositiveInfinity;
            return aircraft.maxRadius * aircraft.maxRadius * 2f / (height * height);
        }

        // RadarParams.GetSignalStrength solved for distance at our RCS; capped at the 2 x maxRange
        // scan limit. 0 when it cannot reach minSignal at any distance; -1 when there is no radar.
        private float RadarRange(Profile profile, float clutter, out bool jammed)
        {
            jammed = false;
            Radar radar = profile.Radar;
            if (radar == null || !radar.activated || DetectorDisabled(radar))
                return -1f;
            RadarParams parameters = radar.RadarParameters;
            if (parameters.maxRange <= 0f)
                return -1f;
            jammed = radar.IsJammed();
            float needed = parameters.minSignal + parameters.clutterFactor * clutter;
            float limit = parameters.maxRange * 2f;
            if (float.IsNaN(needed) || needed >= parameters.maxSignal)
                return 0f;
            if (needed <= 0f)
                return limit;
            float range = parameters.maxRange * Mathf.Pow(Mathf.Max(aircraft.RCS, 0f), 0.25f) / needed;
            return Mathf.Min(range, limit);
        }

        // The farthest any of its detectors sees us by eye; -1 when none can at our speed.
        private float VisualRange(Profile profile)
        {
            float visibility = aircraft.GetVisibility();
            float reach = -1f;
            foreach (TargetDetector eye in profile.Eyes)
            {
                if (eye == null || !eye.activated || DetectorDisabled(eye) || aircraft.speed > DetectorMaxSpeed(eye))
                    continue;
                reach = Mathf.Max(reach, Mathf.Min(eye.GetVisualRange(), visibility * eye.GetVisualMagnification()));
            }
            return reach;
        }

        // The longest reach of its IR-guided weapons; -1 when it has none.
        private static float IrRange(Unit unit)
        {
            float reach = -1f;
            List<WeaponStation> stations = unit.weaponStations;
            if (stations == null)
                return reach;
            for (int i = 0; i < stations.Count; i++)
            {
                WeaponInfo info = stations[i]?.WeaponInfo;
                if (info != null && info.targetRequirements.minIR > 0f)
                    reach = Mathf.Max(reach, info.targetRequirements.maxRange);
            }
            return reach;
        }

        // Read once per unit, and only for units with an air weapon (see HasAirWeapon).
        private Profile GetProfile(Unit unit)
        {
            if (profiles.TryGetValue(unit, out Profile profile))
                return profile;
            profile = new Profile { Unit = unit, Name = ShortName(unit) };
            Radar radar = unit.radar as Radar;
            if (radar != null && radar.RadarParameters.maxRange > 0f)
                profile.Radar = radar;
            detectorScratch.Clear();
            unit.GetComponentsInChildren(true, detectorScratch);
            foreach (TargetDetector detector in detectorScratch)
                if (detector != null && detector.GetVisualRange() > 0f && detector.GetVisualMagnification() > 0f)
                    profile.Eyes.Add(detector);
            detectorScratch.Clear();
            profiles[unit] = profile;
            return profile;
        }

        // The designation in the unit's name (its first word with a digit), else its first word.
        internal static string ShortName(Unit unit)
        {
            string full = unit.definition != null ? unit.definition.unitName ?? string.Empty : string.Empty;
            string[] words = full.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0)
                return string.Empty;
            foreach (string word in words)
                foreach (char letter in word)
                    if (char.IsDigit(letter))
                        return word.ToUpperInvariant();
            return words[0].ToUpperInvariant();
        }

        private static string Km(float metres)
        {
            int tenths = Mathf.Clamp(Mathf.RoundToInt(metres / 100f), 0, MaxTenths);
            return KmText[tenths] ?? (KmText[tenths] =
                (tenths / 10f).ToString("0.0", CultureInfo.InvariantCulture));
        }

        private static string RcsString(float signature)
        {
            int db = signature > 0f ? Mathf.Clamp(Mathf.RoundToInt(10f * Mathf.Log10(signature)), -99, 99) : -99;
            if (!RcsText.TryGetValue(db, out string text))
            {
                text = "RCS " + db.ToString(CultureInfo.InvariantCulture) + " dBsm";
                RcsText[db] = text;
            }
            return text;
        }

        private static AccessTools.FieldRef<TOwner, TField> FieldRef<TOwner, TField>(string name) where TOwner : class
        {
            try
            {
                return AccessTools.FieldRefAccess<TOwner, TField>(name);
            }
            catch (Exception exception)
            {
                Plugin.Log?.LogWarning("F-117 cannot read " + typeof(TOwner).Name + "." + name + ": " + exception.Message);
                return null;
            }
        }
    }

    [HarmonyPatch(typeof(TacScreen), nameof(TacScreen.Initialize))]
    internal static class F117ThreatsCardPatch
    {
        [HarmonyPostfix]
        private static void Postfix(TacScreen __instance, Aircraft aircraft)
        {
            F117ThreatsCard.Attach(__instance, aircraft);
        }
    }
}
