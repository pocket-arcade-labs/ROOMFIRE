using Roomfire.Core;
using UnityEngine;

namespace Roomfire.Multiplayer
{
    /// <summary>
    /// Draws objectives on the real floor from the host's <see cref="ObjectiveState"/>: domination
    /// zones with capture progress, CTF flag poles, Kill Confirmed tags and S&amp;D bomb sites.
    /// Flat lines only (no glow), team colours from the UI tokens. Everything is pooled up front;
    /// drawing reuses one point buffer, so nothing is allocated per frame.
    /// </summary>
    public sealed class ObjectiveVisuals : MonoBehaviour
    {
        private const int RingPoints = 48;
        private const float Lift = 0.012f;
        private const float PoleHeight = 1.7f;
        private const float TagHeight = 0.9f;
        private const float TagSize = 0.12f;

        private LineRenderer[] _zones, _zoneFill, _sites, _siteFill, _flagRings, _flagPoles, _tags;
        private readonly Vector3[] _pts = new Vector3[RingPoints + 1];
        private readonly Vector3[] _two = new Vector3[2];
        private readonly Vector3[] _four = new Vector3[4];

        public static ObjectiveVisuals Create(Transform parent)
        {
            var go = new GameObject("Objectives");
            go.transform.SetParent(parent, false);
            var v = go.AddComponent<ObjectiveVisuals>();
            v._zones = v.Lines("Zone", 3, RingPoints, true, 0.03f);
            v._zoneFill = v.Lines("ZoneFill", 3, RingPoints + 1, false, 0.06f);
            v._sites = v.Lines("Site", 2, RingPoints, true, 0.03f);
            v._siteFill = v.Lines("SiteFill", 2, RingPoints + 1, false, 0.06f);
            v._flagRings = v.Lines("FlagRing", 3, RingPoints, true, 0.03f);
            v._flagPoles = v.Lines("FlagPole", 3, 2, false, 0.035f);
            v._tags = v.Lines("Tag", ObjectiveState.MaxTags, 4, true, 0.02f);
            v.HideAll();
            return v;
        }

        private LineRenderer[] Lines(string name, int count, int points, bool loop, float width)
        {
            var arr = new LineRenderer[count];
            for (int i = 0; i < count; i++)
            {
                var go = new GameObject(name + i);
                go.transform.SetParent(transform, false);
                var l = go.AddComponent<LineRenderer>();
                l.useWorldSpace = true;
                l.loop = loop;
                l.positionCount = points;
                l.widthMultiplier = width;
                l.numCapVertices = 2;
                l.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                l.receiveShadows = false;
                l.material = RuntimeMaterials.Transparent(name, Texture2D.whiteTexture, Color.white, false);
                l.enabled = false;
                arr[i] = l;
            }
            return arr;
        }

        public void HideAll()
        {
            Hide(_zones); Hide(_zoneFill); Hide(_sites); Hide(_siteFill); Hide(_flagRings); Hide(_flagPoles); Hide(_tags);
        }

        private static void Hide(LineRenderer[] ls) { for (int i = 0; i < ls.Length; i++) ls[i].enabled = false; }

