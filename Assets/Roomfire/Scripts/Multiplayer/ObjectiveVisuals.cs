using Roomfire.Core;
using Roomfire.Effects;
using Roomfire.UI;
using UnityEngine;

namespace Roomfire.Multiplayer
{
    /// <summary>
    /// Shows the objectives in the room from the host's <see cref="ObjectiveState"/>: flags on their stands at
    /// the bases and the zones, the tags of players who went down, the charge of Search and Destroy
    /// (<see cref="ObjectiveProps"/>), and on the floor round them flat lines for what no object can say:
    /// how far the place reaches and how far its capture has come. Team colours are the UI's. Every team mark
    /// also has a shape, so ally against enemy never rests on colour alone: your side's rings are smooth, its
    /// cloth and tags carry a chevron; the other side's rings are toothed, its cloth and tags carry a diamond.
    /// Zones and bomb sites fly their letter; an unclaimed zone is a thin ring and a pale cloth. Everything is
    /// made up front; drawing reuses one point buffer, so nothing is allocated per frame.
    /// </summary>
    public sealed class ObjectiveVisuals : MonoBehaviour
    {
        private const int RingPoints = 48;
        private const float Lift = 0.012f;
        private const float TagHeight = 0.9f;
        /// <summary>The mark over a player's tags: how big, and how far over their middle (m).</summary>
        private const float TagSize = 0.045f, TagMarkOver = 0.21f;
        /// <summary>A flag on somebody's back: its foot over the floor and behind them (m), leaning back (degrees).</summary>
        private const float BackHeight = 0.55f, BackBehind = 0.26f, BackLean = 9f;
        private const float DroppedLean = 26f;
        /// <summary>A round that ends with less than this on the fuse and nobody nearly done defusing ended with the bang (s).</summary>
        private const float FuseOut = 0.4f;
        // Teeth of an enemy ring: every other point sits this much inside the radius.
        private const float ToothDepth = 0.1f;
        private const float RingWidth = 0.03f, UnclaimedWidth = 0.015f;

        private LineRenderer[] _zones, _zoneFill, _sites, _siteFill, _flagRings, _tags;
        private readonly Vector3[] _pts = new Vector3[RingPoints + 1];
        private readonly Vector3[] _four = new Vector3[4];
        private ImpactFx _fx;
        private ObjectiveProps _props;
        private bool _prepared, _wasPlanted, _blown;
        private float _fuse, _fuseHeard, _fuseAt, _defuse;

