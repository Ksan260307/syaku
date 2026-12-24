using UnityEngine;

namespace Shakutori
{
    /// <summary>
    /// 首と体の太さ：頭は体の先についているだけでなく、行きたい方・見ている物の方へ、体より先に向く。
    /// 歩いて体が上下しても、頭はなるべく水平のまま（ニワトリの頭のように）。
    /// 体は、ちぢむと太く、のびると細く。一歩ごとに、ふくらみが尾から頭へ流れる。
    /// </summary>
    public partial class InchwormController
    {
        Vector3 _neck, _neckVel;         // x = 右をむく、y = 上をむく、z = 右へかしげる（度）
        float _girth, _girthVel;

        /// <summary>首の向き（度。x = 右、y = 上、z = 右へかしげる）。</summary>
        public Vector3 Neck => _neck;
        /// <summary>首をふれる角度（度）。</summary>
        public const float NeckYawMax = 52f, NeckPitchMax = 34f;

        void UpdateNeck(float dt)
        {
            int last = _curve.Count - 1;
            Vector3 f = _curve.tan[last], u = _curve.up[last];
            Vector3 right = Vector3.Cross(u, f);
            float t = Time.time;
            bool air = State == Mode.Hang || State == Mode.Fall;
            Vector3 n = air || _head.normal.sqrMagnitude < 0.5f ? Vector3.up : _head.normal;
            // 頭が面から見て何度上を向いているか（体が曲がった分）。首でうち消して、前を見る
            float elev = Mathf.Asin(Mathf.Clamp(Vector3.Dot(f, n), -1f, 1f)) * Mathf.Rad2Deg;
            float yaw = 0f, pitch = 0f, roll = 0f, omega = 15f;

            if (State == Mode.Fall && !_hopping && !_swimming) { }   // 丸まって落ちているときは、首もまっすぐ
            else if (_hopping && State == Mode.Fall)
            {
                // 跳んでいるとき：上がるあいだは行き先を見上げ、下りるときは着く所を見る
                pitch = Mathf.Clamp(_fallVel.y * 5f, -26f, 16f) - elev * 0.6f;
                yaw = NeckYawTo(_desiredNow, f, right) * 0.7f;
            }
            else if (_moveMag > 0.12f && _desiredNow.sqrMagnitude > 0.01f && !_standRequested && State != Mode.Hang)
            {
                // 押した瞬間に、頭が先に行きたい方を向く（体はあとから追う）
                yaw = NeckYawTo(_desiredNow, f, right);
                pitch = 6f - elev * 0.65f;
                roll = yaw * 0.22f;
                omega = 24f;
            }
            else if (State == Mode.Hang)
            {
                if (!_reeling)
                {
                    yaw = 22f * Mathf.Sin(t * 0.9f);
                    pitch = 10f * Mathf.Sin(t * 0.63f + 1f);
                }
            }
            else if (!_swimming)
            {
                float calm = (1f - _twig) * (1f - _sleep);
                pitch = -elev * 0.55f * calm;
                if (GazeTarget(out var p))
                {
                    // 見ている物の方へ顔を向けて、少し首をかしげる
                    Vector3 d = p - _curve.Head;
                    if (d.sqrMagnitude > 1e-4f)
                    {
                        yaw = NeckYawTo(d, f, right) * 0.7f;   // 首は 7 割まで。のこりは、目で追う
                        float up = Mathf.Asin(Mathf.Clamp(Vector3.Dot(d.normalized, n), -1f, 1f)) * Mathf.Rad2Deg;
                        pitch = Mathf.Clamp(up, -30f, 40f) - elev;
                        roll = 9f * Mathf.Sin(t * 1.1f);
                    }
                }
                else
                {
                    // なにも見ていないときは、ゆっくりあたりをうかがう
                    yaw = 14f * Mathf.Sin(t * 0.53f) * Mathf.Sin(t * 0.21f + 0.7f) * calm;
                    roll = 7f * Mathf.Sin(t * 0.34f) * calm;
                    pitch += 3f * Mathf.Sin(t * 0.8f) * calm;
                }
                if (_standRequested && cameraTransform != null) pitch += 40f * Mathf.Clamp01(cameraTransform.forward.y * 1.5f);
                pitch -= 20f * _sleep;   // こっくり
                roll += 12f * _sleep;
            }
            if (IsPeeking && _peekKind == "no") yaw += 26f * Mathf.Sin(_peekT * 22f) * Mathf.Sin(Mathf.PI * Mathf.Clamp01(_peekT / _peekDur));
            pitch -= 9f * _headPulse + 16f * _landSquash;   // 足をついた・着地した重さで、こくん
            if (Time.time < _cheerUntil) pitch += 14f * Mathf.Sin(_swayPhase * 14f);
            if (_coiling) pitch += 10f * CoilAmount;        // 跳ぶ前に、行き先を見上げる
            if (_narrow) yaw *= 0.6f;

            var want = new Vector3(Mathf.Clamp(yaw, -NeckYawMax, NeckYawMax), Mathf.Clamp(pitch, -NeckPitchMax, NeckPitchMax), Mathf.Clamp(roll, -20f, 20f));
            ShakuPhysics.SpringExact(ref _neck.x, ref _neckVel.x, want.x, omega, 0.62f, dt);
            ShakuPhysics.SpringExact(ref _neck.y, ref _neckVel.y, want.y, omega, 0.62f, dt);
            ShakuPhysics.SpringExact(ref _neck.z, ref _neckVel.z, want.z, 11f, 0.55f, dt);
            if (!ShakuPhysics.IsFinite(_neck) || !ShakuPhysics.IsFinite(_neckVel)) _neck = _neckVel = Vector3.zero;
            body.headYaw = Mathf.Clamp(_neck.x, -65f, 65f);
            body.headPitch = Mathf.Clamp(_neck.y, -45f, 45f);
            body.headRoll = Mathf.Clamp(_neck.z, -28f, 28f);
        }

