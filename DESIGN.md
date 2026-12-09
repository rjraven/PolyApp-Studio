# PolyApp (Unity) — design spec for every subsystem

> Original design spec. Its lists (folders, worlds, characters, files) are NOT complete; the code, `ENGINE NOTES.md` and
> `CLAUDE INFO/` are current and win over this file.

A NEW Unity app (not a port) that does what Polybox Studio does: a JSON scene script -> animated 3D video with
voiceover (ElevenLabs), captions, camera work, looks, and a 60 fps MP4 export. First character: Noa. First world: a
realistic dorm room. Goals: realistic lighting, good character shading, and it must stay OPTIMIZED (fast live preview).

## Platform facts (do not change)
- Unity **6000.6.7f1** (Unity 6.6), Windows laptop, **URP** (Universal Render Pipeline 17.x), Linear color space.
- The app runs inside the Unity Editor in Play mode (export uses `UnityEditor.Media.MediaEncoder`, editor-only).
  Wrap every `UnityEditor` use in `#if UNITY_EDITOR` when the file is under `Scripts/` (runtime assembly).
  Files under `Assets/PolyApp/Editor/` are editor-only automatically.
- NO third-party packages. Only: URP, ugui (uGUI `UnityEngine.UI`, legacy `Text` with the builtin font
  `Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf")`), built-in modules. No Newtonsoft, no glTFast, no TextMeshPro,
  no new Input System (use IMGUI `Event` / legacy `Input` only).
- JSON: use `PolyApp.Json.Parse(string)` (-> `Dictionary<string,object>` / `List<object>` / `double` / `string` / `bool` / `null`)
  and the helpers in `JsonExt` (`d.F("k", def)`, `d.S`, `d.B`, `d.I`, `d.O`, `d.L`, `JsonExt.Vec(obj)`, `JsonExt.Floats(obj)`).
  `Json.Write(obj)` writes JSON.
- Namespace for everything: `PolyApp`. Shared types: `Assets/PolyApp/Scripts/Core/Contracts.cs`
  (`PolyPaths`, `ClipLayer`, `CharState`, `PolyWorld`, `Worlds`). Read it first.
- Determinism: the scene at time t must be a pure function of t (so preview == export), except spring physics, which
  steps forward at a fixed 120 Hz grid and resets on backward jumps.
- Coordinates (same as Polybox): metres, Y up, the default camera looks from +Z toward -Z. `yawDeg` 0 = facing +Z
  (toward the camera), 90 = facing +X. Unity rotation for a facing = `Quaternion.Euler(0, yawDeg, 0)`.
- Performance: preview renders at 720p-class resolution into a RenderTexture; export renders 1080x1920 (9:16) or
  1920x1080 (16:9). Avoid per-frame allocations (no LINQ / new lists in Update paths), cache everything.

## Folder layout
```
Assets/PolyApp/Scripts/Core       Json.cs, Contracts.cs, ScriptModel.cs, Director.cs, PolyAppMain.cs (core / lead),
                                  CameraRig.cs + CameraShots.cs + CameraCodes.cs + CameraAuto.cs (the camera, one partial class)
Assets/PolyApp/Scripts/Character  GlbLoader.cs, PolyCharacter.cs, MotionLibrary.cs, FaceFrames.cs, SpringBones.cs
Assets/PolyApp/Scripts/Motion     AnimationsPanel.cs (Animations tab), ClipStore.cs, FbxClipConverter.cs, Mixamo.cs,
                                  MotionBricks.cs, MotionJobs.cs  (see "7. Animations")
Assets/PolyApp/Scripts/World      DormWorld.cs, MeshKit.cs, ProcTextures.cs, SpaceWorld.cs, SeaWorld.cs, SceneWorld.cs (scenes),
                                  SceneStage.cs (scene switches, tide, transitions), Props.cs (script props), WorldKit.cs
Assets/PolyApp/Scripts/Audio      Voice.cs (ElevenLabs + cache + timings), AudioMix.cs, PreviewAudio.cs
Assets/PolyApp/Scripts/Export     VideoExporter.cs
Assets/PolyApp/Scripts/Look       Looks.cs
Assets/PolyApp/Scripts/UI         OverlayUI.cs, Captions.cs
Assets/PolyApp/Editor             PolyAppSetup.cs (URP asset, renderer features, scene, color space),
                                  PolyAppMotionTools.cs (menu PolyApp/Motion/*: request file for the MCP tool polyapp_animations)
tools/motionbricks                NVIDIA MotionBricks pipeline (Python) run by the app
Assets/PolyApp/Shaders            PolyVHS.shader
Assets/StreamingAssets/Characters/noa   model.glb, faceframes.json, motions*.json, profile.json
Assets/StreamingAssets/Characters/girlbot  GIRL-BOT-1 (robot girl, from Documents/Polybox Studio/Models/girlbot), same layout
Documents/PolyApp/Characters/<key>      motions-user.json (the user's own clips), Documents/PolyApp/Animations (FBX sources)
Assets/StreamingAssets/Scripts    sample scripts (*.json)
```

## 1. Character (Scripts/Character)
`public class PolyCharacter : MonoBehaviour`
- `public static PolyCharacter Load(string key, Transform parent)` — synchronous; reads
  `PolyPaths.Character(key)/model.glb`, `profile.json`, `faceframes.json`, every `motions*.json`. Returns null + logs on error.
- `public string Key; public float Height;` (profile "height", Noa 1.86 m drawn height). The model's real height is
  measured from the mesh; the root is scaled so the character stands `Height` metres tall.
