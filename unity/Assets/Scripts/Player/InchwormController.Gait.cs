using UnityEngine;

namespace Shakutori
{
    /// <summary>
    /// 歩き方の味つけ：歩幅のゆらぎ・調子が出てくる・U ターン前のきょろっ・ゆっくりのときの探り歩き・
    /// はなしたときのブレーキ・すべる石の上の慎重な一歩。
    /// </summary>
    public partial class InchwormController
    {
        // U ターン：後ろへ入力されたら、頭をふって見てから回る
        float _uturnAt = -1f, _uturnSide = 1f;
        // 伸びている途中で手をはなしたら、残りを短くしてゆっくり止まる（一歩に一度）
        bool _brakeShort;
        int _brakes;

        /// <summary>続けて歩くと、調子が出てくる（11 歩目から、少しずつ速く・ゆらぎも小さく）。</summary>
        public bool InGroove => _stepStreak > 10;
        /// <summary>U ターンする前に、ふり返って見ている。</summary>
        public bool IsTurningBack => _uturnAt > 0f;
        /// <summary>伸びている途中で止まった回数（テスト用）。</summary>
        public int BrakeCount => _brakes;
        /// <summary>いまの一歩で頭を下ろす所までの距離（歩幅）。</summary>
        public float LastReachDistance { get; private set; }
        /// <summary>いまの一歩で頭を上げる高さ（体長に対する割合）。</summary>
        public float LastReachLift => _reachLift;
        // 手をはなした時刻（すぐにまた押したときは、ブレーキしない）
        float _releasedAt = -1f;
        /// <summary>ゆっくり歩くときの、頭の左右の探り（体長に対する割合）。</summary>
        public float ProbeSway { get; private set; }

        /// <summary>続けて歩いた歩数による一歩の時間の倍率（11 歩目から少しずつ速く、16 歩で 0.95 倍）。</summary>
        public static float GrooveTimeScale(int streak) => Mathf.Lerp(1f, 0.95f, Mathf.InverseLerp(10f, 16f, streak));

        /// <summary>生きものらしいゆらぎの大きさ（調子が出ると小さく）。</summary>
        float JitterScale => InGroove ? 0.5f : 1f;

        // ゆらぎの順番（出現するたびに 0 から。同じ操作なら、同じ歩き方になる：テストで道すじがぶれない）
        int _jitterStep;

        /// <summary>-1〜1 の、決まった順番のゆらぎ。</summary>
        float NextJitter()
        {
            float h = Mathf.Sin(++_jitterStep * 12.9898f + 4.1414f) * 43758.5453f;
            return (h - Mathf.Floor(h)) * 2f - 1f;
        }

        /// <summary>
        /// 頭を上げる高さのゆらぎ（±8%）。足を下ろす場所はゆらさない（細い枝や丸太の上で、足をふみはずさないように。
        /// 一歩の時間のゆらぎは、もとから）。
        /// </summary>
        float LiftJitter() => 1f + 0.08f * NextJitter() * JitterScale;

        /// <summary>
        /// 後ろへ歩きだすとき：その場で頭をさっとふって後ろを見てから、U ターンする（0.13 秒）。
        /// まだ見ている間は true（このフレームは動きださない）。
        /// </summary>
        bool TurnBackFirst(float offDeg, Vector3 hf, Vector3 desired)
        {
            if (offDeg < 130f || _sleep > 0.3f)
            {
                _uturnAt = -1f;
                return false;
            }
            if (_uturnAt < 0f)
            {
                _uturnAt = Time.time + 0.13f;
                _uturnSide = Vector3.SignedAngle(hf, OnTailPlane(desired, hf), _tail.normal) >= 0f ? 1f : -1f;
            }
            if (Time.time < _uturnAt)
            {
                // 頭をさっとふって、後ろを見る
                _standLookTarget = _uturnSide * 1.2f;
                _standLook = Mathf.MoveTowards(_standLook, _standLookTarget, Time.deltaTime * 11f);
                _lastLookInput = Time.time;
                return true;
            }
            _uturnAt = -1f;
            return false;
        }

        // ---- 一歩の速さの変え方：続けて歩いているときは、足をつく・上げる瞬間にも速さを残して、体が止まらずに流れるように進む ----
        float _easeIn, _easeOut;
        bool _gathering, _gathered;      // 尾をそろえる（止まったあと）
        Vector3 _reachGo;

