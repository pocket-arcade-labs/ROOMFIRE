using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    public sealed class Mp4ChaptersTests
    {
        private string _path;

        [SetUp] public void SetUp() => _path = Path.Combine(Path.GetTempPath(), "rf_" + Guid.NewGuid().ToString("N") + ".mp4");
        [TearDown] public void TearDown() { if (File.Exists(_path)) File.Delete(_path); }

        private static byte[] Box(string type, params byte[][] parts)
        {
            var body = parts.SelectMany(p => p).ToArray();
            int n = body.Length + 8;
            return new[] { (byte)(n >> 24), (byte)(n >> 16), (byte)(n >> 8), (byte)n }.Concat(Encoding.ASCII.GetBytes(type)).Concat(body).ToArray();
        }

        private static List<(string Type, byte[] Body)> Boxes(byte[] b)
        {
            var list = new List<(string, byte[])>();
            for (int at = 0; at + 8 <= b.Length;)
            {
                int n = (b[at] << 24) | (b[at + 1] << 16) | (b[at + 2] << 8) | b[at + 3];
                list.Add((Encoding.ASCII.GetString(b, at + 4, 4), b.Skip(at + 8).Take(n - 8).ToArray()));
                at += n;
            }
            return list;
        }

        private static readonly byte[] Data = { 1, 2, 3, 4, 5 }, Header = { 9, 9 }, Place = { 7, 7, 7 };

        private static List<Mp4Chapters.Chapter> Two => new List<Mp4Chapters.Chapter>
        {
            new Mp4Chapters.Chapter { Time = 0, Title = "Start" }, new Mp4Chapters.Chapter { Time = 61.5, Title = "Kill 1" },
        };

        [TestCase(true)]
        [TestCase(false)]
        public void TheListGoesInAndNothingElseMoves(bool indexFirst)
        {
            byte[] moov = Box("moov", Box("mvhd", Header), Box("udta", Box("loci", Place))), mdat = Box("mdat", Data);
            var before = indexFirst ? Box("ftyp").Concat(moov).Concat(mdat).ToArray() : Box("ftyp").Concat(mdat).Concat(moov).ToArray();
            File.WriteAllBytes(_path, before);
            Assert.That(Mp4Chapters.Write(_path, Two), Is.True);
            var after = File.ReadAllBytes(_path);
            var top = Boxes(after);
            Assert.That(top.Count(b => b.Type == "moov"), Is.EqualTo(1));
            Assert.That(top.Last().Type, Is.EqualTo("moov"));
            // The sound and the pictures are found by their place in the file: that must not change.
            int data = Encoding.ASCII.GetString(before).IndexOf("mdat", StringComparison.Ordinal);
            Assert.That(after.Skip(data).Take(4 + Data.Length), Is.EqualTo(before.Skip(data).Take(4 + Data.Length)));
            var index = Boxes(top.Last().Body);
            Assert.That(index.Single(b => b.Type == "mvhd").Body, Is.EqualTo(Header));
            var user = Boxes(index.Single(b => b.Type == "udta").Body);
            Assert.That(user.Single(b => b.Type == "loci").Body, Is.EqualTo(Place));
            var list = user.Single(b => b.Type == "chpl").Body;
            Assert.That(list[8], Is.EqualTo(2));
            long second = 0;
            for (int i = 0; i < 8; i++) second = (second << 8) | list[9 + 8 + 1 + 5 + i];
            Assert.That(second, Is.EqualTo(615000000L));
            Assert.That(Encoding.UTF8.GetString(list, list.Length - 6, 6), Is.EqualTo("Kill 1"));
        }

        [Test]
        public void ASecondListTakesTheFirstOnesPlace()
        {
            File.WriteAllBytes(_path, Box("ftyp").Concat(Box("mdat", Data)).Concat(Box("moov", Box("mvhd", Header))).ToArray());
            Assert.That(Mp4Chapters.Write(_path, Two), Is.True);
            Assert.That(Mp4Chapters.Write(_path, Two), Is.True);
            var user = Boxes(Boxes(Boxes(File.ReadAllBytes(_path)).Last().Body).Single(b => b.Type == "udta").Body);
            Assert.That(user.Count(b => b.Type == "chpl"), Is.EqualTo(1));
        }

        [Test]
        public void AFileItCannotReadStaysAsItWas()
        {
            var odd = Box("ftyp").Concat(new byte[] { 0, 0, 0, 0 }).Concat(Encoding.ASCII.GetBytes("mdat")).Concat(Data).ToArray();
            File.WriteAllBytes(_path, odd);
            Assert.That(Mp4Chapters.Write(_path, Two), Is.False);
            Assert.That(File.ReadAllBytes(_path), Is.EqualTo(odd));
        }
    }
}
