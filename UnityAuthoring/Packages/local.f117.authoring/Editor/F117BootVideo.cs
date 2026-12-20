using System;
using System.IO;
using UnityEditor;
using UnityEditor.Media;
using UnityEngine;

// Authoring tool for the cockpit screen's boot video (F117_BootVideo.webm, kept next to the builder
// scripts and copied into the mod by F117BootScreen). Not part of the build: run once when the
// front-profile art changes, then keep the file, so every build ships the same bytes.
//   Unity -batchmode -nographics -projectPath <project> -executeMethod F117BootVideo.EncodeBatch -bootVideoOut <file.webm>
// The video has the stock clips' format (1024 x 512, 60 frames per second, 4 s, VP8) and is drawn
// in light grey on black; BootHandler tints it with the theme's all-clear colour like the stock
// clips. Content: the F-117 front profile (F117_FrontProfile.png) traced in by a scan line, a pass
// of a horizontal scan bar, then held.
public static class F117BootVideo
{
    private const int Width = 1024;
    private const int Height = 512;
    private const int FramesPerSecond = 60;
    private const int FrameCount = 240;
    private const int RevealFrames = 120;
    private const int ScanFrames = 60;
    private const float ProfileWidth = 880f;

    public static void EncodeBatch()
    {
        try
        {
            string output = null;
            string[] args = Environment.GetCommandLineArgs();
            for (int index = 0; index + 1 < args.Length; index++)
                if (args[index] == "-bootVideoOut")
                    output = args[index + 1];
            if (string.IsNullOrEmpty(output))
                throw new ArgumentException("-bootVideoOut <file.webm> is required.");
            Encode(output);
            EditorApplication.Exit(0);
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            EditorApplication.Exit(2);
        }
    }

    internal static void Encode(string outputPath)
    {
        Texture2D profile = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
        if (!ImageConversion.LoadImage(profile, File.ReadAllBytes(F117NativeUi.AuthoringFile("F117_FrontProfile.png")), false))
            throw new InvalidOperationException("F117_FrontProfile.png could not be decoded.");
        Color32[] source = profile.GetPixels32();
        int sourceWidth = profile.width, sourceHeight = profile.height;
        UnityEngine.Object.DestroyImmediate(profile);

        float scale = ProfileWidth / sourceWidth;
        int drawWidth = Mathf.RoundToInt(sourceWidth * scale), drawHeight = Mathf.RoundToInt(sourceHeight * scale);
        int left = (Width - drawWidth) / 2, bottom = (Height - drawHeight) / 2;
        // The art's brightness (texture rows bottom-up), sampled once at the video scale.
        var art = new byte[Width * Height];
        for (int y = 0; y < drawHeight; y++)
        for (int x = 0; x < drawWidth; x++)
        {
            int sx = Mathf.Clamp(Mathf.FloorToInt((x + 0.5f) / scale), 0, sourceWidth - 1);
            int sy = Mathf.Clamp(Mathf.FloorToInt((y + 0.5f) / scale), 0, sourceHeight - 1);
            Color32 pixel = source[sy * sourceWidth + sx];
            art[(bottom + y) * Width + left + x] = (byte)Mathf.Max(pixel.r, Mathf.Max(pixel.g, pixel.b));
        }

        var attributes = new VideoTrackEncoderAttributes(new VP8EncoderAttributes { keyframeDistance = 30 })
        {
            frameRate = new MediaRational(FramesPerSecond),
            width = Width,
            height = Height,
            includeAlpha = false,
            targetBitRate = 2500000
        };
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath)));
        var frame = new Texture2D(Width, Height, TextureFormat.RGBA32, false, true);
        var pixels = new Color32[Width * Height];
        try
        {
            using (var encoder = new MediaEncoder(outputPath, attributes))
            {
                for (int index = 0; index < FrameCount; index++)
                {
                    DrawFrame(index, art, pixels, left, bottom, drawWidth, drawHeight);
                    frame.SetPixels32(pixels);
                    frame.Apply(false, false);
                    encoder.AddFrame(frame);
                }
            }
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(frame);
        }
        Debug.Log("F-117 boot video written: " + F117AuthoringUtil.LogPath(outputPath) + " (" + new FileInfo(outputPath).Length + " bytes).");
    }

    private static void DrawFrame(int index, byte[] art, Color32[] pixels, int left, int bottom, int drawWidth, int drawHeight)
    {
        // Columns left of the trace line are drawn; afterwards a bright bar passes top to bottom.
        float reveal = Mathf.Clamp01(index / (float)RevealFrames);
        int traceX = left + Mathf.RoundToInt(reveal * drawWidth);
        int scanRow = index >= RevealFrames && index < RevealFrames + ScanFrames
            ? bottom + drawHeight - Mathf.RoundToInt((index - RevealFrames) / (float)ScanFrames * drawHeight)
            : -100;
        int top = bottom + drawHeight;
        for (int y = 0; y < Height; y++)
        for (int x = 0; x < Width; x++)
        {
            int value = x < traceX ? art[y * Width + x] : 0;
            if (index < RevealFrames && Mathf.Abs(x - traceX) <= 1 && y >= bottom - 24 && y <= top + 24)
                value = 255;
            if (Mathf.Abs(y - scanRow) <= 1 && x >= left - 24 && x <= left + drawWidth + 24)
                value = Mathf.Max(value, 150);
            // Corner brackets round the drawing area.
            if (Bracket(x, y, left - 32, bottom - 32, left + drawWidth + 32, top + 32))
                value = Mathf.Max(value, 120);
            byte v = (byte)value;
            pixels[y * Width + x] = new Color32(v, v, v, 255);
        }
    }

    private static bool Bracket(int x, int y, int x0, int y0, int x1, int y1)
    {
        const int arm = 28, thick = 2;
        bool nearX0 = x >= x0 && x < x0 + thick, nearX1 = x <= x1 && x > x1 - thick;
        bool nearY0 = y >= y0 && y < y0 + thick, nearY1 = y <= y1 && y > y1 - thick;
        bool armX = (x >= x0 && x < x0 + arm) || (x <= x1 && x > x1 - arm);
        bool armY = (y >= y0 && y < y0 + arm) || (y <= y1 && y > y1 - arm);
        return ((nearY0 || nearY1) && armX) || ((nearX0 || nearX1) && armY);
    }
}
