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
    ///   Acquire: the equip itself; an art nothing preloaded finishes loading at once, a hitch, which the
    ///   flows avoid by preloading (equips happen in the lobby, while dead or going home).
    ///   Released art: its references and Lit fallback copies are dropped, then, one frame later (once the
    ///   old view model's Destroy has run), Resources.UnloadUnusedAssets frees what nothing else holds.
    ///   That walk costs main-thread time, so it runs only after a release.
    /// A definition with a ViewModelPrefab of its own (tests, hand-made weapons) bypasses all of this.
    /// </summary>
    public static class ViewModelArt
    {
        private sealed class Entry
        {
            public ResourceRequest Request;
            public WeaponViewArt Art;
        }

        private static readonly Dictionary<int, Entry> Resident = new Dictionary<int, Entry>();
        private static readonly List<int> ResidentScratch = new List<int>(ViewArtResidency.MaxResident + 2);
        private static readonly List<int> ReleaseScratch = new List<int>(ViewArtResidency.MaxResident + 2);
        private static ViewArtResidency _rule;
        private static int _collectFrame = -1;

        /// <summary>How many weapons' art is loaded or loading (for the telemetry export).</summary>
        public static int ResidentCount => Resident.Count;

        /// <summary>The ids loaded or loading, in no order, as "3,1" (for the telemetry export).</summary>
        public static string ResidentIds()
        {
            var sb = new System.Text.StringBuilder();
            foreach (var kv in Resident)
            {
                if (sb.Length > 0) sb.Append(',');
                sb.Append(kv.Key);
                if (kv.Value.Art == null) sb.Append("(loading)");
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

        /// <summary>Starts loading <paramref name="def"/>'s art in the background: it is likely equipped next.</summary>
        public static void Preload(WeaponDefinition def)
        {
            if (def == null || def.ViewModelPrefab != null || string.IsNullOrEmpty(def.ViewArtResource)) return;
            Rule(def).Preload(def.Id);
            if (_rule.Keeps(def.Id)) Begin(def);
            Trim();
        }

        /// <summary>True when equipping <paramref name="def"/> would not wait on a load (it has none, or a <see cref="Preload"/> has finished).</summary>
        public static bool Ready(WeaponDefinition def)
        {
            if (def == null || def.ViewModelPrefab != null || string.IsNullOrEmpty(def.ViewArtResource)) return true;
            return Resident.TryGetValue(def.Id, out var e) && (e.Request == null || e.Request.isDone);
        }

        /// <summary>
        /// The prefab to instantiate for <paramref name="def"/> (null: the placeholder): its own, or its art,
        /// finishing a pending load at once. Releases what is no longer kept.
        /// </summary>
        public static GameObject Acquire(WeaponDefinition def)
        {
            if (def == null) return null;
            if (def.ViewModelPrefab != null) return def.ViewModelPrefab;
            if (string.IsNullOrEmpty(def.ViewArtResource)) return null;
            Rule(def).Equip(def.Id);
            var e = Begin(def);
            if (e.Art == null && e.Request != null)
            {
                e.Art = e.Request.asset as WeaponViewArt;   // completes the load now if it is still running
                e.Request = null;
            }
            if (e.Art == null || e.Art.Prefab == null)
                Debug.LogWarning("[ROOMFIRE] " + def.name + ": no view-model art at Resources/" + def.ViewArtResource + "; placeholder.");
            Trim();
            return e.Art != null ? e.Art.Prefab : null;
        }

        /// <summary>Drops every reference and the rule (EditMode tests; nothing in the game calls it).</summary>
        public static void Clear()
        {
            Resident.Clear();
            _rule = null;
            _collectFrame = -1;
        }

        /// <summary>Runs the deferred unload a release asked for. Call once a frame (WeaponRig does).</summary>
        public static void Tick()
        {
            if (_collectFrame < 0 || Time.frameCount <= _collectFrame) return;
            _collectFrame = -1;
            Resources.UnloadUnusedAssets();
        }

        private static ViewArtResidency Rule(WeaponDefinition def)
        {
            if (_rule == null) _rule = new ViewArtResidency(def.Id);
            return _rule;
        }

        private static Entry Begin(WeaponDefinition def)
        {
            if (!Resident.TryGetValue(def.Id, out var e))
            {
                e = new Entry { Request = Resources.LoadAsync<WeaponViewArt>(def.ViewArtResource) };
                Resident[def.Id] = e;
            }
            else if (e.Art == null && e.Request != null && e.Request.isDone)
            {
                e.Art = e.Request.asset as WeaponViewArt;
                e.Request = null;
            }
            return e;
        }

        private static void Trim()
        {
            ResidentScratch.Clear();
            foreach (var id in Resident.Keys) ResidentScratch.Add(id);
            ReleaseScratch.Clear();
            if (_rule.Release(ResidentScratch, ReleaseScratch) == 0) return;
            foreach (var id in ReleaseScratch)
            {
                var e = Resident[id];
                Resident.Remove(id);
                if (e.Art != null) RuntimeMaterials.ForgetLitFallbacks(e.Art.Prefab);
                // a load still running finishes into nothing: free it when it lands
                if (e.Request != null && !e.Request.isDone) e.Request.completed += _ => RequestCollect();
            }
            RequestCollect();
        }

        private static void RequestCollect() => _collectFrame = Time.frameCount;
    }
}
