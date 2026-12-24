"""
しゃくとりの森 — 公園のアセット生成スクリプト

しゃくとりむしから見た公園の遊具（すべり台・ブランコ・シーソー・ジャングルジム・砂場・どかん・ベンチ・
水飲み場・花だん・タイヤ・ボール・さく・街灯・クヌギの木）と、花だんの草花（チューリップ・キャベツ）を作り、
FBX を書き出します。1 単位 = しゃくとりむしの体長くらい（実物の遊具よりずっと小さく、おもちゃのような大きさ）。

使い方:
  blender -b --factory-startup --python blender/scripts/build_park_kit.py -- [fbx_out_dir] [blend_out]
"""
import math
import os
import random
import sys

import bpy
from mathutils import Matrix, Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import build_forest_kit as kit  # noqa: E402
from build_forest_kit import (MB, TAU, bark_color, build, hexc, lathe, lerp, mixc, polar_sheet, ribbon, scalec,  # noqa: E402
                              sstep, trunk_mesh, tube, uv_sphere, with_alpha)


def parse_args():
    a = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    here = os.path.dirname(os.path.abspath(__file__))
    repo = os.path.abspath(os.path.join(here, "..", ".."))
    fbx = a[0] if len(a) > 0 else os.path.join(repo, "unity", "Assets", "Art", "Models")
    blend = a[1] if len(a) > 1 else os.path.join(repo, "blender", "park_kit.blend")
    return fbx, blend


# ---------------------------------------------------------------------------
# かたい物の部品
# ---------------------------------------------------------------------------
def box(mb, c, s, col, m=None):
    """直方体（面ごとに頂点を分けて、角をくっきり）。col は色、または col(法線) -> 色"""
    c = Vector(c)
    h = Vector(s) * 0.5
    faces = [
        (Vector((1, 0, 0)), [(1, -1, -1), (1, 1, -1), (1, 1, 1), (1, -1, 1)]),
        (Vector((-1, 0, 0)), [(-1, 1, -1), (-1, -1, -1), (-1, -1, 1), (-1, 1, 1)]),
        (Vector((0, 1, 0)), [(1, 1, -1), (-1, 1, -1), (-1, 1, 1), (1, 1, 1)]),
        (Vector((0, -1, 0)), [(-1, -1, -1), (1, -1, -1), (1, -1, 1), (-1, -1, 1)]),
        (Vector((0, 0, 1)), [(-1, -1, 1), (1, -1, 1), (1, 1, 1), (-1, 1, 1)]),
        (Vector((0, 0, -1)), [(-1, 1, -1), (1, 1, -1), (1, -1, -1), (-1, -1, -1)]),
    ]
    for n, quad in faces:
        cc = col(n) if callable(col) else col
        ids = []
        for q in quad:
            p = c + Vector((q[0] * h.x, q[1] * h.y, q[2] * h.z))
            if m is not None:
                p = m @ p
            ids.append(mb.v(p, cc))
        mb.f(*ids)


def rod(mb, a, b, r, col, seg=10, caps=True):
    """丸い棒（はしはふた付き）"""
    a, b = Vector(a), Vector(b)
    cf = (lambda t, ang, p, d: col(t, p)) if callable(col) else (lambda t, ang, p, d: col)
    if caps:
        tube(mb, [a, a.lerp(b, 1e-4), b.lerp(a, 1e-4), b], [0.0, r, r, 0.0], seg, cf)
    else:
        tube(mb, [a, b], [r, r], seg, cf)


def torus(mb, R, r, colfn, seg=28, rseg=12, m=None):
    """Z 軸まわりのドーナツ。colfn(u, v, p) u=まわり, v=断面"""
    rings = []
    for i in range(seg):
        u = TAU * i / seg
        ring = []
        for j in range(rseg):
            v = TAU * j / rseg
            p = Vector(((R + r * math.cos(v)) * math.cos(u), (R + r * math.cos(v)) * math.sin(u), r * math.sin(v)))
            q = m @ p if m is not None else p
            ring.append(mb.v(q, colfn(u, v, p)))
        rings.append(ring)
    for i in range(seg):
        A, B = rings[i], rings[(i + 1) % seg]
        for j in range(rseg):
            mb.f(A[j], B[j], B[(j + 1) % rseg], A[(j + 1) % rseg])   # 面は外向き（うら返しにしない）


PAINT_RED = hexc("#e2483a")
PAINT_BLUE = hexc("#3a7fd0")
PAINT_YELLOW = hexc("#f2c232")
PAINT_GREEN = hexc("#4fb05a")
PAINT_ORANGE = hexc("#f08a2e")
STEEL = hexc("#cfd6dc")
STEEL_DARK = hexc("#8a949c")
WOOD = hexc("#b98a55")
WOOD_DARK = hexc("#8a6038")
CONCRETE = hexc("#bdb8ae")
CONCRETE_DARK = hexc("#948f86")


def lit(col, k=0.12):
    """上の面を少し明るく、下の面を少し暗く（ぬったペンキの感じ）"""
    def f(n):
        return scalec(col, 1.0 + k * n.z)
    return f


# ---------------------------------------------------------------------------
# すべり台：台（高さ 10）・はしご・ステンレスのすべる面（うしろ = -Y、すべる先 = +Y）
# ---------------------------------------------------------------------------
SLIDE_TOP = 10.0
SLIDE_RAMP_TOP = Vector((0.0, 2.3, SLIDE_TOP))       # すべる面の上のはし（まん中）
SLIDE_RAMP_LOW = Vector((0.0, 17.9, 0.55))           # 坂の下のはし
SLIDE_RAMP_END = Vector((0.0, 20.9, 0.4))            # 平らな出口の先（地面のすぐ上）
SLIDE_WIDTH = 3.6


def make_slide_frame():
    mb = MB()
    # 柱（4 本）と台
    for sx in (-1, 1):
        for sy in (-1, 1):
            rod(mb, (2.1 * sx, 2.1 * sy, 0.0), (2.1 * sx, 2.1 * sy, SLIDE_TOP + 3.0), 0.32, PAINT_RED, seg=12)
            uv_sphere(mb, Vector((2.1 * sx, 2.1 * sy, SLIDE_TOP + 3.05)), 0.42, lambda n: PAINT_YELLOW, seg=12, rings=8)
    box(mb, (0, 0, SLIDE_TOP - 0.3), (4.8, 4.8, 0.6), lit(PAINT_BLUE))
    # 手すり（横と、はしごの上は開けておく）
    for z in (SLIDE_TOP + 1.4, SLIDE_TOP + 2.6):
        for sx in (-1, 1):
            rod(mb, (2.1 * sx, -2.1, z), (2.1 * sx, 2.1, z), 0.16, PAINT_YELLOW, seg=8)
    # はしご（-Y 側。ななめ）
    top_y, bot_y = -2.4, -6.4
    for sx in (-1, 1):
        rod(mb, (1.5 * sx, top_y, SLIDE_TOP + 1.6), (1.5 * sx, bot_y, 0.0), 0.2, PAINT_GREEN, seg=10)
    n = 9
    for i in range(1, n + 1):
        t = i / (n + 1)
        y = lerp(bot_y, top_y, t) + 0.0
        z = lerp(0.0, SLIDE_TOP + 1.6, t)
        rod(mb, (-1.5, y, z), (1.5, y, z), 0.17, PAINT_YELLOW, seg=8)
    return build(mb, "Park_SlideFrame", smooth=True, sharp_deg=40)


