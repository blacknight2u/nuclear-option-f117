using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using static F117AuthoringUtil;

// Binds the hinge nodes of the F-117 model to the game's own components, from the measured hinge
// file. The model carries one node per moving part: origin on the hinge line, one local axis
// along it, identity local rotation at its zero angle. The stock components drive such a node
// directly, so the build adds no hinge frames of its own:
//
//   LandingGear.gearHinge + foldDegrees     leg: local X, zero is gear down
//   LandingGear.strutRotationTransform      nose strut twist: local Y, linear in the fold
//   LandingGear.movingParts (GearPart)      braces and leg-linked doors: local X,
//                                           Lerp(zero, foldAngles, fold)
//   LandingGear.gearDoors (GearDoor)        sequenced doors: local X, closed is identity
//   LandingGear.wheels                      wheels: spin about local X
//   BayDoor                                 bay doors, rods, actuators, chute doors: local Z
//   Canopy.canopyHinges                     canopy: local X
//   ControlSurface.visibleMesh              a servo child of the control node (assembler)
//
// closedAngle and openAngle in the file are the numbers the stock field takes. Before anything is
// bound, every node is checked against the file (origin within 1 mm, driven axis within 0.1
// degree, identity at zero); that is the proof that the model import matches the measurement.
internal static class F117Hinges
{
    // Kept outside the mod folder so the Mod Builder does not put it into the bundle.
    // SWITCH POINT: the hinge file of the active model (F117ContractValidator.ActiveModel):
    // hinges3.json, the measurements exported with that model. A project without it fails with
    // "missing" instead of binding another file's measurements. Its suspension nodes (Slider,
    // torque links, elbow) are wired by BindSuspensionNode below.
    internal const string HingesPath = "Assets/F117Authoring/hinges3.json";
    internal static readonly string[] GearSides = { "Nose", "Left", "Right" };
    internal const float MaxFitErrorMm = 2f;
    internal const float OriginToleranceMetres = 0.001f;
    internal const float AxisToleranceDegrees = 0.1f;
    internal const float AngleToleranceDegrees = 0.01f;
    // The published bay door speeds.
    internal const float DoorOpenSpeed = 2f;
    internal const float DoorCloseSpeed = 1.5f;
    // The drag-chute doors' own speeds (BayDoor speeds are per component).
    internal const float ChuteDoorOpenSpeed = 2.5f;
    internal const float ChuteDoorCloseSpeed = 4f;
    internal const string BayOpenClip = "weaponBayOpen050s";
    internal const string BayCloseClip = "weaponBayClose050s";

    // Baked pose, link and door-track transform names. None may be in the model.
    private static readonly Regex BakedPoseName = new Regex(
        @"_(?:Bay|DoorGear|DoorClose)?Pose_[\d_]+$|_(?:Bay)?Link_\d+$|_DoorTrack_\d+$", RegexOptions.CultureInvariant);

    // Rigid parts whose measured motion includes a slide (fit error above MaxFitErrorMm). LandingGear
    // only translates gearHinge (hingeFoldMotion) and the suspension (unsprung), and a GearPart only
    // rotates, so the nose fork keeps its place on the strut while retracting.
    internal static readonly string[] AcceptedTranslationLoss = { "F117_Gear_Nose_Fork" };

    private static readonly string[] Groups =
    {
        "nose_gear", "left_gear", "right_gear", "bay_left", "bay_right", "canopy", "control", "chute", "other"
    };
    private static readonly string[] Roles =
    {
        "leg", "strut", "bogie", "wheel", "door", "trapeze", "surface", "other", "unsprung", "steering"
    };

    internal enum Binding
    {
        Rigid, GearLeg, StrutTwist, Wheel, FoldPart, GearDoor, BayDoor, ChuteDoor, Canopy, ControlSurface, Unsprung
    }

    // Filled by JsonUtility.
#pragma warning disable 0649
    [Serializable]
    private sealed class HingeFile
    {
        public string space;
        public string handedness;
        public string source;
        public HingePart[] parts;
        public IkJointSpec[] ikJoints;
        public SuspensionSet suspension;
    }

    // hinges3.json "ikJoints": one stock LandingGear.IKJoint per gear (the torque links). All points
    // are in the aircraft (Unity) frame at zero compression.
    [Serializable]
    internal sealed class IkJointSpec
    {
        public string gear;
        public string hinge1;        // sprung-side link (IKJoint.hinge1)
        public string hinge2;        // unsprung-side link (IKJoint.hinge2), a child of the Slider
        public string elbow;         // empty at the knee, fixed child of the Slider (IKJoint.elbow)
        public string elbowParent;
        public float[] hinge1Unity;
        public float[] hinge2Unity;
        public float[] kneeUnity;
        public float a;
        public float b;
        public float restDistance;
        public float extensionMarginMm;
        public float[] elbowRightUnity;

        internal Vector3 Knee => V(kneeUnity);
        internal Vector3 ElbowRight => V(elbowRightUnity).normalized;
    }

    // hinges3.json "suspension.<Side>": the unsprung node and the frames LandingGear needs around it.
    [Serializable]
    internal sealed class SuspensionSpec
    {
        public string unsprung;
        public string unsprungMount;
        public float[] unsprungOriginUnity;
        public float[] unsprungUpUnity;
        public float[] wheelCentreUnity;
        public float[] castPointLocalOffsetUnity;
        public float tyreBottomY;
        public float wheelCentreToTyreBottom;
        public float assemblerContactPlaneY;
        public float effectiveRadiusForAssemblerPlane;
        public float shippedWheelRadius;
        public string[] wheels;

        internal Vector3 Origin => V(unsprungOriginUnity);
        internal Vector3 Up => V(unsprungUpUnity).normalized;
        internal Vector3 WheelCentre => V(wheelCentreUnity);
        internal Vector3 CastPointOffset => V(castPointLocalOffsetUnity);
    }

    [Serializable]
    private sealed class SuspensionSet
    {
        public SuspensionSpec Nose;
        public SuspensionSpec Left;
        public SuspensionSpec Right;
    }

    [Serializable]
    internal sealed class HingePart
    {
        public string name;
        public string parent;
        public string group;
        public string role;
        public float[] hingeOrigin;
        public float[] hingeAxis;
        public float closedAngle;
        public float openAngle;
        public float fitErrorMm;
        public string note;

        internal Vector3 Origin => new Vector3(hingeOrigin[0], hingeOrigin[1], hingeOrigin[2]);
        internal Vector3 Axis => new Vector3(hingeAxis[0], hingeAxis[1], hingeAxis[2]).normalized;
        internal bool IsGear => group == "nose_gear" || group == "left_gear" || group == "right_gear";
        internal bool IsBay => group == "bay_left" || group == "bay_right";
        internal bool ClosedIsZero => Mathf.Abs(closedAngle) <= AngleToleranceDegrees;
        internal bool OpenIsZero => Mathf.Abs(openAngle) <= AngleToleranceDegrees;
        internal string Side => group == "nose_gear" ? "Nose"
            : group == "left_gear" || group == "bay_left" ? "Left" : "Right";
        // A sequenced gear door: stored open in the prefab, because the prefab is the gear-down state.
        internal bool IsSequencedGearDoor => IsGear && role == "door" && ClosedIsZero && !OpenIsZero;
        // Parts whose stock driver writes an absolute local rotation: leg (gearHinge), strut twist,
        // fold parts, gear doors, bay and chute doors, canopy. Only these are promised identity local
        // rotation at their zero angle. Control nodes are re-parented under their wing part by the
        // assembler (their servo is a child), wheels spin relative to their rest, and rigid parts
        // are not driven, so none of those is tested or reset.
        internal bool IsAbsolutelyDriven => group != "control" && role != "unsprung" && role != "steering" &&
                                            !(IsGear && role == "wheel") && !(ClosedIsZero && OpenIsZero);
        internal bool IsGearLeg => IsGear && role == "leg";
    }
#pragma warning restore 0649

