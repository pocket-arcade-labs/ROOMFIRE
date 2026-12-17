using UnityEngine;

namespace Roomfire.Weapons
{
    /// <summary>
    /// Procedural first-person motion: gyro sway (lags behind device rotation, max 4°),
    /// walk bob from real device translation, idle breathing, recoil springs, aim blend and a
    /// procedural reload dip until rigged animations replace it. Lives on the view-model root,
    /// which is parented to the world camera.
    /// </summary>
    public sealed class ViewModelMotion : MonoBehaviour
    {
        private const float MaxSwayDeg = 4f;
        private const float SwayGain = 0.045f;
        private const float BobAmplitude = 0.006f;
        private const float BreathAmplitude = 0.0012f;

        private Transform _camera;
        private WeaponController _weapon;
        private Quaternion _lastCamRot;
        private Vector3 _lastCamPos;
        private Spring3 _swaySpring;     // degrees (pitch, yaw, roll)
        private Spring3 _recoilPos;      // metres
        private Spring3 _recoilRot;      // degrees
        private float _aimBlend;
        private float _bobPhase;
        private float _speedSmoothed;
        private float _reloadBlend;
        private System.Random _rng = new System.Random(11);

        public float AimBlend => _aimBlend;

        public void Init(Transform worldCamera, WeaponController weapon)
        {
            _camera = worldCamera;
            _weapon = weapon;
            _lastCamRot = worldCamera.rotation;
            _lastCamPos = worldCamera.position;
            weapon.Fired += OnFired;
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

            _aimBlend = Mathf.MoveTowards(_aimBlend, _weapon.IsAiming ? 1f : 0f, dt / 0.18f);
            float aimEase = _aimBlend * _aimBlend * (3f - 2f * _aimBlend);
            _reloadBlend = Mathf.MoveTowards(_reloadBlend, _weapon.IsReloading ? 1f : 0f, dt / 0.22f);

            Vector3 basePos = Vector3.Lerp(def.HipPosition, def.AimPosition, aimEase);
            Vector3 reloadPos = new Vector3(-0.02f, -0.07f, -0.03f) * _reloadBlend;
            Quaternion reloadRot = Quaternion.Euler(18f * _reloadBlend, -8f * _reloadBlend, 28f * _reloadBlend);

            // The hip pose leans the weapon towards the crosshair; the aim pose pitches it so the sights line up on the eye.
            Quaternion baseRot = Quaternion.Slerp(Quaternion.Euler(def.HipRotation), Quaternion.Euler(def.AimRotation), aimEase);

            transform.localPosition = basePos + bob + new Vector3(0f, breath, 0f) + _recoilPos.Value + reloadPos;
            transform.localRotation = Quaternion.Euler(_swaySpring.Value + _recoilRot.Value) * reloadRot * baseRot;
        }
    }
}