def make_slide_ramp():
    """すべる面：U 字の溝（底は幅 3.6、両がわに低い壁）。坂から平らな出口へ"""
    mb = MB()
    path = []
    n = 26
    for i in range(n):
        t = i / (n - 1)
        if t < 0.82:
            k = t / 0.82
            p = SLIDE_RAMP_TOP.lerp(SLIDE_RAMP_LOW, k)
            # 上と下はなめらかに曲がる
            p.z += -0.35 * math.sin(math.pi * k) ** 2 * 0.0
        else:
            k = (t - 0.82) / 0.18
            p = SLIDE_RAMP_LOW.lerp(SLIDE_RAMP_END, k)
        path.append(p)
    w = SLIDE_WIDTH * 0.5
    wall = 1.0
    th = 0.25
    # 断面（左の壁の外 → 左の壁の上 → 底 → 右の壁の上 → 右の壁の外 → 下）。底はステンレス、壁はペンキ
    prof = [(-w - th, -0.3, 0), (-w - th, wall, 0), (-w, wall, 0), (-w, 0.0, 0), (-w, 0.0, 1), (w, 0.0, 1), (w, 0.0, 0),
            (w, wall, 0), (w + th, wall, 0), (w + th, -0.3, 0)]
    rows = []
    for i, p in enumerate(path):
        d = (path[min(i + 1, n - 1)] - path[max(i - 1, 0)]).normalized()
        side = Vector((1, 0, 0))
        up = side.cross(d).normalized()
        row = []
        for x, y, steel in prof:
            q = p + side * x + up * y
            shine = 0.5 + 0.5 * math.sin(i * 0.9 + x * 2.0)
            c = mixc(STEEL, hexc("#f4f8fb"), 0.5 * shine) if steel else mixc(PAINT_ORANGE, scalec(PAINT_ORANGE, 0.85), shine * 0.3)
            row.append(mb.v(q, c))
        rows.append(row)
    m = len(prof)
    for i in range(n - 1):
        A, B = rows[i], rows[i + 1]
        for j in range(m):
            k = (j + 1) % m
            mb.f(A[j], A[k], B[k], B[j])
    # 両はしのふた：U 字の断面（左の壁・底の板・右の壁）だけをふさぐ。溝の中はあけておく
    # （入り口と出口に、溝をふさぐ壁ができて、入れなくならないように）
    parts = ((0, 1, 2, 3), (0, 3, 6, 9), (6, 7, 8, 9))
    for row, first in ((rows[0], True), (rows[-1], False)):
        for quad in parts:
            ids = [row[j] for j in quad]
            if first:
                mb.f(ids[0], ids[3], ids[2], ids[1])
            else:
                mb.f(*ids)
    # 出口の下の土台（コンクリート）：出口が地面にのっている
    y0, y1 = SLIDE_RAMP_LOW.y - 0.9, SLIDE_RAMP_END.y
    box(mb, (0, (y0 + y1) * 0.5, 0.0), (SLIDE_WIDTH + 0.8, y1 - y0, 0.3), hexc("#b9b4aa"))
    # 坂を支える柱
    for t in (0.55,):
        p = SLIDE_RAMP_TOP.lerp(SLIDE_RAMP_LOW, t)
        for sx in (-1, 1):
            rod(mb, (1.4 * sx, p.y, 0.0), (1.4 * sx, p.y, p.z - 0.3), 0.22, PAINT_RED, seg=10)
    return build(mb, "Park_SlideRamp", smooth=True, sharp_deg=35)


# ---------------------------------------------------------------------------
# ブランコ：わく（幅 21・高さ 16）と、座板・くさり（くさりの上のはしが原点、下へ 13.4）
# ---------------------------------------------------------------------------
SWING_BAR = 16.0
SWING_CHAIN = 13.4


def make_swing_frame():
    mb = MB()
    for sx in (-1, 1):
        x = 10.0 * sx
        for sy in (-1, 1):
            rod(mb, (x, 4.6 * sy, 0.0), (x, 0.0, SWING_BAR + 0.2), 0.42, PAINT_BLUE, seg=12)
        rod(mb, (x, -2.4, 7.0), (x, 2.4, 7.0), 0.26, PAINT_BLUE, seg=10)
        uv_sphere(mb, Vector((x, 0.0, SWING_BAR + 0.25)), 0.75, lambda n: PAINT_RED, seg=14, rings=9)
    rod(mb, (-10.6, 0.0, SWING_BAR), (10.6, 0.0, SWING_BAR), 0.48, PAINT_YELLOW, seg=14)
    return build(mb, "Park_SwingFrame", smooth=True, sharp_deg=45)


def make_swing_seat():
    """座板（上の面が z = 0。くさりをつなぐ金具つき）"""
    mb = MB()
    box(mb, (0, 0, -0.18), (4.2, 1.7, 0.36), lit(hexc("#2f3236"), 0.2))
    box(mb, (0, 0, 0.0), (4.0, 1.5, 0.06), lit(PAINT_RED, 0.15))
    for sx in (-1, 1):
        rod(mb, (1.9 * sx, 0.0, -0.1), (1.9 * sx, 0.0, 0.5), 0.12, STEEL_DARK, seg=8)
    return build(mb, "Park_SwingSeat", smooth=True, sharp_deg=40)


def make_swing_chain():
    """くさり（上のはしが原点、まっすぐ下へ）"""
    mb = MB()
    L = SWING_CHAIN
    link = 0.7
    n = int(L / link)
    for i in range(n):
        z = -i * link - link * 0.5
        rot = Matrix.Rotation(math.pi / 2 if i % 2 else 0.0, 4, "Z") @ Matrix.Rotation(math.pi / 2, 4, "X")
        m = Matrix.Translation((0, 0, z)) @ rot @ Matrix.Diagonal((1.0, 1.6, 1.0, 1.0))
        torus(mb, 0.22, 0.07, lambda u, v, p: mixc(STEEL, STEEL_DARK, 0.5 + 0.5 * math.sin(v)), seg=10, rseg=6, m=m)
    return build(mb, "Park_SwingChain", smooth=True)


# ---------------------------------------------------------------------------
# シーソー：台と、板（板のまん中が原点、長さ 24 は X 方向）
# ---------------------------------------------------------------------------
SEESAW_PIVOT = 2.8


def make_seesaw_base():
    mb = MB()
    # 三角の台
    for sy in (-1, 1):
        y = 1.6 * sy
        rod(mb, (-1.8, y, 0.0), (0.0, y, SEESAW_PIVOT), 0.3, PAINT_GREEN, seg=10)
        rod(mb, (1.8, y, 0.0), (0.0, y, SEESAW_PIVOT), 0.3, PAINT_GREEN, seg=10)
    rod(mb, (0.0, -1.9, SEESAW_PIVOT), (0.0, 1.9, SEESAW_PIVOT), 0.32, STEEL_DARK, seg=12)
    box(mb, (0, 0, 0.1), (4.2, 4.0, 0.3), lit(CONCRETE))
    return build(mb, "Park_SeesawBase", smooth=True, sharp_deg=45)


def make_seesaw_plank():
    mb = MB()
    box(mb, (0, 0, 0.2), (24.0, 2.4, 0.42), lit(WOOD, 0.18))
    for sx in (-1, 1):
        # 座るところ（色つき）と取っ手
        box(mb, (10.0 * sx, 0, 0.44), (3.0, 2.3, 0.1), lit(PAINT_YELLOW if sx > 0 else PAINT_RED, 0.12))
        x = 7.6 * sx
        for sy in (-1, 1):
            rod(mb, (x, 0.9 * sy, 0.4), (x, 0.9 * sy, 2.4), 0.16, STEEL_DARK, seg=8)
        rod(mb, (x, -1.05, 2.4), (x, 1.05, 2.4), 0.2, PAINT_BLUE, seg=8)
        # 下のゴム（地面に当たるところ）
        box(mb, (11.4 * sx, 0, -0.15), (0.9, 1.6, 0.3), lit(hexc("#2f3236")))
    return build(kit.wood_grain(mb), "Park_SeesawPlank", smooth=True, sharp_deg=40)


# ---------------------------------------------------------------------------
# ジャングルジム：3 × 3 × 3 のます（1 ます 4、高さ 12）。段ごとに色がちがう
# ---------------------------------------------------------------------------
def make_jungle_gym():
    mb = MB()
    cell = 4.0
    n = 3
    cols = [PAINT_RED, PAINT_YELLOW, PAINT_BLUE, PAINT_GREEN]
    h = n * cell
    off = -h * 0.5
    r = 0.24
    for k in range(n + 1):
        z = k * cell
        col = cols[k % len(cols)]
        for i in range(n + 1):
            x = off + i * cell
            rod(mb, (x, off, z), (x, off + h, z), r, col, seg=8, caps=False)
            rod(mb, (off, x, z), (off + h, x, z), r, col, seg=8, caps=False)
    for i in range(n + 1):
        for j in range(n + 1):
            rod(mb, (off + i * cell, off + j * cell, 0.0), (off + i * cell, off + j * cell, h), r * 1.05, STEEL, seg=8, caps=False)
            uv_sphere(mb, Vector((off + i * cell, off + j * cell, h)), r * 1.5, lambda nn: PAINT_ORANGE, seg=8, rings=5)
    return build(mb, "Park_JungleGym", smooth=True, sharp_deg=50)