    internal sealed class HingeSet
    {
        internal HingePart[] Parts;
        internal Dictionary<string, HingePart> ByName;
        // Keyed by gear side (Nose, Left, Right).
        internal Dictionary<string, SuspensionSpec> Suspension;
        internal Dictionary<string, IkJointSpec> IkJoints;
    }

    private static Vector3 V(float[] value) => new Vector3(value[0], value[1], value[2]);
    private static bool IsVector(float[] value) => value != null && value.Length == 3;

    private sealed class Bound
    {
        internal HingePart Part;
        internal Transform Node;
        internal Binding Binding;
    }

    internal static HingeSet Load()
    {
        if (!File.Exists(HingesPath))
            throw new FileNotFoundException("The measured hinge data is missing: " + HingesPath);
        HingeFile file = JsonUtility.FromJson<HingeFile>(File.ReadAllText(HingesPath));
        if (file == null || file.parts == null || file.parts.Length == 0)
            throw new InvalidOperationException(HingesPath + " lists no hinge parts.");
        // The angles are written into stock fields unchanged, so the file has to state them in
        // the sense of Unity's Quaternion.AngleAxis about the node's own driven axis.
        if ((file.handedness ?? string.Empty).IndexOf("Quaternion.AngleAxis", StringComparison.OrdinalIgnoreCase) < 0)
            throw new InvalidOperationException(HingesPath + " must state its angles in the sense of Unity's " +
                "Quaternion.AngleAxis; its 'handedness' text says: '" + file.handedness + "'.");
        if (string.IsNullOrWhiteSpace(file.space))
            throw new InvalidOperationException(HingesPath + " does not name its coordinate space.");

        var byName = new Dictionary<string, HingePart>(StringComparer.Ordinal);
        foreach (HingePart part in file.parts)
        {
            if (string.IsNullOrEmpty(part.name) || byName.ContainsKey(part.name))
                throw new InvalidOperationException(HingesPath + " has an unnamed or repeated part '" + part.name + "'.");
            byName.Add(part.name, part);
            if (Array.IndexOf(Groups, part.group) < 0 || Array.IndexOf(Roles, part.role) < 0)
                throw new InvalidOperationException("Hinge part " + part.name + " has unknown group/role '" +
                    part.group + "/" + part.role + "'.");
            if (part.hingeOrigin == null || part.hingeOrigin.Length != 3 || part.hingeAxis == null ||
                part.hingeAxis.Length != 3 ||
                new Vector3(part.hingeAxis[0], part.hingeAxis[1], part.hingeAxis[2]).sqrMagnitude < 0.25f)
                throw new InvalidOperationException("Hinge part " + part.name + " has no usable origin or axis.");
            if (part.fitErrorMm > MaxFitErrorMm && Array.IndexOf(AcceptedTranslationLoss, part.name) < 0)
                throw new InvalidOperationException("Hinge part " + part.name + " moves " +
                    part.fitErrorMm.ToString("F2") + " mm away from a single-axis rotation (limit " + MaxFitErrorMm +
                    " mm). LandingGear, BayDoor and Canopy only rotate a transform about one axis, so this part " +
                    "needs a corrected hinge or a model change.");
        }
        foreach (HingePart part in file.parts)
            if (!string.IsNullOrEmpty(part.parent) && !byName.ContainsKey(part.parent))
                throw new InvalidOperationException("Hinge part " + part.name + " names an unlisted parent '" + part.parent + "'.");

        // The second-pass suspension: every gear has exactly one unsprung part, its suspension entry
        // and one torque-link IK joint. Anything missing means this is not the approved model's file.
        var suspension = new Dictionary<string, SuspensionSpec>(StringComparer.Ordinal);
        var ikJoints = new Dictionary<string, IkJointSpec>(StringComparer.Ordinal);
        foreach (string side in GearSides)
        {
            string label = HingesPath + " " + side + " gear: ";
            SuspensionSpec spec = file.suspension == null ? null
                : side == "Nose" ? file.suspension.Nose : side == "Left" ? file.suspension.Left : file.suspension.Right;
            IkJointSpec[] joints = (file.ikJoints ?? new IkJointSpec[0])
                .Where(joint => joint != null && joint.gear == side).ToArray();
            HingePart[] unsprung = file.parts.Where(part => part.IsGear && part.Side == side && part.role == "unsprung").ToArray();
            if (spec == null || joints.Length != 1 || unsprung.Length != 1)
                throw new InvalidOperationException(label + "needs one 'unsprung' part, a suspension entry and one " +
                    "ikJoints entry; this is not the hinge file of " + F117ContractValidator.ActiveModel.FileName + ".");
            if (!IsVector(spec.unsprungOriginUnity) || !IsVector(spec.unsprungUpUnity) ||
                !IsVector(spec.wheelCentreUnity) || !IsVector(spec.castPointLocalOffsetUnity) ||
                spec.wheels == null || spec.wheels.Length != 1 || spec.effectiveRadiusForAssemblerPlane <= 0.1f)
                throw new InvalidOperationException(label + "suspension entry is incomplete.");
            if (spec.unsprung != unsprung[0].name ||
                Vector3.Distance(spec.Origin, unsprung[0].Origin) > OriginToleranceMetres ||
                Vector3.Angle(spec.Up, unsprung[0].Axis) > AxisToleranceDegrees)
                throw new InvalidOperationException(label + "suspension.unsprung does not match its part entry " +
                    unsprung[0].name + ".");
            if (!byName.TryGetValue(spec.wheels[0], out HingePart wheel) || wheel.role != "wheel" ||
                Vector3.Distance(wheel.Origin, spec.WheelCentre) > OriginToleranceMetres)
                throw new InvalidOperationException(label + "wheel " + spec.wheels[0] + " is not a wheel part at the wheel centre.");
            // The game's contact plane must be the assembler's (GroundSpawnHeight, contact checks).
            if (Mathf.Abs(spec.assemblerContactPlaneY - F117AircraftAssembler.GearContactPlaneY) > 0.0001f ||
                Mathf.Abs(spec.Origin.y - spec.effectiveRadiusForAssemblerPlane - F117AircraftAssembler.GearContactPlaneY) > OriginToleranceMetres)
                throw new InvalidOperationException(label + "effectiveRadiusForAssemblerPlane does not put the wheel " +
                    "bottom on the assembler contact plane " + F117AircraftAssembler.GearContactPlaneY + ".");
            IkJointSpec joint = joints[0];
            if (!byName.TryGetValue(joint.hinge1 ?? string.Empty, out HingePart hinge1) ||
                !byName.TryGetValue(joint.hinge2 ?? string.Empty, out HingePart hinge2) ||
                string.IsNullOrEmpty(joint.elbow) || joint.elbowParent != spec.unsprung ||
                hinge2.parent != spec.unsprung || hinge1.parent == spec.unsprung ||
                !IsVector(joint.kneeUnity) || !IsVector(joint.elbowRightUnity) ||
                joint.a <= 0f || joint.b <= 0f || joint.restDistance <= 0f ||
                joint.a + joint.b <= joint.restDistance)
                throw new InvalidOperationException(label + "ikJoints entry is incomplete or not a sprung/unsprung " +
                    "link pair under " + spec.unsprung + ".");
            suspension[side] = spec;
            ikJoints[side] = joint;
        }
        return new HingeSet
        {
            Parts = ParentsFirst(file.parts, byName), ByName = byName, Suspension = suspension, IkJoints = ikJoints
        };
    }

    private static HingePart[] ParentsFirst(HingePart[] parts, Dictionary<string, HingePart> byName)
    {
        int Depth(HingePart part)
        {
            int depth = 0;
            for (HingePart current = part; !string.IsNullOrEmpty(current.parent); current = byName[current.parent])
                if (++depth > parts.Length)
                    throw new InvalidOperationException("Hinge part " + part.name + " is in a parent cycle.");
            return depth;
        }
        return parts.OrderBy(Depth).ThenBy(part => part.name, StringComparer.Ordinal).ToArray();
    }

