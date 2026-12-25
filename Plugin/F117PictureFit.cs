using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace Blacknight2u.F117Nighthawk
{
    // Since Nuclear Option 0.35.4 the volumetric clouds fail, for the rest of the session, once
    // any camera has drawn into a picture larger than the game window: two errors every frame,
    // and the world behind the clouds draws black. The F-117's cockpit screen (2048 x 1024) and
    // target camera (1080 x 720) are larger than stock, so each is drawn at the largest size that
    // fits inside the game window, with the same shape, and never below the stock size. With a
    // window at least as large as either picture nothing changes.
    internal static class F117PictureFit
    {
        // The largest scale (at most 1) at which width x height fits inside the game window,
        // but not below stockWidth / width.
        internal static float Scale(int width, int height, int stockWidth)
        {
            float fit = Mathf.Min(1f, (float)Screen.width / width, (float)Screen.height / height);
            return Mathf.Max(fit, (float)stockWidth / width);
        }
    }

    // The cockpit screen: the screen camera draws the canvas into F117A_Nighthawk_TacScreen at
    // 2 texels per canvas unit. A smaller picture keeps the 2:1 shape, and the canvas scale
    // follows it so every position and size in canvas units stays the same.
    internal static class F117CockpitScreenFit
    {
        internal const string TextureName = "F117A_Nighthawk_TacScreen";
        private const int Width = 2048;
        private const int Height = 1024;
        private const int StockWidth = 1024;
        private const float CanvasScale = 2f;

        private static readonly AccessTools.FieldRef<TacScreen, Camera> ScreenCamera =
            AccessTools.FieldRefAccess<TacScreen, Camera>("cam");

        // Before the screen camera first draws: Cockpit makes the screen and calls
        // TacScreen.Initialize in the same frame.
        internal static void Fit(TacScreen screen, Aircraft aircraft)
        {
            if (!Plugin.IsF117(aircraft) || screen == null ||
                SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                return;
            Camera camera = ScreenCamera(screen);
            RenderTexture texture = camera == null ? null : camera.targetTexture;
            if (texture == null || texture.name != TextureName)
                return;
            CanvasScaler scaler = screen.GetComponentsInChildren<Canvas>(true)
                .Where(canvas => canvas.renderMode == RenderMode.ScreenSpaceCamera && canvas.worldCamera == camera)
                .Select(canvas => canvas.GetComponent<CanvasScaler>())
                .FirstOrDefault(item => item != null && item.uiScaleMode == CanvasScaler.ScaleMode.ConstantPixelSize);
            if (scaler == null)
            {
                Plugin.Log.LogWarning("F-117 cockpit screen has no scaled canvas; its picture size stays " +
                    texture.width + " x " + texture.height + ".");
                return;
            }

            float scale = F117PictureFit.Scale(Width, Height, StockWidth);
            int width = Mathf.FloorToInt(Width * scale / 2f) * 2;
            int height = width / 2;
            if (texture.width != width || texture.height != height)
            {
                RenderTextureDescriptor descriptor = texture.descriptor;
                descriptor.width = width;
                descriptor.height = height;
                if (descriptor.useMipMap)
                    descriptor.mipCount = 1 + Mathf.FloorToInt(Mathf.Log(width, 2f));
                camera.targetTexture = null;
                texture.Release();
                texture.descriptor = descriptor;
                texture.Create();
                camera.targetTexture = texture;
            }
            scaler.scaleFactor = CanvasScale * width / Width;
            Plugin.Log.LogInfo("F-117 cockpit screen draws at " + width + " x " + height + " (game window " +
                Screen.width + " x " + Screen.height + ").");
        }
    }
}
