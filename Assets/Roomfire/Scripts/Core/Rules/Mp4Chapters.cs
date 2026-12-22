using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Roomfire.Core
{
    /// <summary>
    /// Writes a chapter list into a finished MP4 (moov/udta/chpl, the form ffmpeg writes), so the kills of a
    /// recorded match can be jumped to in a player or an editor. The pictures and the sound are not touched.
    /// </summary>
    public static class Mp4Chapters
    {
        public struct Chapter
        {
            public double Time;
            public string Title;
        }

        private const int MaxChapters = 255, MaxTitleBytes = 255, MaxIndexBytes = 64 << 20;

        /// <summary>False, with the file as it was, when it has no index this can extend.</summary>
        public static bool Write(string path, IReadOnlyList<Chapter> chapters)
        {
            if (chapters == null || chapters.Count == 0) return false;
            using (var f = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
            {
                if (!FindMoov(f, out long at, out int size)) return false;
                var moov = new byte[size];
                f.Position = at;
                if (!Fill(f, moov, size)) return false;
                var index = WithChapters(moov, chapters);
                if (index == null) return false;
                // The new index goes to the end and only then is the old one struck out: a file cut short in between still plays.
                long end = f.Length;
                try
                {
                    f.Position = end;
                    f.Write(index, 0, index.Length);
                    f.Flush(true);
                }
                catch (IOException)
                {
                    f.SetLength(end);
                    throw;
                }
                f.Position = at + 4;
                f.Write(Encoding.ASCII.GetBytes("free"), 0, 4);
                f.Flush(true);
                return true;
            }
        }

        private static bool FindMoov(FileStream f, out long at, out int size)
        {
            var head = new byte[16];
            at = 0;
            size = 0;
            while (at + 8 <= f.Length)
            {
                f.Position = at;
                if (!Fill(f, head, 8)) return false;
                long n = U32(head, 0);
                bool moov = Is(head, 4, "moov");
                if (n == 1 && Fill(f, head, 8)) n = ((long)U32(head, 0) << 32) | U32(head, 4); // a 64-bit size follows
                else if (n < 8) return false; // 0: this box runs to the end, so nothing may follow it
                else if (moov)
                {
                    size = (int)Math.Min(n, int.MaxValue);
                    return n <= MaxIndexBytes && at + n <= f.Length;
                }
                if (n < 8) return false;
                at += n;
            }
            return false;
        }

        /// <summary>A copy of a moov box with the list in its udta box, in place of one that was there.</summary>
        private static byte[] WithChapters(byte[] moov, IReadOnlyList<Chapter> chapters)
        {
            var body = new MemoryStream(moov.Length + 4096);
            var user = new MemoryStream();
            for (int at = 8; at + 8 <= moov.Length;)
            {
                long n = U32(moov, at);
                if (n < 8 || at + n > moov.Length) return null;
                if (!Is(moov, at + 4, "udta")) body.Write(moov, at, (int)n);
                else
                    for (int k = at + 8; k + 8 <= at + n;)
                    {
                        long m = U32(moov, k);
                        if (m < 8 || k + m > at + n) break; // a closing zero is allowed here
                        if (!Is(moov, k + 4, "chpl")) user.Write(moov, k, (int)m);
                        k += (int)m;
                    }
                at += (int)n;
            }
            Box(user, "chpl", List(chapters));
            Box(body, "udta", user.ToArray());
            var all = new MemoryStream((int)body.Length + 8);
            Box(all, "moov", body.ToArray());
            return all.ToArray();
        }

        private static byte[] List(IReadOnlyList<Chapter> chapters)
        {
            var s = new MemoryStream();
            int n = Math.Min(MaxChapters, chapters.Count);
            Put(s, 1, 1); // version
            Put(s, 0, 7); // flags, reserved
            Put(s, n, 1);
            for (int i = 0; i < n; i++)
            {
                var title = Encoding.UTF8.GetBytes(chapters[i].Title ?? "");
                int length = Math.Min(title.Length, MaxTitleBytes);
                while (length > 0 && length < title.Length && (title[length] & 0xC0) == 0x80) length--; // never half a letter
                Put(s, (long)Math.Round(Math.Max(0.0, chapters[i].Time) * 10000000.0), 8);
                Put(s, length, 1);
                s.Write(title, 0, length);
            }
            return s.ToArray();
        }

        private static void Box(Stream s, string type, byte[] body)
        {
            Put(s, body.Length + 8, 4);
            s.Write(Encoding.ASCII.GetBytes(type), 0, 4);
            s.Write(body, 0, body.Length);
        }

        private static void Put(Stream s, long v, int bytes)
        {
            for (int i = bytes - 1; i >= 0; i--) s.WriteByte((byte)(i > 7 ? 0 : v >> (8 * i)));
        }

        private static bool Fill(Stream s, byte[] to, int count)
        {
            int n = 0;
            while (n < count)
            {
                int got = s.Read(to, n, count - n);
                if (got <= 0) return false;
                n += got;
            }
            return true;
        }

        private static uint U32(byte[] b, int at) => ((uint)b[at] << 24) | ((uint)b[at + 1] << 16) | ((uint)b[at + 2] << 8) | b[at + 3];
        private static bool Is(byte[] b, int at, string type) => b[at] == type[0] && b[at + 1] == type[1] && b[at + 2] == type[2] && b[at + 3] == type[3];
    }
}
