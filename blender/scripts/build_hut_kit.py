"""
しゃくとりの森 — 山小屋の中のアセット生成スクリプト

山の山小屋の中（5 つ目のエリア）を、しゃくとりむしから見た大きさで作る。
丸太のかべ（とびら・窓の穴）・屋根うらの板とたる木・はり・とびら・窓の外の景色・まきストーブとやかん・まきの山・
テーブルとベンチ・二段ベッド・棚・ラグ・登山ぐつ・リュック・マグカップ・パン・ランプ・かけ時計・ツバメの巣・
ネズミの穴・バケツ・ほうき・ほした薬草・地図・本と、小さな物（パンくず・ひまわりのたね・マッチ・ボタン）。
FBX を書き出します。1 単位 = しゃくとりむしの体長（2.5cm）。部屋の中は、人の大きさの山小屋（3.6m × 2.6m）。

座標は Unity の向きで書く（U() で Blender にかえる）：x = 東、y = 上、z = 北。部屋のまん中の床が原点。
部屋の物（かべ・屋根・はり・とびら・窓の外）は部屋の座標のまま。家具は、それぞれの床のまん中が原点（向きは +z が前）。

使い方:
  blender -b --factory-startup --python blender/scripts/build_hut_kit.py -- [fbx_out_dir] [blend_out]
"""
import math
import os
import random
import sys

import bpy
from mathutils import Matrix, Quaternion, Vector, noise

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import build_forest_kit as kit  # noqa: E402
from build_forest_kit import MB, TAU, build, clamp01, hexc, lathe, lerp, mixc, scalec, sstep, tube, uv_sphere, wood_grain  # noqa: E402
from build_park_kit import box  # noqa: E402
from build_shrine_kit import grid_box, sliced_hull  # noqa: E402


def parse_args():
    a = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    here = os.path.dirname(os.path.abspath(__file__))
    repo = os.path.abspath(os.path.join(here, "..", ".."))
    fbx = a[0] if len(a) > 0 else os.path.join(repo, "unity", "Assets", "Art", "Models")
    blend = a[1] if len(a) > 1 else os.path.join(repo, "blender", "hut_kit.blend")
    return fbx, blend


# ---------------------------------------------------------------------------
# 部屋の大きさ（HutLayout.cs と同じ数）
# ---------------------------------------------------------------------------
HALF_X, HALF_Z = 72.0, 52.0           # かべの内がわ
WALL_H, RIDGE_H = 84.0, 120.0         # かべの高さ・屋根のむね
LOG_R = 3.4                           # かべの丸太の太さ
DOOR = (-56.0, -24.0, 76.0)           # 南のかべのとびら（x の範囲と高さ）
WIN_S = (14.0, 54.0, 36.0, 68.0)      # 南のかべの窓（x の範囲、下と上）
WIN_E = (-28.0, 16.0, 36.0, 68.0)     # 東のかべの窓（z の範囲、下と上）
BEAMS_X = (-36.0, 0.0, 36.0)          # はり（南北にわたす）
BEAM_Y, BEAM_W = 78.0, 6.0            # はりの下の高さと太さ
SILL_DEPTH, SILL_T = 7.0, 2.5         # 窓台の出と厚さ
SILL_STEP = 0.5                       # とびらのしきいの高さ

WOOD = hexc("#b07a48")
WOOD_DARK = hexc("#7a4e2c")
WOOD_LIGHT = hexc("#d6a66c")
LOG = hexc("#a86e3e")
LOG_DARK = hexc("#6e4424")
IRON = hexc("#2f2c2b")
IRON_HI = hexc("#5c5654")
BRASS = hexc("#c9a050")
PAPER = hexc("#efe3c4")
WOOL = hexc("#ece2cc")
LEATHER = hexc("#6a4026")
SOOT = hexc("#1b1716")


def U(x, y, z):
    """Unity の座標（x 東・y 上・z 北）を Blender の座標にする（FBX で Blender (x, y, z) は Unity (-x, z, -y) になる）"""
    return Vector((-x, -z, y))


def ubox(mb, c, s, col):
    """Unity の座標で、まん中 c・大きさ s（x, y, z）の直方体"""
    box(mb, U(*c), (s[0], s[2], s[1]), col)


def ucyl(mb, c, r, h, col, seg=16, top=True):
    """Unity の座標で、床の点 c から上へ高さ h の円柱（上をふさぐ）"""
    base = U(*c)
    prof = [(0.0, 0.0), (r, 0.0), (r, h)] + ([(0.0, h)] if top else [])
    lathe(mb, prof, seg, lambda t, a, p: col(t, a, p) if callable(col) else col, center=base)


def grain(base, p, k=1.0):
    """木目：細いすじと、ゆるいむら"""
    g = 0.5 + 0.5 * math.sin(p.x * 1.7 * k + 3.0 * noise.noise(p * 0.08))
    return mixc(base, scalec(base, 0.82), 0.35 * g + 0.15 * noise.noise(p * 0.3))


def wood(base, k=1.0):
    return lambda n: base


# ---------------------------------------------------------------------------
# かべ：横に積んだ丸太（とびらと窓の所は切る）。当たり判定は、平らな板（Hut_Walls_Col）
# ---------------------------------------------------------------------------
def _spans(lo, hi, holes, y):
    """[lo, hi] から、高さ y で穴（a, b, y0, y1）にかかる所をのぞいた区間"""
    cuts = sorted((a, b) for a, b, y0, y1 in holes if y0 - LOG_R * 0.6 < y < y1 + LOG_R * 0.6)
    out, x = [], lo
    for a, b in cuts:
        if a > x:
            out.append((x, a))
        x = max(x, b)
    if x < hi:
        out.append((x, hi))
    return out


def make_walls():
    mb = MB()
    logs = 13
    step = WALL_H / logs
    holes_s = [(DOOR[0], DOOR[1], 0.0, DOOR[2]), (WIN_S[0], WIN_S[1], WIN_S[2], WIN_S[3])]
    holes_e = [(WIN_E[0], WIN_E[1], WIN_E[2], WIN_E[3])]
    over = 7.0   # かどで交わる丸太のはし

    def logcol(t, a, p, d):
        c = mixc(LOG, LOG_DARK, 0.25 + 0.25 * math.sin(p.x * 0.9 + p.y * 0.7) + 0.2 * noise.noise(p * 0.15))
        return scalec(c, 0.82 + 0.18 * max(0.0, d.z))

    def log(a, b):
        """丸太 1 本：両はしに、明るい切り口（空洞に見えないように）"""
        tube(mb, [a, b], [LOG_R, LOG_R], 12, logcol)
        ax = (b - a).normalized()
        for end, d in ((a, -ax), (b, ax)):
            up = Vector((0, 0, 1))
            side = up.cross(d)
            ring = [mb.v(end + (side * math.cos(TAU * j / 12) + up * math.sin(TAU * j / 12)) * LOG_R, mixc(LOG, WOOD_LIGHT, 0.7)) for j in range(12)]
            mb.f(*ring)
    for k in range(logs):
        y = step * (k + 0.5)
        off = LOG_R * 0.75
        # 南と北のかべ（x の向きに長い）
        for zs, holes in ((-1, holes_s), (1, [])):
            z = zs * (HALF_Z + off)
            for a, b in _spans(-HALF_X - over, HALF_X + over, holes, y):
                log(U(a, y, z), U(b, y, z))
        # 西と東のかべ（z の向きに長い）。かどで、半分ずらして組む。床ぎわにも 1 本（幅木の上のすき間から、外が見えない）
        if k == 0:
            for x in (-HALF_X - off, HALF_X + off):
                log(U(x, 0.4, -HALF_Z - over), U(x, 0.4, HALF_Z + over))
        for xs, holes in ((-1, []), (1, holes_e)):
            x = xs * (HALF_X + off)
            yy = y + step * 0.5 if k < logs - 1 else y
            for a, b in _spans(-HALF_Z - over, HALF_Z + over, holes, yy):
                log(U(x, yy, a), U(x, yy, b))
    # 妻かべ（三角の所）：たての板
    for xs in (-1, 1):
        x = xs * (HALF_X + 1.0)
        for k in range(-12, 13):
            z = k * 4.3
            top = RIDGE_H - (RIDGE_H - WALL_H) * abs(z) / HALF_Z
            if top - WALL_H < 1.0:
                continue
            ubox(mb, (x, (WALL_H + top) / 2, z), (1.6, top - WALL_H, 4.0),
                 lambda n, k=k: scalec(mixc(WOOD_DARK, WOOD, 0.4 + 0.2 * math.sin(k * 1.7)), 0.85 + 0.15 * abs(n.x)))
            # うら板：板と板のあいだのすき間から、外の空が見えないように
            ubox(mb, (x + xs * 1.0, (WALL_H + top) / 2, z), (0.5, top - WALL_H, 4.6), scalec(WOOD_DARK, 0.55))
    # とびらのわく・窓のわくと窓台
    frame = WOOD_DARK
    a, b, h = DOOR
    for x in (a - 1.5, b + 1.5):
        ubox(mb, (x, h / 2, -HALF_Z + 0.5), (3.0, h, 7.0), frame)
    ubox(mb, ((a + b) / 2, h + 1.5, -HALF_Z + 0.5), (b - a + 6.0, 3.0, 7.0), frame)
    ubox(mb, ((a + b) / 2, SILL_STEP / 2, -HALF_Z - 1.0), (b - a, SILL_STEP, 8.0), WOOD)   # しきい
    a, b, y0, y1 = WIN_S
    for x in (a - 1.2, b + 1.2):
        ubox(mb, (x, (y0 + y1) / 2, -HALF_Z + 0.5), (2.4, y1 - y0, 7.0), frame)
    ubox(mb, ((a + b) / 2, y1 + 1.2, -HALF_Z + 0.5), (b - a + 4.8, 2.4, 7.0), frame)
    ubox(mb, ((a + b) / 2, y0 - SILL_T / 2, -HALF_Z + SILL_DEPTH / 2 - 3.0), (b - a + 6.0, SILL_T, SILL_DEPTH + 6.0), WOOD_LIGHT)
    a, b, y0, y1 = WIN_E
    for z in (a - 1.2, b + 1.2):
        ubox(mb, (HALF_X - 0.5, (y0 + y1) / 2, z), (7.0, y1 - y0, 2.4), frame)
    ubox(mb, (HALF_X - 0.5, y1 + 1.2, (a + b) / 2), (7.0, 2.4, b - a + 4.8), frame)
    ubox(mb, (HALF_X - SILL_DEPTH / 2 + 3.0, y0 - SILL_T / 2, (a + b) / 2), (SILL_DEPTH + 6.0, SILL_T, b - a + 6.0), WOOD_LIGHT)
    # 窓の十字の桟
    a, b, y0, y1 = WIN_S
    ubox(mb, ((a + b) / 2, (y0 + y1) / 2, -HALF_Z - 1.5), (b - a, 1.2, 1.2), frame)
    ubox(mb, ((a + b) / 2, (y0 + y1) / 2, -HALF_Z - 1.5), (1.2, y1 - y0, 1.2), frame)
    a, b, y0, y1 = WIN_E
    ubox(mb, (HALF_X + 1.5, (y0 + y1) / 2, (a + b) / 2), (1.2, 1.2, b - a), frame)
    ubox(mb, (HALF_X + 1.5, (y0 + y1) / 2, (a + b) / 2), (1.2, y1 - y0, 1.2), frame)
    # 床ぎわの幅木
    for zs in (-1, 1):
        for x0, x1 in ((-HALF_X, DOOR[0] - 3.0), (DOOR[1] + 3.0, HALF_X)) if zs < 0 else ((-HALF_X, HALF_X),):
            ubox(mb, ((x0 + x1) / 2, 1.5, zs * (HALF_Z - 0.4)), (x1 - x0, 3.0, 1.0), WOOD_DARK)
    for xs in (-1, 1):
        ubox(mb, (xs * (HALF_X - 0.4), 1.5, 0), (1.0, 3.0, HALF_Z * 2), WOOD_DARK)
    return build(wood_grain(mb), "Hut_Walls", smooth=True, sharp_deg=40)


