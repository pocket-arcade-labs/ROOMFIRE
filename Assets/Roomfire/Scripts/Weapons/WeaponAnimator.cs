using Roomfire.Core;
using UnityEngine;

namespace Roomfire.Weapons
{
    /// <summary>
    /// Procedural first-person animation, no Animator and no clips (DECISIONS 88): idle breathing,
    /// fire (bolt carrier cycle or pump, trigger, trigger finger), reload (magazine, charging handle, bolt catch, feed cover
    /// and hands on a weapon built in parts; a dip with the support hand away on the others), inspect
    /// and the aim transition. Timing comes from <see cref="ViewModelTimeline"/>, sizes from the
    /// weapon's <see cref="WeaponAnimProfile"/>, moving parts from <see cref="WeaponDefinition.Parts"/>.
    /// <see cref="ViewModelMotion"/> calls <see cref="Evaluate"/> and <see cref="ApplyParts"/> each frame;
    /// <see cref="ViewModelHands"/> reads the hand channels. Allocation free after <see cref="Bind"/>.
    /// </summary>
    public sealed class WeaponAnimator : MonoBehaviour
    {
        private const float DustCoverSeconds = 0.05f;
        /// <summary>
        /// Share of the reload offset dropped while the support hand is on the charging handle: the
        /// handle is pulled with the rifle back down near the hip, where the reaching forearm stays
        /// out of the view (raised, it filled the screen in the review renders).
        /// </summary>
        public const float ChargeLower = 0.8f;
        /// <summary>The support hand holds a feed cover this far behind its hinge (metres): the hand rides that point.</summary>
        public const float CoverGrab = 0.18f;

        private struct Part
        {
            public Transform T;
            public bool Rotate;
            public Vector3 RestPos;
            public Quaternion RestRot;
            public Vector3 PivotLocal;      // pivot in the part's parent space
            public Vector3 AxisLocal;       // unit axis in the parent space (rotations)
            public Vector3 SlideLocal;      // full travel in the parent space (slides)
            public Matrix4x4 ModelToParent; // weapon model space -> part's parent space (directions)
            public Vector3 AxisModel;       // unit axis in model space
            public float Travel;
        }

        private WeaponController _weapon;
        private static readonly WeaponPart[] NoParts = new WeaponPart[0];
        private Part[] _parts = new Part[0];
        private int _magazine = -1, _bolt = -1, _charge = -1, _trigger = -1, _catch = -1, _release = -1, _dust = -1, _barrel = -1;
        private int _forend = -1, _pumpBolt = -1, _elevator = -1, _cover = -1;

        private float _lastShot = -100f;
        private float _inspectStart = -100f;
        private bool _boltLocked;
        private bool _reloadEmpty;
        private float _dustOpen;
        private bool _dustOpening;
        private float _pump;

        /// <summary>Camera-space offset of the weapon this frame (added to the hip/aim pose).</summary>
        public Vector3 OffsetPosition { get; private set; }
        /// <summary>Camera-space turn of the weapon this frame (applied over the hip/aim pose).</summary>
        public Quaternion OffsetRotation { get; private set; } = Quaternion.identity;
        public ReloadPose Reload { get; private set; }
        /// <summary>This frame's inspect channels (all 0 when not inspecting).</summary>
        public InspectPose Inspect { get; private set; }
        /// <summary>0..1 trigger squeeze.</summary>
        public float Trigger { get; private set; }
        /// <summary>The weapon has its magazine and bolt as moving parts: the reload happens on screen.</summary>
        public bool PartsReload { get; private set; }
        /// <summary>Magazine displacement this frame, weapon model space (hands holding it follow).</summary>
        public Vector3 MagazineDisplacement { get; private set; }
        /// <summary>Charging handle displacement this frame, weapon model space.</summary>
        public Vector3 ChargeDisplacement { get; private set; }
        /// <summary>Displacement of the feed cover's free end this frame, weapon model space (the hand that lifts it follows).</summary>
        public Vector3 CoverDisplacement { get; private set; }
        /// <summary>A belt-fed gun with a feed cover that opens: its reload is the belt's (ViewModelTimeline).</summary>
        public bool BeltFed => _cover >= 0 && PartsReload;
        /// <summary>Forend displacement this frame, weapon model space (the support hand rides it).</summary>
        public Vector3 ForendDisplacement { get; private set; }
        /// <summary>0..1: how free the support hand is to leave the forend; 0 while it works the pump after a shot.</summary>
        public float SupportFree { get; private set; } = 1f;
        public bool Inspecting => _inspectStart > -50f;
        public WeaponAnimProfile Profile => _weapon != null && _weapon.Definition != null ? _weapon.Definition.Anim : default;

        public void Init(WeaponController weapon)
        {
            _weapon = weapon;
            weapon.Fired += OnFired;
            weapon.ReloadStarted += OnReloadStarted;
            weapon.ReloadFinished += OnReloadFinished;
        }

        private void OnDestroy()
        {
            if (_weapon == null) return;
            _weapon.Fired -= OnFired;
            _weapon.ReloadStarted -= OnReloadStarted;
            _weapon.ReloadFinished -= OnReloadFinished;
        }

