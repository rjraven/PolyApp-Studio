#!/usr/bin/env node
// PolyApp (Unity) MCP server — zero dependencies. Speaks MCP (JSON-RPC 2.0, newline-delimited) on stdio.
// Talks to: the Unity editor link (127.0.0.1:47811, always on while the project is open)
//           the running app link   (127.0.0.1:47812, while the app is in Play mode)
// and reads/writes project files directly (so code can be fixed even when Unity does not compile).
'use strict';
const fs = require('fs');
const path = require('path');
const http = require('http');
const { spawn } = require('child_process');

const PROJECT = process.env.POLYAPP_PROJECT || path.resolve(__dirname, '..', '..');
const UNITY = process.env.POLYAPP_UNITY || 'C:\\Program Files\\Unity\\Hub\\Editor\\6000.6.8f1\\Editor\\Unity.exe';
const EDITOR_PORT = 47811, APP_PORT = 47812;
const DOCS = path.join(process.env.USERPROFILE || process.env.HOME || '', 'Documents', 'PolyApp');

// ---------------------------------------------------------------- helpers
function request(port, method, p, body, timeoutMs = 20000) {
  return new Promise((resolve) => {
    const data = body == null ? null : Buffer.from(typeof body === 'string' ? body : JSON.stringify(body), 'utf8');
    const req = http.request({ host: '127.0.0.1', port, path: p, method, timeout: timeoutMs,
      headers: data ? { 'Content-Type': 'application/json', 'Content-Length': data.length } : {} }, (res) => {
      const chunks = [];
      res.on('data', (c) => chunks.push(c));
      res.on('end', () => {
        const text = Buffer.concat(chunks).toString('utf8');
        try { resolve({ ok: res.statusCode < 400, json: JSON.parse(text) }); } catch { resolve({ ok: false, json: { error: text } }); }
      });
    });
    req.on('timeout', () => { req.destroy(); resolve({ ok: false, json: { error: 'timeout' } }); });
    req.on('error', (e) => resolve({ ok: false, json: { error: e.code === 'ECONNREFUSED' ? 'not running' : e.message } }));
    if (data) req.write(data);
    req.end();
  });
}
const editor = (m, p, b, t) => request(EDITOR_PORT, m, p, b, t);
async function app(m, p, b, t) {
  let r = await request(APP_PORT, m, p, b, t);
  if (!r.ok && (r.json.error === 'timeout')) {
    const s = await request(EDITOR_PORT, 'GET', '/status', null, 3000);
    if (s.ok && s.json.paused) { await request(EDITOR_PORT, 'POST', '/unpause', null, 3000); await sleep(500); r = await request(APP_PORT, m, p, b, t); }
  }
  return r;
}
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

function inProject(rel) {
  const full = path.resolve(PROJECT, rel || '.');
  const root = path.resolve(PROJECT);
  if (full !== root && !full.startsWith(root + path.sep)) throw new Error('path must be inside the project: ' + rel);
  return full;
}
function readTail(file, maxChars) {
  try { const s = fs.readFileSync(file, 'utf8'); return s.length > maxChars ? '…' + s.slice(-maxChars) : s; } catch { return '(none)'; }
}
const text = (s) => ({ content: [{ type: 'text', text: typeof s === 'string' ? s : JSON.stringify(s, null, 2) }] });
const fail = (s) => ({ content: [{ type: 'text', text: typeof s === 'string' ? s : JSON.stringify(s, null, 2) }], isError: true });
const q = (o) => Object.entries(o).filter(([, v]) => v !== undefined && v !== null && v !== '').map(([k, v]) => k + '=' + encodeURIComponent(v)).join('&');

async function waitForApp(ms) {
  const end = Date.now() + ms;
  while (Date.now() < end) { const r = await app('GET', '/status'); if (r.ok) return r.json; await sleep(1000); }
  return null;
}

