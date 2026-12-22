"""
One review sheet per rebuilt weapon for docs/art/turntables: the studio picture (weapon_shots.py beauty) over the
first-person pictures at the hip and aimed (fp_preview.py).

    python3 tools/art/turntable_sheet.py <beauty.png> <hip.jpg> <aim.jpg> <out.jpg>
"""
import sys

from PIL import Image

W = 1920
top, hip, aim = (Image.open(p).convert("RGB") for p in sys.argv[1:4])
top = top.resize((W, round(top.height * W / top.width)), Image.LANCZOS)
half = [p.resize((W // 2 - 2, round(p.height * (W // 2 - 2) / p.width)), Image.LANCZOS) for p in (hip, aim)]
sheet = Image.new("RGB", (W, top.height + 4 + half[0].height), (10, 11, 12))
sheet.paste(top, (0, 0))
sheet.paste(half[0], (0, top.height + 4))
sheet.paste(half[1], (W // 2 + 2, top.height + 4))
sheet.save(sys.argv[4], quality=88)
