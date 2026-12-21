using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

// Import settings for every texture that ships in the F-117 mod folder.
//
// The Mod Builder puts every file under the mod folder into the bundle, referenced or not, so two
// things decide the bundle size: what is in the folder, and how each file is imported. Stock
// aircraft and the other aircraft mods ship block-compressed textures with a full mip chain
// (DXT1 for opaque colour and occlusion, DXT5 for normal, metallic/smoothness and damage maps).
// Textures made by script must be written as PNG files and imported through these rules; a
// Texture2D saved with AssetDatabase.CreateAsset is stored raw (RGBA32) and skips them.
internal static class F117TextureImport
{
    internal enum Kind
    {
        Color,        // opaque sRGB colour
        ColorAlpha,   // sRGB colour whose alpha is used
        Normal,       // tangent-space normal map
        Finish,       // linear metallic (RGB) + smoothness (A)
        Occlusion,    // linear, single value
        DamageMask,   // linear multiplier (RGB) + cut-out (A)
        Decal,        // small lettering with alpha
        Constant,     // 1x1 to 4x4 flat value
        BuildInput    // must not be inside the mod folder at all
    }

    internal sealed class Rule
    {
        internal Kind Kind;
        internal int MaxSize;
        internal TextureImporterFormat Format;
        internal bool Srgb;
        internal bool Mips;
        internal int BytesPerBlock16;   // bytes per 4x4 block; 0 = 4 bytes per pixel (RGBA32)

        // Size of the imported texture data, mip chain included.
        internal long Bytes(int width, int height)
        {
            long total = 0;
            int w = width, h = height;
            while (true)
            {
                total += BytesPerBlock16 == 0
                    ? (long)w * h * 4
                    : (long)Math.Max(1, (w + 3) / 4) * Math.Max(1, (h + 3) / 4) * BytesPerBlock16;
                if (!Mips || (w == 1 && h == 1))
                    break;
                w = Math.Max(1, w / 2);
                h = Math.Max(1, h / 2);
            }
            return total;
        }
    }

    // Atlas and livery colour. BC7 keeps the near-black paint gradients that DXT1 bands; DXT1 is
    // what the other aircraft mods use and halves these textures.
    internal const TextureImporterFormat SkinColorFormat = TextureImporterFormat.BC7;

    private const string Platform = "Standalone";

    internal static Rule For(string assetPath)
    {
        string stem = Path.GetFileNameWithoutExtension(assetPath).ToLowerInvariant();
        bool skin = stem.StartsWith("f117_skin_", StringComparison.Ordinal) ||
            stem.StartsWith("f117_livery_", StringComparison.Ordinal);
        bool cockpit = stem.StartsWith("f117_int_", StringComparison.Ordinal) ||
            stem.StartsWith("gauge_glass", StringComparison.Ordinal);
        int size = skin ? 4096 : 1024;

        if (stem.EndsWith("_comp", StringComparison.Ordinal))
            return Make(Kind.BuildInput, size, TextureImporterFormat.DXT1, false, true, 8);
        if (stem.EndsWith("_flat", StringComparison.Ordinal) || stem == "f117_mirror_ms")
            return Make(Kind.Constant, 32, TextureImporterFormat.RGBA32, !stem.EndsWith("_ms", StringComparison.Ordinal), false, 0);
        if (stem.EndsWith("_normal", StringComparison.Ordinal) || stem.EndsWith("_norm", StringComparison.Ordinal) ||
            stem.EndsWith("_n", StringComparison.Ordinal))
            return Make(Kind.Normal, size, cockpit ? TextureImporterFormat.BC7 : TextureImporterFormat.DXT5, false, true, 16);
        if (stem.EndsWith("_dmg_b", StringComparison.Ordinal))
            return Make(Kind.DamageMask, size, TextureImporterFormat.DXT5, false, true, 16);
        if (stem.EndsWith("_ms", StringComparison.Ordinal) || stem.EndsWith("_mask", StringComparison.Ordinal))
            return Make(Kind.Finish, size, TextureImporterFormat.BC7, false, true, 16);
        if (stem.EndsWith("_ao", StringComparison.Ordinal) || stem.EndsWith("_occlusion", StringComparison.Ordinal))
            return cockpit
                ? Make(Kind.Occlusion, size, TextureImporterFormat.BC7, false, true, 16)
                : Make(Kind.Occlusion, size, TextureImporterFormat.DXT1, false, true, 8);
        // Lettering, interior and exterior: BC7 with mips; Apply keeps the alpha-tested coverage in
        // every mip. The cockpit label sheets are drawn at 4096.
        if (stem.IndexOf("decal", StringComparison.Ordinal) >= 0)
            return Make(Kind.Decal, 4096, TextureImporterFormat.BC7, true, true, 16);
        if (stem.StartsWith("f117_paradeflag", StringComparison.Ordinal))
            return Make(Kind.ColorAlpha, 4096, TextureImporterFormat.BC7, true, true, 16);
        if (skin)
            return Make(Kind.Color, size, SkinColorFormat, true, true,
                SkinColorFormat == TextureImporterFormat.DXT1 ? 8 : 16);
        // Interior and detail colour, emission: BC7, 1024, mips.
        return Make(Kind.Color, 1024, TextureImporterFormat.BC7, true, true, 16);
    }

    private static Rule Make(Kind kind, int maxSize, TextureImporterFormat format, bool srgb, bool mips,
        int bytesPerBlock)
    {
        return new Rule
        {
            Kind = kind, MaxSize = maxSize, Format = format, Srgb = srgb, Mips = mips,
            BytesPerBlock16 = bytesPerBlock
        };
    }

