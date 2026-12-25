using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using NuclearOption.PhysicalHUD;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace Blacknight2u.F117Nighthawk
{
    // The F-117 shows the target and landing camera over its whole centre display (785 x 450
    // canvas units, about 1570 x 900 texels). The stock camera draws into TargetWindowRender,
    // 360 x 240, which is soft at that size. For the local player's F-117 only, the camera pair
    // that TargetCam.Initialize made for this aircraft draws into the aircraft's own texture of
    // up to 1080 x 720 instead (fitted inside the game window, see F117PictureFit), and the two
    // pictures of its cockpit screen show it. The stock texture, the camera prefab and every
    // other aircraft are left as they are.
    //
    // The overlay (TargetScreenUI, LandingScreenUI) is drawn three times larger so its symbols keep
    // their stock size on the picture. The game places the target boxes, the gun crosshair and the
    // landing velocity marker at the camera's pixel position, which is now three times larger, so
    // those positions are divided by the same factor after the game sets them.
    [DisallowMultipleComponent]
    internal sealed class F117TargetCameraTexture : MonoBehaviour
    {
        private const int MaxWidth = 1080;
        private const int MaxHeight = 720;

        internal static F117TargetCameraTexture Active;

        private static readonly AccessTools.FieldRef<TargetCam, Camera> TargetCamCamera =
            AccessTools.FieldRefAccess<TargetCam, Camera>("cam");
        private static readonly AccessTools.FieldRef<TargetCam, Camera> TargetCamOverlay =
            AccessTools.FieldRefAccess<TargetCam, Camera>("UICam");
        private static readonly AccessTools.FieldRef<TacScreen, GameObject> TargetDisplay =
            AccessTools.FieldRefAccess<TacScreen, GameObject>("targetCamDisplay");
        private static readonly AccessTools.FieldRef<TacScreen, GameObject> LandingDisplay =
            AccessTools.FieldRefAccess<TacScreen, GameObject>("landingCamDisplay");

        internal Camera Camera;
        internal float PixelScale = 1f;
        internal TargetScreenUI TargetUi;
        internal List<Image> TargetBoxes;
        internal List<Unit> TargetList;
        internal Image Crosshair;
        internal LandingScreenUI LandingUi;
        internal Image VelocityMarker;

        private static readonly AccessTools.FieldRef<Cockpit, TacScreen> CockpitScreen =
            AccessTools.FieldRefAccess<Cockpit, TacScreen>("tacScreen");
        private static readonly AccessTools.FieldRef<PhysicalHUDApp, Aircraft> PanelAircraft =
            AccessTools.FieldRefAccess<PhysicalHUDApp, Aircraft>("aircraft");
        private static readonly AccessTools.FieldRef<PhysicalTargetScreen, MeshRenderer> PanelRenderer =
            AccessTools.FieldRefAccess<PhysicalTargetScreen, MeshRenderer>("screenRenderer");

        private RenderTexture texture;
        private RenderTexture stock;
        private Aircraft aircraftOwner;
        private readonly List<Camera> cameras = new List<Camera>();
        private readonly List<RawImage> pictures = new List<RawImage>();
        private readonly List<KeyValuePair<Material, int>> panelMaterials = new List<KeyValuePair<Material, int>>();

        // After TargetCam.Initialize, in case the cockpit screen was made first.
        internal static void AttachFromCamera(TargetCam targetCam)
        {
            Aircraft aircraft = targetCam == null ? null : targetCam.GetComponentInParent<Aircraft>();
            if (!Plugin.IsF117(aircraft) || aircraft.targetCam != targetCam)
                return;
            Cockpit cockpit = aircraft.GetComponentInChildren<Cockpit>(true);
            TacScreen screen = cockpit == null ? null : CockpitScreen(cockpit);
            if (screen != null)
                Attach(screen, aircraft);
        }

        // After TacScreen.Initialize: the game makes the cockpit screen only for the local
        // player's aircraft, after TargetCam.Initialize has made its camera pair.
        internal static void Attach(TacScreen screen, Aircraft aircraft)
        {
            if (!Plugin.IsF117(aircraft) || screen == null || aircraft.targetCam == null ||
                SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                return;
            Camera camera = TargetCamCamera(aircraft.targetCam);
            Camera overlay = TargetCamOverlay(aircraft.targetCam);
            if (camera == null || camera.targetTexture == null)
            {
                Plugin.Log.LogWarning("F-117 target camera has no picture texture; the stock picture stays.");
                return;
            }
            F117TargetCameraTexture holder = aircraft.GetComponent<F117TargetCameraTexture>() ??
                aircraft.gameObject.AddComponent<F117TargetCameraTexture>();
            holder.aircraftOwner = aircraft;
            holder.Bind(camera, overlay, screen);
        }

        private void Bind(Camera camera, Camera overlay, TacScreen screen)
        {
            if (texture == null)
            {
                stock = camera.targetTexture;
                // Stock colour format, sRGB and depth; only size, MSAA and mips change.
                RenderTextureDescriptor descriptor = stock.descriptor;
                // 3:2 like the stock picture, no larger than the game window.
                float scale = F117PictureFit.Scale(MaxWidth, MaxHeight, stock.width);
                descriptor.width = Mathf.FloorToInt(MaxWidth * scale / 3f) * 3;
                descriptor.height = descriptor.width / 3 * 2;
                descriptor.msaaSamples = 2;
                descriptor.useMipMap = false;
                descriptor.autoGenerateMips = false;
                descriptor.bindMS = false;
                texture = new RenderTexture(descriptor)
                {
                    name = "F117_TargetCamera",
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp
                };
                texture.Create();
                PixelScale = (float)texture.width / stock.width;
            }

            Camera = camera;
            int retargeted = 0;
            foreach (Camera item in new[] { camera, overlay })
            {
                if (item == null || item.targetTexture != stock)
                    continue;
                item.targetTexture = texture;
                if (!cameras.Contains(item))
                    cameras.Add(item);
                retargeted++;
            }

            int shown = 0;
            foreach (GameObject display in new[] { TargetDisplay(screen), LandingDisplay(screen) })
            {
                if (display == null)
                    continue;
                foreach (RawImage picture in display.GetComponentsInChildren<RawImage>(true))
                {
                    if (picture.texture != stock)
                        continue;
                    picture.texture = texture;
                    if (!pictures.Contains(picture))
                        pictures.Add(picture);
                    shown++;
                }
            }
            foreach (PhysicalTargetScreen panel in FindObjectsByType<PhysicalTargetScreen>(
                         FindObjectsInactive.Include, FindObjectsSortMode.None))
                shown += ShowOnPanel(panel);
            Active = this;
            Plugin.Log.LogInfo("F-117 target camera draws at " + texture.width + " x " + texture.height + " (stock " +
                stock.width + " x " + stock.height + "): " + retargeted + " camera(s), " + shown +
                " picture(s).");
        }

        // The 3D HUD's target panel of this aircraft, if it has one, samples the stock texture.
        internal int ShowOnPanel(PhysicalTargetScreen panel)
        {
            if (panel == null || texture == null || PanelAircraft(panel) != aircraftOwner)
                return 0;
            MeshRenderer renderer = PanelRenderer(panel);
            if (renderer == null)
                return 0;
            int shown = 0;
            foreach (Material material in renderer.materials)
            {
                if (material == null)
                    continue;
                foreach (int property in material.GetTexturePropertyNameIDs())
                {
                    if (material.GetTexture(property) != stock)
                        continue;
                    material.SetTexture(property, texture);
                    panelMaterials.Add(new KeyValuePair<Material, int>(material, property));
                    shown++;
                }
            }
            return shown;
        }

        // The overlay canvas of the target or landing picture, made on first use.
        internal void ScaleOverlay(Canvas canvas, string page)
        {
            if (canvas == null)
                return;
            Canvas root = canvas.rootCanvas;
            CanvasScaler scaler = root.GetComponent<CanvasScaler>();
            string how;
            if (root.renderMode == RenderMode.WorldSpace)
                how = "world-space canvas, follows the picture";
            else if (scaler != null && scaler.uiScaleMode == CanvasScaler.ScaleMode.ConstantPixelSize)
            {
                scaler.scaleFactor *= PixelScale;
                how = "canvas scale " + scaler.scaleFactor.ToString("0.##");
            }
            else if (scaler == null)
            {
                root.scaleFactor *= PixelScale;
                how = "canvas scale " + root.scaleFactor.ToString("0.##");
            }
            else
                how = "canvas scaler " + scaler.uiScaleMode + " left as is";
            Plugin.Log.LogInfo("F-117 " + page + " overlay drawn for the larger picture: " + how + ".");
        }

        private void OnDestroy()
        {
            if (ReferenceEquals(Active, this))
                Active = null;
            foreach (Camera item in cameras)
                if (item != null && item.targetTexture == texture)
                    item.targetTexture = stock;
            foreach (RawImage picture in pictures)
                if (picture != null && picture.texture == texture)
                    picture.texture = stock;
            foreach (KeyValuePair<Material, int> slot in panelMaterials)
                if (slot.Key != null && slot.Key.GetTexture(slot.Value) == texture)
                    slot.Key.SetTexture(slot.Value, stock);
            cameras.Clear();
            pictures.Clear();
            panelMaterials.Clear();
            if (texture != null)
            {
                texture.Release();
                Destroy(texture);
                texture = null;
            }
        }
    }

    [HarmonyPatch(typeof(TacScreen), nameof(TacScreen.Initialize))]
    internal static class F117TargetCameraTexturePatch
    {
        [HarmonyPostfix]
        private static void Postfix(TacScreen __instance, Aircraft aircraft)
        {
            F117CockpitScreenFit.Fit(__instance, aircraft);
            F117TargetCameraTexture.Attach(__instance, aircraft);
        }
    }

    [HarmonyPatch(typeof(TargetCam), nameof(TargetCam.Initialize))]
    internal static class F117TargetCameraStartPatch
    {
        [HarmonyPostfix]
        private static void Postfix(TargetCam __instance)
        {
            F117TargetCameraTexture.AttachFromCamera(__instance);
        }
    }

    [HarmonyPatch(typeof(PhysicalTargetScreen), nameof(PhysicalTargetScreen.Initialize))]
    internal static class F117TargetPanelPatch
    {
        [HarmonyPostfix]
        private static void Postfix(PhysicalTargetScreen __instance)
        {
            F117TargetCameraTexture holder = F117TargetCameraTexture.Active;
            if ((object)holder != null)
                holder.ShowOnPanel(__instance);
        }
    }

    [HarmonyPatch(typeof(TargetScreenUI), nameof(TargetScreenUI.SetupCamera))]
    internal static class F117TargetOverlaySetupPatch
    {
        private static readonly AccessTools.FieldRef<TargetScreenUI, Canvas> DisplayCanvas =
            AccessTools.FieldRefAccess<TargetScreenUI, Canvas>("displayCanvas");
        private static readonly AccessTools.FieldRef<TargetScreenUI, List<Image>> Boxes =
            AccessTools.FieldRefAccess<TargetScreenUI, List<Image>>("targetBoxes");
        private static readonly FieldInfo GunDisplay = AccessTools.Field(typeof(TargetScreenUI), "gunCCIPDisplay");
        private static readonly FieldInfo GunCrosshair =
            AccessTools.Field(AccessTools.Inner(typeof(TargetScreenUI), "GunCCIPDisplay"), "crosshair");

        [HarmonyPostfix]
        private static void Postfix(TargetScreenUI __instance, Camera cam, Aircraft aircraft)
        {
            F117TargetCameraTexture holder = F117TargetCameraTexture.Active;
            if ((object)holder == null || !ReferenceEquals(cam, holder.Camera))
                return;
            holder.TargetUi = __instance;
            holder.TargetBoxes = Boxes(__instance);
            holder.TargetList = aircraft.weaponManager.GetTargetList();
            object gun = GunDisplay?.GetValue(__instance);
            holder.Crosshair = gun == null ? null : GunCrosshair?.GetValue(gun) as Image;
            holder.ScaleOverlay(DisplayCanvas(__instance), "target");
        }
    }

    [HarmonyPatch(typeof(TargetScreenUI), nameof(TargetScreenUI.LateUpdate))]
    internal static class F117TargetOverlayPositionPatch
    {
        [HarmonyPostfix]
        private static void Postfix(TargetScreenUI __instance)
        {
            F117TargetCameraTexture holder = F117TargetCameraTexture.Active;
            if ((object)holder == null || !ReferenceEquals(__instance, holder.TargetUi) ||
                SceneSingleton<CombatHUD>.i.aircraft == null)
                return;
            // The same boxes the game placed this frame, at camera pixels.
            float scale = 1f / holder.PixelScale;
            List<Image> boxes = holder.TargetBoxes;
            List<Unit> targets = holder.TargetList;
            for (int i = 0; boxes != null && targets != null && i < boxes.Count && i < targets.Count; i++)
                boxes[i].transform.localPosition *= scale;
            // The crosshair is placed only while it shows.
            Image crosshair = holder.Crosshair;
            if (crosshair != null && crosshair.enabled)
                crosshair.transform.localPosition *= scale;
        }
    }

    [HarmonyPatch(typeof(LandingScreenUI), nameof(LandingScreenUI.SetupCamera))]
    internal static class F117LandingOverlaySetupPatch
    {
        private static readonly AccessTools.FieldRef<LandingScreenUI, Canvas> DisplayCanvas =
            AccessTools.FieldRefAccess<LandingScreenUI, Canvas>("displayCanvas");
        private static readonly AccessTools.FieldRef<LandingScreenUI, Image> Velocity =
            AccessTools.FieldRefAccess<LandingScreenUI, Image>("velocity");

        [HarmonyPostfix]
        private static void Postfix(LandingScreenUI __instance, Camera cam)
        {
            F117TargetCameraTexture holder = F117TargetCameraTexture.Active;
            if ((object)holder == null || !ReferenceEquals(cam, holder.Camera))
                return;
            holder.LandingUi = __instance;
            holder.VelocityMarker = Velocity(__instance);
            holder.ScaleOverlay(DisplayCanvas(__instance), "landing");
        }
    }

    [HarmonyPatch]
    internal static class F117LandingOverlayPositionPatch
    {
        private static MethodBase TargetMethod()
        {
            return AccessTools.Method(typeof(LandingScreenUI), "LateUpdate");
        }

        [HarmonyPostfix]
        private static void Postfix(LandingScreenUI __instance)
        {
            F117TargetCameraTexture holder = F117TargetCameraTexture.Active;
            if ((object)holder == null || !ReferenceEquals(__instance, holder.LandingUi))
                return;
            Image marker = holder.VelocityMarker;
            Aircraft aircraft = SceneSingleton<CombatHUD>.i.aircraft;
            Camera camera = holder.Camera;
            if (marker == null || !marker.enabled || aircraft == null || camera == null)
                return;
            // The game's own placement, with the camera pixel divided back to the stock size
            // before its offset and limits.
            Vector3 point = camera.WorldToScreenPoint(camera.transform.position + aircraft.rb.linearVelocity * 5f);
            float scale = 1f / holder.PixelScale;
            marker.transform.localPosition = new Vector3(
                Mathf.Clamp(point.x * scale - 180f, -180f, 180f),
                Mathf.Clamp(point.y * scale - 100f, -100f, 100f), 0f);
        }
    }
}
