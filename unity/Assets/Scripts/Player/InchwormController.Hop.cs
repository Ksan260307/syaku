using System;
using UnityEngine;

namespace Shakutori
{
    /// <summary>
    /// 平らな所で Space：体をきゅっとちぢめて、ばねのように、ぴょんと跳ぶ。
    ///  - ちょんと押すと小さく、長押しでためると高く遠くへ。スティックを倒した方へ跳ぶ（倒さなければ、真上へ）
    ///  - 空中でも、少し向きを変えられる。壁へ向かって跳べば、しがみつく。背伸びボタンで、ふわっと
    ///  - 着地の少し前に押しておくと、つづけて跳べる。キノコの上で押していると、もっと高く弾む
    /// 落ちる物理（重さ・空気・当たり）は、落下と同じものを使う。
    /// </summary>
    public partial class InchwormController
    {
        /// <summary>ちぢめる時間（これより早くはなしても、この時間は「ため」る）と、いちばん強くなるまでの時間。</summary>
        public const float HopCoilTime = 0.09f, HopChargeTime = 0.55f;
        /// <summary>跳ぶ速さ（上・前。ちょん押し → いっぱいまでためたとき）。</summary>
        public const float HopUpMin = 3.2f, HopUpMax = 5.2f, HopForwardMin = 1.9f, HopForwardMax = 2.9f;

        bool _coiling, _hopping;
        float _coilT, _hopStartY, _hopBufferAt = -99f;
        SurfacePoint _coilFrom, _coilTo;
        int _hops;

        /// <summary>跳ぶ前に、体をちぢめて「ため」ている。</summary>
        public bool IsCoiling => _coiling;
        /// <summary>跳んでいる（空中）。</summary>
        public bool IsHopping => State == Mode.Fall && _hopping;
        /// <summary>跳んだ回数（テスト用）。</summary>
        public int HopCount => _hops;
        /// <summary>ためぐあい（0〜1）。</summary>
        public float HopCharge => _coiling ? Mathf.InverseLerp(HopCoilTime, HopChargeTime, _coilT) : 0f;
        /// <summary>体のちぢみぐあい（0〜1。ためるほど深く）。</summary>
        float CoilAmount => _coiling ? ShakuMath.Smooth01(_coilT / HopCoilTime) * (0.6f + 0.4f * HopCharge) : 0f;

        /// <summary>跳んだ（強さ 0〜1）。</summary>
        public event Action<float> Hopped;
        /// <summary>跳んで、着地した（面に垂直な速さ）。</summary>
        public event Action<float> HopLanded;

        /// <summary>いま跳べるか（上向きの面に、頭も尾もついている）。</summary>
        public bool CanHop => State != Mode.Hang && State != Mode.Fall && _pending == PendingFall.None && !IsAiming && !OnSteepSurface
                              && _head.normal.y > 0.5f && _tail.normal.y > 0.35f;

        /// <summary>体をちぢめはじめる。歩いている途中なら、浮いている足を近くにつく。</summary>
        void BeginCoil()
        {
            _hopBufferAt = -99f;
            if (State == Mode.Reach && _t < 1f)
            {
                Vector3 n = (_from.normal + _to.normal).normalized;
                if (_t < 0.25f) _head = _from;
                else if (_t > 0.75f || !SurfaceProbe.Snap(_head.point + n * 0.1f, n, 0.6f, out var near) || Vector3.Distance(near.point, _tail.point) > L) _head = _to;
                else _head = near;
            }
            _coilFrom = _tail;
            Vector3 hf = BodyDir(_head.point - _tail.point, _head.normal, Heading);
            // 尾を、頭のすぐ後ろへ引きつける（とどかなければ、その場で）
            if (Vector3.Distance(_tail.point, _head.point) > 0.45f * L && SurfaceProbe.Walk(_head, -hf, 0.42f * L, out var t, out _)) _coilTo = t;
            else if (State == Mode.Pull) _coilTo = _to;
            else _coilTo = _tail;
            State = Mode.Idle;
            IsBlocked = false;
            _coiling = true;
            _coilT = 0f;
            _idleTime = 0f;
            _uturnAt = -1f;
            BeginTransition(0.07f);
        }