# ---------------------------------------------------------------------------
# 砂場：木のわく（外 26 × 18、高さ 1.2）、砂山、バケツ、スコップ
# ---------------------------------------------------------------------------
SANDBOX = (26.0, 18.0)


def make_sandbox_frame():
    mb = MB()
    W, D = SANDBOX
    t = 1.0
    hgt = 1.2
    rnd = random.Random(5)

    def plank(n):
        return scalec(mixc(WOOD, WOOD_DARK, 0.3 + 0.2 * rnd.random()), 1.0 + 0.12 * n.z)
    box(mb, (0, D * 0.5 - t * 0.5, hgt * 0.5 - 0.3), (W, t, hgt + 0.6), plank)
    box(mb, (0, -D * 0.5 + t * 0.5, hgt * 0.5 - 0.3), (W, t, hgt + 0.6), plank)
    box(mb, (W * 0.5 - t * 0.5, 0, hgt * 0.5 - 0.3), (t, D - 2 * t, hgt + 0.6), plank)
    box(mb, (-W * 0.5 + t * 0.5, 0, hgt * 0.5 - 0.3), (t, D - 2 * t, hgt + 0.6), plank)
    return build(kit.wood_grain(mb), "Park_SandboxFrame", smooth=False)


SAND = hexc("#e2cf9c")
SAND_DARK = hexc("#c9b47e")


def make_sand_mound():
    mb = MB()
    prof = []
    for i in range(14):
        t = i / 13
        r = 7.0 * (1 - t) + 0.001
        z = 3.2 * (1 - (1 - t) ** 2) - 0.3
        prof.append((r if i < 13 else 0.0, z))

    def col(t, a, p):
        return mixc(SAND, SAND_DARK, 0.3 + 0.3 * math.sin(a * 5 + p.z * 2) * (1 - t))
    lathe(mb, prof, 36, col, rfn=lambda t, a: 1.0 + 0.06 * math.sin(a * 3 + 1.0) * (1 - t))
    return build(mb, "Park_SandMound")


def make_bucket():
    """おもちゃのバケツ（中が空いている）"""
    mb = MB()
    red = hexc("#e8483c")
    prof = [(0.0, 0.0), (1.25, 0.0), (1.6, 2.6), (1.48, 2.6), (1.15, 0.18), (0.0, 0.18)]
    lathe(mb, prof, 28, lambda t, a, p: scalec(red, 1.0 - 0.15 * (p.z < 0.2)), closed=False)
    # とって
    pts = []
    for i in range(13):
        a = math.pi * i / 12
        pts.append(Vector((math.cos(a) * 1.6, 0.0, 2.5 + math.sin(a) * 1.4)))
    tube(mb, pts, [0.07] * 13, 6, lambda t, a, p, d: hexc("#f4f4f0"))
    return build(mb, "Park_Bucket")


def make_shovel():
    """おもちゃのスコップ（長さ 5。+Y が先）：にぎる輪のある柄と、へりの立った、くぼんださじ"""
    mb = MB()
    yel, dark, hi = hexc("#f6c43a"), hexc("#d99a22"), hexc("#ffdf7a")
    # 柄と、にぎる輪（三角の輪）
    q, rr = kit.bent([(0, -1.9, 0.3), (0, -0.6, 0.34), (0, 0.3, 0.36), (0, 0.9, 0.3)], [0.24, 0.2, 0.2, 0.26], 4)
    tube(mb, q, rr, 12, lambda t, a, p, d: mixc(dark, yel, sstep(-0.6, 0.4, d.z)))
    loop = [(0, -1.8, 0.3), (0.42, -2.05, 0.3), (0.62, -2.5, 0.3), (0.45, -2.78, 0.3), (0, -2.84, 0.3), (-0.45, -2.78, 0.3), (-0.62, -2.5, 0.3), (-0.42, -2.05, 0.3), (0, -1.8, 0.3)]
    q, rr = kit.bent(loop, [0.17] * 9, 3)
    tube(mb, q, rr, 10, lambda t, a, p, d: mixc(dark, yel, sstep(-0.6, 0.4, d.z)))
    # さじ：はばは肩で広く、先はまるくとがる。両わきと肩が立ち、まん中がくぼむ（表・裏・ふち）
    nu, nv = 14, 10

    def pt(u, v, under):
        w = 1.12 * math.sin(math.pi / 2 * min(1.0, 0.22 + u / 0.2)) ** 0.8 * (max(0.0, 1.0 - max(0.0, (u - 0.35) / 0.65) ** 2.2)) ** 0.5
        z = 0.12 + 0.3 * abs(v) ** 2.4 * (1.0 - 0.75 * u) * sstep(-0.05, 0.25, u) + 0.24 * sstep(0.2, 0.0, u) * (1.0 - 0.5 * v * v) - (0.09 if under else 0.0)
        return Vector((v * max(w, 0.02), 0.55 + 2.5 * u, z))
    grids = []
    for under in (False, True):
        grids.append([[mb.v(pt(i / nu, -1.0 + 2.0 * j / nv, under), mixc(yel, hi, 0.7 * abs(-1.0 + 2.0 * j / nv) ** 3) if not under else dark)
                       for j in range(nv + 1)] for i in range(nu + 1)])
    top, bot = grids
    for i in range(nu):
        for j in range(nv):
            mb.f(top[i][j], top[i][j + 1], top[i + 1][j + 1], top[i + 1][j])
            mb.f(bot[i][j], bot[i + 1][j], bot[i + 1][j + 1], bot[i][j + 1])
    rim_t = [top[i][0] for i in range(nu + 1)] + [top[nu][j] for j in range(1, nv + 1)] + [top[i][nv] for i in range(nu - 1, -1, -1)] + [top[0][j] for j in range(nv - 1, 0, -1)]
    rim_b = [bot[i][0] for i in range(nu + 1)] + [bot[nu][j] for j in range(1, nv + 1)] + [bot[i][nv] for i in range(nu - 1, -1, -1)] + [bot[0][j] for j in range(nv - 1, 0, -1)]
    m = len(rim_t)
    for k in range(m):
        mb.fc((rim_t[k], rim_t[(k + 1) % m], rim_b[(k + 1) % m], rim_b[k]), hi)
    return build(mb, "Park_Shovel", smooth=True, sharp_deg=70)


# ---------------------------------------------------------------------------
# どかん（コンクリートの土管。中をくぐれる。X 方向に長さ 10）
# ---------------------------------------------------------------------------
DOKAN_R = 3.0
DOKAN_LEN = 10.0


def make_dokan():
    mb = MB()
    ro, ri, L = DOKAN_R, DOKAN_R - 0.5, DOKAN_LEN
    n = 24
    prof = [(ri, 0.0)] + [(ro, L * k / n) for k in range(n + 1)] + [(ri, L * (n - k) / n) for k in range(n)]

    def col(t, a, p):
        r = math.hypot(p.x, p.y)
        q = Vector((p.x, p.y, p.z)) * 0.9
        c = mixc(CONCRETE, CONCRETE_DARK, 0.2 + 0.3 * (0.5 + 0.5 * kit.noise.noise(q)))
        c = scalec(c, 0.94 + 0.1 * kit.noise.noise(q * 6.0))                        # こまかな、ざらざら
        down = sstep(0.0, -0.8, p.y / max(r, 1e-6))                              # 下がわは、土と雨のよごれ
        c = mixc(c, hexc("#7e735f"), 0.45 * down * (0.6 + 0.4 * kit.noise.noise(q * 2.0)))
        streak = sstep(0.85, 1.0, abs(math.sin(a * 23.0 + 0.5 * kit.noise.noise(q))))   # 雨だれの、たてのすじ
        c = mixc(c, CONCRETE_DARK, 0.35 * streak * sstep(0.2, 0.8, p.y / max(r, 1e-6)))
        end = min(p.z, L - p.z)
        c = mixc(c, hexc("#6f9a4a"), 0.6 * sstep(0.9, 0.0, end) * sstep(0.0, -0.6, p.y / max(r, 1e-6)))   # はしの下に、苔
        if r < ro - 0.05:
            c = scalec(c, 0.8)                                                  # 中は、かげ
        return c
    tmp = MB()
    lathe(tmp, prof, 40, col, closed=True)
    # Z に長い形を、X に長くねかせる（まん中を原点に）
    mb.add(tmp, Matrix.Rotation(math.pi / 2, 4, "Y") @ Matrix.Translation((0, 0, -L * 0.5)))
    return build(mb, "Park_Dokan", smooth=True, sharp_deg=60)