    // Which stock mechanism drives a part, from the file and the local axis the node has along
    // its hinge line (0 = X, 1 = Y, 2 = Z). Returns the reason when no stock mechanism fits.
    private static string Classify(HingeSet hinges, HingePart part, int axis, out Binding binding)
    {
        string Needs(Binding kind, int needed, bool endsValid, string ends, out Binding result)
        {
            result = kind;
            if (axis != needed)
                return part.name + " is driven as " + kind + ", which turns local " + "XYZ"[needed] +
                       ", but its hinge line is local " + "XYZ"[axis];
            return endsValid ? null : part.name + " is driven as " + kind + " and needs " + ends;
        }

        binding = Binding.Rigid;
        if (part.role == "steering")
            return part.name + " has role 'steering', which this build does not use: the nose steers its " +
                   "unsprung node (LandingGear.cs:728)";
        // The game moves it along local Y (suspension, LandingGear.cs:665/710) and turns it about
        // local Y (nose steering, :728); it has no fold angle of its own.
        if (part.role == "unsprung")
            return Needs(Binding.Unsprung, 1, part.IsGear && part.ClosedIsZero && part.OpenIsZero,
                "a gear group and no fold angle", out binding);
        if (part.group == "control")
            return Needs(Binding.ControlSurface, 0, true, null, out binding);
        if (part.IsGear && part.role == "wheel")
            return Needs(Binding.Wheel, 0, true, null, out binding);
        if (part.ClosedIsZero && part.OpenIsZero)
            return null;
        if (part.IsGear)
        {
            if (part.role == "leg")
                return Needs(Binding.GearLeg, 0, part.OpenIsZero, "openAngle 0 (zero pose is gear down)", out binding);
            if (part.role == "door" && part.ClosedIsZero)
                return Needs(Binding.GearDoor, 0, true, null, out binding);
            if (!part.OpenIsZero)
                return part.name + " has neither end of its travel at the zero pose";
            if (axis == 1)
            {
                HingePart parent = string.IsNullOrEmpty(part.parent) ? null : hinges.ByName[part.parent];
                bool onLeg = parent != null && parent.role == "leg" && parent.group == part.group;
                return Needs(Binding.StrutTwist, 1, onLeg, "the gear leg as its parent", out binding);
            }
            // Braces, and doors that are open exactly while the leg is down.
            return Needs(Binding.FoldPart, 0, true, null, out binding);
        }
        if (part.IsBay)
            return Needs(Binding.BayDoor, 2, part.ClosedIsZero, "closedAngle 0 (BayDoor closes to identity)", out binding);
        if (part.group == "chute")
            return Needs(Binding.ChuteDoor, 2, part.ClosedIsZero, "closedAngle 0 (BayDoor closes to identity)", out binding);
        if (part.group == "canopy")
            return Needs(Binding.Canopy, 0, part.ClosedIsZero, "closedAngle 0 (CanopyHinge closes to identity)", out binding);
        return part.name + " moves but belongs to no stock-driven group";
    }

    // The import proof and the classification. Every node under root must be at its zero angle.
    private static List<Bound> Resolve(GameObject root, HingeSet hinges, List<string> problems)
    {
        var bound = new List<Bound>();
        Vector3[] axes = { Vector3.right, Vector3.up, Vector3.forward };
        foreach (HingePart part in hinges.Parts)
        {
            Transform node = FindDeep(root.transform, part.name);
            if (node == null)
            {
                problems.Add("the aircraft has no node '" + part.name + "'");
                continue;
            }
            float offset = Vector3.Distance(root.transform.InverseTransformPoint(node.position), part.Origin);
            if (offset > OriginToleranceMetres)
                problems.Add(part.name + " sits " + (offset * 1000f).ToString("F2") +
                             " mm from its measured hinge origin (limit 1 mm)");
            int best = 0;
            float bestAngle = float.MaxValue;
            for (int index = 0; index < axes.Length; index++)
            {
                float angle = Vector3.Angle(
                    root.transform.InverseTransformDirection(node.TransformDirection(axes[index])), part.Axis);
                if (angle >= bestAngle)
                    continue;
                best = index;
                bestAngle = angle;
            }
            if (bestAngle > AxisToleranceDegrees)
                problems.Add(part.name + " has no local axis along its measured hinge axis; the nearest is local " +
                             "XYZ"[best] + ", " + bestAngle.ToString("F3") + " degrees off (limit 0.1)");
            // The unsprung node too: rest pose = zero compression, identity under its _Mount (the game
            // writes its localEulerAngles absolutely when steering, LandingGear.cs:728).
            if ((part.IsAbsolutelyDriven || part.role == "unsprung") &&
                Quaternion.Angle(node.localRotation, Quaternion.identity) > AxisToleranceDegrees)
                problems.Add(part.name + " is not at identity local rotation at its zero angle");
            string reason = Classify(hinges, part, best, out Binding binding);
            if (reason != null)
            {
                problems.Add(reason);
                continue;
            }
            bound.Add(new Bound { Part = part, Node = node, Binding = binding });
        }
        return bound;
    }

    // Runs after the assembler, on the freshly imported model (every node at its zero angle).
    internal static string Apply(GameObject root)
    {
        HingeSet hinges = Load();
        int stripped = StripBakedPoses(root);
        var problems = new List<string>();
        List<Bound> bound = Resolve(root, hinges, problems);
        if (problems.Count > 0)
            throw new InvalidOperationException("The imported model does not match " + HingesPath + ":\n  " +
                                                string.Join("\n  ", problems));

        // Within tolerance is not enough for the nodes the game drives with absolute angles:
        // LandingGear.cs:273-275 reads gearHinge.localEulerAngles as the base angle and
        // LandingGear.cs:624 breaks the gear on ground contact when localEulerAngles.x > 10, so a
        // stored 359.9999 would break it. Snap them to exact identity before anything is bound
        // (the GearDoor binding then writes the open pose of the sequenced doors).
        foreach (Bound item in bound)
            if (item.Part.IsAbsolutelyDriven || item.Binding == Binding.Unsprung)
                item.Node.localRotation = Quaternion.identity;

        Component manager = FindComponent(root, "WeaponManager");
        Component canopy = FindComponent(root, "Canopy");
        if (manager == null || canopy == null)
            throw new InvalidOperationException("The F-117 has no WeaponManager or Canopy for hinge binding.");
        foreach (Component gear in FindComponents(root, "LandingGear"))
        {
            SerializedObject data = new SerializedObject(gear);
            Size(data, "movingParts", 0);
            Require(data, "gearDoors").arraySize = 0;
            Size(data, "joints", 0);
            // The wheel nodes replace the assembler's audio proxy in the spin list.
            if (bound.Any(item => item.Binding == Binding.Wheel && GearName(item.Part) == gear.name))
                Size(data, "wheels", 0);
            data.ApplyModifiedPropertiesWithoutUndo();
        }
        foreach (Bound item in bound)
            Bind(root, hinges, manager, canopy, item);
        CopyBayDoorsToExtendedStations(manager);
        int audio = ConfigureBayAudio(manager);

        string Count(Binding kind) => bound.Count(item => item.Binding == kind).ToString();
        return hinges.Parts.Length + " hinge nodes match the measurement: " + Count(Binding.GearLeg) + " legs, " +
               Count(Binding.Unsprung) + " sliders with torque-link IK, " +
               Count(Binding.StrutTwist) + " strut twist, " + Count(Binding.Wheel) + " wheels, " +
               Count(Binding.FoldPart) + " fold parts, " + Count(Binding.GearDoor) + " gear doors, " +
               Count(Binding.BayDoor) + " bay doors and links, " + Count(Binding.ChuteDoor) + " chute doors, " +
               Count(Binding.Canopy) + " canopy, " + Count(Binding.ControlSurface) + " control surfaces, " +
               Count(Binding.Rigid) + " rigid; " + audio + " bay audio sources; " + stripped +
               " baked pose transforms removed";
    }

