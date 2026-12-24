using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Shakutori
{
    /// <summary>
    /// いきものの首としっぽを曲げる。
    /// 体は 1 つの形（メッシュ）なので、これまでは、見まわす・ついばむ・首をかしげる動きを、体ごと回してあらわしていた（木のおもちゃのように見えた）。
    /// ここでは、シェーダー（ToonLitInput.hlsl の ShakuBend）が、首から先としっぽの頂点だけを、なめらかに回す：
    ///  - 止まっているときの体の回転（見まわす・ついばむ・かしげる…）は、大部分を首へ移す。足は、地面についたまま
    ///  - 歩くと体はゆれるが、頭はまっすぐ前を見つづける。曲がるときは、行く先を先に見る
    ///  - 近くのしゃくとりむしを、目で追う
    ///  - しっぽは、おくれてついてくる（ばね）。種ごとに、ふる・はねる・くねらせる
    /// まとめ描きのまま、1 ぴきごとの角度を渡す。曲げる計算は体の材質（M_CreatureBody）だけに入れ、草や石などの描画は重くしない。
    /// </summary>
    public partial class Creatures
    {
        /// <summary>首としっぽの付け方（メッシュの座標。前は -Z。長さの単位はモデルのまま）。</summary>
        class BendRig
        {
            public Vector4 neck, tail;             // 中心 (y, z) と、曲がりはじめから終わりへの向き ÷ 長さ (y, z)
            public Vector2 neckAt;                 // 首の中心 (y, z)
            public float yawMax = 60f, pitchMax = 45f, rollMax = 30f;
            public float yawGain = 1.4f, pitchGain = 1.4f;   // 体の回転を首へ移すときの倍率（ついばむ鳥は、首を深く下げる）
            public float unit = 1f;                // 体の大きさの目安（首を前後に出す量）
            public float look = 1f;                // しゃくとりむしを見る強さ（0 = 見ない）
            public bool bird, bobs;                // 歩くとき、頭を前後にふる鳥
            public bool hangs;                     // しっぽが、たれている（左右にふるときは、前後の軸のまわりに回す）
        }

        /// <summary>首・しっぽの場所を、Blender の座標（y が前、z が上）で書く。up = のびる向き（前・うしろの水平から、上へ何度か）。</summary>
        static Vector4 Along(float y, float z, float up, float len, bool backward)
        {
            float a = up * Mathf.Deg2Rad;
            // Blender (y, z) → Unity (z = -y, y = z)
            return new Vector4(z, -y, Mathf.Sin(a) / len, (backward ? 1f : -1f) * Mathf.Cos(a) / len);
        }

        static BendRig Rig(float ny, float nz, float nUp, float nLen, float ty = 0f, float tz = 0f, float tUp = 0f, float tLen = 0f)
        {
            return new BendRig
            {
                neck = Along(ny, nz, nUp, nLen, false),
                neckAt = new Vector2(nz, -ny),
                tail = tLen > 0f ? Along(ty, tz, tUp, tLen, true) : new Vector4(0f, 1e4f, 0f, 1f),   // しっぽなし：どの頂点にもかからない
                unit = nLen,
            };
        }

        static BendRig Bird(float L, float ny, float nz, float nUp, float nLen, bool bobs)
        {
            var r = Rig(ny * L, nz * L, nUp, nLen * L, -0.27f * L, 0.36f * L, 0f, 0.14f * L);
            r.unit = L;
            r.bird = true;
            r.bobs = bobs;
            r.yawGain = 1.8f;
            r.pitchGain = 2.3f;
            r.yawMax = 75f;
            r.pitchMax = 60f;
            return r;
        }

        /// <summary>しっぽの場所だけ、かえる。</summary>
        static BendRig Tail(BendRig r, float ty, float tz, float tUp, float tLen)
        {
            r.tail = Along(ty, tz, tUp, tLen, true);
            return r;
        }

        static BendRig With(BendRig r, float yawMax, float pitchMax, float pitchGain, float look = 1f, bool hangs = false)
        {
            r.yawMax = yawMax;
            r.pitchMax = pitchMax;
            r.pitchGain = pitchGain;
            r.look = look;
            r.hangs = hangs;
            return r;
        }

        /// <summary>体のメッシュの名前 → 首としっぽ（数は blender/scripts/build_creatures.py の形から）。</summary>
        static readonly Dictionary<string, BendRig> BendRigs = new Dictionary<string, BendRig>
        {
            // 鳥
            ["Sparrow_Body"] = Bird(5.5f, 0.165f, 0.425f, 58f, 0.13f, false),
            ["Robin_Body"] = Bird(5.6f, 0.17f, 0.435f, 58f, 0.13f, false),
            ["Tsubame_Body"] = Bird(7f, 0.155f, 0.36f, 45f, 0.12f, false),
            ["Shimaenaga_Body"] = With(Bird(4.8f, 0.1f, 0.4f, 35f, 0.2f, false), 35f, 35f, 1.6f),
            ["Crow_Body"] = Bird(18f, 0.175f, 0.43f, 58f, 0.13f, true),
            ["Hato_Body"] = Bird(13f, 0.165f, 0.45f, 62f, 0.13f, true),
            ["Kamome_Body"] = Bird(19f, 0.17f, 0.42f, 58f, 0.13f, true),
            ["Raichou_Body"] = Bird(15f, 0.165f, 0.43f, 60f, 0.13f, true),
            ["Flamingo_Body"] = Tail(With(Bird(20f, 0.1f, 1.45f, 88f, 0.7f, true), 80f, 70f, 2.5f), -6.4f, 20f, 0f, 2.4f),   // 体は、長い足の上
            // けもの
            ["Kitsune"] = With(Rig(9.3f, 15.3f, 45f, 4.5f, -16f, 8.6f, -20f, 13f), 65f, 45f, 2f),
            ["Tanuki"] = With(Rig(7.3f, 10.3f, 18f, 3f, -11f, 7f, -45f, 5f), 55f, 35f, 2.4f),
            ["Inoshishi"] = With(Rig(13f, 21f, -15f, 7f, -22.9f, 17f, 0f, 3.6f), 32f, 24f, 2.4f, 0.6f, hangs: true),
            ["Uribou"] = With(Rig(4.7f, 7.4f, -10f, 2.2f, -8.3f, 6.2f, 0f, 1.3f), 38f, 28f, 2.4f, hangs: true),
            ["Tonakai"] = With(Rig(19.8f, 55.4f, 45f, 9f, -28.2f, 43.5f, 0f, 2.6f), 55f, 50f, 4.5f, hangs: true),
            ["Risu"] = With(Rig(1.75f, 2.65f, 38f, 1.1f, -3.9f, 3.4f, 60f, 3.6f), 70f, 40f, 1.5f),
            ["Nezumi"] = With(Rig(0.62f, 0.8f, 18f, 0.45f, -2.4f, 0.3f, -12f, 2f), 55f, 35f, 1.5f),
            ["Yukiusagi"] = With(Rig(5.4f, 8.1f, 45f, 2.6f, -7.6f, 5.8f, 0f, 1.4f), 60f, 35f, 1.8f),
            ["Nakiusagi"] = With(Rig(1.45f, 1.85f, 25f, 1.2f), 32f, 25f, 1.5f),
            ["Harinezumi"] = With(Rig(0.62f, 0.66f, -5f, 0.45f), 38f, 25f, 1.8f),
            ["Okojo"] = With(Rig(0.42f, 4.2f, 82f, 1.2f), 80f, 35f, 1.4f),
            // は虫類・両生類
            ["Tokage"] = With(Rig(0.62f, 0.21f, 5f, 0.34f, -1.5f, 0.1f, -3f, 1.9f), 40f, 25f, 1.6f),
            ["Yamori"] = With(Rig(0.93f, 0.21f, 5f, 0.4f, -1.9f, 0.12f, -3f, 2f), 42f, 25f, 1.6f),
            ["Sanshouuo"] = With(Rig(1.95f, 0.42f, 0f, 0.8f, -2f, 0.3f, -4f, 2.8f), 35f, 20f, 1.6f, 0.6f),
            ["Kameleon"] = With(Rig(0.92f, 0.95f, 0f, 0.4f), 26f, 20f, 1.4f),
            // 虫（首をまわせるものだけ）
            ["Mantis"] = With(Rig(0.55f, 0.755f, 35f, 0.09f), 75f, 35f, 1.6f, 1.2f),
            ["Hanakamakiri"] = With(Rig(0.28f, 0.44f, 25f, 0.07f), 70f, 35f, 1.6f, 1.2f),
            ["Grasshopper"] = With(Rig(0.44f, 0.27f, 15f, 0.1f), 22f, 14f, 1.2f, 0.7f),
        };

        static BendRig BendOf(Mob m) => m.sp.body != null && BendRigs.TryGetValue(m.sp.body, out var r) ? r : null;

        /// <summary>首が曲がるいきものか（テスト用）。</summary>
        public static bool CanBend(string bodyMesh) => BendRigs.ContainsKey(bodyMesh);

        /// <summary>テスト用：首・しっぽの場所（シェーダーへ渡す値）と、首の動くはばの大きさ（度。左右・上下）。</summary>
        public static (Vector4 neck, Vector4 tail, float yawMax, float pitchMax) BendShape(string bodyMesh)
        {
            var r = BendRigs[bodyMesh];
            return (r.neck, r.tail, r.yawMax, r.pitchMax);
        }

        /// <summary>テスト用：首としっぽの曲がるいきものの、体のメッシュの名前。</summary>
        public static IEnumerable<string> BendingBodies => BendRigs.Keys;

        /// <summary>テスト用：首の向き（度。x 右・y 下・z 右へかしげる）・しっぽ（x は上の軸まわり・y は上へ）・頭を前へ出す量（メッシュの長さ）。</summary>
        public (Vector3 head, Vector2 tail, float forward) BendOfMob(string species, int index = 0)
        {
            var m = Find(species, index);
            if (m == null) return default;
            BodyPose(m, out _, out _, out _, out float moving, out _, out _);
            var rig = BendOf(m);
            if (rig == null) return default;
            Vector3 head = HeadAngles(m, rig, moving, out float forward);
            return (head, new Vector2(m.tailYaw, m.tailPitch), forward);
        }

        /// <summary>
        /// 体の回転（姿勢の関数がつけたもの）のうち、首へ移せる分を、体からぬいて覚えておく。
        /// 止まっているときは、体は少しだけ、首が大きく。歩いているときは、体のゆれと反対に首を回して、頭をまっすぐに保つ。
        /// 大きな動き（死んだふり・宙返りのようなジャンプ）は、体ごとのまま。
        /// </summary>
        void MoveTurnToNeck(Mob m, BendRig rig, Vector3 f, Vector3 right, float moving, ref Quaternion rot)
        {
            Quaternion extra = rot * Quaternion.Inverse(Quaternion.LookRotation(-f, m.up));
            Vector3 fr = extra * f, ur = extra * m.up;
            Vector3 flat = Vector3.ProjectOnPlane(fr, m.up);
            float yaw = flat.sqrMagnitude > 1e-6f ? Vector3.SignedAngle(f, flat, m.up) : 0f;
            float pitch = -Mathf.Asin(Mathf.Clamp(Vector3.Dot(fr, m.up), -1f, 1f)) * Mathf.Rad2Deg;   // + は、鼻先が下
            Quaternion yp = Quaternion.AngleAxis(yaw, m.up) * Quaternion.AngleAxis(pitch, right);
            float roll = Vector3.SignedAngle(yp * m.up, ur, fr);
            // 大きく回すほど、首へは移さない（体ごとの動き）
            float big = Mathf.Max(Mathf.Abs(pitch) / 38f, Mathf.Abs(roll) / 38f, Mathf.Abs(yaw) / 75f);
            float k = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.8f, 1.15f, big));
            if (m.act == ActSpecial && m.sp.id == "kitsune") k = 0f;                       // ネズミとりジャンプ
            if (m.act == ActGroom && Rodent(m)) k *= 0.35f;                                // うしろ足で立ち上がって、顔を洗う
            if (m.airborne)
            {
                // 飛ぶ・跳ぶ：体がかたむいても、頭は水平に
                m.neckYaw = 0f;
                m.neckPitch = -0.55f * pitch * k;
                m.neckRoll = -0.7f * roll * k;
                return;
            }
            float walk = Mathf.Clamp01(moving * 1.5f);
            float still = 0.78f * k * (1f - walk);
            float keep = k * walk;
            float move = still + 0.45f * keep;                                             // 歩くときも、体のゆれは半分に
            if (rig.yawMax < 1f) return;
            Quaternion take = Quaternion.AngleAxis(yaw * still, m.up) * Quaternion.AngleAxis(pitch * move, right) * Quaternion.AngleAxis(roll * still, f);
            rot = Quaternion.Inverse(take) * rot;
            m.neckYaw = yaw * (still * rig.yawGain - 0.75f * keep);
            m.neckPitch = pitch * (still * (pitch > 0f ? rig.pitchGain : 1.2f) - 0.35f * keep);
            m.neckRoll = roll * (still * 1.3f - 0.7f * keep);
        }

        /// <summary>首の向き（度）と、頭を前へ出す量（メッシュの長さ）。</summary>
        Vector3 HeadAngles(Mob m, BendRig rig, float moving, out float forward)
        {
            float lead = Mathf.Clamp(m.turnRate * 0.12f, -24f, 24f) * Mathf.Clamp01(moving * 1.5f);   // 曲がる先を、先に見る
            float k = m.lookK;
            var a = new Vector3(Mathf.Lerp(m.neckYaw + lead, m.lookYaw, k), Mathf.Lerp(m.neckPitch, m.lookPitch, k), m.neckRoll);
            // 見つめるときは、ときどき首をかしげる
            if (k > 0.3f) a.z += 13f * k * Mathf.SmoothStep(-1f, 1f, Mathf.Clamp(Mathf.Sin(m.anim * 0.9f + m.phase * 1.7f) * 2.2f, -1f, 1f)) * Mathf.Clamp01(1.4f - moving * 2f);
            a.x = Mathf.Clamp(a.x, -rig.yawMax, rig.yawMax);
            a.y = Mathf.Clamp(a.y, -rig.pitchMax, rig.pitchMax);
            a.z = Mathf.Clamp(a.z, -rig.rollMax, rig.rollMax);
            a *= 1f - m.headLoad;
            forward = 0f;
            if (rig.bobs && !m.airborne && moving > 0.02f)
            {
                // ハトの首ふり：1 歩のあいだ、頭はその場にとどまり（体だけが前へ進む）、次の瞬間に、すっと前へ出る
                float u = Mathf.Repeat(m.gait / Mathf.PI, 1f);
                float x = u < 0.62f ? Mathf.Lerp(1f, -1f, u / 0.62f) : Mathf.SmoothStep(-1f, 1f, (u - 0.62f) / 0.38f);
                forward = 0.04f * rig.unit * x * Mathf.Clamp01(moving * 1.5f);
            }
            return a;
        }

        /// <summary>しゃくとりむしを目で追う・しっぽのばね（1 ぴき分。動きを進めるときに呼ぶ）。</summary>
        void UpdateBend(Mob m, float dt)
        {
            var rig = BendOf(m);
            if (rig == null) return;
            // ---- 目で追う ----
            float want = 0f, yaw = m.lookYaw, pitch = m.lookPitch;
            bool asleep = m.curled > 0f || m.retreat > 0f || m.dig > 0.3f || m.anim < m.deadUntil;
            if (rig.look > 0f && !m.airborne && !asleep && (m.act == 0 || m.act == ActLook))
            {
                Vector3 up = m.up, f = ShakuMath.ProjectOnPlaneSafe(m.fwd, up, Vector3.forward);
                Vector3 at = m.pos + (up * rig.neckAt.x - f * rig.neckAt.y) * m.scale;      // 首の中心（メッシュの前は -Z）
                Vector3 to = _head - at;
                float range = 2.6f + 4.5f * rig.neckAt.x * m.scale;
                float d = to.magnitude;
                if (d < range && d > 1e-3f)
                {
                    float y = Vector3.SignedAngle(f, Vector3.ProjectOnPlane(to, up), up);
                    if (Mathf.Abs(y) < 135f)
                    {
                        // ずっとは見つめない：ときどき、よそ見をする（警戒しているときは、目をはなさない）
                        bool stare = m.alertK > 0.2f || m.raise > 0.2f || Mathf.Sin(m.anim * 0.55f + m.phase * 2.3f) > -0.35f;
                        bool eating = m.sp.kind == MobKind.Bird && m.resting && m.alertK < 0.2f && Mathf.Sin(m.anim * 0.8f + m.phase) < 0.3f;
                        if (stare && !eating)
                        {
                            want = Mathf.Min(1f, rig.look) * Mathf.Clamp01((range - d) / (0.25f * range)) * (m.moveSpeed > 0.05f ? 0.55f : 1f);
                            yaw = Mathf.Clamp(y, -rig.yawMax, rig.yawMax);
                            pitch = Mathf.Clamp(-Mathf.Asin(Mathf.Clamp(Vector3.Dot(to / d, up), -1f, 1f)) * Mathf.Rad2Deg, -rig.pitchMax, rig.pitchMax);
                        }
                    }
                }
            }
            m.lookK = Mathf.MoveTowards(m.lookK, want, dt * (want > m.lookK ? 3.5f : 2f));
            float w = rig.bird || m.sp.kind == MobKind.Stalker ? 17f : 9f;                      // 鳥とカマキリは、きゅっとすばやく
            ShakuPhysics.SpringExact(ref m.lookYaw, ref m.lookYawV, yaw, w, 0.75f, dt);
            ShakuPhysics.SpringExact(ref m.lookPitch, ref m.lookPitchV, pitch, w, 0.8f, dt);

            // しゃくとりむしが、首から先に乗っているときは、頭を動かさない（足もとからずれて見えないように）
            float load = 0f;
            if (m.carryingWorm)
            {
                Vector3 d = _head - m.drawPos;
                var local = new Vector2(Vector3.Dot(d, m.up), -Vector3.Dot(d, m.fwd)) / Mathf.Max(1e-3f, m.scale);
                if (Vector2.Dot(local - rig.neckAt, new Vector2(rig.neck.z, rig.neck.w)) > -0.5f) load = 1f;
            }
            m.headLoad = Mathf.MoveTowards(m.headLoad, load, dt * 4f);

            // ---- しっぽ ----
            float t = m.anim, ph = m.phase;
            float walk = Mathf.Clamp01(m.moveSpeed / Mathf.Max(0.02f, m.sp.speed * 0.5f));
            float ty = Mathf.Clamp(-m.turnRate * 0.16f, -32f, 32f), tp = 0f, freq = 8f, damp = 0.45f;
            switch (m.sp.id)
            {
                case "kitsune":
                    // ゆったり、大きくふる。警戒すると、ぴたりと止めて少し上げる
                    ty += (18f * Mathf.Sin(t * 1.3f + ph) * (1f - walk) + 8f * Mathf.Sin(m.gait) * walk) * (1f - 0.8f * m.alertK);
                    tp = 6f * Mathf.Sin(t * 0.9f + ph) + 14f * walk + 12f * m.alertK;
                    break;
                case "tanuki":
                    ty += 14f * Mathf.Sin(m.gait) * walk + 10f * Burst(t, ph, 5.3f, 1.2f) * Mathf.Sin(t * 9f);
                    break;
                case "inoshishi":
                case "uribou":
                {
                    // 短いしっぽを、ぱたぱた。走ると（ウリボウは）ぴんと立てる
                    ty += 34f * Burst(t, ph, 3.7f, 1.4f) * Mathf.Sin(t * 13f);
                    tp = (m.sp.id == "uribou" ? 75f : 25f) * walk;
                    freq = 18f;
                    break;
                }
                case "tonakai":
                    ty += 40f * Burst(t, ph, 4.1f, 0.8f) * Mathf.Sin(t * 15f);
                    tp = 20f * m.alertK;
                    freq = 18f;
                    break;
                case "yukiusagi":
                    tp = 25f * Burst(t, ph, 3.3f, 0.5f) + 30f * (m.airborne ? 1f : 0f);
                    break;
                case "risu":
                {
                    // しっぽを、ぴくっ、ぴくっと前へふる（仲間への合図）。走るときは、うしろへ流す
                    float flick = Burst(t, ph, 2.9f, 1.1f) * Mathf.Max(0f, Mathf.Sin(t * 17f));
                    tp = 16f * flick * (1f - walk) - 26f * walk + 5f * Mathf.Sin(t * 1.1f + ph);
                    ty += 7f * Mathf.Sin(t * 0.8f + ph) * (1f - walk) + 9f * Mathf.Sin(m.gait) * walk;
                    freq = 14f;
                    break;
                }
                case "nezumi":
                    ty += 16f * Mathf.Sin(t * 1.1f + ph) + 12f * Mathf.Sin(m.gait * 0.5f) * walk;
                    tp = 8f * walk + 4f * Mathf.Sin(t * 0.7f + ph);
                    break;
                case "tokage":
                case "yamori":
                case "sanshouuo":
                {
                    // 走ると、体のくねりにおくれて、しっぽが大きくうねる。止まると、先だけゆっくり動かす
                    float amp = m.sp.id == "sanshouuo" ? 24f : 32f;
                    ty += amp * Mathf.Sin(m.gait - 1.5f) * walk + 9f * Mathf.Sin(t * 0.9f + ph) * (1f - walk);
                    freq = 20f;
                    damp = 0.8f;
                    break;
                }
                default:
                    if (!rig.bird) break;
                    if (m.airborne)
                    {
                        // 飛ぶ：曲がる方へ、かじをとる。着地の前は、尾を下げてブレーキ
                        ty = Mathf.Clamp(m.bank * 0.5f, -20f, 20f);
                        tp = -32f * m.flare;
                    }
                    else
                    {
                        bool wags = m.sp.id == "sparrow" || m.sp.id == "robin" || m.sp.id == "shimaenaga" || m.sp.id == "tsubame";
                        tp = (wags ? 20f : 9f) * Burst(t, ph, wags ? 2.3f : 4.7f, 0.7f) * Mathf.Max(0f, Mathf.Sin(t * 14f)) + 3f * Mathf.Sin(m.gait * 2f) * walk;
                    }
                    freq = 22f;
                    damp = 0.6f;
                    break;
            }
            ShakuPhysics.SpringExact(ref m.tailYaw, ref m.tailYawV, ty, freq, damp, dt);
            ShakuPhysics.SpringExact(ref m.tailPitch, ref m.tailPitchV, tp, freq, damp, dt);
        }

        /// <summary>every 秒ごとに dur 秒だけ 1 になる、ときどきの動き（1 ぴきずつ、ずれる）。はじめと終わりは、なめらか。</summary>
        static float Burst(float t, float phase, float every, float dur)
        {
            float u = Mathf.Repeat(t + phase * 3.1f, every) / dur;
            return u >= 1f ? 0f : Mathf.Clamp01(Mathf.Min(u, 1f - u) * 5f);
        }

        // ------------------------------------------------------------------
        // 描く（1 ぴきごとの角度を、まとめ描きの配列で渡す）
        // ------------------------------------------------------------------
        /// <summary>1 回に描く数（WebGL のまとめ描きの、小さい方の数と同じ。角度の配列の長さ）。</summary>
        const int BendPerCall = InstanceBatch.Small;

        class BentList
        {
            public readonly List<Matrix4x4> m = new List<Matrix4x4>();
            public readonly List<Vector4> head = new List<Vector4>(), tail = new List<Vector4>();
            public BendRig rig;
            public Bounds bounds;
            public void Clear() { m.Clear(); head.Clear(); tail.Clear(); }
        }

        class BentCall
        {
            public readonly Matrix4x4[] m = new Matrix4x4[BendPerCall];
            public readonly Vector4[] head = new Vector4[BendPerCall], tail = new Vector4[BendPerCall];
            public readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        }

        readonly Dictionary<(Mesh, int, bool, int), BentList> _bent = new Dictionary<(Mesh, int, bool, int), BentList>();
        readonly List<BentCall> _bentCalls = new List<BentCall>();
        static readonly int s_bendHead = Shader.PropertyToID("_BendHead"), s_bendTail = Shader.PropertyToID("_BendTail"),
            s_bendNeckRig = Shader.PropertyToID("_BendNeckRig"), s_bendTailRig = Shader.PropertyToID("_BendTailRig");

        /// <summary>首としっぽを曲げて描く体を、描く一覧に入れる。曲がらない種なら false（ふつうに描く）。</summary>
        bool AddBent(Mob m, Mesh mesh, Matrix4x4 body, float moving)
        {
            var rig = BendOf(m);
            if (rig == null || mesh == null || assets.creatureBody == null) return false;
            int lod = mesh.lodCount > 1 ? InstancedRenderer.LodFor(_drawDist, _drawRadius, mesh.lodCount) : -1;
            var key = (mesh, lod, _drawShadow, _drawSlot);
            if (!_bent.TryGetValue(key, out var list))
            {
                list = new BentList { rig = rig };
                _bent[key] = list;
            }
            Vector3 a = HeadAngles(m, rig, moving, out float forward) * Mathf.Deg2Rad;
            var b = new Bounds(body.GetColumn(3), Vector3.one * (2.4f * _drawRadius + 1f));
            if (list.m.Count == 0) list.bounds = b;
            else list.bounds.Encapsulate(b);
            list.m.Add(body);
            // メッシュの座標：前は -Z なので、下を向く・右へかしげる向きが、X・Z 軸まわりの回転と逆になる
            list.head.Add(new Vector4(a.x, -a.y, -a.z, forward));
            float wag = m.tailYaw * Mathf.Deg2Rad;
            list.tail.Add(new Vector4(rig.hangs ? 0f : wag, -m.tailPitch * Mathf.Deg2Rad, rig.hangs ? wag : 0f, 0f));
            return true;
        }

        void DrawBent()
        {
            int pool = 0;
            foreach (var kv in _bent)
            {
                var list = kv.Value;
                if (list.m.Count == 0) continue;
                var mesh = DetailMeshes.Get(kv.Key.Item1, kv.Key.Item2);
                for (int start = 0; start < list.m.Count; start += BendPerCall)
                {
                    int n = Mathf.Min(BendPerCall, list.m.Count - start);
                    if (pool >= _bentCalls.Count) _bentCalls.Add(new BentCall());
                    var c = _bentCalls[pool++];
                    list.m.CopyTo(start, c.m, 0, n);
                    list.head.CopyTo(start, c.head, 0, n);
                    list.tail.CopyTo(start, c.tail, 0, n);
                    c.block.SetVectorArray(s_bendHead, c.head);
                    c.block.SetVectorArray(s_bendTail, c.tail);
                    c.block.SetVector(s_bendNeckRig, list.rig.neck);
                    c.block.SetVector(s_bendTailRig, list.rig.tail);
                    var rp = new RenderParams(assets.creatureBody)
                    {
                        shadowCastingMode = kv.Key.Item3 ? ShadowCastingMode.On : ShadowCastingMode.Off,
                        receiveShadows = true,
                        worldBounds = list.bounds,
                        matProps = c.block,
                    };
                    InstanceBatch.Draw(rp, mesh, c.m, n);   // 描く数をそろえる（WebGL：1 ぴきのときも 2）
                }
            }
        }
    }
}
