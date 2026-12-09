# PolyApp (Unity)

A Unity 6 desktop tool for making short animated explainer videos from a JSON script. Built by RJ Raven Lariosa with
AI-assisted coding (Claude). **This repository holds the code only**: character models, animations, voices, music,
worlds and other assets are not included, so the project will not run as-is.

---

A new Unity app that makes Polybox-style videos: write a JSON script, preview it live, generate the ElevenLabs
voiceover, and export a 60 fps MP4. Characters: Noa, the robot girl, Roblox characters (default girl = the MASTER GIRL).
Worlds: dorm, space, beach / ocean, Blender GLB worlds and code-built sandbox worlds (list: `/inventory`).

## Open it
1. Unity Hub → **Add project from disk** → pick this folder → open with **Unity 6000.6.7f1**.
2. First open: the **PolyApp → Setup Project** step runs by itself (URP render pipeline, lighting settings, the app
   scene). If anything looks pink or the scene is missing, run **PolyApp → Setup Project** from the menu bar.
3. Open `Assets/PolyApp/PolyApp.unity` and press **Play**. The app panel is on the right of the Game view.
   Set the Game view to *Free Aspect* (or 16:9) so the panel has room.

## Use it
- **Script tab**: pick a script, edit the JSON, Apply. Save writes to `Documents/PolyApp/Scripts`.
- **Voices tab**: paste your ElevenLabs key once, Load voices, pick Noa's voice, **Generate voiceover**.
  Lines are cached in `Documents/PolyApp/VoiceCache`, so regenerating is free.
- **Look tab**: cinematic (default), clean, vhs, dreamy, noir; caption style; full-resolution preview toggle.
- **Animations tab**: every clip Noa can play (~240: Mixamo `mx_*`, Quaternius `ual_*`, NVIDIA MotionBricks `mb_*`,
  your own) with search, ▶ preview on Noa and ⧉ copy a `play` line. **Mixamo**: click *Open mixamo.com*, sign in there,
  press F12 → Console → type `copy(localStorage.access_token)` → Enter, then *Paste token* in PolyApp (your password is
  never needed); search, **⬇ Get** downloads the move and converts it for Noa. **MotionBricks**: makes a new move between
  key poses of existing clips (needs Python 3 — the tab installs numpy/scipy/onnxruntime and downloads the 758 MB model
  with one button each). **Import**: any FBX animation (Mixamo, Blender, Unreal…), or drop FBX files into
  `Documents/PolyApp/Animations`. Your clips are saved in `Documents/PolyApp/Characters/noa/motions-user.json`.
- **Export tab**: MP4 (H.264) at 1080×1920 or 1920×1080, 60 or 30 fps → `Documents/PolyApp/Exports`.
- **Edit mode (E or ✎ Edit on the preview)** — pose and place characters by hand, like Polybox's Director mode. Click a
  character, then drag the dots: **H** head, **N** neck, **C** chest, **S** lower back, **P** pelvis, **l / r** elbows,
  **L / R** hands (they reach, the elbow bends by itself), **LK / RK** knees, **LF / RF** feet. Alt = twist / bend the wrist.
  Click a dot to get guide arrows (1 cm steps, + / − = farther / nearer; arrow keys work too). Drag her body or the dark
  disc to move her on the floor (red / blue arrows = one axis only), the white ring / yellow dot to turn her; she snaps to
  places (desk, bed, …) and lines up with them. Dragging is slow on purpose: *Drag speed* slider, Shift = finer, Ctrl =
  coarser. **Applies to**: *This moment* (just this beat, blends in and out), *This line* (the whole narration line),
  *Until next action* (until she walks / sits / does the next action), *Until changed* (until your next pose for her),
  *From – to* (your own times). *Add on top* keeps her breathing / idle alive under your pose, *Hold exactly* freezes the
  joints. *Blend* = how soft the change is. Every drag is written into the script when you let go (Auto-apply) as a normal
  `"pose"` event; the strip at the bottom shows them (drag the ends to retime, ✕ / Del removes). Mirror (M), Reset part
  (Del), Reset pose, Undo / Redo (Ctrl+Z / Ctrl+Y), Save (Ctrl+S). Esc = let go of the dot / the character.
- **Captions** look hand-edited: a clean word-by-word caption most of the time, and on some lines (punchlines, questions,
  *emphasis*, CAPS, numbers, angry / sad / happy moods) a different animation or place — pop, slide, typewriter, one big word
  at a time, shake, wave, soft glow, squash, punch-in, stamp, highlight swipe, big keyword; sometimes next to Noa's head or as
  a tilted sticker on the empty side of the frame (never over her face). Script: `"captions": {"theme": "clean|bold|soft",
  "variety": 0.35}` (0 = always plain, 1 = lots); per line `"caption": false`, `"caption": "stamp"` or
  `"caption": {"anim": "pop", "pos": "top|base|center|head|left|right|[x,y]", "big": "word"}`. Details: `DESIGN.md` > Captions.
  **Colours (user rule)**: the spoken-word highlight is YELLOW (main colour); every IMPORTANT `*word*` gets another
  colour — cyan / pink / lime / orange / violet, never the same twice in a row (angry lines red, sad blue). No
  highlighter bars or pops behind words (rejected). Mark 1-2 key words per line with
  `*...*` — that is what makes the captions creative. `"captions": {"variety": 0.65}` = livelier colour choices.