    internal static int StripBakedPoses(GameObject root)
    {
        Transform[] baked = root.GetComponentsInChildren<Transform>(true)
            .Where(transform => transform != root.transform && BakedPoseName.IsMatch(transform.name) &&
                                transform.GetComponent<Renderer>() == null)
            .ToArray();
        int removed = 0;
        foreach (Transform transform in baked)
        {
            if (transform == null)
                continue;
            if (transform.GetComponentsInChildren<Renderer>(true).Length > 0)
                throw new InvalidOperationException("Baked pose transform " + transform.name +
                    " still carries geometry; the model is not the hinged model.");
            UnityEngine.Object.DestroyImmediate(transform.gameObject, true);
            removed++;
        }
        return removed;
    }

    private static string GearName(HingePart part)
    {
        return "F117_Gear_" + part.Side + "_Sprung";
    }

    private static Component Gear(GameObject root, HingePart part)
    {
        Component gear = FindComponents(root, "LandingGear").SingleOrDefault(item => item.name == GearName(part));
        if (gear == null)
            throw new InvalidOperationException("No LandingGear named " + GearName(part) + " for " + part.name + ".");
        return gear;
    }

    private static SerializedProperty BayDoorList(Component manager, HingePart part)
    {
        SerializedProperty sets = Require(new SerializedObject(manager), "hardpointSets");
        for (int set = 0; set < sets.arraySize; set++)
        {
            SerializedProperty entry = sets.GetArrayElementAtIndex(set);
            // The normal bay set only; the extended set gets a copy of its list afterwards.
            if (Require(entry, "name").stringValue == part.Side + " Weapon Bay")
                return Require(Require(entry, "hardpoints").GetArrayElementAtIndex(0), "bayDoors");
        }
        throw new InvalidOperationException("No " + part.Side + " weapon bay hardpoint for " + part.name + ".");
    }

    // Each extended set (F117Jammer.ExtendedIndex) fires through its bay: its hardpoint opens the
    // bay's full door list (main door, rods, actuators) in the same order, so the first door and
    // its audio are the bay's own.
    private static void CopyBayDoorsToExtendedStations(Component manager)
    {
        SerializedObject data = new SerializedObject(manager);
        SerializedProperty sets = Require(data, "hardpointSets");
        for (int bay = 0; bay < 2; bay++)
        {
            SerializedProperty extended = Require(sets.GetArrayElementAtIndex(F117Jammer.ExtendedIndex(bay)), "hardpoints");
            if (extended.arraySize != 1)
                throw new InvalidOperationException("The F-117 extended bay set " + F117Jammer.ExtendedIndex(bay) +
                    " needs exactly one hardpoint.");
            SerializedProperty source = Require(Require(sets.GetArrayElementAtIndex(bay), "hardpoints").GetArrayElementAtIndex(0), "bayDoors");
            SerializedProperty target = Require(extended.GetArrayElementAtIndex(0), "bayDoors");
            target.arraySize = source.arraySize;
            for (int door = 0; door < source.arraySize; door++)
                target.GetArrayElementAtIndex(door).objectReferenceValue = source.GetArrayElementAtIndex(door).objectReferenceValue;
        }
        data.ApplyModifiedPropertiesWithoutUndo();
    }

    private static void Bind(GameObject root, HingeSet hinges, Component manager, Component canopy, Bound item)
    {
        HingePart part = item.Part;
        Transform node = item.Node;
        switch (item.Binding)
        {
            case Binding.Rigid:
                return;
            case Binding.Unsprung:
                BindSuspensionNode(root, hinges, part, node);
                return;
            case Binding.ControlSurface:
            {
                string problem = ControlSurfaceProblem(root, part, node);
                if (problem != null)
                    throw new InvalidOperationException(problem + ".");
                return;
            }
            case Binding.GearLeg:
            {
                SerializedObject data = new SerializedObject(Gear(root, part));
                if (Require(data, "gearHinge").objectReferenceValue != node)
                    throw new InvalidOperationException(GearName(part) + ".gearHinge is not the model node " + part.name + ".");
                Set(data, "foldDegrees", part.closedAngle);
                Set(data, "hingeFoldMotion", Vector3.zero);
                data.ApplyModifiedPropertiesWithoutUndo();
                return;
            }
            case Binding.StrutTwist:
            {
                // LandingGear writes localEuler (0, fold * strutRotation, 0) to this transform.
                SerializedObject data = new SerializedObject(Gear(root, part));
                Set(data, "strutRotationTransform", node);
                Set(data, "strutRotation", part.closedAngle);
                data.ApplyModifiedPropertiesWithoutUndo();
                return;
            }
            case Binding.Wheel:
            {
                SerializedObject data = new SerializedObject(Gear(root, part));
                SerializedProperty wheels = Require(data, "wheels");
                wheels.arraySize++;
                wheels.GetArrayElementAtIndex(wheels.arraySize - 1).objectReferenceValue = node;
                data.ApplyModifiedPropertiesWithoutUndo();
                return;
            }
            case Binding.FoldPart:
            {
                SerializedObject data = new SerializedObject(Gear(root, part));
                SerializedProperty moving = Require(data, "movingParts");
                moving.arraySize++;
                SerializedProperty entry = moving.GetArrayElementAtIndex(moving.arraySize - 1);
                Set(entry, "transform", node);
                Require(entry, "target").objectReferenceValue = null;
                Set(entry, "foldAngles", new Vector3(part.closedAngle, 0f, 0f));
                data.ApplyModifiedPropertiesWithoutUndo();
                return;
            }
            case Binding.GearDoor:
            {
                SerializedObject data = new SerializedObject(Gear(root, part));
                SerializedProperty doors = Require(data, "gearDoors");
                doors.arraySize++;
                SerializedProperty entry = doors.GetArrayElementAtIndex(doors.arraySize - 1);
                Set(entry, "transform", node);
                // LandingGear resets a closed door to zero angles, so closed has to be identity.
                Set(entry, "closedAngle", Vector3.zero);
                Set(entry, "openAngle", new Vector3(part.openAngle, 0f, 0f));
                data.ApplyModifiedPropertiesWithoutUndo();
                // The prefab is the gear-down aircraft: its sequenced doors are open.
                node.localEulerAngles = new Vector3(part.openAngle, 0f, 0f);
                return;
            }
            case Binding.BayDoor:
            {
                Component door = BayDoorOn(node, part);
                SerializedProperty doors = BayDoorList(manager, part);
                bool listed = Enumerable.Range(0, doors.arraySize)
                    .Any(index => doors.GetArrayElementAtIndex(index).objectReferenceValue == door);
                if (!listed)
                {
                    doors.arraySize++;
                    doors.GetArrayElementAtIndex(doors.arraySize - 1).objectReferenceValue = door;
                    doors.serializedObject.ApplyModifiedPropertiesWithoutUndo();
                }
                return;
            }
            case Binding.ChuteDoor:
            {
                // The game has no drag-chute component. A BayDoor that no hardpoint lists does the
                // door motion; the plugin's chute logic only has to call OpenDoor on it.
                SerializedObject chuteDoor = new SerializedObject(BayDoorOn(node, part));
                Set(chuteDoor, "openSpeed", ChuteDoorOpenSpeed);
                Set(chuteDoor, "closeSpeed", ChuteDoorCloseSpeed);
                chuteDoor.ApplyModifiedPropertiesWithoutUndo();
                return;
            }
            case Binding.Canopy:
            {
                SerializedObject data = new SerializedObject(canopy);
                SerializedProperty entries = Require(data, "canopyHinges");
                int index = -1;
                for (int candidate = 0; candidate < entries.arraySize && index < 0; candidate++)
                    if (Require(entries.GetArrayElementAtIndex(candidate), "transform").objectReferenceValue == node)
                        index = candidate;
                if (index < 0)
                {
                    index = entries.arraySize;
                    entries.arraySize++;
                    Set(entries.GetArrayElementAtIndex(index), "transform", node);
                }
                Set(entries.GetArrayElementAtIndex(index), "hingeAngle", part.openAngle);
                data.ApplyModifiedPropertiesWithoutUndo();
                return;
            }
            default:
                throw new InvalidOperationException("No binding for " + part.name + ".");
        }
    }