- `public bool HasClip(string name)`, `public float ClipDuration(string name)`, `public bool ClipLoops(string name)`,
  `public float ClipSpeed(string name)` = world metres per second for walk/run clips (stride x scale / dur), 0 if none.
- `public Transform Head`, `public Transform Hips`, `public Vector3 HeadWorld` (eye-level point), `public Vector3 ChestWorld`.
- `public void Apply(CharState s, float t)` — each frame: root position/yaw, blended clip layers, look-at on neck/head,
  nod/shake, hand shapes, face (mood + deterministic blink + idle glances + talk mouth), then spring physics stepped to t.
- `public void ResetPhysics()`.
- `public Renderer[] Renderers`.

## 7. Animations (Scripts/Motion, Character/MotionLibrary.cs)
Clip format (same as Polybox, all clip files of a character merged on load, first name wins): `{"fps": 30, "bones": [22
humanoid bones], "clips": {name: {"dur", "loop", "q": [[x,y,z,w per bone] per frame], "hips": [[x,y,z] per frame],
"stride", "source"}}}`; q = local rotation vs the identity rest (A-pose), glTF space; hips = offset in model metres.
- Libraries (Noa): `motions.json` (idle, sit, Mixamo walks/runs/punches/wave), `motions-mx2.json` (7 Mixamo),
  `motions-mxlib.json` (119 more Mixamo moves: every FBX in polybox-app/mixamo, converted with Polybox's mixamo2clip.py;
  names `mx_<file name>`, e.g. mx_react_cheering, mx_gesture_shrug, mx_idle_thinking, mx_dance_salsa_female,
  mx_kneel_idle, mx_fight_kick_roundhouse; pair_* = two-person moves), `motions-ual.json` (84 Quaternius UAL, CC0),
  `motions-mb.json` (15 NVIDIA MotionBricks moves: mb_idle_fold/look/stretch/shift, mb_talk_explain/point/nod/no/shrug,
  mb_sit_down, mb_stand_up, mb_double_slash, mb_dash_strike, mb_dodge_back, mb_punch_rush) + the user's
  `Documents/PolyApp/Characters/<key>/motions-user.json`. Play any of them: `{"do": "play", "who": "noa", "anim": "<clip>",
  "dur": s, "speed": x}`. MotionLibrary caches parsed files (path + write time).
- `FbxClipConverter` = C# port of mixamo2clip.py + fbxread.py (binary FBX 7.x, zlib arrays): rest-pose world delta +
  per-bone direction correction; bone name map for Mixamo (mixamorig:*), Unity humanoid, Rigify DEF-*, Unreal, VRM.
  Matches the Python output to < 1 deg. Source rest = PreRotation x default Lcl Rotation (Mixamo's = T-pose).
- `ClipStore`: user clip file read/write, unique names, `ImportFbx`, `Reload(key)` (characters re-read clips) and the
  `LibraryChanged` event (the app rebuilds the script so new names resolve).
- `Mixamo`: mixamo.com web API (same calls as Polybox's mixamo-export.js): search (no login), export on X Bot (FBX 7,
  without skin, 30 fps, optional in place), poll monitor, download the presigned FBX to Documents/PolyApp/Animations/Mixamo,
  convert, add as `mx_<name>`. Sign-in = the user's own mixamo.com session token (`localStorage.access_token`, copied
  with `copy(localStorage.access_token)` in the browser console, "Paste token" button; PlayerPrefs
  "polyapp.mixamo.token"); no password ever. 401 = token expired.
- `MotionBricks`: finds Python 3 (py -3 / python / common folders / PlayerPrefs "polyapp.python"), checks numpy, scipy,
  onnxruntime (button: pip install --user), model `%LOCALAPPDATA%/PolyApp/MotionBricks/mmm_v6_soma_fp32.onnx` (758 MB,
  button downloads it; not in Documents because that syncs to OneDrive). Generate = `python -u
  tools/motionbricks/polyapp_mb.py request.json`: key poses = segments of existing clips (clip, from, to, forward); the
  first plays as given, MotionBricks generates into each next one; options back-to-start, loop, transition length;
  sanitized (twist limits, floor fix); result added to the user's clips.
- Preview: `PolyCharacter.StartPreview(key, clip)` overrides the body clip with wall-clock time (not part of the script,
  stops by itself after 60 s); `MotionJobs` keeps the preview redrawing.
- MCP: `polyapp_animations` (server.js) writes PolyAppLogs/motion-request.json and runs menu PolyApp/Motion/Run request.

## 2. World (Scripts/World)
`public class DormWorld : PolyWorld` (see the PolyWorld contract). Realistic small dorm room, built procedurally, lit
realistically, cheap to render.
Other worlds ([scenes], see "Scenes, space, sea, props" below): `SpaceWorld` (preset "space"), `SeaWorld` ("sea" / "beach" /
"ocean"). `PolyWorld.Options` = the scene's "world" object, `IsRoom` (false = open world: no wall clamp, no furniture
blockers for the camera), `Activate()` (skybox, ambient, shader globals when the world becomes visible).
`Worlds.CreateFor(model)` builds one world, or a `SceneWorld` (one child world per scene, all at the origin; only the shown
one is active; PolyWorld queries answer for the FOCUSED scene). `SceneStage` (owned by the Director) = scene switch times,
cast per scene, props, tide, transitions; `Director.Evaluate` calls `Stage.Apply(t)` first, the camera focuses the scene of
every time it evaluates (`ShotPose` -> `Stage.Focus(t)`). `WorldKit` = shared shaders / cached textures + meshes / sky
globals. Textures: StreamingAssets/Worlds (earth_day.jpg, earth_aux.png = clouds / city lights / ocean mask, moon_albedo.jpg,
moon_normal.png), made offline by tools/worldtex/make_planets.py (hand-written continent outlines + noise, no downloads).
Shaders (Assets/PolyApp/Shaders): PolySky.hlsl (shared sky function), PolySkybox (PolyApp/Sky), PolyPlanet (Earth / Moon /
rocks / sun), PolyGlow (atmosphere + halos), PolyBulge (tidal bulge shell), PolyWater (sea), PolyRing (dust ring), PolyFlat.
All animation reads the global `_PolyT` (script time), never `_Time`, so export = preview.

