# MotionBricks for PolyApp

NVIDIA MotionBricks (github.com/NVlabs/motionbricks, SIGGRAPH 2026) generates natural motion between key poses.
PolyApp runs it from the Animations tab > MotionBricks (or MCP `polyapp_animations` action `mb_generate`).

- `polyapp_mb.py` — entry point the app runs: `python -u polyapp_mb.py request.json` (request format in its docstring).
  Key poses come from the character's own clips (every motions*.json, bundled + Documents/PolyApp/Characters/<key>).
- `soma.py`, `rig.py`, `lib.py` — copied from the Polybox pipeline (Documents/Polybox Studio/Assets/motionbricks) with
  three changes: model path from `MB_ONNX`, `soma_idle.json` instead of a pickle, `lib.D` filled by polyapp_mb.py.
- `soma_off.npy`, `soma_idle.json` — SOMA skeleton calibration (same values as Polybox).
- Needs Python 3 with numpy, scipy, onnxruntime (the app can pip-install them) and the 758 MB model
  `%LOCALAPPDATA%/PolyApp/MotionBricks/mmm_v6_soma_fp32.onnx` (not in Documents: it syncs to OneDrive) (the app downloads it from media.githubusercontent.com).
- Licences: model = NVIDIA Open Model Agreement (commercial use OK, generated moves can go on YouTube); code Apache-2.0.
  Do NOT use the repo's sample BVH clips (evaluation-only). Our key poses are Quaternius UAL (CC0) / the user's clips.
- Results are sanitized like the Polybox mb_ library (twist limits, floor fix) and saved to the user's clips.