    // ---- Suspension (added in the second model pass; hinges3.json) ---------------------------------
    // Per gear the model has F117_Gear_<G>_Slider (role "unsprung", identity under its _Mount at zero
    // compression, local Y along the oleo), the torque links _TorqueUpper (sprung side) and
    // _TorqueLower (child of the Slider), and the empty _TorqueElbow at the knee (child of the
    // Slider). LandingGear drives them as follows (decompiled LandingGear.cs):
    //   563  probe: castPoint.position down castPoint.up * suspensionTravel
    //   600  compression c = suspensionTravel - hit distance (>= 0)
    //   624  the gear breaks when c > maxCompression
    //   665  on the ground: unsprung.position = bumpStop.position - bumpStop.up * (travel - c - wheelRadius)
    //   710  in the air:    unsprung.position = bumpStop.position - unsprung.up * (travel - wheelRadius)
    //   713  IKJoint.Update (LookAt of both links at the solved knee) whenever c changed
    //   728  nose steering: unsprung.localEulerAngles = (0, steeringAngle, 0)
    // With bumpStop = Slider origin + up * (travel - wheelRadius) and the Slider's rest rotation, the
    // Slider sits exactly at its authored origin in the air and at origin + up * c on the ground.
    // IK SAFETY MARGIN: at the authored (fully extended) pose the links are short of a straight line
    // by a + b - restDistance = 35.0 mm (nose), 16.8 mm (left), 16.9 mm (right). If the Slider ever
    // sat lower than its authored origin by more than that, IKJoint.Update would take the square root
    // of a negative number and the links would vanish (NaN). The bumpStop formula above never puts it
    // below its origin (c >= 0), which SuspensionProblems checks on the built frames.

    internal sealed class SuspensionFrames
    {
        internal Transform Unsprung;
        internal GameObject BumpStop;
        internal Transform CastPoint;
        internal Transform Axle;
        internal float WheelRadius;
    }

    // Called by F117AircraftAssembler.ConfigureGear for each leg. The frames hang on the sprung
    // LandingGear object (bumpStop, castPoint) and on the model's own Slider (axle).
    //
    // wheelRadius: of the two candidates in hinges3.json (shippedWheelRadius 0.293 / 0.427, the
    // drawn tyre; effectiveRadiusForAssemblerPlane 0.279 / 0.414), the build uses the second,
    // computed exactly as Slider origin height - GearContactPlaneY. It is the one that puts the
    // game's tyre bottom (unsprung - up * wheelRadius) and the end of the ground probe on the
    // assembler's contact plane at rest, so GroundSpawnHeight, the 35.38 mm spawn preload and the
    // static load split stay as validated. Cost: the drawn tyre reaches 14.0 mm (nose) / 14.7 mm
    // (mains) below the contact (it reads as tyre squash), and the wheels spin 5.0 % / 3.5 % fast.
    internal static SuspensionFrames CreateSuspensionFrames(HingeSet hinges, string side, Transform aircraftRoot,
        Transform sprung, float suspensionTravel)
    {
        SuspensionSpec spec = hinges.Suspension[side];
        Transform slider = FindDeep(aircraftRoot, spec.unsprung);
        Transform wheel = FindDeep(aircraftRoot, spec.wheels[0]);
        if (slider == null || wheel == null)
            throw new InvalidOperationException("The model has no " + spec.unsprung + " or " + spec.wheels[0] + ".");
        float wheelRadius = aircraftRoot.InverseTransformPoint(slider.position).y - F117AircraftAssembler.GearContactPlaneY;
        if (Mathf.Abs(wheelRadius - spec.effectiveRadiusForAssemblerPlane) > OriginToleranceMetres)
            throw new InvalidOperationException(spec.unsprung + " gives wheel radius " + wheelRadius.ToString("F6") +
                ", not the measured " + spec.effectiveRadiusForAssemblerPlane.ToString("F6") + ".");

        GameObject bumpStop = new GameObject("BumpStop");
        bumpStop.transform.SetParent(sprung, false);
        bumpStop.transform.SetPositionAndRotation(slider.position + slider.up * (suspensionTravel - wheelRadius),
            slider.rotation);
        Transform castPoint = new GameObject("CastPoint").transform;
        castPoint.SetParent(bumpStop.transform, false);
        castPoint.localPosition = spec.CastPointOffset;
        castPoint.localRotation = Quaternion.identity;
        // Not the wheel node: the wheel spins about its X (LandingGear.cs:561) and the axle frame
        // must stay aircraft-forward for the slip and steering terms (608, 648-656).
        Transform axle = new GameObject("Axle").transform;
        axle.SetParent(slider, false);
        axle.position = wheel.position;
        axle.localRotation = Quaternion.identity;
        return new SuspensionFrames
        {
            Unsprung = slider, BumpStop = bumpStop, CastPoint = castPoint, Axle = axle, WheelRadius = wheelRadius
        };
    }

    // Binding.Unsprung, run by Apply after the import proof: the Slider becomes LandingGear.unsprung,
    // the mains drop their strut twist (null transform = the Slider itself, angle 0; the nose keeps
    // F117_Gear_Nose_Strut and -180 from its StrutTwist binding), and the torque links become the
    // gear's one IKJoint. Then the frames the assembler built are checked against the file.
    internal static void BindSuspensionNode(GameObject root, HingeSet hinges, HingePart part, Transform node)
    {
        IkJointSpec joint = hinges.IkJoints[part.Side];
        Component gear = Gear(root, part);
        SerializedObject data = new SerializedObject(gear);
        Set(data, "unsprung", node.gameObject);
        if (part.Side != "Nose")
        {
            Require(data, "strutRotationTransform").objectReferenceValue = null;
            Set(data, "strutRotation", 0f);
        }
        SerializedProperty joints = Require(data, "joints");
        joints.arraySize = 1;
        SerializedProperty entry = joints.GetArrayElementAtIndex(0);
        foreach (KeyValuePair<string, string> field in new Dictionary<string, string>
                 {
                     { "hinge1", joint.hinge1 }, { "hinge2", joint.hinge2 }, { "elbow", joint.elbow }
                 })
        {
            Transform target = FindDeep(root.transform, field.Value);
            if (target == null)
                throw new InvalidOperationException("The model has no torque-link node " + field.Value + ".");
            Require(entry, field.Key).objectReferenceValue = target;
        }
        data.ApplyModifiedPropertiesWithoutUndo();
        List<string> problems = SuspensionProblems(root, hinges, part, node, data);
        if (problems.Count > 0)
            throw new InvalidOperationException(part.name + ": " + string.Join("; ", problems) + ".");
    }

