using System;
using UnityEngine;

namespace Roomfire.Enemies
{
    /// <summary>
    /// Breach in a wall where an enemy comes through (spec §4). Opens with a 0.75 s telegraph
    /// (ring draws open, core darkens, low rumble), releases the enemy, then seals.
    /// Flat vector-like geometry: a thin ring and a dark core, no glow sprites.
    /// </summary>
    public sealed class WallPortal : MonoBehaviour
    {
        private enum State : byte { Idle, Opening, Holding, Closing }

        private const float HoldSeconds = 0.6f;
        private const float CloseSeconds = 0.35f;

        private static Mesh _ring, _disc;
        private static Material _ringMat, _coreMat;

        private Transform _ringT, _coreT;
        private AudioSource _audio;
        private State _state;
        private float _t, _telegraph;
        private Vector2 _size;
        private Action<WallPortal> _onOpen;

        public bool IsIdle => _state == State.Idle;
        public int Payload { get; private set; }

        public static WallPortal Create(Transform parent)
        {
            EnsureAssets();
            var go = new GameObject("WallPortal");
            go.transform.SetParent(parent, false);
            var p = go.AddComponent<WallPortal>();
            p._coreT = Part(go.transform, "Core", _disc, _coreMat);
            p._ringT = Part(go.transform, "Ring", _ring, _ringMat);
            p._ringT.localPosition = new Vector3(0f, 0f, 0.002f);
            p._audio = go.AddComponent<AudioSource>();
            p._audio.playOnAwake = false;
            p._audio.spatialBlend = 1f;
            p._audio.rolloffMode = AudioRolloffMode.Linear;
            p._audio.maxDistance = 14f;
            p._audio.dopplerLevel = 0f;
            go.SetActive(false);
            return p;
        }

        /// <summary>
        /// Opens at <paramref name="center"/> facing <paramref name="intoRoom"/>; calls
        /// <paramref name="onOpen"/> once the telegraph has finished.
        /// </summary>
        public void Open(Vector3 center, Quaternion intoRoom, float height, float telegraph, int payload, Action<WallPortal> onOpen)
        {
            _size = new Vector2(Mathf.Min(height * 0.75f, 1.1f), height);
            transform.SetPositionAndRotation(center, intoRoom);
            _telegraph = telegraph;
            Payload = payload;
            _onOpen = onOpen;
            _state = State.Opening;
            _t = 0f;
            Apply(0f, 0f);
            gameObject.SetActive(true);
            _audio.PlayOneShot(EnemySounds.Portal);
        }

        public void ForceClose()
        {
            _state = State.Idle;
            _onOpen = null;
            Payload = -1;
            gameObject.SetActive(false);
        }

        private void Update()
        {
            _t += Time.deltaTime;
            switch (_state)
            {
                case State.Opening:
                {
                    float k = Mathf.Clamp01(_t / Mathf.Max(0.01f, _telegraph));
                    Apply(1f - (1f - k) * (1f - k) * (1f - k), k);
                    if (k >= 1f)
                    {
                        _state = State.Holding;
                        _t = 0f;
                        var cb = _onOpen;
                        _onOpen = null;
                        cb?.Invoke(this);
                    }
                    break;
                }
                case State.Holding:
                    if (_t >= HoldSeconds) { _state = State.Closing; _t = 0f; }
                    break;
                case State.Closing:
                {
                    float k = Mathf.Clamp01(_t / CloseSeconds);
                    Apply(1f - k * k, 1f - k);
                    if (k >= 1f) ForceClose();
                    break;
                }
            }
        }

        private void Apply(float open, float core)
        {
            _ringT.localScale = new Vector3(_size.x * open, _size.y * open, 1f);
            _coreT.localScale = new Vector3(_size.x * open * 0.94f, _size.y * open * 0.94f, 1f);
            _coreT.gameObject.SetActive(core > 0.01f);
        }

        private static Transform Part(Transform parent, string name, Mesh mesh, Material mat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return go.transform;
        }

        private static void EnsureAssets()
        {
            if (_ring != null) return;
            _ring = Annulus(0.47f, 0.5f, 64);
            _disc = Annulus(0f, 0.5f, 64);
            _ringMat = RuntimeMaterials.Transparent("PortalRing", null, new Color(1f, 0.45f, 0.2f, 0.95f), false, 2);
            _coreMat = RuntimeMaterials.Transparent("PortalCore", null, new Color(0.03f, 0.03f, 0.035f, 0.92f), false, 1);
            _ringMat.SetFloat("_Cull", 0f);
            _coreMat.SetFloat("_Cull", 0f);
        }

        /// <summary>Unit-diameter ring in the XY plane, facing +Z (inner 0 = filled disc).</summary>
        private static Mesh Annulus(float inner, float outer, int segments)
        {
            var v = new Vector3[segments * 2];
            var tris = new int[segments * 6];
            for (int i = 0; i < segments; i++)
            {
                float a = i * Mathf.PI * 2f / segments;
                var dir = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                v[i * 2] = dir * inner;
                v[i * 2 + 1] = dir * outer;
                int n = (i + 1) % segments;
                int t = i * 6;
                tris[t] = i * 2; tris[t + 1] = n * 2 + 1; tris[t + 2] = i * 2 + 1;
                tris[t + 3] = i * 2; tris[t + 4] = n * 2; tris[t + 5] = n * 2 + 1;
            }
            var m = new Mesh { name = inner > 0f ? "PortalRing" : "PortalDisc", vertices = v, triangles = tris };
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }
    }
}
