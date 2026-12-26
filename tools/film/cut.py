"""Cuts the film for the store pages from the scenes that the game played for the camera (.github/workflows/film.yml):

    python3 tools/film/cut.py --scenes FOLDER --out FILE.mp4

Every cut falls on a beat of the recap's music (110 a minute, tools/audio/music.py), which lies under the game's own sound
and makes way for it. Needs ffmpeg.
"""
import argparse
import pathlib
import subprocess

HERE = pathlib.Path(__file__).resolve().parent
MUSIC = HERE.parent.parent / "Assets/Roomfire/Resources/Music/Recap.wav"
RATE, BEAT = 30, 60 / 110

# The scene, where it begins in it (s), and for how many beats it stays.
CUT = [
    ("hands", 0.2, 4),
    ("hands", 5.2, 4),
    ("wall", 0.0, 10),
    ("sights", 1.0, 6),
    ("breacher", 0.0, 14),
    ("crowd", 2.0, 10),
    ("home", 0.0, 4),
]
# The music's bars, counted from 0: the rhythm alone, the drop, the break, the drop again, and its last stroke.
BARS = [(0, 6), (10, 16), (20, 21)]
TAIL = 0.35  # what was just heard rings on over the cut (s)
END = 0.7    # and the last picture stays while the music goes (s)


def main():
    asked = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    asked.add_argument("--scenes", type=pathlib.Path, required=True)
    asked.add_argument("--out", type=pathlib.Path, required=True)
    asked.add_argument("--quality", default="18", help="x264's crf: less is better and larger")
    asked = asked.parse_args()

    beats = sum(n for _, _, n in CUT)
    assert beats == 4 * sum(b - a for a, b in BARS), "the pictures and the music are not equally long"
    names = sorted({name for name, _, _ in CUT})
    call = ["ffmpeg", "-v", "error", "-y"]
    for name in names:
        call += ["-i", str(asked.scenes / (name + ".mov"))]
    call += ["-i", str(MUSIC)]
    uses = {name: sum(n == name for n, _, _ in CUT) for name in names}
    graph = []
    for i, name in enumerate(names):
        k = uses[name]
        graph.append(f"[{i}:v]split={k}" + "".join(f"[v_{name}{j}]" for j in range(k)))
        graph.append(f"[{i}:a]aresample=48000,asplit={k}" + "".join(f"[a_{name}{j}]" for j in range(k)))

    at, seen, taken = 0, [], dict.fromkeys(names, 0)
    for n, (name, since, long) in enumerate(CUT):
        first, last = round(at * BEAT * RATE), round((at + long) * BEAT * RATE)
        at += long
        frames, start, last_one = last - first, round(since * RATE), n == len(CUT) - 1
        j = taken[name]
        taken[name] += 1
        if last_one:
            frames += round(END * RATE)
        graph.append(f"[v_{name}{j}]trim=start_frame={start}:end_frame={start + frames},setpts=PTS-STARTPTS" +
                     (f",tpad=stop_mode=clone:stop_duration=9,trim=end_frame={frames},setpts=PTS-STARTPTS" if last_one else "") + f"[p{n}]")
        long = frames / RATE + (0 if last_one else TAIL)
        graph.append(f"[a_{name}{j}]atrim=start={start / RATE}:duration={long},asetpts=PTS-STARTPTS,afade=t=in:d=0.008,"
                     f"afade=t=out:st={long - TAIL}:d={TAIL},adelay={round(first / RATE * 48000)}S:all=1[s{n}]")
        seen.append((name, first, frames))
    total = seen[-1][1] + seen[-1][2]
    graph.append("".join(f"[p{n}]" for n in range(len(CUT))) + f"concat=n={len(CUT)}:v=1,fade=t=out:st={total / RATE - 0.4}:d=0.4[picture]")
    graph.append("".join(f"[s{n}]" for n in range(len(CUT))) + f"amix=inputs={len(CUT)}:normalize=0:duration=longest,asplit=2[game][key]")

    parts = len(BARS)
    graph.append(f"[{len(names)}:a]asplit={parts}" + "".join(f"[m{i}]" for i in range(parts)))
    for i, (a, b) in enumerate(BARS):
        graph.append(f"[m{i}]atrim=start={a * 4 * BEAT}:duration={(b - a) * 4 * BEAT},asetpts=PTS-STARTPTS,afade=t=in:d=0.004[n{i}]")
    graph.append("".join(f"[n{i}]" for i in range(parts)) + f"concat=n={parts}:v=0:a=1,volume=0.62[music]")
    graph.append("[music][key]sidechaincompress=threshold=0.05:ratio=3:attack=4:release=220[under]")
    graph.append(f"[game][under]amix=inputs=2:normalize=0:duration=longest,alimiter=limit=0.84:level=disabled,apad,"
                 f"atrim=duration={total / RATE},afade=t=out:st={total / RATE - 0.6}:d=0.6[sound]")
    call += ["-filter_complex", ";".join(graph), "-map", "[picture]", "-map", "[sound]",
             "-r", str(RATE), "-c:v", "libx264", "-profile:v", "high", "-level", "4.0", "-preset", "slow", "-crf", asked.quality,
             "-maxrate", "12M", "-bufsize", "24M", "-pix_fmt", "yuv420p", "-color_range", "tv", "-colorspace", "bt709",
             "-color_primaries", "bt709", "-color_trc", "bt709", "-c:a", "aac", "-b:a", "256k", "-ar", "48000",
             "-movflags", "+faststart", str(asked.out)]
    subprocess.run(call, check=True)
    for name, first, frames in seen:
        print(f"{first / RATE:6.2f} s  {name}, {frames / RATE:.2f} s")


if __name__ == "__main__":
    main()