# ---------------------------------------------------------------------------
# ベンチ（長さ 18、すわる面の高さ 4.5。前 = +Y）
# ---------------------------------------------------------------------------
def make_bench():
    mb = MB()
    L = 18.0
    rnd = random.Random(3)
    for k in range(4):
        c = mixc(WOOD, WOOD_DARK, 0.2 + 0.25 * rnd.random())
        box(mb, (0, -1.4 + k * 0.95, 4.5), (L, 0.8, 0.32), lit(c, 0.2))
    for k in range(3):
        c = mixc(WOOD, WOOD_DARK, 0.2 + 0.25 * rnd.random())
        box(mb, (0, -2.1, 6.1 + k * 1.1), (L, 0.32, 0.8), lit(c, 0.2))
    for sx in (-1, 1):
        x = (L * 0.5 - 1.5) * sx
        rod(mb, (x, 1.3, 0.0), (x, 1.3, 4.3), 0.22, STEEL_DARK, seg=8)
        rod(mb, (x, -1.5, 0.0), (x, -1.9, 9.0), 0.22, STEEL_DARK, seg=8)
        rod(mb, (x, 1.3, 4.3), (x, -1.7, 4.3), 0.2, STEEL_DARK, seg=8)
    return build(kit.wood_grain(mb), "Park_Bench", smooth=True, sharp_deg=40)


# ---------------------------------------------------------------------------
# 水飲み場（コンクリートの柱と、上の受け皿・じゃぐち）
# ---------------------------------------------------------------------------
# 水飲み場のよこのじゃぐち：先までの長さと高さ（Unity の ParkLayout.SpoutReach・SpoutHeight と同じ）。+X がじゃぐちの向き
BUBBLER_TOP = 8.2
SPOUT_REACH = 3.0
SPOUT_HEIGHT = 3.7


def make_fountain():
    """水飲み場：コンクリートの台と、水をためた皿。上に飲み口、よこに水たまりへ向いたじゃぐち（先からしずくが落ちる）"""
    mb = MB()
    prof = [(0.0, 0.0), (1.6, 0.0), (1.55, 0.35), (1.1, 0.6), (0.95, 1.0), (0.9, 5.2), (1.3, 5.6), (2.25, 5.9), (2.4, 6.45),
            (2.38, 6.7), (2.08, 6.72), (1.95, 6.35), (1.6, 6.2), (0.0, 6.18)]

    def concrete(t, a, p):
        c = mixc(CONCRETE, CONCRETE_DARK, 0.25 + 0.15 * math.sin(a * 3 + p.z))
        return scalec(c, 0.88) if p.z > 6.1 and math.hypot(p.x, p.y) < 2.0 else c   # 皿の内がわは少し暗く
    lathe(mb, prof, 36, concrete)
    # 皿にたまった水（白くならない、深い水色）
    water = MB()
    polar_sheet(water, lambda th: 1.98, lambda rho, th, p: mixc(hexc("#3f7f9c"), hexc("#5f9fba"), 0.5 + 0.4 * rho), n_ang=36, n_rad=3)
    mb.add(water, Matrix.Translation(Vector((0, 0, 6.42))))
    # まん中の飲み口：皿の水から立つ管と、水の出る丸い頭（てっぺんに、しずくがひとつのる。BUBBLER_TOP は Unity の ParkLayout.BubblerTop と同じ）
    rod(mb, (0, 0, 6.2), (0, 0, BUBBLER_TOP - 0.3), 0.19, STEEL, seg=12)
    uv_sphere(mb, Vector((0, 0, BUBBLER_TOP - 0.24)), 0.24, lambda n: STEEL, seg=12, rings=7)
    # よこのじゃぐち：台から水たまりへのびて、先は下を向く
    top = SPOUT_HEIGHT + 0.6
    pipe = [Vector((0.7, 0, top)), Vector((SPOUT_REACH - 0.45, 0, top)), Vector((SPOUT_REACH - 0.1, 0, top - 0.12)),
            Vector((SPOUT_REACH, 0, top - 0.4)), Vector((SPOUT_REACH, 0, SPOUT_HEIGHT + 0.02))]
    tube(mb, pipe, [0.2, 0.18, 0.17, 0.16, 0.15], 12, lambda t, a, p, d: mixc(STEEL, hexc("#eef3f6"), 0.4 + 0.4 * math.sin(a * 2)))
    lathe(mb, [(0.0, SPOUT_HEIGHT - 0.04), (0.19, SPOUT_HEIGHT - 0.02), (0.18, SPOUT_HEIGHT + 0.12), (0.0, SPOUT_HEIGHT + 0.12)], 12,
          lambda t, a, p: STEEL_DARK, center=Vector((SPOUT_REACH, 0, 0)))
    # じゃぐちのハンドル（十字）
    hx = 1.55
    rod(mb, (hx, 0, top), (hx, 0, top + 0.5), 0.1, STEEL, seg=8)
    rod(mb, (hx, -0.45, top + 0.5), (hx, 0.45, top + 0.5), 0.09, PAINT_BLUE, seg=8)
    rod(mb, (hx - 0.45, 0, top + 0.5), (hx + 0.45, 0, top + 0.5), 0.09, PAINT_BLUE, seg=8)
    uv_sphere(mb, Vector((hx, 0, top + 0.55)), 0.13, lambda n: PAINT_RED, seg=8, rings=5)
    return build(mb, "Park_Fountain", smooth=True, sharp_deg=50)


# ---------------------------------------------------------------------------
# 花だん（れんがのふち。外 22 × 9、高さ 1.5）
# ---------------------------------------------------------------------------
BED = (22.0, 9.0)
BED_SOIL = 1.45   # 中の土の上の面（れんがの上の面 1.47 とほぼ同じ高さまで盛る。Unity の ParkLayout.BedSoilTop と同じ）


def make_flower_bed():
    mb = MB()
    W, D = BED
    brick = hexc("#b5523a")
    rnd = random.Random(9)
    bw, bh = 1.6, 0.5
    # 目地（レンガのあいだをうめる、すき間のない壁）。レンガは、ここから少しだけ出っぱる
    mortar = hexc("#cbbfa6")
    hgt = 3 * bh - 0.04
    for side in range(4):
        horiz = side < 2
        if horiz:
            y = (D * 0.5 - 0.3) * (1 if side == 0 else -1)
            box(mb, (0, y, hgt * 0.5), (W - 0.04, 0.54, hgt), mortar)
        else:
            x = (W * 0.5 - 0.3) * (1 if side == 2 else -1)
            box(mb, (x, 0, hgt * 0.5), (0.54, D - 1.2, hgt), mortar)
    for row in range(3):
        z = row * bh + bh * 0.5
        shift = 0.8 if row % 2 else 0.0
        for side in range(4):
            horiz = side < 2
            length = W if horiz else D - 1.2
            n = int(length / bw)
            for i in range(n):
                u = -length * 0.5 + (i + 0.5) * (length / n) + (shift if i < n - 1 else 0.0) * 0.0
                c = scalec(mixc(brick, hexc("#d07a52"), rnd.random() * 0.4), 0.9 + 0.15 * rnd.random())
                if horiz:
                    y = (D * 0.5 - 0.3) * (1 if side == 0 else -1)
                    box(mb, (u, y, z), (length / n - 0.08, 0.6, bh - 0.06), lit(c, 0.1))
                else:
                    x = (W * 0.5 - 0.3) * (1 if side == 2 else -1)
                    box(mb, (x, u, z), (0.6, length / n - 0.08, bh - 0.06), lit(c, 0.1))
    # 中の土：れんがの上の面とほぼ同じ高さまで、たっぷり盛る（ふちと土のあいだに段がなく、ふちから土へ歩ける）
    sw, sd = W - 1.2, D - 1.2
    soil_dark, soil_light = hexc("#4b3224"), hexc("#6e4b34")
    box(mb, (0, 0, (BED_SOIL - 0.03) * 0.5), (sw, sd, BED_SOIL - 0.03), soil_dark)
    nx, ny = 44, 16
    ids = []
    for j in range(ny + 1):
        row = []
        for i in range(nx + 1):
            x, y = -sw * 0.5 + sw * i / nx, -sd * 0.5 + sd * j / ny
            edge = i in (0, nx) or j in (0, ny)
            n = kit.noise.noise(Vector((x * 0.7, y * 0.7, 3.3)))
            z = BED_SOIL + (0.0 if edge else 0.02 * n)
            row.append(mb.v(Vector((x, y, z)), mixc(soil_dark, soil_light, 0.45 + 0.4 * n)))
        ids.append(row)
    for j in range(ny):
        for i in range(nx):
            mb.f(ids[j][i], ids[j][i + 1], ids[j + 1][i + 1], ids[j + 1][i])
    return build(mb, "Park_FlowerBed", smooth=False)