    // Everything the suspension needs, measured on the prefab at rest (Slider at its zero pose).
    private static List<string> SuspensionProblems(GameObject root, HingeSet hinges, HingePart part, Transform node,
        SerializedObject gear)
    {
        var problems = new List<string>();
        SuspensionSpec spec = hinges.Suspension[part.Side];
        IkJointSpec joint = hinges.IkJoints[part.Side];
        Transform aircraft = root.transform;
        Vector3 Local(Transform transform) => aircraft.InverseTransformPoint(transform.position);
        float Mm(Vector3 a, Vector3 b) => Vector3.Distance(a, b) * 1000f;

        if (Require(gear, "unsprung").objectReferenceValue != node.gameObject)
            problems.Add("is not LandingGear.unsprung of " + gear.targetObject.name);
        if (node.parent == null || node.parent.name != spec.unsprungMount)
            problems.Add("is not directly under its static mount " + spec.unsprungMount);
        if (part.Side != "Nose" &&
            (Require(gear, "strutRotationTransform").objectReferenceValue != null ||
             Mathf.Abs(Require(gear, "strutRotation").floatValue) > AngleToleranceDegrees))
            problems.Add("main gear must have no strut twist (strutRotationTransform null, strutRotation 0)");

        float travel = Require(gear, "suspensionTravel").floatValue;
        float maxCompression = Require(gear, "maxCompression").floatValue;
        float wheelRadius = Require(gear, "wheelRadius").floatValue;
        Vector3 origin = Local(node);
        Vector3 up = aircraft.InverseTransformDirection(node.up);
        if (Mathf.Abs(wheelRadius - (origin.y - F117AircraftAssembler.GearContactPlaneY)) > 0.0001f ||
            Mathf.Abs(wheelRadius - spec.effectiveRadiusForAssemblerPlane) > OriginToleranceMetres)
            problems.Add("wheelRadius " + wheelRadius.ToString("F6") + " is not Slider height above the contact plane (" +
                         spec.effectiveRadiusForAssemblerPlane.ToString("F6") + ")");
        if (maxCompression <= 0f || maxCompression >= travel)
            problems.Add("maxCompression " + maxCompression + " is not inside the probe travel " + travel);

        GameObject bumpStop = Require(gear, "bumpStop").objectReferenceValue as GameObject;
        if (bumpStop == null || bumpStop.transform.parent != (gear.targetObject as Component)?.transform)
            problems.Add("bumpStop is not a child of the sprung LandingGear object");
        else
        {
            Vector3 expected = origin + up * (travel - wheelRadius);
            if (Mm(Local(bumpStop.transform), expected) > OriginToleranceMetres * 1000f)
                problems.Add("bumpStop is " + Mm(Local(bumpStop.transform), expected).ToString("F2") +
                             " mm from Slider origin + up * (travel - wheelRadius)");
            if (Quaternion.Angle(bumpStop.transform.rotation, node.rotation) > AxisToleranceDegrees)
                problems.Add("bumpStop rotation differs from the Slider rest rotation");
            // Air pose (710) and ground pose at c = 0 (665) both put the Slider back on its origin;
            // c >= 0 only raises it, so it never drops below its origin (the IK margin above).
            Vector3 airPose = Local(bumpStop.transform) - up * (travel - wheelRadius);
            if (Mm(airPose, origin) > OriginToleranceMetres * 1000f)
                problems.Add("in the air the Slider would sit " + Mm(airPose, origin).ToString("F2") + " mm off its origin");
        }
        Transform castPoint = Require(gear, "castPoint").objectReferenceValue as Transform;
        if (castPoint == null || bumpStop == null || castPoint.parent != bumpStop.transform ||
            Vector3.Distance(castPoint.localPosition, spec.CastPointOffset) > OriginToleranceMetres ||
            Quaternion.Angle(castPoint.localRotation, Quaternion.identity) > AxisToleranceDegrees)
            problems.Add("castPoint is not the child of bumpStop at castPointLocalOffsetUnity with identity rotation");
        Transform axle = Require(gear, "axle").objectReferenceValue as Transform;
        Transform wheel = FindDeep(aircraft, spec.wheels[0]);
        if (axle == null || axle.parent != node || wheel == null ||
            Vector3.Distance(axle.position, wheel.position) > OriginToleranceMetres ||
            Quaternion.Angle(axle.localRotation, Quaternion.identity) > AxisToleranceDegrees)
            problems.Add("axle is not a child of the Slider at the wheel centre with identity local rotation");

        SerializedProperty joints = Require(gear, "joints");
        Transform hinge1 = null, hinge2 = null, elbow = null;
        if (joints.arraySize == 1)
        {
            SerializedProperty entry = joints.GetArrayElementAtIndex(0);
            hinge1 = Require(entry, "hinge1").objectReferenceValue as Transform;
            hinge2 = Require(entry, "hinge2").objectReferenceValue as Transform;
            elbow = Require(entry, "elbow").objectReferenceValue as Transform;
        }
        if (hinge1 == null || hinge2 == null || elbow == null || hinge1.name != joint.hinge1 ||
            hinge2.name != joint.hinge2 || elbow.name != joint.elbow)
        {
            problems.Add("LandingGear.joints is not the one IKJoint " + joint.hinge1 + " / " + joint.hinge2 + " / " + joint.elbow);
            return problems;
        }
        if (!elbow.IsChildOf(node) || elbow == node)
            problems.Add(joint.elbow + " does not ride on " + spec.unsprung);
        if (hinge2.IsChildOf(node) == false || hinge1.IsChildOf(node))
            problems.Add(joint.hinge2 + " must ride on " + spec.unsprung + " and " + joint.hinge1 + " must not");
        if (Mm(Local(elbow), joint.Knee) > OriginToleranceMetres * 1000f)
            problems.Add(joint.elbow + " is " + Mm(Local(elbow), joint.Knee).ToString("F2") + " mm from the measured knee");
        if (Vector3.Angle(aircraft.InverseTransformDirection(elbow.right), joint.ElbowRight) > AxisToleranceDegrees)
            problems.Add(joint.elbow + " local X is not the measured knee-side axis");
        float a = Vector3.Distance(hinge1.position, elbow.position);
        float b = Vector3.Distance(hinge2.position, elbow.position);
        float rest = Vector3.Distance(hinge1.position, hinge2.position);
        if (Mathf.Abs(a - joint.a) > OriginToleranceMetres || Mathf.Abs(b - joint.b) > OriginToleranceMetres ||
            Mathf.Abs(rest - joint.restDistance) > OriginToleranceMetres)
            problems.Add("torque-link lengths differ from the file by more than 1 mm");
        // IKJoint.Update at rest must reproduce the authored pose: same knee, and both links already
        // looking at it with up along hinge2 -> hinge1, or they snap at the first compression change.
        float margin = a + b - rest;
        if (margin < 0.005f)
            problems.Add("links extend to within " + (margin * 1000f).ToString("F1") + " mm of a straight line at rest");
        else
        {
            float along = (b * b - a * a - rest * rest) / (-2f * rest);
            float height = Mathf.Sqrt(a * a - along * along);
            Vector3 v2 = (hinge1.position - hinge2.position).normalized;
            Vector3 knee = Vector3.Lerp(hinge1.position, hinge2.position, along / rest) +
                           Vector3.Cross(v2, -elbow.right) * height;
            if (Vector3.Distance(knee, elbow.position) * 1000f > OriginToleranceMetres * 1000f)
                problems.Add("IKJoint solves the knee " + (Vector3.Distance(knee, elbow.position) * 1000f).ToString("F2") +
                             " mm from " + joint.elbow);
            foreach (Transform link in new[] { hinge1, hinge2 })
                if (Quaternion.Angle(link.rotation, Quaternion.LookRotation(knee - link.position, v2)) > AxisToleranceDegrees)
                    problems.Add(link.name + " rest rotation is not LookRotation(knee, hinge2 -> hinge1)");
        }
        // Fully compressed to maxCompression the links must still close (distance > |a - b|).
        if (rest - maxCompression <= Mathf.Abs(a - b) + 0.01f)
            problems.Add("torque links fold flat before maxCompression " + maxCompression);
        return problems;
    }

    private static Component BayDoorOn(Transform node, HingePart part)
    {
        Type doorType = FindRuntimeType("BayDoor");
        Component door = node.GetComponent(doorType);
        bool added = door == null;
        if (added)
            door = node.gameObject.AddComponent(doorType);
        SerializedObject data = new SerializedObject(door);
        // BayDoor writes localEuler.z = openAmount * hingeAngle.
        Set(data, "hingeAngle", part.openAngle);
        Set(data, "openSpeed", DoorOpenSpeed);
        Set(data, "closeSpeed", DoorCloseSpeed);
        if (added)
        {
            Require(data, "doorAudioSource").objectReferenceValue = null;
            Require(data, "openStartSound").objectReferenceValue = null;
            Require(data, "closeStartSound").objectReferenceValue = null;
        }
        data.ApplyModifiedPropertiesWithoutUndo();
        return door;
    }