        /// <summary>Draws the current state for the match's mode.</summary>
        public void Draw(NetMatch match)
        {
            var o = match.Objectives;
            var layout = match.Layout;
            float floor = match.FloorY;
            switch (match.Mode)
            {
                case GameModeKind.Domination:
                    for (int z = 0; z < _zones.Length; z++)
                    {
                        if (z >= layout.Zones.Length) { _zones[z].enabled = _zoneFill[z].enabled = false; continue; }
                        var c = layout.Zones[z];
                        Ring(_zones[z], c, ObjectiveLayout.ZoneRadius, floor, MpFlow.ColorOf(o.ZoneOwner[z]));
                        float p = o.ZoneProgress[z];
                        if (p > 0.01f && o.ZoneClaimant[z] != Team.None)
                            Arc(_zoneFill[z], c, ObjectiveLayout.ZoneRadius * 0.82f, floor, p, MpFlow.ColorOf(o.ZoneClaimant[z]));
                        else _zoneFill[z].enabled = false;
                    }
                    break;

                case GameModeKind.CaptureTheFlag:
                    for (int t = 1; t <= 2; t++)
                    {
                        var col = MpFlow.ColorOf((Team)t);
                        bool carriedByMe = o.Flag[t] == FlagState.Carried && o.FlagCarrier[t] == match.Session.LocalPlayerId;
                        Ring(_flagRings[t], layout.BaseOf((Team)t), ObjectiveLayout.FlagRadius, floor, col);
                        if (carriedByMe) { _flagPoles[t].enabled = false; continue; }
                        var foot = SharedOrigin.ToWorld(new Vector3(o.FlagPos[t].X, floor + Lift, o.FlagPos[t].Z));
                        _two[0] = foot;
                        _two[1] = foot + Vector3.up * (o.Flag[t] == FlagState.Carried ? PoleHeight + 0.3f : PoleHeight);
                        _flagPoles[t].SetPositions(_two);
                        _flagPoles[t].startColor = _flagPoles[t].endColor = col;
                        // A dropped flag is drawn thinner: it returns home on its own.
                        _flagPoles[t].widthMultiplier = o.Flag[t] == FlagState.Dropped ? 0.02f : 0.035f;
                        _flagPoles[t].enabled = true;
                    }
                    break;

                case GameModeKind.KillConfirmed:
                    for (int i = 0; i < _tags.Length; i++)
                    {
                        if (i >= o.Tags.Count) { _tags[i].enabled = false; continue; }
                        var tag = o.Tags[i];
                        var centre = SharedOrigin.ToWorld(new Vector3(tag.Pos.X, floor + TagHeight, tag.Pos.Z));
                        // Diamond facing nobody in particular: readable from every side as it spins.
                        float a = Time.time * 1.5f + i;
                        var side = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * TagSize;
                        _four[0] = centre + Vector3.up * TagSize;
                        _four[1] = centre + side;
                        _four[2] = centre - Vector3.up * TagSize;
                        _four[3] = centre - side;
                        _tags[i].SetPositions(_four);
                        // Coloured by the fallen player's team: the other team's confirm, your own deny.
                        _tags[i].startColor = _tags[i].endColor = MpFlow.ColorOf(tag.VictimTeam);
                        _tags[i].enabled = true;
                    }
                    break;

                case GameModeKind.SearchAndDestroy:
                    var danger = new Color(0.89f, 0.27f, 0.22f, 0.9f);
                    var plain = MpFlow.ColorOf(Team.None);
                    for (int s = 0; s < _sites.Length; s++)
                    {
                        if (s >= layout.BombSites.Length) { _sites[s].enabled = _siteFill[s].enabled = false; continue; }
                        var c = layout.BombSites[s];
                        bool planted = o.Planted && o.PlantSite == s;
                        Ring(_sites[s], c, ObjectiveLayout.SiteRadius, floor, planted ? danger : plain);
                        _sites[s].widthMultiplier = planted ? 0.05f : 0.03f;
                        float p = planted ? o.DefuseProgress : (o.PlantSite == s ? o.PlantProgress : 0f);
                        if (p > 0.01f) Arc(_siteFill[s], c, ObjectiveLayout.SiteRadius * 0.85f, floor, p, planted ? plain : danger);
                        else _siteFill[s].enabled = false;
                    }
                    break;
            }
        }

        private void Ring(LineRenderer l, V3 centre, float r, float floor, Color color)
        {
            for (int i = 0; i < RingPoints; i++)
            {
                float t = i * (Mathf.PI * 2f / RingPoints);
                _pts[i] = SharedOrigin.ToWorld(new Vector3(centre.X + Mathf.Cos(t) * r, floor + Lift, centre.Z + Mathf.Sin(t) * r));
            }
            l.positionCount = RingPoints;
            for (int i = 0; i < RingPoints; i++) l.SetPosition(i, _pts[i]);
            l.startColor = l.endColor = color;
            l.enabled = true;
        }

        private void Arc(LineRenderer l, V3 centre, float r, float floor, float fraction, Color color)
        {
            int n = Mathf.Clamp(Mathf.CeilToInt(fraction * RingPoints) + 1, 2, RingPoints + 1);
            float span = Mathf.PI * 2f * Mathf.Clamp01(fraction);
            for (int i = 0; i < n; i++)
            {
                float t = Mathf.PI * 0.5f - span * i / (n - 1);
                _pts[i] = SharedOrigin.ToWorld(new Vector3(centre.X + Mathf.Cos(t) * r, floor + Lift, centre.Z + Mathf.Sin(t) * r));
            }
            l.positionCount = n;
            for (int i = 0; i < n; i++) l.SetPosition(i, _pts[i]);
            l.startColor = l.endColor = color;
            l.enabled = true;
        }
    }
}
