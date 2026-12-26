using System.Collections.Generic;
using Roomfire.Core;
using UnityEngine;

namespace Roomfire.Weapons
{
    /// <summary>
    /// Loads weapon view-model art when it is needed and lets it go after (DECISIONS 119). GameConfig used
    /// to reference every weapon's prefab, so loading it from Resources loaded all six weapons' models
    /// and 4K maps for the whole session. A definition now names its art (WeaponViewArt under
    /// Resources/ViewModels) and this keeps what <see cref="ViewArtResidency"/> says: the default weapon,
    /// the equipped one and one preload.
    ///   Preload: the lobby's pick (or the next loadout picked while dead) starts loading in the background
    ///   (Resources.LoadAsync), so its equip finds it ready.
    ///   TryAcquire: the equip itself. An art nothing preloaded loads at once, a hitch, which the flows avoid by
    ///   preloading (equips happen in the lobby, while dead or going home).
    ///   Released art: its references and Lit fallback copies are dropped, then, one frame later at the earliest
    ///   (once the old view model's Destroy has run), Resources.UnloadUnusedAssets frees what nothing else holds.
    ///   That walk costs main-thread time, so it runs only after a release.
    /// It does one thing at a time: a load never runs beside another load or a clean-up. The engine closed over an art it
    /// loaded twice at once (DECISIONS 186), and its loader failed once more where a load and a clean-up ran side by side
    /// (222). So an equip waits its turn if anything is under way: the weapon comes into the hands some pictures later.
    /// A definition with a ViewModelPrefab of its own (tests, hand-made weapons) bypasses all of this.
    /// </summary>
    public static class ViewModelArt
    {
        private sealed class Entry
        {
            public string Path;
            public bool Here; // loaded, or looked for in vain: then there is no Art
            public WeaponViewArt Art;
        }

        private static readonly Dictionary<int, Entry> Resident = new Dictionary<int, Entry>();
        private static readonly List<int> ResidentScratch = new List<int>(ViewArtResidency.MaxResident + 2);
        private static readonly List<int> ReleaseScratch = new List<int>(ViewArtResidency.MaxResident + 2);
        private static ViewArtResidency _rule;
        private static Entry _coming; // loads in the background
        private static ResourceRequest _request; // its load
        private static AsyncOperation _cleanUp; // runs
        private static int _collectFrame = -1; // when art was last let go, until a clean-up follows

        /// <summary>How many weapons' art is loaded or asked for (for the telemetry export).</summary>
        public static int ResidentCount => Resident.Count;

        /// <summary>Nothing is under way, and nothing waits.</summary>
        internal static bool Idle
        {
            get
            {
                if (Busy() || _collectFrame >= 0) return false;
                foreach (var kv in Resident) if (!kv.Value.Here) return false;
                return true;
            }
        }

        /// <summary>The ids loaded or asked for, in no order, as "3,1" (for the telemetry export).</summary>
        public static string ResidentIds()
        {
            var sb = new System.Text.StringBuilder();
            foreach (var kv in Resident)
            {
                if (sb.Length > 0) sb.Append(',');
                sb.Append(kv.Key);
                if (!kv.Value.Here) sb.Append(kv.Value == _coming ? "(loading)" : "(waiting)");
            }
            return sb.ToString();
        }

        /// <summary>Starts the residency rule with the weapon that never leaves (the config's default).</summary>
        public static void Init(int pinnedWeaponId)
        {
            if (_rule == null || _rule.Pinned != pinnedWeaponId) _rule = new ViewArtResidency(pinnedWeaponId);
        }

        /// <summary>True when <paramref name="def"/> has a model (its own prefab or art to load), not the placeholder.</summary>
        public static bool HasArt(WeaponDefinition def) =>
            def != null && (def.ViewModelPrefab != null || !string.IsNullOrEmpty(def.ViewArtResource));