## 3. Audio (Scripts/Audio)
```
public class VoiceLine { public string text, voiceId, model; public float[] samples; /*mono*/ public int sampleRate;
  public float Duration; public List<WordTiming> words; /*times relative to line start*/
  public AudioClip Clip; /*created lazily*/ public float LoudnessAt(float tLocal); /*0..1 smoothed, for lip sync*/ }
public struct WordTiming { public string word; public float start, end; }
public static class Voice {
  public static string ApiKey { get; set; }            // PlayerPrefs "polyapp.elevenlabs.key"
  public static string Model { get; set; }             // PlayerPrefs, default "eleven_multilingual_v2"
  public static bool TryGetCached(string text, string voiceId, out VoiceLine line);
  public static IEnumerator Generate(string text, string voiceId, Action<VoiceLine, string /*error*/> done);
  public static IEnumerator ListVoices(Action<List<(string id, string name)>, string> done);
  public static List<WordTiming> EstimateWords(string text); // timings without audio (~0.36 s per word)
}
public struct AudioCue { public AudioClip clip; public float[] mono; public int rate; public float start; public float volume; public bool isVoice; }
public static class AudioMix { public static float[] MixStereo(IList<AudioCue> cues, float duration, int sampleRate, float musicDuck = 0.35f); }
public class PreviewAudio : MonoBehaviour { public void SetCues(IList<AudioCue> cues); public void Sync(float t, bool playing); }
```
Background music = `MusicSystem` (port of Polybox 08b_music.js / 08bb_compose.js / 08a_orch.js, files Audio/Music*.cs):
- `ScriptModel.musicRaw` keeps the script's "music" value; `ScriptModel.ResolveTiming()` calls `MusicSystem.Bind(model)`,
  which renders the music OFFLINE on a worker thread (48 kHz stereo, debounced .3 s, cached by spec + line timing).
- Same generators as Polybox (mulberry32 seeded with hashStr(track + world.seed), same chords / voicing / melody /
  rhythms / instruments), orchestra samples from `StreamingAssets/Audio/Orchestra` (index.json + Ogg Vorbis, loaded
  with UnityWebRequestMultimedia). Web Audio pieces ported in MusicDsp.cs: AudioParam automation, Biquad, band-limited
  oscillators, StereoPanner, hall reverb (Polybox's noise IR through an FFT convolver with Chromium's normalisation),
  Chromium's DynamicsCompressor (track compressor -16 dB / ratio 3).
- Bus per piece: fade in min(1 s, dur/3), duck to 42% under every line ([start-.15, end+.25]; says +.2), fade out from
  end-1.2 s; composed tracks also pull the melody to 45% while someone talks (melody "auto") and end on a cadence chord.
- `AudioMix.MixStereo` adds `MusicSystem.TakeMix()` (renders right away if the preview render is not finished), then
  Polybox's master chain: x0.8 (OUT_VOL) + safety limiter (-2.5 dB, ratio 20, look-ahead compensated).
  `PreviewAudio` plays `MusicSystem.PreviewClip` in sync with t (gain `AudioMix.PreviewGain`).
- UI hooks: `MusicSystem.TrackIds`, `TrackTitle(id)`, `MusicFiles()`, `Status`, `Current`, `OverrideTrack`, `Level`,
  `WaitReady()` (export should yield it before mixing), `RenderPreview(id, secs, cb)`.

## 4. Export (Scripts/Export)
```
public class ExportJob { public string path; public int width, height, fps; public float duration;
  public Action<float> renderAt;   // sets the scene to time t (Director.Evaluate)
  public Camera camera;            // camera to render (its targetTexture is swapped for the export RT during export)
  public float[] audioStereo; public int audioRate; // interleaved stereo, may be null
  public Action<float, string> progress; public bool cancel; public string error; public bool done; }
public static class VideoExporter { public static IEnumerator Run(ExportJob job); }
```
H.264 MP4 via `UnityEditor.Media.MediaEncoder`, offline frame stepping (not real time), audio fed in step.

## 5. Looks + overlays (Scripts/Look, Scripts/UI, Editor, Shaders)
- `public static class Looks { public static readonly string[] Names = {"cinematic","clean","vhs","dreamy","noir"};
  public static void Apply(string name, Volume volume, float strength = 1f); }` — builds/caches a VolumeProfile
  (ACES tonemapping, bloom, color adjustments, vignette, film grain, white balance...). VHS also sets global shader
  float `_PolyVHS` (0..1) read by `PolyVHS.shader` through the URP Full Screen Pass renderer feature.
- `public class OverlayUI : MonoBehaviour { public static OverlayUI Create(Camera cam);
   public void SetCaptionGlyphs(List<CapGlyph> glyphs, List<CapBar> bars, Vector2 canvasSize); public void SetTitle(string title, string sub, float alpha);
   public void SetLabel(string text, float alpha); public void SetFade(float alpha); public void SetWatermark(string text); }`
  Canvas = ScreenSpaceCamera on the render camera so it is baked into the video.