    internal static Rule Apply(string assetPath)
    {
        TextureImporter importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
        if (importer == null)
            throw new InvalidOperationException(assetPath + " has no TextureImporter.");
        Rule rule = For(assetPath);
        if (rule.Kind == Kind.BuildInput)
            throw new InvalidOperationException(assetPath + " is a build input and would ship unused; " +
                "keep it outside " + F117Blueprinter.ModRoot + ".");

        importer.textureType = rule.Kind == Kind.Normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
        importer.textureShape = TextureImporterShape.Texture2D;
        importer.sRGBTexture = rule.Srgb;
        importer.alphaSource = TextureImporterAlphaSource.FromInput;
        importer.alphaIsTransparency = rule.Kind == Kind.Decal || rule.Kind == Kind.ColorAlpha;
        importer.isReadable = false;
        importer.mipmapEnabled = rule.Mips;
        importer.streamingMipmaps = false;
        // Decal materials cut out at alpha 0.1; without this the lettering thins and breaks up in
        // the smaller mips.
        importer.mipMapsPreserveCoverage = rule.Kind == Kind.Decal;
        importer.alphaTestReferenceValue = 0.1f;
        // Every rule scales to a power of two, the Farewell Flag included (4032 x 2688 -> 4096 x 2048).
        // Measured in Unity 6000.3.28f1 with a probe import: with npotScale None and mips on,
        // the importer leaves a 4032 x 2688 texture uncompressed (RGBA32 for a BC7 or DXT5 override,
        // RGB24 for Automatic) and only compresses it with mips off. The overlay UVs are normalised,
        // so the flag keeps its 1.5 planform aspect on the aircraft; only its texel grid changes.
        importer.npotScale = TextureImporterNPOTScale.ToNearest;
        importer.maxTextureSize = rule.MaxSize;
        importer.wrapMode = rule.Kind == Kind.Constant ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
        importer.filterMode = rule.Kind == Kind.Constant ? FilterMode.Point : FilterMode.Trilinear;
        // Lettering sits on panels seen at a slant from the seat; 16 keeps it sharp there.
        importer.anisoLevel = rule.Kind == Kind.Constant || rule.Kind == Kind.Occlusion ? 1
            : rule.Kind == Kind.Decal ? 16 : 8;
        importer.textureCompression = rule.BytesPerBlock16 == 0
            ? TextureImporterCompression.Uncompressed
            : TextureImporterCompression.CompressedHQ;

        TextureImporterPlatformSettings standalone = importer.GetPlatformTextureSettings(Platform);
        standalone.name = Platform;
        standalone.overridden = true;
        standalone.maxTextureSize = rule.MaxSize;
        standalone.format = rule.Format;
        standalone.textureCompression = importer.textureCompression;
        importer.SetPlatformTextureSettings(standalone);
        importer.SaveAndReimport();

        Texture2D imported = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        if (imported == null)
            throw new InvalidOperationException("Unity did not import " + assetPath + ".");
        if (!FormatMatches(imported.format, rule.Format))
            throw new InvalidOperationException(assetPath + " imported as " + imported.format +
                ", expected " + rule.Format + ".");
        if (imported.width > rule.MaxSize || imported.height > rule.MaxSize ||
            (rule.Mips && imported.mipmapCount < 2 && Math.Max(imported.width, imported.height) > 1))
            throw new InvalidOperationException(assetPath + " imported as " + imported.width + "x" +
                imported.height + " with " + imported.mipmapCount + " mip level(s).");
        return rule;
    }

    private static bool FormatMatches(TextureFormat actual, TextureImporterFormat expected)
    {
        return string.Equals(actual.ToString(), expected.ToString(), StringComparison.Ordinal);
    }

    // Applies the rules to every texture below root (sprites are configured by their own code) and
    // returns the total imported texture bytes, so the build log states the size that will ship.
    internal static long ApplyAll(string root, Func<string, bool> skip = null)
    {
        long total = 0;
        var lines = new List<string>();
        foreach (string path in AssetDatabase.FindAssets("t:Texture2D", new[] { root })
                     .Select(AssetDatabase.GUIDToAssetPath).Distinct().OrderBy(value => value, StringComparer.Ordinal))
        {
            if (!(AssetImporter.GetAtPath(path) is TextureImporter importer) ||
                importer.textureType == TextureImporterType.Sprite || (skip != null && skip(path)))
                continue;
            Rule rule = Apply(path);
            Texture2D imported = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            long bytes = rule.Bytes(imported.width, imported.height);
            total += bytes;
            lines.Add(Path.GetFileName(path) + " " + imported.width + "x" + imported.height + " " +
                imported.format + " mips=" + imported.mipmapCount + " " + bytes);
        }
        Debug.Log("F-117 texture import: " + lines.Count + " textures, " +
            (total / 1048576d).ToString("0.0") + " MB\n" + string.Join("\n", lines));
        return total;
    }

    // A texture stored as a raw asset bypasses the importer and its compression settings. Nothing in
    // the mod folder may be one.
    internal static string[] RawTextureAssets(string root)
    {
        return AssetDatabase.FindAssets("t:Texture2D", new[] { root })
            .Select(AssetDatabase.GUIDToAssetPath).Distinct()
            .Where(path => !(AssetImporter.GetAtPath(path) is TextureImporter))
            .OrderBy(value => value, StringComparer.Ordinal).ToArray();
    }
}
