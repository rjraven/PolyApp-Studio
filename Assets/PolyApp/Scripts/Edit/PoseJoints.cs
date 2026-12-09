// Pose joints shared by the script "pose" event, the Director, the character and the pose editor.
// Joint keys and value convention are Polybox Studio's (02_chars.js JOINTS + lWr/rWr, 06_compile.js "pose"):
//   "joints": {"lSh": [x, y, z], ...} = Euler angles in RADIANS, three.js order XYZ, glTF axes, local to the bone
//   (Noa's rig has identity rest bones, so the axes are character-aligned: x = forward/back, y = twist, z = sideways).
//   Replace (Polybox default): the value IS the bone's local rotation; shoulders are written from "arms down"
//   (Polybox subtracts armRest.down = .3 rad from lSh z / adds it to rSh z), so [0,0,0] everywhere = natural arms-down rest.
//   "add": true: the value is an offset turned on top of whatever the clips play (pre-multiplied in the parent's frame).
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    public static class PoseJoints
    {
        public static readonly string[] Keys =
            { "hips", "spine", "chest", "neck", "head", "lSh", "rSh", "lEl", "rEl", "lWr", "rWr", "lHip", "rHip", "lKnee", "rKnee", "lAnk", "rAnk", "lCl", "rCl" };
        // lCl / rCl = the collarbones (LeftShoulder / RightShoulder): raise / lower / roll the shoulder; the arm rides on them
        // (PolyApp addition, appended so the Polybox joints keep their indices)
        public static readonly string[] Bones =
            { "Hips", "Spine", "Chest", "Neck", "Head", "LeftUpperArm", "RightUpperArm", "LeftLowerArm", "RightLowerArm", "LeftHand", "RightHand",
              "LeftUpperLeg", "RightUpperLeg", "LeftLowerLeg", "RightLowerLeg", "LeftFoot", "RightFoot", "LeftShoulder", "RightShoulder" };
        public static readonly string[] Labels =
            { "Pelvis", "Lower back", "Chest", "Neck", "Head", "L shoulder", "R shoulder", "L elbow", "R elbow", "L wrist", "R wrist",
              "L hip", "R hip", "L knee", "R knee", "L ankle", "R ankle", "L collarbone", "R collarbone" };
        public const int Count = 19;
        public const int Hips = 0, Spine = 1, Chest = 2, Neck = 3, Head = 4, LSh = 5, RSh = 6, LEl = 7, REl = 8, LWr = 9, RWr = 10,
            LHip = 11, RHip = 12, LKnee = 13, RKnee = 14, LAnk = 15, RAnk = 16, LCl = 17, RCl = 18;

        /// <summary>Polybox NOA_ARM_REST.down: shoulder z offset so 0 = arms hanging down (replace poses only).</summary>
        public const float ArmDown = 0.3f;

        static Dictionary<string, int> index;
        /// <summary>Joint index by Polybox key ("lSh") or Unity bone name ("LeftUpperArm"), case-insensitive. -1 if unknown.</summary>
        public static int Index(string name)
        {
            if (string.IsNullOrEmpty(name)) return -1;
            if (index == null)
            {
                index = new Dictionary<string, int>();
                for (int i = 0; i < Count; i++) { index[Keys[i].ToLowerInvariant()] = i; index[Bones[i].ToLowerInvariant()] = i; }
                index["upperchest"] = Chest; index["pelvis"] = Hips;
                index["lclav"] = LCl; index["rclav"] = RCl; index["lclavicle"] = LCl; index["rclavicle"] = RCl;
            }
            return index.TryGetValue(name.ToLowerInvariant(), out var j) ? j : -1;
        }

        public static int Mirror(int j)
        {
            if (j < LSh) return j;
            return (j - LSh) % 2 == 0 ? j + 1 : j - 1;
        }
        public static bool IsLeft(int j) => j >= LSh && (j - LSh) % 2 == 0;

        /// <summary>Mirror a local rotation left <-> right (glTF / Unity x-flip symmetry of the identity rig).</summary>
        public static Quaternion MirrorRot(Quaternion q) => new Quaternion(q.x, -q.y, -q.z, q.w);

        // ---- Polybox Euler (three.js XYZ, glTF axes) <-> Unity local rotation ----
        // glTF -> Unity (the GLB loader flips X): q_unity = (x, -y, -z, w)
        public static Quaternion FromEuler(float x, float y, float z)
        {
            // three.js 'XYZ' = Rx * Ry * Rz in glTF space; converted: Qx(x) * Qy(-y) * Qz(-z)
            return Quaternion.AngleAxis(x * Mathf.Rad2Deg, Vector3.right) * Quaternion.AngleAxis(-y * Mathf.Rad2Deg, Vector3.up) * Quaternion.AngleAxis(-z * Mathf.Rad2Deg, Vector3.forward);
        }

        public static Vector3 ToEuler(Quaternion u)
        {
            // back to glTF space, then three.js Euler.setFromRotationMatrix(order 'XYZ')
            float x = u.x, y = -u.y, z = -u.z, w = u.w;
            float m11 = 1 - 2 * (y * y + z * z), m12 = 2 * (x * y - z * w), m13 = 2 * (x * z + y * w);
            float m22 = 1 - 2 * (x * x + z * z), m23 = 2 * (y * z - x * w);
            float m32 = 2 * (y * z + x * w), m33 = 1 - 2 * (x * x + y * y);
            float ey = Mathf.Asin(Mathf.Clamp(m13, -1f, 1f)), ex, ez;
            if (Mathf.Abs(m13) < 0.9999999f) { ex = Mathf.Atan2(-m23, m33); ez = Mathf.Atan2(-m12, m11); }
            else { ex = Mathf.Atan2(m32, m22); ez = 0; }
            return new Vector3(ex, ey, ez);
        }

        /// <summary>Absolute (replace) value -> local rotation (shoulders measured from arms-down, like Polybox).</summary>
        public static Quaternion FromAbs(int j, Vector3 v)
        {
            if (j == LSh) v.z -= ArmDown; else if (j == RSh) v.z += ArmDown;
            return FromEuler(v.x, v.y, v.z);
        }
        public static Vector3 ToAbs(int j, Quaternion q)
        {
            var v = ToEuler(q);
            if (j == LSh) v.z += ArmDown; else if (j == RSh) v.z -= ArmDown;
            return v;
        }

        public static List<object> Round(Vector3 v, int digits = 3)
        {
            return new List<object> { R(v.x, digits), R(v.y, digits), R(v.z, digits) };
        }
        /// <summary>Rounded as a double (so the JSON shows 0.123, not 0.12300000339746475). -0 becomes 0.</summary>
        public static double R(float v, int digits = 2) { double d = System.Math.Round((double)v, digits); return d == 0 ? 0 : d; }
    }

    /// <summary>One pose: per joint a local rotation (absolute target, or an offset when add = true) + optional hand shapes.</summary>
    public class PoseData
    {
        public readonly Quaternion[] rot = new Quaternion[PoseJoints.Count];
        public readonly bool[] has = new bool[PoseJoints.Count];
        public bool add;
        public bool manual;   // written by the pose editor ("manual": true) — the automatic arm guards leave these arms alone
        public string handL, handR;
        public int sit = -1;   // [sit styles] "sit": "girl_1" ... = a living ground-sit style (PolyCharacter.SitApply), -1 = none
        // editor drafts only: absolute root placement
        public bool hasPos, hasYaw;
        public Vector3 pos;
        public float yaw;

        public bool AnyJoint { get { for (int i = 0; i < has.Length; i++) if (has[i]) return true; return false; } }
        public void Set(int j, Quaternion q) { rot[j] = q; has[j] = true; }
        public void Clear(int j) { has[j] = false; }
        public PoseData Clone()
        {
            var p = new PoseData { add = add, manual = manual, sit = sit, handL = handL, handR = handR, hasPos = hasPos, hasYaw = hasYaw, pos = pos, yaw = yaw };
            System.Array.Copy(rot, p.rot, rot.Length); System.Array.Copy(has, p.has, has.Length);
            return p;
        }
    }

    /// <summary>A pose and how strongly it applies right now (0..1).</summary>
    public struct PoseWeight
    {
        public PoseData data; public float w;
        public float[] wj;   // [fluid] per-joint weights (offset timing); null = w for every joint
        public PoseWeight(PoseData d, float w) { data = d; this.w = w; wj = null; }
    }
}
