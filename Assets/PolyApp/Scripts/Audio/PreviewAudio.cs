// Live preview audio: a pool of 2D AudioSources kept in sync with the timeline time, plus the background music
// (MusicSystem's offline render, the same audio the export uses).
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    public class PreviewAudio : MonoBehaviour
    {
        /// <summary>How much music drops while any voice plays (approximation of the export ducking).</summary>
        public float musicDuck = 0.35f;
        const float MaxDrift = 0.08f;

        readonly List<AudioSource> _pool = new List<AudioSource>();
        AudioCue[] _cues = new AudioCue[0];
        AudioClip[] _clips = new AudioClip[0];
        float[] _lens = new float[0];
        int _count;
        float _duckLevel; // 0..1 smoothed voice presence

        // AudioClips we created from mono float arrays (keyed by array reference)
        readonly Dictionary<float[], AudioClip> _monoClips = new Dictionary<float[], AudioClip>();
        readonly List<float[]> _tmpKeys = new List<float[]>();
        readonly HashSet<float[]> _used = new HashSet<float[]>();

        public void SetCues(IList<AudioCue> cues)
        {
            StopAll();
            _count = cues?.Count ?? 0;
            if (_cues.Length < _count)
            {
                _cues = new AudioCue[_count];
                _clips = new AudioClip[_count];
                _lens = new float[_count];
            }
            _used.Clear();
            for (int i = 0; i < _count; i++)
            {
                var c = cues[i];
                _cues[i] = c;
                AudioClip clip = c.clip;
                if (clip == null && c.mono != null && c.mono.Length > 0)
                {
                    _used.Add(c.mono);
                    if (!_monoClips.TryGetValue(c.mono, out clip) || clip == null)
                    {
                        int rate = c.rate > 0 ? c.rate : 44100;
                        clip = AudioClip.Create("cue_" + i, c.mono.Length, 1, rate, false);
                        clip.SetData(c.mono, 0);
                        _monoClips[c.mono] = clip;
                    }
                }
                _clips[i] = clip;
                _lens[i] = clip != null ? clip.length : 0f;
            }
            for (int i = _count; i < _clips.Length; i++) _clips[i] = null;

            // free clips we made for cues that are gone
            _tmpKeys.Clear();
            foreach (var kv in _monoClips) if (!_used.Contains(kv.Key)) _tmpKeys.Add(kv.Key);
            foreach (var k in _tmpKeys) { if (_monoClips[k] != null) Destroy(_monoClips[k]); _monoClips.Remove(k); }

            while (_pool.Count < _count)
            {
                var src = gameObject.AddComponent<AudioSource>();
                src.playOnAwake = false;
                src.loop = false;
                src.spatialBlend = 0f;
                src.dopplerLevel = 0f;
                _pool.Add(src);
            }
            for (int i = 0; i < _pool.Count; i++)
            {
                var src = _pool[i];
                src.clip = i < _count ? _clips[i] : null;
                src.volume = i < _count ? _cues[i].volume : 0f;
            }
        }

        AudioSource _music;

        /// <summary>Plays MusicSystem.PreviewClip in sync with t (picks up a new render as soon as it is ready).</summary>
        void SyncMusic(float t, bool playing)
        {
            var clip = MusicSystem.PreviewClip;
            if (_music == null)
            {
                if (clip == null) return;
                _music = gameObject.AddComponent<AudioSource>();
                _music.playOnAwake = false; _music.loop = false; _music.spatialBlend = 0f; _music.dopplerLevel = 0f;
            }
            if (_music.clip != clip) { _music.Stop(); _music.clip = clip; }
            if (!playing || clip == null || t >= clip.length - 0.01f || t < 0) { if (_music.isPlaying) _music.Stop(); return; }
            _music.volume = AudioMix.PreviewGain * MusicSystem.Level; // [live level] music level applied live
            if (!_music.isPlaying) { _music.time = t; _music.Play(); }
            else if (Mathf.Abs(_music.time - t) > MaxDrift) _music.time = t;
        }

        public void Sync(float t, bool playing)
        {
            SyncMusic(t, playing);
            if (!playing) { StopAll(); return; }

            bool anyVoice = false;
            for (int i = 0; i < _count; i++)
            {
                if (!_cues[i].isVoice || _clips[i] == null) continue;
                float lt = t - _cues[i].start;
                if (lt >= 0f && lt < _lens[i]) { anyVoice = true; break; }
            }
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            float target = anyVoice ? 1f : 0f;
            float tau = anyVoice ? 0.15f : 0.4f;
            _duckLevel += (target - _duckLevel) * (1f - Mathf.Exp(-dt / tau));

            for (int i = 0; i < _count; i++)
            {
                var src = _pool[i];
                var clip = _clips[i];
                if (clip == null) continue;
                float lt = t - _cues[i].start;
                bool active = lt >= 0f && lt < _lens[i] - 0.01f;
                if (!active)
                {
                    if (src.isPlaying) src.Stop();
                    continue;
                }
                float vol = _cues[i].volume * AudioMix.PreviewGain * AudioMix.Bus(_cues[i].bus); // [buses] live per-type level
                if (!_cues[i].isVoice && !_cues[i].noDuck) vol *= 1f - musicDuck * _duckLevel;
                src.volume = vol;
                if (src.clip != clip) src.clip = clip;
                if (!src.isPlaying)
                {
                    src.time = lt;
                    src.Play();
                }
                else if (Mathf.Abs(src.time - lt) > MaxDrift)
                {
                    src.time = lt;
                }
            }
        }

        void StopAll()
        {
            for (int i = 0; i < _pool.Count; i++) if (_pool[i] != null && _pool[i].isPlaying) _pool[i].Stop();
            if (_music != null && _music.isPlaying) _music.Stop();
        }

        void OnDisable() { StopAll(); }

        void OnDestroy()
        {
            foreach (var kv in _monoClips) if (kv.Value != null) Destroy(kv.Value);
            _monoClips.Clear();
        }
    }
}
