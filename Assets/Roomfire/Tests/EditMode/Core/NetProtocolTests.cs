using System;
using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    public class NetProtocolTests
    {
        [Test]
        public void WriterAndReader_RoundTripEveryType()
        {
            var buf = new byte[128];
            var w = new ByteWriter(buf);
            w.U8((byte)NetMsg.Shot); w.Bool(true); w.U16(65000); w.I16(-1234); w.U32(0xDEADBEEF);
            w.I32(-7); w.F32(3.25f); w.F64(12345.678901); w.Vec(new V3(1.5f, -0.25f, 3f));
            w.Pose(new V3(0.1f, 1.6f, -2f), 0f, 0.7071068f, 0f, 0.7071068f); w.Str("Noa");

            var r = new ByteReader(buf, w.Length);
            Assert.That((NetMsg)r.U8(), Is.EqualTo(NetMsg.Shot));
            Assert.That(r.Bool(), Is.True);
            Assert.That(r.U16(), Is.EqualTo(65000));
            Assert.That(r.I16(), Is.EqualTo(-1234));
            Assert.That(r.U32(), Is.EqualTo(0xDEADBEEF));
            Assert.That(r.I32(), Is.EqualTo(-7));
            Assert.That(r.F32(), Is.EqualTo(3.25f));
            Assert.That(r.F64(), Is.EqualTo(12345.678901));
            var v = r.Vec();
            Assert.That(v.X, Is.EqualTo(1.5f).Within(0.001f));
            Assert.That(v.Y, Is.EqualTo(-0.25f).Within(0.001f));
            r.Pose(out var p, out _, out var qy, out _, out var qw);
            Assert.That(p.Y, Is.EqualTo(1.6f).Within(0.001f));
            Assert.That(qy, Is.EqualTo(0.7071068f).Within(0.002f));
            Assert.That(qw, Is.EqualTo(0.7071068f).Within(0.002f));
            Assert.That(r.Str(), Is.EqualTo("Noa"));
            Assert.That(r.Remaining, Is.Zero);
        }

        [Test]
        public void Writer_ThrowsOnOverflow_AndReader_OnUnderflow()
        {
            var w = new ByteWriter(new byte[3]);
            w.U16(1);
            Assert.Throws<InvalidOperationException>(() => { var ww = w; ww.U32(1); });
            var r = new ByteReader(new byte[] { 1, 2 }, 2);
            Assert.Throws<FormatException>(() => { var rr = r; rr.U32(); });
        }

        [Test]
        public void Str_CutsLongNamesOnACharacterBoundary()
        {
            var buf = new byte[64];
            var w = new ByteWriter(buf);
            w.Str("שלום-עולם-ארוך-מאוד", 9); // Hebrew letters are 2 bytes in UTF-8
            var r = new ByteReader(buf, w.Length);
            var s = r.Str();
            Assert.That(s, Is.EqualTo("שלום-")); // 4 x 2 bytes + "-" = 9
        }

        [Test]
        public void JoinCode_RoundTripsInTheTwentyLettersOfTheSmallestQrCode()
        {
            var info = new JoinInfo { Ip = "192.168.1.20", Port = 7777, Code = "K7Q2MX", Version = JoinInfo.ProtocolVersion };
            Assert.That(info.ToString(), Is.EqualTo("R6C0A801141E61K7Q2MX"));
            Assert.That(JoinInfo.TryParse(info.ToString(), out var back), Is.True);
            Assert.That(back.Ip, Is.EqualTo("192.168.1.20"));
            Assert.That(back.Port, Is.EqualTo(7777));
            Assert.That(back.Code, Is.EqualTo("K7Q2MX"));
            Assert.That(back.Version, Is.EqualTo(JoinInfo.ProtocolVersion));
        }

        [TestCase("https://example.com")]
        [TestCase("R4080808081E61K7Q2MX")]                                          // public address
        [TestCase("R4C0A801140050K7Q2MX")]                                          // privileged port
        [TestCase("R4C0A801141E61K7Q2M0")]                                          // 0 not in alphabet
        [TestCase("R0C0A801141E61K7Q2MX")]                                          // no version
        [TestCase("R4C0A8011G1E61K7Q2MX")]                                          // not hexadecimal
        [TestCase("R4 0A801141E61K7Q2MX")]
        [TestCase("X4C0A801141E61K7Q2MX")]
        [TestCase("R4C0A801141E61K7Q2MXA")]
        [TestCase("roomfire://join?ip=192.168.1.20&port=7777&code=K7Q2MX&v=3")]      // a room of an older build
        [TestCase("")]
        [TestCase(null)]
        public void JoinCode_RejectsAnythingElse(string text)
        {
            Assert.That(JoinInfo.TryParse(text, out _), Is.False);
            Assert.That(JoinInfo.IsOlder(text), Is.EqualTo(text != null && text.Contains("://join")));
        }

        [TestCase("wlan0", "192.168.1.20", 4)]
        [TestCase("en0", "10.0.0.7", 4)]
        [TestCase("bridge100", "172.20.10.1", 4)]     // an iPhone's hotspot
        [TestCase("ap_br_wlan2", "192.168.43.1", 4)]  // an Android phone's
        [TestCase("swlan0", "192.168.43.1", 4)]
        [TestCase("eth0", "192.168.1.20", 3)]
        [TestCase("en2", "169.254.12.9", 2)]          // a computer on the cable
        [TestCase("wlan0", "93.184.216.34", 0)]
        [TestCase("rmnet_data0", "10.23.4.5", 0)]
        [TestCase("ccmni1", "10.23.4.5", 0)]
        [TestCase("pdp_ip0", "10.23.4.5", 0)]
        [TestCase("utun4", "10.8.0.2", 0)]
        [TestCase("tun0", "10.8.0.2", 0)]
        [TestCase("lo", "127.0.0.1", 0)]
        public void ARoomOpensOnWifiOrAHotspot_NeverOnTheMobileNetwork(string name, string ip, int rank)
        {
            Assert.AreEqual(rank, JoinInfo.LanRank(name, ip));
        }

        [Test]
        public void NewCode_UsesTheUnambiguousAlphabet()
        {
            var rng = new Random(3);
            for (int i = 0; i < 200; i++) Assert.That(JoinInfo.IsValidCode(JoinInfo.NewCode(rng)), Is.True);
        }

        [Test]
        public void ClockSync_KeepsTheLowestRoundTripSample()
        {
            var c = new ClockSync();
            Assert.That(c.Synced, Is.False);
            // Host clock is local + 100. A slow, asymmetric sample first, then a clean 20 ms one.
            c.AddSample(10.0, 110.25, 10.3);
            c.AddSample(20.0, 120.01, 20.02);
            Assert.That(c.Synced, Is.True);
            Assert.That(c.RoundTrip, Is.EqualTo(0.02).Within(1e-9));
            Assert.That(c.HostTime(30.0), Is.EqualTo(130.0).Within(0.001));
        }

        [Test]
        public void ClockSync_StartsAnewWhenAClockMoved()
        {
            var c = new ClockSync();
            for (int i = 0; i < 8; i++) c.AddSample(10.0 + i, 110.005 + i, 10.01 + i); // 10 ms round trips
            // The phone slept for 12 s: its clock stood still while the host's went on. The first answer
            // after it, slower than all before, is believed at once.
            c.AddSample(20.0, 132.04, 20.08);
            Assert.That(c.HostTime(20.08), Is.EqualTo(132.08).Within(0.001));
            Assert.That(c.RoundTrip, Is.EqualTo(0.08).Within(1e-9));
            // A slow answer that agrees within its round trip changes nothing.
            c.AddSample(21.0, 133.02, 21.02);
            c.AddSample(22.0, 134.25, 22.3);
            Assert.That(c.RoundTrip, Is.EqualTo(0.02).Within(1e-9));
        }
    }
}
