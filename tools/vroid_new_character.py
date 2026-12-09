"""NEW VROID CHARACTER - one command from a VRoid .vrm to a finished PolyApp doll with the standard VRoid settings.

  python tools/vroid_new_character.py <Name.vrm in "0 - TEST FOLDER/PAINTED DOLL/vrm"> <key> ["Display Name"] [male|female]

What it does, in order (each step is the same tool the VRoid guide describes; a step that is already done is skipped):
  1. convert   generator/vroid_doll.py build_dressed  -> dolls/<key>/model.glb + profile.json + recipe.json
  2. fingers   tools/vroid-fingers/build.py           -> 30 finger bones, forearm twist joints, 11 hand shapes, grip points
  3. springs   tools/vroid-springs/build.py           -> skirt / hair / ears / tail chains (skipped when the .vrm has none)
  3b. skin     generator/vroid_skinfollow.py          -> the skin under the clothes follows the clothes (no skin through them)
  3c. seams    generator/vroid_seampad.py             -> the cut-out textures' UV gutters filled (no see-through specks on seams)
  4. clips     tools/vroid-clips/make_vr_clips.py + make_vr_poses.py -> dolls/<key>/motions-vr.json, sized to this doll
  5. settings  the standard VRoid block is written into profile.json (see VROID_SETTINGS) - every VRoid doll gets the same
Then: restart Play mode, put {"id": "x", "type": "../../../0 - TEST FOLDER/PAINTED DOLL/dolls/<key>"} in a script's cast,
and LOOK at the doll standing, walking, sitting and holding a bag before using it (VROID STUDIO guide, "Checking").
Licence: only .vrm files you may use in a monetised video (your own VRoid Studio exports)."""
import sys, os, json, struct, subprocess, shutil
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DOLLS = os.path.join(ROOT, '0 - TEST FOLDER', 'PAINTED DOLL'); GEN = os.path.join(DOLLS, 'generator'); T = os.path.join(ROOT, 'tools')
GIRLBASE = os.path.join(ROOT, 'Assets', 'StreamingAssets', 'Characters', 'girlbase', 'motions.json')
# the settings every VRoid doll uses (found on vroid_e; do not tune per doll unless a look at the doll says so)
VROID_SETTINGS = {
    "type": "roblox", "clipSet": "mx", "clipsFrom": ["girlbase"], "settingsFrom": "noa", "paintedDoll": True, "mouth": False,
    "clips": {"idle": "idle", "walk": "mx_walk_feminine", "run": "mx_run_female", "sit": "sit"},
    "seat": {"under": 0.119, "feet": True},
    "armRest": {"down": 0.3, "stop": 0.24, "forward": 0, "twist": 0, "elbow": 0, "wrist": -0.07, "wristFwd": 0},   # arms hang at the sides, not in the A-pose
    "fistBoost": 1, "faceLight": 0.85, "browsOverHair": 0.04, "chains": {"bangs": 1}, "neckDrop": 1.5, "armBody": {"chestGap": 0.025},                                                 # hand blocker gap to body / coat / skirt
    # [stand pose] USER DECISION 2026-11-23 ("why does this keep as default?"): natural standing arms for EVERY VRoid doll.
    # NOTE: the "armRest" block above is a Polybox leftover - the Unity app never reads it. This "stand" block is what
    # actually hangs the arms: straight down from the shoulder, soft 15 deg elbow, palm to the thigh, as close to the
    # body / pants as the measured body allows (gap / pads below), shoulders 4 deg lower. Checked on pinky_vroid + hime (V19).
    "stand": {"default": "relaxed", "clavDown": 4, "flex": 3, "elbow": 15, "carry": 3, "abdMin": 1, "abdMax": 30, "asym": 4,
              "palmBack": 0.15, "gap": -0.02, "padUpper": 0.0, "padElbow": -0.01, "handThick": 0.01,
              "poses": {"relaxed": {"name": "Relaxed, arms hanging at the sides"}}},
}
# [male posture] USER 2026-11-23 ("Pinky posture feels so feminine, search proper male posture"): the girlbase "idle" / "walk"
# / "run" are a WOMAN's clips (feet together, hip sway, hands in front of the thighs). A male VRoid doll gets male clips and
# a male stand (references: shoulders wider than hips -> the arm hangs AWAY from the body, armpit gap; the stance takes up
# space, feet hip-width, toes a little out; shoulders square and back, never rounded; hands BESIDE the thighs, not in
# front; no inward "pressure" of the hands / knees). Checked on pinky_vroid (V19): front / side / 3q, walk-in and talking.
MALE_CLIPS = {"idle": "mx_idle_breathing", "walk": "ual_walk", "run": "mx_run", "sit": "sit"}
# Second pass, same day (owner: "too wide / bulky, stiff like a board, he pushes his chest forward like the girl idle" ->
# wants "calm but confident: upright, chest a little open, arms relaxed close to the body"): arms close (abdMin 2, gap
# -0.01), no chest push (chestOpen 0, clavBack 1), relaxed shoulders (clavDown 3), legs 0.6 toward straight (the idle
# clip pushed the hips forward = sway-back), softer upright / head (0.45 / 0.7), more asymmetry (6). Tried as the stand
# clip: ual_idle (wide staggered fighting stance) and mx_idle_weight_shift (feet together) - mx_idle_breathing stays.
MALE_STAND = {"default": "male", "clip": "mx_idle_breathing", "clavDown": 3, "clavBack": 1, "chestOpen": 0, "upright": 0.45,
              "legs": 0.6, "flex": 1, "elbow": 10, "carry": 4, "abdMin": 2, "abdMax": 30, "asym": 6, "palmBack": 0.12,
              "wristFlex": 8, "gap": -0.01, "padUpper": 0.0, "padElbow": -0.01, "handThick": 0.01, "headLevel": 0.7,
              "poses": {"male": {"name": "Calm but confident: upright, chest not pushed out, arms relaxed close to the body, hands beside the thighs"}}}