# ---------------------------------------------------------------------------
# 花だんの草花：チューリップ（色ちがい 3 つ）
# ---------------------------------------------------------------------------
def make_tulip(name, petal, petal_tip):
    mb = MB()
    stem = hexc("#4f9a3c")
    h = 4.2
    tube(mb, [Vector((0, 0, -0.1)), Vector((0.05, 0.0, h * 0.5)), Vector((0, 0.05, h))], [0.1, 0.09, 0.08], 6,
         lambda t, a, p, d: with_alpha(stem, t))
    # 葉（2 枚）
    for k, a in enumerate((0.3, 2.9)):
        d = Vector((math.cos(a), math.sin(a), 0))
        pts = [Vector((0, 0, 0.1)), d * 0.5 + Vector((0, 0, 1.4)), d * 0.9 + Vector((0, 0, 2.6))]
        side = Vector((-d.y, d.x, 0))
        kit.ribbon(mb, pts, [0.55, 0.6, 0.0], [side] * 3, lambda t, v, p: with_alpha(mixc(stem, hexc("#7cc25a"), t), t * 0.6), fold=0.3)
    # 花：6 枚の花びらのカップ（外の 3 枚と、そのあいだの内の 3 枚）。花びらの先は、とがって少し上へ
    prof = [(0.0, -0.05), (0.42, 0.05), (0.62, 0.22), (0.72, 0.45), (0.77, 0.7), (0.78, 0.95), (0.74, 1.18), (0.68, 1.4), (0.62, 1.56), (0.58, 1.66)]
    seg = 48
    center = Vector((0, 0.05, h - 0.05))
    rings = []
    for i, (r, z) in enumerate(prof):
        t = i / (len(prof) - 1)
        if r <= 1e-7:
            rings.append([mb.v(center + Vector((0, 0, z)), with_alpha(scalec(petal, 0.7), 1.0))])
            continue
        ring = []
        for j in range(seg):
            a = TAU * j / seg
            k = abs(math.cos(a * 3.0))                    # 1 = 外の花びらのまん中
            k2 = abs(math.cos(a * 3.0 + math.pi / 2))     # 1 = 内の花びらのまん中
            petal_c = max(k, k2 * 0.92)
            rr = r * (1.0 + 0.14 * t * k ** 0.6 + 0.05 * t * k2)
            zz = z + 0.32 * t ** 4 * (k ** 3 + 0.6 * k2 ** 3) - 0.1 * t ** 3   # 花びらの先は高く、さかいは低い
            p = center + Vector((math.cos(a) * rr, math.sin(a) * rr, zz))
            c = mixc(petal, petal_tip, sstep(0.35, 1.0, t))
            c = mixc(c, scalec(petal, 0.72), 0.5 * sstep(0.35, 0.0, petal_c) * sstep(0.1, 0.4, t))   # 花びらのさかいの、こいすじ
            if t < 0.2:
                c = mixc(c, hexc("#4f9a3c"), 0.5 * (1 - t / 0.2))                                    # がくの近くは緑がかる
            ring.append(mb.v(p, with_alpha(c, 1.0)))
        rings.append(ring)
    kit.connect_rings(mb, rings)
    # 内がわ（上から見える）：花のまん中の、こい色と、黄色いおしべ
    inner = [(0.52, 1.6), (0.6, 1.2), (0.5, 0.7), (0.0, 0.5)]
    tmp = MB()
    lathe(tmp, list(reversed([(r * 0.95, z) for r, z in inner])), 24,
          lambda t, a, p: with_alpha(mixc(scalec(petal, 0.6), hexc("#3a2a1e"), sstep(0.5, 0.0, t)), 1.0))
    mb.add(tmp, Matrix.Translation(center))
    for k in range(6):
        a = TAU * k / 6
        q = center + Vector((math.cos(a) * 0.14, math.sin(a) * 0.14, 0.55))
        tube(mb, [q, q + Vector((math.cos(a) * 0.08, math.sin(a) * 0.08, 0.45))], [0.03, 0.025], 4, lambda t, a2, p, d: with_alpha(hexc("#f2d24a"), 1.0))
    return build(mb, name)


# ---------------------------------------------------------------------------
# タイヤ（半分うまっている。ペンキでぬった 3 色）
# ---------------------------------------------------------------------------
def make_tire(name, paint):
    mb = MB()
    rubber = hexc("#2b2c30")

    def col(u, v, p):
        # 外がわの面はペンキ、内がわはゴムの黒
        outer = math.cos(v) > -0.2
        c = paint if outer else rubber
        tread = 0.5 + 0.5 * math.sin(u * 40)
        return scalec(c, 0.9 + 0.12 * tread * (0 if outer else 1))
    torus(mb, 3.0, 1.1, col, seg=40, rseg=14, m=Matrix.Rotation(math.pi / 2, 4, "X"))
    return build(mb, name)


def make_ball():
    """ビーチボール：赤と白の 12 枚の布（さかいめは、くっきり）。上と下に、白いまるいふた"""
    mb = MB()
    red, white = hexc("#ec4a4a"), hexc("#fbf6ee")
    seg = 36
    uv_sphere(mb, Vector((0, 0, 0)), 2.4, lambda n: white, seg=seg, rings=22)

    def panel(p):
        if abs(p.z) > 2.4 * 0.955:
            return white
        return red if math.floor((math.atan2(p.y, p.x) % TAU) / TAU * 12) % 2 == 0 else white
    mb.paint(panel)
    return build(mb, "Park_Ball")


# ---------------------------------------------------------------------------
# さく（長さ 8 のひとくぎり。前 = +Y）と、街灯
# ---------------------------------------------------------------------------
def make_fence():
    mb = MB()
    white = hexc("#f2efe6")
    for k in range(6):
        x = -3.5 + k * 1.4
        box(mb, (x, 0, 0.95), (0.55, 0.3, 6.9), lit(white, 0.1))   # 板の下は、地面の中まで（くぼみの上でも、浮かない）
        # とがった頭
        tip = MB()
        tip.f(tip.v((x - 0.275, -0.15, 4.4), white), tip.v((x + 0.275, -0.15, 4.4), white), tip.v((x, -0.15, 4.9), white))
        tip.f(tip.v((x + 0.275, 0.15, 4.4), white), tip.v((x - 0.275, 0.15, 4.4), white), tip.v((x, 0.15, 4.9), white))
        # ななめの 2 まいの面（前は、前とうしろの三角だけで、横からすけて見えた）
        for sx in (-1, 1):
            q = [tip.v((x + sx * 0.275, -0.15, 4.4), white), tip.v((x + sx * 0.275, 0.15, 4.4), white),
                 tip.v((x, 0.15, 4.9), white), tip.v((x, -0.15, 4.9), white)]
            tip.f(*(q if sx > 0 else list(reversed(q))))
        mb.add(tip)
    for z in (1.2, 3.4):
        box(mb, (0, -0.27, z), (8.2, 0.25, 0.45), lit(white, 0.1))   # 横木は、板にくっつける（前は板から少し浮いていた）
    return build(mb, "Park_Fence", smooth=False)