        void CancelCoil()
        {
            if (!_coiling) return;
            _coiling = false;
            _tail = _coilTo;
            BeginTransition(0.12f);
        }

        void UpdateCoil(float dt, Vector3 desired, float mag)
        {
            _idleTime = 0f;
            _rear = Mathf.MoveTowards(_rear, 0f, dt * 6f);
            _rearVel = 0f;
            _coilFrom = _coilFrom.Updated();
            _coilTo = _coilTo.Updated();
            if (!InputEnabled || _pending != PendingFall.None)
            {
                CancelCoil();
                return;
            }
            _coilT += dt;
            float k = ShakuMath.Smooth01(_coilT / HopCoilTime);
            Vector3 n = (_coilFrom.normal + _coilTo.normal).normalized;
            _tail = k >= 1f ? _coilTo : new SurfacePoint(Vector3.Lerp(_coilFrom.point, _coilTo.point, k) + n * (0.05f * Mathf.Sin(Mathf.PI * k)), Vector3.Slerp(_coilFrom.normal, _coilTo.normal, k).normalized);
            if (_coilT >= HopCoilTime && (!GameInput.SilkHeld || _coilT >= HopChargeTime + 0.35f)) Hop(desired, mag);
        }

        /// <summary>跳ぶ。</summary>
        void Hop(Vector3 desired, float mag)
        {
            float power = HopCharge;
            _coiling = false;
            _tail = _coilTo;
            Vector3 n = (_tail.normal + _head.normal).normalized;
            Vector3 dir = mag > 0.2f ? Vector3.ProjectOnPlane(desired, Vector3.up) : Vector3.zero;
            if (dir.sqrMagnitude > 1e-4f) dir.Normalize();
            float tired = 1f - 0.2f * _fatigue;
            float up = Mathf.Lerp(HopUpMin, HopUpMax, power) * tired;
            // すぐ上に物があるときは、低く跳ぶ
            Vector3 mid = (_tail.point + _head.point) * 0.5f + n * 0.24f;
            if (Physics.SphereCast(mid, 0.12f, Vector3.up, out var roof, 1.6f, ShakuConst.SurfaceMask, QueryTriggerInteraction.Ignore))
                up = Mathf.Min(up, Mathf.Sqrt(2f * fallGravity * Mathf.Max(0.12f, roof.distance - 0.05f)));
            float fwd = (Mathf.Lerp(HopForwardMin, HopForwardMax, power) + 0.7f * _sprintBlend) * Mathf.Clamp01(mag * 1.2f) * tired;
            Vector3 v = Vector3.up * up + dir * fwd + Vector3.ProjectOnPlane(n, Vector3.up) * 0.5f + _platformVelNow;
            Vector3 face = dir.sqrMagnitude > 0.5f ? dir : Vector3.ProjectOnPlane(Heading, Vector3.up);
            _hopNext = true;
            StartFall(v, _head);
            _hopNext = false;
            _hopping = true;
            _lowDrop = false;
            _fallPos = mid;
            _hopStartY = mid.y;
            if (face.sqrMagnitude > 1e-4f) _hangFacing = face.normalized;
            BeginTransition(0.09f);
            _fatigue = Mathf.Clamp01(_fatigue + 0.05f + 0.06f * power);
            _hops++;
            Hopped?.Invoke(power);
        }

        bool _hopNext;

        /// <summary>跳んだあと、出た所よりずっと下へ落ちていったら、ふつうの落下（くるんと丸まる）にかわる。</summary>
        void UpdateHop()
        {
            if (!_hopping || (_fallPos.y > _hopStartY - 1.3f * L && _fallTime < 3f)) return;
            _hopping = false;
            _fallSpinRate = 3f;
            _spinL = 1f;
            _fallSpin = 0f;
            BeginTransition(0.3f);
        }

