using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using static F117AuthoringUtil;

// The cockpit screen's start-up sequence (BootHandler on the copied stock screen).
// BootHandler.Start runs the boot on a cold start in the cockpit: it blanks the seven screen panels,
// shows the boot text after the first throttle input and brings the panels back when the
// sequence ends. It reads BootHandler.bootSequence unguarded, so a screen without one stays blank
// for that start (NullReferenceException in ProcessBootTitle). The game's own sequence (the asset
// "Default") and boot videos cannot be referenced from a mod: the toolkit has no placeholder of
// those types (its importer skips the game's resources folder) and the game-asset folder is
// read-only. So the F-117 has its own sequence, built here in the stock form: seven elements,
// the stock timing, the stock start and end sounds (game placeholders boot_start and
// beep_positive_echo) and the stock PULSE screen animation, with F-117 text. It also has its own
// boot video in the stock clips' form (F117_BootVideo.webm: 1024 x 512, 60 frames per second,
// 4 s, VP8, imported without transcoding like the stock clips; made by F117BootVideo from the
// front-profile art and kept next to the builder scripts).
internal static class F117BootScreen
{
    internal const string BootSequencePath = F117Blueprinter.GeneratedRoot + "/F117A_Nighthawk_BootSequence.asset";
    internal const string BootVideoPath = F117NativeUi.UiRoot + "/F117_BootVideo.webm";
    private const string BootVideoSource = "F117_BootVideo.webm";
    private const string BootStartClip = "boot_start";
    private const string BootEndClip = "beep_positive_echo";

    // {platform_name} (title only), {player_name}, {map_name}, {faction}, {new_line} (a rule) and the
    // status tokens are filled in by BootHandler.ProcessBootSequence; it also colours every "OK",
    // so no other word may contain those two letters. {hud_start} starts the 3D HUD's start-up.
    private const string Title = "{platform_name} // MISSION COMPUTER";

    private sealed class Element
    {
        internal readonly bool LineByLine;
        internal readonly float Duration;
        internal readonly string Text;

        internal Element(bool lineByLine, float duration, string text)
        {
            LineByLine = lineByLine;
            Duration = duration;
            Text = text;
        }
    }

    // The stock boot screen sits in the texture's top-left corner (title at texels 1..14 from the
    // top, text from x 2). On the F-117's centre display that strip is under the bezel edge, so the
    // screen is moved in and scaled up to the centre display's finer texels: top-left corner 24
    // texels in from the top and left, scale 1.25 (363 x ~440 texels -> 454 x ~550, inside the
    // display's 810 x 512). Same anchoring as stock (top-left anchor, bottom-left pivot).
    private const string BootScreenPath = "Canvas/BootScreen";
    private const float BootScreenInset = 24f;
    private const float BootScreenScale = 1.25f;

    private static readonly Element[] Sequence =
    {
        new Element(false, 1f, "> F-117A COLD START\n> SENIOR TREND OFP .. LOADED\n> FLIGHT SOFTWARE ... BLACKNIGHT2U\n> BUILT IN USA BY AMERICANS\n{new_line}"),
        new Element(true, 1f, "> PILOT ........ {player_name}\n> CREW CHIEF ... CANER_DX\n> THEATRE ...... {map_name}\n> FORCE ........ {faction}"),
        new Element(false, 3f, "{new_line}\n> FLIGHT CONTROLS, QUAD CHANNEL .. OK\n> INERTIAL NAVIGATION ALIGNED .. OK"),
        new Element(true, 1f, "> WEAPON BAYS .... {hardpoint_status}\n> RADAR ECM ...... {jammer_status}\n> IR TURRET ...... {designator_status}"),
        new Element(false, 3f, "{hud_start}{new_line}\n> LOW OBSERVABLE CHECKS\n>   ANTENNAS RETRACTED\n>   EXTERIOR LIGHTS OFF"),
        new Element(true, 1f, "> ENGINES, LEFT AND RIGHT .. OK\n> FUEL SYSTEM .............. OK"),
        new Element(false, 2f, "> ALL SYSTEMS READY")
    };

