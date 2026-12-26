using System.Collections;
using System.Linq;
using NUnit.Framework;
using Roomfire.Core;
using Roomfire.Weapons;
using UnityEngine;
using UnityEngine.TestTools;

namespace Roomfire.Tests.Art
{
    /// <summary>For one run: beside what does the engine's own loader go wrong? Nothing of the game's is in it.</summary>
    [PrebuildSetup(typeof(WeaponSnapshotTests))]
    public sealed class ZzRawTrial
    {
        private static WeaponViewArt _one, _two; // where a clean-up looks for what is in use
        private int _said;
        private string _first;

        [UnityTest, Timeout(4000000)]
        public IEnumerator WeaponsChangeRaw()
        {
            LogAssert.ignoreFailingMessages = true;
            Application.logMessageReceived += Hear;
            string[] art = new[] { WeaponCatalog.TallowMarksman, WeaponCatalog.WaspSidearm, WeaponCatalog.HaldenSmg }
                .Select(id => GameConfig.Instance.GetWeapon(id).ViewArtResource).ToArray();
            _one = _two = null;
            yield return Resources.UnloadUnusedAssets();
            yield return Many("a clean-up beside the background load of another", 700, n => Beside(art[n % 2], null, true));
            yield return Many("a background load beside a direct one, no clean-up", 700, n => Beside(art[0], art[1 + n % 2], false));
            yield return Many("a clean-up beside the background load of the same", 1500, n => Beside(art[0], null, true));
            yield return Many("a clean-up beside the background load of the same and a direct one", 1500, n => Beside(art[0], art[1 + n % 2], true));
            Application.logMessageReceived -= Hear;
            _one = _two = null;
        }

        private void Hear(string text, string stack, LogType type)
        {
            if (type == LogType.Log || type == LogType.Warning) return;
            if (_said++ == 0) _first = text;
        }

        private IEnumerator Many(string what, int times, System.Func<int, IEnumerator> once)
        {
            int complaints = 0, broken = 0;
            _first = "";
            for (int n = 0; n < times; n++)
            {
                _said = 0;
                yield return once(n);
                if (_said > 0) complaints++;
                if (!Whole(_one) || _two != null && !Whole(_two)) broken++;
                if (n % 100 == 99 || _said > 0) Debug.Log($"[raw] {what}: {n + 1} times, {complaints} with a complaint, {broken} broken. {_first}");
            }
        }

        private static IEnumerator Beside(string background, string direct, bool cleanUp)
        {
            _one = _two = null; // let go
            if (!cleanUp)
            {
                yield return Resources.UnloadUnusedAssets();
                yield return null;
            }
            else
            {
                yield return null;
                Resources.UnloadUnusedAssets();
            }
            var r = Resources.LoadAsync<WeaponViewArt>(background);
            if (direct != null) _two = Resources.Load<WeaponViewArt>(direct);
            yield return null;
            if (cleanUp && direct != null) Resources.UnloadUnusedAssets(); // the game asked for one in the next picture as well
            while (!r.isDone) yield return null;
            _one = r.asset as WeaponViewArt;
            yield return null;
        }

        private static bool Whole(WeaponViewArt a) => a != null && a.Prefab != null
            && a.Prefab.GetComponentsInChildren<Transform>(true).All(t => t != null)
            && a.Prefab.GetComponentsInChildren<MeshFilter>(true).All(m => m.sharedMesh != null && m.sharedMesh.vertexCount > 0)
            && a.Prefab.GetComponentsInChildren<Renderer>(true).All(x => x.sharedMaterials.All(m => m != null && m.shader != null));
    }
}