        /// <summary>一歩の始まり：つづけて歩いているなら、はじめから速く。</summary>
        void BeginStepEase()
        {
            _easeIn = _stepStreak > 0 || State == Mode.Pull ? 0.9f : 0.75f;
            _easeOut = _moveMag > 0.12f ? 0.85f : 0f;
        }

        void UpdateStepEase(float dt, bool going) => _easeOut = Mathf.MoveTowards(_easeOut, going ? 0.85f : 0f, dt * 6f);

        /// <summary>0〜1 の進みぐあい（始めと終わりの速さが _easeIn・_easeOut の、3 次の曲線。0 と 1 では、ぴったり 0 と 1）。</summary>
        float StepEase(float t)
        {
            t = Mathf.Clamp01(t);
            float t2 = t * t, t3 = t2 * t;
            return _easeIn * (t3 - 2f * t2 + t) + (3f * t2 - 2f * t3) + _easeOut * (t3 - t2);
        }

        /// <summary>歩きだしに、頭から前へ出られるか（平らで、先に足場がある所だけ。せまい所や角では、いままでどおり尾から）。</summary>
        bool HeadFirst(Vector3 desired, Vector3 hf)
        {
            if (!FlatFooting || _tail.platform != _head.platform) return false;
            Vector3 dir = OnTailPlane(desired, hf);
            if (dir.sqrMagnitude < 1e-4f) return false;
            dir.Normalize();
            return SurfaceProbe.Walk(_tail, dir, extendRatio * L, out var t, out _)
                   && Vector3.Dot(t.normal, _tail.normal) > 0.85f && Vector3.Dot(t.point - _head.point, dir) > 0.15f * L;
        }

        /// <summary>のびきって止まっているとき、尾を引きよせて、いつもの立ち方にもどる（一度だけ）。</summary>
        bool GatherFeet()
        {
            if (_gathered || _standRequested || _idleTime < 0.08f || _idleTime > 3f || _pending != PendingFall.None || IsPeeking || IsAiming || IsWallResting) return false;
            if (!FlatFooting || _tail.platform != _head.platform || _rear > 0.7f) return false;
            float d = Vector3.Distance(_tail.point, _head.point);
            if (d < 0.86f * L) return false;
            _gathered = true;
            Vector3 hf = BodyDir(_head.point - _tail.point, _head.normal, Heading);
            if (!SurfaceProbe.Walk(_head, -hf, restRatio * L, out var t, out _) || Vector3.Dot(t.normal, _tail.normal) < 0.9f
                || Vector3.Dot(t.point - _tail.point, hf) < 0.06f * L) return false;
            BeginGather(t, 0.75f);
            return true;
        }

        void BeginGather(SurfacePoint t, float time)
        {
            _from = _tail;
            _to = t;
            _t = 0f;
            _pullEased = true;
            _gathering = true;
            _easeIn = 0.3f;
            _easeOut = 0f;
            _dur = pullTime * time;
            _pullLift = 0.03f * L;
            _tailDrop = 0f;
            _turnSign = 0f;
            _holdKind = 0;
            State = Mode.Pull;
        }

        /// <summary>引き寄せている途中で手をはなした：頭のすぐそばまでは寄せずに、立ち方の長さで尾をついて止まる。</summary>
        bool StopPullShort()
        {
            if (!FlatFooting || _holdKind != 0 || Time.time - _tapAt < 0.6f) return false;
            Vector3 hf = BodyDir(_head.point - _tail.point, _head.normal, Heading);
            float d = Vector3.Distance(_tail.point, _head.point);
            float keep = Mathf.Clamp(d - 0.12f * L, 0.56f * L, restRatio * L);
            if (d < 0.6f * L || !SurfaceProbe.Walk(_head, -hf, keep, out var t, out _) || Vector3.Dot(t.normal, _head.normal) < 0.9f) return false;
            BeginGather(t, 0.7f);
            _pullLift = Mathf.Max(0.02f * L, Vector3.Dot(_from.point - t.point, t.normal));
            return true;
        }

