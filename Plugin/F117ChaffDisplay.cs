using HarmonyLib;
using NuclearOption.PhysicalHUD;
using NuclearOption.UIStyleSystem;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Blacknight2u.F117Nighthawk
{
    // The game's two HUD countermeasure panels know flares and jammers only: anything that is
    // not a flare reads "JAMMER" with the battery charge in percent. The F-117's chaff is the
    // game's own ChaffEjector, which no stock aircraft carries, so on the F-117 these panels
    // show it as CHAFF with the rounds left, the way they show flares. Display only; other
    // aircraft, the flares and how the chaff works are unchanged.
    internal static class F117ChaffDisplay
    {
        internal const string Label = "CHAFF";
        private static readonly string[] Counts = new string[256];

        internal static ChaffEjector ActiveChaff(Aircraft aircraft)
        {
            if (!Plugin.IsF117(aircraft) || aircraft.countermeasureManager == null)
                return null;
            return aircraft.countermeasureManager.GetActiveCountermeasure() as ChaffEjector;
        }

        internal static string Count(int ammo)
        {
            if (ammo < 0 || ammo >= Counts.Length)
                return ammo.ToString();
            return Counts[ammo] ?? (Counts[ammo] = ammo.ToString());
        }
    }

    // HUD Weapons setting 1: the flat HUD panel. Same layout and colours as the game's flare line.
    [HarmonyPatch(typeof(CountermeasureIndicator), nameof(CountermeasureIndicator.Refresh))]
    internal static class F117ChaffHudPanelPatch
    {
        private static readonly AccessTools.FieldRef<CountermeasureIndicator, Aircraft> AircraftRef =
            AccessTools.FieldRefAccess<CountermeasureIndicator, Aircraft>("aircraft");
        private static readonly AccessTools.FieldRef<CountermeasureIndicator, Image> ImageRef =
            AccessTools.FieldRefAccess<CountermeasureIndicator, Image>("counterImage");
        private static readonly AccessTools.FieldRef<CountermeasureIndicator, Text> NameRef =
            AccessTools.FieldRefAccess<CountermeasureIndicator, Text>("counterName");
        private static readonly AccessTools.FieldRef<CountermeasureIndicator, Text> AmmoRef =
            AccessTools.FieldRefAccess<CountermeasureIndicator, Text>("counterAmmo");

        private static bool Prefix(CountermeasureIndicator __instance)
        {
            Aircraft aircraft = AircraftRef(__instance);
            if (aircraft == null || PlayerSettings.hudWeapons != 1)
                return true;
            ChaffEjector chaff = F117ChaffDisplay.ActiveChaff(aircraft);
            Image image = ImageRef(__instance);
            Text name = NameRef(__instance);
            Text count = AmmoRef(__instance);
            if (chaff == null || image == null || name == null || count == null)
                return true;
            if (name.text != F117ChaffDisplay.Label)
            {
                if (!image.enabled)
                    image.enabled = true;
                image.sprite = chaff.displayImage;
                name.text = F117ChaffDisplay.Label;
            }
            int ammo = chaff.GetAmmo();
            Color color = ammo == 0 ? Color.grey : Color.green;
            image.color = color;
            name.color = color;
            count.color = color;
            count.text = F117ChaffDisplay.Count(ammo);
            return false;
        }
    }

    // HUD Weapons settings 0 and 2: the HUD drawn in the cockpit. The game still decides when the
    // panel shows and sets the icon; this only replaces its JAMMER name and percent with CHAFF
    // and the rounds left.
    [HarmonyPatch(typeof(PhysicalCounterMeasureIndicator), nameof(PhysicalCounterMeasureIndicator.Refresh))]
    internal static class F117ChaffCockpitHudPatch
    {
        private static readonly AccessTools.FieldRef<PhysicalHUDApp, Aircraft> AircraftRef =
            AccessTools.FieldRefAccess<PhysicalHUDApp, Aircraft>("aircraft");
        private static readonly AccessTools.FieldRef<PhysicalCounterMeasureIndicator, Countermeasure> LastEcmRef =
            AccessTools.FieldRefAccess<PhysicalCounterMeasureIndicator, Countermeasure>("lastECM");
        private static readonly AccessTools.FieldRef<PhysicalCounterMeasureIndicator, int> LastAmmoRef =
            AccessTools.FieldRefAccess<PhysicalCounterMeasureIndicator, int>("lastAmmo");
        private static readonly AccessTools.FieldRef<PhysicalCounterMeasureIndicator, int> LastChargeRef =
            AccessTools.FieldRefAccess<PhysicalCounterMeasureIndicator, int>("lastChargePercent");
        private static readonly AccessTools.FieldRef<PhysicalCounterMeasureIndicator, MeshRenderer> ImageRef =
            AccessTools.FieldRefAccess<PhysicalCounterMeasureIndicator, MeshRenderer>("counterImage");
        private static readonly AccessTools.FieldRef<PhysicalCounterMeasureIndicator, TextMeshPro> NameRef =
            AccessTools.FieldRefAccess<PhysicalCounterMeasureIndicator, TextMeshPro>("counterName");
        private static readonly AccessTools.FieldRef<PhysicalCounterMeasureIndicator, TextMeshPro> AmmoRef =
            AccessTools.FieldRefAccess<PhysicalCounterMeasureIndicator, TextMeshPro>("counterAmmo");

        // With the chaff already shown, keep the game from writing the battery percent over the
        // count: it writes only when the percent differs from the one it last wrote.
        private static void Prefix(PhysicalCounterMeasureIndicator __instance)
        {
            Aircraft aircraft = AircraftRef(__instance);
            ChaffEjector chaff = F117ChaffDisplay.ActiveChaff(aircraft);
            if (chaff == null || LastEcmRef(__instance) != chaff)
                return;
            PowerSupply power = aircraft.GetPowerSupply();
            float charge = power != null ? power.GetCharge() : 0f;
            LastChargeRef(__instance) = Mathf.Clamp(Mathf.RoundToInt(charge * 100f), 0, 100);
        }

        // The game records the countermeasure it shows in lastECM and resets lastAmmo when it
        // changes, which is when it writes JAMMER; the count is written again then and on every
        // change of rounds.
        private static void Postfix(PhysicalCounterMeasureIndicator __instance)
        {
            Aircraft aircraft = AircraftRef(__instance);
            ChaffEjector chaff = F117ChaffDisplay.ActiveChaff(aircraft);
            TextMeshPro name = NameRef(__instance);
            TextMeshPro count = AmmoRef(__instance);
            MeshRenderer image = ImageRef(__instance);
            if (chaff == null || LastEcmRef(__instance) != chaff || name == null || count == null ||
                !name.enabled)
                return;
            int ammo = chaff.GetAmmo();
            Color color = ammo == 0 ? Color.gray : ThemeManager.Active?.ColorTheme?.AllClear ?? Color.green;
            name.color = color;
            count.color = color;
            if (image != null)
                image.SetColor(PhysicalHUDApp.BaseColorId, color);
            if (LastAmmoRef(__instance) == ammo)
                return;
            LastAmmoRef(__instance) = ammo;
            name.text = F117ChaffDisplay.Label;
            count.SetText("{0}", ammo);
        }
    }
}