        /// <summary>Has <paramref name="def"/>'s art loaded in the background: it is likely equipped next.</summary>
        public static void Preload(WeaponDefinition def)
        {
            if (def == null || def.ViewModelPrefab != null || string.IsNullOrEmpty(def.ViewArtResource)) return;
            Rule(def).Preload(def.Id);
            if (_rule.Keeps(def.Id)) Want(def);
            Tick();
        }

        /// <summary>
        /// The prefab to instantiate for <paramref name="def"/> (null: the placeholder): its own, or its art, loaded now
        /// if nothing preloaded it and nothing else is under way. False while its art is still to come: ask again in a
        /// later frame. Releases what is no longer kept.
        /// </summary>
        public static bool TryAcquire(WeaponDefinition def, out GameObject prefab)
        {
            prefab = def != null ? def.ViewModelPrefab : null;
            if (def == null || prefab != null || string.IsNullOrEmpty(def.ViewArtResource)) return true;
            Rule(def).Equip(def.Id);
            var e = Want(def);
            if (!Busy() && !e.Here)
            {
                e.Art = Resources.Load<WeaponViewArt>(e.Path);
                e.Here = true;
            }
            Tick();
            if (!e.Here) return false;
            if (e.Art != null) prefab = e.Art.Prefab;
            if (prefab == null)
                Debug.LogWarning("[ROOMFIRE] " + def.name + ": no view-model art at Resources/" + def.ViewArtResource + "; placeholder.");
            return true;
        }

        /// <summary>Drops every reference and the rule (EditMode tests; nothing in the game calls it).</summary>
        public static void Clear()
        {
            Resident.Clear();
            _rule = null;
            _coming = null;
            _request = null;
            _cleanUp = null;
            _collectFrame = -1;
        }

        /// <summary>
        /// One step, to be taken once a frame (GameRoot does, and WeaponRig where there is none): takes in what has ended, lets
        /// go of what the rule no longer keeps and begins what waits, the equipped weapon first and the clean-up last.
        /// </summary>
        public static void Tick()
        {
            if (_rule == null) return;
            bool busy = Busy();
            LetGo();
            if (busy) return;
            Entry next = null;
            foreach (var kv in Resident)
                if (!kv.Value.Here && (next == null || kv.Key == _rule.Equipped)) next = kv.Value;
            if (next != null)
            {
                _coming = next;
                _request = Resources.LoadAsync<WeaponViewArt>(next.Path);
            }
            else if (_collectFrame >= 0 && Time.frameCount > _collectFrame)
            {
                _collectFrame = -1;
                _cleanUp = Resources.UnloadUnusedAssets();
            }
        }

        private static ViewArtResidency Rule(WeaponDefinition def)
        {
            if (_rule == null) _rule = new ViewArtResidency(def.Id);
            return _rule;
        }

        private static Entry Want(WeaponDefinition def)
        {
            if (!Resident.TryGetValue(def.Id, out var e)) Resident[def.Id] = e = new Entry { Path = def.ViewArtResource };
            return e;
        }

        /// <summary>Takes in what has ended. True while a load or a clean-up is still under way.</summary>
        private static bool Busy()
        {
            if (_cleanUp != null && _cleanUp.isDone) _cleanUp = null;
            if (_coming != null && _request.isDone)
            {
                _coming.Art = _request.asset as WeaponViewArt;
                _coming.Here = true;
                _coming = null;
                _request = null;
            }
            return _cleanUp != null || _coming != null;
        }

        /// <summary>Drops what the rule no longer keeps. What is on its way stays until it is here, wanted or not.</summary>
        private static void LetGo()
        {
            ResidentScratch.Clear();
            foreach (var kv in Resident) if (kv.Value != _coming) ResidentScratch.Add(kv.Key);
            ReleaseScratch.Clear();
            if (_rule.Release(ResidentScratch, ReleaseScratch) == 0) return;
            foreach (var id in ReleaseScratch)
            {
                var e = Resident[id];
                Resident.Remove(id);
                if (!e.Here) continue; // its turn never came
                if (e.Art != null) RuntimeMaterials.ForgetLitFallbacks(e.Art.Prefab);
                _collectFrame = Time.frameCount;
            }
        }
    }
}