- `public class CaptionDirector` (UI/Captions.cs, owned by `Director.CaptionPlan`): `Build(ScriptModel, Director)` plans every
  caption chunk (treatment + placement wish), `Evaluate(t, CameraRig, ICaptionCanvas, glyphs, bars)` = per-word glyphs, pure in t.
  `public struct CaptionWord { public string word; public float start, end; }` (absolute times). Chunking: word | phrase | line | off.
  OverlayUI draws the glyphs with pooled legacy `Text` words (+ Outline, glow Outline, Shadow) and `Image` bars, all with the
  `PolyApp/UIOverlay` material (UI/Default with `Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha`, so the caption
  texture holds real coverage instead of alpha squared). Face positions for placement: `CameraRig.CaptionFaces(t, ...)`
  (CameraRigCaptions.cs: smoothed camera pose + analytic eyes). See "Captions" below.
- Editor `PolyAppSetup` ([InitializeOnLoad] + menu "PolyApp/Setup Project"): Linear color space, URP asset + renderer
  (SSAO + Full Screen Pass with the VHS material) assigned to Graphics + every Quality level, scene
  `Assets/PolyApp/PolyApp.unity` with a GameObject "PolyApp" holding `PolyAppMain`, added to Build Settings and opened.

## 6. Core (lead)
`ScriptModel` parses the script, `Director.Evaluate(t)` sets every character, the camera, overlays and look for time t,
`CameraRig` frames shots, `PolyAppMain` is the app (IMGUI panel: load/paste script, play/pause/seek, generate voices,
settings, export).

