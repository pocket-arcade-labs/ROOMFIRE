using System;
using System.Collections;
using NUnit.Framework;
using Roomfire.CameraRig;
using Roomfire.Core;
using Roomfire.Multiplayer;
using UnityEngine;
using UnityEngine.TestTools;

namespace Roomfire.Tests.Art
{
    /// <summary>
    /// The sync code on a host's phone in the room, seen by a guest's camera: the game's own finder says where it hangs
    /// and which way it faces, in the room, whichever way round the guest holds the phone (DECISIONS 150).
    /// </summary>
    public sealed class SyncCodeTests : ArtScene
    {
        private Transform _code;

        protected override void Dress(Transform root)
        {
            // The game draws the code at the size of the screen's own points; here it is seen from afar, so it is smoothed.
            var drawn = OriginMarker.Texture;
            var tex = Keep(new Texture2D(drawn.width, drawn.height, TextureFormat.RGBA32, true) { filterMode = FilterMode.Trilinear, anisoLevel = 8, wrapMode = TextureWrapMode.Clamp });
            tex.SetPixels32(drawn.GetPixels32());
            tex.Apply(true);
            _code = new GameObject("host's phone").transform;
            _code.SetParent(root, false);
            Plate("glass", null, new Color(0.01f, 0.01f, 0.012f), new Vector2(0.152f, 0.074f), 0.002f);
            Plate("page", null, Color.white, new Vector2(0.142f, 0.066f), 0.001f);
            Plate("code", tex, Color.white, new Vector2(OriginMarker.ScreenWidthMeters, OriginMarker.ScreenWidthMeters), 0f);
        }

        /// <summary>A flat picture on the phone, <paramref name="behind"/> its front. Its front is what is seen along its forward.</summary>
        private void Plate(string name, Texture2D picture, Color color, Vector2 size, float behind)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = name;
            go.layer = Layers.Room;
            go.transform.SetParent(_code, false);
            go.transform.localPosition = new Vector3(0f, 0f, behind);
            go.transform.localScale = new Vector3(size.x, size.y, 1f);
            var m = Keep(new Material(Shader.Find(RuntimeMaterials.UnlitShader)));
            m.SetColor("_BaseColor", color);
            if (picture != null) m.SetTexture("_BaseMap", picture);
            go.GetComponent<MeshRenderer>().sharedMaterial = m;
        }

        [UnityTest]
        public IEnumerator TheCodeIsFoundWhereItHangs()
        {
            yield return null;
            var finder = new MarkerFinder();
            var hangs = new Vector3(0.2f, 1.25f, 1.1f);
            // The host leans the phone back, turns it aside and holds it askew; the guest looks from in front, the side and above.
            var phones = new[] { new Vector3(0f, 0f, 0f), new Vector3(25f, 20f, 0f), new Vector3(35f, -30f, 8f), new Vector3(70f, 10f, -5f) };
            var looks = new[] { new Vector3(0.03f, 0.05f, -0.22f), new Vector3(0.12f, 0.12f, -0.30f), new Vector3(-0.10f, 0.25f, -0.22f) };
            int shot = 0;
            foreach (var tilt in phones)
                foreach (var from in looks)
                {
                    _code.SetPositionAndRotation(hangs, Quaternion.Euler(tilt));
                    // Not in the middle of the picture, and the guest's phone not level.
                    Aim(hangs + from, hangs + new Vector3(0.02f, -0.015f, 0f));
                    Eye.transform.Rotate(0f, 0f, 7f, Space.Self);
                    string what = "phone " + tilt + ", seen from " + from;
                    var luma = Luma(out int w, out int h);
                    if (shot++ == 5) Capture("sync_code.png");
                    double f = h * 0.5 / Math.Tan(Eye.fieldOfView * 0.5 * Math.PI / 180.0);
                    foreach (int turn in new[] { 0, 180 })
                    {
                        if (turn == 180) Array.Reverse(luma); // the other way round, the sensor's picture is upside down
                        Assert.IsTrue(finder.Find(luma, w, h), what + ", turn " + turn + ": not found");
                        Assert.IsTrue(MarkerPose.Solve(finder.X, finder.Y, f, f, w * 0.5, h * 0.5, OriginMarker.ScreenWidthMeters, out var pose), what + ", turn " + turn + ": no pose");
                        MarkerSight.Place(pose, new Pose(Eye.transform.position, Eye.transform.rotation), turn, out var at, out var right, out var up);
                        Assert.Less(Vector3.Distance(at, hangs), 0.006f, what + ", turn " + turn + ": its place");
                        Assert.Less(Vector3.Angle(right, _code.right), 3f, what + ", turn " + turn + ": its right-hand edge");
                        Assert.Less(Vector3.Angle(up, _code.up), 3f, what + ", turn " + turn + ": its top");
                        Assert.Less(Vector3.Angle(Vector3.Cross(up, right), -_code.forward), 3f, what + ", turn " + turn + ": the way it faces");
                    }
                }
        }
    }
}