// ---------------------------------------------------------------- tools
const tools = [
  { name: 'polyapp_status', description: 'Status of the Unity editor (open? compiling? playing?) and of the PolyApp app (script, time, voices, export progress, warnings, line timing, places in the world).',
    inputSchema: { type: 'object', properties: {} },
    run: async () => {
      const e = await editor('GET', '/status', null, 4000), a = await app('GET', '/status', null, 4000);
      return text({ editor: e.ok ? e.json : 'Unity editor not reachable (' + e.json.error + '). Use polyapp_open_unity.', app: a.ok ? a.json : 'App not running (enter Play mode with polyapp_play_mode).' });
    } },
  { name: 'polyapp_compile_log', description: 'Latest compiler errors/warnings and recent console errors written by the project (works even when scripts fail to compile).',
    inputSchema: { type: 'object', properties: { console_chars: { type: 'number', description: 'How much of the console log tail to include (default 4000)' } } },
    run: async (a) => text('=== compile.txt ===\n' + readTail(path.join(PROJECT, 'PolyAppLogs', 'compile.txt'), 30000) +
      '\n\n=== console.txt (tail) ===\n' + readTail(path.join(PROJECT, 'PolyAppLogs', 'console.txt'), a.console_chars || 4000)) },
  { name: 'polyapp_recompile', description: 'Refresh assets and recompile scripts in the Unity editor, wait for it to finish, then return the compile log.',
    inputSchema: { type: 'object', properties: {} },
    run: async () => {
      const r = await editor('POST', '/refresh');
      if (!r.ok) return fail('Unity editor not reachable: ' + r.json.error);
      await sleep(2500);
      for (let i = 0; i < 90; i++) { const s = await editor('GET', '/status', null, 4000); if (s.ok && !s.json.compiling && !s.json.updating) break; await sleep(2000); }
      await sleep(1500);
      return text('=== compile.txt ===\n' + readTail(path.join(PROJECT, 'PolyAppLogs', 'compile.txt'), 30000));
    } },
  { name: 'polyapp_play_mode', description: 'Enter (on=true) or leave (on=false) Play mode. The app (and its link) only runs in Play mode.',
    inputSchema: { type: 'object', properties: { on: { type: 'boolean' } }, required: ['on'] },
    run: async (a) => {
      const r = await editor('POST', a.on ? '/play' : '/stop');
      if (!r.ok) return fail(r.json);
      if (!a.on) return text(r.json);
      const s = await waitForApp(60000);
      return s ? text(s) : fail('Play mode requested but the app link did not answer within 60 s. Check polyapp_compile_log.');
    } },
  { name: 'polyapp_menu', description: 'Run a Unity menu item, e.g. "PolyApp/Setup Project", "PolyApp/Open App Scene", "PolyApp/Add MCP to Claude app".',
    inputSchema: { type: 'object', properties: { item: { type: 'string' } }, required: ['item'] },
    run: async (a) => { const r = await editor('POST', '/menu?' + q({ item: a.item })); return r.ok ? text(r.json) : fail(r.json); } },
  { name: 'polyapp_open_unity', description: 'Launch the Unity editor with this project (if it is not already open).',
    inputSchema: { type: 'object', properties: {} },
    run: async () => {
      const s = await editor('GET', '/status', null, 3000);
      if (s.ok) return text('Unity is already open.');
      if (!fs.existsSync(UNITY)) return fail('Unity.exe not found at ' + UNITY);
      spawn(UNITY, ['-projectPath', PROJECT], { detached: true, stdio: 'ignore' }).unref();
      for (let i = 0; i < 60; i++) { await sleep(3000); const r = await editor('GET', '/status', null, 3000); if (r.ok) return text({ opened: true, editor: r.json }); }
      return text('Unity is starting (it can take a few minutes). Check polyapp_status later.');
    } },

  // ---- app control (Play mode)
  { name: 'polyapp_set_script', description: 'Load a scene script (JSON object or JSON text) into the app and reset to t=0. Optional save_as saves it to Documents/PolyApp/Scripts/<name>.json. Returns the status (errors, warnings, line timing).',
    inputSchema: { type: 'object', properties: { script: { description: 'The script (object or JSON string)' }, save_as: { type: 'string' } }, required: ['script'] },
    run: async (a) => {
      const body = typeof a.script === 'string' ? a.script : JSON.stringify(a.script, null, 2);
      const r = await app('POST', '/script?' + q({ save: a.save_as }), body);
      if (!r.ok && r.json.error === 'not running') {
        // app not running: drop it where the app auto-loads it
        fs.mkdirSync(path.join(DOCS, 'Scripts'), { recursive: true });
        fs.writeFileSync(path.join(DOCS, 'Scripts', '_live.json'), body);
        return text('App not running; saved to Documents/PolyApp/Scripts/_live.json (it loads automatically when the app runs).');
      }
      return r.ok ? text(r.json) : fail(r.json);
    } },
  { name: 'polyapp_get_script', description: 'The script currently loaded in the app (text + path).',
    inputSchema: { type: 'object', properties: {} },
    run: async () => { const r = await app('GET', '/script'); return r.ok ? text(r.json.text) : fail(r.json); } },
  { name: 'polyapp_play', description: 'Play the preview from the current time.', inputSchema: { type: 'object', properties: {} },
    run: async () => { const r = await app('POST', '/play'); return r.ok ? text(r.json) : fail(r.json); } },
  { name: 'polyapp_pause', description: 'Pause the preview.', inputSchema: { type: 'object', properties: {} },
    run: async () => { const r = await app('POST', '/pause'); return r.ok ? text(r.json) : fail(r.json); } },
  { name: 'polyapp_seek', description: 'Jump to time t (seconds).', inputSchema: { type: 'object', properties: { t: { type: 'number' } }, required: ['t'] },
    run: async (a) => { const r = await app('POST', '/seek?' + q({ t: a.t })); return r.ok ? text(r.json) : fail(r.json); } },
  { name: 'polyapp_screenshot', description: 'Render the video frame at time t (default: current time) and return it as an image. width default 540 (height follows the format). save=<name>: also write a full-size PNG to FLOW OUTBOX/<name>.png for Google Flow (width 1920 unless given); noui=true: leave captions and cut-in panels out.',
    inputSchema: { type: 'object', properties: { t: { type: 'number' }, width: { type: 'number' }, save: { type: 'string' }, noui: { type: 'boolean' } } },
    run: async (a) => {
      const r = await app('GET', '/screenshot?' + q({ t: a.t, w: a.width, save: a.save, noui: a.noui ? 1 : undefined }), null, 60000);
      if (!r.ok || r.json.error) return fail(r.json);
      return { content: [{ type: 'image', data: r.json.data, mimeType: r.json.mime }, { type: 'text', text: `t=${r.json.t.toFixed(2)}s ${r.json.width}x${r.json.height}` + (r.json.saved ? ` saved: ${r.json.saved}` : '') }] };
    } },
  { name: 'polyapp_frames', description: 'Render several frames (a contact sheet of individual images) at the given times. width default 360.',
    inputSchema: { type: 'object', properties: { times: { type: 'array', items: { type: 'number' } }, width: { type: 'number' } }, required: ['times'] },
    run: async (a) => {
      const content = [];
      for (const t of a.times.slice(0, 12)) {
        const r = await app('GET', '/screenshot?' + q({ t, w: a.width || 360 }), null, 60000);
        if (!r.ok || r.json.error) { content.push({ type: 'text', text: `t=${t}: ${JSON.stringify(r.json)}` }); continue; }
        content.push({ type: 'text', text: `t=${t}` }, { type: 'image', data: r.json.data, mimeType: r.json.mime });
      }
      return { content };
    } },
  { name: 'polyapp_generate_voices', description: 'Generate the ElevenLabs voiceover (Text to Dialogue, cut back into lines). With script option "voice_parts": N the script is N separate takes (own cache entries); part=N voices ONLY that part (fresh=true then re-records just that part, the other parts keep their saved takes). Without part every part is voiced. Saved takes are reused for free; fresh=true records NEW takes (costs credits, only when the user asks for new voices). Read-only overview of the parts: polyapp_app_call GET /voices/parts. Needs the API key and a voice per character (Voices tab). Poll polyapp_status for progress.',
    inputSchema: { type: 'object', properties: { fresh: { type: 'boolean', description: 'true = ignore the saved takes and record new ones' }, part: { type: 'number', description: '1..N = only this voice part (see GET /voices/parts); omit = all parts' } } },
    run: async (a) => { const qs = []; if (a && a.fresh) qs.push('fresh=1'); if (a && a.part) qs.push('part=' + Math.floor(a.part)); const r = await app('POST', '/voices/generate' + (qs.length ? '?' + qs.join('&') : '')); return r.ok && !r.json.error ? text(r.json) : fail(r.json); } },
  { name: 'polyapp_export', description: 'Export the MP4 (full resolution) to Documents/PolyApp/Exports. codec h264 | av1 (AV1 = half the size, needs ffmpeg; status.exportSettings.av1Encoder shows the encoder), quality normal | high | max (Polybox bitrate rule), fps 30 | 60 | 120. Omitted values keep the app\'s saved choice. Poll polyapp_export_status.',
    inputSchema: { type: 'object', properties: { fps: { type: 'number' }, codec: { type: 'string', enum: ['h264', 'av1'] }, quality: { type: 'string', enum: ['normal', 'high', 'max'] } } },
    run: async (a) => { const p = {}; if (a.fps) p.fps = a.fps; if (a.codec) p.codec = a.codec; if (a.quality) p.quality = a.quality; const r = await app('POST', '/export?' + q(p)); return r.ok && !r.json.error ? text(r.json) : fail(r.json); } },
  { name: 'polyapp_export_status', description: 'Export progress / result.', inputSchema: { type: 'object', properties: {} },
    run: async () => { const r = await app('GET', '/status'); if (!r.ok) return fail(r.json); const s = r.json; return text({ busy: s.busy, progress: s.busyFrac, message: s.busyMsg, status: s.status, error: s.error, lastExport: s.lastExport, info: s.lastExportInfo, settings: s.exportSettings }); } },
  { name: 'polyapp_cancel_export', description: 'Cancel a running export.', inputSchema: { type: 'object', properties: {} },
    run: async () => { const r = await app('POST', '/export/cancel'); return r.ok ? text(r.json) : fail(r.json); } },
  { name: 'polyapp_set_look', description: 'Set the look (preview override) and its master strength. name: cinematic | clean | soft | dreamy | noir | film_35mm | teal_orange | golden_hour | cold_night | pastel | anime_pop | retro_70s | vhs_home | vhs | crt_tv | sepia_old | newspaper | comic_halftone | paper_texture | dream_glow | glitch_light | "" (back to the script look + strength). strength: 0..1.5 (0 = clean picture, 1 = the look as designed) or "script". params (advanced, values at 100 %): exposure, contrast, saturation, warmth, tint, lift_offset, bloom, bloom_threshold, vignette, dirt, leaks, grain, grain_size, dust, paper, halftone, newsprint, sepia, ink, poster, crt, rgb, glitch, vhs, vhs_grain, scanlines, chromatic, warp, pixel, faded, dof, mblur, twos. reset=true drops custom values; save=true writes {"style","strength"} (+ custom values) into the script filter. GET /looks lists the looks.',
    inputSchema: { type: 'object', properties: { name: { type: 'string' }, strength: { type: ['number', 'string'] }, params: { type: 'object' }, reset: { type: 'boolean' }, save: { type: 'boolean' } } },
    run: async (a) => {
      if (a.name !== undefined || a.strength !== undefined) { const lq = {}; if (a.name !== undefined) lq.name = a.name; if (a.strength !== undefined) lq.strength = a.strength; const r = await app('POST', '/look?' + q(lq)); if (!r.ok) return fail(r.json); }
      const p = Object.assign({}, a.params || {}); if (a.reset) p.reset = 1; if (a.save) p.save = 1;
      const r = await app('POST', '/look/params?' + q(p)); return r.ok && !r.json.error ? text(r.json) : fail(r.json);
    } },
  { name: 'polyapp_list_voices', description: 'List the ElevenLabs voices on the saved key (id + name). The first call may say "loading"; call again after a few seconds.',
    inputSchema: { type: 'object', properties: {} },
    run: async () => {
      for (let i = 0; i < 8; i++) { const r = await app('GET', '/voices/list'); if (r.ok && Array.isArray(r.json)) return text(r.json); if (r.json && r.json.error && !/loading/.test(r.json.error)) return fail(r.json); await sleep(1500); }
      return fail('voices still loading');
    } },
  { name: 'polyapp_set_voice', description: 'Set the ElevenLabs voice (id from polyapp_list_voices) for a cast member (default: the first cast member). Also becomes the default voice.',
    inputSchema: { type: 'object', properties: { id: { type: 'string' }, cast: { type: 'string' } }, required: ['id'] },
    run: async (a) => { const r = await app('POST', '/voices/set?' + q({ id: a.id, cast: a.cast })); return r.ok && !r.json.error ? text(r.json) : fail(r.json); } },
  { name: 'polyapp_voice_settings', description: 'Read/change voice + auto-cut settings (Eleven v4 only, Polybox defaults: stability .45, similarity .8, trim on, keep .05 s, -45 dB, min pause .1 s, cut dead air on). defaults=true restores them. Re-applies to cached voices (free).',
    inputSchema: { type: 'object', properties: { stability: { type: 'number' }, similarity: { type: 'number' }, trim: { type: 'boolean' }, keep: { type: 'number' }, db: { type: 'number' }, min_pause: { type: 'number' }, cut_dead_air: { type: 'boolean' }, defaults: { type: 'boolean' } } },
    run: async (a) => { const r = await app('POST', '/voices/settings?' + q(a)); return r.ok && !r.json.error ? text(r.json) : fail(r.json); } },
  { name: 'polyapp_app_call', description: 'Low-level: call any app link endpoint (method GET/POST, path like /status, /look?name=vhs). For endpoints without a dedicated tool.',
    inputSchema: { type: 'object', properties: { method: { type: 'string' }, path: { type: 'string' }, body: { type: 'string' } }, required: ['path'] },
    run: async (a) => { const r = await app(a.method || 'GET', a.path, a.body); return r.ok ? text(r.json) : fail(r.json); } },

  // ---- project files (code)
  { name: 'polyapp_file_list', description: 'List files under a project folder (relative path, default "Assets/PolyApp").',
    inputSchema: { type: 'object', properties: { dir: { type: 'string' } } },
    run: async (a) => {
      const base = inProject(a.dir || 'Assets/PolyApp'); const out = [];
      (function walk(d, depth) {
        for (const e of fs.readdirSync(d, { withFileTypes: true })) {
          if (e.name.endsWith('.meta')) continue;
          const f = path.join(d, e.name);
          if (e.isDirectory()) { if (depth < 6) walk(f, depth + 1); }
          else out.push(path.relative(PROJECT, f).split(path.sep).join('/') + '  ' + fs.statSync(f).size);
        }
      })(base, 0);
      return text(out.join('\n'));
    } },
  { name: 'polyapp_file_read', description: 'Read a project file (relative path). Optional offset (1-based line) and limit (lines).',
    inputSchema: { type: 'object', properties: { path: { type: 'string' }, offset: { type: 'number' }, limit: { type: 'number' } }, required: ['path'] },
    run: async (a) => {
      const lines = fs.readFileSync(inProject(a.path), 'utf8').split('\n');
      const start = Math.max(1, a.offset || 1), end = Math.min(lines.length, start - 1 + (a.limit || 2000));
      return text(`${a.path} (${lines.length} lines)\n` + lines.slice(start - 1, end).map((l, i) => `${start + i}\t${l}`).join('\n'));
    } },
  { name: 'polyapp_file_write', description: 'Write (create/overwrite) a project file. A .bak copy of the previous version is kept in PolyAppLogs/backup.',
    inputSchema: { type: 'object', properties: { path: { type: 'string' }, content: { type: 'string' } }, required: ['path', 'content'] },
    run: async (a) => {
      const f = inProject(a.path);
      if (fs.existsSync(f)) { const b = path.join(PROJECT, 'PolyAppLogs', 'backup'); fs.mkdirSync(b, { recursive: true }); fs.copyFileSync(f, path.join(b, path.basename(f) + '.' + Date.now() + '.bak')); }
      fs.mkdirSync(path.dirname(f), { recursive: true });
      fs.writeFileSync(f, a.content);
      return text('wrote ' + a.path + ' (' + a.content.length + ' chars)');
    } },
  { name: 'polyapp_file_edit', description: 'Replace an exact text (must occur exactly once unless all=true) in a project file.',
    inputSchema: { type: 'object', properties: { path: { type: 'string' }, old: { type: 'string' }, new: { type: 'string' }, all: { type: 'boolean' } }, required: ['path', 'old', 'new'] },
    run: async (a) => {
      const f = inProject(a.path); const s = fs.readFileSync(f, 'utf8');
      const n = s.split(a.old).length - 1;
      if (n === 0) return fail('text not found in ' + a.path);
      if (n > 1 && !a.all) return fail(`text occurs ${n} times in ${a.path}; give more context or all=true`);
      const b = path.join(PROJECT, 'PolyAppLogs', 'backup'); fs.mkdirSync(b, { recursive: true }); fs.copyFileSync(f, path.join(b, path.basename(f) + '.' + Date.now() + '.bak'));
      fs.writeFileSync(f, a.all ? s.split(a.old).join(a.new) : s.replace(a.old, () => a.new));
      return text(`edited ${a.path} (${n} replacement${n > 1 ? 's' : ''})`);
    } },
  { name: 'polyapp_file_grep', description: 'Search project files for a regex (default folder Assets/PolyApp). Returns file:line: text.',
    inputSchema: { type: 'object', properties: { pattern: { type: 'string' }, dir: { type: 'string' } }, required: ['pattern'] },
    run: async (a) => {
      const re = new RegExp(a.pattern); const out = [];
      (function walk(d) {
        for (const e of fs.readdirSync(d, { withFileTypes: true })) {
          const f = path.join(d, e.name);
          if (e.isDirectory()) walk(f);
          else if (/\.(cs|shader|hlsl|json|md|js|asmdef)$/.test(e.name) && fs.statSync(f).size < 2e6) {
            fs.readFileSync(f, 'utf8').split('\n').forEach((l, i) => { if (re.test(l) && out.length < 300) out.push(`${path.relative(PROJECT, f)}:${i + 1}: ${l.trim().slice(0, 200)}`); });
          }
        }
      })(inProject(a.dir || 'Assets/PolyApp'));
      return text(out.join('\n') || '(no matches)');
    } },
  { name: 'polyapp_guide', description: 'Docs, one section at a time (saves tokens). No topic = index of sections (CLAUDE INFO, ENGINE NOTES, README, DESIGN). topic = words to match in a heading (e.g. "captions", "worlds", "voice") -> those sections only. file = part of a doc name to limit the search.',
    inputSchema: { type: 'object', properties: { topic: { type: 'string' }, file: { type: 'string' } } },
    run: async (a) => {
      const docs = [];
      const info = path.join(PROJECT, 'CLAUDE INFO');
      try { for (const n of fs.readdirSync(info).sort()) if (n.endsWith('.md')) docs.push(path.join(info, n)); } catch { }
      for (const n of ['ENGINE NOTES.md', 'README.md', 'DESIGN.md']) docs.push(path.join(PROJECT, n));
      const secs = [];
      for (const f of docs) {
        let s; try { s = fs.readFileSync(f, 'utf8'); } catch { continue; }
        const name = path.basename(f); let cur = null;
        for (const l of s.split('\n')) {
          if (/^#{1,3} /.test(l)) { cur = { name, head: l.replace(/^#+ /, ''), body: [l] }; secs.push(cur); }
          else if (cur) cur.body.push(l);
        }
      }
      const fl = (a.file || '').toLowerCase();
      const pool = secs.filter((x) => !fl || x.name.toLowerCase().includes(fl));
      if (!a.topic) {
        const out = []; let last = '';
        for (const x of pool) { if (x.name !== last) { out.push('## ' + x.name); last = x.name; } out.push('- ' + x.head + ' (' + x.body.join('\n').length + ' chars)'); }
        return text(out.join('\n') + '\n\nCall again with {topic} to read sections.');
      }
      const words = a.topic.toLowerCase().split(/\s+/).filter(Boolean);
      const hit = pool.filter((x) => words.every((w) => x.head.toLowerCase().includes(w)));
      if (!hit.length) return text('No heading matches "' + a.topic + '". Call without topic for the index.');
      let out = hit.map((x) => '[' + x.name + ']\n' + x.body.join('\n')).join('\n\n');
      if (out.length > 20000) out = out.slice(0, 20000) + '\n… (cut at 20000 chars; use file / a narrower topic)';
      return text(out);
    } },
  { name: 'polyapp_animations', description: 'Animations (clips, Mixamo, NVIDIA MotionBricks, FBX import) through the editor link. action: state (counts, Mixamo + MotionBricks status) | list {filter, group: mx_|ual_|mb_|user} | preview {clip, speed} | stop_preview | convert {fbx (full path), name, loop} (any humanoid FBX -> Noa clip) | mixamo_token {token} (the user\'s mixamo.com access_token; never ask for a password) | mixamo_search {query} | mixamo_download {index (from the search results), name, in_place} | mb_check | mb_install (pip numpy scipy onnxruntime) | mb_download_model (758 MB) | mb_generate {name, segments: [{clip, from, to, forward}], return, loop, transition: short|normal|long} | remove {clip} (user clips only) | reload. Long jobs start and return; poll with action state. Most actions need Play mode. New clips go to Documents/PolyApp/Characters/noa/motions-user.json and play with {"do":"play","who":"noa","anim":"<clip>"}.',
    inputSchema: { type: 'object', properties: { action: { type: 'string' }, key: { type: 'string', description: 'character key (default noa)' } }, required: ['action'], additionalProperties: true },
    run: async (a) => {
      const id = 'r' + Date.now();
      const dir = path.join(PROJECT, 'PolyAppLogs');
      fs.mkdirSync(dir, { recursive: true });
      const resFile = path.join(dir, 'motion-result.json');
      fs.writeFileSync(path.join(dir, 'motion-request.json'), JSON.stringify(Object.assign({}, a, { id })), 'utf8');
      const r = await editor('POST', '/menu?' + q({ item: 'PolyApp/Motion/Run request' }));
      if (!r.ok) return fail(r.json);
      for (let i = 0; i < 40; i++) {
        try { const j = JSON.parse(fs.readFileSync(resFile, 'utf8')); if (j.id === id) return j.error ? fail(j) : text(j); } catch { }
        await sleep(250);
      }
      return fail('no answer from the editor (is Unity open and compiled?)');
    } },
];

// ---------------------------------------------------------------- MCP stdio loop
function send(msg) { process.stdout.write(JSON.stringify(msg) + '\n'); }

async function handle(msg) {
  const { id, method, params } = msg;
  if (method === 'initialize') {
    return send({ jsonrpc: '2.0', id, result: {
      protocolVersion: (params && params.protocolVersion) || '2025-06-18',
      capabilities: { tools: {} },
      serverInfo: { name: 'polyapp-unity', version: '0.1.0' },
      instructions: 'PolyApp (Unity): JSON scene scripts -> animated video. Use these tools ONLY when the user is working on PolyApp. Read CLAUDE INFO/0 - START HERE.md first (polyapp_file_read); polyapp_guide {topic} returns one doc section. ' +
        'No project carries over between chats: do not resume or suggest a project from scripts, notes, past chats or memory; wait for the user to name one, then read only SCRIPT PROJECT/<NAME> - NOTES.md. ' +
        'Files: one home per kind of content (table in START HERE). Never create history/change logs, build logs, version copies (_v2, _old) or report files; update the owning file in place. Tests go to Claude outputs/_scratch. ' +
        'Typical loop: polyapp_status -> polyapp_set_script -> polyapp_frames to check shots -> polyapp_generate_voices -> polyapp_export (ONLY when the user asks for the video). ' +
        'Every narration line starts with an ElevenLabs emotion tag like [excited] / [laughs] (no [whispers] unless needed) and marks 1-2 *emphasis* words (each gets its own caption colour) - see README > Writing a script. ' +
        'For code fixes: polyapp_compile_log / polyapp_file_* / polyapp_recompile.' } });
  }
  if (method === 'tools/list') return send({ jsonrpc: '2.0', id, result: { tools: tools.map(({ name, description, inputSchema }) => ({ name, description, inputSchema })) } });
  if (method === 'tools/call') {
    const t = tools.find((x) => x.name === params.name);
    if (!t) return send({ jsonrpc: '2.0', id, error: { code: -32602, message: 'Unknown tool ' + params.name } });
    try { return send({ jsonrpc: '2.0', id, result: await t.run(params.arguments || {}) }); }
    catch (e) { return send({ jsonrpc: '2.0', id, result: fail(String(e && e.message || e)) }); }
  }
  if (method === 'ping') return send({ jsonrpc: '2.0', id, result: {} });
  if (id !== undefined && id !== null) send({ jsonrpc: '2.0', id, error: { code: -32601, message: 'Method not found: ' + method } });
}

let buf = '';
process.stdin.setEncoding('utf8');
process.stdin.on('data', (chunk) => {
  buf += chunk;
  let i;
  while ((i = buf.indexOf('\n')) >= 0) {
    const line = buf.slice(0, i).trim(); buf = buf.slice(i + 1);
    if (!line) continue;
    let msg; try { msg = JSON.parse(line); } catch { continue; }
    handle(msg).catch((e) => process.stderr.write(String(e) + '\n'));
  }
});
process.stdin.on('end', () => process.exit(0));

// ---------------------------------------------------------------- Claude review (CHANGE > PREVIEW > FIX > LOOP; Claude only)
// App side: Assets/PolyApp/Scripts/Review (ClaudeReview.cs). Renders off-screen, never touches the user's preview.
tools.push(
  { name: 'polyapp_review', description: 'FOR CLAUDE — LOOK AFTER EVERY CHANGE. Off-screen contact sheet(s): at key times (auto = each line start/middle, every action, walk, sit, stand-up and camera cut; or your own times) the real video frame (shot camera + captions) and inspector views of the subject (orthographic section views front/side/back/left/top + perspective 3q; skeleton drawn on top: cyan spine, yellow left, magenta right, white = face direction, green = floor line, red/orange rings = measured problems). Each cell is labelled with time, why it was picked, the camera shot, the line text and the issues found at that time. Also runs polyapp_pose_check over the whole video and returns the issue list. Judge: natural pose? natural position (on the seat, feet on the floor, not in furniture)? looking at the right thing? framing (face visible, half-body while talking)?',
    inputSchema: { type: 'object', properties: {
      times: { description: '"auto" (default) or an array of seconds', anyOf: [{ type: 'string' }, { type: 'array', items: { type: 'number' } }] },
      views: { type: 'array', items: { type: 'string', enum: ['shot', 'front', 'side', 'back', 'left', 'top', '3q'] }, description: 'default ["shot","front","side"]' },
      width: { type: 'number', description: 'sheet width px (default 1500, max 1600); tall reviews are split into several images' },
      max: { type: 'number', description: 'max key times for auto (default 12, max 24)' },
      who: { type: 'string', description: 'cast id for the inspector views and checks (default: the speaker, else the first visible)' },
      step: { type: 'number', description: 'pose-check sample spacing in s (default 0.2)' },
      check: { type: 'boolean', description: 'run the full pose check too (default true)' },
      skin: { type: 'boolean', description: 'skin squash/stretch check (default true)' },
      ghosts: { type: 'number', description: 'ONION SKIN (opt-in, 0 = off): 2-16 ghost skeletons of the subject from t-span to t+span on the inspector views (blue = before, red = after) + hips/head/hand/foot trails with a tick per ghost (even ticks = even speed, one long gap = a pop); the shot view gets the trails. Tiles then carry "ghosts": spacing_cm per part. Try 8.' },
      span: { type: 'number', description: 'onion skin half-width in seconds (default 0.5)' } } },
    run: async (a) => {
      const p = { views: (a.views || []).join(','), w: a.width, max: a.max, who: a.who, step: a.step, ghosts: a.ghosts, span: a.span };
      if (Array.isArray(a.times)) p.times = a.times.join(','); else if (a.times && a.times !== 'auto') p.times = String(a.times);
      if (a.check === false) p.check = 0; if (a.skin === false) p.skin = 0;
      const r = await app('GET', '/review?' + q(p), null, 180000);
      if (!r.ok || r.json.error) return fail(r.json);
      const content = [];
      for (const im of r.json.images || []) content.push({ type: 'image', data: im.data, mimeType: im.mime });
      const tiles = (r.json.tiles || []).map((x) => `${x.t.toFixed(2)}s ${x.label || ''} | ${x.shot || ''} | subject ${x.subject || '-'}${x.issues && x.issues.length ? '\n    ' + x.issues.join('\n    ') : ' | ok'}`).join('\n');
      const ck = r.json.check;
      content.push({ type: 'text', text: `review ${r.json.ms} ms, views ${(r.json.views || []).join(',')}\n${tiles}\n\n` + (r.json.summary || '') +
        (ck ? '\n\nfull pose check:\n' + JSON.stringify({ verdict: ck.verdict, issues: ck.issues, stats: ck.stats }, null, 1) : '') +
        '\n\nLoop: fix -> polyapp_set_script / code -> polyapp_review again until clean AND it looks natural.' });
      return { content };
    } },
  { name: 'polyapp_pose_check', description: 'FOR CLAUDE — numbers instead of eyeballing (Polybox pose_check port). Samples the script on the real bones: feet vs floor (float/sink), sitting hips on the seat (gap, off-seat), body probe points inside furniture or through walls, hands/forearms through the body or head, joints past human range (twist/bend vs bind), knee/elbow hyperextension, spine lean (e.g. mx_point_aj leaning back), neck twist, head vs look target, speaker framing (face off-screen, tiny, full body while talking, head cropped, hidden behind furniture), camera inside furniture/outside the room, skin squash/stretch. Each issue: who, level, what, worst time, time range, detail, suggested fix. Plus stats (min sole cm, max lean, ...).',
    inputSchema: { type: 'object', properties: { from: { type: 'number' }, to: { type: 'number' }, step: { type: 'number', description: 'seconds between samples (default 0.2)' }, who: { type: 'string' }, skin: { type: 'boolean', description: 'skin stretch check (default true, ~every 0.5 s)' } } },
    run: async (a) => {
      const r = await app('GET', '/posecheck?' + q({ from: a.from, to: a.to, step: a.step, who: a.who, skin: a.skin === false ? 0 : undefined }), null, 120000);
      if (!r.ok || r.json.error) return fail(r.json);
      const s = r.json.summary; delete r.json.summary;
      return text(s + '\n\n' + JSON.stringify(r.json, null, 1));
    } });

// polyapp_set_script also answers with a short pose-check summary (cheap: no images, no skin check)
{
  const ss = tools.find((x) => x.name === 'polyapp_set_script');
  if (ss) {
    const orig = ss.run;
    ss.run = async (a) => {
      const r = await orig(a);
      if (r.isError) return r;
      try {
        const pc = await app('GET', '/posecheck?' + q({ step: 0.25, skin: 0 }), null, 60000);
        if (pc.ok && pc.json && pc.json.summary) r.content.push({ type: 'text', text: pc.json.summary + '\nNow LOOK: polyapp_review (natural pose / position / framing).' });
      } catch { }
      return r;
    };
  }
}

// ---------------------------------------------------------------- pose + position editor (Assets/PolyApp/Scripts/Edit, app route /edit)
tools.push(
  { name: 'polyapp_pose_edit', description: 'Pose / move a character like the in-app Edit mode (E) and write it into the script as a "pose" event over a SPAN: ' +
      'span "moment" (reaches the pose at t, lets go over blend) | "line" (the narration line playing at t) | "next_action" (until her next walk/turn/sit/action/clip, or the running action ends) | ' +
      '"change" (held until her next held pose, else to the end) | "custom" (from/to seconds). layer "add" (default: offsets on top of the animation, idle keeps living) | "replace" (holds exactly). ' +
      'Script syntax written (Polybox compatible): {"t","do":"pose","who","joints":{"rSh":[x,y,z],...} (radians, Polybox axes: x fwd/back, y twist, z sideways; replace values: 0 = arms-down rest),"add":true,"until":"line"|"moment"|"next_action"|"change","dur","blend","hand","at":[x,z],"facing":deg,"manual":true}. ' +
      'Joints: hips spine chest neck head lSh rSh lEl rEl lWr rWr lHip rHip lKnee rKnee lAnk rAnk. Handles (same drag math as the mouse): P S C N H (body), l r (elbows: swing the upper arm), L R (hands: IK reach), LK RK (knees), LF RF (feet: IK). ' +
      'Ops (applied in order): reset ("all" | joint), joints {key:[x,y,z]} absolute, rotate {key:[dx,dy,dz] degrees on top of the shown pose}, drag [{handle,dx,dy,alt,shift,ctrl}] screen px at the drag speed (sens), ' +
      'nudge [{handle,dir:U|D|L|R|F|N,n}] 1 cm steps, ik {handle,target:[x,y,z]|offset:[dx,dy,dz]}, mirror (handle/joint: copy that arm/leg to the other side), hand, at [x,z], facing, move {dx,dy} floor drag px (snaps to places). ' +
      'Position with span next_action/change: at t<0.3 s changes the cast "at"; standing after a walk it moves that walk\'s target; otherwise "at"/"facing" on the pose event (slides there, slides back after a limited span). ' +
      'action: state (default when nothing else is given) | edit | delete {order} | retime {order, t0, t1} | undo | redo | save (writes the script file). Then LOOK: polyapp_screenshot before / inside / after the span.',
    inputSchema: { type: 'object', properties: {
      action: { type: 'string', enum: ['state', 'edit', 'delete', 'retime', 'undo', 'redo', 'save'] },
      who: { type: 'string' }, t: { type: 'number', description: 'time in seconds (resolved, as on the scrub bar)' },
      span: { type: 'string', enum: ['moment', 'line', 'next_action', 'change', 'custom'] }, from: { type: 'number' }, to: { type: 'number' },
      layer: { type: 'string', enum: ['add', 'replace'] }, blend: { type: 'number', description: 'blend in/out seconds (default .25)' },
      joints: { type: 'object' }, rotate: { type: 'object' }, drag: { type: 'array', items: { type: 'object' } }, nudge: { type: 'array', items: { type: 'object' } },
      ik: { type: 'object' }, mirror: { type: 'string' }, reset: { type: 'string' }, hand: {}, at: { type: 'array', items: { type: 'number' } }, facing: { type: 'number' },
      move: { type: 'object' }, sens: { type: 'number', description: 'drag speed 0.05-1.5 (default .35, remembered)' },
      apply: { type: 'boolean', description: 'write into the script (default true); false = only try it' },
      order: { type: 'number', description: 'pose event id (from state.poses) for delete / retime' }, t0: { type: 'number' }, t1: { type: 'number' } } },
    run: async (a) => {
      const act = a.action || (Object.keys(a).some((k) => !['who', 't', 'action'].includes(k)) ? 'edit' : 'state');
      const body = Object.assign({}, a); delete body.action;
      let r;
      if (act === 'state') r = await app('GET', '/edit?' + q({ who: a.who }), null, 20000);
      else if (act === 'edit') r = await app('POST', '/edit', body, 60000);
      else r = await app('POST', '/edit/' + act, body, 30000);
      if (!r.ok || (r.json && r.json.error)) return fail(r.json);
      return text(r.json);
    } });