        public static ObjectiveVisuals Create(Transform parent, ImpactFx fx)
        {
            var go = new GameObject("Objectives");
            go.transform.SetParent(parent, false);
            var v = go.AddComponent<ObjectiveVisuals>();
            v._fx = fx;
            v._zones = v.Lines("Zone", 3, RingPoints, true, 0.03f);
            v._zoneFill = v.Lines("ZoneFill", 3, RingPoints + 1, false, 0.06f);
            v._sites = v.Lines("Site", 2, RingPoints, true, 0.03f);
            v._siteFill = v.Lines("SiteFill", 2, RingPoints + 1, false, 0.06f);
            v._flagRings = v.Lines("FlagRing", 3, RingPoints, true, 0.03f);
            v._tags = v.Lines("Tag", ObjectiveState.MaxTags, 4, true, 0.012f);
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

        /// <summary>Loads and makes the objects, before a match so that none of it waits for its first moment.</summary>
        public void Prepare()
        {
            if (_prepared) return;
            _prepared = true;
            _props = ObjectiveProps.Create(transform, _fx);
        }

        public void HideAll()
        {
            Hide(_zones); Hide(_zoneFill); Hide(_sites); Hide(_siteFill); Hide(_flagRings); Hide(_tags);
            _wasPlanted = _blown = false;
            if (_props != null) _props.HideAll();
        }

        private static void Hide(LineRenderer[] ls) { for (int i = 0; i < ls.Length; i++) ls[i].enabled = false; }

        /// <summary>Draws the current state for the match's mode.</summary>
        public void Draw(NetMatch match)
        {
            Prepare();
            var o = match.Objectives;
            var layout = match.Layout;
            float floor = match.FloorY;
            // Flags face along the line between the bases, so both sides see their cloth.
            V3 line = layout.BravoBase - layout.AlphaBase;
            var facing = SharedOrigin.ToWorld(new V3(line.X, 0f, line.Z).Length > 0.01f ? Quaternion.LookRotation(new Vector3(line.X, 0f, line.Z)) : Quaternion.identity);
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
                        PlantFlag(z, OnFloor(c, floor), facing, MpFlow.ColorOf(o.ZoneOwner[z]), FlagMark.A + z);
                    }
                    break;

                case GameModeKind.CaptureTheFlag:
                    for (int t = 1; t <= 2; t++)
                    {
                        var col = MpFlow.ColorOf((Team)t);
                        bool enemy = ColorScheme.AllegianceOf((Team)t) == Allegiance.Enemy;
                        Ring(_flagRings[t], layout.BaseOf((Team)t), ObjectiveLayout.FlagRadius, floor, col, enemy);
                        if (_props == null) continue;
                        _props.ShowStand(t, OnFloor(layout.BaseOf((Team)t), floor), facing);
                        var mark = enemy ? FlagMark.Enemy : FlagMark.Ally;
                        Vector3 foot = OnFloor(o.FlagPos[t], floor);
                        if (o.Flag[t] == FlagState.AtBase) _props.ShowFlag(t, OnFloor(layout.BaseOf((Team)t), floor), facing, col, mark);
                        else if (o.Flag[t] == FlagState.Dropped) _props.ShowFlag(t, foot, facing * Quaternion.Euler(DroppedLean, 0f, 0f), col, mark);
                        else if (o.FlagCarrier[t] != match.Session.LocalPlayerId && match.Remotes.TryGetValue(o.FlagCarrier[t], out var who) && who.Tracked)
                        {
                            Vector3 ahead = who.DeviceForward;
                            ahead.y = 0f;
                            ahead = ahead.sqrMagnitude > 1e-4f ? ahead.normalized : Vector3.forward;
                            Vector3 back = who.DevicePosition - ahead * BackBehind;
                            back.y = who.BodyBottom.y + BackHeight;
                            // The cloth streams out behind them.
                            _props.ShowFlag(t, back, Quaternion.LookRotation(ahead) * Quaternion.Euler(-BackLean, 0f, 0f) * Quaternion.Euler(0f, -90f, 0f), col, mark);
                        }
                        else _props.HideFlagOnly(t); // on my own back, or on somebody this phone has lost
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
                        if (_props != null) _props.ShowTag(i, centre + Vector3.up * (0.015f * Mathf.Sin(Time.time * 2.1f + i)), a * Mathf.Rad2Deg, MpFlow.ColorOf(tag.VictimTeam));
                        var side = new Vector3(Mathf.Cos(a), 0f, -Mathf.Sin(a)) * TagSize;
                        // Coloured and shaped by the fallen player's team: an enemy's diamond is yours
                        // to confirm, an ally's chevron yours to deny.
                        bool ally = ColorScheme.AllegianceOf(tag.VictimTeam) == Allegiance.Ally;
                        Mark(centre + Vector3.up * TagMarkOver, side, Vector3.up * TagSize, ally, _four, 0);
                        _tags[i].SetPositions(_four);
                        _tags[i].startColor = _tags[i].endColor = MpFlow.ColorOf(tag.VictimTeam);
                        _tags[i].enabled = true;
                    }
                    if (_props != null) _props.HideTagsFrom(o.Tags.Count);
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
                        // The site's letter flies at the edge of its ring, away from the other site: the charge goes in the middle.
                        V3 out_ = c - layout.BombSites[(s + 1) % layout.BombSites.Length];
                        float l = Mathf.Max(0.01f, out_.Length);
                        PlantFlag(s, OnFloor(c + out_ * (ObjectiveLayout.SiteRadius / l), floor), facing, planted ? danger : plain, FlagMark.A + s);
                    }
                    if (_props != null) Charge(o, layout, floor, facing);
                    break;
            }
        }

        private void PlantFlag(int i, Vector3 foot, Quaternion facing, Color colour, FlagMark mark)
        {
            if (_props == null) return;
            _props.ShowStand(i, foot, facing);
            _props.ShowFlag(i, foot, facing, colour, mark);
        }

        private void Charge(ObjectiveState o, ObjectiveLayout layout, float floor, Quaternion facing)
        {
            // The host's word on the fuse comes ten times a second; between two of them it burns on here.
            if (o.RoundSecondsLeft != _fuseHeard) { _fuseHeard = o.RoundSecondsLeft; _fuseAt = Time.time; }
            if (_wasPlanted && !o.Planted)
            {
                if (_blown) _blown = false;
                else if (_fuse < FuseOut && _defuse < 0.9f) _props.GoOff();
                else if (_defuse > 0.5f) _props.Dead();
                else _props.HideCharge(); // the round was won another way and the next one begins
            }
            _wasPlanted = o.Planted;
            bool here = o.PlantSite >= 0 && o.PlantSite < layout.BombSites.Length;
            Vector3 at = here ? OnFloor(layout.BombSites[o.PlantSite], floor) : default;
            if (o.Planted && here)
            {
                float left = _fuseHeard - (Time.time - _fuseAt);
                _fuse = Mathf.Max(0f, left);
                _defuse = o.DefuseProgress;
                if (_blown) return;
                _props.Tick(at, facing, _fuse);
                // A round already won leaves it planted, and nobody tells the phones when its time is up.
                if (_fuseHeard > 0f || Time.time - _fuseAt < 0.5f) return;
                _blown = true;
                _props.GoOff();
            }
            else if (here && o.PlantProgress > 0.01f) _props.SetDown(at, facing, o.PlantProgress);
            else _props.NoCharge();
        }

        private static Vector3 OnFloor(V3 shared, float floor) => SharedOrigin.ToWorld(new Vector3(shared.X, floor, shared.Z));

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
