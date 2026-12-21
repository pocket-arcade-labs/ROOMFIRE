using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    /// <summary>The device telemetry log and its JSON export (DECISIONS 99).</summary>
    public class PerfTelemetryTests
    {
        [Test]
        public void EveryColumnRoundTrips()
        {
            var s = TelemetrySample.Empty;
            for (int c = 0; c < PerfTelemetry.Columns.Length; c++)
                Assert.That(float.IsNaN(PerfTelemetry.Get(s, c)) || c == 25 || c == 26, Is.True, PerfTelemetry.Columns[c]);
            for (int c = 0; c < PerfTelemetry.Columns.Length; c++) PerfTelemetry.Set(ref s, c, c == 25 ? 2 : c + 0.5f);
            for (int c = 0; c < PerfTelemetry.Columns.Length; c++)
            {
                float want = c == 25 ? 2f : c == 26 ? 26f : c + 0.5f;
                Assert.That(PerfTelemetry.Get(s, c), Is.EqualTo(want), PerfTelemetry.Columns[c]);
            }
            Assert.That(s.Source, Is.EqualTo(LevelSource.Brightness));
            Assert.That(new HashSet<string>(PerfTelemetry.Columns).Count, Is.EqualTo(PerfTelemetry.Columns.Length));
        }

        [Test]
        public void RingKeepsTheNewestSecondsInOrder()
        {
            var log = new PerfTelemetry(3);
            for (int i = 0; i < 5; i++)
            {
                var s = TelemetrySample.Empty;
                s.Time = i;
                log.Add(s);
            }
            Assert.That(log.Count, Is.EqualTo(3));
            Assert.That(log[0].Time, Is.EqualTo(2f));
            Assert.That(log[2].Time, Is.EqualTo(4f));
            Assert.That(log.Latest.Time, Is.EqualTo(4f));
            log.Clear();
            Assert.That(log.Count, Is.EqualTo(0));
            Assert.That(float.IsNaN(log.Latest.Time), Is.True);
        }

        [Test]
        public void JsonParsesWithNullsForUnreported()
        {
            var log = new PerfTelemetry(10);
            var a = TelemetrySample.Empty;
            a.Time = 1f; a.Fps = 59.94f; a.Lumens = 812f; a.Source = LevelSource.Lumens; a.Level = 0.812f;
            log.Add(a);
            var b = a;
            b.Time = 2f;
            log.Add(b);
            var sb = new StringBuilder();
            log.WriteJson(sb, new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("device", "iPhone13,2 \"test\""),
                new KeyValuePair<string, string>("tier", "High"),
            });
            var root = JsonLite.Parse(sb.ToString());
            Assert.That(JsonLite.Get(root, "format"), Is.EqualTo(PerfTelemetry.Format));
            Assert.That(JsonLite.Get(root, "device"), Is.EqualTo("iPhone13,2 \"test\""));
            var columns = JsonLite.AsArray(JsonLite.Get(root, "columns"));
            Assert.That(columns.Count, Is.EqualTo(PerfTelemetry.Columns.Length));
            var rows = JsonLite.AsArray(JsonLite.Get(root, "samples"));
            Assert.That(rows.Count, Is.EqualTo(2));
            var row = JsonLite.AsArray(rows[1]);
            Assert.That(row.Count, Is.EqualTo(PerfTelemetry.Columns.Length));
            Assert.That((double)row[0], Is.EqualTo(2.0));
            Assert.That((double)row[1], Is.EqualTo(59.94).Within(1e-9));
            Assert.That((double)row[columns.IndexOf("lumens")], Is.EqualTo(812.0));
            Assert.That((double)row[columns.IndexOf("source")], Is.EqualTo((double)LevelSource.Lumens));
            Assert.That(row[columns.IndexOf("gpuMs")], Is.Null);
        }

        [Test]
        public void AccumulatorAveragesTheSecond()
        {
            var acc = new FrameAccumulator();
            for (int i = 0; i < 60; i++) acc.AddFrame(1f / 60f, 12.0, 10.0, 6.0, i < 30 ? 8.0 : 0.0);
            acc.AddFrame(0.05f, 0.0, 0.0, 0.0, 0.0);   // a hitch with no timing
            var s = TelemetrySample.Empty;
            acc.Flush(ref s);
            Assert.That(s.Fps, Is.EqualTo(61f / (1f + 0.05f)).Within(1e-3f));
            Assert.That(s.FrameMsMax, Is.EqualTo(50f).Within(1e-3f));
            Assert.That(s.CpuMs, Is.EqualTo(12f).Within(1e-4f));
            Assert.That(s.CpuMainMs, Is.EqualTo(10f).Within(1e-4f));
            Assert.That(s.GpuMs, Is.EqualTo(8f).Within(1e-4f));
            Assert.That(acc.Frames, Is.EqualTo(0));
            var t = TelemetrySample.Empty;
            acc.Flush(ref t);
            Assert.That(float.IsNaN(t.Fps) && float.IsNaN(t.GpuMs), Is.True);
        }

        [Test]
        public void AccumulatorCountsHitchesAgainstTheTarget()
        {
            var acc = new FrameAccumulator();
            for (int i = 0; i < 50; i++) acc.AddFrame(1f / 60f, 0, 0, 0, 0, 60f);
            for (int i = 0; i < 5; i++) acc.AddFrame(1f / 30f, 0, 0, 0, 0, 60f);   // 33 ms: over 1.5 x 16.7
            acc.AddFrame(0.024f, 0, 0, 0, 0, 60f);                                   // 24 ms: under 25 ms
            var s = TelemetrySample.Empty;
            acc.Flush(ref s);
            Assert.That(s.Hitches, Is.EqualTo(5f));
            // At a 30 fps target, 33 ms frames are on time.
            for (int i = 0; i < 10; i++) acc.AddFrame(1f / 30f, 0, 0, 0, 0, 30f);
            acc.Flush(ref s);
            Assert.That(s.Hitches, Is.EqualTo(0f));
            acc.Flush(ref s);
            Assert.That(float.IsNaN(s.Hitches), Is.True);
        }

        [Test]
        public void AccumulatorCountsLateFramesAndThePacingSpread()
        {
            var acc = new FrameAccumulator();
            // 16.7 and 33.3 ms in turn at a 60 fps target: 40 fps, every long frame late (over 20 ms)
            // and a hitch (over 25 ms), and a spread of 8.3 ms round the 25 ms mean.
            for (int i = 0; i < 20; i++)
            {
                acc.AddFrame(1f / 60f, 0, 0, 0, 0, 60f);
                acc.AddFrame(1f / 30f, 0, 0, 0, 0, 60f);
            }
            var s = TelemetrySample.Empty;
            acc.Flush(ref s);
            Assert.That(s.Fps, Is.EqualTo(40f).Within(0.01f));
            Assert.That(s.LateFrames, Is.EqualTo(20f));
            Assert.That(s.Hitches, Is.EqualTo(20f));
            Assert.That(s.FrameMsSd, Is.EqualTo(8.333f).Within(0.01f));
            // 22 ms frames miss a 60 Hz slot without being hitches; even 16.7 ms frames spread nothing.
            for (int i = 0; i < 10; i++) acc.AddFrame(0.022f, 0, 0, 0, 0, 60f);
            for (int i = 0; i < 30; i++) acc.AddFrame(1f / 60f, 0, 0, 0, 0, 60f);
            acc.Flush(ref s);
            Assert.That(s.LateFrames, Is.EqualTo(10f));
            Assert.That(s.Hitches, Is.EqualTo(0f));
            for (int i = 0; i < 60; i++) acc.AddFrame(1f / 60f, 0, 0, 0, 0, 60f);
            acc.Flush(ref s);
            Assert.That(s.LateFrames, Is.EqualTo(0f));
            Assert.That(s.FrameMsSd, Is.EqualTo(0f).Within(0.01f));
            // At a 30 fps target 33 ms is on time; frames without a target count no late frames.
            for (int i = 0; i < 30; i++) acc.AddFrame(1f / 30f, 0, 0, 0, 0, 30f);
            acc.Flush(ref s);
            Assert.That(s.LateFrames, Is.EqualTo(0f));
            acc.AddFrame(0.05f, 0, 0, 0, 0);
            acc.AddFrame(0.05f, 0, 0, 0, 0);
            acc.Flush(ref s);
            Assert.That(float.IsNaN(s.LateFrames), Is.True);
            acc.Flush(ref s);
            Assert.That(float.IsNaN(s.FrameMsSd), Is.True);
        }

        [Test]
        public void TimeKeepsItsSecondsInALongSoak()
        {
            var log = new PerfTelemetry(2);
            var a = TelemetrySample.Empty;
            a.Time = 12345.6f;
            log.Add(a);
            var sb = new StringBuilder();
            log.WriteJson(sb, null);
            var row = JsonLite.AsArray(JsonLite.AsArray(JsonLite.Get(JsonLite.Parse(sb.ToString()), "samples"))[0]);
            Assert.That((double)row[0], Is.EqualTo(12345.6).Within(0.05));
            Assert.That(sb.ToString(), Does.Not.Contain("E+"));
        }

        [Test]
        public void LogLineNamesTheSource()
        {
            var s = TelemetrySample.Empty;
            s.Source = LevelSource.MainLight; s.Level = 0.7f;
            var sb = new StringBuilder();
            PerfTelemetry.AppendLine(sb, s);
            string line = sb.ToString();
            Assert.That(line, Does.StartWith("[ROOMFIRE] telemetry"));
            Assert.That(line, Does.Contain("src=main-light"));
            Assert.That(line, Does.Contain("level=0.70/-"));
        }
    }
}