def make_lamp():
    mb = MB()
    green = hexc("#3d6a58")
    rod(mb, (0, 0, 0), (0, 0, 46), 0.7, green, seg=14)
    rod(mb, (0, 0, 0), (0, 0, 2.0), 1.2, green, seg=14)
    rod(mb, (0, 0, 44), (0, 3.5, 46), 0.4, green, seg=10)
    prof = [(0.0, 0.0), (1.6, 0.4), (2.2, 1.4), (0.0, 1.8)]
    lathe(mb, prof, 20, lambda t, a, p: mixc(hexc("#fff6c8"), green, sstep(0.6, 1.0, t)), center=Vector((0, 3.8, 44.4)))
    return build(mb, "Park_Lamp", smooth=True, sharp_deg=50)


# ---------------------------------------------------------------------------
# クヌギの木（ごつごつの幹と、甘い樹液のしみ）
# ---------------------------------------------------------------------------
# クヌギの枝：(高さ, 向き(度), 長さ, 太さ, 上がり)。しゃくとりむしが幹から枝へわたって、葉のしげみまで行ける
KUNUGI_BRANCHES = [
    (9.0, 300.0, 15.0, 1.7, 4.0),
    (15.0, 20.0, 21.0, 2.1, 6.0),
    (22.0, 150.0, 25.0, 2.3, 8.0),
    (30.0, 255.0, 23.0, 2.0, 8.0),
    (39.0, 75.0, 22.0, 1.8, 7.0),
    (48.0, 205.0, 20.0, 1.6, 7.0),
    (57.0, 320.0, 18.0, 1.4, 6.0),
    (66.0, 120.0, 16.0, 1.2, 5.0),
]


def kunugi_branch_points(z, deg, length, rise, R=4.2):
    """枝の中心線（幹の中から外へ、少し上がってから、先はやや下がる）"""
    a = math.radians(deg)
    d = Vector((math.cos(a), math.sin(a), 0.0))
    p0 = d * (R * 0.4) + Vector((0, 0, z - 1.0))
    p1 = d * (R + length * 0.25) + Vector((0, 0, z + rise * 0.45))
    p2 = d * (R + length * 0.6) + Vector((0, 0, z + rise * 0.85))
    p3 = d * (R + length) + Vector((0, 0, z + rise * 0.75))
    return [p0, p1, p2, p3]


def kunugi_leaf(mb, rnd, base, direction, length, up=Vector((0, 0, 1))):
    """クヌギの葉：細長く、ふちにのこぎりのようなぎざぎざ。葉脈の明るいすじ"""
    d = direction.normalized()
    side = d.cross(up)
    if side.length < 1e-3:
        side = Vector((1, 0, 0))
    side.normalize()
    nrm = side.cross(d).normalized()
    n = 9
    pts, widths = [], []
    for i in range(n):
        t = i / (n - 1)
        sag = -0.12 * length * t * t
        pts.append(base + d * (length * t) + nrm * sag)
        w = length * 0.17 * math.sin(math.pi * min(1.0, t * 1.05)) ** 0.8
        if 0 < i < n - 1 and i % 2 == 1:
            w *= 1.12   # ぎざぎざ
        widths.append(w)
    widths[-1] = 0.0
    base_col = mixc(hexc("#3f7f34"), hexc("#5f9e45"), rnd.random())
    ribbon(mb, pts, widths, [side] * n, lambda t, v, p: mixc(mixc(base_col, hexc("#9cc86c"), 0.35 * (1 - abs(v))), hexc("#2f5f28"), 0.3 * t),
           fold=0.18, normal_vecs=[nrm] * n)


def make_kunugi(look=True):
    """公園の大きなクヌギ：ごつごつの幹（樹液のしみ・根）に、登ってわたれる太い枝と、葉のしげみ。
    look=False は当たり判定（_Col）：上の樹冠は、前の、小さな形のまま"""
    rnd = random.Random(31)
    mb = MB()
    R = 4.2
    trunk_mesh(mb, R, 110.0, 40, 30, 4, 0.35, 2.5, 3.3, moss=0.2, z0=-1.5)
    # 樹液のしみ（茶色くつやつやした所）
    for k in range(3):
        a = 0.6 + k * 0.5
        z = 5.0 + k * 3.5
        c = Vector((math.cos(a) * (R + 0.15), math.sin(a) * (R + 0.15), z))
        uv_sphere(mb, c, 1.0, lambda n: hexc("#4a2a12"), seg=12, rings=8, scale=Vector((0.7, 0.7, 1.4)))
    # 根
    for k in range(5):
        a = TAU * k / 5 + rnd.uniform(-0.2, 0.2)
        d = Vector((math.cos(a), math.sin(a), 0))
        pts = [d * (R * 0.8) + Vector((0, 0, 1.8)), d * (R + 2.5) + Vector((0, 0, 0.4)), d * (R + 5.5) + Vector((0, 0, -0.6))]
        tube(mb, pts, [1.3, 0.8, 0.0], 12, lambda t, a2, p, dd: bark_color(p * 0.5, a2, 0.3, 7.0 + k, 0.2, 0.1))
    # 枝：幹から外へ。先で 2 本に分かれ、それぞれの先に葉のしげみ
    for bi, (z, deg, length, rad, rise) in enumerate(KUNUGI_BRANCHES):
        pts = kunugi_branch_points(z, deg, length, rise, R)
        tube(mb, pts, [rad * 1.25, rad, rad * 0.75, rad * 0.35], 14,
             lambda t, a2, p, dd, bi=bi: bark_color(p * 0.5, a2, 0.25, 11.0 + bi, 0.15, 0.1))
        tip = pts[-1]
        d = (pts[-1] - pts[-2]).normalized()
        clusters = [tip + d * 2.0 + Vector((0, 0, 1.5)), pts[2] + Vector((0, 0, 2.0))]
        for sgn in (-1, 1):
            side = d.cross(Vector((0, 0, 1))).normalized() * sgn
            fork0 = pts[2]
            fork1 = fork0 + (d * 0.6 + side * 0.8).normalized() * (length * 0.35) + Vector((0, 0, rise * 0.4))
            tube(mb, [fork0, fork0.lerp(fork1, 0.5) + Vector((0, 0, 0.6)), fork1], [rad * 0.55, rad * 0.4, rad * 0.15], 10,
                 lambda t, a2, p, dd, bi=bi: bark_color(p * 0.5, a2, 0.25, 21.0 + bi, 0.1, 0.1))
            clusters.append(fork1 + Vector((0, 0, 1.2)))
        # 葉のしげみ：まん中から、まわりへ向いた葉をたくさん
        for c in clusters:
            for k in range(38):
                th = rnd.uniform(0, TAU)
                ph = rnd.uniform(-0.6, 1.1)
                dirv = Vector((math.cos(th) * math.cos(ph), math.sin(th) * math.cos(ph), math.sin(ph)))
                base = c + dirv * rnd.uniform(0.5, 3.5)
                kunugi_leaf(mb, rnd, base, dirv + Vector((0, 0, -0.25)), rnd.uniform(4.0, 6.0))
    # 上の樹冠：高い所に、大きな葉のかたまり（遠くからも木に見える）
    if not look:
        for k in range(9):
            a = TAU * k / 9 + rnd.uniform(-0.2, 0.2)
            c = Vector((math.cos(a) * rnd.uniform(8, 16), math.sin(a) * rnd.uniform(8, 16), rnd.uniform(74, 100)))
            tube(mb, [Vector((0, 0, c.z - 6)), c * 0.5 + Vector((0, 0, c.z * 0.5)), c], [2.0, 1.4, 0.4], 10,
                 lambda t, a2, p, dd: bark_color(p * 0.5, a2, 0.25, 31.0, 0.1, 0.1))
            for j in range(50):
                th = rnd.uniform(0, TAU)
                ph = rnd.uniform(-0.8, 1.2)
                dirv = Vector((math.cos(th) * math.cos(ph), math.sin(th) * math.cos(ph), math.sin(ph)))
                kunugi_leaf(mb, rnd, c + dirv * rnd.uniform(1.0, 6.0), dirv + Vector((0, 0, -0.2)), rnd.uniform(5.0, 7.0))
        return build(mb, "Park_Kunugi_Col")
    # （枝わかれして、横に広がった、まるい樹冠。葉のかたまりは、こみあって、あいだから空が少し見えるくらい）
    for k in range(16):
        a = TAU * k / 15 + rnd.uniform(-0.15, 0.15)
        far = rnd.uniform(8, 26) if k % 3 else rnd.uniform(4, 10)
        c = Vector((math.cos(a) * far, math.sin(a) * far, rnd.uniform(66, 104) - 0.25 * far))
        if k == 15:
            c = Vector((0.0, 0.0, 109.0))   # 幹のてっぺんも、葉でおおう
        mid = c * 0.5 + Vector((0, 0, c.z * 0.5 + 2.0))
        tube(mb, [Vector((0, 0, c.z - 10)), mid, c], [2.2, 1.4, 0.4], 10,
             lambda t, a2, p, dd: bark_color(p * 0.5, a2, 0.25, 31.0, 0.1, 0.1))
        for j in range(64):
            th = rnd.uniform(0, TAU)
            ph = rnd.uniform(-0.7, 1.2)
            dirv = Vector((math.cos(th) * math.cos(ph), math.sin(th) * math.cos(ph), math.sin(ph)))
            kunugi_leaf(mb, rnd, c + dirv * rnd.uniform(1.0, 7.5), dirv + Vector((0, 0, -0.2)), rnd.uniform(6.0, 9.0))
    return build(mb, "Park_Kunugi")



