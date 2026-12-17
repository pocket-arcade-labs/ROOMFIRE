using UnityEngine;

namespace Roomfire.Weapons
{
    /// <summary>
    /// Muzzle flash (pooled quads + light, 1 frame on / 2 off for automatics) and shell ejection
    /// (pooled rigidbody casings). All objects are created up front; nothing is instantiated while firing.
    /// Camera post-processing stays off (bloom would also bloom the camera feed), so the flash's
    /// bloom is faked by a larger, faint additive glow card facing the camera behind the petals.
    /// </summary>
    public sealed class WeaponEffects : MonoBehaviour
    {
        private const int FlashFramesOn = 1;
        /// <summary>Glow card size relative to the flash petals, and its peak opacity.</summary>
        private const float GlowScale = 3.2f;
        private const float GlowAlpha = 0.32f;
        private const float ShellLifetime = 2.5f;

        private Transform _muzzle;
        private Transform _ejectionPort;
        private WeaponController _weapon;
        private Renderer[] _flashQuads;
        private Renderer _glowCard;
        private Light _flashLight;
        private int _flashFramesLeft;
        private int _flashIndex;

        private Rigidbody[] _shells;
        private float[] _shellDeath;
        private int _nextShell;
        private System.Random _rng = new System.Random(3);

        public void Init(WeaponController weapon, Transform viewModelRoot, int shellPoolSize)
        {
            _weapon = weapon;
            var def = weapon.Definition;
            _muzzle = new GameObject("Muzzle").transform;
            _muzzle.SetParent(viewModelRoot, false);
            _muzzle.localPosition = def.MuzzleOffset;
            _ejectionPort = new GameObject("EjectionPort").transform;
            _ejectionPort.SetParent(viewModelRoot, false);
            _ejectionPort.localPosition = def.EjectionPortOffset;

            BuildFlash(def.MuzzleFlashScale);
            BuildShells(shellPoolSize, def.ShellSize);
            weapon.Fired += OnFired;
        }

        public void Rebind(WeaponDefinition def)
        {
            _muzzle.localPosition = def.MuzzleOffset;
            _ejectionPort.localPosition = def.EjectionPortOffset;
            for (int i = 0; i < _flashQuads.Length; i++)
                _flashQuads[i].transform.localScale = Vector3.one * 0.09f * def.MuzzleFlashScale;
            _glowCard.transform.localScale = Vector3.one * 0.09f * GlowScale * def.MuzzleFlashScale;
            for (int i = 0; i < _shells.Length; i++) _shells[i].transform.localScale = ShellScale(def.ShellSize);
        }

        private void OnDestroy()
        {
            if (_weapon != null) _weapon.Fired -= OnFired;
        }

        private void BuildFlash(float scale)
        {
            var tex = MuzzleFlashTexture.Get();
            var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            var mat = new Material(shader) { name = "MuzzleFlash" };
            mat.SetTexture("_BaseMap", tex);
            mat.SetColor("_BaseColor", new Color(1f, 0.78f, 0.45f, 1f));
            mat.SetFloat("_Surface", 1f);        // transparent
            mat.SetFloat("_Blend", 2f);          // additive
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.One);
            mat.SetInt("_ZWrite", 0);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = 3100;

            _flashQuads = new Renderer[3];
            for (int i = 0; i < _flashQuads.Length; i++)
            {
                var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
                q.name = "FlashQuad";
                Destroy(q.GetComponent<Collider>());
                q.layer = Layers.ViewModel;
                q.transform.SetParent(_muzzle, false);
                // Two crossed quads along the barrel + one facing the camera.
                q.transform.localRotation = i == 0 ? Quaternion.identity : Quaternion.Euler(0f, 90f, i == 1 ? 0f : 90f);
                q.transform.localScale = Vector3.one * 0.09f * scale;
                var r = q.GetComponent<MeshRenderer>();
                r.sharedMaterial = mat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.enabled = false;
                _flashQuads[i] = r;
            }

            // Fake bloom: one soft radial card facing the camera (identity rotation under the muzzle,
            // whose only own rotation is a roll), drawn just before the petals.
            var glowMat = RuntimeMaterials.Transparent("MuzzleGlow", MuzzleFlashTexture.GetGlow(),
                new Color(1f, 0.72f, 0.42f, GlowAlpha), additive: true, queueOffset: 99);
            var glow = GameObject.CreatePrimitive(PrimitiveType.Quad);
            glow.name = "FlashGlow";
            Destroy(glow.GetComponent<Collider>());
            glow.layer = Layers.ViewModel;
            glow.transform.SetParent(_muzzle, false);
            glow.transform.localScale = Vector3.one * 0.09f * GlowScale * scale;
            _glowCard = glow.GetComponent<MeshRenderer>();
            _glowCard.sharedMaterial = glowMat;
            _glowCard.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _glowCard.enabled = false;

            var lightGo = new GameObject("FlashLight");
            lightGo.transform.SetParent(_muzzle, false);
            _flashLight = lightGo.AddComponent<Light>();
            _flashLight.type = LightType.Point;
            _flashLight.range = 2.5f;
            _flashLight.intensity = 3f;
            _flashLight.color = new Color(1f, 0.7f, 0.4f);
            _flashLight.shadows = LightShadows.None;
            _flashLight.cullingMask = Layers.ViewModelMask;
            _flashLight.enabled = false;
        }

        private void BuildShells(int count, Vector3 size)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            var brass = new Material(shader) { name = "ShellBrass" };
            brass.SetColor("_BaseColor", new Color(0.72f, 0.55f, 0.28f));
            brass.SetFloat("_Metallic", 1f);
            brass.SetFloat("_Smoothness", 0.7f);