        /// <summary>跳んでいる体：のびて跳び出し、上でΩの字にちぢみ、足をのばして着く。</summary>
        void BuildHopTarget()
        {
            Vector3 f = Vector3.ProjectOnPlane(_hangFacing, Vector3.up);
            if (f.sqrMagnitude < 1e-4f) f = Vector3.forward;
            f.Normalize();
            float vy = _fallVel.y;
            float fwd = Vector3.Dot(Vector3.ProjectOnPlane(_fallVel, Vector3.up), f);
            // 進む向きに、体をかたむける（跳び出しは頭が上、下りは頭が下。真上へ跳ぶときは、少しだけ）
            float tilt = Mathf.Clamp(Mathf.Atan2(vy, 2.2f + Mathf.Abs(fwd)) * 0.7f, -0.55f, 0.75f);
            Vector3 X = f * Mathf.Cos(tilt) + Vector3.up * Mathf.Sin(tilt);
            Vector3 U = Vector3.up * Mathf.Cos(tilt) - f * Mathf.Sin(tilt);
            // 跳び出しは体がのび、いちばん上でちぢみ、着く前に、また足をのばす
            float rise = Mathf.Clamp01(vy / Mathf.Max(1f, HopUpMin)), fall = Mathf.Clamp01(-vy / Mathf.Max(1f, HopUpMin));
            float chord = L * (0.58f + 0.36f * ShakuMath.Smooth01(rise) + 0.12f * ShakuMath.Smooth01(fall));
            if (_gliding) chord = Mathf.Lerp(chord, 0.95f * L, 0.8f);   // 体を広げて、ふわっと
            float hump = Mathf.Sqrt(Mathf.Max(0f, L * L - chord * chord) * 0.1875f);
            Vector3 c = _fallPos - U * (0.6f * hump);
            float wave = 0.10f * Mathf.Sin(_swayPhase * 16f) * (_gliding ? 1.6f : 0.6f);
            _target.BuildArch(c - X * (chord * 0.5f), c + X * (chord * 0.5f), U, L, 0.25f * rise - 0.5f * fall, 0.35f * rise + 0.15f + 0.75f * fall, wave, 0f);   // 下りるときは、頭をおこして着く
            // 着く直前：体のどこも、地面の下へ出さない（頭や尾の先が、先に地面へめりこんで見えないように）
            if (vy < 0f && Physics.Raycast(_fallPos + Vector3.up * 0.1f, Vector3.down, out var floor, L, ShakuConst.SurfaceMask, QueryTriggerInteraction.Ignore) && floor.normal.y > 0.5f)
            {
                bool any = false;
                int K = _target.Count - 1;
                for (int i = 0; i <= K; i++)
                {
                    Vector3 p = _target.pos[i];
                    // まん中は体の太さの分、頭は頭の大きさの分だけ、面からはなす
                    float u = i / (float)K, clear = Mathf.Lerp(0.02f, u > 0.8f ? 0.085f : 0.06f, Mathf.Clamp01(Mathf.Min(u * 6f, 1f))) * L;
                    float under = Vector3.Dot(floor.point - p, floor.normal) + clear;
                    if (under <= 0f) continue;
                    _target.pos[i] = p + floor.normal * under;
                    any = true;
                }
                if (any) _target.RecomputeTangents();
            }
        }

        /// <summary>跳んで着地：そのまま歩ける（目を回さない）。</summary>
        void SettleHop(SurfacePoint tail, float speed, ShakuPhysics.Material mat)
        {
            _hopping = false;
            float k = Mathf.Clamp01(speed / 6f);
            BeginTransition(0.12f);
            _landBounce = 0.2f;
            _landSquash = Mathf.Lerp(0.35f, 0.8f, k) * (1f - 0.4f * mat.softness);
            _squashRate = 4.5f;
            Bump(0.22f + 0.2f * k);
            _softKick = -tail.normal * Mathf.Min(1.1f, 0.35f + speed * 0.12f);
            _gripPulse = _headPulse = 1f;
            if (speed > 4.5f) TriggerBlink(1.6f);
            if (_bounces >= 2) Cheer(1.1f, 1);   // キノコの上で何度も弾んで、たのしい
            HopLanded?.Invoke(speed);
        }
    }
}
