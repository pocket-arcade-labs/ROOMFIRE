using UnityEngine;

namespace Roomfire.Weapons
{
    /// <summary>
    /// Procedural first-person motion: gyro sway (lags behind device rotation, max 4°),
    /// walk bob from real device translation, idle breathing, recoil springs (turning about the
    /// shoulder or wrist, RecoilProfile.Pivot) and aim blend (WeaponAnimProfile.AimSeconds), plus the
    /// <see cref="WeaponAnimator"/>'s reload, inspect and breathing turn. Then the animator moves the
    /// weapon's parts and <see cref="ViewModelHands"/> poses the hands on the result, in that order,
    /// so parts and hands are never a frame behind. Lives on the view-model root, which is parented
    /// to the world camera.
    /// </summary>
    public sealed class ViewModelMotion : MonoBehaviour
    {
        private const float MaxSwayDeg = 4f;
        private const float SwayGain = 0.045f;
        private const float BobAmplitude = 0.006f;
        private const float BreathAmplitude = 0.0012f;
        /// <summary>More turn than a hand can make in one frame: a screen flip or a tracking reset.</summary>
        private const float MaxFrameTurnDeg = 45f;
        /// <summary>Hip to aim time for a definition without one (an asset from before AimSeconds).</summary>
        private const float DefaultAimSeconds = 0.18f;

        private Transform _camera;
        private WeaponController _weapon;
        private Quaternion _lastCamRot;
        private Vector3 _lastCamPos;
        private ScreenOrientation _lastOrientation;
        private Spring3 _swaySpring;     // degrees (pitch, yaw, roll)
        private Spring3 _recoilPos;      // metres
        private Spring3 _recoilRot;      // degrees
        private float _aimBlend;
        private float _bobPhase;
        private float _speedSmoothed;
        private WeaponAnimator _anim;
        private ViewModelHands _hands;
        private System.Random _rng = new System.Random(11);

        public float AimBlend => _aimBlend;

        /// <summary>
        /// Screen shape the hip poses are framed for (fp_camera.py): the 19.5:9 and 20:9 phones the game
        /// is reviewed and played on. Framed against 16:9 instead, a pose set for those phones sat 22%
        /// further right on a 16:9 phone and cut its rear sight at the edge.
        /// </summary>
        public const float ReferenceAspect = 19.5f / 9f;

        /// <summary>
        /// The hip position on a screen <paramref name="aspect"/> wide (width / height): on one narrower
        /// than <see cref="ReferenceAspect"/> (16:9, an iPad's 4:3, a foldable's inner panel) the weapon
        /// moves in with the narrower view, so it is framed the same and stays on screen; wider ones keep it.
        /// </summary>
        public static Vector3 HipForAspect(Vector3 hip, float aspect)
        {
            hip.x *= Mathf.Min(1f, aspect / ReferenceAspect);
            return hip;
        }

        public void Init(Transform worldCamera, WeaponController weapon)
        {
            _camera = worldCamera;
            _weapon = weapon;
            _lastCamRot = worldCamera.rotation;
            _lastCamPos = worldCamera.position;
            _lastOrientation = Screen.orientation;
            weapon.Fired += OnFired;
        }

        /// <summary>Animation and hands driven after this component positions the view model.</summary>
        public void Attach(WeaponAnimator anim, ViewModelHands hands)
        {
            _anim = anim;
            _hands = hands;
        }

        private void OnDestroy()
        {
            if (_weapon != null) _weapon.Fired -= OnFired;
        }

        private void OnFired(ShotEvent e)
        {
            var r = _weapon.Definition.Recoil;
            float aimScale = Mathf.Lerp(1f, 0.6f, _aimBlend);
            float yaw = ((float)_rng.NextDouble() * 2f - 1f) * r.YawJitter;
            float roll = ((float)_rng.NextDouble() * 2f - 1f) * r.RollJitter;
            // Velocity impulses so the spring gives a sharp kick then a natural settle.
            _recoilPos.Impulse(new Vector3(0f, r.KickBack * 2f, -r.KickBack * 28f) * aimScale);
            _recoilRot.Impulse(new Vector3(-r.PitchUp * 30f, yaw * 30f, roll * 30f) * aimScale);
        }