        /// <summary>
        /// Finds the definition's moving parts under the freshly spawned view model and records their rest
        /// poses. Call after every weapon spawn; allocates (once per equip), Evaluate does not.
        /// </summary>
        public void Bind(WeaponDefinition def, GameObject model, bool hasArt)
        {
            _magazine = _bolt = _charge = _trigger = _catch = _release = _dust = _barrel = -1;
            _forend = _pumpBolt = _elevator = _cover = -1;
            _pump = 0f;
            ForendDisplacement = Vector3.zero;
            SupportFree = 1f;
            _lastShot = -100f;
            _inspectStart = -100f;
            _boltLocked = false;
            _dustOpen = 0f;
            _dustOpening = false;
            var src = def != null && def.Parts != null && model != null && hasArt ? def.Parts : NoParts;
            var parts = new Part[src.Length];
            int n = 0;
            foreach (var p in src)
            {
                var t = string.IsNullOrEmpty(p.Path) ? null : model.transform.Find(p.Path);
                if (t == null || t.parent == null) continue;
                // Rig-file pivots and axes are the model's space: its root (identity for a baked-axis FBX).
                Matrix4x4 m = t.parent.worldToLocalMatrix * model.transform.localToWorldMatrix;
                Vector3 axis = p.Axis.sqrMagnitude > 1e-8f ? p.Axis.normalized : Vector3.forward;
                var part = new Part
                {
                    T = t,
                    Rotate = p.Motion == PartMotion.Rotate,
                    RestPos = t.localPosition,
                    RestRot = t.localRotation,
                    PivotLocal = m.MultiplyPoint3x4(p.Pivot),
                    AxisLocal = m.MultiplyVector(axis).normalized,
                    SlideLocal = m.MultiplyVector(axis * p.Travel),
                    ModelToParent = m,
                    AxisModel = axis,
                    Travel = p.Travel,
                };
                switch (p.Name)
                {
                    case "magazine": _magazine = n; break;
                    case "bolt_carrier":
                    case "slide": _bolt = n; break; // a pistol's slide is its bolt
                    case "barrel": _barrel = n; break;
                    case "charging_handle": _charge = n; break;
                    case "trigger": _trigger = n; break;
                    case "bolt_catch":
                    case "slide_stop": _catch = n; break;
                    case "mag_release": _release = n; break;
                    case "dust_cover": _dust = n; break;
                    case "forend": _forend = n; break;
                    case "bolt": _pumpBolt = n; break;     // rides the forend's stroke, does not cycle by itself
                    case "elevator": _elevator = n; break;
                    case "feed_cover": _cover = n; break;
                    default: continue; // a part nothing drives (selector): left at rest
                }
                parts[n++] = part;
            }
            System.Array.Resize(ref parts, n);
            _parts = parts;
            PartsReload = _magazine >= 0 && _bolt >= 0;
        }

        /// <summary>Starts the inspect turn unless the weapon is busy. Returns whether it started.</summary>
        public bool StartInspect()
        {
            if (_weapon == null || _weapon.Definition == null || _weapon.IsReloading || _weapon.IsAiming) return false;
            if (!_weapon.Definition.Anim.IsSet) return false;
            _inspectStart = Time.time;
            return true;
        }

        private void OnFired(ShotEvent e)
        {
            _lastShot = Time.time;
            _inspectStart = -100f;
            if (_bolt >= 0 && e.AmmoLeft <= 0) _boltLocked = true;
            if (_dust >= 0) _dustOpening = true;
        }

        private void OnReloadStarted()
        {
            _reloadEmpty = _weapon.AmmoInMag <= 0;
            _inspectStart = -100f;
        }

        private void OnReloadFinished() => _boltLocked = false;

