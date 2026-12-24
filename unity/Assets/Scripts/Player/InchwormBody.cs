using System.Collections.Generic;
using UnityEngine;

namespace Shakutori
{
    /// <summary>
    /// Blender で作った「まっすぐな」しゃくとりむしのメッシュを、体の中心線（BodyCurve）に沿って曲げる。
    /// 変形に必要な情報（体のどこか s・断面内の位置・法線）は Blender 側で UV1〜UV3 に書き込んである。
    /// どの部品（体・目・目の光・触角・胸脚・腹脚・口）かは、頂点カラーのアルファに番号で書いてある（Blender の PART_*）。
    /// まばたき・目線・触角のゆれ・脚のふんばり・脚のこぎ・体節のふくらみと伸び縮み・体の太さ・首の動き を、頂点を動かしてえがく。
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class InchwormBody : MonoBehaviour
    {
        public float lengthScale = 1f;

        Mesh _mesh;
        Vector3[] _verts;
        Vector3[] _norms;
        int[] _i0;
        float[] _t;
        float[] _ox, _oy, _nf, _ns, _nu;
        float _sideSign = 1f;
        int _samples = -1;
        float[] _s;
        bool _ready;
        // 同じ体の位置（輪）の頂点をまとめて、向きの計算を輪ごとに 1 回だけにする
        int[] _ring;
        int[] _ringA;
        float[] _ringT;
        Vector3[] _rp, _rs, _ru, _rt;
        float[] _rg;   // 輪ごとの、体の太さ

        /// <summary>輪の数（テスト用）。</summary>
        public int RingCount => _ringA != null ? _ringA.Length : 0;

        /// <summary>頭のまん中の、体の位置 s（Blender の make_inchworm の HEAD_C）と、せなかの方への高さ。</summary>
        public const float HeadS = 0.922f, HeadLift = 0.026f;
        /// <summary>頭の大きさ（ぼうし・めがねは、半径 0.064 の頭に合わせて作ってあるので、この分だけ大きくのせる。Blender の WEAR_SCALE）。</summary>
        public const float HeadScale = 0.078f / 0.064f;
        /// <summary>首：ここから先が頭（首をふるとき、体の輪を少しずつ回しはじめる所・回しおわる所）と、回すときの中心。</summary>
        public const float NeckS0 = 0.80f, NeckS1 = 0.885f, NeckPivot = 0.858f;
        /// <summary>頭のまん中・頭の前・せなかの向き（ぼうしやめがねをのせる。Apply のたびに新しくなる）。</summary>
        public Vector3 HeadCenter { get; private set; }
        public Vector3 HeadForward { get; private set; } = Vector3.forward;
        public Vector3 HeadUp { get; private set; } = Vector3.up;
        /// <summary>体の大きさ（ぼうしやめがねも、同じだけ大きくする）。</summary>
        public float Scale => lengthScale;
        /// <summary>Apply した回数（頭の向きが新しくなったか）。</summary>
        public int Applied { get; private set; }

        // ---- 表情と体の動き（コントローラーが毎フレーム決める。0 なら、もとの形のまま） ----
        /// <summary>まぶたの閉じぐあい（0 = 開いている、1 = 閉じている）。</summary>
        public float blink;
        /// <summary>とじた目の形（0 = すやすやの線、1 = にっこりの山形）。</summary>
        public float eyeSmile;
        /// <summary>目線（-1〜1。x = 右、y = 上）。目の光を、見る方へずらす。</summary>
        public Vector2 gaze;
        /// <summary>触角のゆれ（-1〜1。x = 右、y = 上）。先ほど大きく動く。</summary>
        public Vector2 antenna;
        /// <summary>腹脚（尾の方）・胸脚（頭の方）のふんばり（0〜1）：脚先を面へおしつけて、ぺたっと広げる。</summary>
        public float tailGrip, headGrip;
        /// <summary>胸脚のこぎ（0〜1）と、その位相（糸をたぐる・泳ぐ）。</summary>
        public float legPaddle, legPhase;
        /// <summary>脚をちぢめて、細い物をはさむ（0〜1）。</summary>
        public float legPinch;
        /// <summary>体節のふくらみの波（0〜0.1 くらい）と、伸び縮みの波（0〜0.4 くらい）と、その位相（ラジアン）。</summary>
        public float segmentBulge, segmentStretch, segmentPhase;
        /// <summary>首の動き（度）：yaw = 右をむく、pitch = 上をむく、roll = 右へかしげる。</summary>
        public float headYaw, headPitch, headRoll;
        /// <summary>体の太さの変化（+0.1 で 1 割太い）：ちぢむと太く、のびると細く。頭と脚は、そのまま。</summary>
        public float girth;
        /// <summary>尾から頭へ流れるふくらみ（大きさ 0〜0.15 と、いまの場所 s）：後ろの体を引きよせた力が、前へ伝わる。</summary>
        public float surge, surgeS;
        /// <summary>触角をしまう（0〜1。ぼうしをかぶっているとき）。</summary>
        public float antennaHide;

        /// <summary>体の部品（テスト用）。</summary>
        public enum Part : byte { Body, Eye, Highlight, Antenna, ChestLeg, Proleg, Mouth }
        Part[] _part;
        float[] _eyeX, _eyeY;                   // 目のまん中（左 0・右 1）
        float[] _partW;                         // 触角：付け根からの割合。脚：脚先ほど 1
        byte[] _legIndex;                       // 胸脚の何番目か（こぎの位相をずらす）
        float[] _ringS;

        /// <summary>体の節のはじめと終わりと長さ（Blender の S0・S1・SEGLEN）。</summary>
        public const float SegS0 = 0.04f, SegS1 = 0.88f, SegLen = (SegS1 - SegS0) / 13f;

        // 口（にっこりの線）のまん中と向き（ふつうの形のとき）
        float _mouthS = -1f, _mouthX, _mouthY, _mouthNf, _mouthNs, _mouthNu;
        /// <summary>口のまん中と、口の向き（WormWear が、あいた口をえがく）。</summary>
        public Vector3 MouthCenter { get; private set; }
        public Vector3 MouthNormal { get; private set; } = Vector3.forward;

        /// <summary>その部品の頂点の数（テスト用）。</summary>
        public int PartCount(Part p)
        {
            if (_part == null) return 0;
            int n = 0;
            foreach (var q in _part) if (q == p) n++;
            return n;
        }

        /// <summary>i 番目の頂点が、どの部品か（テスト用）。</summary>
        public Part PartOf(int i) => _part[i];

        public void Init(int samples)
        {
            var mf = GetComponent<MeshFilter>();
            Mesh src = mf.sharedMesh;
            if (src == null) return;
            if (_mesh == null)
            {
                _mesh = Instantiate(src);
                _mesh.name = "InchwormDeformed";
                _mesh.MarkDynamic();
                mf.sharedMesh = _mesh;
            }
            int n = src.vertexCount;
            var uv1 = new List<Vector2>();
            var uv2 = new List<Vector2>();
            var uv3 = new List<Vector2>();
            src.GetUVs(1, uv1);
            src.GetUVs(2, uv2);
            src.GetUVs(3, uv3);
            if (uv1.Count != n || uv2.Count != n || uv3.Count != n)
            {
                Debug.LogError("[InchwormBody] 変形用 UV がありません。Blender の出力を確認してください。");
                return;
            }
            _verts = new Vector3[n];
            _norms = new Vector3[n];
            _s = new float[n];
            _ox = new float[n];
            _oy = new float[n];
            _nf = new float[n];
            _ns = new float[n];
            _nu = new float[n];
            for (int i = 0; i < n; i++)
            {
                _s[i] = uv1[i].x;
                _nf[i] = uv1[i].y;
                _ox[i] = uv2[i].x;
                _oy[i] = uv2[i].y;
                _ns[i] = uv3[i].x;
                _nu[i] = uv3[i].y;
            }

            // FBX の座標変換で左右が反転していないかを「符号付き体積」で判定する
            int[] tris = src.triangles;
            float vOrig = SignedVolume(src.vertices, tris);
            var rec = new Vector3[n];
            for (int i = 0; i < n; i++) rec[i] = new Vector3(_ox[i], _oy[i], _s[i]);
            float vRec = SignedVolume(rec, tris);
            _sideSign = Mathf.Sign(vOrig) == Mathf.Sign(vRec) ? 1f : -1f;

            SetSamples(samples);
            _ready = true;
        }

        void SetSamples(int samples)
        {
            _samples = samples;
            int K = samples - 1;
            int n = _s.Length;
            _i0 = new int[n];
            _t = new float[n];
            for (int i = 0; i < n; i++)
            {
                float f = _s[i] * K;
                int i0 = Mathf.Clamp(Mathf.FloorToInt(f), 0, K - 1);
                _i0[i] = i0;
                _t[i] = f - i0;
            }
            // 同じ体の位置の頂点（体の輪・目のまわりなど）をまとめる
            var map = new Dictionary<int, int>();
            var ra = new List<int>();
            var rt = new List<float>();
            _ring = new int[n];
            for (int i = 0; i < n; i++)
            {
                int key = Mathf.RoundToInt(_s[i] * 100000f);
                if (!map.TryGetValue(key, out int r))
                {
                    r = ra.Count;
                    map[key] = r;
                    ra.Add(_i0[i]);
                    rt.Add(_t[i]);
                }
                _ring[i] = r;
            }
            _ringA = ra.ToArray();
            _ringT = rt.ToArray();
            _rp = new Vector3[_ringA.Length];
            _rs = new Vector3[_ringA.Length];
            _ru = new Vector3[_ringA.Length];
            _rt = new Vector3[_ringA.Length];
            _rg = new float[_ringA.Length];
            _ringS = new float[_ringA.Length];
            for (int i = 0; i < n; i++) _ringS[_ring[i]] = _s[i];
            Classify();
        }

        /// <summary>頂点カラーのアルファの番号（Blender の PART_*）から、部品を決める。</summary>
        static Part PartFromAlpha(float a) =>
            a > 0.95f ? Part.Body : a > 0.85f ? Part.Eye : a > 0.75f ? Part.Highlight : a > 0.65f ? Part.Antenna
            : a > 0.55f ? Part.ChestLeg : a > 0.45f ? Part.Proleg : Part.Mouth;

        /// <summary>部品を見分けて、部品ごとの重み（触角・脚は先ほど 1）と、目と口のまん中を調べる。</summary>
        void Classify()
        {
            int n = _s.Length;
            _part = new Part[n];
            _partW = new float[n];
            _legIndex = new byte[n];
            var src = GetComponent<MeshFilter>().sharedMesh;
            var colors = src != null ? src.colors : null;
            _eyeX = new float[2];
            _eyeY = new float[2];
            _mouthS = -1f;
            if (colors == null || colors.Length != n)
            {
                Debug.LogError("[InchwormBody] 頂点カラー（部品の番号）がありません。Blender の出力を確認してください。");
                return;
            }
            var eyeN = new int[2];
            float ss = 0f, sx = 0f, sy = 0f;
            int mn = 0;
            for (int i = 0; i < n; i++)
            {
                float s = _s[i], oy = _oy[i];
                var part = _part[i] = PartFromAlpha(colors[i].a);
                switch (part)
                {
                    case Part.Eye:
                    {
                        int e = EyeOf(_ox[i]);
                        _eyeX[e] += _ox[i];
                        _eyeY[e] += oy;
                        eyeN[e]++;
                        break;
                    }
                    case Part.Antenna:
                        _partW[i] = Mathf.Clamp01((oy - 0.095f) / 0.055f);
                        break;
                    case Part.ChestLeg:
                        _legIndex[i] = (byte)Mathf.Clamp(Mathf.RoundToInt((s - (SegS0 + SegLen * 10.5f)) / SegLen), 0, 2);
                        _partW[i] = Mathf.Clamp01((-oy - 0.03f) / 0.03f);
                        break;
                    case Part.Proleg:
                        _partW[i] = Mathf.Clamp01((-oy - 0.03f) / 0.03f);
                        break;
                    case Part.Mouth:
                        ss += s; sx += _ox[i]; sy += oy;
                        mn++;
                        break;
                }
            }
            for (int e = 0; e < 2; e++)
            {
                if (eyeN[e] == 0) continue;
                _eyeX[e] /= eyeN[e];
                _eyeY[e] /= eyeN[e];
            }
            if (mn > 0)
            {
                // 口の向きは、頭のまん中から口への向き（頭は丸い）
                _mouthS = ss / mn; _mouthX = sx / mn; _mouthY = sy / mn;
                var d = new Vector3(_mouthX, _mouthY - HeadLift, _mouthS - HeadS).normalized;
                _mouthNs = d.x; _mouthNu = d.y; _mouthNf = d.z;
            }
        }

        int EyeOf(float ox) => ox * _sideSign >= 0f ? 1 : 0;

        /// <summary>i 番目の頂点の、断面の中の位置（ox・oy）と、前後のずれ（of）に、表情と体の動きを足す。</summary>
        void Feature(int i, ref float ox, ref float oy, ref float of)
        {
            switch (_part[i])
            {
                case Part.Body:
                {
                    // 体の太さ：体節のふくらみ（節ごと）・ちぢみのびの太さ・尾から頭へ流れるふくらみ（輪ごとに計算ずみ）
                    float f = _rg[_ring[i]];
                    ox *= f;
                    oy *= f;
                    break;
                }
                case Part.Eye:
                {
                    // まばたき：目を上下からつぶして、横一本の線に（とじた目は、少し下へふくらんだ「すやすや」の線）
                    int e = EyeOf(_ox[i]);
                    float shut = Mathf.Clamp01(blink);
                    float dx = Mathf.Clamp((ox - _eyeX[e]) / EyeR, -1f, 1f);
                    float y = _eyeY[e] + (oy - _eyeY[e]) * (1f - 0.9f * shut) + Mathf.Lerp(-0.005f, 0.014f, eyeSmile) * shut * (1f - dx * dx);
                    of = (oy - y) * EyeSlope;   // 目は頭の丸みにそって、かたむいている
                    oy = y;
                    break;
                }
                case Part.Highlight:
                {
                    int e = EyeOf(_ox[i]);
                    // 目線：光を、見る方へずらす。まばたきで目をつぶると、光は目の中へかくれる
                    float gx = Mathf.Clamp(gaze.x, -1f, 1f) * 0.0075f * _sideSign, gy = Mathf.Clamp(gaze.y, -1f, 1f) * 0.006f;
                    ox += gx;
                    oy += gy;
                    of = -gy * EyeSlope - gx * Mathf.Sign(_ox[i]) * EyeSlopeX;
                    // （光は目より前に出ているので、頭の中へしまう）
                    float hide = Mathf.Clamp01((blink - 0.25f) / 0.35f);
                    ox = Mathf.Lerp(ox, _eyeX[e] * 0.3f, hide);
                    oy = Mathf.Lerp(oy, HeadLift + (_eyeY[e] - HeadLift) * 0.3f, hide);
                    of = Mathf.Lerp(of, HeadS - _s[i], hide);
                    break;
                }
                case Part.Antenna:
                {
                    // 触角：付け根から先へ、しなる（x = 横、y = 前後）
                    float w = _partW[i];
                    w *= w;
                    float ax = Mathf.Clamp(antenna.x, -1f, 1f), ay = Mathf.Clamp(antenna.y, -1f, 1f);
                    ox += ax * 0.026f * w * _sideSign;
                    of -= ay * 0.028f * w;
                    oy -= (ax * ax + ay * ay) * 0.007f * w;
                    if (antennaHide > 1e-3f)
                    {
                        ox = Mathf.Lerp(ox, 0f, antennaHide);
                        oy = Mathf.Lerp(oy, HeadLift, antennaHide);
                        of = Mathf.Lerp(of, HeadS - _s[i], antennaHide);
                    }
                    break;
                }
                case Part.ChestLeg:
                case Part.Proleg:
                {
                    float w = _partW[i];
                    float grip = _part[i] == Part.ChestLeg ? headGrip : tailGrip;
                    // ふんばり：脚先を面へおしつけて、横へ広げる。細い物の上では、脚をちぢめてはさむ
                    ox *= 1f + 0.14f * grip * w - 0.25f * legPinch * w;
                    oy -= 0.003f * grip * w;
                    if (_part[i] == Part.ChestLeg && legPaddle > 1e-3f)
                    {
                        // こぐ：胸脚を、1 対ずつずらして上げ下げ（左右も、たがいちがい）
                        float ph = legPhase + _legIndex[i] * 2.1f + (_ox[i] * _sideSign > 0f ? Mathf.PI : 0f);
                        oy += 0.010f * legPaddle * w * Mathf.Sin(ph);
                        of += 0.012f * legPaddle * w * Mathf.Cos(ph);
                    }
                    break;
                }
            }
        }

        /// <summary>目の大きさと、目の面のかたむき（Blender の make_inchworm の、目の向き (0.62, 0.70, 0.36) から）。</summary>
        const float EyeR = 0.0285f, EyeSlope = 0.36f / 0.70f, EyeSlopeX = 0.62f / 0.70f;

        /// <summary>首をふったあとの、体の位置 s の所の位置と向き（中心線の位置 p・向き tn・up を、首のまわりに回す）。</summary>
        void ApplyNeck(float s, ref Vector3 p, ref Vector3 tn, ref Vector3 up)
        {
            if (!_neckOn || s <= NeckS0) return;
            float w = ShakuMath.Smooth01((s - NeckS0) / (NeckS1 - NeckS0));
            Quaternion q = w >= 1f ? _neckRot : Quaternion.Slerp(Quaternion.identity, _neckRot, w);
            p = _neckP + q * (p - _neckP);
            tn = q * tn;
            up = q * up;
        }

        bool _neckOn;
        Vector3 _neckP;
        Quaternion _neckRot = Quaternion.identity;

        /// <summary>中心線の、体の位置 s の所の位置と向き。</summary>
        static void Frame(BodyCurve c, float s, out Vector3 p, out Vector3 tn, out Vector3 up)
        {
            int K = c.pos.Length - 1;
            float f = s * K;
            int a = Mathf.Clamp(Mathf.FloorToInt(f), 0, K - 1);
            float t = f - a;
            p = Vector3.LerpUnclamped(c.pos[a], c.pos[a + 1], t);
            tn = Vector3.Lerp(c.tan[a], c.tan[a + 1], t).normalized;
            up = Vector3.Lerp(c.up[a], c.up[a + 1], t);
            up = (up - tn * Vector3.Dot(up, tn)).normalized;
        }

        /// <summary>体の位置 s の所の、体の太さ（1 = もとのまま。頭は太らない）。</summary>
        float Girth(float s)
        {
            if (s >= NeckS1) return 1f;
            float f = 1f;
            // 体節のふくらみ：節ごとに、少し太く・細く（体の中の水が動く）
            if (s > SegS0 && s < SegS1) f += segmentBulge * Mathf.Sin(2f * Mathf.PI * (s - SegS0) / SegLen - segmentPhase);
            float body01 = ShakuMath.Smooth01(s / 0.12f) * ShakuMath.Smooth01((NeckS1 - s) / 0.12f);
            f += girth * body01;
            if (Mathf.Abs(surge) > 1e-4f)
            {
                float d = (s - surgeS) / 0.13f;
                f += surge * body01 * Mathf.Exp(-d * d);
            }
            return f;
        }

        static float SignedVolume(Vector3[] v, int[] t)
        {
            double vol = 0;
            for (int i = 0; i < t.Length; i += 3)
            {
                Vector3 a = v[t[i]], b = v[t[i + 1]], c = v[t[i + 2]];
                vol += Vector3.Dot(a, Vector3.Cross(b, c));
            }
            return (float)vol;
        }

        public void Apply(BodyCurve curve)
        {
            if (!_ready) Init(curve.Count);
            if (!_ready) return;
            if (curve.Count != _samples) SetSamples(curve.Count);

            Vector3 center = curve.Middle;
            transform.SetPositionAndRotation(center, Quaternion.identity);
            transform.localScale = Vector3.one;
            float L = lengthScale;
            var P = curve.pos;
            var T = curve.tan;
            var U = curve.up;
            Vector3 min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            Vector3 max = -min;
            for (int k = 0; k < P.Length; k++)
            {
                min = Vector3.Min(min, P[k]);
                max = Vector3.Max(max, P[k]);
            }
            // 首のまわりの回転（頭をふる・うなずく・かしげる）
            _neckOn = Mathf.Abs(headYaw) + Mathf.Abs(headPitch) + Mathf.Abs(headRoll) > 0.05f;
            if (_neckOn)
            {
                Frame(curve, NeckPivot, out _neckP, out var nt, out var nu);
                if (ShakuPhysics.IsFinite(nt) && ShakuPhysics.IsFinite(nu) && nt.sqrMagnitude > 0.5f && nu.sqrMagnitude > 0.5f)
                    _neckRot = Quaternion.AngleAxis(headYaw, nu) * Quaternion.AngleAxis(-headPitch, Vector3.Cross(nu, nt)) * Quaternion.AngleAxis(-headRoll, nt);
                else _neckOn = false;
            }
            // 輪ごとに、中心線の位置と向き（前・上・横）を 1 回だけ計算する
            int rings = _ringA.Length;
            int Kc = P.Length - 1;
            bool stretch = Mathf.Abs(segmentStretch) > 1e-4f;
            for (int r = 0; r < rings; r++)
            {
                int a = _ringA[r];
                float t = _ringT[r];
                if (stretch)
                {
                    // 体節の伸び縮み：節ごとに、輪を少し寄せたり、はなしたりする（体の長さは、そのまま）
                    float rs = _ringS[r];
                    if (rs > SegS0 && rs < SegS1)
                    {
                        float k = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(SegS0, SegS0 + SegLen, rs)) * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(SegS1, SegS1 - SegLen, rs));
                        float s2 = rs + segmentStretch * k * SegLen / (2f * Mathf.PI) * Mathf.Sin(2f * Mathf.PI * (rs - SegS0) / SegLen - segmentPhase);
                        float f2 = Mathf.Clamp01(s2) * Kc;
                        a = Mathf.Clamp(Mathf.FloorToInt(f2), 0, Kc - 1);
                        t = f2 - a;
                    }
                }
                Vector3 p = Vector3.LerpUnclamped(P[a], P[a + 1], t);
                Vector3 tn = Vector3.Lerp(T[a], T[a + 1], Mathf.Clamp01(t));
                Vector3 up = Vector3.Lerp(U[a], U[a + 1], Mathf.Clamp01(t));
                tn.Normalize();
                up = (up - tn * Vector3.Dot(up, tn)).normalized;
                float rs1 = _ringS[r];
                ApplyNeck(rs1, ref p, ref tn, ref up);
                Vector3 side = Vector3.Cross(up, tn) * _sideSign;
                _rg[r] = Girth(rs1);
                _rp[r] = p - center;
                _rs[r] = side;
                _ru[r] = up;
                _rt[r] = tn;
            }
            // 頂点は、輪の向きに、断面の中の位置を足すだけ（表情と体の動きは、断面の中の位置を少し動かす）
            int n = _verts.Length;
            bool features = blink > 1e-3f || gaze.sqrMagnitude > 1e-6f || antenna.sqrMagnitude > 1e-6f || tailGrip > 1e-3f || headGrip > 1e-3f
                            || legPaddle > 1e-3f || legPinch > 1e-3f || antennaHide > 1e-3f
                            || Mathf.Abs(segmentBulge) > 1e-4f || Mathf.Abs(girth) > 1e-4f || Mathf.Abs(surge) > 1e-4f;
            for (int i = 0; i < n; i++)
            {
                int r = _ring[i];
                Vector3 side = _rs[r], up = _ru[r];
                Vector3 tn = _rt[r];
                float ox = _ox[i], oy = _oy[i], of = 0f;
                if (features) Feature(i, ref ox, ref oy, ref of);
                ox *= L;
                oy *= L;
                of *= L;
                _verts[i] = new Vector3(_rp[r].x + side.x * ox + up.x * oy + tn.x * of, _rp[r].y + side.y * ox + up.y * oy + tn.y * of, _rp[r].z + side.z * ox + up.z * oy + tn.z * of);
                float ns = _ns[i], nu = _nu[i], nf = _nf[i];
                _norms[i] = new Vector3(side.x * ns + up.x * nu + tn.x * nf, side.y * ns + up.y * nu + tn.y * nf, side.z * ns + up.z * nu + tn.z * nf);
            }
            _mesh.SetVertices(_verts);
            _mesh.SetNormals(_norms);
            // 頭のまん中と向き（ぼうし・めがね用）
            {
                Frame(curve, HeadS, out var p, out var tn, out var up);
                ApplyNeck(HeadS, ref p, ref tn, ref up);
                if (ShakuPhysics.IsFinite(tn) && ShakuPhysics.IsFinite(up) && tn.sqrMagnitude > 0.5f && up.sqrMagnitude > 0.5f)
                {
                    HeadForward = tn;
                    HeadUp = up;
                    HeadCenter = p + up * (HeadLift * L);
                }
                Applied++;
            }
            // 口のまん中と向き
            if (_mouthS > 0f)
            {
                Frame(curve, _mouthS, out var p, out var tn, out var up);
                ApplyNeck(_mouthS, ref p, ref tn, ref up);
                Vector3 side = Vector3.Cross(up, tn) * _sideSign;
                Vector3 c = p + side * (_mouthX * L) + up * (_mouthY * L);
                Vector3 nrm = (side * _mouthNs + up * _mouthNu + tn * _mouthNf).normalized;
                if (ShakuPhysics.IsFinite(c) && ShakuPhysics.IsFinite(nrm) && nrm.sqrMagnitude > 0.5f)
                {
                    MouthCenter = c;
                    MouthNormal = nrm;
                }
            }
            var b = new Bounds((min + max) * 0.5f - center, (max - min) + Vector3.one * 0.3f * L);
            _mesh.bounds = b;
        }
    }
}