# ---------------------------------------------------------------------------
# わすれもの・小さなおもちゃ（ビー玉・積み木・じょうろ・紙ひこうき・砂の城）と、シロツメクサ
# ---------------------------------------------------------------------------
def make_marble():
    """ビー玉（ガラスの中に、色のおびがうずを巻く）。押すと転がる"""
    mb = MB()
    glass, blue, deep, white = hexc("#a9def4"), hexc("#2f8fd8"), hexc("#1c62b4"), hexc("#f2f9ff")
    seg, rings = 36, 30
    band = {0: blue, 1: deep, 2: blue, 3: white, 12: blue, 13: deep, 14: blue, 15: white, 24: blue, 25: deep, 26: blue, 27: white}
    rows = []
    for i in range(rings + 1):
        th = math.pi * i / rings
        r, z = math.sin(th) * 0.9, -math.cos(th) * 0.9
        if i in (0, rings):
            rows.append([mb.v(Vector((0, 0, z)), glass)])
            continue
        rows.append([mb.v(Vector((math.cos(a) * r, math.sin(a) * r, z)), mixc(glass, white, sstep(0.3, 0.9, z / 0.9) * 0.4))
                     for a in (TAU * j / seg + z * 1.5 for j in range(seg))])   # 上へ行くほど、ねじれる（帯がうずを巻く）
    # 帯は、ねじれた列にそって塗る（ふちが、なめらかなうずの線になる）
    for i in range(rings):
        A, B = rows[i], rows[i + 1]
        for j in range(seg):
            k = (j + 1) % seg
            ids = (A[0], B[k], B[j]) if len(A) == 1 else (A[j], A[k], B[0]) if len(B) == 1 else (A[j], A[k], B[k], B[j])
            if j in band and 2 < i < rings - 3:
                mb.fc(ids, band[j])
            else:
                mb.f(*ids)
    return build(mb, "Park_Marble")


def make_block_cube():
    """積み木（立方体。面ごとに色がちがう）。登れる"""
    mb = MB()
    cols = {(1, 0, 0): PAINT_RED, (-1, 0, 0): PAINT_BLUE, (0, 1, 0): PAINT_YELLOW, (0, -1, 0): PAINT_GREEN,
            (0, 0, 1): WOOD, (0, 0, -1): WOOD_DARK}

    def col(n):
        return scalec(cols[(round(n.x), round(n.y), round(n.z))], 1.0 + 0.08 * n.z)
    box(mb, (0, 0, 1.3), (2.6, 2.6, 2.6), col)
    return build(mb, "Park_Block_Cube", smooth=False)


def make_block_roof():
    """積み木（三角の屋根）"""
    mb = MB()
    w, d, h = 1.3, 1.3, 1.8
    red = PAINT_RED
    side = scalec(red, 0.85)
    A = [Vector((-w, -d, 0)), Vector((w, -d, 0)), Vector((0, -d, h))]
    B = [Vector((-w, d, 0)), Vector((w, d, 0)), Vector((0, d, h))]
    def face(pts, c):
        ids = [mb.v(p, c) for p in pts]
        mb.f(*ids)
    face([A[0], A[1], A[2]], WOOD)
    face([B[1], B[0], B[2]], WOOD)
    face([A[1], B[1], B[2], A[2]], red)
    face([B[0], A[0], A[2], B[2]], side)
    face([A[0], B[0], B[1], A[1]], WOOD_DARK)
    return build(mb, "Park_Block_Roof", smooth=False)


def make_watering_can():
    """じょうろ（花だんのそばのわすれもの）"""
    mb = MB()
    green = hexc("#3fae6a")
    prof = [(0.0, 0.0), (1.05, 0.0), (1.12, 0.2), (1.12, 1.9), (1.0, 2.05), (0.6, 2.1), (0.0, 2.1)]
    lathe(mb, prof, 28, lambda t, a, p: scalec(green, 0.92 + 0.12 * (p.z / 2.1)))
    # 注ぎ口とはす口
    pts = [Vector((0.9, 0, 0.5)), Vector((1.7, 0, 1.2)), Vector((2.4, 0, 2.0)), Vector((2.7, 0, 2.35))]
    tube(mb, pts, [0.18, 0.14, 0.12, 0.12], 10, lambda t, a, p, d: green)
    rose = MB()
    lathe(rose, [(0.0, 0.0), (0.12, 0.0), (0.36, 0.28), (0.36, 0.34), (0.0, 0.34)], 16,
          lambda t, a, p: hexc("#f2c232") if p.z < 0.3 else hexc("#d9a520"))
    rot = Vector((0, 0, 1)).rotation_difference((pts[-1] - pts[-2]).normalized())
    mb.add(rose, Matrix.Translation(pts[-1]) @ rot.to_matrix().to_4x4())
    # とって
    hp = [Vector((-0.95, 0, 0.6)), Vector((-1.6, 0, 1.3)), Vector((-1.2, 0, 2.3)), Vector((0.2, 0, 2.3))]
    tube(mb, hp, [0.13, 0.13, 0.13, 0.13], 8, lambda t, a, p, d: scalec(green, 0.85))
    return build(mb, "Park_WateringCan", smooth=True, sharp_deg=50)


def make_paper_plane():
    """紙ひこうき（しばふに落ちている。白い紙）"""
    mb = MB()
    white = hexc("#fbfaf4")
    shade = hexc("#e2e0d6")
    line = hexc("#a8c4e6")
    L = 4.0
    nose = Vector((0, L * 0.5, 0.25))
    tail_l, tail_r = Vector((-1.4, -L * 0.5, 0.55)), Vector((1.4, -L * 0.5, 0.55))
    keel_t, keel_b = Vector((0, -L * 0.5, 0.45)), Vector((0, -L * 0.42, 0.0))

    def paper(p, base):
        # ノートの紙の、横の線（紙ひこうきの長さの方向）と、ふちの赤い線
        u = (p.y + L * 0.5) / L
        x = abs(p.x)
        c = base
        c = mixc(c, line, 0.75 * sstep(0.3, 0.08, abs(math.sin(x * 9.0))) * sstep(0.08, 0.2, x))
        c = mixc(c, hexc("#e89a9a"), 0.7 * sstep(0.08, 0.02, abs(x - 1.0)))
        return mixc(c, shade, 0.25 * (1.0 - u))

    def sheet(a, b, c, base, nu=12, nv=24, flip=False):
        """三角形 a-b-c を、こまかく分けた紙（両面）"""
        rows = []
        for i in range(nu + 1):
            u = i / nu
            row = []
            for j in range(nv + 1):
                v = j / nv
                p = a.lerp(b, u).lerp(a.lerp(c, u), v)
                row.append(p)
            rows.append(row)
        for i in range(nu):
            for j in range(nv):
                q = [rows[i][j], rows[i + 1][j], rows[i + 1][j + 1], rows[i][j + 1]]
                ids = [mb.v(p, paper(p, base)) for p in q]
                ids2 = [mb.v(p, paper(p, scalec(base, 0.94))) for p in q]
                if flip:
                    mb.f(*ids)
                    mb.f(*reversed(ids2))
                else:
                    mb.f(*reversed(ids))
                    mb.f(*ids2)
    for sx, tail in ((-1, tail_l), (1, tail_r)):
        sheet(nose, keel_t, tail, white, flip=sx > 0)
    sheet(nose, keel_t, keel_b, shade, nu=8, nv=3)
    return build(mb, "Park_PaperPlane", smooth=False)