    // The control node carries the AeroPart; the game turns a servo child of it about the servo's
    // local X (ControlSurface keeps the servo's resting rotation and adds the deflection). The servo
    // axis must lie along the measured hinge line. For the rudders the assembler pins the servo X
    // to the published 0.7.0 axes, which are -hingeAxis (left) and +hingeAxis (right), so the test
    // is "parallel", not "equal". Returns null when correct.
    private static string ControlSurfaceProblem(GameObject root, HingePart part, Transform node)
    {
        Component surface = FindComponents(root, "ControlSurface").FirstOrDefault(item => item.transform == node);
        if (surface == null)
            return part.name + " has no ControlSurface";
        GameObject mesh = Require(new SerializedObject(surface), "visibleMesh").objectReferenceValue as GameObject;
        if (mesh == null || mesh.transform == node || !mesh.transform.IsChildOf(node))
            return part.name + " has no servo child as ControlSurface.visibleMesh";
        Vector3 servoAxis = root.transform.InverseTransformDirection(mesh.transform.right);
        float off = Mathf.Min(Vector3.Angle(servoAxis, part.Axis), Vector3.Angle(-servoAxis, part.Axis));
        if (off > AxisToleranceDegrees)
            return part.name + " servo turns about a local X " + off.ToString("F3") +
                   " degrees off its measured hinge line (limit 0.1)";
        return null;
    }

