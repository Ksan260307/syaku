using UnityEngine;

namespace Shakutori
{
    /// <summary>
    /// しゃくとりむしを追う三人称カメラ。ドラッグ／右スティックで回転、ホイールでズーム。
    /// 障害物にめり込まないよう手前に寄り、しばらく操作しないと進行方向の後ろへゆっくり回り込む。
    /// タイトル画面ではゆっくり周回する。
    /// </summary>
    [DefaultExecutionOrder(100)]
    public class FollowCamera : MonoBehaviour
    {
        static readonly Unity.Profiling.ProfilerMarker s_Camera = new Unity.Profiling.ProfilerMarker("Shaku.Camera");
        public InchwormController target;
        public float distance = 3.6f;
        public float minDistance = 1.3f;
        public float maxDistance = 9f;
        public float pitch = 20f;
        /// <summary>
        /// 画面の中で、しゃくとりむしを少し下に置く角度（度）。地面ばかりでなく、名所や景色が画面の上に入る（三分割の構図）。
        /// カメラは回さずに、レンズを上へずらす（カメラの向きは、歩く向き・壁を上る向きに使うので、変えない）。
        /// </summary>
        public float framingTilt = 5f;
        public float yaw;
        public float autoFollowDelay = 1.3f;
        public bool titleMode = true;

        Vector3 _focus;
        Vector3 _focusVel;
        // 着いたときの景色：歩きだすまでは、その見え方のまま。歩きだしたら、いつもの角度と距離へゆっくりもどす
        bool _viewHold, _viewEase;
        float _restPitch = 20f, _restDistance = 3.6f, _movedFor;
        public bool ShowingView => _viewHold || _viewEase;
        float _currentDist;
        float _zoomDist = -1f;   // ズームを、なめらかに（distance へ少しずつ近づく）
        float _sinceManual = 10f;
        bool _init;
        Camera _cam;
        float _aimBlend;
        // 落ちているあいだだけ、落ちる先を見下ろす（0〜1）。pitch は遊ぶ人が決めた角度なので、かえない（着いたら、もとの角度にもどる）
        const float FallPitch = 42f;
        float _fallLook;
        float _rush;             // 走る速さで広がる画角
        // ゆれは減衰ばね：ぶつかった力でぐっと下へ動き、行き来しながら小さくなっていく
        Vector2 _shakePos, _shakeVel;
        int _shakeCount;
        /// <summary>カメラのゆれの速さ（ラジアン/秒）と、おさまりやすさ。</summary>
        public const float ShakeOmega = 38f, ShakeDamping = 0.18f;

        /// <summary>いまのゆれの大きさ（テスト用）。</summary>
        public float ShakeOffset => _shakePos.magnitude;

        // 着地で、カメラがぐっと下がってからもどる（ばね）
        float _dip, _dipVel;
        public float DipOffset => _dip;

        /// <summary>強く着地したときに、カメラが少し下がってからもどる（カメラにも重さがあるように）。</summary>
        public void Dip(float amount)
        {
            float k = SaveSystem.Settings.reduceMotion ? 0.2f : 1f;
            _dipVel -= Mathf.Clamp01(amount) * k * 0.9f;
        }

        /// <summary>ぶつかった向き（ワールド）に合わせてゆらす。壁にぶつかれば横に、床なら下へ。</summary>
        public void Shake(float amount, Vector3 impactDir)
        {
            float k = SaveSystem.Settings.reduceMotion ? 0.2f : 1f;
            Vector3 local = transform.InverseTransformDirection(impactDir);
            Vector2 d = new Vector2(local.x, local.y);
            if (d.sqrMagnitude < 1e-4f) d = Vector2.down;
            _shakeVel += d.normalized * (Mathf.Clamp01(amount) * k * 0.05f * ShakeOmega);
        }

        /// <summary>着地などで、カメラを少しゆらす（「画面のゆれをへらす」設定なら弱く）。</summary>
        public void Shake(float amount)
        {
            float k = SaveSystem.Settings.reduceMotion ? 0.2f : 1f;
            // 下向き（ぶつかった向き）を中心に、少し横にもずらした力をくわえる
            float side = (_shakeCount++ % 2 == 0 ? 1f : -1f) * 0.35f;
            _shakeVel += new Vector2(side, -1f).normalized * (Mathf.Clamp01(amount) * k * 0.05f * ShakeOmega);
        }