def make_walls_col():
    """かべの当たり判定：内がわの面が平らな板（丸太のでこぼこに、はさまらない）。とびらと窓の穴、窓台もある"""
    mb = MB()
    t = 6.0
    face = 0.6   # 丸太の出っぱりの分、内がわへ
    white = hexc("#ffffff")

    def slab_x(z, x0, x1, y0, y1):
        if x1 - x0 > 0.01 and y1 - y0 > 0.01:
            ubox(mb, ((x0 + x1) / 2, (y0 + y1) / 2, z), (x1 - x0, y1 - y0, t), white)

    def slab_z(x, z0, z1, y0, y1):
        if z1 - z0 > 0.01 and y1 - y0 > 0.01:
            ubox(mb, (x, (y0 + y1) / 2, (z0 + z1) / 2), (t, y1 - y0, z1 - z0), white)
    zs = -(HALF_Z - face) - t / 2
    a, b, h = DOOR
    wa, wb, wy0, wy1 = WIN_S
    slab_x(zs, -HALF_X - t, a, 0, WALL_H)
    slab_x(zs, a, b, h, WALL_H)
    slab_x(zs, b, wa, 0, WALL_H)
    slab_x(zs, wa, wb, 0, wy0)
    slab_x(zs, wa, wb, wy1, WALL_H)
    slab_x(zs, wb, HALF_X + t, 0, WALL_H)
    slab_x(HALF_Z - face + t / 2, -HALF_X - t, HALF_X + t, 0, WALL_H)
    slab_z(-(HALF_X - face) - t / 2, -HALF_Z, HALF_Z, 0, WALL_H)
    xe = HALF_X - face + t / 2
    za, zb, ey0, ey1 = WIN_E
    slab_z(xe, -HALF_Z, za, 0, WALL_H)
    slab_z(xe, zb, HALF_Z, 0, WALL_H)
    slab_z(xe, za, zb, 0, ey0)
    slab_z(xe, za, zb, ey1, WALL_H)
    # とびらのしきい（のりこえて外へ）
    ubox(mb, ((a + b) / 2, SILL_STEP / 2, -HALF_Z - 1.0), (b - a, SILL_STEP, 8.0), white)
    # 窓台（内がわへ出っぱる板。上に乗れる）
    ubox(mb, ((wa + wb) / 2, wy0 - SILL_T / 2, -HALF_Z + SILL_DEPTH / 2 - 3.0), (wb - wa + 6.0, SILL_T, SILL_DEPTH + 6.0), white)
    ubox(mb, (HALF_X - SILL_DEPTH / 2 + 3.0, ey0 - SILL_T / 2, (za + zb) / 2), (SILL_DEPTH + 6.0, SILL_T, zb - za + 6.0), white)
    return build(mb, "Hut_Walls_Col", smooth=False)


# ---------------------------------------------------------------------------
# 屋根うら：板ばりの屋根の内がわと、たる木・むね木（当たり判定なし）
# ---------------------------------------------------------------------------
def make_roof():
    mb = MB()
    over = 6.0
    run = HALF_Z + 6.0
    rise = (RIDGE_H - WALL_H) * run / HALF_Z
    length = math.hypot(run, rise)
    for zs in (-1, 1):
        # 屋根板（内がわから見える面）：むねから軒へ、少しずつ重ねてふく（板のあいだから、空が見えない）
        n = int(length / 4.6)
        for k in range(n):
            tone = scalec(mixc(WOOD, WOOD_DARK, 0.35 + 0.3 * math.sin(k * 2.3)), 0.94)
            q = []
            for u, lift in ((k / n, 0.0), ((k + 1) / n + 0.03, 0.55)):          # 下のはしは、次の板の上にかさなる
                z = zs * u * run
                y = RIDGE_H - (RIDGE_H - WALL_H) * abs(z) / HALF_Z + 0.8 + lift
                for dy in (0.0, 0.7):
                    q.append((y + dy, z))
            (ya0, za), (ya1, _), (yb0, zb), (yb1, _) = q
            x0, x1 = -HALF_X - over, HALF_X + over
            mid = (0.0, (ya0 + yb1) / 2, (za + zb) / 2)
            c = [mb.v(U(x, y, z), tone) for x in (x0, x1) for y, z in ((ya0, za), (ya1, za), (yb1, zb), (yb0, zb))]
            for ids in ((0, 1, 2, 3), (4, 5, 6, 7), (0, 3, 7, 4), (1, 2, 6, 5), (0, 1, 5, 4), (3, 2, 6, 7)):
                f = [c[i] for i in ids]
                nn = (mb.V[f[1]] - mb.V[f[0]]).cross(mb.V[f[2]] - mb.V[f[0]])
                if nn.dot(sum((mb.V[i] for i in f), Vector()) / 4 - U(*mid)) < 0:
                    f.reverse()
                if ids in ((0, 1, 5, 4), (3, 2, 6, 7)):
                    mb.fc(f, scalec(WOOD_DARK, 0.3))   # 板の段の小口は、こい影の色（日が当たると、すき間から光がもれたように見える）
                else:
                    mb.f(*f)
        # たる木
        for i in range(-6, 7):
            x = i * 11.5
            a = U(x, RIDGE_H - 1.5, 0)
            b = U(x, WALL_H - 1.5 - (RIDGE_H - WALL_H) * 6.0 / HALF_Z, zs * run)
            tube(mb, [a, b], [1.6, 1.6], 6, lambda t, ang, p, d: scalec(WOOD_DARK, 0.85 + 0.15 * max(0.0, d.z)), oval=(1.0, 1.4))
    # むね木
    tube(mb, [U(-HALF_X - over, RIDGE_H - 2.0, 0), U(HALF_X + over, RIDGE_H - 2.0, 0)], [2.6, 2.6], 10, lambda t, a, p, d: LOG_DARK)
    return build(wood_grain(mb), "Hut_Roof", smooth=True, sharp_deg=40)


def face_in(mb, pts_u, inside_u, col):
    """Unity の座標の点で、片面だけの多角形を作る（表は inside_u の方を向く）"""
    ps = [U(*p) for p in pts_u]
    n = (ps[1] - ps[0]).cross(ps[2] - ps[0])
    if n.dot(U(*inside_u) - ps[0]) < 0:
        ps.reverse()
    mb.f(*[mb.v(p, col) for p in ps])


def make_roof_col():
    """屋根うらの当たり判定：部屋の内がわだけを向いた片面の板（カメラが屋根の外へ出ない。上からのレイは、通りぬける）"""
    mb = MB()
    white = hexc("#ffffff")
    inside = (0.0, WALL_H * 0.5, 0.0)
    x0, x1 = -HALF_X - 2.0, HALF_X + 2.0
    zr = HALF_Z + 2.0
    yr = RIDGE_H + 0.4
    yw = RIDGE_H - (RIDGE_H - WALL_H) * zr / HALF_Z + 0.4
    for zs in (-1, 1):
        face_in(mb, [(x0, yr, 0.0), (x1, yr, 0.0), (x1, yw, zs * zr), (x0, yw, zs * zr)], inside, white)
    # 妻かべ（かべの上の三角の所）
    for xs in (-1, 1):
        x = xs * (HALF_X - 0.6)
        face_in(mb, [(x, WALL_H - 2.0, -zr), (x, WALL_H - 2.0, zr), (x, yr + 1.0, 0.0)], inside, white)
    return build(mb, "Hut_Roof_Col", smooth=False)


def make_beams():
    """はり：南北のかべにわたした太い角材（上に乗れる）。はしは、かべの中へ"""
    mb = MB()
    for x in BEAMS_X:
        ubox(mb, (x, BEAM_Y + BEAM_W / 2, 0), (BEAM_W, BEAM_W, HALF_Z * 2 + 4.0),
             lambda n, x=x: scalec(mixc(LOG, LOG_DARK, 0.45), 0.8 + 0.2 * max(0.0, n.z)))
        # 屋根を支える束（つか）と、斜めのほおづえ
        ubox(mb, (x, (BEAM_Y + BEAM_W + RIDGE_H) / 2, 0), (3.0, RIDGE_H - BEAM_Y - BEAM_W, 3.0), LOG_DARK)
    return build(wood_grain(mb), "Hut_Beams", smooth=False)


# ---------------------------------------------------------------------------
# とびら（内がわへ開いて、かべによせてある）と、窓・とびらの外の景色
# ---------------------------------------------------------------------------
def make_door():
    mb = MB()
    a, b, h = DOOR
    w = b - a
    hinge = U(a, 0, -HALF_Z + 2.0)
    tmp = MB()
    for k in range(6):
        x = (k + 0.5) * w / 6
        box(tmp, Vector((-x, -1.2, h / 2)), (w / 6 - 0.3, 2.4, h - 1.0),
            lambda n, k=k: mixc(hexc("#7a4a28"), hexc("#94603a"), 0.4 + 0.3 * math.sin(k * 2.1)))
    for y in (12.0, h - 14.0):
        box(tmp, Vector((-w / 2, -2.6, y)), (w - 2.0, 1.0, 3.0), hexc("#5e3a20"))
    uv_sphere(tmp, Vector((-w + 3.0, -3.4, h * 0.48)), 1.3, lambda n: BRASS, seg=10, rings=6)
    # 内がわ（北）へ 100 度ひらく（ちょうつがいは西のはし）
    mb.add(tmp, Matrix.Translation(hinge) @ Matrix.Rotation(math.radians(100), 4, "Z"))
    return build(wood_grain(mb), "Hut_Door", smooth=False)


def make_view():
    """窓ととびらの外の景色：空・雲・遠くの山なみ・高山の草原（かべの外に立てた板。当たり判定なし）"""
    mb = MB()

    def sky(p_u):
        y = p_u[1]
        k = sstep(20.0, 120.0, y)
        c = mixc(hexc("#cfe6f5"), hexc("#7fb3e6"), k)
        return c

    def panel(corners_u, rows=24, cols=24, ground_fn=None):
        (p0, p1, p2, p3) = [Vector(c) for c in corners_u]   # 左下・右下・右上・左上（Unity）
        ids = []
        for j in range(rows + 1):
            row = []
            for i in range(cols + 1):
                u, v = i / cols, j / rows
                p = p0.lerp(p1, u).lerp(p3.lerp(p2, u), v)
                c = sky(p)
                # 雲
                cl = noise.noise(Vector((p.x * 0.03 + p.z * 0.03, p.y * 0.06, 2.0)))
                if cl > 0.25 and p.y > 70:
                    c = mixc(c, hexc("#ffffff"), min(1.0, (cl - 0.25) * 3.0))
                if ground_fn:
                    c = ground_fn(p, c)
                row.append(mb.v(U(p.x, p.y, p.z), c))
            ids.append(row)
        # 表（部屋から見える面）が、部屋の方を向くように
        for j in range(rows):
            for i in range(cols):
                mb.f(ids[j][i], ids[j + 1][i], ids[j + 1][i + 1], ids[j][i + 1])

    def mountains(p, c):
        s = p.x + p.z
        ridge = 52 + 14 * math.sin(s * 0.06) + 8 * math.sin(s * 0.17 + 1.0) + 4 * noise.noise(Vector((s * 0.05, 0, 0)))
        if p.y < ridge:
            far = mixc(hexc("#8aa0b8"), hexc("#a9bccd"), sstep(30, 60, p.y))
            snow = p.y > ridge - 6 and math.sin(s * 0.06) > 0.2
            c = mixc(far, hexc("#f2f6fa"), 0.7) if snow else far
        meadow = 30 + 3 * math.sin(s * 0.11)
        if p.y < meadow:
            c = mixc(hexc("#6f9a4a"), hexc("#8db35a"), 0.5 + 0.5 * noise.noise(p * 0.2))
            if noise.noise(p * 0.5) > 0.45:
                c = hexc("#f2d24a")   # 黄色い花
        return c
    d = 26.0
    # 南（とびらと窓）：かべの外 d の所に、西から東へ
    panel([(-110, -10, -HALF_Z - d), (110, -10, -HALF_Z - d), (110, 130, -HALF_Z - d), (-110, 130, -HALF_Z - d)], 30, 60, mountains)
    # 東の窓
    panel([(HALF_X + d, -10, -100), (HALF_X + d, -10, 100), (HALF_X + d, 130, 100), (HALF_X + d, 130, -100)], 30, 50, mountains)
    # 手前の外の地面は、地形（草の色）
    return build(mb, "Hut_View", smooth=True)


# ---------------------------------------------------------------------------
# まきストーブ（前は +z）・火・やかん・まきの山
# ---------------------------------------------------------------------------
STOVE_W, STOVE_D, STOVE_TOP = 24.0, 20.0, 29.5
PIPE_R = 3.6