- **Space** = play / pause.
- **Claude link**: any script saved as `Documents/PolyApp/Scripts/_live.json` loads by itself within a second.
- Music (same as Polybox): `"music": "chamber"` plays a built-in track made for the whole clip (it gets quieter while
  someone talks and ends on a real final chord). Options: `{"track": "chamber", "vol": 0.45, "intensity": 0.6,
  "tempo": 1.1, "key": 2, "melody": "auto", "ending": "cadence", "build": true}`. Your own songs: put mp3/wav/ogg files in
  `Documents/PolyApp/Music` and write `{"file": "song.mp3", "vol": 0.4}`. `"none"` = no music. Music changes:
  `[{"t": 0, "track": "chamber"}, {"t": 12, "track": "wonder"}]`. Tracks: prelude, nocturne2, chamber (explainers),
  canon, waltz, pastoral, allegro, elegy, marimba, wonder, mystery, funny, sneaky, inspire, heroic · emotional, battle,
  adventure, epic, slice_of_life, tension, forest, sad, nocturne, lament · synthwave, lofi, chiptune, upbeat, chill,
  mystery_synth, funny_synth. Bundled song: noa-vhs-funk.mp3.

## Writing a script (rules for Claude)
The rules live in `0 - START HERE.md` (project root) and `CLAUDE INFO/2 - SCRIPT WRITING.md`; they win over this file.

## Script basics
See `DESIGN.md` for the format. Places in the dorm: center, front, bed, desk, window, door, wardrobe, bookshelf;
seats: desk_chair, bed. Verbs: walk, run, turn, action (wave, point, sit, stand, nod, shake, dance, think, phone,
drink, jump, punch, …), play (any clip name), mood, look, hand, hide/show, camera, title, label, fade, filter.
Camera (same as Polybox, see `DESIGN.md` > Camera): every narration line gets its own camera angle automatically
(varied half-body / face / 3/4 / low / high / side shots, push-ins, whip pans, dutch on punchlines, handheld drift).
Write `{"do": "camera", "shot": "closeup", "target": "noa", "angle": -25, "anim": "push_in"}` to choose a shot yourself;
`{"do": "shake"}`, `{"do": "bounce"}`, `{"do": "focus", "who": "noa"}` for impacts; `"camera": {"auto": false}` turns
the automatic camera off.

## Worlds, scenes and props (space, Moon, ocean)
- Worlds: `"world": {"preset": "dorm" | "space" | "sea", "time": "day" | "sunset" | "night"}`. **space** = stars, Milky Way,
  a realistic Earth (real continents, clouds, city lights) and Moon; the cast floats in zero-g above a platform
  (`"float": false` = stand). **sea** = beach + ocean with
  waves, foam and reflections; at night a big Moon over the water.
- Several worlds in one video: `"scenes": [{"id": "dorm", "world": {"preset": "dorm"}}, {"id": "space", "world": {"preset":
  "space"}}]` and `{"t": 5, "do": "scene", "to": "space", "transition": "flash"}` (cut, fade, white, flash, whip).
- Props in any scene: `{"do": "prop", "id": "moon2", "type": "moon", "at": [30, 10, -150], "size": 9}` — types moon, earth,
  sun, mars, asteroid, debris_ring, moon_fragments, arrow, label_card. Animate with move, scale, orbit, show, hide,
  `{"do": "explode", "item": "moon"}` (bursts into a debris ring), `{"do": "bulge", "amount": 0.8}` (tide bulge on the
  Earth) and, at the sea, `{"do": "tide", "level": 1, "dur": 5}`. Full syntax: `DESIGN.md` > Scenes, space, sea, props.

## Where things are
- `Assets/PolyApp/Scripts` – the app (Core, Character, World, Audio, Export, Look, UI)
- `Assets/StreamingAssets/Characters/noa` – Noa's model, face frames and animation clips
- `Assets/StreamingAssets/Characters/girlbot` – GIRL-BOT-1, the robot girl (cast `"type": "girlbot"` or `"robot"` /
  `"robot_girl"`); she also plays all of Noa's clips. Every other character has its own folder there; a cast type that
  does not exist plays as Noa (check `/inventory`).
- `Assets/StreamingAssets/Audio` – orchestra samples (VSCO 2 CE, CC0) and bundled songs for the music
- `Documents/PolyApp` – your scripts, music, voice cache and exports (kept outside the project)