        /// <summary>カメラをしゃくとりむしの後ろへ戻す。</summary>
        public void Recenter()
        {
            if (target == null) return;
            Vector3 h = Vector3.ProjectOnPlane(target.Heading, Vector3.up);
            if (h.sqrMagnitude > 1e-4f) yaw = Mathf.Atan2(h.x, h.z) * Mathf.Rad2Deg;
            pitch = 20f;
            _sinceManual = 0f;
        }

        void Awake()
        {
            _cam = GetComponent<Camera>();
        }

        /// <summary>着いたときの景色を写す（向き・見上げる角度・距離）。歩きだすと、いつもの見え方へもどる。</summary>
        public void ShowView(float viewYaw, float viewPitch, float viewDistance)
        {
            if (!_viewHold && !_viewEase)
            {
                _restPitch = 20f;
                _restDistance = distance;
            }
            yaw = viewYaw;
            pitch = viewPitch;
            distance = Mathf.Clamp(viewDistance, minDistance, maxDistance);
            _viewHold = true;
            _viewEase = false;
            _movedFor = 0f;
            _sinceManual = 0f;
            SnapToTarget(false);
        }

        public void SnapToTarget() => SnapToTarget(true);

        /// <summary>
        /// うしろから、決めた向き（度）を見るように、すぐにカメラを置く。
        /// しゃくとりむしを置きなおした直後は、体の向き（Heading）がまだ前のままのことがあるので、向きは自分で決める。
        /// </summary>
        public void SnapBehind(float yawDeg)
        {
            yaw = yawDeg;
            SnapToTarget(false);
        }

        void SnapToTarget(bool faceHeading)
        {
            if (target == null) return;
            _focus = target.CameraFocus;
            _currentDist = distance;
            _fallLook = 0f;
            Vector3 h = Vector3.ProjectOnPlane(target.Heading, Vector3.up);
            if (faceHeading && h.sqrMagnitude > 1e-4f) yaw = Mathf.Atan2(h.x, h.z) * Mathf.Rad2Deg;
            _init = true;
            Apply(0f, true);
        }

