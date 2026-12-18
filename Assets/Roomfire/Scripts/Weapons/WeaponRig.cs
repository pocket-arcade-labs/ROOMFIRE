using UnityEngine;

namespace Roomfire.Weapons
{
    /// <summary>
    /// The first-person weapon as a whole: view model (prefab or placeholder), motion, logic,
    /// effects, audio and haptics. Swapping weapons rebinds everything without reallocating pools.
    /// </summary>
    public sealed class WeaponRig : MonoBehaviour
    {
        public WeaponController Controller { get; private set; }
        public ViewModelMotion Motion { get; private set; }
        public WeaponEffects Effects { get; private set; }
        public WeaponAudio Audio { get; private set; }
        public WeaponAnimator ViewAnim { get; private set; }
        public ViewModelHands Hands { get; private set; }

        private Transform _modelRoot;
        private GameObject _model;
        private PlayerInputState _input;

        public static WeaponRig Create(Camera worldCamera, PlayerInputState input, WeaponDefinition def, GameConfig config)
        {
            var go = new GameObject("WeaponRig");
            go.layer = Layers.ViewModel;
            go.transform.SetParent(worldCamera.transform, false);
            var rig = go.AddComponent<WeaponRig>();
            rig.Build(worldCamera, input, def, config);
            return rig;
        }

        private void Build(Camera worldCamera, PlayerInputState input, WeaponDefinition def, GameConfig config)
        {
            _modelRoot = transform;
            RuntimeMaterials.ConfigureWeaponShading(config.CustomWeaponShader, config.WeaponShadingTier);
            Controller = gameObject.AddComponent<WeaponController>();
            Controller.Init(worldCamera, input, def);
            _model = SpawnModel(def);

            ViewAnim = gameObject.AddComponent<WeaponAnimator>();
            ViewAnim.Init(Controller);
            Hands = gameObject.AddComponent<ViewModelHands>();
            Hands.Init(_modelRoot);
            Bind(def);

            Motion = gameObject.AddComponent<ViewModelMotion>();
            Motion.Init(worldCamera.transform, Controller);
            Motion.Attach(ViewAnim, Hands);
            _input = input;

            Effects = gameObject.AddComponent<WeaponEffects>();
            Effects.Init(Controller, _modelRoot, config.ShellPoolSize, worldCamera);

            Audio = gameObject.AddComponent<WeaponAudio>();
            Audio.Init(Controller, config.AudioVoices);

            Haptics.Prepare();
            Controller.Fired += _ => Haptics.Pulse(Controller.Definition.HapticIntensity, Controller.Definition.HapticSharpness);
            Controller.ReloadFinished += () => Haptics.Pulse(0.5f, 0.3f);
            Controller.DryFired += () => Haptics.Pulse(0.25f, 1f);
        }

        public void Equip(WeaponDefinition def)
        {
            if (_model != null) Destroy(_model);
            Controller.Equip(def);
            _model = SpawnModel(def);
            Bind(def);
            Effects.Rebind(def);
            Audio.Bind(def);
        }

        /// <summary>
        /// Turns the weapon to show its side and back (DECISIONS 88). Ignored while reloading or aiming.
        /// The HUD's RELOAD with a full magazine and the editor's V key call it.
        /// </summary>
        public bool Inspect() => ViewAnim != null && ViewAnim.StartInspect();

        private void Update()
        {
            if (_input != null && _input.ConsumeInspect()) Inspect();
        }

        private void Bind(WeaponDefinition def)
        {
            ViewAnim.Bind(def, _model);
            Hands.Bind(def, _model);
        }

        private GameObject SpawnModel(WeaponDefinition def)
        {
            GameObject m;
            if (def.ViewModelPrefab != null)
            {
                m = Instantiate(def.ViewModelPrefab, _modelRoot, false);
                // View-model renderers never cast or receive shadows (they live on their own camera).
                // Weapon materials drop to stock URP Lit when the custom shader is off or unsupported.
                foreach (var r in m.GetComponentsInChildren<Renderer>())
                {
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    r.receiveShadows = false;
                    RuntimeMaterials.PrepareWeaponRenderer(r);
                }
                PlaceholderViewModel.SetLayerRecursive(m, Layers.ViewModel);
            }
            else
            {
                m = PlaceholderViewModel.Build(def, _modelRoot);
            }
            return m;
        }
    }
}