        /// <summary>頭から見て、その向きは右へ何度か。真後ろに近いと、左右がぶれやすいので、いま向いている側をえらぶ。</summary>
        float NeckYawTo(Vector3 dir, Vector3 f, Vector3 right)
        {
            float x = Vector3.Dot(dir, right), z = Vector3.Dot(dir, f);
            if (x * x + z * z < 1e-6f) return 0f;
            float a = Mathf.Atan2(x, z) * Mathf.Rad2Deg;
            if (Mathf.Abs(a) > 150f && Mathf.Abs(_neck.x) > 5f) a = Mathf.Abs(a) * Mathf.Sign(_neck.x);
            return Mathf.Clamp(a, -NeckYawMax, NeckYawMax);
        }

        /// <summary>体の太さ：ちぢむと太く、のびると細い（体の中身の量は同じ）。着地でつぶれると、横へふくらむ。</summary>
        void UpdateGirth(float dt)
        {
            float want;
            if (State == Mode.Fall) want = _hopping ? (_fallVel.y > 1f ? -0.06f : 0.03f) : 0.04f;
            else if (State == Mode.Hang) want = -0.05f - 0.04f * Mathf.Clamp01(_silkTension / 20f);
            else
            {
                float d = Vector3.Distance(_tail.point, _head.point) / L;
                want = d < restRatio ? 0.11f * Mathf.InverseLerp(restRatio, 0.28f, d) : -0.07f * Mathf.InverseLerp(restRatio, 1f, d);
                want += 0.10f * _landSquash + 0.09f * CoilAmount;
            }
            ShakuPhysics.SpringExact(ref _girth, ref _girthVel, want, 26f, 0.4f, dt);
            if (!float.IsFinite(_girth) || !float.IsFinite(_girthVel)) _girth = _girthVel = 0f;
            body.girth = Mathf.Clamp(_girth, -0.12f, 0.2f);
            // 引き寄せると尾がふくらみ、のびるときに、そのふくらみが頭へ流れる
            float k = Mathf.Clamp01(_t);
            if (State == Mode.Pull) { body.surge = 0.10f * Mathf.Sin(Mathf.PI * 0.5f * k); body.surgeS = Mathf.Lerp(0.02f, 0.3f, k); }
            else if (State == Mode.Reach && !_settling) { body.surge = 0.10f * Mathf.Cos(Mathf.PI * 0.5f * k); body.surgeS = Mathf.Lerp(0.3f, 0.95f, k); }
            else body.surge = Mathf.MoveTowards(body.surge, 0f, dt * 0.8f);
        }
    }
}
