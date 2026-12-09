# VRoid doll tools (fingers, springs, clips)

New character in one command: `python tools/vroid_new_character.py <Name.vrm> <key> "Name" male|female` (it runs everything below
and writes the standard VRoid settings into the profile). How it all works: `VROID STUDIO/01 VROID GUIDE`.

| tool | does |
|---|---|
| `vroid-fingers/build.py <vrm> <model.glb> <out.glb>` | 30 finger bones (weights from the .vrm), 3 forearm twist joints per arm, hand shapes `Hands_relaxed open fist point shake grip cup hook carry tray pinch`, grip points `<Side>Hold_<grip>`, `HoldAxis`, `HoldPalm` |
| `vroid-fingers/preview.py <vrm> <glb before fingers> Left shapes out.png` | draws the hand shapes without the app |
| `vroid-springs/build.py <vrm> <model.glb> <out.glb>` | skirt / hair / ears / tail chains as bones `Sec_...` / `Opt_...` (moved by SecChains.cs) |
| `vroid-clips/make_vr_clips.py <model.glb> <girlbase motions.json> <out>` | arm acting clips on the idle: vr_wave, vr_surprise, vr_idle_demure |
| `vroid-clips/make_vr_poses.py <girlbase motions.json> <out> [<model.glb>]` | full-body pose clips: lying, falling, flying, hit on the legs, low kick (scaled to the doll when its model.glb is given) |
| `vroid-clips/fkcheck.py <model.glb> <motions-vr.json> <clip>` | joint heights of a clip's first frame (check a pose by numbers) |
Every build tool stops if the .vrm does not match the doll. The app reads a changed clip file when Play mode starts.