def make_stove():
    mb = MB()
    iron = lambda n: scalec(IRON, 0.85 + 0.35 * max(0.0, n.z) - 0.1 * n.y)
    for sx in (-1, 1):
        for sz in (-1, 1):
            ubox(mb, (sx * (STOVE_W / 2 - 2.5), 3.0, sz * (STOVE_D / 2 - 2.5)), (3.0, 6.0, 3.0), IRON)
    ubox(mb, (0, 17.0, 0), (STOVE_W, 22.0, STOVE_D), iron)
    ubox(mb, (0, STOVE_TOP - 0.75, 0), (STOVE_W + 2.0, 1.5, STOVE_D + 2.0), lambda n: IRON_HI if n.z > 0.5 else IRON)
    # とびら（前）と取っ手、空気の口
    ubox(mb, (0, 16.0, STOVE_D / 2 + 0.4), (14.0, 12.0, 0.8), lambda n: scalec(IRON_HI, 0.8))
    tube(mb, [U(5.0, 19.0, STOVE_D / 2 + 1.0), U(5.0, 19.0, STOVE_D / 2 + 3.0), U(7.5, 19.0, STOVE_D / 2 + 3.0)], [0.5, 0.5, 0.5], 6,
         lambda t, a, p, d: BRASS)
    for k in range(4):
        ubox(mb, (-4.5 + k * 3.0, 9.0, STOVE_D / 2 + 0.5), (1.6, 1.6, 0.6), SOOT)
    # えんとつ（屋根をつきぬける）
    ucyl(mb, (0, STOVE_TOP, -STOVE_D / 2 + 5.0), PIPE_R, RIDGE_H + 8.0 - STOVE_TOP, lambda t, a, p: scalec(IRON, 0.9 + 0.2 * math.cos(a)), seg=14)
    for y in (STOVE_TOP + 20.0, STOVE_TOP + 46.0):
        ucyl(mb, (0, y, -STOVE_D / 2 + 5.0), PIPE_R + 0.5, 1.2, IRON_HI, seg=14)
    # 下の灰受けの板（床をこがさないように）
    ubox(mb, (0, 0.25, 4.0), (STOVE_W + 10.0, 0.5, STOVE_D + 16.0), hexc("#8a7f74"))
    return build(mb, "Hut_Stove", smooth=True, sharp_deg=35)


def make_stove_fire():
    """ストーブのとびらの窓から見える火（光る部品）：おきの上に、炎の舌が 7 本。根もとはだいだい、先は明るい黄色"""
    mb = MB()
    z = STOVE_D / 2 + 0.95
    ubox(mb, (0, 16.5, z), (9.0, 6.0, 0.3), lambda n: hexc("#e8792a"))
    for layer, (n, h0, col0, col1, wide) in enumerate(((7, 4.6, hexc("#ff9a30"), hexc("#ffc24a"), 0.95), (5, 3.0, hexc("#ffc84a"), hexc("#fff0a0"), 0.7))):
        zz = z + 0.25 + 0.12 * layer
        for k in range(n):
            x = (k - (n - 1) / 2) * 8.0 / n
            h = h0 * (0.72 + 0.28 * math.sin(k * 2.4 + 1.0 + layer))
            bend = 0.35 * math.sin(k * 1.9 + layer)
            rows = []
            for i in range(8):
                t = i / 7
                w = wide * math.sin(math.pi * (0.32 + 0.68 * t)) ** 0.9 * (1.0 - 0.15 * t)      # しずくの形
                cx = x + bend * t * t + 0.12 * math.sin(t * 7 + k)
                y = 13.55 + h * t
                c = mixc(col0, col1, t)
                rows.append([mb.v(U(cx, y, zz), c)] if i == 7 else [mb.v(U(cx - w, y, zz), c), mb.v(U(cx + w, y, zz), c)])
            for A, B in zip(rows, rows[1:]):
                mb.f(*((A[0], A[1], B[1], B[0]) if len(B) == 2 else (A[0], A[1], B[0])))
    return build(mb, "Hut_StoveFire", smooth=False)


def make_kettle():
    mb = MB()
    enamel = hexc("#c84a3a")
    prof = [(0.0, 0.0), (4.6, 0.0), (5.4, 1.4), (5.4, 4.2), (4.2, 6.0), (2.6, 6.7), (2.4, 7.1), (1.6, 7.5), (0.0, 7.7)]
    # 胴はまるく、ふたの段と、白いすじ
    def body(t, a, p):
        if t > 0.8:
            return IRON
        c = mixc(enamel, hexc("#f08a6a"), 0.3 * max(0.0, math.cos(a - 0.7)))
        return mixc(c, hexc("#7e2a22"), 0.6 * sstep(0.9, 0.2, p.z))
    lathe(mb, prof, 32, body, fine=3)
    uv_sphere(mb, U(0, 8.2, 0), 0.9, lambda n: IRON, seg=14, rings=9)
    # 口：S の字に曲がって、先が少しひらく（穴は、こい色）
    q, rr = kit.bent([U(0, 2.6, 4.4), U(0, 3.6, 6.4), U(0, 5.6, 7.6), U(0, 6.9, 9.0)], [1.35, 0.95, 0.7, 0.75], 5)
    ring = tube(mb, q, rr, 12, lambda t, a, p, d: enamel)[-1]
    hole = mb.v(q[-1] - (q[-1] - q[-2]) * 0.8, SOOT)
    for j in range(len(ring)):
        mb.fc((hole, ring[j], ring[(j + 1) % len(ring)]), SOOT)
    # つる：両わきの耳から、まるく立ち上がる。にぎる所は木
    q, rr = kit.bent([U(-4.3, 5.9, 0), U(-4.4, 8.4, 0), U(-2.7, 11.0, 0), U(0, 11.9, 0), U(2.7, 11.0, 0), U(4.4, 8.4, 0), U(4.3, 5.9, 0)], [0.42] * 7, 5)
    tube(mb, q, rr, 8, lambda t, a, p, d: IRON)
    tube(mb, q[11:20], [0.0] + [0.68] * 7 + [0.0], 10, lambda t, a, p, d: WOOD)
    for sx in (-1, 1):
        uv_sphere(mb, U(4.35 * sx, 5.7, 0), 0.75, lambda n: IRON, seg=10, rings=6)
    return build(mb, "Hut_Kettle", smooth=True)


FIREWOOD_Y0 = 1.95   # いちばん下の段の丸太の軸の高さ（丸太は床にのる）
FIREWOOD_CHIPS = 1.9  # 木くずの山の、丸太の横腹からのはば


def firewood_chips(mb, s, xo, r, L):
    """まきの山の横（s = -1 / 1）に、木くずの山を盛る：床から、丸太の横腹のいちばん出た所の少し上まで"""
    y0 = FIREWOOD_Y0
    nz = 12
    rings = []
    for i in range(nz + 1):
        z = -L / 2 + 0.6 + (L - 1.2) * i / nz
        k = sstep(0.0, 1.0, min(1.0, (z + L / 2 - 0.6) / 2.0, (L / 2 - 0.6 - z) / 2.0))
        yt = 0.15 + (y0 + 0.45 - 0.15) * (0.4 + 0.6 * k)                 # てっぺん（丸太の面の上）
        xt = xo + s * (math.sqrt(max(r * r - (yt - y0) ** 2, 0.0)) - 0.06)
        xf = xo + s * (r + FIREWOOD_CHIPS * (0.3 + 0.7 * k))              # すそ（床）
        wob = [0.12 * noise.noise(Vector((z * 0.4, jj * 2.3, s * 1.7))) for jj in range(3)]
        prof = [(xf + s * 0.2, -0.4), (xf + s * wob[0], 0.08), (xt + (xf - xt) * 0.5 + s * wob[1], 0.08 + (yt - 0.08) * 0.45),
                (xt + (xf - xt) * 0.16 + s * wob[2], 0.08 + (yt - 0.08) * 0.8), (xt, yt), (xo, yt - 0.3), (xo, -0.4)]
        ring = []
        for (px, py) in prof:
            q = U(px, py, z)
            c = mixc(hexc("#9a7348"), hexc("#d1a46e"), 0.5 + 0.5 * noise.noise(q * 1.7))   # 木くず
            ring.append(mb.v(q, c))
        rings.append(ring)
    n = 7

    def face(*ids):
        mb.f(*(ids if s < 0 else ids[::-1]))   # 右と左で、面の向きをそろえる（外向き）
    for i in range(nz):
        A, B = rings[i], rings[i + 1]
        for j in range(n):
            j2 = (j + 1) % n
            face(A[j], A[j2], B[j2], B[j])
    for ring in (rings[0], rings[-1]):
        for j in range(1, n - 1):
            face(ring[0], ring[j], ring[j + 1])


def make_firewood():
    """まきの山：割った丸太を、3 段に積む（前は +z。木口が前とうしろ）。
    いちばん下の段は床にのせ、丸太のあいだのすき間は奥でふさぐ（前は床とのすき間にもぐりこんで、出られなくなった）。
    両がわには木くずの山を盛って、横からも登れるように（丸太の下半分はせり出していて、床からは登れなかった）"""
    mb = MB()
    rnd = random.Random(7)
    L = 18.0
    sides = {}
    for row in range(3):
        n = 5 - row
        for i in range(n):
            x = (i - (n - 1) / 2) * 4.6 + rnd.uniform(-0.3, 0.3)
            y = FIREWOOD_Y0 + row * 4.0
            r = rnd.uniform(1.9, 2.4)
            if row == 0 and i in (0, n - 1):
                sides[-1 if i == 0 else 1] = (x, r)
            bark_c = mixc(hexc("#5e4632"), hexc("#7d6044"), rnd.random())
            cut = mixc(hexc("#e2c08c"), hexc("#c99a62"), rnd.random())

            def col(t, a, p, d, bark_c=bark_c, cut=cut, half=rnd.random() < 0.5):
                if t < 0.02 or t > 0.98:
                    return cut
                if half and math.sin(a) < -0.6:
                    return cut   # 割った面
                return scalec(bark_c, 0.85 + 0.25 * noise.noise(p * 0.6))
            zz = rnd.uniform(-0.8, 0.8)
            tube(mb, [U(x, y, -L / 2 + zz), U(x, y, -L / 2 + zz + 0.01), U(x, y, L / 2 + zz - 0.01), U(x, y, L / 2 + zz)],
                 [0.0, r, r, 0.0], 10, col)
    # 下の段の丸太のあいだ（奥の暗いところ）：すき間にもぐりこまない
    ubox(mb, (0.0, (FIREWOOD_Y0 + 0.6) / 2, 0.0), (18.4, FIREWOOD_Y0 + 0.6, L - 2.4), hexc("#3a2a1e"))
    # 両がわの木くずの山
    for s, (xo, r) in sides.items():
        firewood_chips(mb, s, xo, r, L)
    return build(mb, "Hut_Firewood", smooth=True, sharp_deg=50)


# ---------------------------------------------------------------------------
# テーブル・ベンチ（前は +z）
# ---------------------------------------------------------------------------
TABLE_W, TABLE_D, TABLE_H = 36.0, 60.0, 29.0     # x・z の大きさと、天板の上の高さ
BENCH_W, BENCH_D, BENCH_H = 10.0, 48.0, 17.0


def make_table():
    mb = MB()
    # 天板は、たての板 6 枚。上の面に、もくめと、まん中に織りの布（テーブルランナー：あい色に白と赤のすじ）
    for k in range(6):
        x = -TABLE_W / 2 + (k + 0.5) * TABLE_W / 6

        def top(p, n, k=k):
            c = scalec(mixc(WOOD_LIGHT, WOOD, 0.25 + 0.2 * math.sin(k * 2.6)), 1.0 if n.y > 0.5 else 0.8)
            if n.y > 0.5:
                c = scalec(c, 0.92 + 0.1 * math.sin(p.z * 1.7 + 2.0 * math.sin(p.z * 0.23 + k)))   # もくめ
                if abs(p.x) < 9.0:
                    band = abs(p.x)
                    c = hexc("#2f4a86")
                    if 3.0 < band < 4.0 or 7.0 < band < 7.6:
                        c = hexc("#f2ece0")
                    elif band < 1.2:
                        c = hexc("#c8443a")
                    if band > 8.4:
                        c = hexc("#e8dcc0")                                                     # ふさ
            return c
        grid_box(mb, (x, TABLE_H - 1.25, 0), (TABLE_W / 6 - 0.25, 2.5, TABLE_D), top, n=(6, 1, 48))
    for sx in (-1, 1):
        for sz in (-1, 1):
            ubox(mb, (sx * (TABLE_W / 2 - 3.5), (TABLE_H - 2.5) / 2, sz * (TABLE_D / 2 - 4.0)), (3.4, TABLE_H - 2.5, 3.4),
                 lambda n: scalec(WOOD, 0.85 + 0.15 * abs(n.x)))
        ubox(mb, (sx * (TABLE_W / 2 - 3.5), TABLE_H - 5.5, 0), (1.6, 5.0, TABLE_D - 10.0), WOOD_DARK)   # 幕板
    for sz in (-1, 1):
        ubox(mb, (0, TABLE_H - 5.5, sz * (TABLE_D / 2 - 4.0)), (TABLE_W - 9.0, 5.0, 1.6), WOOD_DARK)
    return build(wood_grain(mb), "Hut_Table", smooth=False)


