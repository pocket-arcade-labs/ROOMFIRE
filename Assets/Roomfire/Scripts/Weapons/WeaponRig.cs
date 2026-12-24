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
        private WeaponDefinition _awaited; // equipped, but its art is still on its way
        private PlayerInputState _input;

        /// <summary>The model is in the hands.</summary>
        internal bool Drawn => _model != null;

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
            ViewModelArt.Init(config.DefaultWeaponId);
            Controller = gameObject.AddComponent<WeaponController>();
            Controller.Init(worldCamera, input, def);

            ViewAnim = gameObject.AddComponent<WeaponAnimator>();
            ViewAnim.Init(Controller);
            Hands = gameObject.AddComponent<ViewModelHands>();
            Hands.Init(_modelRoot);
            TakeUp(def);

            Motion = gameObject.AddComponent<ViewModelMotion>();
            Motion.Init(worldCamera.transform, Controller);
            Motion.Attach(ViewAnim, Hands);
            _input = input;

            Effects = gameObject.AddComponent<WeaponEffects>();
            Effects.Init(Controller, _modelRoot, config.ShellPoolSize, worldCamera);

            Audio = gameObject.AddComponent<WeaponAudio>();
            Audio.Init(Controller, ViewAnim, config.AudioVoices);

            Controller.Fired += _ =>
            {
                Haptics.Pulse(Controller.Definition.HapticIntensity, Controller.Definition.HapticSharpness);
                Roomfire.UI.V2.UiFeedback.NoteWeaponPulse();
            };
            Controller.ReloadFinished += () => Haptics.Pulse(0.5f, 0.3f);
            Controller.DryFired += () => Haptics.Pulse(0.25f, 1f);
        }

        /// <summary>
        /// Swaps to <paramref name="def"/>: its art is loaded now unless <see cref="Preload"/> already did
        /// (DECISIONS 119), and the art no longer kept is let go a frame later. While a preload is still
        /// running nothing is in the hands, for a few pictures at most.
        /// </summary>
        public void Equip(WeaponDefinition def)
        {
            if (_model != null) Destroy(_model);
            Controller.Equip(def);
            TakeUp(def);
            Effects.Rebind(def);
            Audio.Bind(def);
        }

        /// <summary>
        /// Turns the weapon to show its side and back (DECISIONS 88). Ignored while reloading or aiming.
        /// The HUD's RELOAD with a full magazine and the editor's V key call it.
        /// </summary>
        public bool Inspect() => ViewAnim != null && ViewAnim.StartInspect();

        /// <summary>Starts loading <paramref name="def"/>'s view-model art in the background: it is the loadout picked for the next equip.</summary>
        public void Preload(WeaponDefinition def) => ViewModelArt.Preload(def);

        private void Update()
        {
            if (_input != null && _input.ConsumeInspect()) Inspect();
            ViewModelArt.Tick();
            if (_awaited != null && ViewModelArt.TryAcquire(_awaited, out _)) TakeUp(_awaited);
        }

        private void TakeUp(WeaponDefinition def)
        {
            bool here = ViewModelArt.TryAcquire(def, out var prefab);
            _awaited = here ? null : def;
            _model = here ? SpawnModel(def, prefab) : null;
            ViewAnim.Bind(def, _model, prefab != null);
            Hands.Bind(def, _model, prefab != null);
        }

        private GameObject SpawnModel(WeaponDefinition def, GameObject prefab)
        {
            GameObject m;
            if (prefab != null)
            {
                m = Instantiate(prefab, _modelRoot, false);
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
