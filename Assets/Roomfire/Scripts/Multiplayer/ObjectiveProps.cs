using System.Collections.Generic;
using Roomfire.Core;
using Roomfire.Effects;
using Roomfire.Enemies;
using UnityEngine;

namespace Roomfire.Multiplayer
{
    /// <summary>What is on a flag's cloth, in the order of its picture (tools/art/fx/cloth.py).</summary>
    public enum FlagMark { Ally, Enemy, Plain, A, B, C }

    /// <summary>
    /// The things the modes are played for, standing in the room (DECISIONS 142): flags on their stands, the
    /// tags of a player who went down, the charge. <see cref="ObjectiveVisuals"/> says what is where; nothing
    /// here knows the rules. All of it is made when a match is set up and put away until it is needed.
    /// </summary>
    public sealed class ObjectiveProps : MonoBehaviour
    {
        public const int Flags = 3;
        private const float Blink = 0.45f;
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor"), EmissionId = Shader.PropertyToID("_EmissionColor"), TileId = Shader.PropertyToID("_BaseMap_ST");
        private static readonly Color Lamp = new Color(1.9f, 0.10f, 0.04f);

        private sealed class Flag
        {
            public Transform Stand, Pole;
            public MeshRenderer Cloth;
            public BlobShadow Shadow;
            public MaterialPropertyBlock Tint = new MaterialPropertyBlock();
        }

        private sealed class Tag
        {
            public Transform Root;
            public MeshRenderer Rims;
            public MaterialPropertyBlock Tint = new MaterialPropertyBlock();
        }

        private readonly Flag[] _flags = new Flag[Flags];
        private readonly List<Tag> _tags = new List<Tag>(ObjectiveState.MaxTags);
        private GameObject _model;
        private ImpactFx _fx;
        private Transform _charge;
        private MeshRenderer _lamp;
        private BlobShadow _chargeShadow;
        private MaterialPropertyBlock _light;
        private float _beat, _lit = -1f, _darkUntil;

        /// <summary>Everything the modes need, put away; null without its art.</summary>
        public static ObjectiveProps Create(Transform parent, ImpactFx fx)
        {
            var art = GearArt.Load();
            if (art == null || art.Objectives == null || art.Cloth == null) return null;
            var go = new GameObject("ObjectiveProps");
            go.transform.SetParent(parent, false);
            var p = go.AddComponent<ObjectiveProps>();
            p._model = art.Objectives;
            p._fx = fx;
            for (int i = 0; i < Flags; i++) p._flags[i] = p.MakeFlag(i, art.Cloth);
            for (int i = 0; i < 6; i++) p._tags.Add(p.MakeTag());
            p.MakeCharge();
            p.HideAll();
            return p;
        }

        private Flag MakeFlag(int i, Material cloth)
        {
            var f = new Flag { Stand = Node("FlagStand" + i), Pole = Node("Flag" + i) };
            GearArt.Part(_model, "FlagStand", f.Stand);
            GearArt.Part(_model, "FlagPole", f.Pole);
            f.Cloth = FlagCloth.Create(f.Pole, cloth, i * 7.3f).GetComponent<MeshRenderer>();
            f.Shadow = new BlobShadow(f.Stand, 0, 0.09f);
            return f;
        }

        private Tag MakeTag()
        {
            var t = new Tag { Root = Node("Tag" + _tags.Count) };
            GearArt.Part(_model, "Tags", t.Root);
            t.Rims = GearArt.Part(_model, "TagRims", t.Root).GetComponent<MeshRenderer>();
            t.Root.gameObject.SetActive(false);
            return t;
        }

        private void MakeCharge()
        {
            _charge = Node("Charge");
            GearArt.Part(_model, "Charge", _charge);
            _lamp = GearArt.Part(_model, "ChargeLight", _charge).GetComponent<MeshRenderer>();
            _chargeShadow = new BlobShadow(_charge, 0, 0.12f);
            _light = new MaterialPropertyBlock();
        }

        private Transform Node(string name)
        {
            var t = new GameObject(name).transform;
            t.SetParent(transform, false);
            return t;
        }

        public void HideAll()
        {
            for (int i = 0; i < Flags; i++) HideFlag(i);
            HideTagsFrom(0);
            HideCharge();
        }

        // ------------------------------------------------------------------ flags