            var poolRoot = new GameObject("ShellPool").transform;
            _shells = new Rigidbody[count];
            _shellDeath = new float[count];
            for (int i = 0; i < count; i++)
            {
                var s = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                s.name = "Shell";
                s.layer = Layers.ViewModel;
                var col = s.GetComponent<Collider>();
                col.enabled = false; // casings fly free; no room collision in M1
                s.transform.SetParent(poolRoot, false);
                s.transform.localScale = ShellScale(size);
                var mr = s.GetComponent<MeshRenderer>();
                mr.sharedMaterial = brass;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                var rb = s.AddComponent<Rigidbody>();
                rb.mass = 0.01f;
                rb.linearDamping = 0.1f;
                rb.interpolation = RigidbodyInterpolation.Interpolate;
                s.SetActive(false);
                _shells[i] = rb;
            }
        }

        /// <summary>
        /// Scale for Unity's cylinder primitive (1 m across, 2 m tall along its local Y) that gives a
        /// casing of <paramref name="size"/>: diameter in x and y, length in z.
        /// </summary>
        private static Vector3 ShellScale(Vector3 size) => new Vector3(size.x, size.z * 0.5f, size.y);

        private void OnFired(ShotEvent e)
        {
            _flashFramesLeft = FlashFramesOn;
            _flashIndex = (_flashIndex + 1) % 4;
            float roll = _flashIndex * 37f + (float)_rng.NextDouble() * 40f;
            _muzzle.localRotation = Quaternion.Euler(0f, 0f, roll);
            for (int i = 0; i < _flashQuads.Length; i++) _flashQuads[i].enabled = true;
            _glowCard.enabled = true;
            _flashLight.enabled = true;
            _flashLight.intensity = 2.5f + (float)_rng.NextDouble();
            EjectShell();
        }

        private void EjectShell()
        {
            var rb = _shells[_nextShell];
            _shellDeath[_nextShell] = Time.time + ShellLifetime;
            _nextShell = (_nextShell + 1) % _shells.Length;
            rb.gameObject.SetActive(true);
            // Casing axis (the cylinder's local Y) along the bore, as a casing leaves the port; the
            // spin below tumbles it once it is out.
            rb.transform.SetPositionAndRotation(_ejectionPort.position, _ejectionPort.rotation * Quaternion.Euler(90f, 0f, 0f));
            Vector3 right = _ejectionPort.right, up = _ejectionPort.up, back = -_ejectionPort.forward;
            float j = (float)_rng.NextDouble();
            rb.linearVelocity = right * (1.6f + j * 0.6f) + up * (1.2f + j * 0.5f) + back * 0.3f;
            rb.angularVelocity = new Vector3(18f + j * 10f, 4f, 25f);
        }

        private void Update()
        {
            if (_flashFramesLeft > 0) _flashFramesLeft--;
            else if (_flashLight != null && _flashLight.enabled)
            {
                for (int i = 0; i < _flashQuads.Length; i++) _flashQuads[i].enabled = false;
                _glowCard.enabled = false;
                _flashLight.enabled = false;
            }

            float now = Time.time;
            for (int i = 0; i < _shells.Length; i++)
            {
                var rb = _shells[i];
                if (rb.gameObject.activeSelf && now >= _shellDeath[i]) rb.gameObject.SetActive(false);
            }
        }
    }

    /// <summary>Generates the muzzle flash sprite once: a soft core plus 5 uneven petals; and the glow card's soft disc.</summary>
    public static class MuzzleFlashTexture
    {
        private static Texture2D _tex;
        private static Texture2D _glow;

        /// <summary>Radial glow, alpha = (1 - r^2)^3 x e^(-3 r^2), white (the material tints it).</summary>
        public static Texture2D GetGlow()
        {
            if (_glow != null) return _glow;
            const int n = 64;
            _glow = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "MuzzleGlowProcedural", wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float u = (x + 0.5f) / n * 2f - 1f, v = (y + 0.5f) / n * 2f - 1f;
                float r2 = Mathf.Min(1f, u * u + v * v);
                float k = 1f - r2;
                float a = k * k * k * Mathf.Exp(-3f * r2);
                px[y * n + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
            _glow.SetPixels32(px);
            _glow.Apply(false, true);
            return _glow;
        }

        public static Texture2D Get()
        {
            if (_tex != null) return _tex;
            const int n = 128;
            _tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "MuzzleFlashProcedural", wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[n * n];
            float[] petal = { 1f, 0.7f, 0.9f, 0.6f, 0.85f };
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float u = (x + 0.5f) / n * 2f - 1f, v = (y + 0.5f) / n * 2f - 1f;
                float r = Mathf.Sqrt(u * u + v * v);
                float a = Mathf.Atan2(v, u);
                float k = (a / (Mathf.PI * 2f) + 0.5f) * 5f;
                int i0 = Mathf.FloorToInt(k) % 5;
                float lobe = Mathf.Pow(Mathf.Abs(Mathf.Cos((k - Mathf.Floor(k)) * Mathf.PI)), 6f) * petal[i0];
                float core = Mathf.Exp(-r * r * 18f);
                float rays = Mathf.Clamp01(lobe * (1f - r) * 1.4f);
                float val = Mathf.Clamp01(core + rays * 0.8f);
                byte b = (byte)(val * 255f);
                px[y * n + x] = new Color32(255, (byte)(200 + 55 * core), (byte)(140 + 115 * core), b);
            }
            _tex.SetPixels32(px);
            _tex.Apply(false, true);
            return _tex;
        }
    }
}
