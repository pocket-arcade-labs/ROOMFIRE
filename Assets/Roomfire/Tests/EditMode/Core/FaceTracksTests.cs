using System;
using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    public class FaceTracksTests
    {
        private const float Aspect = 16f / 9f;
        private const double Look = 0.1; // the exporter looks at every third frame of thirty
        private readonly FrameRect[] _covers = new FrameRect[8];

        /// <summary>A face 0.1 of the frame high around a point.</summary>
        private static FrameRect Face(double x, double y, float h = 0.1f)
        {
            float w = h * 0.8f / Aspect;
            return new FrameRect((float)x - w / 2, (float)y - h / 2, w, h);
        }

        /// <summary>Is the whole face (the ellipse in its box) under the part of some cover that is not soft?</summary>
        private bool Covered(int count, FrameRect face)
        {
            for (int c = 0; c < count; c++)
            {
                var r = _covers[c];
                bool all = true;
                for (int i = 0; i < 24 && all; i++)
                {
                    double a = i * Math.PI / 12;
                    double x = face.X + face.W * (0.5 + 0.5 * Math.Cos(a)), y = face.Y + face.H * (0.5 + 0.5 * Math.Sin(a));
                    double u = (x - r.X) / r.W * 2 - 1, v = (y - r.Y) / r.H * 2 - 1;
                    all = Math.Sqrt(u * u + v * v) <= FaceTracks.Solid;
                }
                if (all) return true;
            }
            return false;
        }

        [Test]
        public void AStillFace_IsCoveredFromBeforeItIsFoundUntilAfterItIsLost()
        {
            var tracks = new FaceTracks(Aspect);
            for (int i = 0; i <= 10; i++) tracks.Add(2.0 + i * Look, new[] { Face(0.4, 0.5) }, 1);
            Assert.AreEqual(1, tracks.Count);
            for (double t = 1.71; t < 3.49; t += 1.0 / 30) Assert.IsTrue(Covered(tracks.At(t, _covers), Face(0.4, 0.5)), "at " + t);
            Assert.AreEqual(0, tracks.At(1.65, _covers));
            Assert.AreEqual(0, tracks.At(3.55, _covers));
        }

        [TestCase(0.5)]  // someone runs past
        [TestCase(1.2)]  // the phone is turned quickly
        public void AMovingFace_IsCoveredOnEveryFrameBetweenLooks(double speed)
        {
            var tracks = new FaceTracks(Aspect);
            double X(double t) => 0.1 + speed * t;
            double end = 0.8 / speed;
            for (double t = 0; t <= end; t += Look) tracks.Add(t, new[] { Face(X(t), 0.4) }, 1);
            Assert.AreEqual(1, tracks.Count, "one face, one track");
            for (double t = 0; t < end - Look; t += 1.0 / 30) Assert.IsTrue(Covered(tracks.At(t, _covers), Face(X(t), 0.4)), "at " + t);
        }

        [Test]
        public void AFaceMissedForAMoment_StaysCovered()
        {
            var tracks = new FaceTracks(Aspect);
            double X(double t) => 0.3 + 0.2 * t;
            for (int i = 0; i <= 20; i++)
            {
                double t = i * Look;
                bool found = i < 8 || i > 10; // turned away for 0.4 s
                tracks.Add(t, new[] { Face(X(t), 0.5) }, found ? 1 : 0);
            }
            Assert.AreEqual(1, tracks.Count);
            for (double t = 0; t < 2.0; t += 1.0 / 30) Assert.IsTrue(Covered(tracks.At(t, _covers), Face(X(t), 0.5)), "at " + t);
        }

        [Test]
        public void TwoFaces_KeepTheirOwnCovers_WhateverOrderTheyAreFoundIn()
        {
            var tracks = new FaceTracks(Aspect);
            for (int i = 0; i <= 20; i++)
            {
                double t = i * Look;
                FrameRect a = Face(0.2 + 0.1 * t, 0.4), b = Face(0.7 - 0.1 * t, 0.45, 0.14f);
                tracks.Add(t, i % 2 == 0 ? new[] { a, b } : new[] { b, a }, 2);
            }
            Assert.AreEqual(2, tracks.Count);
            for (double t = 0; t < 2.0; t += 1.0 / 30)
            {
                int n = tracks.At(t, _covers);
                Assert.AreEqual(2, n);
                Assert.IsTrue(Covered(n, Face(0.2 + 0.1 * t, 0.4)) && Covered(n, Face(0.7 - 0.1 * t, 0.45, 0.14f)), "at " + t);
            }
        }

        [Test]
        public void ACrowdLargerThanTheShaderTakes_CoversTheLargestFaces()
        {
            var tracks = new FaceTracks(Aspect);
            var faces = new FrameRect[11];
            for (int i = 0; i < faces.Length; i++) faces[i] = Face(0.05 + 0.09 * i, 0.5, 0.03f + 0.004f * i);
            tracks.Add(1.0, faces, faces.Length);
            Assert.AreEqual(_covers.Length, tracks.At(1.0, _covers));
            for (int i = 3; i < faces.Length; i++) Assert.IsTrue(Covered(_covers.Length, faces[i]), "face " + i);
        }

        [Test]
        public void NobodyThere_CoversNothing()
        {
            var tracks = new FaceTracks(Aspect);
            for (int i = 0; i < 5; i++) tracks.Add(i * Look, new FrameRect[0], 0);
            Assert.AreEqual(0, tracks.Count);
            Assert.AreEqual(0, tracks.At(0.2, _covers));
        }
    }
}