        private void LateUpdate()
        {
            if (_camera == null || _weapon == null || _weapon.Definition == null) return;
            float dt = Mathf.Max(Time.deltaTime, 1e-4f);
            var def = _weapon.Definition;

            // Sway: angular velocity of the device, in camera space, pushes the weapon the other way.
            // The camera pose is screen-oriented, so it is right in either landscape side; when the
            // screen turns over (left to right) the pose rolls half a turn in one frame, which is
            // not a movement of the phone: start again from there instead of kicking the weapon.
            var orientation = Screen.orientation;
            if (orientation != _lastOrientation || Quaternion.Angle(_lastCamRot, _camera.rotation) > MaxFrameTurnDeg)
            {
                _lastOrientation = orientation;
                _lastCamRot = _camera.rotation;
                _lastCamPos = _camera.position;
            }
            Quaternion delta = Quaternion.Inverse(_lastCamRot) * _camera.rotation;
            _lastCamRot = _camera.rotation;
            Vector3 euler = delta.eulerAngles;
            euler = new Vector3(Mathf.DeltaAngle(0f, euler.x), Mathf.DeltaAngle(0f, euler.y), Mathf.DeltaAngle(0f, euler.z));
            Vector3 angVel = euler / dt; // deg/s
            float swayScale = Mathf.Lerp(1f, 0.25f, _aimBlend);
            Vector3 swayTarget = new Vector3(
                Mathf.Clamp(-angVel.x * SwayGain, -MaxSwayDeg, MaxSwayDeg),
                Mathf.Clamp(-angVel.y * SwayGain, -MaxSwayDeg, MaxSwayDeg),
                Mathf.Clamp(angVel.y * SwayGain * 0.6f, -MaxSwayDeg, MaxSwayDeg)) * swayScale;
            _swaySpring.Step(swayTarget, 90f, 0.8f, dt);

            // Walk bob from horizontal device speed.
            Vector3 camPos = _camera.position;
            Vector3 v = (camPos - _lastCamPos) / dt;
            _lastCamPos = camPos;
            v.y = 0f;
            _speedSmoothed = Mathf.Lerp(_speedSmoothed, Mathf.Min(v.magnitude, 2f), Smooth.Factor(6f, dt));
            _bobPhase += dt * Mathf.Lerp(1.2f, 11f, Mathf.Clamp01(_speedSmoothed / 1.4f));
            float walk = Mathf.Clamp01(_speedSmoothed / 1.2f) * Mathf.Lerp(1f, 0.2f, _aimBlend);
            Vector3 bob = new Vector3(Mathf.Sin(_bobPhase) * BobAmplitude * walk,
                                      -Mathf.Abs(Mathf.Cos(_bobPhase)) * BobAmplitude * 1.2f * walk, 0f);
            float breath = Mathf.Sin(Time.time * 1.6f) * BreathAmplitude * (1f - _aimBlend * 0.7f);

            // Recoil springs return to rest.
            var r = def.Recoil;
            _recoilPos.Step(Vector3.zero, r.Stiffness, r.Damping, dt);
            _recoilRot.Step(Vector3.zero, r.Stiffness * 0.8f, r.Damping, dt);

            float aimSeconds = def.Anim.AimSeconds > 0f ? def.Anim.AimSeconds : DefaultAimSeconds;
            _aimBlend = Mathf.MoveTowards(_aimBlend, _weapon.IsAiming ? 1f : 0f, dt / aimSeconds);
            float aimEase = _aimBlend * _aimBlend * (3f - 2f * _aimBlend);
            Vector3 animPos = Vector3.zero;
            Quaternion animRot = Quaternion.identity;
            if (_anim != null)
            {
                _anim.Evaluate(_aimBlend, dt);
                animPos = _anim.OffsetPosition;
                animRot = _anim.OffsetRotation;
            }

            Vector3 hip = HipForAspect(def.HipPosition, (float)Screen.width / Mathf.Max(1, Screen.height));
            Vector3 basePos = Vector3.Lerp(hip, def.AimPosition, aimEase);

            // The hip pose leans the weapon towards the crosshair; the aim pose pitches it so the sights line up on the eye.
            Quaternion baseRot = Quaternion.Slerp(Quaternion.Euler(def.HipRotation), Quaternion.Euler(def.AimRotation), aimEase);

            // Recoil turns the weapon about its pivot (shoulder or wrist), not about the trigger at the
            // model's origin: the turn moves the origin by what keeps the pivot where the sway alone puts it.
            Quaternion sway = Quaternion.Euler(_swaySpring.Value);
            Quaternion turn = Quaternion.Euler(_swaySpring.Value + _recoilRot.Value);
            Vector3 pivot = animRot * baseRot * r.Pivot;
            Vector3 pivotShift = sway * pivot - turn * pivot;

            transform.localPosition = basePos + bob + new Vector3(0f, breath, 0f) + _recoilPos.Value + animPos + pivotShift;
            transform.localRotation = turn * animRot * baseRot;

            if (_anim != null) _anim.ApplyParts();
            if (_hands != null && _anim != null) _hands.Apply(_anim);
        }
    }
}