        void LateUpdate()
        {
            using var prof = s_Camera.Auto();   // 処理時間の計測（パフォーマンスの調整用）
            if (target == null) return;
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            if (!_init) SnapToTarget();

            if (titleMode)
            {
                yaw += dt * 6f;
                pitch = Mathf.Lerp(pitch, 12f, ShakuMath.DampFactor(1.5f, dt));
                distance = Mathf.Lerp(distance, 3.2f, ShakuMath.DampFactor(1.5f, dt));
            }
            else if (Time.timeScale > 0f)
            {
                if (GameInput.RecenterPressed && !GameInput.OverlayOpen) Recenter();
                // 地図・図鑑・メニューを開いている間は、うしろのカメラは回さない（右スティックは、地図を動かすのに使う）
                Vector2 look = GameInput.OverlayOpen ? Vector2.zero : GameInput.Look;
                if (look.sqrMagnitude > 0.0001f)
                {
                    yaw += look.x * 0.25f;
                    pitch = Mathf.Clamp(pitch - look.y * 0.2f, -35f, 80f);
                    _sinceManual = 0f;
                    _viewHold = _viewEase = false;   // 自分で見まわしたら、そのまま
                }
                else _sinceManual += dt;
                // 景色を見せたあと、歩きだしたら、いつもの角度と距離へゆっくりもどす
                if (_viewHold && target.IsMoving && (_movedFor += dt) > 0.6f)
                {
                    _viewHold = false;
                    _viewEase = true;
                }
                if (_viewEase)
                {
                    pitch = Mathf.Lerp(pitch, _restPitch, ShakuMath.DampFactor(1.2f, dt));
                    distance = Mathf.Lerp(distance, _restDistance, ShakuMath.DampFactor(1.2f, dt));
                    if (Mathf.Abs(pitch - _restPitch) < 0.3f && Mathf.Abs(distance - _restDistance) < 0.02f) _viewEase = false;
                }

                float z = GameInput.CameraZoom;   // 地図・図鑑のスクロールは、カメラにはつかわない
                if (Mathf.Abs(z) > 0.001f)
                {
                    distance = Mathf.Clamp(distance * (1f - z * 0.12f), minDistance, maxDistance);
                    _viewHold = _viewEase = false;
                    // カメラの距離は覚えておく（次に遊ぶときも同じ距離）
                    SaveSystem.Settings.cameraDistance = distance;
                    SaveSystem.SaveSettingsSoon();
                }
                // 高い所から落ちているときは、少し下（落ちる先）を見る。
                // 自分で跳んだとき・低い所からの「ぽてっ」・泳いでいるときは、見下ろさない
                bool dropping = target.IsFalling && !target.IsHopping && !target.IsLowDrop && !target.IsSwimming;
                _fallLook = Mathf.Lerp(_fallLook, dropping ? 1f : 0f, ShakuMath.DampFactor(3f, dt));

                // 歩いているときは、しばらくすると後ろへ回り込む
                // （こちらへ向かって歩いているときに回り込むと、ぐるぐる回り続けてしまうので行わない）
                if (SaveSystem.Settings.autoCamera && _sinceManual > autoFollowDelay && target.IsMoving && target.SurfaceUp.y > 0.6f)
                {
                    Vector3 h = Vector3.ProjectOnPlane(target.CameraHeading, Vector3.up);
                    Vector3 camFlat = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
                    bool towardCamera = Vector3.Dot(camFlat.normalized, h.normalized) < -0.25f;
                    // 手前へ入力しているあいだも回り込まない（障害物でそれたときに回り続けないように）
                    bool pullingBack = GameInput.Move.y < -0.3f;
                    if (h.sqrMagnitude > 0.01f && !towardCamera && !pullingBack)
                    {
                        float want = Mathf.Atan2(h.x, h.z) * Mathf.Rad2Deg;
                        // 向きが大きくちがうほど、しっかり回り込む。まわりはじめは、そっと
                        float off = Mathf.Abs(Mathf.DeltaAngle(yaw, want));
                        float speed = Mathf.Lerp(0.6f, 1.35f, Mathf.InverseLerp(8f, 60f, off)) * Mathf.Clamp01((_sinceManual - autoFollowDelay) / 0.8f);
                        yaw = Mathf.LerpAngle(yaw, want, ShakuMath.DampFactor(speed, dt));
                    }
                }
                // 背伸びしたら少し見上げる
                if (target.IsStanding) pitch = Mathf.Lerp(pitch, Mathf.Min(pitch, 6f), ShakuMath.DampFactor(1.5f, dt));
            }
            _aimBlend = Mathf.MoveTowards(_aimBlend, !titleMode && target.IsAiming ? 1f : 0f, dt * 4f);
            if (_cam != null)
            {
                float fov = Mathf.Clamp(SaveSystem.Settings.fov, 40f, 70f) - 6f * _aimBlend;
                // はやく走る・ためて跳ぶと、画角が少し広がって、速さが伝わる（「画面のゆれをへらす」なら、しない）
                _rush = Mathf.Lerp(_rush, titleMode || SaveSystem.Settings.reduceMotion ? 0f : target.SprintBlend * (target.IsMoving ? 1f : 0.4f) - 0.5f * target.HopCharge, ShakuMath.DampFactor(4f, dt));
                fov += 4f * _rush;
                _cam.fieldOfView = Mathf.Lerp(_cam.fieldOfView, fov, ShakuMath.DampFactor(8f, dt));
            }
            Apply(dt, false);
            if (Mathf.Abs(_dip) > 1e-5f || Mathf.Abs(_dipVel) > 1e-5f)
            {
                ShakuPhysics.SpringExact(ref _dip, ref _dipVel, 0f, 9f, 0.45f, dt);
                _dip = Mathf.Clamp(_dip, -0.25f, 0.1f);
                transform.position += Vector3.up * _dip;
            }
            if (_shakePos.sqrMagnitude > 1e-10f || _shakeVel.sqrMagnitude > 1e-8f)
            {
                Vector3 x = _shakePos, v = _shakeVel;
                ShakuPhysics.SpringSteps(ref x, ref v, Vector3.zero, ShakeOmega, ShakeDamping, dt);
                _shakePos = Vector2.ClampMagnitude(x, 0.12f);
                _shakeVel = v;
                transform.position += transform.rotation * new Vector3(_shakePos.x, _shakePos.y, 0f);
            }
        }

