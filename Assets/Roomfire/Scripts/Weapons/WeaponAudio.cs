using System.Collections.Generic;
using Roomfire.Audio;
using Roomfire.Core;
using UnityEngine;

namespace Roomfire.Weapons
{
    /// <summary>
    /// The local weapon's sounds on pooled 2D voices: the shot (another take each time, up to 3 % off in pitch),
    /// its spent case on the floor a moment later, and the reload, where every part sounds as it arrives in
    /// the animation (ViewModelTimeline).
    /// </summary>
    public sealed class WeaponAudio : MonoBehaviour
    {
        /// <summary>How long into its clip the blow comes (tools/audio/weapons.py): the magazine's seat, the bolt's way home.</summary>
        private const float SeatLead = 0.075f, HomeLead = 0.025f, ShutLead = 0.035f;
        /// <summary>The shotgun's shells go in one after another in this part of its reload, then it is pumped.</summary>
        private const float ShellsFrom = 0.28f, ShellsTo = 0.66f, ShellGap = 0.24f;
        /// <summary>Weapons without moving parts: when the hand is on the magazine, and the bolt.</summary>
        private const float PlainOut = 0.28f, PlainSeat = 0.64f, PlainBack = 0.71f, PlainHome = 0.77f;
        private const float CaseGap = 0.11f;

        private struct Cue
        {
            public float At;
            public AudioClip Clip;
        }

        private AudioSource[] _voices;
        private int _next, _lastShot = -1;
        private WeaponController _weapon;
        private WeaponAnimator _anim;
        private WeaponClass _class;
        private AudioClip[] _shots, _cases, _shells;
        private AudioClip _magOut, _magIn, _boltBack, _boltHome, _dry, _pump, _coverOpen, _coverShut;
        private readonly List<Cue> _reload = new List<Cue>(8);
        private readonly float[] _caseAt = new float[4];
        private float _lastCase;
        private readonly System.Random _rng = new System.Random(5);

        public void Init(WeaponController weapon, WeaponAnimator anim, int voices)
        {
            _weapon = weapon;
            _anim = anim;
            _voices = new AudioSource[voices];
            for (int i = 0; i < voices; i++)
            {
                var s = gameObject.AddComponent<AudioSource>();
                s.playOnAwake = false;
                s.spatialBlend = 0f;
                s.priority = 32;
                _voices[i] = s;
            }
            Bind(weapon.Definition);
            weapon.Fired += _ => OnFired();
            weapon.DryFired += () => Play(_dry, 1f);
            weapon.ReloadStarted += OnReloadStarted;
        }

        public void Bind(WeaponDefinition def)
        {
            _class = def.Stats.Class;
            _shots = GameSounds.Takes("shot_" + _class);
            _magOut = GameSounds.Get("magout_" + _class);
            _magIn = GameSounds.Get("magin_" + _class);
            _boltBack = GameSounds.Get("boltback_" + _class);
            _boltHome = GameSounds.Get("bolthome_" + _class);
            _dry = GameSounds.Get("dry_" + _class);
            _pump = GameSounds.Get("pump");
            _coverOpen = GameSounds.Get("coveropen");
            _coverShut = GameSounds.Get("covershut");
            _shells = GameSounds.Takes("shellin");
            _cases = GameSounds.Takes(_class == WeaponClass.Shotgun ? "shell" : "casing");
            _reload.Clear();
        }

        private void OnFired()
        {
            if (_shots.Length > 0)
            {
                int i = _rng.Next(_shots.Length);
                if (i == _lastShot) i = (i + 1) % _shots.Length;
                _lastShot = i;
                Play(_shots[i], 1f + ((float)_rng.NextDouble() * 2f - 1f) * 0.03f);
            }
            float now = Time.time, lands = now + 0.42f + (float)_rng.NextDouble() * 0.16f + (_class == WeaponClass.Shotgun ? 0.35f : 0f);
            if (lands - _lastCase < CaseGap) return;
            for (int i = 0; i < _caseAt.Length; i++)
            {
                if (_caseAt[i] > 0f) continue;
                _caseAt[i] = _lastCase = lands;
                return;
            }
        }

        /// <summary>Lays out this reload's sounds, in seconds from its start.</summary>
        private void OnReloadStarted()
        {
            _reload.Clear();
            float seconds = _weapon.Stats.ReloadSeconds;
            int left = _weapon.AmmoInMag;
            if (_class == WeaponClass.Shotgun)
            {
                int shells = Mathf.Clamp(_weapon.Stats.MagazineSize - left, 1, 8);
                float gap = Mathf.Min(ShellGap, ((left <= 0 ? ViewModelTimeline.PumpShellsEnd : ShellsTo) - ShellsFrom) * seconds / shells);
                for (int i = 0; i < shells && _shells.Length > 0; i++) Add(ShellsFrom * seconds + gap * i, _shells[i % _shells.Length]);
                if (left <= 0) Add(ViewModelTimeline.ReloadPumpAt * seconds, _pump);
                return;
            }
            if (_anim != null && _anim.BeltFed)
            {
                if (left <= 0) Add(ViewModelTimeline.BeltCockStart * seconds, _boltBack);
                Add(ViewModelTimeline.CoverLift * seconds, _coverOpen);
                Add(ViewModelTimeline.BeltOutStart * seconds, _magOut);
                Add(ViewModelTimeline.BeltSeated * seconds - SeatLead, _magIn);
                Add(ViewModelTimeline.CoverShut * seconds - ShutLead, _coverShut);
                return;
            }
            bool parts = _anim != null && _anim.PartsReload;
            Add((parts ? ViewModelTimeline.MagOutStart : PlainOut) * seconds, _magOut);
            Add((parts ? ViewModelTimeline.MagSeated : PlainSeat) * seconds - SeatLead, _magIn);
            if (left > 0) return;
            Add((parts ? ViewModelTimeline.ChargePullStart : PlainBack) * seconds, _boltBack);
            Add((parts ? ViewModelTimeline.ChargeHome : PlainHome) * seconds - HomeLead, _boltHome);
        }

        private void Add(float at, AudioClip clip) => _reload.Add(new Cue { At = at, Clip = clip });

        private void Update()
        {
            if (_reload.Count > 0)
            {
                if (!_weapon.IsReloading) _reload.Clear(); // done, or the weapon was swapped or refilled
                else
                {
                    float at = _weapon.ReloadProgress * _weapon.Stats.ReloadSeconds;
                    for (int i = _reload.Count - 1; i >= 0; i--)
                    {
                        if (_reload[i].At > at) continue;
                        Play(_reload[i].Clip, 1f);
                        _reload.RemoveAt(i);
                    }
                }
            }
            float now = Time.time;
            for (int i = 0; i < _caseAt.Length; i++)
            {
                if (_caseAt[i] <= 0f || now < _caseAt[i]) continue;
                _caseAt[i] = 0f;
                if (_cases.Length > 0) Play(_cases[_rng.Next(_cases.Length)], 0.94f + (float)_rng.NextDouble() * 0.12f);
            }
        }

        private void Play(AudioClip clip, float pitch)
        {
            if (clip == null) return;
            var v = _voices[_next];
            _next = (_next + 1) % _voices.Length;
            v.pitch = pitch;
            v.PlayOneShot(clip);
        }
    }
}
