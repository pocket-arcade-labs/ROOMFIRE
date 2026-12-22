using System;
using UnityEngine;

namespace Roomfire.Weapons
{
    /// <summary>
    /// One weapon's hand-edited look (Assets/Roomfire/WeaponSettings/&lt;Name&gt;.json): colour, size and
    /// place in the hand, on top of what the model's rig file measured. Setup Project applies it on every
    /// run after rewriting the measured values, so running it twice changes nothing. It holds no damage,
    /// fire rate or ammo: those are WeaponCatalog's. The neutral file reproduces the weapon as built.
    /// </summary>
    [Serializable]
    public sealed class WeaponSettings
    {
        [Serializable]
        public sealed class ColourBlock
        {
            public string tint = "#FFFFFF";
            public float brightness = 1f;
            public float gloss = 1f;
            public float edgeLight = 0.25f;
        }

        [Serializable]
        public sealed class HandBlock
        {
            public float rightCm, upCm, forwardCm, pitchDeg, yawDeg, rollDeg;
        }

        [Serializable]
        public sealed class AimBlock
        {
            public float forwardCm;
        }

        public string weapon;
        public ColourBlock colour = new ColourBlock();
        public float size = 1f;
        public HandBlock hand = new HandBlock();
        public AimBlock aim = new AimBlock();

        /// <summary>Reads a settings file. Missing keys keep their neutral value; values are held to the ranges in the README.</summary>
        public static WeaponSettings Parse(string json)
        {
            var s = new WeaponSettings();
            JsonUtility.FromJsonOverwrite(json, s);
            s.size = Mathf.Clamp(s.size, 0.7f, 1.3f);
            s.colour.brightness = Mathf.Clamp(s.colour.brightness, 0.25f, 3f);
            s.colour.gloss = Mathf.Clamp(s.colour.gloss, 0.3f, 1.3f);
            s.colour.edgeLight = Mathf.Clamp(s.colour.edgeLight, 0f, 2f);
            var h = s.hand;
            h.rightCm = Mathf.Clamp(h.rightCm, -20f, 20f);
            h.upCm = Mathf.Clamp(h.upCm, -20f, 20f);
            h.forwardCm = Mathf.Clamp(h.forwardCm, -20f, 20f);
            h.pitchDeg = Mathf.Clamp(h.pitchDeg, -30f, 30f);
            h.yawDeg = Mathf.Clamp(h.yawDeg, -30f, 30f);
            h.rollDeg = Mathf.Clamp(h.rollDeg, -30f, 30f);
            s.aim.forwardCm = Mathf.Clamp(s.aim.forwardCm, -10f, 20f);
            return s;
        }

        /// <summary>
        /// Applies size and place to a definition that holds the measured values. The model scales about its
        /// origin (the trigger), so its measured points scale with it; aiming, the sight line stays on the eye
        /// because only the pose's distance is free and its sideways and vertical parts scale too.
        /// </summary>
        public void ApplyTo(WeaponDefinition def)
        {
            def.ViewScale = size;
            def.MuzzleOffset *= size;
            def.EjectionPortOffset *= size;
            def.GripHandPosition *= size;
            def.SupportHandPosition *= size;
            def.AimPosition = new Vector3(def.AimPosition.x * size, def.AimPosition.y * size, def.AimPosition.z);
            // Along the sight line, which the camera looks down: camera z.
            def.AimPosition.z += aim.forwardCm * 0.01f;
            def.HipPosition += new Vector3(hand.rightCm, hand.upCm, hand.forwardCm) * 0.01f;
            def.HipRotation += new Vector3(hand.pitchDeg, hand.yawDeg, hand.rollDeg);
        }

        /// <summary>Applies the colour to the weapon's material, whose look values Setup Project has just written.</summary>
        public void ApplyTo(Material mat)
        {
            if (!ColorUtility.TryParseHtmlString(colour.tint, out var tint))
            {
                Debug.LogWarning("[ROOMFIRE] " + weapon + " settings: colour.tint '" + colour.tint + "' is not #RRGGBB; white used.");
                tint = Color.white;
            }
            float b = colour.brightness;
            mat.SetColor("_BaseColor", new Color(tint.r * b, tint.g * b, tint.b * b, 1f));
            mat.SetFloat("_Smoothness", mat.GetFloat("_Smoothness") * colour.gloss);
            if (mat.HasProperty("_RimStrength")) mat.SetFloat("_RimStrength", colour.edgeLight);
        }
    }
}