        /// <summary>Works out this frame's offsets and channels. <paramref name="aimBlend"/> 0 hip .. 1 aimed.</summary>
        public void Evaluate(float aimBlend, float dt)
        {
            if (_weapon == null || _weapon.Definition == null) return;
            var a = _weapon.Definition.Anim;
            float now = Time.time;
            float sinceShot = now - _lastShot;

            // The bolt stays locked back after the last round until a reload (or a refill) puts one in.
            if (_boltLocked && !_weapon.IsReloading && _weapon.AmmoInMag > 0) _boltLocked = false;

            var r = _weapon.IsReloading ? ViewModelTimeline.Reload(_weapon.ReloadProgress, PartsReload, _reloadEmpty, _forend >= 0, BeltFed) : default;
            Reload = r;
            Trigger = ViewModelTimeline.TriggerSqueeze(sinceShot);
            if (_forend >= 0)
            {
                float between = _weapon.Stats.SecondsBetweenShots, pace = ViewModelTimeline.PumpPace(between);
                _pump = Mathf.Max(ViewModelTimeline.PumpStroke(sinceShot, between), r.Pump);
                ForendDisplacement = _parts[_forend].AxisModel * (_parts[_forend].Travel * _pump);
                // A reload asked for right after a shot: the hand finishes the stroke before it leaves.
                SupportFree = ViewModelTimeline.Ramp(sinceShot, ViewModelTimeline.PumpHome * pace, (ViewModelTimeline.PumpHome + 0.14f) * pace);
            }

            if (_inspectStart > -50f && (_weapon.IsReloading || _weapon.IsAiming)) _inspectStart = -100f;
            InspectPose ip = default;
            if (_inspectStart > -50f && a.InspectSeconds > 0f)
            {
                float t = (now - _inspectStart) / a.InspectSeconds;
                if (t >= 1f) _inspectStart = -100f;
                else ip = ViewModelTimeline.Inspect(t);
            }
            Inspect = ip;

            float aimT = ViewModelTimeline.AimTransition(aimBlend);
            // One breath, two halves: ViewModelMotion lifts the weapon (BreathAmplitude) on the same 1.6 rad/s
            // rhythm and this pitches it; both are intended (a chest rising tips the weapon too).
            float breath = ViewModelTimeline.Breath(now) * (1f - 0.7f * aimBlend);
            float hold = r.Weapon * (1f - ChargeLower * r.HandToCharge);
            // The stroke pulls the whole gun a little back and tips it; less with the stock in the shoulder.
            float pull = _pump * (1f - 0.5f * aimBlend);
            Vector3 pos = a.ReloadOffset * hold + a.InspectOffset * ip.Turn + new Vector3(0f, -0.004f * aimT - 0.003f * pull, -0.009f * pull);
            Vector3 euler = a.ReloadEuler * hold + a.KickEuler * r.Kick + a.InspectEuler * ip.Turn
                            + new Vector3(a.BreathPitch * breath + 1.5f * ip.Wobble, 2f * ip.Wobble, 2.5f * aimT)
                            + new Vector3(1.1f, 0.5f, -1.6f) * pull;
            OffsetPosition = pos;
            OffsetRotation = Quaternion.Euler(euler);

            if (_dustOpening) _dustOpen = Mathf.MoveTowards(_dustOpen, 1f, dt / DustCoverSeconds);

            float magTravel = _magazine >= 0 ? _parts[_magazine].Travel : 0f;
            Vector3 magAxis = _magazine >= 0 ? _parts[_magazine].AxisModel : Vector3.down;
            MagazineDisplacement = magAxis * (magTravel * r.MagazineSlide) + a.MagazineAwayOffset * r.MagazineAway;
            ChargeDisplacement = _charge >= 0 ? _parts[_charge].AxisModel * (_parts[_charge].Travel * r.Charge) : Vector3.zero;
            Vector3 lid = Vector3.back * CoverGrab;
            CoverDisplacement = _cover >= 0 ? Quaternion.AngleAxis(_parts[_cover].Travel * r.Cover, _parts[_cover].AxisModel) * lid - lid : Vector3.zero;
        }

        /// <summary>Moves the weapon's parts to this frame's channels.</summary>
        public void ApplyParts()
        {
            if (_parts.Length == 0) return;
            var r = Reload;
            bool reloading = _weapon.IsReloading;
            float cycle = ViewModelTimeline.BoltCycleSeconds(_weapon.Stats.SecondsBetweenShots);
            float bolt = ViewModelTimeline.BoltCycle(Time.time - _lastShot, cycle);
            if (reloading) bolt = Mathf.Max(bolt, r.BoltOpen);
            else if (_boltLocked) bolt = 1f;
            float boltCatch = reloading ? r.BoltCatch : (_boltLocked ? 1f : 0f);

            if (_magazine >= 0) Slide(_magazine, MagazineDisplacement);
            if (_bolt >= 0) Move(_bolt, bolt);
            // A tilting barrel goes back with the slide until it unlocks, then waits there.
            if (_barrel >= 0 && _bolt >= 0 && _parts[_barrel].Travel > 0f)
                Move(_barrel, Mathf.Min(1f, bolt * _parts[_bolt].Travel / _parts[_barrel].Travel));
            if (_charge >= 0) Move(_charge, r.Charge);
            if (_trigger >= 0) Move(_trigger, Trigger);
            if (_catch >= 0) Move(_catch, boltCatch);
            if (_release >= 0) Move(_release, r.MagRelease);
            if (_dust >= 0) Move(_dust, _dustOpen);
            if (_cover >= 0) Move(_cover, r.Cover);
            if (_forend >= 0)
            {
                Move(_forend, _pump);
                if (_pumpBolt >= 0) Move(_pumpBolt, _pump);
                if (_elevator >= 0) Move(_elevator, _pump);
            }
        }

        private void Move(int i, float amount)
        {
            ref Part p = ref _parts[i];
            if (p.Rotate)
            {
                Quaternion q = Quaternion.AngleAxis(p.Travel * amount, p.AxisLocal);
                p.T.localRotation = q * p.RestRot;
                p.T.localPosition = p.PivotLocal + q * (p.RestPos - p.PivotLocal);
            }
            else
            {
                p.T.localPosition = p.RestPos + p.SlideLocal * amount;
            }
        }

        private void Slide(int i, Vector3 modelDisplacement)
        {
            ref Part p = ref _parts[i];
            p.T.localPosition = p.RestPos + p.ModelToParent.MultiplyVector(modelDisplacement);
        }
    }
}