def glb_json(p):
    f = open(p, 'rb'); f.read(12); n, _ = struct.unpack('<II', f.read(8)); return json.loads(f.read(n))
def run(*a):
    print('>', ' '.join(os.path.basename(x) if os.path.sep in x else x for x in a)); r = subprocess.run([sys.executable, *a])
    if r.returncode: sys.exit('STOPPED: the step above failed (nothing after it was done)')
def main():
    if len(sys.argv) < 3: sys.exit(__doc__)
    vrm_name, key = sys.argv[1], sys.argv[2]; name = sys.argv[3] if len(sys.argv) > 3 else key; gender = sys.argv[4] if len(sys.argv) > 4 else 'female'
    vrm = vrm_name if os.path.isabs(vrm_name) else os.path.join(DOLLS, 'vrm', vrm_name); d = os.path.join(DOLLS, 'dolls', key); model = os.path.join(d, 'model.glb')
    if not os.path.exists(vrm): sys.exit('no such .vrm: ' + vrm)
    if not os.path.exists(model):                                                   # 1 convert
        sys.path.insert(0, GEN); import vroid_doll
        vroid_doll.build_dressed(vrm, os.path.join(ROOT, 'Assets', 'StreamingAssets', 'Characters', 'girlbase'), os.path.join(DOLLS, 'dolls'), key, name)
    names = [n.get('name', '') for n in glb_json(model)['nodes']]
    tmp = model + '.tmp'
    if 'LeftIndexProximal' not in names:                                            # 2 fingers
        run(os.path.join(T, 'vroid-fingers', 'build.py'), vrm, model, tmp); shutil.move(tmp, model)
    if not any(n.startswith(('Sec_', 'Opt_')) for n in names):                      # 3 springs
        vn = [n.get('name', '') for n in glb_json(vrm)['nodes']]
        if any((n.startswith('J_Sec_') or n.startswith('J_Opt_')) and 'Bust' not in n and 'CoatSkirt' not in n for n in vn):
            run(os.path.join(T, 'vroid-springs', 'build.py'), vrm, model, tmp); shutil.move(tmp, model)
        else: print('  (this .vrm has no skirt / hair / ear chains: step 3 skipped)')
    # 3b skin follows clothes: the body skin a garment covers takes the garment's weights (VRoid weights them differently, and
    # the skin poked through the clothes when the arms moved). Always run: a second run changes nothing visible.
    run(os.path.join(GEN, 'vroid_skinfollow.py'), model, tmp); shutil.move(tmp, model)
    # 3c seam padding: the clothes' and hair's cut-out textures get their UV-island gutters filled, so no see-through specks
    # open along the seams (filtering / small mip levels sampled the transparent gutter). Always run: a second run changes nothing.
    run(os.path.join(GEN, 'vroid_seampad.py'), model, tmp); shutil.move(tmp, model)
    mv = os.path.join(d, 'motions-vr.json')                                         # 4 clips (always rebuilt: cheap, and sized to this doll)
    run(os.path.join(T, 'vroid-clips', 'make_vr_clips.py'), model, GIRLBASE, mv)
    run(os.path.join(T, 'vroid-clips', 'make_vr_poses.py'), GIRLBASE, mv, model)
    pp = os.path.join(d, 'profile.json'); p = json.load(open(pp)) if os.path.exists(pp) else {"key": key}   # 5 settings
    p.update(json.loads(json.dumps(VROID_SETTINGS))); p["key"] = key; p["name"] = name; p["gender"] = gender
    if gender == 'male': p["clips"] = dict(MALE_CLIPS); p["stand"] = json.loads(json.dumps(MALE_STAND))
    json.dump(p, open(pp, 'w'), indent=1); print('done:', d)
if __name__ == '__main__': main()