    // One audio source per bay on its first door, with the stock source settings and mixer group.
    // The extended sets list the same doors as the bays: their hardpoints reuse the source
    // this loop already put on that door instead of adding a second one.
    private static int ConfigureBayAudio(Component manager)
    {
        Component stockDoor = FindComponents(F117StockBase.Scaffold(), "BayDoor").FirstOrDefault(door =>
            new SerializedObject(door).FindProperty("doorAudioSource")?.objectReferenceValue != null);
        if (stockDoor == null)
            throw new InvalidOperationException("The stock scaffold has no bay door with an audio source.");
        AudioSource stockSource =
            (AudioSource)new SerializedObject(stockDoor).FindProperty("doorAudioSource").objectReferenceValue;
        AudioClip open = (AudioClip)F117Blueprinter.GameAsset(BayOpenClip, "AudioClip");
        AudioClip close = (AudioClip)F117Blueprinter.GameAsset(BayCloseClip, "AudioClip");

        int sources = 0;
        var made = new Dictionary<GameObject, AudioSource>();
        SerializedProperty sets = Require(new SerializedObject(manager), "hardpointSets");
        for (int set = 0; set < sets.arraySize; set++)
        {
            SerializedProperty hardpoints = Require(sets.GetArrayElementAtIndex(set), "hardpoints");
            for (int index = 0; index < hardpoints.arraySize; index++)
            {
                SerializedProperty doors = Require(hardpoints.GetArrayElementAtIndex(index), "bayDoors");
                AudioSource source = null;
                for (int door = 0; door < doors.arraySize; door++)
                {
                    Component bayDoor = doors.GetArrayElementAtIndex(door).objectReferenceValue as Component;
                    if (bayDoor == null)
                        throw new InvalidOperationException("An F-117 hardpoint lists a missing bay door.");
                    if (source == null && made.TryGetValue(bayDoor.gameObject, out AudioSource existing))
                        source = existing;
                    if (source == null)
                    {
                        source = bayDoor.gameObject.AddComponent<AudioSource>();
                        made[bayDoor.gameObject] = source;
                        EditorUtility.CopySerialized(stockSource, source);
                        source.clip = null;
                        source.playOnAwake = false;
                        source.loop = false;
                        sources++;
                    }
                    SerializedObject data = new SerializedObject(bayDoor);
                    // Only the first door of a bay plays; BayDoor skips the sound without a source.
                    Set(data, "doorAudioSource", door == 0 ? source : null);
                    Set(data, "openStartSound", open);
                    Set(data, "closeStartSound", close);
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
            }
        }
        return sources;
    }

    // Poses every landing-gear door at its closed angle, for work that needs the clean-flight
    // underside. Returns what RestorePose needs.
    internal static Dictionary<Transform, Quaternion> PoseGearDoorsClosed(Transform root)
    {
        var saved = new Dictionary<Transform, Quaternion>();
        foreach (HingePart part in Load().Parts.Where(item => item.IsGear && item.role == "door"))
        {
            Transform node = FindDeep(root, part.name);
            if (node == null)
                throw new InvalidOperationException("The aircraft has no gear door node '" + part.name + "'.");
            saved[node] = node.localRotation;
            node.localRotation = Quaternion.Euler(part.closedAngle, 0f, 0f);
        }
        return saved;
    }

    internal static void RestorePose(Dictionary<Transform, Quaternion> saved)
    {
        foreach (KeyValuePair<Transform, Quaternion> entry in saved)
            if (entry.Key != null)
                entry.Key.localRotation = entry.Value;
    }

    // Build-time proof on the finished prefab: the import still matches the measurement, every
    // hinge node is driven by its stock component with the measured angle, and nothing else is.
    internal static IEnumerable<string> Problems(GameObject prefab)
    {
        var problems = new List<string>();
        HingeSet hinges;
        try
        {
            hinges = Load();
        }
        catch (Exception exception)
        {
            problems.Add(exception.Message);
            return problems;
        }

        GameObject probe = UnityEngine.Object.Instantiate(prefab);
        probe.hideFlags = HideFlags.HideAndDontSave;
        try
        {
            probe.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            // Bring the stored gear-down pose of every absolutely driven node back to its zero angle.
            // Control nodes, wheels and rigid parts keep their stored rotation: a control node sits
            // under its wing part, so resetting it would destroy its axis.
            foreach (HingePart part in hinges.Parts)
            {
                Transform node = FindDeep(probe.transform, part.name);
                if (node == null || !part.IsAbsolutelyDriven)
                    continue;
                Quaternion stored = part.IsSequencedGearDoor
                    ? Quaternion.Euler(part.openAngle, 0f, 0f)
                    : Quaternion.identity;
                Quaternion actual = node.localRotation;
                if (part.IsGearLeg)
                {
                    // Exact, not approximate (Quaternion == is approximate): LandingGear.cs:624.
                    if (actual.x != 0f || actual.y != 0f || actual.z != 0f || actual.w != 1f)
                        problems.Add(part.name + " (gearHinge) is not stored at exact identity local rotation; " +
                                     "LandingGear breaks the gear on ground contact when localEulerAngles.x > 10");
                }
                else if (Quaternion.Angle(actual, stored) > AxisToleranceDegrees)
                    problems.Add(part.name + " is not stored at its gear-down pose");
                node.localRotation = Quaternion.identity;
            }
            List<Bound> bound = Resolve(probe, hinges, problems);
            Audit(probe, hinges, bound, problems);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(probe);
        }

        int baked = prefab.GetComponentsInChildren<Transform>(true).Count(transform => BakedPoseName.IsMatch(transform.name));
        if (baked > 0)
            problems.Add(baked + " baked pose, link or door-track transforms remain in the prefab");
        return problems;
    }

    private static bool Same(float actual, float expected)
    {
        return Mathf.Abs(actual - expected) <= AngleToleranceDegrees;
    }

    private static bool Same(Vector3 actual, Vector3 expected)
    {
        return (actual - expected).magnitude <= AngleToleranceDegrees;
    }

    private static void Audit(GameObject root, HingeSet hinges, List<Bound> bound, List<string> problems)
    {
        Type doorType = FindRuntimeType("BayDoor");
        Component manager = FindComponent(root, "WeaponManager");
        var listedDoors = new HashSet<UnityEngine.Object>();
        if (manager != null)
        {
            SerializedProperty sets = Require(new SerializedObject(manager), "hardpointSets");
            for (int set = 0; set < sets.arraySize; set++)
            {
                SerializedProperty hardpoints = Require(sets.GetArrayElementAtIndex(set), "hardpoints");
                for (int index = 0; index < hardpoints.arraySize; index++)
                {
                    SerializedProperty doors = Require(hardpoints.GetArrayElementAtIndex(index), "bayDoors");
                    // The jammer station has no doors (F117Jammer.Problems proves it).
                    if (set == F117Jammer.StationIndex)
                        continue;
                    Component first = doors.arraySize == 0 ? null : doors.GetArrayElementAtIndex(0).objectReferenceValue as Component;
                    SerializedObject firstData = first == null ? null : new SerializedObject(first);
                    if (firstData == null || Require(firstData, "doorAudioSource").objectReferenceValue == null ||
                        Require(firstData, "openStartSound").objectReferenceValue == null ||
                        Require(firstData, "closeStartSound").objectReferenceValue == null)
                        problems.Add("weapon bay " + set + " has no door audio");
                    for (int door = 0; door < doors.arraySize; door++)
                        listedDoors.Add(doors.GetArrayElementAtIndex(door).objectReferenceValue);
                }
            }
        }

        foreach (Bound item in bound)
        {
            HingePart part = item.Part;
            Transform node = item.Node;
            string label = part.name + " (" + item.Binding + ")";
            SerializedObject gear = null;
            if (part.IsGear && item.Binding != Binding.Rigid)
            {
                Component owner = FindComponents(root, "LandingGear").SingleOrDefault(candidate => candidate.name == GearName(part));
                if (owner == null)
                {
                    problems.Add(label + " has no LandingGear named " + GearName(part));
                    continue;
                }
                gear = new SerializedObject(owner);
            }
            switch (item.Binding)
            {
                case Binding.Rigid:
                    break;
                case Binding.Unsprung:
                    problems.AddRange(SuspensionProblems(root, hinges, part, node, gear)
                        .Select(problem => label + " " + problem));
                    break;
                case Binding.ControlSurface:
                {
                    string problem = ControlSurfaceProblem(root, part, node);
                    if (problem != null)
                        problems.Add(label + ": " + problem);
                    break;
                }
                case Binding.GearLeg:
                    if (Require(gear, "gearHinge").objectReferenceValue != node ||
                        !Same(Require(gear, "foldDegrees").floatValue, part.closedAngle) ||
                        !Same(Require(gear, "hingeFoldMotion").vector3Value, Vector3.zero))
                        problems.Add(label + " is not LandingGear.gearHinge with foldDegrees " + part.closedAngle);
                    break;
                case Binding.StrutTwist:
                    if (Require(gear, "strutRotationTransform").objectReferenceValue != node ||
                        !Same(Require(gear, "strutRotation").floatValue, part.closedAngle))
                        problems.Add(label + " is not LandingGear.strutRotationTransform with strutRotation " + part.closedAngle);
                    break;
                case Binding.Wheel:
                {
                    SerializedProperty wheels = Require(gear, "wheels");
                    if (!Enumerable.Range(0, wheels.arraySize).Any(index =>
                            wheels.GetArrayElementAtIndex(index).objectReferenceValue == node))
                        problems.Add(label + " is not in LandingGear.wheels");
                    break;
                }
                case Binding.FoldPart:
                {
                    SerializedProperty moving = Require(gear, "movingParts");
                    if (!Enumerable.Range(0, moving.arraySize).Any(index =>
                        {
                            SerializedProperty entry = moving.GetArrayElementAtIndex(index);
                            return Require(entry, "transform").objectReferenceValue == node &&
                                   Require(entry, "target").objectReferenceValue == null &&
                                   Same(Require(entry, "foldAngles").vector3Value, new Vector3(part.closedAngle, 0f, 0f));
                        }))
                        problems.Add(label + " is not a LandingGear.movingParts entry with foldAngles (" + part.closedAngle + ", 0, 0)");
                    break;
                }
                case Binding.GearDoor:
                {
                    SerializedProperty doors = Require(gear, "gearDoors");
                    if (!Enumerable.Range(0, doors.arraySize).Any(index =>
                        {
                            SerializedProperty entry = doors.GetArrayElementAtIndex(index);
                            return Require(entry, "transform").objectReferenceValue == node &&
                                   Same(Require(entry, "closedAngle").vector3Value, Vector3.zero) &&
                                   Same(Require(entry, "openAngle").vector3Value, new Vector3(part.openAngle, 0f, 0f));
                        }))
                        problems.Add(label + " is not a LandingGear.gearDoors entry that opens to (" + part.openAngle + ", 0, 0)");
                    break;
                }
                case Binding.BayDoor:
                case Binding.ChuteDoor:
                {
                    Component door = node.GetComponent(doorType);
                    if (door == null || !Same(Require(new SerializedObject(door), "hingeAngle").floatValue, part.openAngle))
                        problems.Add(label + " has no BayDoor with hingeAngle " + part.openAngle);
                    else if (listedDoors.Contains(door) != (item.Binding == Binding.BayDoor))
                        problems.Add(label + (item.Binding == Binding.BayDoor
                            ? " is not opened by its weapon bay hardpoint"
                            : " is opened by a weapon bay hardpoint"));
                    else if (item.Binding == Binding.ChuteDoor)
                    {
                        SerializedObject speeds = new SerializedObject(door);
                        if (!Same(Require(speeds, "openSpeed").floatValue, ChuteDoorOpenSpeed) ||
                            !Same(Require(speeds, "closeSpeed").floatValue, ChuteDoorCloseSpeed))
                            problems.Add(label + " does not open at " + ChuteDoorOpenSpeed + " and close at " +
                                         ChuteDoorCloseSpeed + " (0.7.0 chute door speeds)");
                    }
                    break;
                }
                case Binding.Canopy:
                {
                    Component canopy = FindComponent(root, "Canopy");
                    SerializedProperty entries = canopy == null ? null : Require(new SerializedObject(canopy), "canopyHinges");
                    if (entries == null || !Enumerable.Range(0, entries.arraySize).Any(index =>
                        {
                            SerializedProperty entry = entries.GetArrayElementAtIndex(index);
                            return Require(entry, "transform").objectReferenceValue == node &&
                                   Same(Require(entry, "hingeAngle").floatValue, part.openAngle);
                        }))
                        problems.Add(label + " is not a Canopy.canopyHinges entry with hingeAngle " + part.openAngle);
                    break;
                }
            }
        }

        // Nothing but hinge nodes may be driven.
        var nodes = new HashSet<Transform>(bound.Select(item => item.Node));
        foreach (Component gear in FindComponents(root, "LandingGear"))
        {
            SerializedObject data = new SerializedObject(gear);
            if (Mathf.Abs(Require(data, "foldDegrees").floatValue) < 1f)
                problems.Add(gear.name + " has no fold angle");
            foreach (string list in new[] { "movingParts", "gearDoors" })
            {
                SerializedProperty entries = Require(data, list);
                for (int index = 0; index < entries.arraySize; index++)
                    if (!nodes.Contains(Require(entries.GetArrayElementAtIndex(index), "transform").objectReferenceValue as Transform))
                        problems.Add(gear.name + "." + list + "[" + index + "] drives something that is not a hinge node");
            }
            SerializedProperty wheels = Require(data, "wheels");
            for (int index = 0; index < wheels.arraySize; index++)
                if (!nodes.Contains(wheels.GetArrayElementAtIndex(index).objectReferenceValue as Transform))
                    problems.Add(gear.name + ".wheels[" + index + "] is not a wheel node");
        }
        foreach (Component door in root.GetComponentsInChildren(doorType, true))
            if (!nodes.Contains(door.transform))
                problems.Add("BayDoor on " + door.name + " is not on a hinge node");
    }
}
