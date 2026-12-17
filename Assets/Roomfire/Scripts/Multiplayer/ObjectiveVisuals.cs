using Roomfire.Core;
using Roomfire.UI;
using UnityEngine;

namespace Roomfire.Multiplayer
{
    /// <summary>
    /// Draws objectives on the real floor from the host's <see cref="ObjectiveState"/>: domination
    /// zones with capture progress, CTF flag poles, Kill Confirmed tags and S&amp;D bomb sites.
    /// Flat lines only (no glow), team colours from the UI tokens. Every team mark also has a shape,
    /// so ally against enemy never rests on colour alone: your side's rings are smooth and its flag
    /// and tags are chevrons, the other side's rings are toothed and its flag and tags diamonds; an
    /// unclaimed zone is a thin ring. Everything is pooled up front; drawing reuses one point
    /// buffer, so nothing is allocated per frame.
    /// </summary>
    public sealed class ObjectiveVisuals : MonoBehaviour
    {
        private const int RingPoints = 48;
        private const float Lift = 0.012f;
        private const float PoleHeight = 1.7f;
        private const float TagHeight = 0.9f;
        private const float TagSize = 0.12f;
        private const float FlagMarkSize = 0.14f;
        // Teeth of an enemy ring: every other point sits this much inside the radius.
        private const float ToothDepth = 0.1f;
        private const float RingWidth = 0.03f, UnclaimedWidth = 0.015f;

        private LineRenderer[] _zones, _zoneFill, _sites, _siteFill, _flagRings, _flagPoles, _tags;
        private readonly Vector3[] _pts = new Vector3[RingPoints + 1];
        private readonly Vector3[] _four = new Vector3[4];
        private readonly Vector3[] _six = new Vector3[6];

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
            v._flagPoles = v.Lines("FlagPole", 3, 6, false, 0.035f);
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
                        var owner = ColorScheme.AllegianceOf(o.ZoneOwner[z]);
                        Ring(_zones[z], c, ObjectiveLayout.ZoneRadius, floor, MpFlow.ColorOf(o.ZoneOwner[z]), owner == Allegiance.Enemy);
                        _zones[z].widthMultiplier = owner == Allegiance.Neutral ? UnclaimedWidth : RingWidth;
                        float p = o.ZoneProgress[z];
                        if (p > 0.01f && o.ZoneClaimant[z] != Team.None)
                            Arc(_zoneFill[z], c, ObjectiveLayout.ZoneRadius * 0.82f, floor, p, MpFlow.ColorOf(o.ZoneClaimant[z]),
                                ColorScheme.AllegianceOf(o.ZoneClaimant[z]) == Allegiance.Enemy);
                        else _zoneFill[z].enabled = false;
                    }
                    break;

                case GameModeKind.CaptureTheFlag:
                    for (int t = 1; t <= 2; t++)
                    {
                        var col = MpFlow.ColorOf((Team)t);
                        bool enemy = ColorScheme.AllegianceOf((Team)t) == Allegiance.Enemy;
                        bool carriedByMe = o.Flag[t] == FlagState.Carried && o.FlagCarrier[t] == match.Session.LocalPlayerId;
                        Ring(_flagRings[t], layout.BaseOf((Team)t), ObjectiveLayout.FlagRadius, floor, col, enemy);
                        if (carriedByMe) { _flagPoles[t].enabled = false; continue; }
                        var foot = SharedOrigin.ToWorld(new Vector3(o.FlagPos[t].X, floor + Lift, o.FlagPos[t].Z));
                        var top = foot + Vector3.up * (o.Flag[t] == FlagState.Carried ? PoleHeight + 0.3f : PoleHeight);
                        // The pole ends in its side's mark, turning like the tags so it reads from every side.
                        float turn = Time.time * 1.5f + t;
                        var across = new Vector3(Mathf.Cos(turn), 0f, Mathf.Sin(turn)) * FlagMarkSize;
                        _six[0] = foot;
                        Mark(top, across, Vector3.up * FlagMarkSize, !enemy, _six, 1);
                        _six[5] = _six[1];
                        _flagPoles[t].SetPositions(_six);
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
                        // Facing nobody in particular: readable from every side as it spins.
                        float a = Time.time * 1.5f + i;
                        var side = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * TagSize;
                        // Coloured and shaped by the fallen player's team: an enemy's diamond is yours
                        // to confirm, an ally's chevron yours to deny.
                        bool ally = ColorScheme.AllegianceOf(tag.VictimTeam) == Allegiance.Ally;
                        Mark(centre - Vector3.up * TagSize, side, Vector3.up * TagSize, ally, _four, 0);
                        _tags[i].SetPositions(_four);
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

        /// <summary>
        /// Writes a team mark's four outline points into <paramref name="dst"/> from
        /// <paramref name="at"/>, two <paramref name="up"/> tall above <paramref name="bottom"/>: a
        /// chevron (an arrowhead pointing up, notched underneath) for your side, a diamond for the
        /// other side or nobody's. The first point is on the centre line (the notch, or the
        /// diamond's lowest corner), so a pole can end there.
        /// </summary>
        private static void Mark(Vector3 bottom, Vector3 side, Vector3 up, bool chevron, Vector3[] dst, int at)
        {
            if (chevron)
            {
                dst[at] = bottom + up * 0.6f;
                dst[at + 1] = bottom + side;
                dst[at + 2] = bottom + up * 2f;
                dst[at + 3] = bottom - side;
            }
            else
            {
                dst[at] = bottom;
                dst[at + 1] = bottom + side + up;
                dst[at + 2] = bottom + up * 2f;
                dst[at + 3] = bottom - side + up;
            }
        }

        private void Ring(LineRenderer l, V3 centre, float r, float floor, Color color, bool toothed = false)
        {
            for (int i = 0; i < RingPoints; i++)
            {
                float t = i * (Mathf.PI * 2f / RingPoints);
                float ri = toothed && (i & 1) == 1 ? r * (1f - ToothDepth) : r;
                _pts[i] = SharedOrigin.ToWorld(new Vector3(centre.X + Mathf.Cos(t) * ri, floor + Lift, centre.Z + Mathf.Sin(t) * ri));
            }
            l.positionCount = RingPoints;
            for (int i = 0; i < RingPoints; i++) l.SetPosition(i, _pts[i]);
            l.startColor = l.endColor = color;
            l.enabled = true;
        }

        private void Arc(LineRenderer l, V3 centre, float r, float floor, float fraction, Color color, bool toothed = false)
        {
            int n = Mathf.Clamp(Mathf.CeilToInt(fraction * RingPoints) + 1, 2, RingPoints + 1);
            float span = Mathf.PI * 2f * Mathf.Clamp01(fraction);
            for (int i = 0; i < n; i++)
            {
                float t = Mathf.PI * 0.5f - span * i / (n - 1);
                float ri = toothed && (i & 1) == 1 ? r * (1f - ToothDepth) : r;
                _pts[i] = SharedOrigin.ToWorld(new Vector3(centre.X + Mathf.Cos(t) * ri, floor + Lift, centre.Z + Mathf.Sin(t) * ri));
            }
            l.positionCount = n;
            for (int i = 0; i < n; i++) l.SetPosition(i, _pts[i]);
            l.startColor = l.endColor = color;
            l.enabled = true;
        }
    }
}
