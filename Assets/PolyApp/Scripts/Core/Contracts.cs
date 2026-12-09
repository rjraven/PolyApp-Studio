// Shared types used between the core (Director), the character, the worlds, audio and export.
// Keep these stable: every subsystem codes against them.
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace PolyApp
{
    /// <summary>Where files live.</summary>
    public static class PolyPaths
    {
        /// <summary>Bundled read-only content (characters, sample scripts, bundled music).</summary>
        public static string Content => Application.streamingAssetsPath;
        public static string Character(string key) => Path.Combine(Content, "Characters", key);

        /// <summary>User data, kept outside the project: Documents/PolyApp.</summary>
        public static string UserRoot
        {
            get
            {
                var p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PolyApp");
                Directory.CreateDirectory(p);
                return p;
            }
        }
        static string Sub(string n) { var p = Path.Combine(UserRoot, n); Directory.CreateDirectory(p); return p; }
        public static string Scripts => Sub("Scripts");
        public static string Music => Sub("Music");
        public static string Exports => Sub("Exports");
        public static string VoiceCache => Sub("VoiceCache");
        /// <summary>[history] Real photos / clips for the photo and video props (+ credits.json).</summary>
        public static string Media => Sub("Media");
    }

    /// <summary>One animation clip contribution to a character pose.</summary>
    public struct ClipLayer
    {
        public string clip;   // clip name, e.g. "idle", "mx_walk_female", "ual_sitting_idle"
        public float time;    // seconds into the clip (looping clips wrap, one-shots clamp)
        public float weight;  // 0..1, layers are blended in order (later layers blend over earlier ones)
        public ClipLayer(string clip, float time, float weight) { this.clip = clip; this.time = time; this.weight = weight; }
    }

    /// <summary>[arm rest] What a hand does when the arm layer holds it (PolyCharacter.ArmRest). Rows = combos the Director
    /// picks per line segment; [row][0] = left hand, [row][1] = right hand. Stand and Sit rows share the index.</summary>
    public static class ArmPose
    {
        public const int Free = 0, Side = 1, Lap = 2, Front = 3, Together = 4, Hip = 5, SitFront = 6, Walk = 7;
        public static readonly int[][] Stand = {
            new[] { Side, Side }, new[] { Front, Side }, new[] { Side, Front }, new[] { Front, Front },
            new[] { Together, Together }, new[] { Hip, Front }, new[] { Front, Hip }, new[] { Free, Side } };
        public static readonly int[][] Sit = {
            new[] { Lap, Lap }, new[] { SitFront, Lap }, new[] { Lap, SitFront }, new[] { SitFront, SitFront },
            new[] { SitFront, SitFront }, new[] { Lap, SitFront }, new[] { SitFront, Lap }, new[] { Lap, Lap } };
        public static int Count => Stand.Length;
    }

    /// <summary>Everything the Director decides about a character for one frame.
    /// The character turns this into bones, face and physics.</summary>
    public class CharState
    {
        public Vector3 position;          // world position of the feet (root)
        public float yawDeg;              // facing: 0 = toward +Z (the default camera), 90 = toward +X
        public readonly List<ClipLayer> layers = new List<ClipLayer>();
        public Vector3? lookAt;           // world point the head turns toward (null = straight)
        public Vector3? gazeAt;           // [eye gaze] the look's final target, for the irises (script "gaze": true)
        public float mouthOpen, chew;     // [mouth] scripted mouth (0..1) and chewing (0..1 jaw, cycles) - 0 = the face as before
        public int mouthShape;            // [mouth] 0 o, 1 ah, 2 e, 3 mm
        public string mood = "neutral";   // neutral, happy, joy, laugh, sad, cry, angry, surprised, shy, smug, wink, sleepy, thinking, love, grin, smile, pout, worried, embarrassed, excited, awkward, teasing, dizzy
        public float talk;                // 0..1 voice loudness right now (drives the mouth); 0 = not talking
        // [eye transition] the mood FaceFrames.TransDur / 2 and FaceFrames.TransDur ago, and the seconds since the body
        // animation last changed (action start / end, walk / stand / sit change; 99 = long ago) -> blink between eye changes
        public string moodHalf = "neutral", moodPrev = "neutral";
        public float animSince = 99f;
        public string handL = "relaxed";  // relaxed | open | fist
        public string handR = "relaxed";
        // [living hands] previous hand shapes + 0..1 blend toward the current ones, and how much she is speaking (0..1, soft edges)
        public string handPrevL = "relaxed", handPrevR = "relaxed";
        public float handBlendL = 1, handBlendR = 1;
        public float speaking;
        public float lookWeight = 1;      // how far the head turns to lookAt (0..1, eased in / out)
        public float nod;                 // extra head pitch (radians, + = down) for nods
        public float shake;               // extra head yaw (radians) for head shakes
        public float roll;                // [talk head] extra head tilt (radians, + = toward her left shoulder)
        public bool visible = true;
        /// <summary>[holo reveal] 0..1 how much of a hologram is built up (feet -> head) after show / before hide.</summary>
        public float reveal = 1f;
        public float armRest;             // 0..1: [arm rest] natural standing arm placement (IK, PolyCharacter.ArmRest) over the clips
        public float armSit;              // 0..1: [arm rest] same while sitting (hands on the thighs / gestures above the lap)
        public float armWalk;             // 0..1: [arm rest] walking: arms close to the body, counter-swing driven by the legs
        public int armCombo, armComboPrev; // [arm rest] ArmPose.Stand / ArmPose.Sit row: what each hand does now / before
        public float armComboBlend = 1;   // 0..1 blend from armComboPrev to armCombo
        public Vector3 armLagL, armLagR;  // [arm rest] hand lag (world metres) from the body's motion: damped spring, pure in t
        // [pose edit] script "pose" events active now, in order (Director -> PolyCharacter.ApplyPoseLayers); see Edit/PoseJoints.cs
        public readonly List<PoseWeight> poses = new List<PoseWeight>();
        public Quaternion tilt = Quaternion.identity; // [scenes] extra body rotation (zero-g), applied after the yaw, pivoting at mid-height
        // [extras] soft physics: displacement (world m) of a damped spring hanging on the body (2.2 Hz / 3.4 Hz), driven by the
        // SAMPLED hips motion over the last .9 s (Director.SoftLag) -> pure in t. Head lag / hat, tie jiggle / squash.
        public Vector3 softLag, softLag2;
        // [desk hands] seated at a desk: wrists on `deskAt` (world), forward lean (deg), weight 0..1 (PolyCharacter.DeskHands)
        public float deskW, deskLean; public Vector3 deskAt; public bool deskOne, headOnly;
        // [reach] a hand goes to a world point (grab a cup, touch something) while sitting or standing: wrist target (world), palm / fingers / elbow
        // pole directions in the character frame (x right, y up, z forward), weight 0..1, side 0 = left, 1 = right (PolyCharacter.ReachHand)
        public bool reachLocal; public float reachW, reachLean; public Vector3 reachAt, reachPalm, reachFing, reachPole; public int reachSide = 1;
        // [reach grip] opt-in ("grip": true, or "to": another cast member): the PALM (not the wrist) lands on reachAt, set back by
        // reachGap along the palm normal (the hand's thickness: touching, not inside), the palm turned to face reachPalmW (world; zero =
        // reachPalm in the character frame), fingers closed to reachCurl (0 open .. 1 fist; -1 = the hand shape as it is)
        public bool reachGrip; public float reachCurl = -1f, reachGap; public Vector3 reachPalmW;
        // [two hand reach] opt-in (script "two_hand_reach": true): the LEFT hand has its own reach track, so both hands can hold
        // something at once (before, one track served both hands and a key for the other hand pulled the first one off).
        // Same fields as above; PolyCharacter swaps them in (SwapReach) and runs the same solver.
        public bool reach2Local, reach2Grip, reach2Late; public float reach2W, reach2Lean, reach2Curl = -1f, reach2Gap;
        public Vector3 reach2At, reach2Palm, reach2Fing, reach2Pole, reach2PalmW; public int reach2Side = 0;
        // [reach prop] the target is a point on a moving prop ("prop": id): solved LAST (after pose keys, guards and the ground
        // clamp), so nothing moves the body after the hand has landed and the hand stays on the prop
        public bool reachLate;
        // [reach supinate 2026-11-25] opt-in extra forearm roll (deg) on top of the solver's limit, per reach key ("roll_max" /
        // "supinate": true = 95): the limit is measured from the T-pose bind (palm DOWN), so a palm turned UP (a tub shown on
        // the flat hand, 150-170 deg from bind, normal for a human forearm) was out of reach and the hand stayed thumb-up
        public float reachRoll, reach2Roll;
        public bool noClamp;   // [swim] no ground clamp this frame (a swimmer in a rocking sea)
        public void SwapReach()
        {
            (reachRoll, reach2Roll) = (reach2Roll, reachRoll);
            (reachLocal, reach2Local) = (reach2Local, reachLocal); (reachGrip, reach2Grip) = (reach2Grip, reachGrip); (reachLate, reach2Late) = (reach2Late, reachLate);
            (reachW, reach2W) = (reach2W, reachW); (reachLean, reach2Lean) = (reach2Lean, reachLean); (reachCurl, reach2Curl) = (reach2Curl, reachCurl); (reachGap, reach2Gap) = (reach2Gap, reachGap);
            (reachAt, reach2At) = (reach2At, reachAt); (reachPalm, reach2Palm) = (reach2Palm, reachPalm); (reachFing, reach2Fing) = (reach2Fing, reachFing);
            (reachPole, reach2Pole) = (reach2Pole, reachPole); (reachPalmW, reach2PalmW) = (reach2PalmW, reachPalmW); (reachSide, reach2Side) = (reach2Side, reachSide);
        }
        // [blush overlay] 0..1 blush laid over any mood (script {"do": "blush"}; faces with a "blush" overlay only)
        public float blush;
        // [feel] 0..1 anticipation bump just before a gesture clip starts (Director.AnticAt -> PolyCharacter.Anticipate)
        public float antic;   // headOnly: cast "calm" while seated = looks turn head / neck only; deskOne: only the right hand on the desk (watching), the left on the lap

        // [stand pose] cast "stand": "pose3" (or [{"t":0,"pose":"pose1"}, ...]) = which of the profile's standing poses (null = profile default)
        public string standPose;

        // [fluid] (Core/DirectorFluid.cs) turnLag / turnLagHead: deg the chest / the head trail the root in a turn; alive 0..1:
        // breathing + head drift; aliveShift 0..1: hips weight shift over planted feet; lookBody: where the CHEST looks (it
        // follows the head's look a beat later; null = the same point as the head)
        public float turnLag, turnLagHead, alive, aliveShift; public Vector3? lookBody;
        // stepped turn: each foot's facing vs the root (deg) and lift (m); hips sideways (m, + = her right) and down (m);
        // settle: -1..1 compress-and-recover swing after sitting down / stopping a walk
        public float stepOffL, stepOffR, stepLiftL, stepLiftR, hipX, hipDip, settle;

        // [rbx seat] seated on a seat (0..1, eased with the sit crossfade) and the height of the floor under that seat (world).
        // Only set for characters whose profile has "seat" (Roblox avatars): PolyCharacter.SeatFeet plants the feet there.
        public float seatW, seatFloorY;

        // [perform] acting layer (profile "perform": true; Core/DirectorPerform.cs -> Character/Performer.cs). perfOn = this
        // character performs (rest hands at her sides instead of the random talking-hand rows). perf[] = channels in degrees
        // (0 hips shift m, 1 hip roll, 2 spine lean, 3 chest lean, 4 spine side, 5 chest side, 6 chest twist, 7 / 8 collarbones
        // up, 9 head tilt, 10 head nod). Hands, per side (0 left, 1 right): the home it comes from / goes to, progress (below 0 =
        // anticipation, above 1 = overshoot), arc snap, hold drift (m, her frame).
        public bool perfOn;
        public readonly float[] perf = new float[13];   // + 11 lunge (m), 12 squash / stretch of the torso (-.04 .. .05)
        public readonly string[] perfFrom = { "side", "side" }, perfTo = { "side", "side" };
        public readonly float[] perfU = { 1f, 1f }, perfArc = { .7f, .7f };
        public readonly Vector3[] perfDrift = new Vector3[2];
        // the hold offset a hand had when its NEW move began (drift, her frame m; settle past its old home as a fraction of the old
        // move from perfFrom2), fading out over the new move: without it the offset vanished in one frame (a 3.3 cm pop)
        public readonly Vector3[] perfCarry = new Vector3[2];
        public readonly float[] perfCarryU = new float[2];
        public readonly string[] perfFrom2 = { "side", "side" };

        public void Clear()
        {
            seatW = 0; seatFloorY = 0;
            perfOn = false; System.Array.Clear(perf, 0, perf.Length); perfFrom[0] = perfFrom[1] = perfTo[0] = perfTo[1] = "side";
            perfU[0] = perfU[1] = 1f; perfDrift[0] = perfDrift[1] = Vector3.zero;
            perfCarry[0] = perfCarry[1] = Vector3.zero; perfCarryU[0] = perfCarryU[1] = 0f; perfFrom2[0] = perfFrom2[1] = "side";
            softLag = softLag2 = Vector3.zero; reachW = 0; reach2W = 0; reach2Grip = false; reach2Curl = -1f; reach2Gap = 0; reach2PalmW = Vector3.zero; reachLate = reach2Late = false; blush = 0; antic = 0; reachGrip = false; reachCurl = -1f; reachGap = 0; reachPalmW = Vector3.zero; deskW = 0; deskLean = 0; deskOne = false; headOnly = false; standPose = null;
            layers.Clear(); lookAt = null; mood = "neutral"; talk = 0; handL = handR = "relaxed"; handPrevL = handPrevR = "relaxed"; handBlendL = handBlendR = 1; speaking = 0; lookWeight = 1; nod = shake = roll = 0; visible = true; armRest = 0; armSit = 0; armWalk = 0; armCombo = armComboPrev = 0; armComboBlend = 1; armLagL = armLagR = Vector3.zero;
            poses.Clear(); tilt = Quaternion.identity;
            turnLag = turnLagHead = alive = aliveShift = 0; lookBody = null;
            stepOffL = stepOffR = stepLiftL = stepLiftR = hipX = hipDip = settle = 0;
        }
    }

    /// <summary>Base class for every world. A world builds itself in Build() and answers questions about named places.</summary>
    public abstract class PolyWorld : MonoBehaviour
    {
        /// <summary>Build the world. time = "day" | "sunset" | "night". quality 0 = fast preview .. 2 = high.</summary>
        public abstract void Build(string time, int quality);

        /// <summary>Named place to stand: position on the floor + a sensible facing (degrees).</summary>
        public abstract bool TryGetLandmark(string name, out Vector3 position, out float yawDeg);

        /// <summary>Seat: where the HIPS go when sitting (world), and the facing (degrees).</summary>
        public abstract bool TryGetSeat(string name, out Vector3 hipPosition, out float yawDeg);

        /// <summary>All landmark + seat names (for the UI and for script writers).</summary>
        public abstract IEnumerable<string> Names { get; }

        /// <summary>Area the cast can walk in (XZ). Walk targets are clamped inside it.</summary>
        public abstract Rect WalkArea { get; }

        /// <summary>Default camera position + look target for wide establishing shots.</summary>
        public abstract void DefaultWide(out Vector3 cameraPos, out Vector3 lookAt);

        /// <summary>Change the time of day after Build (may rebuild lights only).</summary>
        public virtual void SetTime(string time) { }

        /// <summary>Called once per rendered frame with the timeline time (for animated things like curtains / dust).</summary>
        public virtual void Tick(float t) { }

        /// <summary>Optional: called before a frame is rendered so worlds can hide things that block the camera.</summary>
        public virtual void OnCamera(Camera cam) { }

        // [scenes] the scene's "world" object from the script (set before Build; may be null)
        public Dictionary<string, object> Options;
        /// <summary>[scenes] true = a room: the camera is clamped to the walls and dodges furniture. Open worlds (space, sea) say false.</summary>
        public virtual bool IsRoom => true;
        /// <summary>[glb world] A world with its own camera limits around the subject: move p inside them and return true (false = the usual room / open-world rules).</summary>
        public virtual bool ClampCamera(ref Vector3 p, Vector3 subject) => false;
        /// <summary>[cam exact 2026-11-09] How much of the subject→camera line is clear of world geometry (1 = clear, .3 = a wall at 30 %).
        /// Used ONCE per shot (planning + a held pull-in), never per frame.</summary>
        public virtual float LosFraction(Vector3 cam, Vector3 subject) => 1f;
        /// <summary>[cam exact] true = this world has meshes that can block a shot (LosFraction is meaningful).</summary>
        public virtual bool HasCamBlockers => false;
        /// <summary>[scenes] Called when this world becomes the visible one (skybox, ambient, shader globals).</summary>
        public virtual void Activate() { }
    }

    /// <summary>Factory for worlds by preset name.</summary>
    public static class Worlds
    {
        public static readonly string[] Presets = { "dorm", "space", "sea", "egypt", "expo", "lab", "tavern", "dumont_lab", "cne_hall", "festival_hall", "edsac_room", "brookhaven_hall", "mit_kludge" };

        // [scenes] the script's world(s): one world, or a SceneWorld holding every scene's world ("scenes": [...])
        public static string KeyFor(ScriptModel m) => SceneWorld.KeyFor(m);
        public static PolyWorld CreateFor(ScriptModel m, int quality, Transform parent) => SceneWorld.CreateFor(m, quality, parent);

        public static PolyWorld Create(string preset, string time, int quality, Transform parent)
        {
            preset = (preset ?? "dorm").ToLowerInvariant();
            var go = new GameObject("World_" + preset);
            go.transform.SetParent(parent, false);
            PolyWorld w;
            switch (SceneDef.NormPreset(preset) == "dorm" ? preset : SceneDef.NormPreset(preset)) // [scenes]
            {
                case "space": w = go.AddComponent<SpaceWorld>(); break;
                case "sea": w = go.AddComponent<SeaWorld>(); break;
                case "egypt": w = go.AddComponent<EgyptWorld>(); break;
                case "expo": w = go.AddComponent<ExpoWorld>(); break;
                case "lab": w = go.AddComponent<LabWorld>(); break;
                case "tavern": w = go.AddComponent<TavernWorld>(); break;
                case "dumont_lab": case "cne_hall": case "festival_hall": case "edsac_room": case "brookhaven_hall": case "mit_kludge":
                    w = EraRooms.Add(go, SceneDef.NormPreset(preset)); break; // [rooms]
                case "dorm":
                case "dorm_room":
                case "bedroom":
                case "room":
                default:
                    w = go.AddComponent<DormWorld>();
                    break;
            }
            w.Build(time ?? "day", quality);
            return w;
        }
    }
}