def make_bench():
    mb = MB()
    ubox(mb, (0, BENCH_H - 1.0, 0), (BENCH_W, 2.0, BENCH_D), lambda n: scalec(WOOD, 1.0 if n.z > 0.5 else 0.8))
    for sz in (-1, 1):
        ubox(mb, (0, (BENCH_H - 2.0) / 2, sz * (BENCH_D / 2 - 5.0)), (BENCH_W - 2.0, BENCH_H - 2.0, 2.0), WOOD_DARK)
    ubox(mb, (0, 4.0, 0), (1.6, 1.6, BENCH_D - 10.0), WOOD_DARK)
    return build(wood_grain(mb), "Hut_Bench", smooth=False)


# ---------------------------------------------------------------------------
# 二段ベッド（長い向きが x。前は +z。はしごは東のはし）
# ---------------------------------------------------------------------------
BUNK_L, BUNK_D = 80.0, 34.0
BUNK_LOW, BUNK_UP = 19.0, 57.0      # マットレスの上の高さ


def plaid(a, b, p, k=0.6):
    """チェックの毛布"""
    s = (math.sin(p.x * k) > 0.3) + (math.sin(p.y * k) > 0.3)
    return mixc(a, b, 0.0 if s == 0 else 0.35 if s == 1 else 0.7)


def make_bunk():
    mb = MB()
    post = lambda n: scalec(WOOD, 0.85 + 0.15 * abs(n.x))
    for sx in (-1, 1):
        for sz in (-1, 1):
            ubox(mb, (sx * (BUNK_L / 2 - 2.0), 33.0, sz * (BUNK_D / 2 - 2.0)), (4.0, 66.0, 4.0), post)
    for y0 in (BUNK_LOW - 7.0, BUNK_UP - 7.0):
        # 床板と、まわりの横木
        ubox(mb, (0, y0 + 1.0, 0), (BUNK_L - 4.0, 2.0, BUNK_D - 4.0), WOOD_DARK)
        for sz in (-1, 1):
            ubox(mb, (0, y0 + 2.5, sz * (BUNK_D / 2 - 2.0)), (BUNK_L - 4.0, 5.0, 2.0), WOOD)
        for sx in (-1, 1):
            ubox(mb, (sx * (BUNK_L / 2 - 2.0), y0 + 2.5, 0), (2.0, 5.0, BUNK_D - 4.0), WOOD)
    # マットレス・毛布・まくら（下は赤いチェック、上は緑のチェック）
    for y0, a, b in ((BUNK_LOW - 5.0, hexc("#b8433a"), hexc("#e8c8a0")), (BUNK_UP - 5.0, hexc("#3f7a4a"), hexc("#e8dcb0"))):
        ubox(mb, (0, y0 + 2.5, 0), (BUNK_L - 6.0, 5.0, BUNK_D - 6.0), WOOL)
        grid_box(mb, (6.0, y0 + 5.3, 0), (BUNK_L - 18.0, 0.8, BUNK_D - 4.0), lambda p, n, a=a, b=b: plaid(a, b, Vector((p.x, p.z, 0.0))),
                 n=(60, 1, 26))
        uv_sphere(mb, U(-BUNK_L / 2 + 9.0, y0 + 6.8, 0), 1.0, lambda n: hexc("#f6f2ea"), seg=14, rings=8,
                  scale=Vector((6.0, 9.0, 2.4)))
    # 上の段の、落ちないための手すり（前がわ）
    ubox(mb, (-8.0, BUNK_UP + 4.0, BUNK_D / 2 - 2.0), (BUNK_L - 28.0, 2.0, 2.0), WOOD)
    for x in (-34.0, 18.0):
        ubox(mb, (x, BUNK_UP + 1.0, BUNK_D / 2 - 2.0), (2.0, 6.0, 2.0), WOOD)
    # はしご（東のはし、前がわ）
    lx = BUNK_L / 2 - 9.0
    for dx in (-5.0, 5.0):
        ubox(mb, (lx + dx, BUNK_UP / 2 + 3.0, BUNK_D / 2 + 1.0), (1.8, BUNK_UP + 6.0, 1.8), WOOD_LIGHT)
    for k in range(6):
        y = 8.0 + k * 9.0
        ubox(mb, (lx, y, BUNK_D / 2 + 1.0), (10.0, 1.4, 1.6), WOOD_LIGHT)
    return build(wood_grain(mb), "Hut_Bunk", smooth=False)


# ---------------------------------------------------------------------------
# 棚（かべにつけた 3 段の板。前は +z）と、のせる物
# ---------------------------------------------------------------------------
SHELF_W, SHELF_D = 26.0, 10.0
SHELF_YS = (34.0, 52.0, 70.0)


def make_shelf():
    mb = MB()
    rnd = random.Random(3)
    for y in SHELF_YS:
        ubox(mb, (0, y - 0.8, 0), (SHELF_W, 1.6, SHELF_D), lambda n: scalec(WOOD_LIGHT, 1.0 if n.z > 0.5 else 0.8))
        for sx in (-1, 1):
            # 三角のうで木
            tube(mb, [U(sx * (SHELF_W / 2 - 3.0), y - 1.6, -SHELF_D / 2 + 0.8), U(sx * (SHELF_W / 2 - 3.0), y - 7.0, -SHELF_D / 2 + 0.8)],
                 [0.9, 0.9], 6, lambda t, a, p, d: WOOD_DARK)
            tube(mb, [U(sx * (SHELF_W / 2 - 3.0), y - 6.5, -SHELF_D / 2 + 1.0), U(sx * (SHELF_W / 2 - 3.0), y - 1.8, SHELF_D / 2 - 1.5)],
                 [0.8, 0.8], 6, lambda t, a, p, d: WOOD_DARK)
    # 下の段：びん（青・こはく・みどり）と、かん
    for x, col, h in ((-9.0, hexc("#6fa6c8"), 7.0), (-4.0, hexc("#c8923a"), 6.0), (1.5, hexc("#8ab070"), 8.0)):
        prof = [(0.0, 0.0), (2.0, 0.0), (2.2, 0.5), (2.2, h * 0.75), (1.2, h * 0.9), (1.2, h), (0.0, h)]
        lathe(mb, prof, 14, lambda t, a, p, col=col: mixc(col, hexc("#ffffff"), 0.35 * max(0.0, math.cos(a - 1.0))) if t < 0.8 else hexc("#d8b070"),
              center=U(x, SHELF_YS[0], 0.5))
    ucyl(mb, (8.0, SHELF_YS[0], 0.0), 2.4, 4.5, lambda t, a, p: mixc(hexc("#c0c4c8"), hexc("#e05040"), 1.0 if 0.3 < t < 0.7 else 0.0), seg=14)
    # まん中の段：本（立てて並べる）
    x = -11.0
    for k in range(7):
        w = rnd.uniform(1.4, 2.4)
        h = rnd.uniform(9.0, 12.0)
        c = [hexc("#8a3a32"), hexc("#3a5a8a"), hexc("#4a7a4a"), hexc("#c8a050"), hexc("#6a4a7a")][k % 5]
        ubox(mb, (x + w / 2, SHELF_YS[1] + h / 2, 0), (w, h, 7.0), lambda n, c=c: c if abs(n.y) < 0.5 else hexc("#f2ead6"))
        x += w + 0.2
    # 上の段：ロープの輪と、小さなランタン
    for k in range(4):
        r = 4.0 - k * 0.15
        pts = [U(-5.0 + math.cos(a) * r, SHELF_YS[2] + 0.8 + k * 0.9, math.sin(a) * r * 0.9) for a in [TAU * i / 24 for i in range(25)]]
        tube(mb, pts, [0.7] * 25, 6, lambda t, a, p, d: hexc("#c8a874"))
    ucyl(mb, (6.0, SHELF_YS[2], 0.0), 2.2, 1.0, IRON, seg=12)
    ucyl(mb, (6.0, SHELF_YS[2] + 1.0, 0.0), 1.8, 4.0, hexc("#f6d898"), seg=12)
    ucyl(mb, (6.0, SHELF_YS[2] + 5.0, 0.0), 2.2, 1.2, IRON, seg=12)
    return build(wood_grain(mb), "Hut_Shelf", smooth=True, sharp_deg=40)