        /// <summary>
        /// A flag with its foot at <paramref name="foot"/>, on the floor or on somebody's back. The cloth hangs
        /// off the pole's left as <paramref name="pole"/> looks forward.
        /// </summary>
        public void ShowFlag(int i, Vector3 foot, Quaternion pole, Color colour, FlagMark mark)
        {
            var f = _flags[i];
            f.Pole.SetPositionAndRotation(foot, pole);
            f.Tint.SetColor(BaseColorId, new Color(colour.r, colour.g, colour.b, 1f));
            // Thin cloth lets light through: its far side keeps the team's colour (a yellow one turned olive).
            f.Tint.SetVector(EmissionId, (Vector4)colour.linear * 0.16f);
            f.Tint.SetVector(TileId, new Vector4(0.25f, 0.5f, 0.25f * ((int)mark % 4), (int)mark < 4 ? 0.5f : 0f));
            f.Cloth.SetPropertyBlock(f.Tint);
            f.Pole.gameObject.SetActive(true);
        }

        public void HideFlag(int i)
        {
            _flags[i].Pole.gameObject.SetActive(false);
            _flags[i].Stand.gameObject.SetActive(false);
        }

        /// <summary>Only the flag is away: its stand waits for it.</summary>
        public void HideFlagOnly(int i) => _flags[i].Pole.gameObject.SetActive(false);

        public void ShowStand(int i, Vector3 floor, Quaternion heading)
        {
            var f = _flags[i];
            f.Stand.SetPositionAndRotation(floor, heading);
            f.Shadow.Place(f.Stand, floor.y, 0f, 1f, 0.8f);
            f.Stand.gameObject.SetActive(true);
        }

        // ------------------------------------------------------------------ tags

        public void ShowTag(int i, Vector3 centre, float turn, Color colour)
        {
            while (_tags.Count <= i) _tags.Add(MakeTag());
            var t = _tags[i];
            t.Root.SetPositionAndRotation(centre, Quaternion.Euler(0f, turn, 0f));
            t.Tint.SetColor(BaseColorId, new Color(colour.r, colour.g, colour.b, 1f));
            t.Rims.SetPropertyBlock(t.Tint);
            t.Root.gameObject.SetActive(true);
        }

        public void HideTagsFrom(int first)
        {
            for (int i = first; i < _tags.Count; i++) _tags[i].Root.gameObject.SetActive(false);
        }

        // ------------------------------------------------------------------ the charge

        /// <summary>It is being set down: <paramref name="progress"/> 0..1, its lamp still dark.</summary>
        public void SetDown(Vector3 floor, Quaternion heading, float progress)
        {
            Put(floor + Vector3.up * (0.4f * Mathf.Pow(1f - Mathf.Clamp01(progress * 2.5f), 2f)), heading, floor.y);
            Shine(0f);
            _beat = 0f;
        }

        /// <summary>It is set, with <paramref name="left"/> seconds to go: the lamp blinks and beeps, faster and faster.</summary>
        public void Tick(Vector3 floor, Quaternion heading, float left)
        {
            Put(floor, heading, floor.y);
            float period = BeepSeconds(left);
            float before = _beat;
            _beat += Time.deltaTime / period;
            if (before == 0f || Mathf.Floor(before) < Mathf.Floor(_beat))
                if (_fx != null) _fx.Sounds.At("chargebeep", floor + Vector3.up * 0.12f, 0.9f, left < 10f ? 1.12f : 1f);
            Shine(_beat - Mathf.Floor(_beat) < Blink ? 1f : 0f);
        }

        /// <summary>From one beep to the next with this long to go (s).</summary>
        public static float BeepSeconds(float left) => left > 20f ? 1f : left > 10f ? 0.6f : left > 4f ? 0.3f : 0.15f;

        /// <summary>Nobody stopped it.</summary>
        public void GoOff()
        {
            if (_fx != null) _fx.Blast(_charge.position);
            HideCharge();
        }

        /// <summary>It was defused in time: it lies there dark for a moment.</summary>
        public void Dead()
        {
            Shine(0f);
            _darkUntil = Time.time + 2.5f;
        }

        public void HideCharge()
        {
            _charge.gameObject.SetActive(false);
            _beat = _darkUntil = 0f;
        }

        /// <summary>Nothing is set or being set: away with it, once a dead one has been seen.</summary>
        public void NoCharge()
        {
            if (_charge.gameObject.activeSelf && Time.time >= _darkUntil) HideCharge();
        }

        private void Put(Vector3 at, Quaternion heading, float floorY)
        {
            _charge.SetPositionAndRotation(at, heading);
            _chargeShadow.Place(_charge, floorY, at.y - floorY, 1f, 0.9f);
            _charge.gameObject.SetActive(true);
        }

        private void Shine(float level)
        {
            if (Mathf.Abs(level - _lit) < 0.01f) return;
            _lit = level;
            _light.SetColor(EmissionId, Lamp * level);
            _lamp.SetPropertyBlock(_light);
        }
    }
}