        /// <summary>
        /// 伸びている途中でスティックの向きを変えたら、頭を下ろす所も、その向きへ動かす（次の一歩まで待たせない）。
        /// 平らな所で、頭がまだ下りはじめていないあいだだけ。1 秒に 320 度まで。
        /// </summary>
        void SteerReach(float dt, Vector3 desired, bool wantsMove)
        {
            if (!wantsMove || _settling || _brakeShort || _braking || _t > 0.6f || _convexAhead || _concaveAhead || _flipAhead || _stepDown > 0f) return;
            if (!FlatFooting || _tail.platform != null || _to.platform != null || _reachDesired.sqrMagnitude < 0.01f) return;
            // スティックが、この一歩を始めたときから動いていなければ、そのまま（しずくへ頭を向ける助けを、じゃましない）
            if (Vector3.Angle(desired, _reachDesired) < 9f) return;
            Vector3 n = _tail.normal;
            Vector3 want = OnTailPlane(desired, _reachGo);
            float off = Vector3.SignedAngle(_reachGo, want, n);
            if (Mathf.Abs(off) < 2f || Mathf.Abs(off) > 140f) return;
            float step = Mathf.Clamp(off, -320f * dt, 320f * dt);
            Vector3 go = Quaternion.AngleAxis(step, n) * _reachGo;
            Vector3 body0 = ShakuMath.ProjectOnPlaneSafe(_from.point - _tail.point, n, _reachGo);
            if (Vector3.Angle(body0, go) > maxTurnDegrees + 15f) return;
            float dist = Mathf.Min(LastReachDistance, L * Mathf.Lerp(1f, 0.82f, Vector3.Angle(body0, go) / maxTurnDegrees));
            if (!SurfaceProbe.Walk(_tail, go, dist, out var t, out _) || t.platform != null) return;
            if (Vector3.Dot(t.normal, _to.normal) < 0.93f || Mathf.Abs(Vector3.Dot(t.point - _to.point, n)) > 0.12f * L) return;
            if (Vector3.Distance(t.point, _to.point) > 0.3f * L) return;
            _to = t;
            _reachGo = go;
            _arcBlend = Mathf.MoveTowards(_arcBlend, 1f, dt * 5f);
            _turnSign = Mathf.Clamp(Vector3.SignedAngle(body0, go, n) / 70f, -1f, 1f);
            _steers++;
        }

        int _steers;
        /// <summary>伸びている途中で、向きを変えたフレームの数（テスト用）。</summary>
        public int SteerCount => _steers;

        /// <summary>伸びている途中で手をはなした（0.05 秒より長く）：残りの距離を短くして、ゆっくり縮めて止まる。</summary>
        void BrakeReach(bool wantsMove)
        {
            if (wantsMove)
            {
                _releasedAt = -1f;
                return;
            }
            if (_releasedAt < 0f) _releasedAt = Time.time;
            if (Time.time - _releasedAt < 0.05f) return;
            // ふちで糸を出せるときは、短くしない（手をはなして糸を出そうとしている）
            if (_brakeShort || _settling || _braking || _t > 0.5f || CanDropSilk) return;
            _brakeShort = true;
            Vector3 mid = Vector3.Lerp(_from.point, _to.point, 0.8f);
            Vector3 n = Vector3.Slerp(_from.normal, _to.normal, 0.8f).normalized;
            if (!SurfaceProbe.Snap(mid + n * 0.1f, n, 0.3f, out var near) || Vector3.Distance(near.point, mid) > 0.12f) return;
            if (Vector3.Distance(near.point, _tail.point) < 0.3f * L) return;
            _to = near;
            _dur *= 1f + 0.25f * (1f - _t);
            _reachLift *= 0.85f;
            _brakes++;
        }

        /// <summary>ゆっくり歩くときは、持ち上げた頭を左右にふって、足場を探ってから下ろす。</summary>
        Vector3 ProbeOffset(float tm, Vector3 liftN)
        {
            ProbeSway = 0f;
            if (_settling || _moveMag > 0.55f || _moveMag < 0.15f || _sprintBlend > 0.2f) return Vector3.zero;
            Vector3 side = Vector3.Cross(liftN, _to.point - _from.point);
            if (side.sqrMagnitude < 1e-6f) return Vector3.zero;
            float k = Mathf.InverseLerp(0.55f, 0.3f, _moveMag);
            float sway = 0.05f * k * Mathf.Sin(Mathf.PI * 4f * tm) * Mathf.Sin(Mathf.PI * Mathf.Clamp01(tm * 1.25f));
            ProbeSway = Mathf.Abs(sway);
            return side.normalized * (sway * L);
        }

        /// <summary>すべりやすい石（ぬれている・水ぎわ）の上へ頭を下ろす。</summary>
        bool SlipperyStone(SurfacePoint tgt)
        {
            if (_stepKind != 2) return false;
            if (IsWet) return true;
            float wl = Areas.Current.WaterLevelAt(tgt.point.x, tgt.point.z);
            return wl > -100f && tgt.point.y - wl < 0.3f;
        }
    }
}