## 8. Claude review (Scripts/Review — for Claude only, nothing in the app UI)
`ClaudeReview` (added to the PolyApp GameObject by `PolyAppMain.SetupReview`) answers the link endpoints `/review` and
`/posecheck` (MCP `polyapp_review`, `polyapp_pose_check`; alias: `/screenshot?review=1` or `/screenshot` while
`PolyAppLogs/review-request.json` exists → first sheet as the screenshot, rest in `PolyAppLogs/review-result.json`).
- While it runs, `PolyAppMain.Update` does not evaluate or render the preview (the user's preview keeps its last image);
  afterwards the scene is re-posed at the user's time. Refused while exporting (busy).
- Review frames follow the screenshot rule: pose (settle springs), wait ONE engine frame, pose again, render. Character
  skinned meshes get `updateWhenOffscreen` during the review (restored after) so off-screen renders always skin.
- Tiles: the shot camera into a temporary RT (real frame + captions + look), and one reused inspector camera: orthographic
  *section* views (near plane at the subject's bounding box, so furniture in front never hides the body) front / side /
  back / left / top, perspective 3q; walls, ceiling, door, window, posters switched to shadows-only and VHS off for those.
  Skeleton, floor line, face direction and issue rings are drawn on the CPU (`ReviewDraw.cs`, built-in 7x13 bitmap font).
- Checks (`ReviewProbe.cs` + `ClaudeReview.Sample`): real bone positions found by name, bind rotations from the skin
  bindposes, Polybox `10d_posecheck.js` probe points / joint limits / skin stretch, furniture = each world MeshRenderer's mesh
  box in its own space (cushions soft), room = walk area + .35 m, director state (spans, actions, look target) read by
  reflection (no Director change).

## 9. Pose + position editor (Scripts/Edit — the user's manual Edit mode, like Polybox Director mode)
`PoseEditor` (own GameObject, created at scene load; binds to PolyAppMain by reflection until PolyAppMain calls
`PoseEditor.Attach(new PoseEditor.Host{...})`) draws an IMGUI overlay on the preview (normal + full preview) and serves the
link route `/edit` (registered in `PolyLink.Routes`; MCP `polyapp_pose_edit`). Files: `PoseJoints.cs` (joint table, Polybox
Euler <-> Unity, `PoseData`), `PoseEditor.cs` (sessions, writing the script, undo), `PoseEditor.Gizmo.cs` (handles + drag
math), `PoseEditor.Gui.cs` (overlay, keys, timeline strip), `PoseEditor.Link.cs` (`/edit`), `ScriptText.cs` (tidy JSON writer).
- E = edit mode (pauses). Click a character = select (corner brackets). Dots like Polybox: P pelvis, S lower back, C chest,
  N neck, H head (swing: the dot follows the mouse), l/r elbows (swing the upper arm), L/R hands and LF/RF feet (analytic
  2-bone IK, elbow/knee bend by themselves, feet keep their angle; I = IK off -> bend elbow/knee only), LK/RK knees.
  Alt = twist (hand/foot: bend the wrist/ankle). Selected dot: guide arrows (1 cm steps, + / - farther/nearer for hands/feet;
  hold = repeat), keyboard arrows / PgUp / PgDn too, wheel on a hand = nearer/farther. Ground gizmo: shadow disc + body drag =
  move on the floor, red X / blue Z arrows = axis move, white ring / yellow facing dot = turn (snaps to 15 deg); snaps to
  landmarks, seats and other characters within 12 cm and aligns x/z within 3 cm (dashed guides + label; Alt = no snap).
  Drag speed slider (default .35 = slow, PlayerPrefs polyapp.edit.sens), Shift = 4x finer, Ctrl = 3x coarser.
  Mirror (M), Reset part (Del), Reset pose, Undo/Redo (Ctrl+Z / Ctrl+Y, script snapshots + unsaved-drag steps), Apply
  (Enter; auto-apply on mouse-up by default), Save (Ctrl+S, writes the script file).
- Session = one character at one time: an existing `"manual": true` pose event at that moment (or the "line" event of the
  line under the playhead) is picked up: its joints become the draft and the Director leaves it out (`ExcludePoseOrder`).
  The draft (`PolyCharacter.Draft`, absolute joint locals + root) is shown on top of everything; dropped when time changes,
  on play, export (busy) or leaving edit mode. Never part of playback/export.
- Writing: add layer -> offset = draft * inverse(PolyCharacter.PoseBase) (locals before the draft, after clips, arm rest and
  other script poses); replace -> absolute value. `"t"` = `ScriptModel.ToScriptTime(T)` (voice timing undone).
  Position with span next_action/change: t < .3 s and never moved -> cast "at"/"facing"; standing after a walk -> that walk's
  "to"/"facing" (walk "facing" is new); else "at"/"facing" on the pose event. Sitting: position edits refused.
- Timeline strip (bottom of the preview): narration lines, one row per cast member with its pose spans (teal = add, orange =
  replace, violet = position only; tag line / •moment / →act / ∞ / t). Click = select + jump there; drag the start / end /
  body to retime (moving the end makes it a "dur" span); ✕ or Del removes it; click empty = scrub.
- Pose layer in the Director/character: `Director.BuildPoseSpans` resolves every pose event to [t0, t1] (see Script format),
  `EvalTrack` adds `PoseWeight`s to `CharState.poses` (weight = smooth ramp in over blend before t0, out over blend before
  t1), `PolyCharacter.ApplyPoseLayers` applies them after the clips, arm rest and look-at, before the hands (add: Slerp(id,
  offset, w) * local, so a head offset rides on top of the living look-at; replace: Slerp(local, target, w)).
  Position part: a slide `Stand` span (`from` -> `p0` over blend), slides back at the end of a limited span unless she moved.

## Script format (subset of Polybox, compatible)
```json
{ "title": "...", "format": "9:16", "duration": 30,
  "world": {"preset": "dorm", "time": "day"}, "filter": "cinematic", "captions": {"style": "phrase", "theme": "clean", "variety": 0.35},
  "cast": [{"id": "noa", "type": "noa", "at": [0, 0.5], "facing": 0, "voice": "<elevenlabs voice id>"}],
  "timeline": [
    {"t": 0, "do": "camera", "shot": "wide"},
    {"t": 1, "do": "walk", "who": "noa", "to": "desk"},
    {"t": 4, "do": "action", "who": "noa", "name": "sit", "on": "desk_chair"},
    {"t": 5, "do": "mood", "who": "noa", "mood": "happy"},
    {"t": 6, "do": "camera", "shot": "closeup", "target": "noa", "move": 0.8}
  ],
  "narration": [{"t": 1.2, "text": "Welcome to my dorm room!", "face": true}],
  "music": "chamber" }
```
Cast types: `"noa"` (default) and `"girlbot"` (GIRL-BOT-1, the robot girl; aliases from her profile.json: robot, robot_girl,
robot girl, robotgirl, girl-bot, android ...). `PolyAppMain.CharKey` matches a type against the folder names in
StreamingAssets/Characters and every profile's `"aliases"` (case / spaces / - / _ ignored); unknown types play as Noa.
Per-character profile values: height, armRest, physics, fistBoost, `"clipsFrom": ["noa"]` (also load that character's
bundled clips for names it lacks — only for rigs with the same identity-rest humanoid bones).
Manual poses (Polybox "pose" syntax, written by the Edit mode, Claude may write them too):
`{"t": 3.2, "do": "pose", "who": "noa", "joints": {"rSh": [x, y, z], "rEl": [..]}, "add": true, "until": "line", "blend": .25,
"hand": "fist" | {"l", "r"}, "at": [x, z], "facing": deg, "manual": true}`. Joints: hips spine chest neck head lSh rSh lEl rEl
lWr rWr lHip rHip lKnee rKnee lAnk rAnk (or Unity bone names under "bones"); radians, three.js XYZ Euler in glTF axes
(x = forward/back, y = twist, z = sideways). Without "add" the value is the joint's local rotation (Polybox: shoulders from
arms-down, 0 = natural rest); with "add": true it is an offset on top of the running animation (idle keeps breathing).
until: "moment" (+ "hold" s) | "line" (the line playing at t) | "next_action" (next walk/turn/sit/stand/action/clip/nod, or
the end of the running action) | "change" or nothing (held until the next held pose of that character, else to the end) |
"action" (Polybox: exactly the action starting at t, "peak") | a script time | "dur": s. Blend in before t, out before the end.
Music (Polybox syntax): `"music": "chamber"` | `{"track": "chamber", "vol": .45, "intensity": 0-1, "tempo": .75-1.3,
"key": -6..6, "melody": "auto|on|off", "ending": "cadence|fade", "build": true}` | `{"file": "song.mp3", "vol": .4,
"loop": true}` (Documents/PolyApp/Music or bundled) | `"none"` | a list `[{"t": 0, "track": ...}, {"t": 12, "file": ...}]`
(crossfaded changes). Default vol .5. Unknown track names fall back to synthwave (Polybox aliases work: quartet, bach,
chopin, vivaldi, comedy, cinematic, horror, ...).

## Scenes, space, sea, props ([scenes] [props] — World/SceneWorld.cs, SceneStage.cs, Props.cs, SpaceWorld.cs, SeaWorld.cs)
**Scenes** = several worlds in one script. The first scene is where the video starts; a timeline event switches:
```json
"scenes": [
  {"id": "dorm",  "world": {"preset": "dorm", "time": "day"}},
  {"id": "space", "world": {"preset": "space"}, "cast": {"noa": {"at": [-0.5, 0], "facing": 10}, "bot": {"at": [0.7, -0.2]}}},
  {"id": "beach", "world": {"preset": "sea", "time": "night", "tide": -1}, "camera": {"shot": "wide", "target": "noa"}}
],
"timeline": [ {"t": 4, "do": "scene", "to": "space", "transition": "flash"} ]
```
- transition: `cut` (default) | `fade` (dip to black, "dur" .7) | `white` (dip to white) | `flash` (white flash) | `whip`
  (fast camera whip, the world changes mid-swing). Polybox style also works: `"t": 12` on a scene entry starts it at 12 s
  (+ `"transition"`, `"filter"` = that scene's look).
- Cast: `"scene": "space"` | `["dorm", "space"]` | `"all"`; WITHOUT "scene" a cast member is in every scene. Entering a scene
  she stands at the scene's `"cast": {id: {"at": [x, z] | place, "facing": deg}}` (or the event's `"place": {...}`), else at
  her cast "at". Nobody walks across worlds; sitting ends.
- Each switch gets a camera cut by itself (scene "camera" object, else a medium shot on the first cast member there;
  no cast -> the world's default wide) unless the script has a camera / shot event within .35 s after the switch.
- Coordinates are per world (every world is at the origin). Open worlds (space, sea): no wall clamp, no furniture dodging.

**Space** (`"preset": "space"`): black sky, starfield + Milky Way, hard sun from the front-right, earthshine from below, cool
rim light. A floating metal platform (radius 2.2 m, top at y = 0; `"platform": false` = none, then she floats wherever
"at": [x, y, z] puts her). Places: center, front, left, right, back, edge. The world adds the props `earth` (64 m, at
[20, -14, -105], real continents, clouds, city lights on the night side, ocean glint, atmosphere) and `moon` (17 m, at
[-30, 15, -150], craters + maria, faces the Earth) unless the script makes its own props with those ids or says
`"earth": false` / `"moon": false`. Options: `"bulge": 0..1` (tidal bulge from the start), `"lon": deg` (longitude facing
the camera, default -20 = Atlantic / Africa / Europe), `"stars": 0..2`, `"sun": [x, y, z]` (direction to the sun).
**Zero-g (floating)**: in a space scene every cast member FLOATS by default (SceneStage.FloatsAt / Lift / FloatState):
~.5 m above the platform with a slow few-cm bob, the body slowly pitching / rolling (5-15 deg) and drifting in yaw, knees
bent, legs loose, arms drifting away from the body (additive pose layer on the idle, no hanging-arm IK, no talking-idle
layer). A walk becomes a slow eased glide to the target (~.55 m/s, keeps facing; "dur" works). All seeded by the cast id,
pure in t. `"float": false` on the scene's "world" = everybody stands on the platform; on a cast entry = that one stands
(`"float": true` on a cast entry = floats in every scene). Implemented with `CharState.tilt` (PolyCharacter pivots it
at mid-body) + `RootAt` lift; the pose check reports "feet float above the floor" there (expected).
Avoid mx_anime_flying_idle / ual_swim_idle in space: their hips travel / sink.

**Sea / beach** (`"preset": "sea"`, `"time": "day" | "sunset" | "night"`): sand beach (flat where the cast stands, z -1..6),
the sea behind them (-Z) with Gerstner swells, shore foam, sky reflections, sun / moon glitter path; night = big Moon over
the sea + stars. Places: center, front, beach, left, right, rocks, dunes, shore (= water's edge); seat "rock".
Options: `"tide": -1..1` (start level), `"moon": true|false`, `"moon_size": deg` (default 2.6), `"waves": 0..2`.
**Tide**: `{"t": 6, "do": "tide", "level": 1, "dur": 5}` — water rises (+1 = up to ~1.7 m from her feet) / falls (-1 = ~10 m
out) over dur (eased).

**Props** (any scene): top-level `"props": [{...}]` (exist from the start) or `{"t", "do": "prop", ...}` (appear at t with a
small pop; `"pop": false` = none):
`{"do": "prop", "id": "moon2", "type": "moon", "at": [x, y, z] | place | prop id, "size": diameter_m, "scale": 1,
"color": "#ffd2a8" | name | [r, g, b], "scene": id | [ids] | "all" (default: the scene at t), "hidden": false}`
- types: `moon` (default 4 m), `earth` (10), `sun` (12, glowing), `mars` (5), `asteroid` (2, tumbling), `debris_ring`
  ("size" = diameter 20, "tilt" deg, "speed" deg/s, "rocks" count), `moon_fragments` ("pieces"), `arrow` ("to": [x,y,z] | prop
  id | place, "length" m (default: up to the target's surface), "size" = thickness; glows in "color"), `label_card`
  ("text", "size" = text height m (.32), "color" = card, "text_color"; faces the camera; "at": a prop id = floats above it,
  "offset": [x, y, z]). Aliases: planet + "kind", rock, ring, fragments, label / card / text.
- `{"do": "move", "item": id, "to": [x,y,z] | [x,z] | place | prop id, "dur": 2, "ease": "inout|in|out|linear"}` (`"by": [dx,dy,dz]`)
- `{"do": "scale", "item": id, "to": 2.5, "dur": 1.5}` ("to" = multiplier of its size; grow / shrink alone = x1.5 / x.5)
- `{"do": "orbit", "item": "moon", "around": "earth" | [x,y,z], "degrees": 360, "dur": 6, "radius"?, "from"? deg, "tilt"? deg}`
  (without radius / from it continues from where it is, at its own height; + degrees = counter-clockwise seen from above)
- `{"do": "show" | "hide", "item": id}`
- `{"do": "explode", "item": "moon", "dur": 6, "around"?: "earth", "ring": true, "pieces": 42, "flash": true, "shake": true}`:
  the moon bursts (fireball, white flash, camera shake), ~42 pieces fly out and spread along its orbit around the Earth
  (default: the Earth prop of that scene) while a dust ring forms over "dur". Ids made: `<id>_fragments`, `<id>_ring`.
- `{"do": "bulge", "amount": 0..1, "dur": 1.5, "on": "earth", "toward": "moon"}` — see-through water shell on the Earth,
  stretched toward / away from the Moon (follows it while it orbits); 0 = gone. Several moons: "toward" picks one.
- Targets: camera `"target": "moon"` frames the prop by its size (closeup / medium / wide work, "zoom" > 1 = wider);
  `{"do": "look", "who": "noa", "at": "moon"}`; walk "to" a prop id walks toward it (clamped to the walk area).
- **Camera in space / at the sea**: the automatic camera gives every narration line its own shot unless a camera event
  starts inside the line (from .6 s before its start) or a timed camera ("dur") covers its start — so put a planet shot
  AT the line's time, e.g. `{"t": 9, "do": "camera", "pos": [20, 6, 50], "look": [20, 12, -110], "fov": 44, "dur": 6.8}`
  (Earth below, Moon above it in 9:16), or `"camera": {"auto": false}`. Space scale: Earth radius 32 m at [20, -14, -105];
  a free camera ~150 m away with fov 40-50 frames Earth + one moon; fov 60-70 from ~200 m frames a whole ring.
- Lighting note: the character shader (Forward+) takes the main directional light + ambient only; extra directional fills
  do not reach characters, so the sea at night lights faces with a bright moonlit ambient.
- Planets are lit by the world's sun (`_PolySunDir` / `_PolyLightCol`; in the dorm: its brightest directional light).

## Captions (UI/Captions.cs)
A clean base caption by default (phrase chunks of <= 5 words, highlighted current word, *emphasis* in the accent colour,
~22 % from the bottom, centred a bit left of middle in 9:16 so the right rail stays free). Some lines get a TREATMENT, used
like an editor would: rhythm + intent, never random noise.
- **Library** (`"anim"`): pop (words pop in on their spoken time, overshoot), slide (chunk slides in from a side), type
  (typewriter letters within each word), stack (one big word at a time), shake (decaying shake, keyword in hot red; angry),
  wave (words bob; happy / silly), soft (slow fade-up + soft blue glow, italic; sad / emotional / "..."), squash
  (squash-and-stretch landing), punch (punch-in from 1.7x with a slight rotation), stamp (keyword slams in big, rotated, on its
  own row), swipe (accent bar swipes behind the keyword, dark text on it), big (keyword huge in the accent colour on its own row).
- **Placement** (`"pos"`): base | top (top third) | center (centre-low) | head (beside the speaker's head at shoulder height,
  side with more room) | left / right (angled sticker; automatic stickers take the side AWAY from her face) | [x, y] (fractions
  of the frame from the top-left). Every chunk is checked against all visible faces (projected at the chunk's start / middle /
  end, so camera cuts inside it count) and the safe area (9:16: x .06-.86, y .13-.90 = free of the bottom ~12 % and the right
  rail; 16:9: 5 % / 8 % margins); if it would cover a face it falls back (other side, base, top, centre). Cached per chunk.
- **Rhythm** (pure function of the script, seeded hash of line text + mood + index): score per line from ! (1.5, "!!"/"?!" 2),
  ? (1), *emphasis* (2), ALL CAPS word (2), number (1.2), a Name mid-sentence (.6), mood (angry / surprised 2, sad 1.5, happy
  1.2), short punchy line (.8), last line (.6). chance = variety x (.3 + .5 score), + variety x .6 after 3 plain lines;
  0 right after a treated line unless score >= 2.5; calm lines (score 0) need 2+ plain lines before them. Big treatments
  (stack, punch, stamp, big, shake) never follow each other; the same anim is not repeated (x .15 weight); moved
  placements never back to back. Mood anims (shake, wave, soft) and explicit anims cover the whole line, the others only the
  chunk holding the keyword (keyword = "big" > *emphasis* > CAPS > number > word with ! > Name > longest word); keyword
  anims (stamp, swipe, big) leave chunks without the keyword plain. Default variety .35 ≈ 1 treated line in 3.
- **Mood** of a line: its own `"mood"`, else the cast mood (`mood` events) at the line start; "..." counts as sad.
  angry/mad/annoyed -> shake/punch/stamp (hot red); surprised/shocked/scared -> punch/shake/stack; sad/tired/emotional ->
  soft (cool blue); happy/excited/silly -> wave/squash/pop.
- **Timing**: entrances start .04 s before the word (soft .1 s) so they land on it; exits .12-.3 s, eased, finished before
  the next chunk (a chunk followed right away by the next one swaps in .07 s). Everything is a function of t.
- **Themes**: clean (default: white, gold #FFD84A), bold (UPPERCASE, bigger, thicker outline, yellow), soft (cream, pink
  accent, thinner outline). Same builtin font + outline + shadow system for all.
- **Script**: global `"captions": {"style": "phrase|word|line|off" or a theme, "theme": "clean|bold|soft", "variety": 0-1,
  "debug": true}` (`debug` lists the plan in the warnings); per line `"caption": false` (no caption), `"caption": "pop"`,
  `"caption": {"anim": "stamp", "pos": "auto|base|top|center|head|left|right|[x,y]", "big": "word"}` (`"style"` = `"anim"`;
  `"anim": "base"` keeps the line plain). Any explicit value forces a treatment for that line.

## Camera (port of Polybox Studio's camera: 07_frame.js, 07b_shotcodes.js, 06_compile.js)
Pure function of t. `Director.Evaluate(t)` -> `CameraRig.Evaluate(t)` first (characters then look into the lens).
- **Shots** `{"do": "camera", "shot", "target", "angle"?, "yaw"?, "zoom"?, "roll"/"dutch"?, "fov"?, "move"?, "dur"?,
  "anim"?, "transition"?, "speed"?, "drift"?, "shake"?}`. Polybox SHOTS table, same numbers (d / h / look height for a
  1.6 m body, scaled by height/1.6; vertical fov): establishing, wide, full, medium, closeup (thighs up), face (head +
  chest), low, high, top (overhead), side (profile), back, follow, chase, orbit, over_shoulder ("from": viewer id),
  two_shot ("target": [id, id]), aerial, drone, street, skyline. Aliases: half_body, 3/4 (closeup angle 35),
  dutch (closeup roll 8), overhead/top_view, low_angle, high_angle, profile, ots, pov.
  `angle` = degrees around the target from its facing (0 = in front); without it Polybox picks +-28.6 deg, the side
  toward +Z. `yaw` = absolute. `zoom` multiplies the DISTANCE (Polybox: >1 wider). Facing is read 0.5 s into the shot
  (the camera does not swing when she turns); position follows her. Every shot slowly drifts in (-1.2 %/s, max 6 s;
  `"drift": false` stops it). Default shot without "shot" = wide.
- **Moves**: `"move": s` = eased (easeInOut) move from the previous shot instead of a cut. `"transition"`: cut (default) |
  smooth (move .8) | whip (fast .32 s swing with a sideways overshoot) | zoom (old shot punches in, new one lands wide).
  `"anim": "push_in"` or `{"type", "strength": small|medium|big|number, "dur"}` over the shot: push_in, pull_out, zoom_in,
  zoom_out, pan_left/right, tilt_up/down, slide_left/right, orbit_left/right, crane_up/down (left/right as seen on screen).
- **Timed shot** `"dur"`: then the shot that was running comes back.
- **Free camera** `"pos": [x,y,z], "look": [x,y,z] | id` (+ fov, anim, look_h). **POV** `"pov": id, "behind", "side",
  "height", "look": ahead|her|left|right|up|down|id|[x,y,z], "heading", "keep_dir", "lag"` (step bob while walking).
- **Shot codes** `{"do": "shot", "code": "SQL2 - H1 PUSH", "who": [ids]}`: S/SS/SSSL/SSSR/SQL/SQR + size 1-4,
  D1 / D1-OTS / D1-F / D1-B (-R), G3/G4, X1-CROWN/BODY/HAND, C1-EYES/FACE/CHEST/FEET/HAND, C2, W1-W3, POV; mods H1-H3,
  L1-L3, LEFT/RIGHT/CENTER, DUTCH/LEVEL, FLIP, TIGHT/LOOSE; moves PUSH PULL ORBITL ORBITR CRANEUP CRANEDOWN TRACKL TRACKR
  ZOOMIN ZOOMOUT HANDHELD (+SLOW/FAST). Solved every frame by least squares on screen anchors (eyes on the thirds),
  default dutch 3 deg alternating (`"camera": {"dutch": 0}` off). Size 2 = chest-up, 3 = waist-up.
- **Lines**: `"face": true` (or a shot name) on a narration line = closeup on the speaker at angle 15 ("faceAngle"),
  then back to the running shot. `"camera": {...}` or `"shot": "low"` on a narration/say line = that line's shot.
- **Impacts**: `{"do": "shake", "amount"?: 0-3, "dur"?: .6}` (no "who") camera shake; `{"do": "bounce", "amount", "dur"}`
  damped vertical kick + roll; `{"do": "focus" | "zoom_face", "who", "dur"?: 1.4, "shot"?: "face", "zoom"?}` punch-in.
- **Life**: `"camera": {"handheld": 0-2}` (default .25) = Polybox breathing drift (sum-of-sines noise of t, scaled by
  distance). **Automatic direction** (`CameraAuto.cs`, `"camera": {"auto": false}` off): every line without its own
  camera entry gets a shot at line start - .05 s: varied recipes (closeup 3/4 left/right, face, front, low angle,
  high angle, side view, slow orbit, over-the-shoulder with 2 cast), never the same recipe or shot size twice in a row,
  sides alternate, specials (low/high/side/orbit) at most every 3rd line, push-in / slide / orbit while talking, a
  second angle (smooth .9 s move) at mid-line on lines > 3.4 s, an eased pull-back in pauses >= .9 s, dutch 4-6 deg on
  lines with ! ? or *emphasis*, a whip pan every 4th cut. Hashed from the line text -> deterministic.
  First line after >= 1 s of silence: a short medium establishing shot.
- **Room**: furniture renderers of the world are blockers; a shot whose view is blocked swings round / steps closer
  (Polybox candidate search). Walls clamp the camera (KeepInside) and the lens widens so the planned framing still fits
  (max 90 deg); stepping closer also widens the lens. `"camera": {"debug": true}` lists every shot in the app warnings.