# ---------------------------------------------------------------------------
# ラグ・玄関マット・登山ぐつ・リュック
# ---------------------------------------------------------------------------
def make_rug():
    """編んだ だ円のラグ（色の輪が重なる）"""
    mb = MB()
    cols = [hexc("#c45a4a"), hexc("#e8c070"), hexc("#5a7aa8"), hexc("#e0d0b0"), hexc("#7a5a3a")]
    n = 14
    prof = [(0.0, 0.55)] + [(i / n, 0.55 + 0.06 * math.sin(i * 1.7)) for i in range(1, n + 1)] + [(1.0, 0.0)]
    rx, rz = 28.0, 20.0
    ids = []
    for i, (r, y) in enumerate(prof):
        if r < 1e-6:
            ids.append([mb.v(U(0, y, 0), cols[0])])
            continue
        ring = []
        for j in range(48):
            a = TAU * j / 48
            c = cols[min(len(cols) - 1, int(r * n) // 3)]
            c = scalec(c, 0.88 + 0.12 * math.sin(a * 24 + i * 2.0))
            ring.append(mb.v(U(math.cos(a) * rx * r, y, math.sin(a) * rz * r), c))
        ids.append(ring)
    # 外のふちから、まん中へ（上の面が上を向く）
    kit.connect_rings(mb, ids[::-1])
    return build(mb, "Hut_Rug", smooth=True)


def make_doormat():
    mb = MB()
    ubox(mb, (0, 0.25, 0), (30.0, 0.5, 18.0), hexc("#7a5a3a"))
    for k in range(9):
        ubox(mb, (-12.0 + k * 3.0, 0.55, 0), (1.2, 0.2, 16.0), hexc("#a8865a"))
    return build(wood_grain(mb), "Hut_DoorMat", smooth=False)


BOOTS = ((-3.2, 8.0), (3.4, -14.0))   # 2 本の長ぐつ（Unity の x と、まわす角度）


def boot_foot(y, grow=0.0):
    """足の形の、右と左のはば（つま先は広く、土ふまずで細く、かかとはまるい）"""
    t = (y + 6.0) / 12.0
    w = 2.4 * (max(0.0, 1.0 - abs(2.0 * t - 1.0) ** 3.4)) ** 0.5 * (1.0 - 0.17 * math.exp(-((t - 0.6) / 0.16) ** 2))
    return w + grow if w > 0.0 else 0.0


BOOT_YS = [-6.0, -5.88, -5.5, -4.8, -3.8, -2.6, -1.4, -0.2, 1.0, 2.2, 3.4, 4.5, 5.3, 5.8, 5.98, 6.0]
# 革の輪切り（前後の位置, 高さ）：かかとからつま先まで
BOOT_PROF = [(-5.95, 0.55), (-5.6, 1.7), (-4.9, 2.7), (-3.9, 3.35), (-2.7, 3.65), (-1.5, 4.0), (-0.4, 4.9), (0.8, 6.0), (2.4, 6.2), (3.8, 6.0), (4.9, 5.4), (5.6, 4.4), (5.9, 3.0)]
BOOT_CY = 2.6


def boot_prism(tmp, z0, z1, grow, col, arch=0.35):
    """足の形の、厚い底（arch は、土ふまずのうき）"""
    low, top = [], []
    out = [(boot_foot(y, grow), y) for y in BOOT_YS] + [(-boot_foot(y, grow), y) for y in reversed(BOOT_YS[1:-1])]
    for x, y in out:
        heel = 0.0 if y > 2.4 or y < 0.6 else arch
        low.append(tmp.v(Vector((x, y, z0 + heel)), col))
        top.append(tmp.v(Vector((x, y, z1)), col))
    m = len(out)
    for j in range(m):
        tmp.f(low[j], low[(j + 1) % m], top[(j + 1) % m], top[j])
    tmp.f(*top)
    tmp.f(*reversed(low))


def boot_leather(tmp, prof, colfn):
    """革：かまぼこ形の輪切りをつなぐ（下は、底の中へ）"""
    rings = []
    seg = 16
    for y, h in prof:
        w = max(0.12, boot_foot(y, -0.12))
        ring = []
        for j in range(seg + 1):
            a = math.pi * j / seg
            sx, sz = math.cos(a), math.sin(a)
            ring.append(tmp.v(Vector((math.copysign(abs(sx) ** 0.75, sx) * w, y, 1.15 + (sz ** 0.8) * h)), colfn(y)))
        rings.append(ring)
    for A, B in zip(rings, rings[1:]):
        for j in range(seg):
            tmp.f(A[j], B[j], B[j + 1], A[j + 1])
    tmp.f(*reversed(rings[0]))
    tmp.f(*rings[-1])


def boot_shaft(tmp, upper, cuff):
    """筒と、折り返したはき口（中は、こい色のくぼみ）"""
    cy = BOOT_CY
    q, rr = kit.bent([Vector((0, cy, 3.2)), Vector((0, cy + 0.05, 5.6)), Vector((0, cy + 0.15, 8.0)), Vector((0, cy + 0.2, 9.4))], [2.75, 2.55, 2.5, 2.65], 3)
    tube(tmp, q, rr, 22, lambda t, a, p, d: upper)
    c = Vector((0, cy + 0.2, 0))
    lathe(tmp, [(2.6, 8.5), (2.95, 8.7), (3.1, 9.3), (3.0, 9.95), (2.7, 10.15), (2.35, 9.9), (2.2, 8.6), (0.0, 7.4)], 24,
          lambda t, a, p: cuff if t < 0.75 else SOOT, center=c, fine=2)


def boot_look(tmp, sole, upper):
    """山ぐつの見た目：足の形の底（かかとと、ぎざぎざの山）・つま先から甲へつながる革・まるいはき口・くつひも・ベロ"""
    toe_c, cuff = scalec(upper, 0.72), hexc("#b84a3a")
    # 底：2 枚がさね（黒いゴムと、明るいぬい目の線）
    boot_prism(tmp, 0.0, 0.85, 0.0, sole)
    boot_prism(tmp, 0.85, 1.25, 0.14, hexc("#c9a06a"), arch=0.0)
    boot_leather(tmp, BOOT_PROF, lambda y: toe_c if y < -3.6 else upper)
    boot_shaft(tmp, upper, cuff)
    # ベロと、くつひも（甲の上で、ばってんに）、ちょう結び
    lace, eye = hexc("#e8c040"), hexc("#c9a050")
    front = [Vector((0, -2.1, 5.0)), Vector((0, -1.1, 5.9)), Vector((0, -0.35, 7.0)), Vector((0, 0.0, 8.2))]
    for k, f in enumerate(front):
        w = 1.0 - 0.05 * k
        if k + 1 < len(front):
            g = front[k + 1]
            for sx in (-1, 1):
                tube(tmp, [f + Vector((-w * sx, 0.35, 0)), f.lerp(g, 0.5) + Vector((0, -0.18 - 0.08 * sx, 0.06)), g + Vector((w * sx, 0.35, 0))], [0.15, 0.17, 0.15], 6, lambda t, a, p, d: lace)
        for sx in (-1, 1):
            uv_sphere(tmp, f + Vector((w * sx, 0.3, 0)), 0.24, lambda n: eye, seg=8, rings=6)
    knot = Vector((0, -0.3, 8.35))
    uv_sphere(tmp, knot, 0.32, lambda n: lace, seg=8, rings=6)
    for sx in (-1, 1):
        q, rr = kit.bent([knot, knot + Vector((0.9 * sx, -0.5, 0.45)), knot + Vector((1.5 * sx, -0.55, -0.1)), knot + Vector((0.8 * sx, -0.45, -0.4)), knot], [0.12] * 5, 3)
        tube(tmp, q, rr, 6, lambda t, a, p, d: lace)
        tube(tmp, [knot, knot + Vector((0.45 * sx, -0.5, -0.8)), knot + Vector((0.7 * sx, -0.75, -1.7))], [0.12, 0.12, 0.1], 6, lambda t, a, p, d: lace)
    # うしろの、つまみの輪
    q, rr = kit.bent([Vector((0, 5.35, 9.0)), Vector((0, 6.0, 9.7)), Vector((0, 5.7, 10.6)), Vector((0, 5.1, 9.9))], [0.2] * 4, 3)
    tube(tmp, q, rr, 6, lambda t, a, p, d: cuff)


def boot(mb, x, rot, part=None):
    """長ぐつ 1 本。part は当たり判定用の部品だけ（"sole" 底・"toe" つま先・"shaft" 筒）。
    当たり判定の部品は、床の下までとどく（底は床の下まで厚く、つま先と筒には、床の下からの細い柱を足す：つつんだ形のすそが床の下まで）"""
    tmp = MB()
    sole = hexc("#3a3230")
    upper = hexc("#7a4a2a")
    if part is None:
        boot_look(tmp, sole, upper)
    elif part == "sole":
        boot_prism(tmp, -0.6, 1.25, 0.14, sole, arch=0.0)
    if part == "toe":
        boot_leather(tmp, BOOT_PROF[:8], lambda y: upper)   # つま先から甲（Unity の +z）
    if part == "shaft":
        boot_leather(tmp, BOOT_PROF[7:], lambda y: upper)
        boot_shaft(tmp, upper, upper)
    if part in ("toe", "shaft"):
        box(tmp, Vector((0, -2.6 if part == "toe" else 2.0, 0.3)), (0.5, 0.5, 1.8), sole)
    mb.add(tmp, Matrix.Translation(U(x, 0, 0)) @ Matrix.Rotation(rot, 4, "Z"))


def make_boots():
    mb = MB()
    for x, rot in BOOTS:
        boot(mb, x, math.radians(rot))
    return build(mb, "Hut_Boots", smooth=True, sharp_deg=50)


BOOT_SKIRT = 1.6   # 長ぐつの当たり判定：つま先は、この高さ（いちばん太い所）から下を、まっすぐ床の下まで
BOOT_SHAFT_SKIRT = 1.6   # 筒とかかとは、この高さ（底のすぐ上。切り口の間かくより上）から下を、まっすぐ床の下まで


def make_boots_col():
    """長ぐつの当たり判定（_Col）：1 本ずつ、底の箱と、つま先・筒を、うすく切った切り口の凸包でつつんだ形。
    つま先と筒は、いちばん太い所から下を、まっすぐ床の下までのばす（見た目のとおりだと、底より外へはり出した筒の下の口から、
    しゃくとりむしが筒の中へ入りこんだ。つま先のふくらみの下にも、もぐりこむ）。つま先の上の面は見た目と同じ（しずくがのる）"""
    mb = MB()
    for x, rot in BOOTS:
        boot(mb, x, math.radians(rot), "sole")
        for part, skirt in (("toe", BOOT_SKIRT), ("shaft", BOOT_SHAFT_SKIRT)):
            one = MB()
            boot(one, x, math.radians(rot), part)
            sliced_hull(mb, one, hexc("#7a4a2a"), step=0.2, n=40, skirt=skirt, steady=True)
    return build(mb, "Hut_Boots_Col", smooth=False)


def make_backpack(look=True):
    """かべにもたれたリュック（前は +z。せなかは -z のかべがわ）。look=False は当たり判定（_Col：前の、まるい形）"""
    mb = MB()
    canvas = hexc("#3f7a8c")
    dark = hexc("#2e5866")
    tmp = MB()
    if not look:
        uv_sphere(tmp, Vector((0, 0, 14.0)), 1.0, lambda n: canvas, seg=18, rings=12, scale=Vector((10.0, 6.5, 14.0)))
        uv_sphere(tmp, Vector((0, -5.2, 20.0)), 1.0, lambda n: dark, seg=14, rings=8, scale=Vector((9.0, 3.2, 6.0)))
        uv_sphere(tmp, Vector((0, -6.2, 8.0)), 1.0, lambda n: dark, seg=14, rings=8, scale=Vector((6.5, 2.4, 5.0)))
        for sx in (-1, 1):
            tube(tmp, [Vector((sx * 5.0, 2.6, 24.0)), Vector((sx * 5.8, 5.6, 19.0)), Vector((sx * 6.0, 6.0, 14.0)), Vector((sx * 5.6, 5.4, 8.0)),
                       Vector((sx * 5.0, 1.8, 3.0))], [0.8] * 5, 6, lambda t, a, p, d: hexc("#2a2a2a"))
        tube(tmp, [Vector((-5.5, -4.8, 15.0)), Vector((-3.0, -6.4, 15.0)), Vector((0.0, -6.8, 15.0)), Vector((3.0, -6.4, 15.0)), Vector((5.5, -4.8, 15.0))],
             [0.5] * 5, 5, lambda t, a, p, d: hexc("#e8c040"))
        mb.add(tmp, Matrix.Rotation(math.radians(-10), 4, "X"))
        return build(mb, "Hut_Backpack_Col", smooth=True)

    def boxy(center, scale, colfn, seg=18, rings=12, pw=0.55):
        """角のまるい、箱に近い形（布のかばんの、ふくらみ）"""
        part = MB()
        uv_sphere(part, Vector((0, 0, 0)), 1.0, colfn, seg=seg, rings=rings)
        part.V = [Vector((math.copysign(abs(v.x) ** pw, v.x) * scale.x, math.copysign(abs(v.y) ** pw, v.y) * scale.y,
                          math.copysign(abs(v.z) ** pw, v.z) * scale.z)) + center for v in part.V]
        tmp.add(part, Matrix.Identity(4))
    boxy(Vector((0, 0, 14.0)), Vector((9.2, 6.0, 13.0)), lambda n: scalec(canvas, 0.85 + 0.15 * n.z), seg=24, rings=16)
    boxy(Vector((0, -4.6, 22.5)), Vector((8.6, 3.0, 4.2)), lambda n: dark, seg=16, rings=10, pw=0.7)   # 上のふた
    boxy(Vector((0, -6.2, 8.0)), Vector((6.2, 2.2, 4.6)), lambda n: dark, seg=16, rings=10, pw=0.65)   # 前のポケット
    # かたひもとバンドは、体の面にそわせ、両はしは体の中へ（前は体からはなれて、うかんで見えた）
    for sx in (-1, 1):
        tube(tmp, [Vector((sx * 5.0, 2.6, 24.0)), Vector((sx * 5.8, 5.6, 19.0)), Vector((sx * 6.0, 6.0, 14.0)), Vector((sx * 5.6, 5.4, 8.0)),
                   Vector((sx * 5.0, 1.8, 3.0))], [0.8] * 5, 6, lambda t, a, p, d: hexc("#2a2a2a"))
    tube(tmp, [Vector((-5.5, -4.8, 15.0)), Vector((-3.0, -6.4, 15.0)), Vector((0.0, -6.8, 15.0)), Vector((3.0, -6.4, 15.0)), Vector((5.5, -4.8, 15.0))],
         [0.5] * 5, 5, lambda t, a, p, d: hexc("#e8c040"))
    # わきのポケット（両がわ。上に、ふたのへり）
    for sx in (-1, 1):
        uv_sphere(tmp, Vector((sx * 8.9, -0.6, 9.0)), 1.0, lambda n: scalec(dark, 0.95 + 0.1 * n.z), seg=12, rings=8, scale=Vector((2.4, 3.6, 4.6)))
        uv_sphere(tmp, Vector((sx * 9.3, -0.6, 12.6)), 1.0, lambda n: canvas, seg=10, rings=6, scale=Vector((1.6, 3.2, 1.0)))
    # ふたをとめる 2 本のベルト（ふたから、前のポケットの上まで）と、金具
    for bx in (-3.2, 3.2):
        strap = [Vector((bx, -7.6, 21.0)), Vector((bx, -8.1, 17.5)), Vector((bx * 1.05, -7.9, 13.2)), Vector((bx * 0.95, -8.4, 10.5))]
        tube(tmp, strap, [0.0, 0.55, 0.55, 0.0], 6, lambda t, a, p, d: hexc("#2a2a2a"), oval=(1.6, 0.5))
        uv_sphere(tmp, Vector((bx, -8.5, 13.0)), 1.0, lambda n: hexc("#c8b070"), seg=8, rings=5, scale=Vector((0.9, 0.35, 0.7)))
    # 前のポケットのファスナー（明るい線）
    tube(tmp, [Vector((-5.2, -7.4, 10.2)), Vector((-2.0, -8.5, 10.8)), Vector((2.0, -8.5, 10.8)), Vector((5.2, -7.4, 10.2))],
         [0.0, 0.22, 0.22, 0.0], 5, lambda t, a, p, d: hexc("#d8d0b8"))
    # 下の、こい色の、じょうぶな布（底）
    uv_sphere(tmp, Vector((0, 0, 3.4)), 1.0, lambda n: hexc("#24343a"), seg=16, rings=8, scale=Vector((9.2, 5.8, 3.4)))
    # かべにかける持ち手（せなかの上）
    tube(tmp, [Vector((-2.0, 4.0, 25.2)), Vector((-1.6, 5.2, 27.4)), Vector((1.6, 5.2, 27.4)), Vector((2.0, 4.0, 25.2))],
         [0.0, 0.45, 0.45, 0.0], 6, lambda t, a, p, d: hexc("#2a2a2a"))
    # かべ（せなか）の方へ、少しかたむける
    mb.add(tmp, Matrix.Rotation(math.radians(-10), 4, "X"))
    return build(mb, "Hut_Backpack", smooth=True)


# ---------------------------------------------------------------------------
# テーブルの上：マグ・パンとまな板・地図・本・ランプ。かけ時計・バケツ・ほうき・ほした薬草
# ---------------------------------------------------------------------------
def make_mug():
    mb = MB()
    blue = hexc("#3f6ea8")
    prof = [(0.0, 0.0), (3.0, 0.0), (3.2, 0.3), (3.2, 4.6), (2.8, 4.6), (2.8, 0.8), (0.0, 0.8)]
    white = hexc("#f2f0ea")
    lathe(mb, prof, 32, lambda t, a, p: white if t > 0.5 else blue)
    # 口の、白いまるいふちと、まるい取っ手
    tube(mb, [U(math.cos(TAU * i / 32) * 3.0, 4.62, math.sin(TAU * i / 32) * 3.0) for i in range(33)], [0.24] * 33, 6, lambda t, a, p, d: white)
    q, rr = kit.bent([U(3.0, 3.9, 0), U(4.3, 4.0, 0), U(5.1, 3.1, 0), U(4.8, 1.9, 0), U(3.0, 1.2, 0)], [0.42, 0.4, 0.4, 0.4, 0.42], 4)
    tube(mb, q, rr, 8, lambda t, a, p, d: blue)
    return build(mb, "Hut_Mug", smooth=True)


def make_bread():
    """まな板の上の、いなかパン：こんがりした皮に、ななめの切れ目。切った 1 枚が、前にたおれている"""
    mb = MB()
    ubox(mb, (0, 0.6, 0), (16.0, 1.2, 10.0), lambda n: scalec(WOOD_LIGHT, 1.0 if n.z > 0.5 else 0.8))   # まな板
    crust, dark, flour, crumb = hexc("#c07a3a"), hexc("#8a4e22"), hexc("#f0d8a8"), hexc("#f6e4b8")

    def loaf(t, a, p, d):
        # 切れ目：ななめの 4 本の線（中の白い所が見える）
        s = (p.x * 0.55 + p.y * 0.35) % 1.75
        cut = sstep(0.42, 0.2, abs(s - 0.87)) * sstep(3.6, 4.8, p.z)
        c = mixc(crust, dark, sstep(0.25, 0.95, d.z) * 0.8)
        return mixc(c, flour, cut)
    # 胴：断面は底の平たいかまぼこ。はしは切り口（まっすぐ）
    n = 26
    pts, rr = [], []
    for i in range(n):
        t = i / (n - 1)
        pts.append(U(-7.2 + 10.0 * t, 3.2, 0))
        rr.append(3.25 * math.sqrt(max(0.0, 1.0 - max(0.0, 1.0 - t / 0.42) ** 2.2)) if i else 0.0)
    first = len(mb.V)
    rings = tube(mb, pts, rr, 26, loaf, oval=(0.78, 1.0))
    for v in mb.V[first:]:
        v.z = max(1.2, v.z)
    ring = rings[-1]                                                       # 切り口（まわりに、皮の線）
    cc = mb.v(U(2.8, 3.2, 0), crumb)
    m = len(ring)
    inner = [mb.v(mb.V[i].lerp(mb.V[cc], 0.12), crumb) for i in ring]
    for j in range(m):
        k = (j + 1) % m
        mb.fc((ring[j], ring[k], inner[k], inner[j]), dark)
        mb.fc((inner[j], inner[k], cc), crumb)
    # 切った 1 枚（パンの横に、ねかせてある）
    sl = MB()
    prof = [(math.cos(TAU * j / 26) * 3.2, max(-2.0, math.sin(TAU * j / 26) * 2.5)) for j in range(26)]
    low = [sl.v(Vector((x, y, 0.0)), crust) for x, y in prof]
    top = [sl.v(Vector((x, y, 0.8)), crust) for x, y in prof]
    inn = [sl.v(Vector((x * 0.9, y * 0.9, 0.84)), crumb) for x, y in prof]
    c1 = sl.v(Vector((0, 0.2, 0.84)), crumb)
    for j in range(26):
        k = (j + 1) % 26
        sl.f(low[j], low[k], top[k], top[j])
        sl.fc((top[j], top[k], inn[k], inn[j]), crust)
        sl.fc((inn[j], inn[k], c1), crumb)
    mb.add(sl, Matrix.Translation(U(5.6, 1.2, 0.3)) @ Matrix.Rotation(math.radians(95), 4, "Z"))
    return build(mb, "Hut_Bread", smooth=True, sharp_deg=55)


def make_map():
    """山の地図：等高線・川・登山道（赤い点線）・山のしるし・方位。紙には、おりめと、少しめくれた角"""
    mb = MB()
    paper = hexc("#efe3c4")
    W, D, nx, nz = 18.0, 13.0, 24, 12

    def top(x, z):
        fold = 0.05 * abs(math.sin(math.pi * (x / W + 0.5) * 4)) ** 0.5              # 4 つおりのおりめ
        curl = 0.55 * max(0.0, (x / W + z / D) - 0.72) ** 1.5                          # 右上の角が、めくれている
        return 0.14 + fold + curl
    grid = [[mb.v(U((i / nx - 0.5) * W, top((i / nx - 0.5) * W, (j / nz - 0.5) * D), (j / nz - 0.5) * D),
                  scalec(paper, 0.93 if i % 6 == 0 and 0 < i < nx else 1.0)) for j in range(nz + 1)] for i in range(nx + 1)]
    under = [[mb.v(mb.V[v] - Vector((0, 0, 0.12)), scalec(paper, 0.8)) for v in row] for row in grid]
    for i in range(nx):
        for j in range(nz):
            mb.f(grid[i][j], grid[i + 1][j], grid[i + 1][j + 1], grid[i][j + 1])
            mb.f(under[i][j], under[i][j + 1], under[i + 1][j + 1], under[i + 1][j])
    rim = lambda g: [g[i][0] for i in range(nx)] + [g[nx][j] for j in range(nz)] + [g[i][nz] for i in range(nx, 0, -1)] + [g[0][j] for j in range(nz, 0, -1)]
    a, b = rim(grid), rim(under)
    for k in range(len(a)):
        q = (k + 1) % len(a)
        mb.f(a[k], b[k], b[q], a[q])
    if (mb.V[grid[1][0]] - mb.V[grid[0][0]]).cross(mb.V[grid[0][1]] - mb.V[grid[0][0]]).z < 0:
        mb.F = [f[::-1] for f in mb.F]

    def line(pts, w, col, closed=False, dash=False):
        """紙の上の、平たい線（(x, z) のならび）"""
        m = len(pts)
        rows = []
        for i, (x, z) in enumerate(pts):
            p0, p1 = pts[(i - 1) % m if closed else max(0, i - 1)], pts[(i + 1) % m if closed else min(m - 1, i + 1)]
            dx, dz = p1[0] - p0[0], p1[1] - p0[1]
            ln = math.hypot(dx, dz) or 1.0
            ox, oz = -dz / ln * w / 2, dx / ln * w / 2
            y = top(x, z) + 0.02
            rows.append((mb.v(U(x + ox, y, z + oz), col), mb.v(U(x - ox, y, z - oz), col)))
        for i in range(m if closed else m - 1):
            if dash and i % 3 == 2:
                continue
            A, B = rows[i], rows[(i + 1) % m]
            f = (A[0], A[1], B[1], B[0])
            if (mb.V[f[1]] - mb.V[f[0]]).cross(mb.V[f[2]] - mb.V[f[0]]).z < 0:
                f = f[::-1]
            mb.f(*f)
    brown, blue, red, ink, green = hexc("#a9835a"), hexc("#4a86b8"), hexc("#d2402e"), hexc("#4a3a2c"), hexc("#7fa05a")
    # 等高線：2 つの山
    for cx, cz, r0, n in ((-3.6, 1.4, 3.6, 5), (4.2, -1.6, 2.7, 4)):
        for k in range(n):
            r = r0 * (1.0 - k / n)
            line([(cx + math.cos(t) * r * (1.25 + 0.14 * math.sin(3 * t + k * 0.4)), cz + math.sin(t) * r * (0.95 + 0.12 * math.cos(2 * t + 1 + k * 0.3)))
                  for t in (TAU * i / 40 for i in range(40))], 0.09, brown, closed=True)
    line([(-8.6 + i * 0.62, -4.6 + 1.1 * math.sin(i * 0.42) + 0.09 * i) for i in range(28)], 0.26, blue)      # 川
    line([(-7.4 + 11.4 * t, -2.6 + 5.6 * t - 6.0 * t * t * (1.0 - t) * 1.6 + 0.7 * math.sin(t * 9)) for t in (i / 54 for i in range(55))], 0.2, red, dash=True)   # 登山道
    for x, z, s, c in ((-3.6, 1.4, 0.75, ink), (4.2, -1.6, 0.6, ink)):                                          # 頂上の三角
        line([(x - s * 0.8, z - s * 0.5), (x, z + s * 0.8), (x + s * 0.8, z - s * 0.5)], 0.16, c, closed=True)
    for x, z in ((-6.9, 3.9), (-6.1, 4.4), (-6.4, 3.3), (1.0, 4.2), (1.9, 4.6), (7.0, 1.6), (6.2, 2.1)):       # 林
        line([(x + math.cos(TAU * i / 10) * 0.26, z + math.sin(TAU * i / 10) * 0.26) for i in range(10)], 0.16, green, closed=True)
    line([(7.4, 3.0), (7.4, 5.0)], 0.12, ink)                                                                    # 方位
    line([(7.0, 4.3), (7.4, 5.0), (7.8, 4.3)], 0.12, ink)
    for s0, s1 in (((-0.45, -0.45), (0.45, 0.45)), ((-0.45, 0.45), (0.45, -0.45))):                              # 山小屋の、赤い×
        line([(4.0 + s0[0], 3.0 + s0[1]), (4.0 + s1[0], 3.0 + s1[1])], 0.2, red)
    m = 0.55                                                                                                     # わく
    line([(-W / 2 + m, -D / 2 + m), (W / 2 - m, -D / 2 + m), (W / 2 - m, D / 2 - m), (-W / 2 + m, D / 2 - m), (-W / 2 + m, -D / 2 + m)], 0.09, brown)
    return build(mb, "Hut_Map", smooth=False)


def make_book():
    mb = MB()
    cover = hexc("#8a3a32")
    ubox(mb, (0.15, 0.15, 0), (9.3, 0.3, 12.4), lambda n: scalec(cover, 0.9))          # うらの表紙
    ubox(mb, (0.15, 2.25, 0), (9.3, 0.3, 12.4), lambda n: cover)                       # 表の表紙
    # ページ：小口（切り口）に、紙のかさなりのすじ
    ubox(mb, (0.3, 1.2, 0), (8.8, 1.9, 11.8), lambda n: hexc("#f2ead6"))
    for k in range(5):
        y = 0.45 + k * 0.35
        ubox(mb, (4.71, y, 0), (0.02, 0.05, 11.6), lambda n: hexc("#d8ccb0"))
    # まるい背（背表紙）と、金の帯
    for i in range(12):
        a0, a1 = math.pi * i / 12, math.pi * (i + 1) / 12
        p0 = (-4.5 - 0.5 * math.sin(a0), 1.2 + 1.2 * math.cos(a0))
        p1 = (-4.5 - 0.5 * math.sin(a1), 1.2 + 1.2 * math.cos(a1))
        for z0, z1 in ((-6.2, 6.2),):
            v = [mb.v(U(p0[0], p0[1], z0), cover), mb.v(U(p1[0], p1[1], z0), cover), mb.v(U(p1[0], p1[1], z1), cover), mb.v(U(p0[0], p0[1], z1), cover)]
            mb.f(v[3], v[2], v[1], v[0])   # 外向き（Unity の座標は、Blender では左右がうら返る）
    for zb in (-4.6, -3.9, 3.9, 4.6):
        ubox(mb, (-4.85, 1.2, zb), (0.4, 2.0, 0.22), lambda n: hexc("#d8b04a"))
    # 表紙の、金の四角いかざり
    ubox(mb, (0.3, 2.41, 0), (5.6, 0.02, 0.3), lambda n: hexc("#d8b04a"))
    ubox(mb, (0.3, 2.41, 3.0), (5.6, 0.02, 0.3), lambda n: hexc("#d8b04a"))
    return build(mb, "Hut_Book", smooth=False)


def make_lamp():
    """はりからつるしたランプ（ひもの上のはしが原点）"""
    mb = MB()
    tube(mb, [U(0, 0, 0), U(0, -18.0, 0)], [0.25, 0.25], 4, lambda t, a, p, d: hexc("#3a3a3a"))
    ucyl(mb, (0, -20.0, 0), 2.6, 2.0, IRON, seg=12)
    ucyl(mb, (0, -28.0, 0), 3.2, 1.6, IRON, seg=12)
    for k in range(4):
        a = TAU * k / 4 + 0.4
        tube(mb, [U(math.cos(a) * 3.0, -26.5, math.sin(a) * 3.0), U(math.cos(a) * 2.4, -20.0, math.sin(a) * 2.4)], [0.25, 0.25], 4,
             lambda t, aa, p, d: IRON)
    return build(mb, "Hut_Lamp", smooth=True)


def make_lamp_glow():
    mb = MB()
    uv_sphere(mb, U(0, -23.0, 0), 1.0, lambda n: hexc("#ffd080"), seg=20, rings=14, scale=Vector((2.2, 2.2, 3.4)))
    return build(mb, "Hut_LampGlow", smooth=True)


def make_clock():
    """かけ時計（かべに当てる面が原点。前は +z）"""
    mb = MB()
    face_c = Vector(U(0, 0, 0))
    # 文字盤：Unity の +z（前）を向く円盤
    tmp = MB()
    lathe(tmp, [(0.0, 0.0), (7.0, 0.0), (7.0, 1.6), (6.2, 2.0), (0.0, 2.0)], 28,
          lambda t, a, p: WOOD_DARK if t < 0.7 else hexc("#f6f0e0"))
    for k in range(12):
        a = TAU * k / 12
        box(tmp, Vector((math.cos(a) * 5.2, math.sin(a) * 5.2, 2.1)), (0.5, 0.5, 0.2), SOOT)
    box(tmp, Vector((1.2, 0.6, 2.2)), (3.0, 0.5, 0.2), SOOT)
    box(tmp, Vector((0.2, 2.0, 2.2)), (0.4, 4.4, 0.2), SOOT)
    # Blender の +z（円盤の前）を、Unity の +z（= Blender の -y）へ
    mb.add(tmp, Matrix.Rotation(math.radians(90), 4, "X"))
    # ふりこの箱
    ubox(mb, (0, -12.0, 1.2), (8.0, 14.0, 2.4), WOOD_DARK)
    tube(mb, [U(0, -6.0, 2.6), U(1.0, -15.0, 2.6)], [0.3, 0.3], 4, lambda t, a, p, d: BRASS)
    uv_sphere(mb, U(1.1, -16.0, 2.7), 1.5, lambda n: BRASS, seg=10, rings=6, scale=Vector((1, 0.4, 1)))
    return build(wood_grain(mb), "Hut_Clock", smooth=True)


BUCKET_FOOT = 6.25   # バケツの当たり判定の、まっすぐな足の半径（見た目の外がわが、この太さになる高さまで）


def make_bucket(look=True):
    """ブリキのバケツ。look=False は当たり判定（_Col）：外がわの根もとを、床の下からのまっすぐな足にし、
    取っ手の両はしもとじる（とじた形なら、しゃくとりむしの足もとの点が物の中かどうか、わかる：SurfaceProbe.InsideSolid）。
    見た目のとおりだと、上ほど広がる外がわの根もとに頭がもぐって、うすい底の中へ入りこみ、登れなかった"""
    mb = MB()
    tin = hexc("#a8acb0")
    prof = [(0.0, 0.0), (6.0, 0.0), (7.2, 10.0), (6.8, 10.0), (5.6, 0.8), (0.0, 0.8)]
    if not look:
        foot_z = (BUCKET_FOOT - 6.0) / (7.2 - 6.0) * 10.0   # 見た目の外がわが、足と同じ太さになる高さ（そこから上は、見た目と同じ面）
        prof = [(0.0, -0.6), (BUCKET_FOOT, -0.6), (BUCKET_FOOT, foot_z)] + prof[2:]
    lathe(mb, prof, 36 if look else 22, lambda t, a, p: scalec(tin, 0.8 + 0.25 * max(0.0, math.cos(a - 0.6))) if t < 0.55 else hexc("#5a5e62"))
    if look:
        # 口のまるいふちと、胴の 2 本の輪
        for z, r, th in ((10.0, 7.0, 0.34), (7.0, 6.92, 0.18), (2.6, 6.38, 0.18)):
            ring = [U(math.cos(TAU * i / 36) * r, z, math.sin(TAU * i / 36) * r) for i in range(37)]
            tube(mb, ring, [th] * 37, 6, lambda t, a, p, d: scalec(tin, 0.92))
    handle = [U(-7.0, 9.5, 0), U(-5.0, 15.0, 0), U(0, 17.0, 0), U(5.0, 15.0, 0), U(7.0, 9.5, 0)]
    radii = [0.35] * 5
    if not look:
        handle = [U(-7.0, 9.0, 0)] + handle + [U(7.0, 9.0, 0)]   # 両はしは、かべの中で細くとじる
        radii = [0.0] + radii + [0.0]
    if look:
        handle, radii = kit.bent(handle, radii, 5)
    tube(mb, handle, radii, 8 if look else 5, lambda t, a, p, d: IRON)
    # 当たり判定は、底と足の角を分ける（なめらかな法線のままだと、足の下の方が下を向き、床から見て「ひさし」になって登れない）
    return build(mb, "Hut_Bucket" if look else "Hut_Bucket_Col", smooth=True, sharp_deg=None if look else 40)


def make_broom():
    """かべにもたれたほうき（床の点が原点。かべは -z のがわ）"""
    mb = MB()
    tmp = MB()
    tube(tmp, [Vector((0, 0, 12.0)), Vector((0, 0, 58.0))], [0.8, 0.8], 8, lambda t, a, p, d: WOOD_LIGHT)
    rnd = random.Random(11)
    for k in range(60):
        a = rnd.uniform(0, TAU)
        r = rnd.uniform(0.2, 1.0)
        top = Vector((math.cos(a) * r * 1.2, math.sin(a) * r * 0.5, 13.0))
        bot = Vector((math.cos(a) * r * 4.5, math.sin(a) * r * 1.6, 0.2))
        c = mixc(hexc("#d8b860"), hexc("#b89040"), rnd.random())
        tube(tmp, [top, bot], [0.18, 0.12], 3, lambda t, aa, p, d, c=c: c)
    tube(tmp, [Vector((-1.3, 0, 11.5)), Vector((1.3, 0, 11.5))], [0.6, 0.6], 6, lambda t, a, p, d: hexc("#b84a3a"))
    mb.add(tmp, Matrix.Rotation(math.radians(-14), 4, "X"))
    return build(wood_grain(mb, slim=6.0), "Hut_Broom", smooth=True)


def make_herbs():
    """かべの上の方に、ひもでつるした薬草の束（ひもの左はしが原点。かべにそって東へのびる）"""
    mb = MB()
    tube(mb, [U(0, 0, 0), U(16.0, -1.5, 0), U(32.0, 0, 0)], [0.25, 0.25, 0.25], 4, lambda t, a, p, d: hexc("#c8a874"))
    rnd = random.Random(13)
    for k in range(5):
        x = 4.0 + k * 6.0
        y0 = -1.0 - 1.5 * math.sin(math.pi * x / 32.0)
        g = mixc(hexc("#6a8a4a"), hexc("#8a9a5a"), rnd.random())
        flower = hexc("#a87ab8") if k == 2 else scalec(g, 1.1)
        for s in range(9):
            a = rnd.uniform(-0.5, 0.5)
            end = U(x + math.sin(a) * 2.0, y0 - rnd.uniform(6.0, 9.0), rnd.uniform(-1.0, 1.0))
            tube(mb, [U(x, y0, 0), end], [0.3, 0.15], 3, lambda t, aa, p, d, g=g: g)
            uv_sphere(mb, end, 0.8, lambda n, f=flower: f, seg=5, rings=3)
        tube(mb, [U(x - 0.6, y0 - 1.0, 0), U(x + 0.6, y0 - 1.0, 0)], [0.5, 0.5], 4, lambda t, a, p, d: hexc("#b84a3a"))
    return build(mb, "Hut_Herbs", smooth=True)


# ---------------------------------------------------------------------------
# ツバメの巣（はりの上。どろのおわん）・ネズミの穴（かべのすそ）
# ---------------------------------------------------------------------------
def make_nest():
    mb = MB()
    mud = hexc("#8a6a4a")
    prof = [(0.0, 0.0), (3.0, 0.0), (5.2, 1.6), (6.0, 4.0), (5.4, 4.4), (4.6, 2.4), (0.0, 1.8)]
    def pellet(p):
        # どろのつぶ（口にくわえて運んだ、まるいつぶを、だんだんに積む）
        return 0.5 + 0.5 * math.sin(p.z * 3.2) * math.sin(math.atan2(p.y, p.x) * 14.0 + p.z * 1.7)
    lathe(mb, prof, 48, lambda t, a, p: scalec(mixc(mud, hexc("#a8865c"), 0.5 + 0.5 * noise.noise(p * 0.8)), 0.82 + 0.22 * pellet(p)),
          rfn=lambda t, a: 1.0 + 0.06 * noise.noise(Vector((math.cos(a) * 2, math.sin(a) * 2, t * 4))))
    rnd = random.Random(17)
    for k in range(34):
        a = rnd.uniform(0, TAU)
        r = rnd.uniform(4.6, 6.2)
        p0 = U(math.cos(a) * r, rnd.uniform(2.0, 4.4), math.sin(a) * r)
        p1 = p0 + Vector((rnd.uniform(-1.5, 1.5), rnd.uniform(-1.5, 1.5), rnd.uniform(-0.6, 0.4)))
        tube(mb, [p0, p1], [0.12, 0.08], 3, lambda t, aa, p, d: hexc("#d8c080"))
    return build(mb, "Hut_Nest", smooth=True)


def make_mouse_hole():
    """かべのすそのネズミの穴（かべに当てる面が原点。前は +z）と、まわりの木くず"""
    mb = MB()
    n = 20
    w, h = 5.0, 6.5
    c0 = mb.v(U(0, 0.05, 0.12), SOOT)
    ring = [mb.v(U(math.cos(math.pi * i / n) * w, math.sin(math.pi * i / n) * h + 0.05, 0.12), SOOT) for i in range(n + 1)]
    for i in range(n):
        mb.f(c0, ring[i + 1], ring[i])   # 部屋の方（+z）を向く
    # 穴のふち（かじった木）
    arc = [U(math.cos(math.pi * i / n) * (w + 0.5), math.sin(math.pi * i / n) * (h + 0.5), 0.3) for i in range(n + 1)]
    tube(mb, arc, [0.7] * (n + 1), 6, lambda t, a, p, d: hexc("#d6a66c"))
    rnd = random.Random(19)
    for k in range(10):
        p = U(rnd.uniform(-8, 8), 0.3, rnd.uniform(1.5, 7.0))
        uv_sphere(mb, p, 1.0, lambda nn: hexc("#e2c08c"), seg=5, rings=3, scale=Vector((rnd.uniform(0.6, 1.2), rnd.uniform(0.3, 0.6), 0.2)))
    return build(mb, "Hut_MouseHole", smooth=True)


# ---------------------------------------------------------------------------
# 小さな物（押すと動く）：パンくず・ひまわりのたね・マッチ・ボタン
# ---------------------------------------------------------------------------
def make_crumb():
    mb = MB()
    uv_sphere(mb, U(0, 0.35, 0), 1.0, lambda n: mixc(hexc("#c08a4a"), hexc("#f0d8a0"), sstep(-0.1, 0.35, n.z)), seg=18, rings=11,
              scale=Vector((0.6, 0.45, 0.38)))
    for i, p in enumerate(mb.V):                                       # ちぎれたパンの、でこぼこ
        k = 1.0 + 0.2 * noise.noise(p * 3.4) + 0.1 * noise.noise(p * 8.0)
        mb.V[i] = Vector((p.x * k, p.y * k, max(0.0, 0.35 + (p.z - 0.35) * k)))
    mb.xform(Matrix.Scale(0.55, 4))   # 本物の大きさ（しゃくとりむしの体長くらい）
    return build(mb, "Hut_Crumb", smooth=True)


def make_seed():
    mb = MB()
    uv_sphere(mb, U(0, 0.3, 0), 1.0, lambda n: hexc("#2e2a28"), seg=20, rings=16,
              scale=Vector((0.4, 0.3, 0.9)), rot=Quaternion((1.0, 0.0, 0.0), math.pi / 2))
    # ヒマワリの種：たての白いすじ（まわりに 6 本）。先は、つんととがる
    for i, p in enumerate(mb.V):
        t = clamp01((-p.y / 0.9 + 1.0) / 2.0)
        mb.V[i] = Vector((p.x * (1.0 - 0.35 * t), p.y - 0.12 * max(0.0, t - 0.8) * 5.0, 0.3 + (p.z - 0.3) * (1.0 - 0.3 * t)))
    white = hexc("#e8e2d4")
    for q, ids in enumerate(list(mb.F)):
        if q % 20 % 4 == 1 and 20 * 2 <= q < 20 * 14:
            mb.FC[ids] = white
    mb.xform(Matrix.Scale(0.5, 4))   # 本物の大きさ（しゃくとりむしの体長くらい）
    return build(mb, "Hut_Seed", smooth=True)


def make_match():
    mb = MB()
    ubox(mb, (0, 0.22, 0), (0.45, 0.45, 4.4), hexc("#e2c48a"))
    uv_sphere(mb, U(0, 0.42, 2.3), 0.42, lambda n: mixc(hexc("#8e2620"), hexc("#d2463a"), sstep(-0.4, 0.5, n.z)), seg=16, rings=11, scale=Vector((0.95, 1.35, 0.95)))
    mb.xform(Matrix.Scale(0.45, 4))   # 本物の大きさ（しゃくとりむしの体長くらい）
    return build(mb, "Hut_Match", smooth=True)


def make_button():
    mb = MB()
    # ふちがもり上がって、まん中がくぼむ。穴は 4 つ、まるく黒い
    red, lite, hole = hexc("#c84a5a"), hexc("#e27884"), hexc("#4a141e")
    lathe(mb, [(0.0, 0.0), (1.02, 0.0), (1.2, 0.12), (1.22, 0.3), (1.08, 0.46), (0.9, 0.42), (0.78, 0.33), (0.0, 0.32)], 32,
          lambda t, a, p: mixc(red, lite, sstep(0.36, 0.46, p.z)), fine=2)
    for k in range(4):
        a = TAU * k / 4 + 0.78
        uv_sphere(mb, U(math.cos(a) * 0.32, 0.325, math.sin(a) * 0.32), 0.14, lambda n: hole, seg=12, rings=6, scale=Vector((1, 1, 0.12)))
    mb.xform(Matrix.Scale(0.5, 4))   # 本物の大きさ（しゃくとりむしの体長くらい）
    return build(mb, "Hut_Button", smooth=True)


def make_potted_plant():
    """窓台の鉢植え（ゼラニウム）：素焼きの鉢に、まるい緑の葉と、赤い花のかたまり。木の色ばかりの部屋の、緑と赤の差し色"""
    mb = MB()
    clay, clay_dark = hexc("#c8693e"), hexc("#9a4a2a")
    lathe(mb, [(0.0, 0.0), (2.0, 0.0), (2.3, 0.3), (2.9, 4.6), (3.3, 4.8), (3.3, 5.6), (2.85, 5.6), (2.7, 5.2), (0.0, 5.2)], 24,
          lambda t, a, p: mixc(clay_dark, clay, sstep(0.0, 4.8, p.z)) if p.z < 4.7 else mixc(clay, hexc("#e08a5a"), 0.3), center=U(0, 0, 0))
    rnd = random.Random(21)
    leaf, leaf2 = hexc("#3d7a34"), hexc("#6aa84a")
    # まるい葉（ふちが波うつ、うすい円ばん）を、鉢から外と上へ
    for k in range(16):
        a = rnd.uniform(0, TAU)
        out = Vector((math.cos(a), math.sin(a), 0))
        base = U(0, 5.0, 0) + out * rnd.uniform(0.3, 1.5)
        tip = base + out * rnd.uniform(1.8, 3.2) + Vector((0, 0, rnd.uniform(0.8, 2.6)))
        tube(mb, [base, base.lerp(tip, 0.5) + Vector((0, 0, 0.4)), tip], [0.12, 0.1, 0.08], 4, lambda t, aa, p, d: leaf)
        c = leaf if k % 2 else leaf2
        uv_sphere(mb, tip + Vector((0, 0, 0.1)), 1.0, lambda n, c=c: mixc(c, hexc("#2a5a26"), 0.35 if n.z < 0 else 0.0), seg=10, rings=4,
                  scale=Vector((1.25, 1.25, 0.18)))
    # 赤い花のかたまり（長いくきの先に、小さな花をまるく）
    for k in range(3):
        a = TAU * k / 3 + 0.4
        top = U(0, 0, 0) + Vector((math.cos(a) * 1.4, math.sin(a) * 1.4, 10.5 + k * 0.8))
        tube(mb, [U(0, 5.0, 0), U(0, 5.0, 0).lerp(top, 0.5) + Vector((0, 0, 0.6)), top], [0.13, 0.1, 0.08], 4, lambda t, aa, p, d: leaf)
        for f in range(14):
            zf = 1.0 - 2.0 * (f + 0.5) / 14
            ph = f * 2.39996
            d = Vector((math.cos(ph) * math.sqrt(max(0.0, 1 - zf * zf)), math.sin(ph) * math.sqrt(max(0.0, 1 - zf * zf)), zf * 0.8 + 0.3))
            uv_sphere(mb, top + d * 0.75, 0.42, lambda n: mixc(hexc("#d8303a"), hexc("#ff6a6a"), sstep(-0.2, 0.9, n.z)), seg=6, rings=4)
    return build(mb, "Hut_Plant", smooth=True)


def make_pitcher():
    """青いホーローの水さし（白いふちと、取っ手）：木の色の部屋の、すずしい青の差し色"""
    mb = MB()
    blue, white = hexc("#3a64b0"), hexc("#f2f0ea")
    prof = [(0.0, 0.0), (2.6, 0.0), (2.9, 0.4), (3.3, 3.0), (3.2, 5.6), (2.5, 7.8), (2.4, 8.6), (2.7, 9.2), (2.6, 9.3), (2.2, 9.0), (2.0, 1.0), (0.0, 1.0)]
    lathe(mb, prof, 32, lambda t, a, p: white if p.z > 8.7 or p.z < 0.25 else mixc(blue, hexc("#5a84d0"), 0.35 * max(0.0, math.cos(a - 0.6))),
          center=U(0, 0, 0), fine=2)
    # 注ぎ口（ふちの前に、少しとがる）と、取っ手
    tube(mb, [U(2.2, 8.8, 0), U(3.2, 9.3, 0), U(3.9, 9.6, 0)], [0.5, 0.35, 0.0], 8, lambda t, a, p, d: white)
    q, rr = kit.bent([U(-2.4, 8.0, 0), U(-4.0, 8.0, 0), U(-5.0, 6.6, 0), U(-4.7, 4.4, 0), U(-3.1, 2.9, 0)], [0.45] * 5, 4)
    tube(mb, q, rr, 10, lambda t, a, p, d: blue)
    return build(mb, "Hut_Pitcher", smooth=True)


def make_curtains():
    """窓のカーテン（左右 2 まい）とカーテンレール。原点は、窓のまん中の下のかべの面（床の高さ）。前（部屋の方）は +z。
    赤と白のチェックの布に、ひだ。まん中の高さで、ひもでたばねる（見た目だけ。当たり判定なし）"""
    mb = MB()
    w = 40.0
    top, bottom = 73.0, 30.0
    red, white = hexc("#c23a36"), hexc("#f4efe4")

    def cloth(p):
        s = (math.sin(p.x * 0.9) > 0.0) + (math.sin(p.y * 0.9) > 0.0)
        return mixc(white, red, 0.15 if s == 0 else 0.55 if s == 1 else 0.95)
    for sx in (-1, 1):
        x_in, x_out = sx * (w / 2 - 3.0), sx * (w / 2 + 9.0)   # 窓のわくに少しかかる
        nx, ny = 18, 30
        # 布は両面（表と、少しかべ寄りのうら。どちらから見ても見える）
        for back in (False, True):
            rows = []
            for j in range(ny + 1):
                v = j / ny
                y = lerp(bottom, top, v)
                tie = 1.0 - 0.55 * math.exp(-((y - 48.0) / 7.0) ** 2)   # たばねた所は、細くしぼる
                row = []
                for i in range(nx + 1):
                    u = i / nx
                    x = lerp(x_out, lerp(x_out, x_in, tie), u)
                    z = 0.5 + 0.9 * (0.5 + 0.5 * math.sin(u * nx * 0.9)) * (0.6 + 0.4 * tie) + 1.2 * (1.0 - tie) - (0.12 if back else 0.0)
                    c = cloth(Vector((x * 1.0, y, 0.0)))
                    row.append(mb.v(U(x, y, z), scalec(c, 0.8) if back else c))
                rows.append(row)
            for j in range(ny):
                for i in range(nx):
                    q = [rows[j][i], rows[j][i + 1], rows[j + 1][i + 1], rows[j + 1][i]]
                    if (sx > 0) != back:
                        q.reverse()
                    mb.f(*q)
        # たばねる、ひも
        tx = lerp(x_out, lerp(x_out, x_in, 0.45), 0.5)
        tube(mb, [U(x_out, 48.0, 0.3), U(tx, 48.4, 2.6), U(lerp(x_out, x_in, 0.45), 48.0, 0.6)], [0.6, 0.6, 0.6], 6, lambda t, a, p, d: hexc("#7a2a26"))
    # カーテンレール（木の丸棒）と、はしの玉
    tube(mb, [U(-w / 2 - 11.0, top + 1.0, 1.4), U(w / 2 + 11.0, top + 1.0, 1.4)], [0.7, 0.7], 8, lambda t, a, p, d: WOOD_DARK)
    for sx in (-1, 1):
        uv_sphere(mb, U(sx * (w / 2 + 11.5), top + 1.0, 1.4), 1.1, lambda n: WOOD_DARK, seg=8, rings=6)
        tube(mb, [U(sx * (w / 2 + 9.0), top + 1.0, 1.4), U(sx * (w / 2 + 9.0), top + 1.0, -0.4)], [0.5, 0.5], 6, lambda t, a, p, d: WOOD_DARK)   # かべの金具
    return build(mb, "Hut_Curtains", smooth=True)


MAKERS = [
    make_walls, make_walls_col, make_roof, make_roof_col, make_beams, make_door, make_view,
    make_stove, make_stove_fire, make_kettle, make_firewood, make_table, make_bench, make_bunk, make_shelf,
    make_rug, make_doormat, make_boots, make_boots_col, make_backpack, lambda: make_backpack(False), make_mug, make_bread, make_map, make_book,
    make_lamp, make_lamp_glow, make_clock, make_bucket, lambda: make_bucket(False), make_broom, make_herbs, make_nest, make_mouse_hole,
    make_crumb, make_seed, make_match, make_button, make_curtains, make_potted_plant, make_pitcher,
]


def main():
    fbx_dir, blend_out = parse_args()
    os.makedirs(fbx_dir, exist_ok=True)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    kit.VC_MATERIAL = None
    objs = []
    for mk in MAKERS:
        ob = mk()
        p = kit.export_fbx(ob, fbx_dir)
        print("exported", ob.name, len(ob.data.vertices), "verts ->", os.path.basename(p))
        objs.append(ob)
    x = 0.0
    for ob in objs:
        if ob.name in ("Hut_Walls", "Hut_Walls_Col", "Hut_Roof", "Hut_Roof_Col", "Hut_Beams", "Hut_Door", "Hut_View"):
            continue
        w = max(ob.dimensions.x, 1.0)
        ob.location = (x + w / 2, 200.0, 0)
        x += w + 4.0
    bpy.ops.wm.save_as_mainfile(filepath=blend_out, compress=True)
    print("saved", blend_out)


if __name__ == "__main__":
    main()