        /// <summary>
        /// レンズを上へずらして、しゃくとりむしを画面の下の 3 分の 1 の近くに（糸をねらうときは、まん中）。
        /// 物理カメラの縦の画角（fieldOfView）は、ふつうのカメラと同じにする（GateFit.Vertical）。
        /// </summary>
        void ApplyFraming()
        {
            if (_cam == null) return;
            float shift = 0.5f * Mathf.Tan(framingTilt * (1f - _aimBlend) * Mathf.Deg2Rad) / Mathf.Max(0.1f, Mathf.Tan(_cam.fieldOfView * 0.5f * Mathf.Deg2Rad));
            if (!_cam.usePhysicalProperties)
            {
                float fov = _cam.fieldOfView;
                _cam.usePhysicalProperties = true;
                _cam.gateFit = Camera.GateFitMode.Vertical;
                _cam.fieldOfView = fov;
            }
            _cam.lensShift = new Vector2(0f, shift);
        }

        void Apply(float dt, bool snap)
        {
            Vector3 want = target.CameraFocus;
            // 糸をねらうときは、肩ごしに少し寄る
            if (_aimBlend > 0f) want += Quaternion.Euler(0f, yaw, 0f) * Vector3.right * (0.35f * _aimBlend) + Vector3.up * (0.2f * _aimBlend);
            _focus = snap ? want : Vector3.SmoothDamp(_focus, want, ref _focusVel, target.IsMoving ? 0.17f : 0.13f, Mathf.Infinity, Mathf.Max(dt, 1e-4f));
            Quaternion rot = Quaternion.Euler(Mathf.Lerp(pitch, Mathf.Max(pitch, FallPitch), _fallLook), yaw, 0f);
            Vector3 back = rot * Vector3.back;

            // ホイール・ピンチのズームは、少しずつ（いきなり近づかない）
            if (snap || _zoomDist < 0f) _zoomDist = distance;
            else _zoomDist = Mathf.Lerp(_zoomDist, distance, ShakuMath.DampFactor(10f, dt));
            float baseDist = Mathf.Lerp(_zoomDist, Mathf.Min(_zoomDist, 2.2f), _aimBlend);
            float d = baseDist;
            if (Physics.SphereCast(_focus, 0.1f, back, out var hit, baseDist, ShakuConst.SurfaceMask, QueryTriggerInteraction.Ignore))
                d = Mathf.Max(0.35f, hit.distance - 0.05f);
            // 転がる大きな物（ビーチボールなど）の中へは入らない。どんぐりのような小さな物では、近づかない
            if (Physics.SphereCast(_focus, 0.25f, back, out hit, d, 1 << ShakuConst.RollingLayer, QueryTriggerInteraction.Ignore) && hit.collider.bounds.extents.y > 0.9f)
                d = Mathf.Max(0.35f, hit.distance - 0.05f);
            if (snap) _currentDist = d;
            else _currentDist = d < _currentDist ? Mathf.Lerp(_currentDist, d, ShakuMath.DampFactor(25f, dt)) : Mathf.Lerp(_currentDist, d, ShakuMath.DampFactor(3f, dt));

            Vector3 pos = _focus + back * _currentDist;
            // 地面より下には行かない
            float ground = Areas.Current.Height(pos.x, pos.z) + 0.12f;
            if (pos.y < ground) pos.y = ground;
            transform.SetPositionAndRotation(pos, Quaternion.LookRotation(_focus - pos, Vector3.up));
            ApplyFraming();
        }
    }
}