    internal static ScriptableObject CreateBootSequence()
    {
        Type type = FindType("BootSequence");
        if (!typeof(ScriptableObject).IsAssignableFrom(type))
            throw new InvalidOperationException("BootSequence is not a ScriptableObject type.");
        Directory.CreateDirectory(Path.GetDirectoryName(BootSequencePath));
        if (AssetDatabase.LoadMainAssetAtPath(BootSequencePath) != null)
            AssetDatabase.DeleteAsset(BootSequencePath);
        ScriptableObject sequence = ScriptableObject.CreateInstance(type);
        sequence.name = Path.GetFileNameWithoutExtension(BootSequencePath);
        AssetDatabase.CreateAsset(sequence, BootSequencePath);

        SerializedObject data = new SerializedObject(sequence);
        SetString(data, "bootTitleText", Title);
        SerializedProperty elements = Require(data, "sequence");
        elements.arraySize = Sequence.Length;
        for (int index = 0; index < Sequence.Length; index++)
        {
            SerializedProperty element = elements.GetArrayElementAtIndex(index);
            SetEnumByName(Require(element, "type"), Sequence[index].LineByLine ? "LINE_BY_LINE" : "INSTANTANEOUS");
            Set(element, "duration", Sequence[index].Duration);
            SetString(element, "text", Sequence[index].Text);
        }
        Set(data, "bootSequenceAudio", F117Blueprinter.GameAsset(BootStartClip, "AudioClip"));
        Set(data, "bootEndAudio", F117Blueprinter.GameAsset(BootEndClip, "AudioClip"));
        SetEnumByName(Require(data, "screenAnimationType"), "PULSE");
        data.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(sequence);
        AssetDatabase.SaveAssets();
        return sequence;
    }

    private static void SetEnumByName(SerializedProperty property, string name)
    {
        string[] names = property.enumNames;
        int index = Array.IndexOf(names, name);
        if (index < 0)
            throw new InvalidOperationException(property.propertyPath + " has no value " + name +
                " (values: " + string.Join(", ", names) + ").");
        property.enumValueIndex = index;
    }

    // The boot video ships in the mod's UI folder; its source is the file next to this script,
    // copied over only when it changed.
    internal static UnityEngine.Object ImportBootVideo()
    {
        byte[] bytes = File.ReadAllBytes(F117NativeUi.AuthoringFile(BootVideoSource));
        Directory.CreateDirectory(Path.GetDirectoryName(BootVideoPath));
        if (!File.Exists(BootVideoPath) || !File.ReadAllBytes(BootVideoPath).SequenceEqual(bytes))
            File.WriteAllBytes(BootVideoPath, bytes);
        AssetDatabase.ImportAsset(BootVideoPath, ImportAssetOptions.ForceSynchronousImport);
        UnityEngine.Object clip = AssetDatabase.LoadMainAssetAtPath(BootVideoPath);
        if (clip == null || clip.GetType().Name != "VideoClip")
            throw new InvalidOperationException(BootVideoPath + " did not import as a VideoClip.");
        return clip;
    }

    // Points the copied screen's BootHandler at the F-117 sequence and its video player at the
    // F-117 clip (the copy still names the game clip, which the toolkit cannot provide). Any other
    // video player's dangling clip is cleared.
    internal static void Bind(GameObject tacScreenRoot, ScriptableObject sequence, UnityEngine.Object bootVideo)
    {
        Component boot = FindComponent(tacScreenRoot, "BootHandler");
        if (boot == null)
            throw new InvalidOperationException("The copied cockpit screen has no BootHandler.");
        SerializedObject data = new SerializedObject(boot);
        Set(data, "bootSequence", sequence);
        data.ApplyModifiedPropertiesWithoutUndo();
        UnityEngine.Object bootPlayer = Require(data, "bootVideoPlayer").objectReferenceValue;
        if (bootPlayer == null)
            throw new InvalidOperationException("The copied BootHandler has no boot video player.");
        foreach (Component player in FindComponents(tacScreenRoot, "VideoPlayer"))
        {
            SerializedObject video = new SerializedObject(player);
            SerializedProperty clip = Require(video, "m_VideoClip");
            if (player == bootPlayer)
                clip.objectReferenceValue = bootVideo;
            else if (IsMissing(clip))
                clip.objectReferenceValue = null;
            video.ApplyModifiedPropertiesWithoutUndo();
        }
        RectTransform screen = BootScreenRect(tacScreenRoot);
        if (screen == null)
            throw new InvalidOperationException("The copied cockpit screen has no " + BootScreenPath + ".");
        if (screen.anchorMin != new Vector2(0f, 1f) || screen.anchorMax != new Vector2(0f, 1f) || screen.pivot != Vector2.zero)
            throw new InvalidOperationException(BootScreenPath + " is no longer anchored top-left with a bottom-left pivot.");
        screen.localScale = new Vector3(BootScreenScale, BootScreenScale, 1f);
        screen.anchoredPosition = BootScreenPosition(screen);
    }