def make_white_clover():
    """シロツメクサ（三つ葉と、白いまるい花）"""
    rnd = random.Random(11)
    mb = MB()
    dark, light = hexc("#3f8a35"), hexc("#8fcf63")
    for i in range(7):
        a = rnd.uniform(0, TAU)
        r = rnd.uniform(0.0, 1.0)
        base = Vector((math.cos(a) * r, math.sin(a) * r, -0.05))
        h = rnd.uniform(0.6, 1.1)
        top = base + Vector((0, 0, h))
        tube(mb, [base, top], [0.04, 0.03], 5, lambda t, a2, p, d: with_alpha(mixc(hexc("#5c8f3a"), hexc("#86c25a"), t), t * 0.6))
        for k in range(3):
            lf = MB()

            def leaf_col(rho, th, p):
                c = mixc(dark, light, 0.4 + 0.4 * rho)
                chevron = abs(rho - 0.55 - 0.25 * abs(th))   # 葉の中ほどの、白っぽい V
                return with_alpha(mixc(c, hexc("#d8ecc8"), 0.6 * sstep(0.09, 0.02, chevron)), 0.7)
            # 先が少しへこんだ、たまご形の小葉
            polar_sheet(lf, lambda th: 0.36 * (0.7 + 0.3 * math.cos(th)) * (1.0 - 0.18 * math.exp(-(th / 0.22) ** 2)), leaf_col,
                        n_ang=16, n_rad=4, a0=-1.5, a1=1.5, full=False, zfn=lambda rho, th: 0.06 * rho)
            mb.add(lf, Matrix.Translation(top) @ Matrix.Rotation(k * TAU / 3 + a, 4, "Z") @ Matrix.Rotation(-0.2, 4, "X"))
    for i in range(3):
        a = rnd.uniform(0, TAU)
        base = Vector((math.cos(a) * 0.5, math.sin(a) * 0.5, -0.05))
        top = base + Vector((rnd.uniform(-0.2, 0.2), rnd.uniform(-0.2, 0.2), rnd.uniform(1.6, 2.1)))
        tube(mb, [base, top], [0.045, 0.035], 5, lambda t, a2, p, d: with_alpha(hexc("#6a9a44"), t * 0.7))
        head = top + Vector((0, 0, 0.22))
        uv_sphere(mb, head, 0.22, lambda n: with_alpha(mixc(hexc("#f6f8ee"), hexc("#b8a880"), sstep(0.0, -0.8, n.z)), 0.8), seg=10, rings=6)
        # 小さな花（ちょうの形の花）を、まるく：上の花は白く上へ、下の花は、うす茶色で下へたれる
        for f in range(34):
            zf = 1.0 - 2.0 * (f + 0.5) / 34
            ph = f * 2.39996
            d = Vector((math.cos(ph) * math.sqrt(1 - zf * zf), math.sin(ph) * math.sqrt(1 - zf * zf), zf))
            if zf < -0.15:
                d = (d + Vector((0, 0, -0.6))).normalized()
            old = sstep(0.0, -0.6, zf)
            fc = mixc(mixc(hexc("#fbfbf4"), hexc("#f6dfe6"), 0.3 * (1 - zf)), hexc("#c8b08a"), old * 0.8)
            uv_sphere(mb, head + d * 0.25, 1.0, lambda n, fc=fc: with_alpha(fc, 0.8), seg=6, rings=4,
                      scale=Vector((0.065, 0.065, 0.13)), rot=Vector((0, 0, 1)).rotation_difference(d))
    return build(mb, "Park_WhiteClover")


def make_sand_castle():
    """砂場の砂の城（だれかが作った）。登れる"""
    mb = MB()
    sand = hexc("#e2cd96")
    dark = hexc("#c6ad72")

    def sc(t, a, p):
        return mixc(sand, dark, 0.35 + 0.35 * math.sin(p.z * 9.0 + a * 3.0) * 0.5)
    lathe(mb, [(0.0, 0.0), (2.6, 0.0), (2.4, 1.2), (2.2, 1.3), (0.0, 1.3)], 24, sc)
    for k in range(4):
        a = TAU * k / 4 + 0.4
        c = Vector((math.cos(a) * 1.6, math.sin(a) * 1.6, 1.25))
        lathe(mb, [(0.0, 0.0), (0.55, 0.0), (0.5, 1.4), (0.62, 1.45), (0.62, 1.75), (0.0, 1.75)], 12, sc, center=c)
    lathe(mb, [(0.0, 0.0), (0.8, 0.0), (0.7, 2.2), (0.86, 2.25), (0.86, 2.6), (0.0, 2.6)], 14, sc, center=Vector((0, 0, 1.25)))
    # てっぺんの小さな旗（アイスの棒と葉っぱ）
    rod(mb, (0, 0, 3.8), (0, 0, 5.0), 0.05, hexc("#d9b07a"), seg=6)
    tri = [mb.v(Vector((0, 0, 4.95)), PAINT_RED), mb.v(Vector((0.9, 0, 4.7)), PAINT_RED), mb.v(Vector((0, 0, 4.45)), PAINT_RED)]
    mb.f(*tri)
    mb.f(tri[0], tri[2], tri[1])
    return build(mb, "Park_SandCastle", smooth=True, sharp_deg=60)


def main():
    fbx_dir, blend_out = parse_args()
    os.makedirs(fbx_dir, exist_ok=True)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    kit.VC_MATERIAL = None
    makers = [
        make_slide_frame, make_slide_ramp, make_swing_frame, make_swing_seat, make_swing_chain,
        make_seesaw_base, make_seesaw_plank, make_jungle_gym, make_sandbox_frame, make_sand_mound,
        make_bucket, make_shovel, make_dokan, make_bench, make_fountain, make_flower_bed,
        lambda: make_tulip("Tulip_Red", hexc("#e83a3a"), hexc("#ff8a7a")),
        lambda: make_tulip("Tulip_Yellow", hexc("#f2c41e"), hexc("#fff08a")),
        lambda: make_tulip("Tulip_Pink", hexc("#f07aa8"), hexc("#ffd0e0")),
        lambda: make_tire("Park_Tire_Red", hexc("#e2483a")),
        lambda: make_tire("Park_Tire_Blue", hexc("#3a7fd0")),
        lambda: make_tire("Park_Tire_Yellow", hexc("#f2c232")),
        make_ball, make_fence, make_lamp, make_kunugi, lambda: make_kunugi(False),
        make_marble, make_block_cube, make_block_roof, make_watering_can, make_paper_plane, make_white_clover, make_sand_castle,
    ]
    objs = []
    for mk in makers:
        ob = mk()
        p = kit.export_fbx(ob, fbx_dir)
        print("exported", ob.name, len(ob.data.vertices), "verts ->", os.path.basename(p))
        objs.append(ob)
    x = 0.0
    for ob in objs:
        w = max(ob.dimensions.x, 1.0)
        ob.location = (x + w / 2, 0, 0)
        x += w + 2.0
    bpy.ops.wm.save_as_mainfile(filepath=blend_out, compress=True)
    print("saved", blend_out)


if __name__ == "__main__":
    main()