    private static RectTransform BootScreenRect(GameObject tacScreenRoot) =>
        tacScreenRoot.transform.Find(BootScreenPath) as RectTransform;

    private static Vector2 BootScreenPosition(RectTransform screen) =>
        new Vector2(BootScreenInset, -BootScreenInset - screen.sizeDelta.y * BootScreenScale);

    // For the contract validator (via F117NativeUi.ScreenLayoutProblems).
    internal static IEnumerable<string> Problems(GameObject tacScreenPrefab)
    {
        Component boot = tacScreenPrefab == null ? null : FindComponent(tacScreenPrefab, "BootHandler");
        if (boot == null)
        {
            yield return "the cockpit screen has no BootHandler";
            yield break;
        }
        UnityEngine.Object sequence = new SerializedObject(boot).FindProperty("bootSequence")?.objectReferenceValue;
        if (sequence == null || AssetDatabase.GetAssetPath(sequence) != BootSequencePath)
            yield return "BootHandler.bootSequence is not " + BootSequencePath;
        else
        {
            SerializedObject data = new SerializedObject(sequence);
            if (data.FindProperty("sequence")?.arraySize != Sequence.Length)
                yield return "the F-117 boot sequence does not have " + Sequence.Length + " elements";
            foreach (string clip in new[] { "bootSequenceAudio", "bootEndAudio" })
                if (data.FindProperty(clip)?.objectReferenceValue == null)
                    yield return "the F-117 boot sequence has no " + clip;
        }
        UnityEngine.Object bootPlayer = new SerializedObject(boot).FindProperty("bootVideoPlayer")?.objectReferenceValue;
        UnityEngine.Object bootClip = bootPlayer == null ? null :
            new SerializedObject(bootPlayer).FindProperty("m_VideoClip")?.objectReferenceValue;
        if (bootClip == null || AssetDatabase.GetAssetPath(bootClip) != BootVideoPath)
            yield return "the boot video player does not play " + BootVideoPath;
        // The boot releases this texture before it brings the panels back, without a check.
        if (bootPlayer == null || new SerializedObject(bootPlayer).FindProperty("m_TargetTexture")?.objectReferenceValue == null)
            yield return "the boot video player has no target texture";
        // BootHandler.Start sets every listed panel's CanvasGroup alpha without a check.
        SerializedProperty panels = new SerializedObject(boot).FindProperty("bootObjects");
        for (int index = 0; panels != null && index < panels.arraySize; index++)
        {
            GameObject panel = panels.GetArrayElementAtIndex(index).objectReferenceValue as GameObject;
            if (panel == null || panel.GetComponent<CanvasGroup>() == null)
                yield return "BootHandler.bootObjects entry " + index + " is empty or has no CanvasGroup";
        }
        RectTransform screen = BootScreenRect(tacScreenPrefab);
        if (screen == null || !Mathf.Approximately(screen.localScale.x, BootScreenScale) ||
            (screen.anchoredPosition - BootScreenPosition(screen)).sqrMagnitude > 0.01f)
            yield return BootScreenPath + " is not placed inside the centre display";
        foreach (Component component in new[] { boot }.Concat(FindComponents(tacScreenPrefab, "VideoPlayer")))
        {
            SerializedProperty iterator = new SerializedObject(component).GetIterator();
            bool enter = true;
            while (iterator.Next(enter))
            {
                enter = iterator.propertyType != SerializedPropertyType.String;
                if (IsMissing(iterator))
                    yield return component.GetType().Name + "." + iterator.propertyPath + " is a missing reference";
            }
        }
    }

    // A reference whose target is gone: null value, non-zero object id. The id property is read by
    // name (renamed in later editors) so this compiles against either.
    private static readonly System.Reflection.PropertyInfo ReferenceId =
        typeof(SerializedProperty).GetProperty("objectReferenceInstanceIDValue") ??
        typeof(SerializedProperty).GetProperty("objectReferenceEntityIdValue");

    private static bool IsMissing(SerializedProperty property)
    {
        if (property.propertyType != SerializedPropertyType.ObjectReference || property.objectReferenceValue != null)
            return false;
        object id = ReferenceId?.GetValue(property);
        return id != null && !Equals(id, Activator.CreateInstance(id.GetType()));
    }
}
