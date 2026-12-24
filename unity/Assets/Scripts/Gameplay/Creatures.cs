using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Shakutori
{
    /// <summary>
    /// フィールドをうろつくいきもの（モブ）。アリの行列・はばたくチョウ・跳ねるバッタ・飛び立つ鳥など。
    /// 数が多いので GameObject は作らず、毎フレーム行列を計算して GPU インスタンシングで描く。
    /// 脚は 1 本ずつ別の部品で、進んだ距離（と、その場で回った分）に合わせて交互に動かす。
    /// どれかの個体に近づくと、その種がいきもの図鑑に登録される。
    /// 大きないきもの（かたつむり・カブトムシ・カエル・カニ・カマキリ）には当たり判定があり、登って乗れる。
    ///
    /// 動きのくふう：向きはなめらかに回り、速さは加速・減速する。前が水・遊べる範囲の外・急な壁（登らない種類）
    /// ならよけ、仲間やしゃくとりむしとぶつからない。種ごとに、本物らしいくせ（跳ぶ前にかがむ、鳥は群れで
    /// 飛び立つ、アメンボは水をこいで進む、ホタルは光をそろえる…）をつけている。
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public partial class Creatures : MonoBehaviour
    {
        static readonly Unity.Profiling.ProfilerMarker s_CreatureDraw = new Unity.Profiling.ProfilerMarker("Shaku.CreatureDraw");
        static readonly Unity.Profiling.ProfilerMarker s_Creatures = new Unity.Profiling.ProfilerMarker("Shaku.Creatures");
        public WorldAssets assets;
        public bool Active { get; set; }
        public event Action<SpeciesDef> Discovered;
        /// <summary>カメムシがにおいを出した（場所）。</summary>
        public event Action<Vector3> Stank;
        /// <summary>水しぶき（マンタのジャンプ）：場所・勢い・聞こえる大きさ。</summary>
        public event Action<Vector3, float, float> Splashed;
        /// <summary>見つけたいきものと、その場所（演出用）。</summary>
        public event Action<SpeciesDef, Vector3> DiscoveredAt;

        /// <summary>いま動いているいきもの（しゃくとりむしが、まわりのいきものに反応するため）。</summary>
        public static Creatures Instance { get; private set; }

        /// <summary>テスト用：レアのいきものが出る確率を上書きする（null で本来の確率）。</summary>
        public static float? RareChanceOverride;
        static int s_builds;
        /// <summary>小さな体の世界での重力（しゃくとりむしの落下と同じ）。</summary>
        public const float Gravity = ShakuPhysics.Gravity;
        /// <summary>いきものを描く距離（画質「かるい」では短く）。</summary>
        public static float DrawDistance = 110f;
        /// <summary>小さな虫が足場から落ちるときの空気のてい抗（最高速度はおよそ 4.7）。</summary>
        public const float FallLinearDrag = 0.3f, FallQuadraticDrag = 0.35f;
        /// <summary>脚でふんばる分、地面のまさつより、すべりにくい。</summary>
        public const float LegGrip = 0.6f;
        /// <summary>まるくなっただんごむし：転がりだす坂（sinθ）と、転がりのてい抗。</summary>
        public const float PillbugStaticFriction = 0.25f, PillbugRollingResistance = 0.1f;
        /// <summary>アメンボどうしがぶつかる距離と、はね返り。</summary>
        public const float SkaterContact = 0.3f, SkaterRestitution = 0.8f;
        /// <summary>はばたく力の上限（加速度）。チョウ・トンボ・ホタル。</summary>
        public const float FlutterThrust = 6f, HoverThrust = 18f, FireflyThrust = 2.5f;
        static readonly ShakuPhysics.Material Bank = new ShakuPhysics.Material { name = "bank", restitution = 0.3f, friction = 0.2f, softness = 0.5f };

        class Mob
        {
            public SpeciesDef sp;
            /// <summary>大きないきものを 1 ぴきずつ描くときの番号（1 から）。</summary>
            public int drawSlot;
            /// <summary>動き方を決める種類：レアないきものは、もとになるいきものと同じ動き方をする。</summary>
            public string bid;
            public MobGroup group;
            public Vector3 pos;
            public Vector3 up = Vector3.up;
            public Vector3 fwd = Vector3.forward;
            public Vector3 home;
            public float radius;
            public float height;
            public float timer;
            public float phase;
            public float anim;
            public float speedMul = 1f;
            public float scale = 1f;
            // 跳ねる・飛ぶ
            public bool airborne;
            public Vector3 from, to;
            public float t, dur, arc;
            public int landIndex;
            // 行列
            public float pathS;
            public bool carrying;
            // 水面・空中・跳躍
            public Vector3 vel;
            public Vector3 target;
            public bool resting;
            public float joy;
            // 脚
            public Vector3 prevPos;
            public Vector3 prevFwd = Vector3.forward;
            public float gait;
            public float moveSpeed;
            // カマキリ・クモ・だんごむし
            public float raise;
            public float curled;
            // 当たり判定（乗れるいきもの）
            public Transform collider;

            // ---- 動きのくふう ----
            public float curSpeed;                     // いまの速さ（加速・減速する）
            public Vector3 wantFwd = Vector3.forward;  // 向きたい方向（なめらかに回る）
            public float turnRate;                     // 回っている速さ（度/秒）
            public float pace = 1f;                    // 一匹ずつちがう速さ
            public float pauseUntil;                   // 少し立ち止まる
            public float slowUntil;                    // 少しゆっくり（アリのあいさつ）
            public float greetNext;
            public float glance, glanceTarget, glanceNext;   // 止まっているときに、きょろきょろ
            public float crouch;                       // 跳ぶ前にかがむ・着地でつぶれる
            public float launchAt = -1f;               // かがんでから跳ぶ（飛び立つ）時刻
            public Vector3 launchTo;
            public float launchPeak;
            public float bank, pitch;                  // 飛ぶもののかたむき
            public float strike, strikeNext;           // カマキリのかま
            public float retreat;                      // かたつむりが殻にひっこむ
            public float stray, strayTarget, strayNext;   // 行列から少しはずれる
            public float blink;                        // ホタルの光の位相
            public float fallVel;                      // 足場がなくて落ちる
            public float display;                      // カブトムシの角・オトシブミのうなずき
            public bool carryingWorm;                  // しゃくとりむしを乗せている
            public float alarmAt = -1f;                // 群れの仲間が逃げた（少しおくれて飛び立つ）
            public float rowPhase;                     // アメンボのこぐ位相
            public float probeNext;                    // 前の安全確認
            public float sideSign = 1f;                // カニの横歩きの向き
            public float watchTime;                    // クモがしゃくとりむしを見つめている時間
            public float hopNext;
            public float walkUntil;                    // バッタが少し歩く
            public Mob chase;                          // チョウの追いかけっこの相手
            public float chaseUntil;
            public Vector3 drawPos;
            public float flare;                        // 鳥の着地前のはばたき
            public Vector3 bow;                        // 鳥の飛ぶ道のふくらみ
            public float openWings;                    // チョウが羽を大きく開く
            public float spin;                         // 丸まっただんごむしの回転
            public bool perched;                       // トンボがとまっている
            public int patrol = 1;                     // トンボの見回りの向き
            // ---- 第 2 弾 ----
            public float accel, prevCurSpeed;          // 加速度（体を前後にかたむける）
            public float settleUntil;                  // 止まったあと、脚をそろえる
            public bool wasMoving;
            public float chainAt = -1f;                // となりがおどろいた（少しおくれておどろく）
            public float hurryUntil;                   // あわてて急ぐ（アリ）
            public float lat;                          // 行列の左右のずれ
            public float dodge, dodgeSide;             // しゃくとりむしをよける横のずれ（なめらかに変える）と、よける側
            public Vector3 shove;                      // しゃくとりむしの体に押されたずれ（行列のアリは、少しずつ道へもどる）
            public float emerge = 1f;                  // かたつむりが殻から出てくる
            public float wobble;                       // 着地のふらつき
            public float watchUntil;                   // 逃げたあと、しゃくとりむしを見張る
            public bool fledJump;
            public float flapBoost;                    // チョウの飛び立ち・着地のはばたき
            public float jitterNext;
            public Vector3 jitter;
            public float puffUntil, puffNext;          // 鳥が羽をふくらませる
            public float wingSettleUntil, flickUntil, flickNext;   // 鳥：着地して羽をとじる・羽をぴっと動かす
            public float dig, digNext;                 // モグラ・ケラ：土にもぐっている度合い（1 = すっかりもぐった）と、つぎに変える時
            public bool digDown;
            public float dive, diveNext;               // ゲンゴロウ：水にもぐっている度合い
            public int act;                            // ひとりでする動き（ActGroom など。0 = なし）
            public float actT, actDur, actNext;        // その動きの経過時間・長さ・つぎに考える時刻
            public bool actHold;                       // 動いていても、最後までする（おどろいたときの動き）
            public float flinch;                       // びくっとする（しゃくとりむしに押された・殻にひっこんだ）
            public float nod, nodVel;                  // 止まったときに、つんのめってもどる（ばね）
            public float curlK;                        // だんごむしが体を丸めていく途中（1 = すっかり玉）
            public float turnHop;                      // スズメが、ぴょんと跳ねて向きを変える
            public float callUntil;                    // 鳴いている（カエルののど・カラスの首）
            public float bowUntil;                     // アリが食べものを拾う・おろすときに、頭を下げる
            public float alertK;                       // 鳥の警戒
            public bool sideHopped;                    // カラスの横っとび
            public Vector3 windKick;                   // 鳥は風に向かって飛び立つ
            public float circleR;                      // カラスの旋回
            public float deadUntil;                    // てんとうむしの死んだふり
            public float spinUntil;                    // てんとうむしが高い所でくるくる回る
            public float rock;                         // だんごむしのゆれ
            public bool hesitated;                     // だんごむしのためらい
            public float displayHold;                  // カブトムシが角を見せている時間
            public float groomUntil, groomNext;        // クモ・カマキリの手入れ
            public float backNext;                     // クモの後ずさり
            public int blockCount;
            public Mob prey;                           // トンボが追いかける相手
            public float preyUntil;
            public float droop;                        // とまったトンボの羽がたれる
            public bool wasCarryingWorm;
            // ---- 物理計算 ----
            public Vector3 rollVel;                    // まるくなっただんごむしが、ころがる速さ
            public Vector3 skidVel;                    // 着地で、すべる速さ
            public float skidMu = 0.8f;                // すべる面のまさつ
            public float landSpeed;                    // 着地したときの、面に垂直な速さ
            // ---- 物理計算（第 2 弾） ----
            public Vector3 prevVel;                    // 前のフレームの速さ（加速で体をかたむける）
            public Vector3 sway, swayVel;              // 花にとまったチョウが、花ごと風でゆれる（ばね）
            public float strikeVel;                    // カマキリのかま（ばね）
            public float jumpSpeed;                    // 跳ぶ速さ（かがむ深さ）
            // ---- 軽量化 ----
            public int index;                          // 一覧の中の番号（近くをさがす格子で使う）
            public float pendingDt;                    // 前に動かしてからの時間（間引いて動かすとき、まとめて進める）
            public Vector3 startPos, startVel, startRoll; // このフレームのはじめの位置・速さ（ほかのいきものは、これを読む）
            public float startBlink;                    // このフレームのはじめの光るリズム
            public float startPathS, startLat;           // このフレームのはじめの、行列の道のり・左右のずれ
            public int cellX, cellZ;                   // 格子のます
            // ---- 首としっぽ（Creatures.Bend.cs） ----
            public float neckYaw, neckPitch, neckRoll; // 体の回転から首へ移した分（度）
            public float lookYaw, lookYawV, lookPitch, lookPitchV, lookK;   // しゃくとりむしを目で追う向きと、その強さ
            public float tailYaw, tailYawV, tailPitch, tailPitchV;          // しっぽ（ばね）
            public float headLoad;                     // しゃくとりむしが首から先に乗っている（頭を動かさない）
            // ---- もう一度会う（Creatures.Friends.cs） ----
            public float friendNext;                   // つぎにあいさつできる時刻
            public bool sizeSeen;                      // 大きさをはかった
            public string watchKey;                    // いま見ている、まだ観察していないしぐさ
            public float watchFor;                     // そのしぐさを、見えるところで見ていた長さ（秒）
            public float guideUntil = -1f, guideNext;  // あんないしている間・つぎにあんないできる時刻
            public Vector3 guideTo;                    // あんないする先
            public float trailNext;                    // つぎに光のあとを残す時刻
            // ---- 山小屋 ----
            public Vector3[] trail, trailUp;           // ムカデ：頭が通ったあと（体節がたどる。新しい順に輪のようにためる）
            public int trailHead, trailCount;
            // ---- 海岸 ----
            public bool leaping;                       // マンタが、海の上へジャンプしている
            public float leapT;
            // ---- 神社 ----
            public float headYaw, headPitch;           // フクロウの首の向き
            public float wingLift;                     // スズムシ・コオロギの前ばねの立ちぐあい（鳴くとき 1）
            public float shrineK;                      // タヌキの死んだふり（横になる度合い）
            public bool wasDead;
            public bool circling;                      // オオミズアオが、あかりのまわりを回っている
            public int lampIdx = -1;                   // オオミズアオが集まる灯籠
            // ---- 夜の森 ----
            public Vector3 anchor;                     // ミノムシの糸が付く、枝の所
            public float threadLen;                    // ミノムシの糸の長さ
            public Vector2 swingH, swingV;             // ミノムシのゆれ（糸の向きの横へのずれ。糸の長さを 1 として）と、その速さ
            public bool peekOut;                       // ミノムシが、顔を出したい
            public float peekUntil;                    // ミノムシが、顔を出してみせる（なかよしのしぐさ）
            public Mob leader;                         // ウリボウがついていく、おかあさん
            public int followSlot;                     // ウリボウが、おかあさんのうしろの何番目を歩くか
            // ---- モーション 200（Creatures.Motion2.cs） ----
            public float idleFor, runFor, pant;        // 止まっている時間・動きつづけた時間・息の上がりぐあい
            public float wary;                         // びくっとしたあとの警戒（1→0）
            public float landK, prevFallVel;           // 段から落ちて着地した直後（1→0）
            public float shakeOff;                     // 乗せていたしゃくとりむしが下りたあと、体をぶるっ（1→0）
            public bool carriedPrev;
            public float curious;                      // しゃくとりむしの方へ体を向ける度合い
            public float tick, twitch;                 // 小さなぴくっ（つぎの時刻・1→0）
            public bool airPrev;                       // モーション 300：前のフレームで飛んでいた
            public float takeoffK, settleK, wakeK;     // 飛び立った・止まった・休みから歩きだした直後（1→0）
        }

        public struct MobInfo
        {
            public Vector3 pos, up, fwd, vel;
            public bool airborne, carrying, curled, resting, perched, carryingWorm;
            public float raise, gait, moveSpeed, curSpeed, crouch, strike, bank, retreat, glow, display, turnRate, alert;
            public bool playingDead, hurrying, calling;
            public float wingLift;
            public string species;
            public Vector3 rollVel, skidVel;
            public float spin, landSpeed, fallVel, pitch;
            public int act;
            public float flinch, curlK;
        }

        readonly List<Mob> _mobs = new List<Mob>();
        readonly Dictionary<MobGroup, List<Mob>> _groups = new Dictionary<MobGroup, List<Mob>>();
        readonly Dictionary<MobGroup, float> _pathLen = new Dictionary<MobGroup, float>();
        readonly Dictionary<MobGroup, float[]> _pathSeg = new Dictionary<MobGroup, float[]>();
        readonly List<List<Mob>> _contactGroups = new List<List<Mob>>();   // ぶつかり合う群れ（アメンボ・だんごむし）
        readonly List<Vector3> _flowers = new List<Vector3>();
        // 描く物のまとまり：メッシュ・マテリアル・形の段（-1 = 段なし）・影を落とすか。範囲は中の物だけを包む
        sealed class DrawList { public readonly List<Matrix4x4> m = new List<Matrix4x4>(); public Bounds bounds; }
        readonly Dictionary<(Mesh, Material, int, bool, int), DrawList> _draw = new Dictionary<(Mesh, Material, int, bool, int), DrawList>();
        /// <summary>
        /// 大きないきもの（体の半径がこれより大きい）は、1 ぴきずつ別に描く。
        /// まとめて描くと、描く順番を決める範囲が広くなって、手前の大きな体より先に、うしろの地面の色を計算してしまう（むだが多い）。
        /// </summary>
        public const float BigBodyRadius = 1.2f;
        int _drawSlot;
        // いま描いているいきものの、カメラからの距離・大きさ・影を落とすか（Add が使う）
        float _drawDist, _drawRadius;
        bool _drawShadow = true;
        readonly List<Matrix4x4[]> _pool = new List<Matrix4x4[]>();
        readonly Dictionary<string, Mesh> _meshCache = new Dictionary<string, Mesh>();
        System.Random _rng = new System.Random(1);
        // ひとりでする動き・見た目だけのゆらぎ用（動きを決める _rng の順番を変えない）
        System.Random _actRng = new System.Random(7);
        AreaLayout _area = Areas.Forest;
        Transform _colliderRoot;
        int _frame;
        float _dt;
        Vector3 _head = new Vector3(9999f, 0f, 0f);
        Vector3 _headVel;   // しゃくとりむしの頭の速さ（まるくなっただんごむしを押す）
        Vector3 _mid = new Vector3(9999f, 0f, 0f), _midVel;   // しゃくとりむしの体のまん中
        BodyCurve _curve;                                    // しゃくとりむしの体の線（押し出しに使う）
        bool _wormStanding;

        public int MobCount => _mobs.Count;

        /// <summary>
        /// 読み込み中に先に用意しておく、いきものの形と材質（RenderWarmup 用）。
        /// 体・玉の形・脚・羽（たたんだ羽も）を、使いそうな材質の組み合わせで。
        /// </summary>
        public void CollectWarmup(List<(Mesh mesh, Material material, bool instanced)> into)
        {
            var seen = new HashSet<SpeciesDef>();
            void Put(Mesh m, Material mat) { if (m != null && mat != null) into.Add((m, mat, true)); }
            foreach (var m in _mobs)
            {
                if (!seen.Add(m.sp)) continue;
                var sp = m.sp;
                Put(M(sp.body), BendOf(m) != null ? assets.creatureBody : assets.creature);
                Put(assets.TryGet(sp.body + "_Ball"), assets.creature);   // 玉の形は、ある種だけ（ないときは何も言わない）
                if (sp.rig != null)
                {
                    foreach (var leg in CreatureRig.Legs(sp.rig))
                        Put(M(leg.mesh + sp.legSuffix) ?? M(leg.mesh), assets.creature);
                    foreach (var limb in CreatureRig.Limbs(sp.rig))
                    {
                        Put(M(limb.upper), assets.creature);
                        Put(M(limb.lower), assets.creature);
                        if (limb.foot != null) Put(M(limb.foot), assets.creature);
                    }
                }
                if (sp.parts != null)
                    foreach (var part in sp.parts)
                    {
                        Put(M(part.mesh), assets.creature);
                        Put(M(part.mesh), assets.creatureWing);
                        Put(M(part.mesh), assets.creatureGlow);
                        Put(assets.TryGet(part.mesh + "Folded"), assets.creatureWing);
                    }
                if (m.bid == "mogura" && sp.id != "okojo") Put(M("Mogura_Hill"), assets.creature);
            }
        }

        float R(float a, float b) => a + (b - a) * (float)_rng.NextDouble();
        float Sign() => _rng.NextDouble() < 0.5 ? -1f : 1f;
        float Ra(float a, float b) => a + (b - a) * (float)_actRng.NextDouble();

        Mesh M(string name)
        {
            if (string.IsNullOrEmpty(name) || assets == null) return null;
            if (!_meshCache.TryGetValue(name, out var m))
            {
                m = assets.Get(name);
                _meshCache[name] = m;
            }
            return m;
        }

        void OnEnable() => Instance = this;

        public int CountOf(string species)
        {
            int n = 0;
            foreach (var m in _mobs) if (m.sp.id == species) n++;
            return n;
        }

        /// <summary>レアのいきものが何匹いるか。</summary>
        public int RareCount
        {
            get
            {
                int n = 0;
                foreach (var m in _mobs) if (m.sp.IsRare) n++;
                return n;
            }
        }

        Mob Find(string species, int index)
        {
            int n = 0;
            foreach (var m in _mobs)
            {
                if (m.sp.id != species) continue;
                if (n++ == index) return m;
            }
            return null;
        }

        public Vector3 PositionOf(string species, int index = 0) => Find(species, index)?.pos ?? Vector3.zero;

        public bool IsAirborne(string species, int index = 0) => Find(species, index)?.airborne ?? false;

        /// <summary>テスト用：土にもぐっている度合い（1 = すっかりもぐった）・水にもぐっている度合い・まるくなっている度合い。</summary>
        public float DigOf(string species, int index = 0) => Find(species, index)?.dig ?? 0f;
        public float DiveOf(string species, int index = 0) => Find(species, index)?.dive ?? 0f;
        public float CurledOf(string species, int index = 0) => Find(species, index)?.curled ?? 0f;

        public MobInfo Info(string species, int index = 0)
        {
            var m = Find(species, index);
            if (m == null) return default;
            return new MobInfo
            {
                pos = m.pos, up = m.up, fwd = m.fwd, vel = m.vel, airborne = m.airborne, carrying = m.carrying, curled = m.curled > 0f,
                resting = m.resting, perched = m.perched, carryingWorm = m.carryingWorm,
                raise = m.raise, gait = m.gait, moveSpeed = m.moveSpeed, curSpeed = m.curSpeed, crouch = m.crouch, strike = m.strike,
                bank = m.bank, retreat = m.retreat, glow = FireflyGlow(m), display = m.display, turnRate = m.turnRate, species = m.sp.id,
                alert = m.alertK, playingDead = m.anim < m.deadUntil, hurrying = m.anim < m.hurryUntil, calling = m.anim < m.callUntil, wingLift = m.wingLift,
                rollVel = m.rollVel, skidVel = m.skidVel, spin = m.spin, landSpeed = m.landSpeed, fallVel = m.fallVel, pitch = m.pitch,
                act = m.act, flinch = m.flinch, curlK = m.curlK,
            };
        }

        /// <summary>テスト用：いま描いている体の行列（姿勢・かたむき・ゆれをすべてふくむ）。</summary>
        public Matrix4x4 BodyMatrixOf(string species, int index = 0)
        {
            var m = Find(species, index);
            if (m == null) return Matrix4x4.identity;
            BodyPose(m, out _, out _, out _, out _, out _, out var body);
            return body;
        }

        /// <summary>しゃくとりむしの重さ（いきものとの、ぶつかった勢いの分け方に使う）。</summary>
        public const float WormMass = 0.1f;

        /// <summary>いきものの重さ（体の大きさの 3 乗）。ちぢめて描いている動物は、ちぢめる前の大きさで（キツネをしゃくとりむしが押せない）。</summary>
        static float MobMass(Mob m)
        {
            float k = m.sp.scale < 1f ? m.scale / m.sp.scale : m.scale;
            return 0.1f * k * k * k;
        }

        /// <summary>ぶつかったとき、m が押される割合（同じ重さなら 1。重い相手には大きく押され、軽い相手にはあまり押されない）。</summary>
        static float MassShare(Mob other, Mob m) => 2f * MobMass(other) / (MobMass(other) + MobMass(m));

        /// <summary>
        /// 落ちてきた・ゆれてきたしゃくとりむしが、いきもの（当たり判定 colliderTransform）にぶつかった：
        /// ぶつかった勢い（運動量）を重さの比で分けてもらい、いきものが少しすべる。
        /// </summary>
        public void Push(Transform colliderTransform, Vector3 wormVelocity)
        {
            if (colliderTransform == null || !ShakuPhysics.IsFinite(wormVelocity)) return;
            foreach (var m in _mobs)
            {
                if (m.collider != colliderTransform) continue;
                float share = WormMass / (WormMass + MobMass(m));
                Vector3 dv = Vector3.ProjectOnPlane(wormVelocity, m.up) * share;
                if (dv.sqrMagnitude < 1e-6f) return;
                m.skidVel += Vector3.ClampMagnitude(dv, 1.5f);
                m.skidMu = ShakuPhysics.Ground.friction + LegGrip;
                return;
            }
        }

        /// <summary>
        /// こわれた数（NaN など）になったいきものを、前の場所（なければ、すみか）にもどして、止める。
        /// そのままにすると、まわりのいきものにも広がり、WebGL では ます目の番号を作るところで止まってしまう。
        /// </summary>
        static void RecoverMob(Mob m)
        {
            m.pos = ShakuPhysics.IsFinite(m.prevPos) ? m.prevPos : m.home;
            if (!ShakuPhysics.IsFinite(m.pos)) m.pos = Vector3.zero;
            m.prevPos = m.drawPos = m.pos;
            m.vel = m.skidVel = m.rollVel = Vector3.zero;
            if (!ShakuPhysics.IsFinite(m.fwd) || m.fwd.sqrMagnitude < 1e-6f) m.fwd = Vector3.forward;
            m.wantFwd = m.prevFwd = m.fwd;
            if (!ShakuPhysics.IsFinite(m.up) || m.up.sqrMagnitude < 1e-6f) m.up = Vector3.up;
            m.fallVel = 0f;
        }

        /// <summary>テスト用：個体の位置を動かす。</summary>
        public void SetPosition(string species, int index, Vector3 p)
        {
            var m = Find(species, index);
            if (m == null) return;
            m.pos = p;
            m.prevPos = p;
            m.drawPos = p;
            m.home = p;
        }

        /// <summary>テスト用：個体の向きを変える。</summary>
        public void SetForward(string species, int index, Vector3 f)
        {
            var m = Find(species, index);
            if (m == null || f.sqrMagnitude < 1e-6f) return;
            m.fwd = m.wantFwd = m.prevFwd = f.normalized;
        }

        /// <summary>近くにいる、まだ図鑑にのっていないいきものの場所（ミニマップの「？」用）。</summary>
        public int UndiscoveredNear(Vector3 p, float radius, List<Vector3> results, int max = 4)
        {
            results.Clear();
            float r2 = radius * radius;
            foreach (var m in _mobs)
            {
                if (results.Count >= max) break;
                if (IsDiscovered(m.sp.id)) continue;
                Vector3 d = m.pos - p;
                d.y = 0f;
                if (d.sqrMagnitude < r2) results.Add(m.pos);
            }
            return results.Count;
        }

        /// <summary>
        /// いちばん近いいきもの（predatorsOnly なら鳥とカマキリだけ）。しゃくとりむしを乗せているものは数えない。
        /// </summary>
        public bool NearestMob(Vector3 p, float radius, bool predatorsOnly, out Vector3 pos, out float speed, out SpeciesDef sp)
        {
            pos = default;
            speed = 0f;
            sp = null;
            float best = radius * radius;
            // 格子で近くだけを見る（1 フレームのあいだに動いた分だけ、少し広めに）
            int n = Gather(p, radius + 3f, _gNear);
            for (int k = 0; k < n; k++)
            {
                var m = _mobs[_gNear[k]];
                if (m.carryingWorm) continue;
                if (predatorsOnly && m.sp.kind != MobKind.Bird && m.sp.kind != MobKind.Stalker) continue;
                float d2 = (m.pos - p).sqrMagnitude;
                if (d2 >= best) continue;
                best = d2;
                pos = m.pos;
                speed = Mathf.Max(m.moveSpeed, m.airborne ? m.vel.magnitude : 0f, m.strike * 3f);
                sp = m.sp;
            }
            return sp != null;
        }

        /// <summary>前脚を上げてこちらを見つめているハエトリグモ（しゃくとりむしが見つめ返す）。</summary>
        public bool WatchedBySpider(Vector3 p, float radius, out Vector3 pos)
        {
            pos = default;
            float best = radius * radius;
            bool found = false;
            foreach (var m in _mobs)
            {
                if (m.sp.kind != MobKind.Pouncer || m.raise < 0.5f) continue;
                float d2 = (m.pos - p).sqrMagnitude;
                if (d2 < best)
                {
                    best = d2;
                    pos = m.pos;
                    found = true;
                }
            }
            return found;
        }

        public IEnumerable<string> SpeciesHere()
        {
            var seen = new HashSet<string>();
            foreach (var m in _mobs)
                if (seen.Add(m.sp.id)) yield return m.sp.id;
        }

        public static bool IsDiscovered(string species) => SaveSystem.Data.creatures.Contains(species);

        /// <summary>見つけたふつうのいきものの数（レアはふくまない）。</summary>
        public static int DiscoveredCount
        {
            get
            {
                int n = 0;
                foreach (var s in SpeciesCatalog.Regular) if (IsDiscovered(s.id)) n++;
                return n;
            }
        }

        public static int RareDiscoveredCount
        {
            get
            {
                int n = 0;
                foreach (var s in SpeciesCatalog.Rares) if (IsDiscovered(s.id)) n++;
                return n;
            }
        }

        public void Clear()
        {
            _mobs.Clear();
            _startCount = -1;
            _groups.Clear();
            _pathLen.Clear();
            _pathSeg.Clear();
            _contactGroups.Clear();
            _flowers.Clear();
            if (_colliderRoot != null)
            {
                if (Application.isPlaying) Destroy(_colliderRoot.gameObject);
                else DestroyImmediate(_colliderRoot.gameObject);
                _colliderRoot = null;
            }
        }

        void OnDestroy()
        {
            Clear();
            if (Instance == this) Instance = null;
        }

        // ------------------------------------------------------------------
        // 生成
        // ------------------------------------------------------------------
        public void Build(WorldGenerator world)
        {
            Clear();
            _meshCache.Clear();
            _area = world.Area;
            _rng = new System.Random(world.seed + 31 * world.Area.Id.Length);
            _actRng = new System.Random(world.seed + 77 * world.Area.Id.Length);
            _flowers.AddRange(world.FlowerPoints);
            // レアは遊ぶたびにちがう（決まった場所にいつもいるわけではない）。
            // 時計は 15 ミリ秒ほどごとにしか進まないので、続けて作ったときも同じにならないよう、作った回数もまぜる
            var rareRng = new System.Random(Environment.TickCount ^ world.Area.Id.GetHashCode() ^ (++s_builds * 7919));
            // 一匹ずつの大きさのばらつき（遊ぶたびに、ちがう大きさの一匹に会える）
            var sizeRng = new System.Random(Environment.TickCount * 31 ^ world.Area.Id.GetHashCode() ^ (s_builds * 104729));
            foreach (var g in world.Mobs)
            {
                var baseSp = SpeciesCatalog.Get(g.species);
                if (baseSp == null) continue;
                var rare = SpeciesCatalog.RareVariantOf(baseSp.id);
                float pathLen = PathLength(g.path);
                _pathLen[g] = pathLen;
                _pathSeg[g] = SegmentLengths(g.path);
                var members = new List<Mob>();
                _groups[g] = members;
                if (baseSp.kind == MobKind.Skater || baseSp.id == "pillbug") _contactGroups.Add(members);
                for (int i = 0; i < g.count; i++)
                {
                    var sp = baseSp;
                    if (rare != null && rareRng.NextDouble() < (RareChanceOverride ?? rare.rareChance)) sp = rare;
                    var m = new Mob
                    {
                        sp = sp,
                        bid = sp.BehaviorId,
                        group = g,
                        home = g.center,
                        radius = g.radius,
                        height = g.height,
                        phase = R(0f, 100f),
                        scale = sp.scale * R(0.9f, 1.1f) * SizeFactor(sizeRng, sp.rideable),   // 一匹ずつの大きさ（大物も小さいものもいる）
                        timer = R(0.2f, 3f),
                        pace = R(0.9f, 1.1f),
                        blink = R(0f, Mathf.PI * 2f),
                        gait = R(0f, Mathf.PI * 2f),   // 脚の動きは、一匹ずつずらす
                    };
                    float a = R(0f, Mathf.PI * 2f);
                    m.fwd = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    if (g.face.sqrMagnitude > 0.5f) m.fwd = g.face.normalized;   // 向きを決めて置いた（手ぶくろの口のヤマネ）
                    if (sp.kind == MobKind.Marcher && g.path.Count > 1)
                    {
                        m.pathS = pathLen * i / g.count;
                        m.pos = SplinePoint(g.path, m.pathS, pathLen, out m.fwd);
                    }
                    else if (sp.kind == MobKind.Bird)
                    {
                        Vector3 c = g.path.Count > 0 ? g.path[0] : g.center;
                        m.pos = c + new Vector3(R(-2f, 2f), 0f, R(-2f, 2f)) * (g.count > 1 ? 1f : 0f);
                        m.landIndex = 0;
                        m.timer = R(15f, 35f);
                    }
                    else
                    {
                        float d = g.count > 1 ? Mathf.Sqrt(R(0f, 1f)) * g.radius * 0.8f : 0f;
                        float b = R(0f, Mathf.PI * 2f);
                        m.pos = g.center + new Vector3(Mathf.Cos(b), 0f, Mathf.Sin(b)) * d;
                    }
                    if (g.count > 1 && sp.kind != MobKind.Marcher && sp.kind != MobKind.Skater) SpaceOut(m, members, g);   // 大きめのいきものは、仲間と間をあけて
                    if (g.up.sqrMagnitude > 0.5f)
                    {
                        // かべにいる（ヤモリ）：体の上を、かべの面の向きに。前は、かべにそった横向き
                        m.up = g.up.normalized;
                        m.fwd = ShakuMath.ProjectOnPlaneSafe(m.fwd, m.up, Vector3.Cross(m.up, Vector3.up)).normalized;
                    }
                    if (sp.kind == MobKind.Skater) m.pos.y = g.center.y;
                    else if (sp.id == "manta") StartManta(m);
                    else if (sp.id == "minomushi") StartBagworm(m);   // 枝から糸でぶらさがる（地面にはおかない）
                    else if (sp.id == "yamane") StartDormouse(m);     // 手ぶくろの口で冬眠（地面にそわせない）
                    else if (sp.kind != MobKind.Flutter && sp.kind != MobKind.Hover) SnapToSurface(m, 2.5f, 6f);
                    if (sp.id == "mukade") StartTrail(m);
                    m.prevPos = m.pos;
                    m.drawPos = m.pos;
                    m.wantFwd = m.fwd;
                    m.prevFwd = m.fwd;
                    if (sp.rideable) MakeCollider(m);
                    m.drawSlot = _mobs.Count + 1;
                    _mobs.Add(m);
                    members.Add(m);
                }
            }
            UpdateColliders();
        }

        void MakeCollider(Mob m)
        {
            Mesh mesh = M(m.sp.body);
            if (mesh == null) return;
            if (_colliderRoot == null)
            {
                _colliderRoot = new GameObject("CreatureColliders").transform;
                _colliderRoot.SetParent(transform, false);
            }
            var go = new GameObject("Mob_" + m.sp.id);
            go.transform.SetParent(_colliderRoot, false);
            go.layer = ShakuConst.CreatureLayer;
            // 乗れるいきものの当たり判定は、体の細かいへこみをうめた形（甲らのみぞなどに、はさまらない）
            go.AddComponent<MeshCollider>().sharedMesh = CoarseCollider.Build(mesh, CoarseCollider.Shape.Relax);
            go.AddComponent<MovingPlatform>();
            m.collider = go.transform;
        }

        static float[] SegmentLengths(List<Vector3> path)
        {
            var seg = new float[path.Count];
            for (int i = 0; i < path.Count; i++) seg[i] = Vector3.Distance(path[i], path[(i + 1) % path.Count]);
            return seg;
        }

        static float PathLength(List<Vector3> path)
        {
            float l = 0f;
            for (int i = 0; i < path.Count; i++) l += Vector3.Distance(path[i], path[(i + 1) % path.Count]);
            return l;
        }

        /// <summary>行列の道（ループ）の上の点。角がとがらないよう、なめらかな曲線（Catmull-Rom）でつなぐ。</summary>
        static Vector3 SplinePoint(List<Vector3> path, float s, float total, out Vector3 dir, float[] seg = null)
        {
            int n = path.Count;
            if (n < 2)
            {
                dir = Vector3.forward;
                return n == 1 ? path[0] : Vector3.zero;
            }
            s = Mathf.Repeat(s, Mathf.Max(total, 0.001f));
            for (int i = 0; i < n; i++)
            {
                Vector3 a = path[i];
                Vector3 b = path[(i + 1) % n];
                float l = seg != null && seg.Length == n ? seg[i] : Vector3.Distance(a, b);
                if (s <= l || i == n - 1)
                {
                    float u = l > 1e-5f ? Mathf.Clamp01(s / l) : 0f;
                    Vector3 p0 = path[(i - 1 + n) % n], p3 = path[(i + 2) % n];
                    Vector3 p = CatmullRom(p0, a, b, p3, u);
                    Vector3 d = CatmullRomTangent(p0, a, b, p3, u);
                    dir = d.sqrMagnitude > 1e-6f ? d.normalized : ((b - a).sqrMagnitude > 1e-6f ? (b - a).normalized : Vector3.forward);
                    return p;
                }
                s -= l;
            }
            dir = Vector3.forward;
            return path[0];
        }

        static Vector3 CatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
        {
            float t2 = t * t, t3 = t2 * t;
            return 0.5f * (2f * p1 + (-p0 + p2) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
        }

        static Vector3 CatmullRomTangent(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
        {
            return 0.5f * ((-p0 + p2) + 2f * (2f * p0 - 5f * p1 + 4f * p2 - p3) * t + 3f * (-p0 + 3f * p1 - 3f * p2 + p3) * t * t);
        }

        /// <summary>
        /// 面にのせる。壁登りをしないいきもの（鳥・カエル・カマキリなど）は、体をほとんどかたむけない。
        /// 小さなでこぼこでは高さをなめらかに合わせ（がたがたしない）、足もとに何もなければ重力で落ちる。
        /// </summary>
        /// <summary>
        /// 天井や物の裏（下を向いた面）にははりつかないいきもの（トカゲ・カメレオン）。坂や物の横は登れるが、
        /// タイヤのアーチの裏のような、さかさまの面には行かない。
        /// </summary>
        static bool NoCeiling(Mob m) => m.bid == "tokage" && m.sp.id != "yamori";   // ヤモリは、かべや天井にもはりつく

        /// <summary>はりつかないいきものが歩ける面の、いちばん急な向き（面の上向きの成分）。</summary>
        const float NoCeilingMinUp = 0.35f;

        bool SnapToSurface(Mob m, float above, float below, bool canFall = false)
        {
            Vector3 up = m.sp.climbs && m.up.sqrMagnitude > 0.5f ? m.up : Vector3.up;
            if (NoCeiling(m) && up.y < NoCeilingMinUp) up = Vector3.up;
            if (Physics.Raycast(m.pos + up * above, -up, out var hit, above + below, ShakuConst.SurfaceMask, QueryTriggerInteraction.Ignore)
                || Physics.Raycast(m.pos + Vector3.up * above, Vector3.down, out hit, above + below, ShakuConst.SurfaceMask, QueryTriggerInteraction.Ignore))
            {
                // 頭の上にキノコのかさなどがあって、そちらに当たった：足もとにくぐれるすき間があれば、上へとびのらず、足もとの面にのる
                float stepUp = 0.25f * Mathf.Max(1f, m.scale) + 0.1f;
                Vector3 hitUp = hit.normal.y > 0f ? up : Vector3.up;
                if (Vector3.Dot(hit.point - m.pos, hitUp) > stepUp)
                {
                    Vector3 low = m.pos + hitUp * stepUp;
                    if (!Physics.CheckSphere(low, 0.03f * Mathf.Max(1f, m.scale), ShakuConst.SurfaceMask, QueryTriggerInteraction.Ignore)
                        && Physics.Raycast(low, -hitUp, out var under, stepUp + below, ShakuConst.SurfaceMask, QueryTriggerInteraction.Ignore))
                        hit = under;
                }
                Vector3 delta = hit.point - m.pos;
                float dn = Vector3.Dot(delta, up);
                if (canFall && m.fallVel > 0f && dn < -0.02f)
                {
                    // 落ちている途中：重力と空気のてい抗で落ちて、面にとどいたら着地
                    m.fallVel = FallSpeed(m.fallVel, _dt, m.scale);
                    float step = m.fallVel * _dt;
                    if (step < -dn)
                    {
                        m.pos -= up * step;
                        return true;
                    }
                    m.crouch = Mathf.Max(m.crouch, Mathf.Clamp(0.3f + m.fallVel * 0.12f, 0.3f, 1f));   // 速く落ちたほど、深くつぶれる
                    m.landSpeed = m.fallVel;
                    m.fallVel = 0f;
                    m.pos = hit.point;
                }
                else if (Mathf.Abs(dn) < 0.08f * Mathf.Max(1f, m.scale) && _dt > 0f && Application.isPlaying)
                    m.pos += (delta - up * dn) + up * (dn * Mathf.Clamp01(_dt * 18f));   // 小さなでこぼこは、なめらかに
                else if (canFall && dn < -0.6f * Mathf.Max(1f, m.scale) && _dt > 0f && Application.isPlaying)
                {
                    // 段の上から足をふみはずした：落ちはじめる
                    m.fallVel = 0.01f;
                    m.pos -= up * 0.01f;
                    return true;
                }
                else m.pos = hit.point;
                m.fallVel = 0f;
                // 面の向きへ、時間に合わせてなめらかに（フレームが長くても短くても同じ速さ）
                // トカゲは、さかさまの面（物の裏）には体を合わせない
                Vector3 n = NoCeiling(m) && hit.normal.y < NoCeilingMinUp ? Vector3.up : hit.normal;
                m.up = m.sp.climbs ? (_dt > 0f ? ShakuPhysics.DampDir(m.up, n, 26f, _dt) : Vector3.Slerp(m.up, n, 0.35f).normalized) : UprightUp(n);
                return true;
            }
            // 下に何も見つからない：地面まで重力で落ちる
            float ground = _area.Height(m.pos.x, m.pos.z);
            if (canFall && _dt > 0f && Application.isPlaying && m.pos.y - ground > 0.05f)
            {
                m.fallVel = FallSpeed(m.fallVel, _dt, m.scale);
                m.pos.y = Mathf.Max(ground, m.pos.y - m.fallVel * _dt);
            }
            else
            {
                m.pos.y = ground;
                m.fallVel = 0f;
            }
            m.up = _dt > 0f ? ShakuPhysics.DampDir(m.up, Vector3.up, 13f, _dt) : Vector3.Slerp(m.up, Vector3.up, 0.2f);
            return false;
        }

        /// <summary>落ちる速さ：重力で速くなり、空気のてい抗（1 次＋2 次）で最高速度がある（小さな虫はゆっくり落ちる）。</summary>
        public static float FallSpeed(float v, float dt) => FallSpeed(v, dt, 1f);

        /// <summary>大きないきものほど、体の重さにくらべて空気のてい抗が小さく、速く落ちる。</summary>
        public static float FallSpeed(float v, float dt, float scale)
        {
            float quad = FallQuadraticDrag / Mathf.Max(0.5f, scale);
            int n = ShakuPhysics.Substeps(dt, out float h);
            for (int i = 0; i < n; i++)
            {
                v += Gravity * h;
                v /= 1f + (FallLinearDrag + quad * Mathf.Abs(v)) * h;
            }
            return v;
        }

        /// <summary>壁登りをしないいきものの「上」：地面の向きに 12 度までしかかたむけない。</summary>
        public static Vector3 UprightUp(Vector3 groundNormal)
        {
            if (groundNormal.y <= 0f) return Vector3.up;
            return Vector3.RotateTowards(Vector3.up, groundNormal.normalized, 12f * Mathf.Deg2Rad, 0f).normalized;
        }

        float GroundOrWater(Vector3 p)
        {
            float h = _area.Height(p.x, p.z);
            return Mathf.Max(h, _area.WaterLevelAt(p.x, p.z));
        }

        bool OnWater(Vector3 p) => _area.WaterLevelAt(p.x, p.z) > _area.Height(p.x, p.z) + 0.05f;

        Vector3 FlowAt(Vector3 p) => WaterFlow(p, _area);

        /// <summary>川の流れ（川辺だけ）。北から南（-Z）へ流れ、よどみではほとんど流れない。</summary>
        public static Vector3 WaterFlow(Vector3 p, AreaLayout area)
        {
            if (area != Areas.River || !RiverLayout.InChannel(p.x, p.z, 0f)) return Vector3.zero;
            const float dz = 0.5f;
            float dcx = (RiverLayout.CenterX(p.z + dz) - RiverLayout.CenterX(p.z - dz)) / (2f * dz);
            Vector3 down = new Vector3(-dcx, 0f, -1f).normalized;
            float pool = ShakuMath.Bump(p.z - RiverLayout.PoolZ, 15f);
            return down * 0.25f * (1f - 0.8f * pool);
        }

        // ------------------------------------------------------------------
        // 毎フレーム
        // ------------------------------------------------------------------
        void Update()
        {
            using var prof = s_Creatures.Auto();   // 処理時間の計測（パフォーマンスの調整用）
            float frame = Time.deltaTime;
            if (frame <= 0f || _mobs.Count == 0) return;
            // 長いフレームは分けて計算する（フレームレートが低くても、いきものの時間がおくれない）
            int steps = Mathf.Clamp(Mathf.CeilToInt(frame / 0.05f - 1e-4f), 1, 3);
            _thinks = ThinksPerFrame;
            float dt = Mathf.Min(frame / steps, 0.05f);
            var worm = InchwormController.Instance;
            Vector3 headPrev = _head;
            _head = worm != null ? worm.HeadPosition : new Vector3(9999f, 0f, 0f);
            if (!ShakuPhysics.IsFinite(_head)) _head = headPrev;   // しゃくとりむしの位置がこわれた一瞬は、前の位置で（安全装置がすぐ直す）
            // 頭の速さ（ワープしたときは数えない）
            _headVel = Time.deltaTime > 1e-5f ? (_head - headPrev) / Time.deltaTime : Vector3.zero;
            if (_headVel.sqrMagnitude > 4f * 4f) _headVel = Vector3.zero;
            Vector3 midPrev = _mid;
            _mid = worm != null ? worm.CenterPosition : new Vector3(9999f, 0f, 0f);
            if (!ShakuPhysics.IsFinite(_mid)) _mid = midPrev;
            _curve = worm != null && worm.enabled ? worm.Curve : null;
            _midVel = Time.deltaTime > 1e-5f ? (_mid - midPrev) / Time.deltaTime : Vector3.zero;
            if (_midVel.sqrMagnitude > 4f * 4f) _midVel = Vector3.zero;
            _wormStanding = worm != null && worm.IsStanding;
            Transform wormPlatform = worm != null ? worm.PlatformUnder : null;
            Camera cam = Camera.main;
            Vector3 camPos = cam != null ? cam.transform.position : Vector3.zero;
            _viewReady = cam != null && Application.isPlaying;
            if (_viewReady)
            {
                // カメラのレンズを上へずらしている（構図）ときは、ずらさない、少し広い画角で見る（足もとのいきものも、動きを止めない）
                if (cam.usePhysicalProperties && cam.lensShift.sqrMagnitude > 1e-6f)
                    GeometryUtility.CalculateFrustumPlanes(Matrix4x4.Perspective(cam.fieldOfView + 16f, cam.aspect, cam.nearClipPlane, cam.farClipPlane) * cam.worldToCameraMatrix, _viewPlanes);
                else
                    GeometryUtility.CalculateFrustumPlanes(cam, _viewPlanes);
            }
            for (int step = 0; step < steps; step++) Simulate(dt, worm, wormPlatform, camPos);
            UpdateColliders();
            Draw(camPos);
        }

        /// <summary>いきものを dt 秒すすめる。</summary>
        void Simulate(float dt, InchwormController worm, Transform wormPlatform, Vector3 camPos)
        {
            _frame++;
            CaptureFrameStart();
            ResolveContacts();
            UpdateFireflySync(dt);
            for (int i = 0; i < _mobs.Count; i++)
            {
                var m = _mobs[i];
                // しゃくとりむしから遠いもの・じっとしているものは、何フレームかに 1 回、まとめた時間で動かす
                // （描く位置は毎フレームなめらかに追いつかせる）
                m.pendingDt += dt;
                int interval = UpdateInterval(m);
                if (interval > 1 && (i + _frame) % interval != 0)
                {
                    m.drawPos = ShakuPhysics.Damp(m.drawPos, m.pos, 40f, dt);
                    continue;
                }
                float sdt = Mathf.Min(m.pendingDt, 0.3f);
                m.pendingDt = 0f;
                bool far = interval > 1;
                _dt = sdt;
                m.anim += sdt;
                bool near = (m.pos - _head).sqrMagnitude < 45f * 45f;
                m.carryingWorm = wormPlatform != null && m.collider == wormPlatform;
                switch (m.sp.kind)
                {
                    case MobKind.Marcher:
                        if (m.group.path.Count > 1) UpdateMarcher(m, sdt, near);
                        else UpdateCrawler(m, sdt, near, i);
                        break;
                    case MobKind.Crawler: UpdateCrawler(m, sdt, near, i); break;
                    case MobKind.Flutter: UpdateFlutter(m, sdt); break;
                    case MobKind.Hopper: UpdateHopper(m, sdt, near, i); break;
                    case MobKind.Bird: UpdateBird(m, sdt); break;
                    case MobKind.Skater: UpdateSkater(m, sdt); break;
                    case MobKind.Hover: UpdateHover(m, sdt); break;
                    case MobKind.Pouncer: UpdatePouncer(m, sdt, near, i); break;
                    case MobKind.Stalker: UpdateStalker(m, sdt, near, i); break;
                }
                if (!m.airborne && m.skidVel.sqrMagnitude > 1e-8f) UpdateSkid(m, sdt);
                // 歩きまわる小さないきものは、しゃくとりむしの体にぶつかると、体が入ってきた分だけ押される
                if (!m.airborne && !m.sp.rideable && m.curled <= 0f && m.group.path.Count <= 1 && m.sp.id != "minomushi" && m.sp.id != "yamane"
                    && (m.sp.kind == MobKind.Crawler || m.sp.kind == MobKind.Marcher || m.sp.kind == MobKind.Pouncer))
                {
                    Vector3 o = WormOverlap(m, m.pos);
                    if (o.sqrMagnitude > 1e-8f)
                    {
                        if (m.flinch < 0.3f && o.sqrMagnitude > 1e-6f) m.flinch = 1f;   // 押されると、びくっとする
                        Vector3 next = m.pos + o;
                        if ((!_area.IsUnderwater(next) || m.sp.aquatic) && _area.InPlayArea(next))
                        {
                            m.pos = next;
                            SnapToSurface(m, 0.5f, 1.5f, true);
                        }
                    }
                }
                // 数の安全：計算がこわれたら、すみかへ戻す
                if (!ShakuPhysics.IsFinite(m.vel)) m.vel = Vector3.zero;
                if (!ShakuPhysics.IsFinite(m.pos)) { m.pos = m.home; m.airborne = false; m.fallVel = 0f; m.rollVel = m.skidVel = Vector3.zero; }
                if (m.joy > 0f) m.joy = Mathf.Max(0f, m.joy - sdt * 0.8f);
                if (m.launchAt < 0f) m.crouch = Mathf.MoveTowards(m.crouch, 0f, sdt * 3f);
                // となりがおどろくと、少しおくれて自分もおどろく
                if (m.chainAt >= 0f && m.anim >= m.chainAt)
                {
                    m.chainAt = -1f;
                    DisturbOne(m);
                }
                // 乗せていたしゃくとりむしが落ちると、立ち止まってそちらを見る
                if (m.wasCarryingWorm && !m.carryingWorm && worm != null && worm.IsFalling)
                {
                    m.pauseUntil = m.anim + 1.2f;
                    Vector3 toW = Vector3.ProjectOnPlane(_head - m.pos, m.up);
                    m.glanceTarget = Mathf.Clamp(Vector3.SignedAngle(m.fwd, toW, m.up), -40f, 40f);
                }
                m.wasCarryingWorm = m.carryingWorm;
                m.wobble = Mathf.MoveTowards(m.wobble, 0f, sdt * 1.5f);
                m.rock = Mathf.MoveTowards(m.rock, 0f, sdt * 0.8f);
                m.flinch = Mathf.MoveTowards(m.flinch, 0f, sdt * 3f);
                UpdateAct(m, sdt);
                UpdateMotion2(m, sdt);
                // 近くのスズメはときどきさえずり、カエルはけろけろ鳴く（音の大きさは、聞こえる位置＝カメラからの距離）
                float d2 = (m.pos - camPos).sqrMagnitude;
                if (near && Application.isPlaying && d2 < 25f * 25f)
                {
                    float vol = Mathf.Clamp01(1f - Mathf.Sqrt(d2) / 25f);
                    if (m.sp.id == "tsubame" && R(0f, 1f) < sdt * 0.05f) AudioManager.Instance?.Swallow(0.4f * vol);   // ツバメは、飛びながらもさえずる
                    else if (m.sp.id == "shimaenaga" && R(0f, 1f) < sdt * 0.07f)
                    {
                        AreaSounds.Instance?.PlayAt("shimaenaga", m.pos, 0.3f + 0.5f * vol);   // 「ジュリリ」
                        m.callUntil = m.anim + 0.9f;
                    }
                    else if (m.sp.id == "robin" && R(0f, 1f) < sdt * 0.05f)
                    {
                        AreaSounds.Instance?.PlayAt("robin", m.pos, 0.3f + 0.5f * vol);   // すんだ声のさえずり
                        m.callUntil = m.anim + 1.5f;
                    }
                    else if (m.bid == "sparrow" && m.sp.id != "robin" && !m.airborne && R(0f, 1f) < sdt * 0.06f) AudioManager.Instance?.Chirp(0.35f * vol);
                    else if (m.sp.id == "nezumi" && R(0f, 1f) < sdt * (m.speedMul > 1.3f ? 0.6f : 0.03f)) AudioManager.Instance?.Squeak(0.35f * vol);   // おどろくと「チュッ」
                    else if (m.bid == "frog" && !m.airborne && R(0f, 1f) < sdt * 0.04f)
                    {
                        AudioManager.Instance?.Croak(0.4f * vol);
                        InchwormController.Instance?.HearSound(m.pos, vol);   // しゃくとりむしが、声の方を見る
                        m.callUntil = m.anim + 0.6f;   // 鳴くときは、のどを大きくふくらませる
                    }
                    else if (m.sp.id == "nakiusagi" && !m.airborne && R(0f, 1f) < sdt * 0.05f)
                    {
                        AudioManager.Instance?.Pika(0.45f * vol);
                        m.callUntil = m.anim + 0.5f;   // 「ピチッ」と鳴くときは、口をあけて体をふくらませる
                    }
                    else if (m.sp.id == "higurashi" && m.curSpeed < 0.02f && m.anim > m.callUntil + 6f && R(0f, 1f) < sdt * 0.05f)
                    {
                        AudioManager.Instance?.Higurashi(0.5f * vol);
                        m.callUntil = m.anim + 3.2f;   // 「カナカナカナ…」と鳴くあいだ、おなかをふるわせる
                    }
                    else if (IsCricket(m)) UpdateCricketSong(m, sdt, vol);
                }

                // 位置や速さがこわれた数（NaN など）になったら、前の場所（なければ、すみか）へもどす
                if (!ShakuPhysics.IsFinite(m.pos) || !ShakuPhysics.IsFinite(m.vel) || !ShakuPhysics.IsFinite(m.fwd) || !ShakuPhysics.IsFinite(m.up)) RecoverMob(m);
                // 回る速さ（脚の動きと、飛ぶもののかたむきに使う）
                // （坂で体が前後にかたむいた分は数えない：面に沿った向きの変化だけ）
                float yaw = Vector3.SignedAngle(Vector3.ProjectOnPlane(m.prevFwd, m.up), Vector3.ProjectOnPlane(m.fwd, m.up), m.up);
                m.turnRate = Mathf.Lerp(m.turnRate, yaw / sdt, 1f - Mathf.Exp(-8f * sdt));
                m.prevFwd = m.fwd;
                // 脚：進んだ距離と、その場で回った分だけ、歩く位相を進める
                Vector3 moved = m.pos - m.prevPos;
                moved -= m.up * Vector3.Dot(moved, m.up);
                float dist = moved.magnitude;
                m.moveSpeed = Mathf.Lerp(m.moveSpeed, dist / sdt, 1f - Mathf.Exp(-10f * sdt));
                // 脚のリズムは体の大きさに合わせる（大きいほど、ゆったり）
                if (!m.airborne && m.sp.kind != MobKind.Skater)
                    m.gait += (dist + Mathf.Abs(yaw) * Mathf.Deg2Rad * 0.12f * m.scale) / Mathf.Max(0.02f, m.sp.stride * m.scale) * Mathf.PI;
                // 止まったあとも、少しのあいだ脚をそろえる
                bool movingNow = m.moveSpeed > 0.03f;
                if (m.wasMoving && !movingNow && !m.airborne)
                {
                    m.settleUntil = m.anim + 0.3f;
                    m.nodVel += 5f;   // 止まると、少しつんのめる
                }
                ShakuPhysics.SpringExact(ref m.nod, ref m.nodVel, 0f, 11f, 0.3f, sdt);
                m.wasMoving = movingNow;
                if (m.anim < m.settleUntil) m.gait += sdt * 8f;
                // 加速度（加速すると前へ、ブレーキで後ろへ、体がかたむく）
                m.accel = Mathf.Lerp(m.accel, (m.curSpeed - m.prevCurSpeed) / sdt, 1f - Mathf.Exp(-6f * sdt));
                m.prevCurSpeed = m.curSpeed;
                m.prevPos = m.pos;
                UpdateGlance(m, sdt);
                UpdateBend(m, sdt);
                UpdateTilt(m, sdt);
                m.drawPos = far ? ShakuPhysics.Damp(m.drawPos, m.pos, 40f, sdt) : m.pos;
                if (m.trail != null) RecordTrail(m);

                if (Active && !IsDiscovered(m.sp.id) && Visible(m))
                {
                    Vector3 c = m.pos + m.up * (0.3f * m.scale);
                    if ((_head - c).sqrMagnitude < m.sp.discoverRadius * m.sp.discoverRadius) Discover(m.sp, m.pos);
                }
                else if (Active) UpdateFriendly(m, worm, sdt);   // もう一度会った（あいさつ・観察・大きさ）
            }
        }

        void UpdateColliders()
        {
            bool any = false;
            foreach (var m in _mobs)
            {
                if (m.collider == null) continue;
                Vector3 f = ShakuMath.ProjectOnPlaneSafe(m.fwd, m.up, Vector3.forward);
                m.collider.SetPositionAndRotation(m.pos, Quaternion.LookRotation(-f, m.up));
                m.collider.localScale = Vector3.one * m.scale;
                any = true;
            }
            if (any) Physics.SyncTransforms();
        }

        public void Discover(SpeciesDef sp) => Discover(sp, Vector3.zero);

        void Discover(SpeciesDef sp, Vector3 where)
        {
            if (IsDiscovered(sp.id)) return;
            SaveSystem.Data.creatures.Add(sp.id);
            // はじめて会ったときは、なかよしは上がらない（つぎに会ったときから）。大きさは、いまはかる
            Friends.Note(sp.id).friendAt = SaveSystem.Data.playTime;
            SaveSystem.Save();
            foreach (var m in _mobs)
            {
                if (m.sp != sp) continue;
                m.joy = 1f;
                m.friendNext = m.anim + GreetInterval;
                // 見つけられたいきものは、しゃくとりむしの方を向いて、少し止まる
                Vector3 toW = Vector3.ProjectOnPlane(_head - m.pos, m.up);
                if (toW.sqrMagnitude < 16f && toW.sqrMagnitude > 1e-4f && !m.airborne)
                {
                    m.wantFwd = toW.normalized;
                    m.pauseUntil = m.anim + 0.8f;
                }
            }
            Discovered?.Invoke(sp);
            DiscoveredAt?.Invoke(sp, where);
        }

        /// <summary>
        /// 大きな音（しゃくとりむしが落ちた・水しぶき）：近くのいきものがおどろく。
        /// 鳥は飛び立ち、バッタやカエルは跳び、チョウは舞い上がり、だんごむしは丸まり、かたつむりはひっこむ。
        /// </summary>
        public void Disturb(Vector3 p, float radius)
        {
            // 格子で、音のとどく範囲だけを見る
            int n = Gather(p, radius * 1.5f + 3f, _gDisturb);
            for (int k = 0; k < n; k++)
            {
                var m = _mobs[_gDisturb[k]];
                if (m.carryingWorm) continue;
                // 水辺のいきもの（カエル・カニ・カワニナ・アメンボ）は、物音により強くおどろく
                bool waterside = m.bid == "frog" || m.bid == "crab" || m.bid == "riversnail" || m.bid == "sanshouuo" || m.bid == "yadokari" || m.sp.kind == MobKind.Skater;
                float r = radius * (waterside ? 1.5f : 1f);
                if ((m.pos - p).sqrMagnitude > r * r) continue;
                DisturbOne(m);
                // となりの仲間も、少しおくれておどろく
                int c = Gather(m.pos, 1.5f + 3f, _gChain);
                for (int j = 0; j < c; j++)
                {
                    var o = _mobs[_gChain[j]];
                    if (o != m && o.chainAt < 0f && !o.carryingWorm && (o.pos - p).sqrMagnitude > r * r && (o.pos - m.pos).sqrMagnitude < 1.5f * 1.5f)
                        o.chainAt = o.anim + R(0.2f, 0.4f);
                }
            }
        }

        /// <summary>
        /// しゃくとりむしが移動して着いた（画面が暗いあいだ）：体（尾 tail から頭 head まで）から clear より近くにいる、
        /// 地面を歩くいきものを、同じ面の少しはなれた所へずらす。いきものの上に着くと、着いたとたんに横へよけて、
        /// 見せたい景色から横を向いてしまう（切り株の上のハエトリグモ）。体の上へ跳ぼうとかがんでいたものは、跳ぶのをやめる。
        /// 行列のアリ・飛んでいるもの・水の上のもの・乗れるいきもの・壁にいるものは、そのまま。
        /// </summary>
        public void MakeRoom(Vector3 tail, Vector3 head, float clear)
        {
            Vector3 seg = head - tail;
            foreach (var m in _mobs)
            {
                var kind = m.sp.kind;
                bool jumper = kind == MobKind.Hopper || kind == MobKind.Pouncer;
                if (jumper && m.launchAt >= 0f && (m.launchTo - ClosestOnSegment(m.launchTo, tail, seg)).sqrMagnitude < clear * clear) m.launchAt = -1f;
                // 跳んでいる最中のものは、着く所で考える（着く所が体のそばなら、横へ着地させる。画面が明るくなったとたんに、体の上に下りてこない）
                bool leaping = jumper && m.airborne;
                if ((m.airborne && !leaping) || m.carryingWorm || m.sp.rideable || (!leaping && m.up.y < 0.5f)) continue;
                if (kind != MobKind.Crawler && kind != MobKind.Pouncer && kind != MobKind.Hopper && kind != MobKind.Bird && kind != MobKind.Stalker) continue;
                Vector3 at = leaping ? m.to : m.pos;
                Vector3 near = ClosestOnSegment(at, tail, seg);
                if ((at - near).sqrMagnitude >= clear * clear) continue;
                Vector3 away = Vector3.ProjectOnPlane(at - near, Vector3.up);
                if (away.sqrMagnitude < 1e-6f) away = Vector3.Cross(Vector3.up, seg);
                if (away.sqrMagnitude < 1e-6f) away = Vector3.right;
                away.Normalize();
                // まっすぐはなれる向きから、左右へ順に（0, -45, 45, -90, 90, ... 度）
                for (int k = 0; k < 8; k++)
                {
                    Vector3 dir = Quaternion.AngleAxis((k + 1) / 2 * 45f * (k % 2 == 0 ? 1f : -1f), Vector3.up) * away;
                    Vector3 spot = near + dir * (clear + 0.1f);
                    if (!Physics.Raycast(new Vector3(spot.x, at.y + 1f, spot.z), Vector3.down, out var hit, 2f, ShakuConst.SurfaceMask, QueryTriggerInteraction.Ignore)
                        || hit.normal.y < 0.5f || Mathf.Abs(hit.point.y - at.y) > 0.4f || _area.IsUnderwater(hit.point)
                        || (hit.point - ClosestOnSegment(hit.point, tail, seg)).sqrMagnitude < clear * clear) continue;
                    m.pos = m.prevPos = m.drawPos = m.startPos = hit.point;
                    m.airborne = false;
                    m.fallVel = 0f;
                    m.up = hit.normal;
                    m.vel = m.skidVel = Vector3.zero;
                    m.curSpeed = 0f;
                    break;
                }
            }
        }

        static Vector3 ClosestOnSegment(Vector3 p, Vector3 a, Vector3 ab)
        {
            float t = ab.sqrMagnitude > 1e-8f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
            return a + ab * t;
        }

        /// <summary>1 匹がおどろく（種ごとの反応）。</summary>
        void DisturbOne(Mob m)
        {
            switch (m.sp.kind)
            {
                case MobKind.Bird:
                    if (!m.airborne && m.launchAt < 0f) m.launchAt = m.anim + R(0.05f, 0.3f);
                    break;
                case MobKind.Hopper:
                    if (!m.airborne) m.timer = Mathf.Min(m.timer, R(0f, 0.3f));
                    break;
                case MobKind.Flutter:
                    if (m.resting) TakeWing(m);
                    break;
                case MobKind.Skater:
                    m.timer = 0f;
                    break;
                case MobKind.Marcher:
                    m.hurryUntil = m.anim + 3f;   // アリは、あわてて急ぐ
                    break;
                default:
                    if (m.bid == "pillbug") m.curled = Mathf.Max(m.curled, 3f);
                    else if (m.bid == "snail" || m.bid == "riversnail" || m.bid == "yadokari")
                    {
                        // 殻にひっこんだら、その場で止まる（画面の外で動きを間引いているいきものも、すぐに）
                        if (m.retreat <= 0f) m.flinch = 1f;
                        m.retreat = Mathf.Max(m.retreat, 2.5f);
                        m.curSpeed = 0f;
                    }
                    else if (m.bid == "ladybug") m.deadUntil = m.anim + 3f;   // てんとうむしは死んだふり
                    else if (m.bid == "tanuki" && m.anim >= m.deadUntil && m.anim > m.hopNext) StartPlayDead(m);   // タヌキも、大きな音で死んだふり
                    else if (m.sp.id == "shiomaneki" && !m.digDown)
                    {
                        // シオマネキ：巣穴にさっともぐる
                        m.digDown = true;
                        m.digNext = m.anim + R(4f, 7f);
                    }
                    else if (m.bid == "kamemushi")
                    {
                        // カメムシ：くさいにおいを出して（しばらくは出さない）、さっとはなれる
                        if (m.anim > m.hopNext)
                        {
                            m.hopNext = m.anim + 6f;
                            Stank?.Invoke(m.pos + m.up * (0.2f * m.scale));
                            StartAct(m, ActAlarm, 0.8f, true);   // においを出すときは、おしりを上げる
                        }
                        m.speedMul = 1.6f;
                        m.timer = R(1f, 1.6f);
                        m.wantFwd = Quaternion.AngleAxis(R(120f, 240f), m.up) * m.fwd;
                    }
                    else if (m.bid == "sanshouuo")
                    {
                        // サンショウウオ：その場で、じっとかたまる
                        m.pauseUntil = m.anim + R(1.5f, 2.5f);
                        m.curSpeed = 0f;
                    }
                    else if (m.bid == "tokage")
                    {
                        // トカゲ：さっと走って逃げる
                        m.speedMul = 1.5f;
                        m.timer = R(0.5f, 0.9f);
                        m.wantFwd = Quaternion.AngleAxis(R(120f, 240f), m.up) * m.fwd;
                    }
                    else
                    {
                        m.pauseUntil = m.anim + R(0.5f, 1f);
                        if (m.bid == "kamikiri") StartAct(m, ActAlarm, 0.7f, true);   // カミキリは、頭を上下にふってキイキイ鳴く
                    }
                    break;
            }
        }

        // ------------------------------------------------------------------
        // 共通の動き
        // ------------------------------------------------------------------
        /// <summary>近くのしゃくとりむしをよける向き（ぶつからないように少しそれる）。</summary>
        static Vector3 Avoid(Mob m, Vector3 head, float radius)
        {
            Vector3 away = m.pos - head;
            away -= m.up * Vector3.Dot(away, m.up);
            float d = away.magnitude;
            if (d > radius || d < 1e-4f) return Vector3.zero;
            return away / d * (1f - d / radius);
        }

        /// <summary>
        /// しゃくとりむしの体（体にそった線）に重なっていたら、重なった分だけ押し出す量（いきものの立つ面にそった向き）。
        /// 小さな物と同じく、いっきにはじかず、体が入ってきた分だけずらす。体がアーチになって上にある所では押さない。
        /// </summary>
        Vector3 WormOverlap(Mob m, Vector3 at)
        {
            if (_curve == null || _curve.Count < 2 || (at - _mid).sqrMagnitude > 2.5f * 2.5f) return Vector3.zero;
            float r = ShakuConst.BodyRadius * 1.2f + 0.09f * m.scale;
            Vector3 push = Vector3.zero;
            var pts = _curve.pos;
            int n = _curve.Count;
            int stride = Mathf.Max(1, n / 12);
            for (int i = 0; i < n - 1; i += stride)
            {
                Vector3 a = pts[i], b = pts[Mathf.Min(i + stride, n - 1)];
                Vector3 ab = b - a;
                float t = ab.sqrMagnitude > 1e-8f ? Mathf.Clamp01(Vector3.Dot(at - a, ab) / ab.sqrMagnitude) : 0f;
                Vector3 d = at - (a + ab * t);
                float h = Vector3.Dot(d, m.up);
                if (Mathf.Abs(h) > r + 0.08f) continue;
                d -= m.up * h;
                float l = d.magnitude;
                if (l >= r) continue;
                Vector3 dirOut = l > 1e-4f ? d / l : Vector3.Cross(m.up, ab).normalized;
                push += dirOut * (r - l);
            }
            return Vector3.ClampMagnitude(push, r);
        }

        /// <summary>同じ群れの仲間とぶつからないように、はなれる向き。</summary>
        Vector3 Separation(Mob m)
        {
            if (!_groups.TryGetValue(m.group, out var list) || list.Count < 2) return Vector3.zero;
            Vector3 push = Vector3.zero;
            float reach = BodyReach(m);
            float r = Mathf.Max(0.35f * m.scale + 0.12f, reach >= SpacedReach ? reach * 1.8f : 0f);   // 大きめのいきものは、体の長さくらい、はなれている
            foreach (var o in list)
            {
                if (o == m || o.airborne) continue;
                Vector3 d = m.pos - o.startPos;   // 相手は、フレームのはじめの位置（どの順に動かしても同じ）
                d -= m.up * Vector3.Dot(d, m.up);
                float l = d.magnitude;
                if (l < r && l > 1e-4f) push += d / l * (1f - l / r) * MassShare(o, m);
            }
            return push;
        }

        /// <summary>前を横切る仲間がいるか。</summary>
        bool Crossing(Mob m)
        {
            if (!_groups.TryGetValue(m.group, out var list) || list.Count < 2) return false;
            float r = 0.5f * m.scale + 0.1f;
            foreach (var o in list)
            {
                if (o == m || o.airborne || o.moveSpeed < 0.05f) continue;
                Vector3 d = Vector3.ProjectOnPlane(o.startPos - m.pos, m.up);
                float l = d.magnitude;
                if (l > r || l < 1e-4f) continue;
                if (Vector3.Dot(d / l, m.fwd) > 0.6f && Mathf.Abs(Vector3.Dot(o.fwd, m.fwd)) < 0.6f) return true;
            }
            return false;
        }

        /// <summary>大きないきものが、ほかの種類のいきものともぶつからないようにはなれる向き。</summary>
        Vector3 BigSeparation(Mob m)
        {
            Vector3 push = Vector3.zero;
            float r = 0.7f * m.scale;
            // 格子で近くだけを見る
            int n = Gather(m.pos, r + 0.5f, _gSep);
            for (int k = 0; k < n; k++)
            {
                var o = _mobs[_gSep[k]];
                if (o == m || o.airborne || o.group == m.group) continue;
                Vector3 d = Vector3.ProjectOnPlane(m.pos - o.startPos, m.up);
                float l = d.magnitude;
                if (l < r && l > 1e-4f) push += d / l * (1f - l / r) * MassShare(o, m);
            }
            return push;
        }

        /// <summary>向きをなめらかに変える（回る速さに上限がある）。</summary>
        static void Steer(Mob m, Vector3 want, float dt, float maxDegPerSec)
        {
            want = Vector3.ProjectOnPlane(want, m.up);
            if (want.sqrMagnitude < 1e-6f) return;
            float ang = Vector3.SignedAngle(m.fwd, want, m.up);
            float step = Mathf.Clamp(ang, -maxDegPerSec * dt, maxDegPerSec * dt);
            m.fwd = (Quaternion.AngleAxis(step, m.up) * m.fwd).normalized;
        }

        /// <summary>
        /// 前は安全か：遊べる範囲の中で、水の中ではない。壁登りをしない種類は、急な壁や高い段・がけの先へは行かない。
        /// </summary>
        bool SafeAhead(Mob m, Vector3 dir, float dist)
        {
            Vector3 p = m.pos + dir * dist;
            if (!_area.InPlayArea(p)) return false;
            if (m.sp.aquatic) return OnWater(p);   // 潮だまりのヒトデ・ウニは、水の中だけを歩く
            if (_area.IsUnderwater(new Vector3(p.x, _area.Height(p.x, p.z), p.z)) && !OnLandAbove(p)) return false;
            float s = Mathf.Max(1f, m.scale);
            if (NoCeiling(m))
            {
                // トカゲ：前の足場が、さかさまの面や、とびおりるほど下なら、行かない
                if (!Physics.Raycast(p + Vector3.up * (1.5f * s), Vector3.down, out var gr, 4f * s, ShakuConst.SurfaceMask, QueryTriggerInteraction.Ignore))
                    return false;
                return gr.normal.y > NoCeilingMinUp && gr.point.y > m.pos.y - 1.2f * s;
            }
            if (m.sp.climbs) return true;
            if (Physics.Raycast(m.pos + m.up * (0.15f * s), dir, out var wall, dist, ShakuConst.SurfaceMask, QueryTriggerInteraction.Ignore)
                && wall.normal.y < 0.5f) return false;
            if (!Physics.Raycast(p + Vector3.up * (1f * s), Vector3.down, out var g, 2.5f * s, ShakuConst.SurfaceMask, QueryTriggerInteraction.Ignore))
                return false;
            return g.normal.y > 0.55f && Mathf.Abs(g.point.y - m.pos.y) < 0.6f * s;
        }

        /// <summary>水の上に物（石・葉）があって、その上なら歩ける。</summary>
        bool OnLandAbove(Vector3 p)
        {
            float wl = _area.WaterLevelAt(p.x, p.z);
            return Physics.Raycast(new Vector3(p.x, wl + 3f, p.z), Vector3.down, out var hit, 3f, ShakuConst.SurfaceMask, QueryTriggerInteraction.Ignore)
                   && hit.point.y > wl + 0.02f;
        }

        /// <summary>
        /// 地面を歩くいきものの共通の動き。向きはなめらかに回り、速さは加速・減速し、前が危なければ向きを変え、
        /// 仲間やしゃくとりむしとぶつからない。大きないきものは、すぐ前のしゃくとりむしを待ってあげる。
        /// しゃくとりむしを乗せているときは、ゆっくり静かに動く。
        /// </summary>
        void Walk(Mob m, float dt, float wantSpeed, float turnDegPerSec, float accel, bool near, int index, bool curious = true)
        {
            if (m.carryingWorm)
            {
                wantSpeed *= 0.6f;
                turnDegPerSec *= 0.5f;
                accel *= 0.5f;
            }
            if (m.anim < m.pauseUntil) wantSpeed = 0f;
            Vector3 toWorm = _head - m.pos;
            toWorm -= m.up * Vector3.Dot(toWorm, m.up);
            float dw = toWorm.magnitude;
            if (m.sp.rideable && !m.carryingWorm && dw < 1.1f * m.scale && dw > 1e-3f && Vector3.Dot(toWorm / dw, m.fwd) > 0.4f)
                wantSpeed = 0f;   // すぐ前にいるので、ふまないように待つ
            // 背伸びしたしゃくとりむしが近くにいると、気になってそちらを向く
            if (curious && _wormStanding && dw < 2.5f && dw > 0.2f && !m.carryingWorm)
            {
                m.wantFwd = toWorm / dw;
                wantSpeed = 0f;
            }
            Vector3 want = m.wantFwd + Avoid(m, _head, 0.9f * Mathf.Max(1f, m.scale)) * 2f + Separation(m);
            if (m.sp.rideable) want += BigSeparation(m);   // 大きないきものは、ほかのいきものにもぶつからない
            Vector3 move = m.sp.sideways ? Vector3.Cross(m.up, m.fwd) * m.sideSign : m.fwd;
            // 上り坂ではゆっくり、下り坂では少しはやく
            float slope = Vector3.Dot(move, Vector3.up);
            // （同じ力なら、重力の坂の成分 g sinθ にさからう分だけ、上りはゆっくり）
            wantSpeed *= slope > 0f ? 1f / (1f + 0.8f * Mathf.Clamp01(slope)) : 1f + 0.15f * Mathf.Clamp01(-slope);
            // 大きく曲がるときは速さを落とし、止まっているときは向きを変えてから歩きだす
            float turnNeed = Vector3.Angle(m.fwd, Vector3.ProjectOnPlane(want, m.up));
            if (!m.sp.sideways)
            {
                wantSpeed *= Mathf.Lerp(1f, 0.35f, Mathf.Clamp01(turnNeed / 120f));
                if (m.curSpeed < 0.05f && turnNeed > 50f) wantSpeed = 0f;
            }
            // しゃくとりむしがすぐ後ろにいると、少し急ぐ
            if (!m.sp.rideable && dw < 0.8f && dw > 1e-3f && Vector3.Dot(toWorm / dw, m.fwd) < -0.3f) wantSpeed *= 1.4f;
            // 前を横切る仲間がいたら、ゆずる
            if (Crossing(m)) wantSpeed *= 0.3f;
            // 強い風のときは、小さないきものは止まってしがみつく
            if (ClingsInWind(m) && Wind.Gust(Time.time) > 0.85f) wantSpeed *= 0.2f;
            // 前の安全確認（0.3 秒ごと）。危なければ、大きく向きを変える
            if (m.anim > m.probeNext && wantSpeed > 0f)
            {
                m.probeNext = m.anim + 0.3f;
                if (!SafeAhead(m, move, 0.45f * Mathf.Max(1f, m.scale) + 0.25f))
                {
                    if (m.sp.sideways) m.sideSign = -m.sideSign;
                    else m.wantFwd = Quaternion.AngleAxis(R(110f, 160f) * Sign(), m.up) * m.fwd;
                    want = m.wantFwd;
                    m.curSpeed *= 0.3f;
                    // 何度も行き止まりになるときは、少し止まって後ろへ向きを変える
                    if (++m.blockCount >= 3)
                    {
                        m.blockCount = 0;
                        m.wantFwd = -m.fwd;
                        m.pauseUntil = m.anim + 0.5f;
                    }
                }
                else m.blockCount = 0;
            }
            // 足場から落ちている間は、歩けない（向きも速さも、そのままの勢いで落ちる）
            if (m.fallVel <= 0f)
            {
                Steer(m, want, dt, turnDegPerSec);
                m.curSpeed = Mathf.MoveTowards(m.curSpeed, wantSpeed, accel * dt);
            }
            move = m.sp.sideways ? Vector3.Cross(m.up, m.fwd) * m.sideSign : m.fwd;
            Vector3 before = m.pos;
            m.pos += move * (m.curSpeed * dt);
            // トカゲ（壁にはりつかない）：高い段（砂場のわくなど）のかべに走りこむと、足もとを合わせる線が物の中から出て、
            // 物の中に入ってしまう。入るところだったら、もとの場所にもどって、向きを変える
            if (NoCeiling(m) && m.curSpeed > 0.01f && !WorldGenerator.InsideSolid(before + m.up * 0.12f) && WorldGenerator.InsideSolid(m.pos + m.up * 0.12f))
            {
                m.pos = before;
                m.curSpeed = 0f;
                m.wantFwd = Quaternion.AngleAxis(R(100f, 160f) * Sign(), m.up) * m.fwd;
            }
            float above = m.bid == "beetle" || m.bid == "kuwagata" ? 1.4f : 0.8f * Mathf.Max(1f, m.scale);   // カブトムシ・クワガタは小さな物をのりこえる
            if (near || (index + _frame) % 4 == 0 || m.fallVel > 0f) SnapToSurface(m, above, 2.5f, true);
            m.fwd = ShakuMath.ProjectOnPlaneSafe(m.fwd, m.up, m.fwd).normalized;
        }

        /// <summary>止まっているときは、ときどき左右を見る（体を少しひねる）。</summary>
        void UpdateGlance(Mob m, float dt)
        {
            bool still = m.moveSpeed < 0.02f && !m.airborne && m.sp.kind != MobKind.Hover && m.sp.kind != MobKind.Flutter && m.sp.kind != MobKind.Skater;
            if (!still || m.curled > 0f || m.retreat > 0f) m.glanceTarget = 0f;
            else if (m.anim > m.glanceNext)
            {
                bool bird = m.sp.kind == MobKind.Bird;
                // 鳥は、せわしなくきょろきょろ
                m.glanceNext = m.anim + (bird ? R(0.4f, 1.2f) : R(1.5f, 4f));
                m.glanceTarget = R(0f, 1f) < 0.3f ? 0f : R(-25f, 25f);
                // しゃくとりむしを乗せていると、ときどきふり返って見る
                if (m.carryingWorm && R(0f, 1f) < 0.5f)
                {
                    Vector3 toW = Vector3.ProjectOnPlane(_head - m.pos, m.up);
                    if (toW.sqrMagnitude > 1e-4f) m.glanceTarget = Mathf.Clamp(Vector3.SignedAngle(m.fwd, toW, m.up), -35f, 35f);
                }
            }
            m.glance = Mathf.MoveTowards(m.glance, m.glanceTarget, dt * (m.sp.kind == MobKind.Bird ? 240f : 90f));
        }

        // ------------------------------------------------------------------
        // ひとりでする動き（止まっているときに、ときどき）
        // ------------------------------------------------------------------
        const int ActGroom = 1;     // 手入れ（前脚で顔や触角・鳥の羽づくろい・バッタが後ろ足で体をかく・カニが口もとをつつく）
        const int ActStretch = 2;   // のび（かたつむりの首・カエルの背中・鳥の片方の羽）
        const int ActLook = 3;      // 首をかしげて地面を見る（鳥）
        const int ActShake = 4;     // 体をゆする（スズメの砂あび・カブトムシの脚のふみかえ・フラミンゴは羽を広げて見せる）
        const int ActSpecial = 5;   // 種ごとの動き（PickAct の説明）
        const int ActAlarm = 6;     // おどろいたときの動き（カミキリのキイキイ・カメムシのにおい）

        /// <summary>
        /// 止まっているいきものは、ときどき、ひとりでする動き（手入れ・のび・ぶるっ など）をする。
        /// 次に考えるまでの間は一匹ずつばらばらで、しゃくとりむしが近づいたり、動きだしたりしたら、すぐにやめる。
        /// 見た目だけの動きなので、いる場所は変えない（ハトがその場でくるりと回るのだけは、向きが変わる）。
        /// </summary>
        void UpdateAct(Mob m, float dt)
        {
            // アメンボは水の上でいつもすべっているので、動いていてもする
            bool still = m.sp.kind == MobKind.Skater
                || (!m.airborne && m.moveSpeed < 0.03f && m.curled <= 0f && m.retreat <= 0f && m.dig < 0.05f && m.launchAt < 0f
                    && m.anim >= m.deadUntil && m.fallVel <= 0f && !m.carryingWorm);
            float dw2 = (_head - m.pos).sqrMagnitude;
            if (m.act != 0)
            {
                m.actT += dt;
                // カエルの「跳ぶかまえ」は、しゃくとりむしを見ながらするので、近くてもやめない
                bool near = dw2 < 1.5f * 1.5f && !(m.bid == "frog" && m.act == ActSpecial);
                if (m.actT >= m.actDur || (!m.actHold && (!still || near))) m.act = 0;
                else if (m.act == ActSpecial && m.bid == "hato") m.fwd = Quaternion.AngleAxis(360f * dt / m.actDur, m.up) * m.fwd;   // その場でくるりと回る
                return;
            }
            if (!still || m.anim < m.actNext) return;
            if (m.actNext <= 0f)
            {
                m.actNext = m.anim + Ra(1f, 8f);   // はじめは、一匹ずつばらばらの時刻から
                return;
            }
            m.actNext = m.anim + Ra(3f, 9f);
            if (dw2 < 1.5f * 1.5f) return;
            int a = PickAct(m, dw2);
            if (a != 0) StartAct(m, a, ActLength(m, a), false);
        }

        /// <summary>ひとりでする動きをはじめる。hold = true なら、動いていても最後までする。</summary>
        static void StartAct(Mob m, int act, float dur, bool hold)
        {
            m.act = act;
            m.actT = 0f;
            m.actDur = dur;
            m.actHold = hold;
        }

        /// <summary>
        /// 種ごとに、する動きを選ぶ。ActSpecial は：ヘルメットをかぶりなおす（ヘルメットアリ）・跳ぶかまえだけする（カエル）・
        /// 尾をぴっと上げる（スズメ）・胸をふくらませて回る（ハト）・角で地面をすくう（カブトムシ・クワガタ）・
        /// 前脚で水面をたたく（アメンボ）・おしりを持ち上げる（とまったトンボ）・腕立てふせ（トカゲ）・足ぶみ（スニーカーグモ）。
        /// </summary>
        int PickAct(Mob m, float dw2)
        {
            float r = Ra(0f, 1f);
            int more = PickActMore(m, r);   // モーション 200 で足した動き
            if (more >= 0) return more;
            switch (m.bid)
            {
                case "ant": return m.sp.IsRare && r < 0.5f ? ActSpecial : ActGroom;
                case "snail": case "riversnail": return r < 0.6f ? ActStretch : 0;
                case "grasshopper": return r < 0.6f ? ActGroom : 0;
                case "frog": return dw2 < 4f * 4f ? ActSpecial : r < 0.4f ? ActStretch : r < 0.7f ? ActGroom : 0;   // カエル：前足で目をぬぐう
                case "sparrow":
                    if (m.sp.id == "tsubame") return r < 0.35f ? ActGroom : r < 0.6f ? ActStretch : ActLook;   // ツバメ：羽づくろい・羽をのばす（砂あびはしない）
                    if (m.sp.id == "shimaenaga") return r < 0.35f ? ActGroom : r < 0.55f ? ActShake : ActLook;  // シマエナガ：羽づくろい・ぶるっ・きょろきょろ
                    if (m.sp.id == "robin") return r < 0.45f ? ActLook : r < 0.7f ? ActGroom : ActShake;          // コマドリ：首をかしげる・羽づくろい・ぶるっ
                    return r < 0.2f ? ActSpecial : r < 0.35f ? ActShake : r < 0.55f ? ActStretch : r < 0.75f ? ActGroom : ActLook;
                case "crow":
                    if (m.sp.id == "flamingo") return r < 0.3f ? ActShake : r < 0.6f ? ActGroom : r < 0.8f ? ActStretch : ActLook;
                    return r < 0.3f ? ActStretch : r < 0.6f ? ActGroom : ActLook;
                case "hato": return r < 0.3f ? ActSpecial : r < 0.5f ? ActStretch : r < 0.75f ? ActGroom : ActLook;
                case "ladybug": return r < 0.7f ? ActGroom : 0;
                case "beetle": case "kuwagata": return r < 0.5f ? ActSpecial : ActShake;
                case "crab":
                    if (m.sp.id == "shiomaneki") return r < 0.5f ? ActSpecial : r < 0.75f ? ActGroom : 0;   // シオマネキ：大きなはさみをふる
                    return r < 0.6f ? ActGroom : 0;
                case "yadokari": return r < 0.5f ? ActGroom : 0;    // ヤドカリ：はさみで口もとをつつく
                case "hitode": return r < 0.45f ? ActSpecial : 0;   // ヒトデ：腕を持ち上げる
                case "uni": return r < 0.55f ? ActSpecial : 0;      // ウニ：とげをゆらす
                case "waterstrider": return r < 0.6f ? ActSpecial : 0;
                case "dragonfly": return m.perched && r < 0.7f ? ActSpecial : 0;
                case "tokage":
                    if (Rodent(m)) return r < 0.5f ? ActGroom : r < 0.8f ? ActLook : 0;   // リス・ネズミ：前足で顔を洗う・立ち上がって見まわす
                    if (m.sp.id == "yamori") return r < 0.45f ? ActGroom : r < 0.7f ? ActLook : 0;   // ヤモリ：舌で目をなめる・首をかしげる
                    if (m.sp.id == "kameleon") return r < 0.6f ? ActSpecial : 0;                   // カメレオン：前足を上げたまま、ゆらゆら迷う
                    if (m.sp.id == "funamushi") return r < 0.5f ? ActGroom : 0;                    // フナムシ：触角の手入れ
                    return m.sp.id == "tokage" && r < 0.5f ? ActSpecial : 0;
                case "nakiusagi": return r < 0.35f ? ActLook : r < 0.65f ? ActGroom : 0;   // ナキウサギ：耳をたてて見まわす・顔をこする
                case "mukade": return r < 0.5f ? ActStretch : 0;                            // ムカデ：触角をのばして、あたりをさぐる
                case "hasamimushi": return r < 0.4f ? ActGroom : 0;                        // ハサミムシ：はさみで、はねをたたむ
                case "sanshouuo": return r < 0.4f ? ActLook : r < 0.7f ? ActStretch : 0;   // サンショウウオ：首をもたげる・体をのばす
                case "spider": return m.sp.IsRare && m.raise < 0.05f && r < 0.6f ? ActSpecial : 0;
                case "pillbug":
                    if (m.sp.id == "harinezumi") return r < 0.4f ? ActGroom : r < 0.7f ? ActLook : 0;   // ハリネズミ：うしろ足で体をかく・鼻を上げてにおいをかぐ
                    return r < 0.5f ? ActGroom : 0;                                                     // だんごむし：前脚で触角の手入れ
                case "kitsune": return r < 0.35f ? ActSpecial : r < 0.65f ? ActLook : r < 0.8f ? ActGroom : 0;   // キツネ：ネズミとりジャンプ・においをかぐ・毛づくろい
                case "tanuki": return r < 0.4f ? ActGroom : r < 0.75f ? ActLook : 0;                          // タヌキ：毛づくろい・地面のにおいをかぐ
                case "fukurou": return r < 0.45f ? ActLook : r < 0.75f ? ActGroom : 0;                        // フクロウ：首をぐるりとまわす・羽づくろい
                case "kanabun": return r < 0.45f ? ActSpecial : r < 0.75f ? ActGroom : 0;                     // カナブン：後ろばねを出して、ブーン
                case "zatoumushi": return r < 0.35f ? ActSpecial : r < 0.7f ? ActGroom : 0;                   // ザトウムシ：体を上下にゆらす・脚のそうじ
                case "kirigirisu": return r < 0.5f ? ActGroom : 0;                                            // キリギリス：長い触角の手入れ
                case "inoshishi": return r < 0.5f ? ActSpecial : r < 0.75f ? ActLook : 0;                     // イノシシ：鼻で土をほりかえす・においをかぐ
                case "uribou": return r < 0.45f ? ActSpecial : r < 0.6f ? ActLook : 0;                        // ウリボウ：鼻で土をつつく
                case "tonakai": return r < 0.5f ? ActSpecial : r < 0.75f ? ActLook : 0;                       // トナカイ：ひづめで雪をほる・顔を上げて見まわす
                case "yamane": return 0;                                                                       // ヤマネ：冬眠中（寝返りは UpdateDormouse で）
                default: return 0;
            }
        }

        /// <summary>ひとりでする動きの長さ（秒）。</summary>
        static float ActLength(Mob m, int act)
        {
            float more = ActLengthMore(m, act);
            if (more > 0f) return more;
            switch (act)
            {
                case ActGroom: return m.sp.kind == MobKind.Bird ? 1.4f : 1.2f;
                case ActStretch: return m.bid == "snail" || m.bid == "riversnail" ? 2.2f : 1.2f;
                case ActLook: return m.bid == "fukurou" ? 3f : m.bid == "kitsune" || m.bid == "tanuki" || m.bid == "inoshishi" || m.bid == "tonakai" ? 1.8f : 0.9f;
                case ActShake: return 1.6f;
                case ActSpecial:
                    switch (m.bid)
                    {
                        case "sparrow": return 0.35f;
                        case "frog": return 0.7f;
                        case "waterstrider": return 0.8f;
                        case "hato": return 2f;
                        case "dragonfly": return 2.5f;
                        case "crab": return 2.6f;     // シオマネキは、何回もはさみをふる
                        case "hitode": return 3f;
                        case "uni": return 2.2f;
                        case "kitsune": return 1.7f;
                        case "kanabun": return 2.2f;
                        case "zatoumushi": return 1.6f;
                        case "inoshishi": return 3.2f;
                        case "tonakai": return 3f;
                        case "yamane": return 2.4f;
                        case "uribou": return 1.8f;
                        default: return 1.2f;
                    }
                default: return 1f;
            }
        }

        /// <summary>ひとりでする動きの進み具合（0〜1）と、はじめと終わりをなめらかにした強さ（0〜1〜0）。</summary>
        static float ActEnvelope(Mob m, int act, out float k)
        {
            k = m.act == act && m.actDur > 0f ? Mathf.Clamp01(m.actT / m.actDur) : 0f;
            return m.act == act ? Mathf.Sin(Mathf.PI * k) : 0f;
        }

        /// <summary>飛ぶもののかたむき：曲がるときは内側へかたむき、上り下りで頭が上下する。</summary>
        static void UpdateTilt(Mob m, float dt)
        {
            bool flyer = m.airborne && (m.sp.kind == MobKind.Bird || m.sp.kind == MobKind.Flutter || m.sp.kind == MobKind.Hover);
            float bank = 0f, pitch = 0f;
            if (flyer)
            {
                Vector3 hv = new Vector3(m.vel.x, 0f, m.vel.z);
                // 曲がるときは、重力と遠心力の合わさった向きへ体をかたむける（tanφ = vω/g）
                bank = Mathf.Clamp(-ShakuPhysics.BankAngle(hv.magnitude, m.turnRate), -40f, 40f);
                if (m.vel.sqrMagnitude > 0.01f) pitch = Mathf.Clamp(Mathf.Atan2(m.vel.y, hv.magnitude + 0.3f) * Mathf.Rad2Deg * 0.6f, -30f, 30f);
                // 速くなるときは前へ、ブレーキのときは体を起こす（羽ではばたく力の向きをかたむける）
                if (dt > 1e-5f && hv.sqrMagnitude > 1e-4f)
                {
                    Vector3 acc = (m.vel - m.prevVel) / dt;
                    pitch += Mathf.Clamp(-Vector3.Dot(acc, hv.normalized) * 2.5f, -15f, 15f);
                }
                if (m.flare > 0f) pitch = Mathf.Lerp(pitch, 28f, m.flare);   // 着地の前は、体を起こしてブレーキ
            }
            else if (m.airborne && (m.sp.kind == MobKind.Hopper || m.sp.kind == MobKind.Pouncer))
            {
                // 跳んでいる間は、飛ぶ向き（速さの向き）に体をかたむける：上がるときは頭が上、落ちるときは頭が下
                Vector3 hv = new Vector3(m.vel.x, 0f, m.vel.z);
                pitch = Mathf.Clamp(Mathf.Atan2(m.vel.y, hv.magnitude + 0.2f) * Mathf.Rad2Deg * 0.7f, -40f, 40f);
            }
            else if (!m.airborne && m.moveSpeed > 0.05f)
            {
                // 歩きながら曲がるときも、少しだけ内側へかたむく
                bank = Mathf.Clamp(-ShakuPhysics.BankAngle(m.moveSpeed, m.turnRate) * 0.5f, -8f, 8f);
            }
            m.prevVel = m.vel;
            float k = 1f - Mathf.Exp(-6f * dt);
            m.bank = Mathf.Lerp(m.bank, bank, k);
            m.pitch = Mathf.Lerp(m.pitch, pitch, k);
        }

        /// <summary>種ごとの、向きを変える速さ（度/秒）。</summary>
        static float TurnRateOf(Mob m)
        {
            switch (m.bid)
            {
                case "snail": return 25f;
                case "riversnail": return 20f;
                case "beetle": return 45f;
                case "kuwagata": return 50f;
                case "tokage": return 420f;
                case "crab": return 160f;
                case "ladybug": return 140f;
                case "otoshibumi": return 90f;
                case "sanshouuo": return 50f;
                case "yadokari": return 90f;
                case "hitode": return 12f;
                case "uni": return 10f;
                case "inoshishi": case "uribou": return 260f;   // くるりと向きを変えて、逃げる
                default: return 120f;
            }
        }

        /// <summary>種ごとの、速さの変わり方。</summary>
        static float AccelOf(Mob m)
        {
            switch (m.bid)
            {
                case "snail": case "riversnail": return 0.3f;
                case "beetle": case "kuwagata": return 0.3f;
                case "tokage": return 9f;   // トカゲは、すぐに走りだし、ぴたりと止まる
                case "crab": return 4f;
                case "sanshouuo": return 0.6f;
                case "yadokari": return 1.2f;
                case "hitode": case "uni": return 0.1f;
                case "inoshishi": case "uribou": return 6f;   // イノシシは、すぐにもうれつないきおいで走りだす
                default: return 1.5f;
            }
        }

        // ------------------------------------------------------------------
        // 地面を歩くいきもの
        // ------------------------------------------------------------------
        void UpdateCrawler(Mob m, float dt, bool near, int index)
        {
            string id = m.bid;
            if (UpdateShrineCrawler(m, dt, near, index)) return;   // キツネ・タヌキ
            if (UpdateNightCrawler(m, dt, near, index)) return;    // ミノムシ（ザトウムシ・イノシシ・ウリボウは、向きと速さだけ決める）
            if (UpdateXmasCrawler(m, dt, near, index)) return;     // ヤマネ（トナカイは、向きと速さだけ決める）
            if ((id == "mogura" || id == "okera") && UpdateDigger(m, dt)) return;
            if (id == "nanafushi" && (_head - m.pos).sqrMagnitude < 2.2f * 2.2f)
            {
                // ナナフシ：近づかれると、ぴたりと止まって小枝のふり
                m.curSpeed = Mathf.MoveTowards(m.curSpeed, 0f, dt * 2f);
                return;
            }
            if (id == "pillbug" && UpdatePillbugCurl(m, dt)) return;
            if ((id == "snail" || id == "riversnail" || id == "yadokari") && UpdateSnailRetreat(m, dt)) return;
            if (m.sp.id == "shiomaneki" && UpdateFiddler(m, dt, near, index)) return;
            if (id == "uni" || id == "hitode")
            {
                // ウニは、とげをしゃくとりむしへ向ける。ヒトデは、腕を少し持ち上げる
                bool close = (_head - m.pos).sqrMagnitude < 2.2f * 2.2f && !m.carryingWorm;
                m.display = Mathf.MoveTowards(m.display, close ? 1f : 0f, dt * (close ? 2f : 0.6f));
            }
            if (id == "ladybug")
            {
                // てんとうむし：すぐそばに来られると、脚をちぢめて死んだふり
                if ((_head - m.pos).sqrMagnitude < 0.6f * 0.6f && !m.carryingWorm) m.deadUntil = Mathf.Max(m.deadUntil, m.anim + 3f);
                if (m.anim < m.deadUntil)
                {
                    m.curSpeed = 0f;
                    // 体をかたくしているので、しゃくとりむしに押されると、まさつで止まるまですべる
                    Vector3 to = Vector3.ProjectOnPlane(m.pos - _head, m.up);
                    float dd = to.magnitude;
                    if (dd < 0.25f && dd > 1e-4f)
                    {
                        float approach = Vector3.Dot(_headVel, to / dd);
                        if (approach > 0.05f)
                        {
                            m.skidVel += to / dd * (approach * 0.7f);
                            m.skidMu = ShakuPhysics.Ground.friction;
                        }
                    }
                    return;
                }
            }
            m.emerge = Mathf.MoveTowards(m.emerge, 1f, dt);   // かたつむりが殻から出てくる
            // カミキリ：すぐそばに来られると、頭を上下にふってキイキイ鳴く
            if (id == "kamikiri" && !m.carryingWorm && m.anim > m.hopNext && (_head - m.pos).sqrMagnitude < 0.8f * 0.8f)
            {
                m.hopNext = m.anim + 4f;
                StartAct(m, ActAlarm, 0.7f, true);
            }
            m.timer -= dt;
            bool circling = m.group.path.Count == 1 && m.radius > 0f;
            if (circling)
            {
                // 中心のまわりをぐるり（キノコの根元のかたつむり）
                Vector3 c = m.group.path[0];
                Vector3 radial = m.pos - c;
                radial.y = 0f;
                if (radial.sqrMagnitude < 0.01f) radial = Vector3.right;
                Vector3 tangent = Vector3.Cross(Vector3.up, radial.normalized);
                Vector3 desired = c + radial.normalized * m.radius;
                m.wantFwd = (tangent + (desired - m.pos) * 0.5f).normalized;
                m.speedMul = 1f;
            }
            else if (m.timer <= 0f) DecideCrawl(m);

            // カニ：しゃくとりむしが近づくと、横歩きで逃げる
            if (id == "crab")
            {
                Vector3 away = m.pos - _head;
                away.y = 0f;
                bool threat = away.sqrMagnitude < 2f * 2f && !m.carryingWorm;
                if (threat)
                {
                    Vector3 side = Vector3.Cross(m.up, m.fwd);
                    m.sideSign = Vector3.Dot(away, side) >= 0f ? 1f : -1f;
                    m.speedMul = 2.2f;
                    m.timer = Mathf.Max(m.timer, 0.6f);
                }
                m.display = Mathf.MoveTowards(m.display, threat ? 1f : 0f, dt * 3f);   // おどされると、体の前（はさみ）を上げる
            }
            // ハサミムシ：近づくと、はさみを持ち上げておどかす（そのあいだは止まって、こちらを向く）
            // ムカデ：近づくと、頭を上げてあごをひらく。もっと近いと、さっと走って逃げる
            if ((id == "hasamimushi" || id == "mukade") && !m.carryingWorm)
            {
                Vector3 to = Vector3.ProjectOnPlane(_head - m.pos, m.up);
                float d = to.magnitude;
                bool threat = d < (id == "mukade" ? 2.4f : 1.6f) * Mathf.Max(1f, m.scale);
                m.display = Mathf.MoveTowards(m.display, threat ? 1f : 0f, dt * (threat ? 3f : 1f));
                if (id == "mukade" && d < 1.1f && d > 1e-3f && m.speedMul < 1.4f)
                {
                    m.wantFwd = -to / d;
                    m.speedMul = 1.8f;
                    m.timer = R(0.8f, 1.4f);
                }
                else if (m.display > 0.3f && d > 1e-3f)
                {
                    m.wantFwd = id == "hasamimushi" ? -to / d : to / d;   // ハサミムシは、おしり（はさみ）を向ける
                    m.pauseUntil = Mathf.Max(m.pauseUntil, m.anim + 0.25f);
                }
            }
            // カブトムシ：しゃくとりむしが前に来ると、角を持ち上げて見せる
            // トカゲ：しゃくとりむしが近づくと、さっと逃げる
            if (id == "tokage" && !m.carryingWorm && m.speedMul < 1.4f)
            {
                Vector3 away = Vector3.ProjectOnPlane(m.pos - _head, m.up);
                float flee = (m.sp.fleeRadius > 0f ? m.sp.fleeRadius : 3.2f) * FearScale(m);   // 大きなリスは、遠くから気づく。なかよしは、近くまで来させてくれる
                if (away.sqrMagnitude < flee * flee && away.sqrMagnitude > 1e-4f)
                {
                    m.wantFwd = away.normalized;
                    m.speedMul = 1.5f;
                    m.timer = R(0.5f, 0.9f);
                }
            }
            if (id == "beetle" || id == "kuwagata")
            {
                Vector3 to = _head - m.pos;
                bool show = to.sqrMagnitude < 1.9f * 1.9f && Vector3.Dot(to.normalized, m.fwd) > 0.3f && !m.carryingWorm;
                m.display = Mathf.MoveTowards(m.display, show ? 1f : 0f, dt * (show ? 2f : 0.7f));
                // 角を見せたあとは、しゃくとりむしからはなれていく
                m.displayHold = m.display > 0.9f ? m.displayHold + dt : 0f;
                if (m.displayHold > 1.5f)
                {
                    m.displayHold = 0f;
                    Vector3 away = Vector3.ProjectOnPlane(m.pos - _head, m.up);
                    if (away.sqrMagnitude > 1e-4f) m.wantFwd = away.normalized;
                    m.speedMul = 1f;
                    m.timer = R(2f, 3f);
                }
            }
            // カワニナ：水ぎわが好き。水から遠いと、下り（水の方）へ
            if ((id == "riversnail" || id == "sanshouuo") && !OnWater(m.pos))
            {
                float above = m.pos.y - Mathf.Max(_area.WaterLevelAt(m.pos.x, m.pos.z), -50f);
                if (above > 0.25f) m.wantFwd = Vector3.Slerp(m.wantFwd, Downhill(m.pos), 0.5f).normalized;
            }

            float wantSpeed = m.sp.speed * m.speedMul * m.pace;
            // かたつむり：筋肉の波で、速さが脈打つ
            if (id == "snail" || id == "riversnail")
            {
                wantSpeed *= 0.55f + 0.45f * Mathf.Pow(Mathf.Sin(m.anim * 2.4f), 2f);
                wantSpeed *= Mathf.Lerp(0.5f, 1f, Mathf.Clamp01(m.up.y));   // 壁を登るときは、重さでゆっくり
                wantSpeed *= m.emerge;                                        // 殻から出きるまでは動かない
                // ときどき止まって、あたりを味見するようにうなずく
                if (m.speedMul <= 0f) m.display = 0.3f + 0.3f * Mathf.Sin(m.anim * 3f);
                else m.display = Mathf.MoveTowards(m.display, 0f, dt);
            }
            // カワニナは、水ぎわでは少し速い
            if (id == "riversnail" && _area.WaterLevelAt(m.pos.x, m.pos.z) > -100f && m.pos.y - _area.WaterLevelAt(m.pos.x, m.pos.z) < 0.1f) wantSpeed *= 1.3f;
            // カブトムシ：一歩ずつ、のっしのっし
            if (id == "beetle" || id == "kuwagata") wantSpeed *= (0.6f + 0.4f * Mathf.Abs(Mathf.Sin(m.gait))) * (1f - m.display);
            if (id == "yadokari") wantSpeed *= m.emerge;   // 殻から出きるまでは動かない
            // カメレオン：一歩ごとに、ためらうように止まりながら、ゆっくり歩く
            if (m.sp.id == "kameleon") wantSpeed *= 0.25f + 0.75f * Mathf.Max(0f, Mathf.Sin(m.anim * 1.6f + m.phase));
            // オトシブミ：少し歩いては止まって、葉をたしかめるようにうなずく
            if (id == "otoshibumi" && m.speedMul <= 0f) m.display = 0.5f + 0.5f * Mathf.Sin(m.anim * 4f);
            else if (id == "otoshibumi") m.display = Mathf.MoveTowards(m.display, 0f, dt * 2f);
            if (id == "ladybug")
            {
                // てんとうむし：高い所では、くるくる回ってあたりをさがす。歩くときは、小きざみに向きを変える
                Vector3 saved = m.wantFwd;
                if (m.anim < m.spinUntil) m.wantFwd = Quaternion.AngleAxis(100f, m.up) * m.fwd;
                else m.wantFwd = Quaternion.AngleAxis(Mathf.Sin(m.anim * 2f + m.phase) * 25f, m.up) * saved;
                Walk(m, dt, m.anim < m.spinUntil ? 0f : wantSpeed, TurnRateOf(m), AccelOf(m), near, index);
                m.wantFwd = saved;
                return;
            }
            Walk(m, dt, wantSpeed, TurnRateOf(m), AccelOf(m), near, index, id != "crab");
        }

        /// <summary>歩く・止まるを決める（種ごとのくせ）。</summary>
        void DecideCrawl(Mob m)
        {
            string id = m.bid;
            Vector3 toHome = m.home - m.pos;
            if (m.sp.id == "yamori") toHome = Vector3.ProjectOnPlane(toHome, m.up);   // かべの上では、かべにそって
            else toHome.y = 0f;
            float homeR = id == "pillbug" ? m.radius * 0.6f : m.radius;   // だんごむしは、かくれ場所からあまりはなれない
            // すみかから大きくはなれてしまったら、まっすぐもどる
            if (toHome.magnitude > Mathf.Max(homeR, 0.5f) * 3f && id != "crab")
            {
                m.wantFwd = toHome.normalized;
                m.speedMul = 1.2f;
                m.timer = R(2f, 3f);
                return;
            }
            if (id == "crab")
            {
                // カニ：すばやく横へちょこちょこ → 止まる、をくり返す。ときどき向きを変える
                bool burst = m.speedMul <= 0f;
                m.speedMul = burst ? R(1.2f, 1.7f) : 0f;
                m.timer = burst ? R(0.4f, 0.8f) : R(0.5f, 1.2f);
                if (burst && R(0f, 1f) < 0.5f) m.sideSign = -m.sideSign;
                if (burst && toHome.magnitude > homeR)
                {
                    Vector3 side = Vector3.Cross(m.up, m.fwd);
                    m.sideSign = Vector3.Dot(toHome, side) >= 0f ? 1f : -1f;
                }
                if (burst && toHome.magnitude < homeR * 0.4f) m.speedMul *= 0.7f;   // すみかの近くでは、ゆっくり
                return;
            }
            if (id == "tokage")
            {
                bool dash = m.speedMul <= 0f && R(0f, 1f) < 0.65f;
                m.speedMul = dash ? R(0.8f, 1.2f) : 0f;
                m.timer = dash ? R(0.35f, 0.8f) : R(1.5f, 4f);
                if (dash)
                {
                    Vector3 dir = Quaternion.AngleAxis(R(-100f, 100f), m.up) * m.fwd;
                    if (toHome.magnitude > homeR) dir = Vector3.Slerp(dir.normalized, toHome.normalized, 0.7f);
                    m.wantFwd = dir.normalized;
                }
                return;
            }
            if (id == "ant" || id == "ant_helmet")
            {
                // 行列のないアリ：ちょこまか、小きざみに向きを変えながら歩きまわる
                m.speedMul = R(0f, 1f) < 0.1f ? 0f : R(0.9f, 1.2f);
                m.timer = R(0.3f, 0.8f);
                Vector3 fa = Quaternion.AngleAxis(R(-50f, 50f), m.up) * m.fwd;
                if (toHome.magnitude > homeR) fa = Vector3.Slerp(fa.normalized, toHome.normalized, 0.6f);
                m.wantFwd = fa.normalized;
                return;
            }
            if (id == "otoshibumi")
            {
                bool walk = m.speedMul <= 0f;
                m.speedMul = walk ? R(0.8f, 1.1f) : 0f;
                m.timer = walk ? R(0.8f, 1.3f) : R(1.2f, 2f);
                // 止まるたびに、少し向きを変える
                if (!walk) m.wantFwd = Quaternion.AngleAxis(R(-30f, 30f), m.up) * m.fwd;
            }
            else if ((id == "snail" || id == "riversnail") && R(0f, 1f) < 0.2f)
            {
                // かたつむり：ときどき止まって、味見
                m.speedMul = 0f;
                m.timer = R(1.2f, 2f);
                return;
            }
            else if (id == "ladybug" && m.pos.y - _area.Height(m.pos.x, m.pos.z) > 0.8f && R(0f, 1f) < 0.4f)
            {
                // てんとうむし：高い所に来ると、くるくる回ってあたりをさがす
                m.spinUntil = m.anim + R(1.2f, 2f);
                m.speedMul = R(0.7f, 1f);
                m.timer = R(1.5f, 3f);
                return;
            }
            else if (id == "ladybug" && R(0f, 1f) < 0.2f)
            {
                // てんとうむし：ときどき止まって、体の手入れ
                m.speedMul = 0f;
                m.timer = R(0.8f, 1.4f);
                m.pauseUntil = m.anim + m.timer;
                return;
            }
            else if (R(0f, 1f) < 0.3f)
            {
                m.speedMul = 0f;
                m.timer = R(1f, 3f);
                return;
            }
            else
            {
                m.speedMul = R(0.7f, 1.2f);
                m.timer = R(1.5f, 4f);
            }
            Vector3 f = Quaternion.AngleAxis(R(-70f, 70f), m.up) * m.fwd;
            // だんごむし：仲間の近くに集まる
            if (id == "pillbug" && _groups.TryGetValue(m.group, out var pals) && pals.Count > 1)
            {
                Vector3 c = Vector3.zero;
                foreach (var o in pals) c += o.startPos;
                Vector3 toC = Vector3.ProjectOnPlane(c / pals.Count - m.pos, m.up);
                if (toC.magnitude > 0.8f) f = Vector3.Slerp(f.normalized, toC.normalized, 0.3f);
            }
            // てんとうむし・カミキリ：壁や茎（木の幹）にいるときは、上へ上へと登る
            if ((id == "ladybug" || id == "kamikiri") && m.up.y < 0.6f && R(0f, 1f) < 0.6f) f = Vector3.ProjectOnPlane(Vector3.up, m.up);
            if (toHome.magnitude > homeR) f = Vector3.Slerp(f.normalized, toHome.normalized, 0.75f);
            if (f.sqrMagnitude > 1e-4f) m.wantFwd = f.normalized;
        }

        /// <summary>地面の下り坂の向き（水の方へ行くときに使う）。</summary>
        Vector3 Downhill(Vector3 p)
        {
            const float e = 0.4f;
            float hx = _area.Height(p.x + e, p.z) - _area.Height(p.x - e, p.z);
            float hz = _area.Height(p.x, p.z + e) - _area.Height(p.x, p.z - e);
            Vector3 d = new Vector3(-hx, 0f, -hz);
            return d.sqrMagnitude > 1e-6f ? d.normalized : Vector3.forward;
        }

        /// <summary>かたつむり：しゃくとりむしがすぐそばに来ると、殻にひっこんでしばらく動かない。</summary>
        bool UpdateSnailRetreat(Mob m, float dt)
        {
            float reach = m.bid == "yadokari" ? 1.25f : 0.7f;   // ヤドカリは、少しはなれていても、さっとひっこむ
            if (!m.carryingWorm && (_head - m.pos).sqrMagnitude < reach * reach * m.scale * m.scale)
            {
                if (m.retreat <= 0f) m.flinch = 1f;   // ひっこむ瞬間に、ぶるっとふるえる
                m.retreat = Mathf.Max(m.retreat, 3f);
            }
            if (m.retreat <= 0f) return false;
            m.retreat = Mathf.Max(0f, m.retreat - dt);
            m.curSpeed = 0f;
            m.emerge = 0f;   // ひっこみ終えたら、ゆっくり出てくる
            return true;
        }

        /// <summary>
        /// モグラ・ケラ：土にもぐったり、出てきたりする（もぐっている間は見えず、見つけられない）。
        /// モグラは、モグラ塚の穴から顔を出したり引っこめたりするだけ。ケラは、もぐると土の中を進んで、近くの別の場所から出てくる。
        /// しゃくとりむしが近づくと、すぐにもぐる。
        /// </summary>
        bool UpdateDigger(Mob m, float dt)
        {
            bool mole = m.bid == "mogura";
            float dw = Vector3.ProjectOnPlane(_head - m.pos, Vector3.up).magnitude;
            if (m.anim > m.digNext)
            {
                m.digDown = !m.digDown;
                m.digNext = m.anim + (m.digDown ? R(3f, 7f) : (mole ? R(4f, 8f) : R(6f, 12f)));
                if (!m.digDown && !mole)
                {
                    Vector3 p = m.home + new Vector3(R(-m.radius, m.radius), 0f, R(-m.radius, m.radius)) * 0.8f;
                    p.y = _area.Height(p.x, p.z);
                    if (!_area.IsUnderwater(p) && _area.InPlayArea(p))
                    {
                        m.pos = p;
                        SnapToSurface(m, 1f, 3f);
                    }
                }
            }
            if (!m.digDown && dw < (mole ? 2.6f : 1.2f))
            {
                m.digDown = true;
                m.digNext = m.anim + R(4f, 7f);
            }
            m.dig = Mathf.MoveTowards(m.dig, m.digDown ? 1f : 0f, dt * (m.digDown ? 2.2f : 0.9f));
            if (mole || m.dig > 0.05f)
            {
                m.curSpeed = 0f;
                return true;
            }
            return false;
        }

        /// <summary>
        /// シオマネキ：巣穴のまわりを、横歩きでうろうろ。しゃくとりむしが近づくと、横歩きで巣穴へかけもどって、もぐる。
        /// しゃくとりむしがはなれて、しばらくたつと、そっと出てくる。
        /// </summary>
        bool UpdateFiddler(Mob m, float dt, bool near, int index)
        {
            float dw = Vector3.ProjectOnPlane(_head - m.pos, Vector3.up).magnitude;
            float flee = m.sp.fleeRadius * FearScale(m);
            if (m.digDown)
            {
                m.dig = Mathf.MoveTowards(m.dig, 1f, dt * 2.5f);
                m.curSpeed = 0f;
                if (m.dig >= 1f && m.anim > m.digNext && dw > flee * 1.3f) m.digDown = false;
                return true;
            }
            if (m.dig > 0f)
            {
                m.dig = Mathf.MoveTowards(m.dig, 0f, dt * 0.7f);   // そっと出てくる
                m.curSpeed = 0f;
                if (dw < flee && !m.carryingWorm)
                {
                    m.digDown = true;
                    m.digNext = m.anim + R(4f, 7f);
                }
                return true;
            }
            if (dw >= flee || m.carryingWorm) return false;
            Vector3 toHole = Vector3.ProjectOnPlane(m.home - m.pos, Vector3.up);
            if (toHole.magnitude < 0.35f)
            {
                m.digDown = true;
                m.digNext = m.anim + R(4f, 7f);
                m.curSpeed = 0f;
                return true;
            }
            // 体の横を巣穴へ向けて、横歩きでかけもどる
            m.wantFwd = Vector3.Cross(toHole.normalized, Vector3.up);
            m.sideSign = 1f;
            m.display = Mathf.MoveTowards(m.display, 1f, dt * 3f);
            Walk(m, dt, m.sp.speed * 2.4f, 360f, 6f, near, index, false);
            return true;
        }

        /// <summary>見えている（もぐっていない）か。もぐっている間は、見つけられない。</summary>
        static bool Visible(Mob m) => m.dig < 0.6f;

        /// <summary>だんごむし：近づくとくるんとまるくなり、近くにいる間はまるいまま。坂では、まるいままころがる。</summary>
        bool UpdatePillbugCurl(Mob m, float dt)
        {
            float dw = (_head - m.pos).magnitude;
            if (dw < 1.3f)
            {
                m.curled = 4f;
                m.hesitated = false;
            }
            else if (m.curled > 0f && dw < 1.8f) m.curled = Mathf.Max(m.curled, 1.2f);
            // 体をのばしかけて、まだ近くにいたら、もう一度まるくなる（ためらい）
            if (m.curled > 0f && m.curled < 0.6f && !m.hesitated && dw < 2.2f)
            {
                m.hesitated = true;
                m.curled = 1.2f;
            }
            // 体をちぢめてから、くるんと玉になる（のびるときは、ゆっくり）
            m.curlK = Mathf.MoveTowards(m.curlK, m.curled > 0.35f ? 1f : 0f, dt * (m.curled > 0.35f ? 7f : 3f));
            if (m.curled <= 0f)
            {
                m.rollVel = Vector3.zero;
                return false;
            }
            m.curled = Mathf.Max(0f, m.curled - dt);
            m.curSpeed = 0f;
            if (m.curled > 0.35f) RollBall(m, dt);
            else m.rollVel = Vector3.zero;
            return true;
        }

        /// <summary>押す物（位置 p、速さ v）が近くでこちらへ動いていたら、その速さを share の割合でもらう。</summary>
        static void PushBall(Mob m, Vector3 p, Vector3 v, float reach, Vector3 n, float share)
        {
            Vector3 to = Vector3.ProjectOnPlane(m.pos - p, n);
            float d = to.magnitude;
            if (d >= reach || d < 1e-4f) return;
            float approach = Vector3.Dot(v, to / d);
            if (approach > 0.05f) m.rollVel += to / d * (approach * share);
        }

        /// <summary>
        /// まるくなっただんごむしは球：静止まさつをこえる坂では転がりだし（g sinθ × 5/7）、転がりのてい抗でだんだん止まる。
        /// 物に当たるとはね返り、しゃくとりむしの頭に押されると、その勢いでころがる。転がった分だけ回る（v = rω）。
        /// </summary>
        void RollBall(Mob m, float dt)
        {
            Mesh ballMesh = M(m.sp.body + "_Ball");
            float r = ballMesh != null ? ballMesh.bounds.extents.x * 0.62f * m.scale : 0.08f * m.scale;   // だんごむし 0.08、ハリネズミははりの玉
            Vector3 n = m.up;
            bool grounded = Physics.Raycast(m.pos + m.up * 0.3f, -m.up, out var g, 0.6f, ShakuConst.SurfaceMask, QueryTriggerInteraction.Ignore);
            // 転がりのてい抗は、面のやわらかさで変わる（石の上はよく転がり、葉っぱや苔の上はすぐ止まる）
            float crr = PillbugRollingResistance;
            if (grounded)
            {
                n = g.normal;
                crr = 0.05f + 0.13f * ShakuPhysics.MaterialOf(g.collider).softness;
            }
            Vector3 downhill = Vector3.ProjectOnPlane(Vector3.down, n);
            float sin = Mathf.Min(1f, downhill.magnitude);
            // しゃくとりむしの頭や体に押される（押す速さを、重さの比で分けてもらう）
            PushBall(m, _head, _headVel, r + 0.12f, n, 0.8f);
            PushBall(m, _mid, _midVel, r + 0.1f, n, 0.8f);
            // 大きないきもの（カブトムシなど）が歩いてくると、押される
            int near = Gather(m.pos, 2f, _gRoll);
            for (int k = 0; k < near; k++)
            {
                var o = _mobs[_gRoll[k]];
                if (o == m || !o.sp.rideable || o.airborne || o.curSpeed < 0.02f) continue;
                Vector3 ov = (o.sp.sideways ? Vector3.Cross(o.up, o.fwd) * o.sideSign : o.fwd) * o.curSpeed;
                PushBall(m, o.startPos, ov, r + 0.45f * o.scale, n, MassShare(o, m) * 0.5f);
            }
            // ほかの、まるくなっただんごむしに当たると、はじき合う（はね返りは ResolveContacts でまとめて解く）。
            // ここでは、重ならないように自分の分だけずれる（相手も同じ計算で、反対へずれる）
            if (_groups.TryGetValue(m.group, out var pals))
                foreach (var o in pals)
                {
                    if (o == m || o.curled <= 0.35f) continue;
                    Vector3 dd = Vector3.ProjectOnPlane(m.startPos - o.startPos, n);
                    float l = dd.magnitude;
                    float contact = r + 0.08f * o.scale;
                    if (l > contact || l < 1e-4f) continue;
                    m.pos += dd / l * ((contact - l) * 0.5f);   // めりこまない
                }
            if (m.rollVel.magnitude < 0.03f && !ShakuPhysics.StartsRolling(sin, PillbugStaticFriction))
            {
                m.rollVel = Vector3.zero;
                return;
            }
            int steps = ShakuPhysics.Substeps(dt, out float h);
            float cos = Mathf.Sqrt(Mathf.Max(0f, 1f - sin * sin));
            // 地面からはなれている間（段から転がり落ちた）は、横の勢いのまま落ちる
            if (grounded)
                for (int i = 0; i < steps; i++)
                {
                    if (sin > 1e-4f) m.rollVel += downhill.normalized * (ShakuPhysics.RollingAccel(sin) * h);
                    m.rollVel = Vector3.ProjectOnPlane(m.rollVel, n);
                    float sp = m.rollVel.magnitude;
                    float resist = crr * Gravity * cos * h;
                    m.rollVel = sp > resist ? m.rollVel * ((sp - resist) / sp) : Vector3.zero;
                }
            m.rollVel = Vector3.ClampMagnitude(m.rollVel, 2f);
            float speed = m.rollVel.magnitude;
            if (speed < 1e-4f) return;
            Vector3 step = m.rollVel * dt;
            // 物に当たると、材質に合わせてはね返る
            if (Physics.Raycast(m.pos + n * r, m.rollVel / speed, out var hit, r + step.magnitude, ShakuConst.SurfaceMask, QueryTriggerInteraction.Ignore)
                && hit.normal.y < 0.6f)
            {
                m.rollVel = Vector3.ProjectOnPlane(ShakuPhysics.Bounce(m.rollVel, hit.normal, ShakuPhysics.MaterialOf(hit.collider), Vector3.zero, out _), n);
                m.rock = 1f;
                return;
            }
            Vector3 next = m.pos + step;
            if (_area.IsUnderwater(next) || !_area.InPlayArea(next))
            {
                m.rollVel = Vector3.zero;
                return;
            }
            m.pos = next;
            // 転がった分だけ回る（v = rω）。回る半径は、見えている玉の半径（まん中の高さ）
            float rr = ballMesh != null ? ballMesh.bounds.center.y * m.scale : r;
            m.spin += speed * dt / Mathf.Max(0.02f, rr);
            m.rock = 1f;   // ころがって止まると、ゆらゆら
            SnapToSurface(m, 0.5f, 1.5f, true);
        }

        // ------------------------------------------------------------------
        // アリの行列
        // ------------------------------------------------------------------
        void UpdateMarcher(Mob m, float dt, bool near)
        {
            var path = m.group.path;
            float total = _pathLen.TryGetValue(m.group, out var tl) ? tl : PathLength(path);
            _pathSeg.TryGetValue(m.group, out var seg);
            // 一匹ずつちがう速さで、速さもゆらぐ。荷物を運ぶアリは少しゆっくり。ヘルメットアリは安全第一でゆっくり
            float paceK = m.pace * (0.85f + 0.3f * Mathf.PerlinNoise(m.phase, m.anim * 0.35f));
            if (m.carrying) paceK *= 0.9f;
            if (m.sp.IsRare)
            {
                paceK *= 0.85f;
                // ときどき立ち止まって、まわりを確認
                if (m.anim > m.hopNext)
                {
                    m.hopNext = m.anim + R(5f, 8f);
                    m.pauseUntil = m.anim + 0.8f;
                    m.glanceTarget = R(-30f, 30f);
                    StartAct(m, ActSpecial, 0.8f, true);   // 立ち止まったら、ヘルメットをかぶりなおす
                }
            }
            // 道にしゃくとりむしがいると、用心してゆっくり。あわてているときは急ぐ
            Vector3 toWormNow = _head - m.pos;
            toWormNow.y = 0f;
            if (toWormNow.magnitude < 1.2f) paceK *= 0.7f;
            if (m.anim < m.hurryUntil) paceK *= 1.5f;
            // しゃくとりむしにふれそうになったら、においをかぐように少し止まって見る
            if (toWormNow.magnitude < 0.3f && m.anim > m.slowUntil + 2f)
            {
                m.slowUntil = m.anim + 0.5f;
                m.glanceTarget = Mathf.Clamp(Vector3.SignedAngle(m.fwd, toWormNow, Vector3.up), -40f, 40f);
            }
            // 前のアリに追いつきそうなら、ゆっくり（間をあける）。追いついたら触角でちょんとあいさつ。
            // ヘルメットアリのうしろは、少し多めに間をあける
            var leader = LeaderAhead(m, total, out float gap);
            float respect = leader != null && leader.sp.IsRare ? 1.5f : 1f;
            gap /= respect;
            if (gap < 0.16f)
            {
                paceK *= 0.3f;
                if (m.anim > m.greetNext)
                {
                    m.slowUntil = m.anim + 0.4f;
                    m.greetNext = m.anim + R(3f, 6f);
                }
            }
            else if (gap < 0.3f) paceK *= 0.7f;
            if (m.anim < m.slowUntil) paceK *= 0.3f;
            if (m.anim < m.pauseUntil) paceK = 0f;
            // 上り坂ではゆっくり
            SplinePoint(path, m.pathS, total, out var dir0, seg);
            float slopeK = 1f - 0.35f * Mathf.Clamp01(dir0.y * 3f);
            m.curSpeed = Mathf.MoveTowards(m.curSpeed, m.sp.speed * paceK * slopeK, dt * 4f);
            float before = Mathf.Repeat(m.pathS, Mathf.Max(total, 0.01f));
            m.pathS += m.curSpeed * dt;
            float after = Mathf.Repeat(m.pathS, Mathf.Max(total, 0.01f));
            // 食べものの所では拾うために、巣の所では荷物をおろすために、少し止まる
            if (before < total * 0.5f && after >= total * 0.5f) m.pauseUntil = m.bowUntil = m.anim + 0.5f;
            else if (after < before) m.pauseUntil = m.bowUntil = m.anim + 0.3f;   // 拾う・おろすときは、頭を下げる
            Vector3 p = SplinePoint(path, m.pathS, total, out var dir, seg);
            // 行列の帰り道では、食べものを運んでいる
            m.carrying = Mathf.Repeat(m.pathS, Mathf.Max(total, 0.01f)) > total * 0.5f;
            Vector3 side = Vector3.Cross(Vector3.up, dir).normalized;
            // くねくね（なめらかなゆらぎ）
            float lateral = (Mathf.PerlinNoise(m.phase * 3.1f, m.anim * 0.8f) - 0.5f) * 0.14f;
            // ときどき、道から少しはずれて、またもどる
            if (m.anim > m.strayNext)
            {
                m.strayNext = m.anim + R(6f, 14f);
                m.strayTarget = R(0f, 1f) < 0.35f ? R(-0.35f, 0.35f) : 0f;
            }
            if (m.strayTarget != 0f && Mathf.Abs(m.stray - m.strayTarget) < 0.02f) m.strayTarget = 0f;
            m.stray = Mathf.MoveTowards(m.stray, m.strayTarget, dt * 0.25f);
            lateral += m.stray;
            // 前のアリの通ったあとを、少しなぞって歩く
            if (leader != null && gap * respect < 1f) lateral = lateral * 0.6f + leader.startLat * 0.4f;
            // 道にしゃくとりむしがいたら、よけて通る。よける側は、しゃくとりむしがはっきり反対側へ行くまで変えず、
            // 横へずれるのも少しずつ（向こう側へ一瞬でとびうつらない）
            Vector3 toWorm = _head - p;
            toWorm.y = 0f;
            float dw = toWorm.magnitude;
            float want = 0f;
            if (dw < 0.8f)
            {
                float s = Vector3.Dot(toWorm, side);
                if (m.dodgeSide == 0f || (Mathf.Abs(s) > 0.25f && Mathf.Sign(s) == m.dodgeSide)) m.dodgeSide = s >= 0f ? -1f : 1f;
                want = m.dodgeSide * (0.8f - dw) * 0.6f;
            }
            else if (dw > 1.2f) m.dodgeSide = 0f;
            m.dodge = Mathf.MoveTowards(m.dodge, want, dt * 0.9f);
            lateral = Mathf.Clamp(lateral + m.dodge, -0.55f, 0.55f);
            m.lat = lateral;
            p += side * lateral;
            // しゃくとりむしの体にぶつかったら、小さな物のように、体が入ってきた分だけ押される。押されたずれは、少しずつ道へもどす
            m.shove = Vector3.MoveTowards(m.shove, Vector3.zero, dt * 0.3f);
            Vector3 push = WormOverlap(m, p + m.shove);
            if (m.flinch < 0.3f && push.sqrMagnitude > 1e-6f) m.flinch = 1f;   // 押されると、びくっとする
            m.shove = Vector3.ClampMagnitude(m.shove + push, 1.2f);
            p += m.shove;
            m.pos = p;
            m.fwd = Vector3.Slerp(m.fwd, dir, 1f - Mathf.Exp(-8f * dt)).normalized;
            m.wantFwd = m.fwd;
            if (near) SnapToSurface(m, 1.2f, 3f);
            else m.pos.y = _area.Height(p.x, p.z);
        }

        /// <summary>同じ行列で、すぐ前にいるアリと、そこまでの道のり。</summary>
        Mob LeaderAhead(Mob m, float total, out float gap)
        {
            gap = 999f;
            Mob best = null;
            if (!_groups.TryGetValue(m.group, out var list) || total <= 0f) return null;
            foreach (var o in list)
            {
                if (o == m) continue;
                float d = Mathf.Repeat(o.startPathS - m.pathS, total);
                if (d > 1e-4f && d < gap)
                {
                    gap = d;
                    best = o;
                }
            }
            return best;
        }

        /// <summary>同じ行列で、すぐ前にいるアリまでの道のり。</summary>
        float GapAhead(Mob m, float total)
        {
            float best = 999f;
            if (!_groups.TryGetValue(m.group, out var list) || total <= 0f) return best;
            foreach (var o in list)
            {
                if (o == m) continue;
                float d = Mathf.Repeat(o.startPathS - m.pathS, total);
                if (d > 1e-4f && d < best) best = d;
            }
            return best;
        }

        // ------------------------------------------------------------------
        // チョウ
        // ------------------------------------------------------------------
        void UpdateFlutter(Mob m, float dt)
        {
            if (m.sp.id == "ga" || m.sp.id == "fuyushaku")
            {
                UpdateMoth(m, dt);   // オオミズアオは灯籠の、フユシャクはランプの、あかりのまわり
                return;
            }
            float t = m.anim + m.phase;
            m.timer -= dt;
            // 休んでいるときにしゃくとりむしが近づくと、ぱっと飛び立つ
            if (m.resting && (_head - m.pos).sqrMagnitude < 1.5f * 1.5f) TakeWing(m);
            m.flapBoost = Mathf.MoveTowards(m.flapBoost, 0f, dt * 1.5f);
            if (m.timer <= 0f && TakeThink())
            {
                m.resting = !m.resting && R(0f, 1f) < 0.45f;
                if (m.bid == "koumori") m.resting = false;   // コウモリは、とまらずに飛びつづける
                m.timer = m.resting ? R(2.5f, 5f) : R(6f, 12f);
                m.chase = null;
                if (m.resting)
                {
                    m.target = RestSpot(m, out bool onFlower);
                    if (onFlower) m.timer *= 1.6f;   // 花の上では、長く休む
                }
                else
                {
                    m.target = m.home + new Vector3(R(-m.radius, m.radius), 0f, R(-m.radius, m.radius));
                    // ときどき、仲間と追いかけっこ
                    if (R(0f, 1f) < 0.3f) m.chase = Partner(m);
                    m.chaseUntil = m.anim + R(2.5f, 4.5f);
                }
            }
            float ground = GroundOrWater(m.pos);
            Vector3 goal;
            if (GuideGoal(m, out var guide)) { m.resting = false; m.chase = null; goal = guide; }   // あんないしている
            else if (m.resting) goal = m.target;
            else if (m.chase != null && m.anim < m.chaseUntil && !m.chase.resting)
            {
                // くるくる回りながら追いかけ、らせんをえがいて上へ上がっていく
                goal = m.chase.pos + new Vector3(Mathf.Cos(t * 3f), Mathf.Sin(t * 2f) * 0.3f, Mathf.Sin(t * 3f)) * 0.6f
                    + Vector3.up * (0.8f * Mathf.Clamp01(1f - (m.chaseUntil - m.anim) / 4.5f));
            }
            else
            {
                goal = m.target + new Vector3(Mathf.Sin(t * 0.9f) * 2.2f, 0f, Mathf.Sin(t * 1.7f) * 1.4f);
                goal.y = ground + m.height + Mathf.Sin(t * 2.3f) * 0.7f;
                // コウモリは、ときどき、すーっと急降下して、また上がる
                if (m.bid == "koumori") goal.y -= 1.2f * Mathf.Clamp01((Mathf.Sin(t * 0.45f) - 0.6f) / 0.4f);
            }
            Vector3 d = goal - m.pos;
            // 風に流されながら、はばたいて目的地へ（突風のときは、よけいに流される）
            float gust = Wind.Gust(Time.time);
            // 花にとまる前は、ゆっくり近づいて、はばたきを速く
            float cap = m.sp.speed;
            if (m.resting && d.magnitude < 1f)
            {
                cap *= 0.6f;
                m.flapBoost = Mathf.Max(m.flapBoost, 0.5f);
            }
            // はばたく力で、風に対する速さを目的の速さへ近づける（力には限りがあるので、突風には流される。高い所ほど風が強い）
            Vector3 air = m.resting ? Vector3.zero : Wind.At(m.pos, Time.time, m.pos.y - ground) * (0.4f + 0.4f * gust) + Vector3.up * Wind.Updraft(m.pos, Time.time);
            FlyToward(m, Vector3.ClampMagnitude(d * 1.5f, cap) + air, 3f, FlutterThrust * (1f + m.flapBoost), dt);
            bool flying = !m.resting || d.magnitude > 0.3f;
            if (flying)
            {
                // ひらひら、気まぐれにジグザグ
                if (m.anim > m.jitterNext)
                {
                    m.jitterNext = m.anim + 0.2f;
                    m.jitter = new Vector3(R(-0.8f, 0.8f), R(-0.3f, 0.3f), R(-0.8f, 0.8f));
                }
                m.vel += m.jitter * dt;
                // コウモリは、虫を追うように、ときどき急に向きを変える
                if (m.bid == "koumori" && m.anim > m.hopNext)
                {
                    m.hopNext = m.anim + Ra(0.8f, 1.8f);
                    m.vel += new Vector3(Ra(-1.6f, 1.6f), Ra(-0.3f, 0.3f), Ra(-1.6f, 1.6f));
                }
                // 突風では、ふわっと上がる
                m.vel.y += Mathf.Max(0f, gust - 0.6f) * 1.5f * dt;
                // しゃくとりむしの頭にぶつからないよう、よける
                Vector3 away = m.pos - _head;
                if (away.sqrMagnitude < 0.6f * 0.6f && away.sqrMagnitude > 1e-4f) m.vel += away.normalized * (3f * dt);
            }
            // はばたくたびに、ふわっと浮く
            if (flying) m.vel.y += Mathf.Sin(t * 7f * Mathf.PI * 2f) * 1.6f * dt;
            // 前に物があれば、上へよける
            if (flying && m.vel.sqrMagnitude > 0.01f
                && Physics.Raycast(m.pos, m.vel.normalized, 0.8f, ShakuConst.SurfaceMask, QueryTriggerInteraction.Ignore))
                m.vel += Vector3.up * (3f * dt);
            m.pos += m.vel * dt;
            if (m.pos.y < ground + 0.05f) m.pos.y = ground + 0.05f;
            // 花の上で休んでいるときは、花といっしょに風でゆれる
            if (!flying)
            {
                // 花にとまっていると、花といっしょに風の力でゆれる（ばね：突風で大きく、行き過ぎてもどる）
                Vector3 w = Wind.At(m.target);
                ShakuPhysics.SpringSteps(ref m.sway, ref m.swayVel, w * (w.magnitude * 0.035f), 5f, 0.25f, dt);
                m.pos = m.target + m.sway;
            }
            else m.sway = m.swayVel = Vector3.zero;
            Vector3 hv = new Vector3(m.vel.x, 0f, m.vel.z);
            if (hv.sqrMagnitude > 0.01f) m.fwd = ShakuPhysics.DampDir(m.fwd, hv, 4f, dt);
            m.up = Vector3.up;
            m.airborne = flying;
            // 止まっているときは、ときどき羽を大きく開く
            if (!flying && R(0f, 1f) < dt * 0.35f) m.openWings = 1f;
            m.openWings = Mathf.MoveTowards(m.openWings, 0f, dt * 1.2f);
        }

        /// <summary>
        /// 飛ぶ：はばたく力（推力）で、目的の速さ want（風の分もふくむ）へ近づける。
        /// 推力には上限があるので、急には向きを変えられない。response は近づく速さ。
        /// </summary>
        static void FlyToward(Mob m, Vector3 want, float response, float maxThrust, float dt)
        {
            Vector3 dv = (want - m.vel) * (1f - Mathf.Exp(-response * dt));
            m.vel += Vector3.ClampMagnitude(dv, maxThrust * dt);
        }

        /// <summary>チョウが飛び立つ。</summary>
        void TakeWing(Mob m)
        {
            m.resting = false;
            m.timer = R(4f, 8f);
            m.target = m.home + new Vector3(R(-m.radius, m.radius), 0f, R(-m.radius, m.radius));
            m.vel += Vector3.up * 2f;   // 強くはばたいて、ぱっと舞い上がる
            m.flapBoost = 1f;
        }

        /// <summary>チョウが休む場所：近くの花の上（なければ地面の少し上）。</summary>
        Vector3 RestSpot(Mob m, out bool onFlower)
        {
            onFlower = false;
            if (_flowers.Count > 0)
            {
                Vector3 best = Vector3.zero;
                float bestScore = float.MaxValue;
                for (int k = 0; k < 6; k++)
                {
                    Vector3 f = _flowers[_rng.Next(_flowers.Count)];
                    float d = Vector2.Distance(new Vector2(f.x, f.z), new Vector2(m.home.x, m.home.z));
                    if (d > m.radius + 3f) continue;
                    if (FlowerTaken(m, f)) continue;   // ほかのチョウが休んでいる花にはとまらない
                    float score = Vector3.Distance(f, m.pos) + R(0f, 2f);
                    if (score < bestScore)
                    {
                        bestScore = score;
                        best = f;
                    }
                }
                if (bestScore < float.MaxValue)
                {
                    onFlower = true;
                    return best + Vector3.up * 0.05f;
                }
            }
            Vector3 p = m.pos;
            return new Vector3(p.x, GroundOrWater(p) + 0.15f, p.z);
        }

        bool FlowerTaken(Mob m, Vector3 f)
        {
            foreach (var o in _mobs)
                if (o != m && o.sp.kind == MobKind.Flutter && o.resting && (o.target - f).sqrMagnitude < 0.3f * 0.3f) return true;
            return false;
        }

        /// <summary>追いかけっこの相手（同じ群れの、飛んでいる仲間）。</summary>
        Mob Partner(Mob m)
        {
            if (!_groups.TryGetValue(m.group, out var list)) return null;
            foreach (var o in list)
                if (o != m && !o.resting && (o.pos - m.pos).sqrMagnitude < 6f * 6f) return o;
            return null;
        }

        // ------------------------------------------------------------------
        // 跳ぶ（バッタ・カエル・クモ）
        // ------------------------------------------------------------------
        /// <summary>重力で放物線をえがいて跳ぶ。peak は高い方の端から、さらに上がる高さ。</summary>
        void StartJump(Mob m, Vector3 to, float peak)
        {
            float top = Mathf.Max(m.pos.y, to.y) + Mathf.Max(0.05f, peak);
            float vy = Mathf.Sqrt(2f * Gravity * (top - m.pos.y));
            float tUp = vy / Gravity;
            float tDown = Mathf.Sqrt(2f * (top - to.y) / Gravity);
            float T = Mathf.Max(0.15f, tUp + tDown);
            Vector3 h = to - m.pos;
            h.y = 0f;
            // 空気のてい抗がある分、少し強く跳ぶ（同じ時間で、ねらった場所に着くように）
            m.vel = ShakuPhysics.SolveLaunch(m.pos, to, T, JumpDrag(m));
            // 跳ぶ力には上限がある（遠すぎると、手前に着く）
            m.vel = Vector3.ClampMagnitude(m.vel, MaxJumpSpeed(m));
            m.from = m.pos;
            m.to = to;
            m.dur = T;
            m.t = 0f;
            m.airborne = true;
            m.crouch = 0f;
            if (h.sqrMagnitude > 1e-4f) m.fwd = h.normalized;
        }

        /// <summary>跳ぶ準備：跳ぶ方を向いてから、かがむ。delay 秒たったら跳ぶ。</summary>
        void PrepareJump(Mob m, Vector3 to, float peak, float delay)
        {
            m.launchTo = to;
            m.launchPeak = peak;
            // 速く跳ぶほど、深くかがんで力をためる
            m.jumpSpeed = Mathf.Min(ShakuPhysics.SolveLaunch(m.pos, to, JumpTime(m.pos, to, peak), JumpDrag(m)).magnitude, MaxJumpSpeed(m));
            m.launchAt = m.anim + delay;
        }

        /// <summary>跳ぶ準備の間（跳ぶ方へ向き、かがむ）。跳んだら false。</summary>
        bool UpdateLaunch(Mob m, float dt)
        {
            Vector3 dir = Vector3.ProjectOnPlane(m.launchTo - m.pos, m.up);
            if (dir.sqrMagnitude > 1e-4f) Steer(m, dir, dt, 720f);
            m.crouch = Mathf.MoveTowards(m.crouch, Mathf.Clamp(0.45f + 0.55f * m.jumpSpeed / MaxJumpSpeed(m), 0.45f, 1f), dt * 8f);
            if (m.anim < m.launchAt) return true;
            m.launchAt = -1f;
            StartJump(m, m.launchTo, m.launchPeak);
            return false;
        }

        /// <summary>脚でけり出せる、いちばん速い速さ。</summary>
        static float MaxJumpSpeed(Mob m) => m.bid == "frog" ? 6.5f : m.sp.kind == MobKind.Pouncer ? 4.5f : 8f;

        /// <summary>跳ぶ時間（いちばん高い所まで上がって、着く所まで落ちる時間）。</summary>
        static float JumpTime(Vector3 from, Vector3 to, float peak)
        {
            float top = Mathf.Max(from.y, to.y) + Mathf.Max(0.05f, peak);
            float tUp = Mathf.Sqrt(2f * Gravity * (top - from.y)) / Gravity;
            float tDown = Mathf.Sqrt(2f * (top - to.y) / Gravity);
            return Mathf.Max(0.15f, tUp + tDown);
        }

        /// <summary>跳ぶときの空気のてい抗（小さくて軽い虫ほど大きい）。</summary>
        static float JumpDrag(Mob m) => m.bid == "frog" ? 0.08f : m.sp.kind == MobKind.Pouncer ? 0.5f : 0.3f;

        /// <summary>跳んでいる間：重力と空気のてい抗で飛んで、地面にとどいたら着地する。壁に当たると、はね返る。</summary>
        bool UpdateJump(Mob m, float dt)
        {
            m.t += dt;
            float k = JumpDrag(m);
            int steps = ShakuPhysics.Substeps(dt, out float h);
            for (int i = 0; i < steps; i++)
            {
                m.vel += Vector3.down * Gravity * h;
                m.vel = ShakuPhysics.ApplyDrag(m.vel, Vector3.zero, k, 0f, h);
                Vector3 seg = m.vel * h;
                float len = seg.magnitude;
                if (len > 1e-6f && Physics.Raycast(m.pos + Vector3.up * 0.05f, seg / len, out var hit, len + 0.06f, ShakuConst.SurfaceMask, QueryTriggerInteraction.Ignore))
                {
                    if (hit.normal.y > 0.5f)
                    {
                        m.pos = hit.point;
                        Land(m, hit.normal, ShakuPhysics.MaterialOf(hit.collider), true);
                        return true;
                    }
                    // 壁・裏側に当たったら、材質に合わせてはね返る
                    m.pos += seg / len * Mathf.Max(0f, hit.distance - 0.06f);
                    m.vel = ShakuPhysics.Bounce(m.vel, hit.normal, ShakuPhysics.MaterialOf(hit.collider), Vector3.zero, out _);
                    continue;
                }
                m.pos += seg;
            }
            if (m.t > m.dur * 1.6f || m.pos.y < GroundOrWater(m.pos) - 0.3f)
            {
                m.pos = m.to;
                Land(m);
                return true;
            }
            return false;
        }

        void Land(Mob m) => Land(m, Vector3.up, ShakuPhysics.Ground, false);

        void Land(Mob m, Vector3 n, ShakuPhysics.Material mat, bool fromFlight)
        {
            Vector3 v = m.vel;
            float vn = Mathf.Max(0f, -Vector3.Dot(v, n));
            m.landSpeed = vn;
            m.airborne = false;
            m.vel = Vector3.zero;
            m.fallVel = 0f;
            SnapToSurface(m, 1f, 3f);
            m.joy = Mathf.Max(m.joy, 0.25f);   // 着地でぽよんと
            // 着地でぐっとつぶれる：速く落ちるほど深く、やわらかい所ではやさしく（カエルは脚を広げて大きく）
            m.crouch = m.bid == "frog" ? 1f : Mathf.Clamp(0.35f + vn * 0.09f * (1f - 0.5f * mat.softness), 0.35f, 1f);
            // 横向きの勢いが残っていれば、まさつで止まるまで少しすべる。急な坂では、ずり落ちる
            if (fromFlight)
            {
                Vector3 vt = Vector3.ProjectOnPlane(v, n);
                m.skidMu = mat.friction + LegGrip + (m.sp.kind == MobKind.Pouncer ? 0.8f : 0f);   // ハエトリグモは、脚の先の毛で吸いつく
                m.skidVel = vt.sqrMagnitude > 0.4f * 0.4f ? Vector3.ClampMagnitude(vt, 2.5f) : Vector3.zero;
                float ny = Mathf.Clamp(n.y, 0.05f, 1f);
                float tanSlope = Mathf.Sqrt(Mathf.Max(0f, 1f - ny * ny)) / ny;
                Vector3 downhill = Vector3.ProjectOnPlane(Vector3.down, n);
                if (tanSlope > m.skidMu && downhill.sqrMagnitude > 1e-4f) m.skidVel += downhill.normalized * Mathf.Min(1.5f, (tanSlope - m.skidMu) * 2f);
            }
            m.wantFwd = m.fwd;                  // 跳んだ向きのまま、着地する
            if (m.bid == "grasshopper" && R(0f, 1f) < 0.2f) m.wobble = 1f;   // ときどき、着地でよろける
            if (m.bid == "grasshopper")
            {
                // 着地したあと、くるっと向きを少し変える
                m.glanceTarget = Ra(-40f, 40f);
                m.glanceNext = m.anim + 1.5f;
            }
            if (m.fledJump)
            {
                m.fledJump = false;
                m.watchUntil = m.anim + 1.5f;   // 逃げたあとは、しゃくとりむしを見張る
            }
        }

        /// <summary>着地してすべっている：まさつ（μg）で一定の割合で遅くなって止まる。水には入らない。</summary>
        void UpdateSkid(Mob m, float dt)
        {
            float s = m.skidVel.magnitude;
            float decel = m.skidMu * Gravity * dt;
            Vector3 step = m.skidVel * dt;
            if (s <= decel) m.skidVel = Vector3.zero;
            else m.skidVel *= (s - decel) / s;
            Vector3 next = m.pos + step;
            if (_area.IsUnderwater(next) || !_area.InPlayArea(next))
            {
                m.skidVel = Vector3.zero;
                return;
            }
            m.pos = next;
            SnapToSurface(m, 0.5f, 1.5f, true);
        }

        /// <summary>跳ぶ先の、あいだにある物の高さ（それをこえる高さで跳ぶ）。</summary>
        static float ObstacleHeight(Vector3 a, Vector3 b)
        {
            float top = Mathf.Max(a.y, b.y);
            float need = 0f;
            for (int i = 1; i <= 4; i++)
            {
                Vector3 p = Vector3.Lerp(a, b, i / 5f);
                if (Physics.Raycast(p + Vector3.up * 8f, Vector3.down, out var hit, 16f, ShakuConst.SurfaceMask, QueryTriggerInteraction.Ignore))
                    need = Mathf.Max(need, hit.point.y - top);
            }
            return need;
        }

        void UpdateHopper(Mob m, float dt, bool near, int index)
        {
            bool frog = m.bid == "frog";
            if (m.airborne)
            {
                UpdateJump(m, dt);
                return;
            }
            if (m.launchAt >= 0f && UpdateLaunch(m, dt)) return;
            if (m.airborne) return;
            // カエル：しゃくとりむしを乗せているときは、じっとしている
            if (m.carryingWorm)
            {
                m.timer = Mathf.Max(m.timer, 1f);
                return;
            }
            Vector3 toWorm = _head - m.pos;
            toWorm.y = 0f;
            // 逃げたあとは、しゃくとりむしの方を向いて見張る
            if (m.anim < m.watchUntil)
            {
                if (toWorm.sqrMagnitude > 0.04f) Steer(m, toWorm, dt, 200f);
                return;
            }
            // カエル：近くのしゃくとりむしの方を向いて、じっと見る
            if (frog && toWorm.sqrMagnitude < 4f * 4f && toWorm.sqrMagnitude > 0.04f) Steer(m, toWorm, dt, 90f);
            // バッタは 2.2 まで、カエルは 1.2 まで近づくと逃げる（カエルは水の方へ）
            if (m.sp.id == "yukiusagi" && UpdateHare(m, dt)) return;   // ユキウサギ：ぴたっと止まって、耳を立てる
            float scareR = frog ? 1.2f : m.sp.id == "yukiusagi" ? HareAlert : 2.2f;
            bool scared = toWorm.sqrMagnitude < scareR * scareR;
            // 鳴いているあいだは、歩いたり跳んだりしない（前ばねを立てたまま）
            if (IsCricket(m) && m.anim < m.callUntil && !scared)
            {
                m.curSpeed = 0f;
                return;
            }
            // バッタ：跳ぶ合間に、少し歩く（おどろいたら歩くのをやめて跳ぶ）
            if (!frog && m.anim < m.walkUntil && !scared)
            {
                Walk(m, dt, m.sp.speed, 120f, 2f, near, index);
                return;
            }
            m.curSpeed = 0f;
            m.timer -= dt;
            if (m.timer > 0f && !scared) return;
            if (!scared && !TakeThink()) return;
            m.timer = frog ? R(4f, 8f) : R(2f, 6f);
            if (!frog && !scared && R(0f, 1f) < 0.35f)
            {
                m.walkUntil = m.anim + R(0.6f, 1.5f);
                m.wantFwd = Quaternion.AngleAxis(R(-90f, 90f), Vector3.up) * m.fwd;
                return;
            }
            // 跳ぶ先を選ぶ：逃げるときは、しゃくとりむしから遠い、ひらけた平らな場所へ
            Vector3 best = Vector3.zero;
            float bestScore = float.MinValue;
            for (int tries = 0; tries < 6; tries++)
            {
                float a = R(0f, Mathf.PI * 2f);
                float dist = frog ? R(0.8f, 2.2f) : scared ? R(3.5f, 6f) * HareLeap(m) : R(2f, 5f);   // 逃げるときは遠くまで
                Vector3 dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                if (scared) dir = Vector3.Slerp(Vector3.ProjectOnPlane(m.pos - _head, Vector3.up).normalized, dir, 0.35f).normalized;
                Vector3 target = m.pos + dir * dist;
                Vector3 toHome = m.home - target;
                toHome.y = 0f;
                if (toHome.magnitude > m.radius + 1f && !scared) continue;
                // 高い物（木の幹など）が前にあるときは、その向きには跳ばない
                if (Physics.Raycast(m.pos + Vector3.up * 2.5f, dir, dist * 0.6f, ShakuConst.SurfaceMask, QueryTriggerInteraction.Ignore)) continue;
                if (!Physics.Raycast(target + Vector3.up * 6f, Vector3.down, out var hit, 14f, ShakuConst.SurfaceMask, QueryTriggerInteraction.Ignore)) continue;
                if (_area.IsUnderwater(hit.point) || !_area.InPlayArea(hit.point) || hit.normal.y < 0.6f) continue;
                float score = hit.normal.y + (scared ? Vector3.Distance(hit.point, _head) * 0.5f : R(0f, 0.5f));
                if (frog && scared)
                {
                    // カエルは、水ぎわへ逃げる
                    float wl = _area.WaterLevelAt(hit.point.x, hit.point.z);
                    if (wl > -100f) score += 2f - Mathf.Clamp(hit.point.y - wl, 0f, 2f);
                }
                if (score > bestScore)
                {
                    bestScore = score;
                    best = hit.point;
                }
            }
            if (bestScore == float.MinValue) return;
            float jumpDist = Vector3.Distance(new Vector3(m.pos.x, 0f, m.pos.z), new Vector3(best.x, 0f, best.z));
            // カエルは、いちばん少ない力で遠くへ届く 45 度で跳ぶ（遠くへ跳ぶほど高く）
            float peak = frog ? Mathf.Max(0.25f, ShakuPhysics.OptimalPeak(jumpDist)) : R(1.2f, 2f);
            peak = Mathf.Max(peak, ObstacleHeight(m.pos, best) + 0.4f);   // あいだの物をこえる高さで
            m.fledJump = scared;
            PrepareJump(m, best, peak, scared ? 0.12f : (frog ? 0.25f : 0.15f));
        }

        void UpdatePouncer(Mob m, float dt, bool near, int index)
        {
            if (m.airborne)
            {
                UpdateJump(m, dt);
                return;
            }
            if (m.launchAt >= 0f && UpdateLaunch(m, dt)) return;
            if (m.airborne) return;
            Vector3 toWorm = _head - m.pos;
            toWorm -= m.up * Vector3.Dot(toWorm, m.up);
            float dw = toWorm.magnitude;
            if (dw < 3f && dw > 0.05f)
            {
                // ハエトリグモ：しゃくとりむしが気になって、前脚を上げてじっと見つめる。向きは、かくっ、かくっと変える
                m.raise = Mathf.MoveTowards(m.raise, 1f, dt * 4f);
                m.watchTime += dt;
                if (m.anim > m.glanceNext)
                {
                    m.glanceNext = m.anim + R(0.25f, 0.6f);
                    m.wantFwd = toWorm / dw;
                }
                Steer(m, m.wantFwd, dt, 600f);
                m.curSpeed = 0f;
                // 近づきすぎると、後ずさりする
                if (dw < 0.8f && m.anim > m.backNext)
                {
                    m.backNext = m.anim + 4f;
                    Vector3 spotB = m.pos - toWorm / dw * 0.6f;
                    if (Physics.Raycast(spotB + Vector3.up * 2f, Vector3.down, out var hb, 5f, ShakuConst.SurfaceMask, QueryTriggerInteraction.Ignore)
                        && !_area.IsUnderwater(hb.point) && hb.normal.y > 0.3f)
                        PrepareJump(m, hb.point, 0.15f, 0.12f);
                    return;
                }
                // しばらく見つめていると、ぴょんと近くへ跳んでくる（上には乗らない）
                if (m.watchTime > 3f && dw > 1.2f && m.anim > m.hopNext)
                {
                    m.hopNext = m.anim + 8f;
                    Vector3 spot = m.pos + toWorm / dw * (dw - 0.8f);
                    if (Physics.Raycast(spot + Vector3.up * 2f, Vector3.down, out var hit, 5f, ShakuConst.SurfaceMask, QueryTriggerInteraction.Ignore)
                        && !_area.IsUnderwater(hit.point) && hit.normal.y > 0.3f)
                        PrepareJump(m, hit.point, 0.25f, 0.2f);
                }
                return;
            }
            m.raise = Mathf.MoveTowards(m.raise, 0f, dt * 3f);
            m.watchTime = 0f;
            m.timer -= dt;
            if (m.timer <= 0f && TakeThink())
            {
                float roll = R(0f, 1f);
                if (roll < 0.25f)
                {
                    // ぴょん（かがんでから）。少し高い所があれば、そこへ跳び上がる
                    Vector3 toHome = m.home - m.pos;
                    toHome.y = 0f;
                    bool found = false;
                    Vector3 bestHop = Vector3.zero;
                    for (int k = 0; k < 3; k++)
                    {
                        Vector3 dir = Quaternion.AngleAxis(R(-60f, 60f), Vector3.up) * Vector3.ProjectOnPlane(m.fwd, Vector3.up).normalized;
                        if (toHome.magnitude > m.radius) dir = toHome.normalized;
                        Vector3 target = m.pos + dir * R(0.4f, 1.0f);
                        if (!Physics.Raycast(target + Vector3.up * 2f, Vector3.down, out var hit, 5f, ShakuConst.SurfaceMask, QueryTriggerInteraction.Ignore)
                            || _area.IsUnderwater(hit.point) || hit.normal.y < 0.3f || hit.point.y > m.pos.y + 0.5f) continue;
                        if (!found || hit.point.y > bestHop.y)
                        {
                            bestHop = hit.point;
                            found = true;
                        }
                    }
                    if (found) PrepareJump(m, bestHop, R(0.15f, 0.35f), 0.15f);
                    m.timer = R(1.5f, 3f);
                    return;
                }
                // ときどき、前脚で顔の手入れ
                if (roll > 0.92f)
                {
                    m.groomUntil = m.anim + 1.2f;
                    m.speedMul = 0f;
                    m.timer = 1.2f;
                    return;
                }
                // ちょこちょこ歩いては止まる
                m.speedMul = roll < 0.55f ? 0f : R(0.9f, 1.4f);
                m.timer = R(0.4f, 1.4f);
                m.wantFwd = (Quaternion.AngleAxis(R(-80f, 80f), m.up) * m.fwd).normalized;
            }
            // かくっと向きを変えてから、ちょこちょこ歩く
            Walk(m, dt, m.sp.speed * m.speedMul * m.pace, 540f, 6f, near, index);
        }

        // ------------------------------------------------------------------
        // カマキリ
        // ------------------------------------------------------------------
        void UpdateStalker(Mob m, float dt, bool near, int index)
        {
            Vector3 toWorm = _head - m.pos;
            toWorm.y = 0f;
            float dw = toWorm.magnitude;
            bool alert = dw < 6f && !m.carryingWorm;
            // 近くを飛ぶチョウにも、かまをかまえる（0.3 秒ごとにさがす）
            if (alert) m.prey = null;
            else if (m.anim > m.jitterNext)
            {
                m.jitterNext = m.anim + 0.3f;
                m.prey = FlyerNear(m, 2.5f);
            }
            bool hunting = !alert && m.prey != null && m.prey.airborne && (m.prey.pos - m.pos).sqrMagnitude < 3f * 3f;
            // 近づくと向きを変え、かまを持ち上げる
            m.raise = Mathf.MoveTowards(m.raise, alert ? 1f : hunting ? 0.8f : 0f, dt * (alert || hunting ? 2.5f : 0.8f));
            // かまは、ばねのようにすばやく出て、反動で少し引いてからもどる
            ShakuPhysics.SpringExact(ref m.strike, ref m.strikeVel, 0f, 14f, 0.35f, dt);
            m.strike = Mathf.Clamp(m.strike, -0.35f, 1.15f);
            if (alert)
            {
                // 向きは、少しずつ、かくっと変える
                if (m.anim > m.glanceNext && dw > 0.05f)
                {
                    m.glanceNext = m.anim + R(0.3f, 0.7f);
                    m.wantFwd = toWorm / dw;
                }
                Steer(m, m.wantFwd, dt, 160f);
                m.curSpeed = 0f;
                // とても近づくと、かまをすばやくくり出す（あたらない）
                if (dw < 1.1f && m.raise > 0.8f && m.anim > m.strikeNext)
                {
                    m.strike = Mathf.Max(m.strike, 0f);
                    m.strikeVel = 24f;
                    m.strikeNext = m.anim + 5f;
                }
                return;
            }
            if (hunting)
            {
                // チョウの方へ、ゆっくり向きを変えて、じっと待つ
                Vector3 toP = Vector3.ProjectOnPlane(m.prey.pos - m.pos, Vector3.up);
                if (toP.sqrMagnitude > 1e-4f) Steer(m, toP.normalized, dt, 120f);
                m.curSpeed = 0f;
                return;
            }
            m.timer -= dt;
            if (m.timer <= 0f)
            {
                bool walk = R(0f, 1f) < 0.35f;
                m.speedMul = walk ? 1f : 0f;
                m.timer = walk ? R(1.5f, 3f) : R(4f, 9f);
                // 止まっているときは、ときどき、かまの手入れ
                if (!walk && R(0f, 1f) < 0.4f) m.groomUntil = m.anim + 1.2f;
                Vector3 toHome = m.home - m.pos;
                toHome.y = 0f;
                Vector3 f = Quaternion.AngleAxis(R(-50f, 50f), Vector3.up) * m.fwd;
                if (toHome.magnitude > m.radius) f = toHome.normalized;
                m.wantFwd = Vector3.ProjectOnPlane(f, Vector3.up).normalized;
            }
            // 歩くときは、風にゆれる葉のように、少し進んでは止まる
            float wantSpeed = m.sp.speed * m.speedMul;
            if (m.speedMul > 0f) wantSpeed *= Mathf.Max(0f, Mathf.Sin(m.anim * 3.2f + m.phase)) * 1.6f;
            Walk(m, dt, wantSpeed, 60f, 1.5f, near, index, false);
        }

        /// <summary>近くを飛んでいるチョウ（カマキリがかまをかまえる）。</summary>
        Mob FlyerNear(Mob m, float r)
        {
            int n = Gather(m.pos, r + 3f, _gNear);
            Mob best = null;
            float bestD = r * r;
            for (int k = 0; k < n; k++)
            {
                var o = _mobs[_gNear[k]];
                if (o == m || !o.airborne || (o.bid != "butterfly" && o.bid != "monshiro")) continue;
                float d = (o.startPos - m.pos).sqrMagnitude;
                if (d < bestD)
                {
                    bestD = d;
                    best = o;
                }
            }
            return best;
        }

        // ------------------------------------------------------------------
        // 鳥
        // ------------------------------------------------------------------
        void UpdateBird(Mob m, float dt)
        {
            if (m.sp.id == "manta")
            {
                UpdateManta(m, dt);
                return;
            }
            if (m.sp.id == "fukurou")
            {
                UpdateOwl(m, dt);
                return;
            }
            if (m.sp.id == "shimaenaga" || m.sp.id == "robin")
            {
                UpdateTit(m, dt);   // シマエナガは、枝にとまったまま（地面を跳ねまわらない）
                return;
            }
            bool crow = m.bid == "crow";
            m.turnHop = Mathf.MoveTowards(m.turnHop, 0f, dt * 5f);
            if (m.airborne)
            {
                FlyBird(m, dt);
                return;
            }
            if (m.launchAt >= 0f)
            {
                // 飛び立つ前に、一瞬かがむ
                m.crouch = Mathf.MoveTowards(m.crouch, 1f, dt * 10f);
                if (m.anim >= m.launchAt)
                {
                    m.launchAt = -1f;
                    TakeOff(m, crow);
                }
                return;
            }
            m.timer -= dt;
            float flee = m.sp.fleeRadius * FearScale(m);   // なかよしの鳥は、近くまで来させてくれる
            float dWorm = (_head - m.pos).magnitude;
            bool scared = dWorm < flee;
            bool alarmed = m.alarmAt >= 0f && m.anim >= m.alarmAt;
            // 少し近づかれると、ついばむのをやめて頭を上げ、そちらを向いて警戒する
            bool alert = !scared && dWorm < flee * 1.6f;
            m.alertK = Mathf.MoveTowards(m.alertK, alert ? 1f : 0f, dt * 4f);
            if (dWorm > flee * 2f) m.sideHopped = false;
            // 羽をふくらませる（ときどき）
            if (m.anim > m.puffNext)
            {
                m.puffNext = m.anim + R(6f, 12f);
                m.puffUntil = m.anim + (m.sp.id == "shimaenaga" ? 2.6f : 0.4f);   // シマエナガは、しばらく、まんまるのまま
            }
            // スズメは、ときどき羽をぴっと動かす（羽づくろい）
            if (!crow && m.anim > m.flickNext)
            {
                m.flickNext = m.anim + R(3f, 8f);
                m.flickUntil = m.anim + 0.25f;
            }
            if (scared || alarmed || m.timer <= 0f)
            {
                m.alarmAt = -1f;
                m.launchAt = m.anim + (scared ? 0.1f : 0.25f);
                if (scared) AlarmFlock(m);   // 仲間も、少しおくれていっせいに飛び立つ
                return;
            }
            if (alert && !scared && !alarmed)
            {
                m.resting = false;
                Vector3 toW = Vector3.ProjectOnPlane(_head - m.pos, Vector3.up);
                if (toW.sqrMagnitude > 1e-4f) m.fwd = ShakuPhysics.DampDir(m.fwd, toW, 4f, dt);
                // カラス：もう少し近づかれると、横へぴょんとよける
                if (crow && !m.sideHopped && dWorm < flee * 1.3f)
                {
                    m.sideHopped = true;
                    Vector3 away = Vector3.ProjectOnPlane(m.pos - _head, Vector3.up).normalized;
                    m.target = m.pos + Quaternion.AngleAxis(R(-40f, 40f), Vector3.up) * away * 1.5f;
                    m.t = 0.6f;
                    m.hopNext = m.anim + 0.6f;   // ぴょん、ぴょんと跳ねる
                }
                else if (!m.sideHopped || m.t <= 0f) return;
            }
            // ちょんちょん跳ねて歩く（カラスはのしのし、ハトは首をふりながら歩く）・ついばむ
            bool pigeon = m.bid == "hato";
            // カラス・ハトは、歩きながらなめらかに向きを変える（スズメは、ぴょんと跳ねて一度に向きを変える）
            bool smooth = crow || pigeon;
            m.t -= dt;
            if (m.t <= 0f)
            {
                m.t = crow ? R(0.8f, 2f) : pigeon ? R(0.6f, 1.5f) : R(0.4f, 1.2f);
                float a = R(-90f, 90f);
                Vector3 nf = (Quaternion.AngleAxis(a, Vector3.up) * (smooth ? m.wantFwd : m.fwd)).normalized;
                Vector3 toHome = (m.group.path.Count > 0 ? m.group.path[m.landIndex] : m.home) - m.pos;
                toHome.y = 0f;
                if (toHome.magnitude > 4f * (crow ? 3f : 1f)) nf = toHome.normalized;
                // スズメは、仲間からはなれすぎない
                if (!crow && _groups.TryGetValue(m.group, out var flock) && flock.Count > 1)
                {
                    Vector3 c = Vector3.zero;
                    int n = 0;
                    foreach (var o in flock) if (!o.airborne) { c += o.pos; n++; }
                    if (n > 1)
                    {
                        Vector3 toC = c / n - m.pos;
                        toC.y = 0f;
                        if (toC.magnitude > 2.5f) nf = toC.normalized;
                    }
                }
                m.target = m.pos + nf * (crow ? R(1.5f, 3f) : pigeon ? R(1f, 2.2f) : R(0.5f, 1.2f));
                if (smooth) m.wantFwd = nf;
                else
                {
                    if (Vector3.Angle(m.fwd, nf) > 30f) m.turnHop = 1f;
                    m.fwd = nf;
                }
                // 急な所（キノコのかさのふちなど）・水の中へは行かない
                if (Physics.Raycast(m.target + Vector3.up * 3f, Vector3.down, out var th, 8f, ShakuConst.SurfaceMask, QueryTriggerInteraction.Ignore)
                    && (th.normal.y < 0.85f || Mathf.Abs(th.point.y - m.pos.y) > 0.6f * m.scale || _area.IsUnderwater(th.point)))
                    m.target = m.pos;
                m.resting = R(0f, 1f) < 0.4f;   // ついばむ
                if (crow && !m.sp.IsRare && R(0f, 1f) < 0.07f) Caw(m, 0.6f);
            }
            if (smooth && !(pigeon && m.act == ActSpecial)) m.fwd = ShakuPhysics.DampDir(m.fwd, m.wantFwd, 5f, dt);
            if (!m.resting)
            {
                Vector3 d = m.target - m.pos;
                d.y = 0f;
                // 歩く速さは一羽ずつ少しちがう。フラミンゴは、ゆったり大きな歩幅で
                float step = (crow ? (m.sp.id == "flamingo" ? 1.6f : 2.5f) : pigeon ? 2.2f : 2.2f) * m.pace * dt;
                if (smooth && Vector3.Angle(m.fwd, d) > 35f) step *= 0.2f;   // 行く方を向いてから歩きだす
                if (d.magnitude > step) m.pos += d.normalized * step;
                SnapToSurface(m, 3f, 6f);
            }
        }

        void FlyBird(Mob m, float dt)
        {
            m.t += dt / m.dur;
            float k = Mathf.Clamp01(m.t);
            float e = ShakuMath.Smooth01(k);
            Vector3 p = Vector3.Lerp(m.from, m.to, e);
            // 飛び立ちは急に上がり、下りはゆるやかに
            p.y += m.arc * Mathf.Sin(Mathf.PI * Mathf.Pow(k, 0.7f));
            // 飛ぶ道は少しふくらませる（一直線には飛ばない）
            p += m.bow * Mathf.Sin(Mathf.PI * k);
            // 飛び立つときは、風に向かって
            p += m.windKick * Mathf.Sin(Mathf.PI * Mathf.Clamp01(k / 0.35f));
            // カラスは、下りる前にひと回り旋回する
            if (m.circleR > 0f && k > 0.6f)
            {
                float ph = (k - 0.6f) / 0.4f;
                float a = ph * Mathf.PI * 2f;
                p += new Vector3(Mathf.Sin(a), 0f, 1f - Mathf.Cos(a)) * (m.circleR * Mathf.Sin(Mathf.PI * ph));
            }
            Vector3 dir = p - m.pos;
            m.vel = dir / Mathf.Max(dt, 1e-4f);
            m.pos = p;
            Vector3 hd = new Vector3(dir.x, 0f, dir.z);
            if (hd.sqrMagnitude > 1e-5f) m.fwd = ShakuPhysics.DampDir(m.fwd, hd, 5f, dt);
            m.up = Vector3.up;
            // 着地の前は、羽をはげしく動かしてブレーキ
            m.flare = k > 0.85f ? Mathf.InverseLerp(0.85f, 1f, k) : 0f;
            if (k >= 1f)
            {
                m.airborne = false;
                m.flare = 0f;
                m.wingSettleUntil = m.anim + 0.35f;   // 広げた羽を、少しずつとじる
                m.wantFwd = m.fwd;
                m.timer = m.sp.id == "fukurou" ? R(70f, 130f) : R(25f, 50f);   // フクロウは、長くじっとしている
                m.t = 0f;
                m.crouch = 0.6f;
                SnapToSurface(m, 3f, 6f);
            }
        }

        /// <summary>群れの仲間に知らせる（少しおくれて、いっせいに飛び立つ）。</summary>
        void AlarmFlock(Mob m)
        {
            if (!_groups.TryGetValue(m.group, out var list)) return;
            foreach (var o in list)
                if (o != m && !o.airborne && o.launchAt < 0f && o.alarmAt < 0f && (o.pos - m.pos).sqrMagnitude < 8f * 8f)
                    o.alarmAt = o.anim + R(0.15f, 0.6f);
        }

        /// <summary>鳥が下りられる平らな場所（中心のまわりで、いちばん平らで上を向いた所）。</summary>
        bool FlatLanding(Vector3 around, float spread, out Vector3 spot, float minY = float.NegativeInfinity)
        {
            spot = around;
            float best = -1f;
            for (int i = 0; i < 9; i++)
            {
                float a = i * 2.39996f;
                float r = i == 0 ? 0f : spread * Mathf.Sqrt(i / 8f);
                Vector3 p = around + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * r;
                if (!Physics.Raycast(p + Vector3.up * 60f, Vector3.down, out var hit, 120f, ShakuConst.SurfaceMask, QueryTriggerInteraction.Ignore)) continue;
                if (hit.point.y < minY) continue;                                   // 高い所から、下の地面へは下りない
                if (_area.IsUnderwater(hit.point + Vector3.up * 0.02f)) continue;   // 水の上には下りない
                if (hit.normal.y > best)
                {
                    best = hit.normal.y;
                    spot = hit.point;
                }
                if (best > 0.97f) break;
            }
            return best > 0.85f;
        }

        /// <summary>真上から見た、その場所のいちばん上の面の高さ（なければ、その点の高さ）。</summary>
        static float TopBelow(Vector3 p)
        {
            return Physics.Raycast(p + Vector3.up * 60f, Vector3.down, out var hit, 120f, ShakuConst.SurfaceMask, QueryTriggerInteraction.Ignore) ? hit.point.y : p.y;
        }

        void TakeOff(Mob m, bool crow)
        {
            Vector3 dest = m.home;
            var spots = m.group.path;
            float avoid = m.sp.fleeRadius * FearScale(m) * 1.5f;
            // 下りる場所は、しゃくとりむしから十分はなれた所を選ぶ
            for (int tries = 0; tries < 4; tries++)
            {
                if (spots.Count > 1)
                {
                    int next = (m.landIndex + 1 + _rng.Next(spots.Count - 1)) % spots.Count;
                    m.landIndex = next;
                    dest = spots[next] + new Vector3(R(-1.5f, 1.5f), 0f, R(-1.5f, 1.5f)) * (crow ? 2f : m.sp.id == "robin" || m.sp.id == "fukurou" ? 0f : m.sp.id == "tsubame" || m.sp.id == "shimaenaga" ? 0.3f : 1f);
                }
                else
                {
                    float a = R(0f, Mathf.PI * 2f);
                    dest = m.home + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * R(6f, 14f);
                }
                if (Vector2.Distance(new Vector2(dest.x, dest.z), new Vector2(_head.x, _head.z)) > avoid) break;
            }
            // コマドリ・フクロウは、とまり木（くいの頭・ランプの屋根・枝・岩の上）の上に、そのまま（まわりの平らな地面をえらばない）
            float spread = crow ? 3f : m.sp.id == "robin" || m.sp.id == "fukurou" ? 0.2f : 1.5f;
            if (FlatLanding(dest, spread, out var spot)) dest = spot;
            // とまり木の上が平らでない（屋根の上の点など）ときは、少し広く、同じくらい高い、平らな所（屋根のむね）
            else if (spread < 1.5f && FlatLanding(dest, 1.5f, out spot, TopBelow(dest) - 2f)) dest = spot;
            else if (spots.Count > 0 && FlatLanding(spots[m.landIndex], spread, out spot)) dest = spot;
            m.from = m.pos;
            m.to = dest;
            m.t = 0f;
            float dist = Vector3.Distance(m.from, m.to);
            bool swallow = m.sp.id == "tsubame";
            m.dur = Mathf.Max(swallow ? 1.6f : 2.5f, dist / (crow ? 9f : swallow ? 11f : 7f)) * R(0.85f, 1.15f);   // 飛ぶ速さは毎回少しちがう
            m.arc = crow ? R(22f, 32f) : swallow ? R(2f, 5f) : R(10f, 16f);   // ツバメは、天井の下を低くすいっと
            m.windKick = -Wind.Direction(Time.time) * R(1f, 2f);
            m.circleR = crow ? R(2.5f, 4f) : 0f;
            Vector3 flat = Vector3.ProjectOnPlane(m.to - m.from, Vector3.up);
            m.bow = flat.sqrMagnitude > 1e-4f ? Vector3.Cross(Vector3.up, flat.normalized) * (R(-0.2f, 0.2f) * dist) : Vector3.zero;
            m.airborne = true;
            m.resting = false;
            m.crouch = 0f;
            if (crow) Caw(m, 0.9f);
        }

        /// <summary>カラスの鳴き声（カメラから遠いほど小さく）。</summary>
        void Caw(Mob m, float loud)
        {
            m.callUntil = m.anim + 0.5f;   // 鳴くときは、首をのばして体を前へ出す
            Camera cam = Camera.main;
            if (cam == null || !Application.isPlaying) return;
            float dist = Vector3.Distance(cam.transform.position, m.pos);
            float vol = Mathf.Clamp01(1f - dist / 70f) * loud;
            if (vol <= 0.05f) return;
            InchwormController.Instance?.HearSound(m.pos, loud);   // しゃくとりむしが、声の方を見る
            if (m.sp.id == "kamome") AudioManager.Instance?.Gull(vol);   // カモメは「ミャーオ」
            else AudioManager.Instance?.Caw(vol);
        }

        // ------------------------------------------------------------------
        // マンタ
        // ------------------------------------------------------------------
        /// <summary>マンタの、泳ぐ高さ（せなかが水面から少し出る）。</summary>
        public const float MantaSwimY = -0.6f;

        static Vector3 MantaPoint(float a)
        {
            Vector2 c = CoastLayout.MantaBay, r = CoastLayout.MantaLoop;
            return new Vector3(c.x + Mathf.Cos(a) * r.x, MantaSwimY, c.y + Mathf.Sin(a) * r.y);
        }

        void StartManta(Mob m)
        {
            m.t = R(0f, Mathf.PI * 2f);
            m.pos = MantaPoint(m.t);
            Vector3 ahead = MantaPoint(m.t + 0.05f) - m.pos;
            m.fwd = new Vector3(ahead.x, 0f, ahead.z).normalized;
            m.airborne = true;
            m.hopNext = R(6f, 12f);
        }

        /// <summary>
        /// マンタ（カモメのかわりに、まれにいる）：沖の海を、大きな輪をえがいてゆったり泳ぐ（せなかとむなびれの先が、水面から出る）。
        /// ときどき、海の上へ、ざぶんとジャンプする。浜には上がらない。
        /// </summary>
        void UpdateManta(Mob m, float dt)
        {
            Vector2 r = CoastLayout.MantaLoop;
            m.airborne = true;
            m.t += dt * m.sp.speed * m.pace / ((r.x + r.y) * 0.5f);
            Vector3 p = MantaPoint(m.t);
            p.y += 0.12f * Mathf.Sin(m.anim * 0.7f + m.phase);
            Camera cam = Camera.main;
            float loud = cam != null && Application.isPlaying ? Mathf.Clamp01(1f - Vector3.Distance(cam.transform.position, m.pos) / 80f) : 0f;
            if (!m.leaping && m.anim > m.hopNext)
            {
                m.leaping = true;
                m.leapT = 0f;
                Splashed?.Invoke(new Vector3(p.x, CoastLayout.SeaLevel, p.z), 0.8f, loud);
            }
            if (m.leaping)
            {
                // 水から飛び出して、弧をえがいて、また海へ
                m.leapT += dt / 2.4f;
                float k = Mathf.Clamp01(m.leapT);
                p.y = MantaSwimY + 4.6f * Mathf.Sin(Mathf.PI * k);
                if (k >= 1f)
                {
                    m.leaping = false;
                    m.hopNext = m.anim + R(14f, 26f);
                    Splashed?.Invoke(new Vector3(p.x, CoastLayout.SeaLevel, p.z), 1f, loud);
                }
            }
            Vector3 d = p - m.pos;
            m.vel = d / Mathf.Max(dt, 1e-4f);
            m.pos = p;
            Vector3 hd = new Vector3(d.x, 0f, d.z);
            if (hd.sqrMagnitude > 1e-6f) m.fwd = ShakuPhysics.DampDir(m.fwd, hd, 4f, dt);
            m.up = Vector3.up;
        }

        // ------------------------------------------------------------------
        // アメンボ
        // ------------------------------------------------------------------
        void UpdateSkater(Mob m, float dt)
        {
            if (m.bid == "gengorou")
            {
                if (m.anim > m.diveNext)
                {
                    m.diveNext = m.anim + R(3f, 7f);
                    m.digDown = !m.digDown;   // もぐる / 水面へ
                }
                m.dive = Mathf.MoveTowards(m.dive, m.digDown ? 1f : 0f, dt * 0.8f);
            }
            m.timer -= dt;
            Vector3 away = m.pos - _head;
            away.y = 0f;
            bool scared = away.sqrMagnitude < 2f * 2f;
            Vector3 flowNow = FlowAt(m.pos);
            if (m.timer <= 0f || scared)
            {
                m.timer = R(0.8f, 2.2f);
                float a = R(0f, Mathf.PI * 2f);
                Vector3 f = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                // 流れのある所では、上流を向いて休む
                if (flowNow.sqrMagnitude > 0.0025f && R(0f, 1f) < 0.5f) f = -flowNow.normalized;
                Vector3 toHome = m.home - m.pos;
                toHome.y = 0f;
                if (toHome.magnitude > m.radius) f = toHome.normalized;
                if (scared) f = away.normalized;   // しゃくとりむしから、すいっと逃げる
                m.wantFwd = f;
            }
            // 滝のふち（水面の高さが急に変わる所）には近づかない
            float wlHere = _area.WaterLevelAt(m.pos.x, m.pos.z);
            Vector3 ahead = m.pos + m.fwd * 1.2f;
            if (Mathf.Abs(_area.WaterLevelAt(ahead.x, ahead.z) - wlHere) > 0.3f) m.wantFwd = -m.fwd;
            // 仲間とは、少し間をあける（ぶつかったときのはね返りは、ResolveContacts でまとめて解く）
            if (_groups.TryGetValue(m.group, out var pals))
                foreach (var o in pals)
                {
                    if (o == m) continue;
                    Vector3 d = m.startPos - o.startPos;
                    d.y = 0f;
                    float dd = d.sqrMagnitude;
                    if (dd < 0.6f * 0.6f && dd > 1e-4f) m.vel += d.normalized * (0.8f * dt);
                }
            // 向きを変えてから、足でこいで進む（こいだあとは、すーっとすべる）
            Steer(m, m.wantFwd, dt, 240f);
            float before = m.rowPhase;
            m.rowPhase += dt * (scared ? 5f : 2.2f);   // おどろくと、すばやく何度もこぐ
            if (Mathf.Floor(m.rowPhase) > Mathf.Floor(before)) m.vel += m.fwd * (m.sp.speed * (scared ? 1.6f : 0.8f));
            // 水のてい抗は、水に対する速さにかかる（川では、流れといっしょに流される）
            Vector3 flow = FlowAt(m.pos);
            // 脚を広げた体は、前後にはすべりやすく、横にはすべりにくい。強い風のときは、水面を少し流される
            Vector3 water = flow + Wind.At(m.pos, Time.time, 0.05f) * 0.06f;
            Vector3 rel = m.vel - water;
            rel.y = 0f;
            Vector3 fw = Vector3.ProjectOnPlane(m.fwd, Vector3.up);
            fw = fw.sqrMagnitude > 1e-4f ? fw.normalized : Vector3.forward;
            float along = Vector3.Dot(rel, fw);
            Vector3 lateral = rel - fw * along;
            m.vel = water + fw * (along * Mathf.Exp(-1.6f * dt)) + lateral * Mathf.Exp(-4f * dt);
            // 岸が近いと向きを変え、岸に当たった分は少しはね返る
            if (m.vel.sqrMagnitude > 0.01f && !OnWater(m.pos + m.vel.normalized * 0.6f))
            {
                m.wantFwd = Quaternion.AngleAxis(R(120f, 170f) * Sign(), Vector3.up) * m.fwd;
                m.vel = ShakuPhysics.Bounce(m.vel, BankNormal(m.pos, m.vel), Bank, flow, out _);
            }
            m.vel = ShakuPhysics.Sanitize(m.vel, 5f);
            Vector3 next = m.pos + m.vel * dt;
            if (!OnWater(next)) next = m.pos;
            // 水面の高さに合わせる（川は場所によって水面の高さがちがう）
            float wl = _area.WaterLevelAt(next.x, next.z);
            m.pos = new Vector3(next.x, wl > -100f ? wl : m.home.y, next.z);
            m.up = Vector3.up;
            m.gait = m.rowPhase * Mathf.PI * 2f;   // 脚の動きは、こぐ動きに合わせる
        }

        /// <summary>岸の向き（水の方を向く）。まわりの水のある方向をたしあわせる。</summary>
        Vector3 BankNormal(Vector3 p, Vector3 vel)
        {
            Vector3 sum = Vector3.zero;
            for (int k = 0; k < 8; k++)
            {
                float a = k * Mathf.PI / 4f;
                Vector3 dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                if (OnWater(p + dir * 0.6f)) sum += dir;
            }
            if (sum.sqrMagnitude > 1e-4f) return sum.normalized;
            Vector3 back = new Vector3(-vel.x, 0f, -vel.z);
            return back.sqrMagnitude > 1e-6f ? back.normalized : Vector3.forward;
        }

        // ------------------------------------------------------------------
        // トンボ・ホタル
        // ------------------------------------------------------------------
        void UpdateHover(Mob m, float dt)
        {
            if (m.bid == "firefly")
            {
                UpdateFirefly(m, dt);
                return;
            }
            m.timer -= dt;
            m.droop = m.perched ? Mathf.MoveTowards(m.droop, 1f, dt * 0.5f) : 0f;   // とまっていると、羽が少しずつたれる
            // ときどき、すいっと急に向きを変える
            if (!m.perched && m.vel.sqrMagnitude > 1f && R(0f, 1f) < dt * 0.6f)
                m.target = m.home + new Vector3(R(-m.radius, m.radius), 0f, R(-m.radius, m.radius));
            if (m.timer <= 0f && TakeThink())
            {
                if (m.perched) m.vel += Vector3.up * 1.2f;   // とまっていた所から、ぱっと上へ飛び立つ
                m.perched = false;
                m.prey = null;
                // ときどき、近くを飛ぶ虫を追いかける（つかまえはしない）
                if (R(0f, 1f) < 0.15f)
                {
                    // 格子で近くだけを見る（一覧で先にあるものを選ぶのは、前と同じ）
                    int n = Gather(m.pos, 6f + 3f, _gNear);
                    int pick = int.MaxValue;
                    for (int k = 0; k < n; k++)
                    {
                        int j = _gNear[k];
                        var o = _mobs[j];
                        if (j < pick && o != m && o.sp.kind == MobKind.Flutter && o.airborne && (o.pos - m.pos).sqrMagnitude < 36f) pick = j;
                    }
                    if (pick != int.MaxValue) m.prey = _mobs[pick];
                    if (m.prey != null)
                    {
                        m.preyUntil = m.anim + 2f;
                        m.timer = 2f;
                    }
                }
                if (m.prey != null) { }
                else if (R(0f, 1f) < 0.2f && TryPerch(m, out var spot))
                {
                    // ときどき、花や石の上にとまって休む
                    m.perched = true;
                    m.target = spot;
                    m.timer = R(3f, 6f);
                }
                else
                {
                    // 見回り：なわばりの両はしを、行ったり来たり
                    m.patrol = -m.patrol;
                    Vector3 axis = new Vector3(Mathf.Cos(m.phase), 0f, Mathf.Sin(m.phase));
                    m.target = m.home + axis * (m.radius * 0.7f * m.patrol) + new Vector3(R(-1f, 1f), 0f, R(-1f, 1f)) * (m.radius * 0.3f);
                    m.timer = R(1.2f, 3f);
                }
            }
            Vector3 goal = m.perched ? m.target
                : new Vector3(m.target.x, GroundOrWater(m.target) + m.height + Mathf.Sin(m.anim * 1.3f + m.phase) * 0.5f, m.target.z);
            if (m.prey != null && m.anim < m.preyUntil) goal = m.prey.pos + new Vector3(0.4f, 0.2f, 0.4f);
            if (GuideGoal(m, out var guide)) { m.perched = false; m.prey = null; goal = guide; }   // あんないしている
            Vector3 d = goal - m.pos;
            float dist = d.magnitude;
            // すいっと飛んで、ぴたっと止まる
            bool dart = dist > 0.4f;
            Vector3 want = dart ? d / dist * (m.sp.speed * Mathf.Clamp01(dist / 0.8f + 0.3f)) : Vector3.zero;
            want += Wind.At(m.pos, Time.time, m.pos.y - GroundOrWater(m.pos)) * 0.15f;
            if (!dart && !m.perched)
                want += new Vector3(Mathf.Sin(m.anim * 13f), Mathf.Sin(m.anim * 11f), Mathf.Cos(m.anim * 12f)) * 0.08f;   // その場でふるえるようにホバリング
            // すいっと飛ぶ力は強いが、上限がある
            FlyToward(m, want, dart ? 4f : 9f, HoverThrust, dt);
            if (!m.perched)
            {
                // しゃくとりむしの頭や、前の物・地面にぶつからないよう、よける
                Vector3 away = m.pos - _head;
                if (away.sqrMagnitude < 0.6f * 0.6f && away.sqrMagnitude > 1e-4f) m.vel += away.normalized * (3f * dt);
                if (m.vel.sqrMagnitude > 0.01f && Physics.Raycast(m.pos, m.vel.normalized, 0.8f, ShakuConst.SurfaceMask, QueryTriggerInteraction.Ignore))
                    m.vel += Vector3.up * (3f * dt);
                if (m.pos.y < GroundOrWater(m.pos) + 0.25f) m.vel.y += 2f * dt;
            }
            m.pos += m.vel * dt;
            if (m.perched && dist < 0.05f)
            {
                m.pos = m.target;
                m.vel = Vector3.zero;
            }
            Vector3 hv = new Vector3(m.vel.x, 0f, m.vel.z);
            if (hv.sqrMagnitude > 0.04f) m.fwd = ShakuPhysics.DampDir(m.fwd, hv, 5f, dt);
            else if (!m.perched)
            {
                // その場でホバリングするときは、風上を向く（向かい風をうけて、その場にとどまる）
                Vector3 w = Wind.At(m.pos);
                w.y = 0f;
                if (w.sqrMagnitude > 0.04f) m.fwd = ShakuPhysics.DampDir(m.fwd, -w, 2.5f, dt);
            }
            m.up = Vector3.up;
            m.airborne = !(m.perched && dist < 0.1f);
            m.resting = !m.airborne;
        }

        /// <summary>トンボがとまる場所：なわばりの中の花の上か、石などの物の上。</summary>
        bool TryPerch(Mob m, out Vector3 spot)
        {
            spot = Vector3.zero;
            for (int k = 0; k < 4 && _flowers.Count > 0; k++)
            {
                Vector3 f = _flowers[_rng.Next(_flowers.Count)];
                if (Vector2.Distance(new Vector2(f.x, f.z), new Vector2(m.home.x, m.home.z)) < m.radius + 2f)
                {
                    spot = f + Vector3.up * 0.05f;
                    return true;
                }
            }
            for (int k = 0; k < 4; k++)
            {
                Vector3 p = m.home + new Vector3(R(-m.radius, m.radius), 6f, R(-m.radius, m.radius));
                if (!Physics.Raycast(p, Vector3.down, out var hit, 14f, ShakuConst.SurfaceMask, QueryTriggerInteraction.Ignore)) continue;
                if (hit.normal.y < 0.7f || hit.point.y < GroundOrWater(hit.point) + 0.3f || _area.IsUnderwater(hit.point)) continue;
                spot = hit.point + Vector3.up * 0.04f;
                return true;
            }
            return false;
        }

        static float FireflyGlow(Mob m) => m.sp != null && m.bid == "firefly" ? Mathf.Pow(Mathf.Max(0f, Mathf.Sin(m.blink)), 3f) : 0f;

        void UpdateFirefly(Mob m, float dt)
        {
            m.timer -= dt;
            if (m.timer <= 0f && TakeThink())
            {
                m.timer = R(2f, 4f);
                m.perched = false;
                // ときどき、草や花にとまって休む
                if (R(0f, 1f) < 0.25f && TryPerch(m, out var spot))
                {
                    m.perched = true;
                    m.target = spot;
                    m.timer = R(3f, 5f);
                }
                else m.target = m.home + new Vector3(R(-m.radius, m.radius), 0f, R(-m.radius, m.radius));
            }
            // 光るときに、ふわっと少し上がる
            float glow = FireflyGlow(m);
            float ground = GroundOrWater(m.target);
            Vector3 goal = m.perched ? m.target
                : new Vector3(m.target.x, ground + m.height + Mathf.Sin(m.anim * 1.3f + m.phase) * 0.5f + glow * 0.3f, m.target.z);
            if (GuideGoal(m, out var guide)) { m.perched = false; goal = guide; }   // あんないしている
            Vector3 d = goal - m.pos;
            // 風が強いほど、大きく流される
            Vector3 want = Vector3.ClampMagnitude(d * 2f, m.sp.speed)
                + (m.perched ? Vector3.zero : Wind.At(m.pos, Time.time, m.pos.y - ground) * (0.3f * (1f + Wind.Gust(Time.time))));
            // ホタルは、はばたく力が弱い（ふわふわ、風に流される）
            FlyToward(m, want, 2f, FireflyThrust, dt);
            // 仲間とは、少し間をあける
            if (_groups.TryGetValue(m.group, out var pals))
                foreach (var o in pals)
                {
                    Vector3 sep = m.pos - o.startPos;
                    if (o != m && sep.sqrMagnitude < 0.5f * 0.5f && sep.sqrMagnitude > 1e-4f) m.vel += sep.normalized * (0.6f * dt);
                }
            m.pos += m.vel * dt;
            if (m.perched && d.magnitude < 0.05f) { m.pos = m.target; m.vel = Vector3.zero; }
            Vector3 hv = new Vector3(m.vel.x, 0f, m.vel.z);
            if (hv.sqrMagnitude > 0.04f) m.fwd = ShakuPhysics.DampDir(m.fwd, hv, 5f, dt);
            m.up = Vector3.up;
            m.airborne = !(m.perched && d.magnitude < 0.1f);
            m.resting = !m.airborne;
        }

        /// <summary>ホタルの光のリズムは、近くの仲間と少しずつそろっていく（本物のホタルのように）。</summary>
        void UpdateFireflySync(float dt)
        {
            foreach (var m in _mobs)
            {
                if (m.bid != "firefly") continue;
                float pull = 0f;
                int n = 0;
                // 格子で近くの仲間だけを見る。仲間のリズムはフレームのはじめの値を読む（どの順に計算しても同じ）
                int c = Gather(m.startPos, 8f, _gNear);
                for (int k = 0; k < c; k++)
                {
                    var o = _mobs[_gNear[k]];
                    if (o == m || o.bid != "firefly" || (o.startPos - m.startPos).sqrMagnitude > 8f * 8f) continue;
                    pull += Mathf.Sin(o.startBlink - m.startBlink);
                    n++;
                }
                m.blink += dt * (2.4f + (n > 0 ? 0.8f * pull / n : 0f));
            }
        }

        // ------------------------------------------------------------------
        // 描画
        // ------------------------------------------------------------------
        readonly Plane[] _viewPlanes = new Plane[6];
        bool _viewReady;

        // ------------------------------------------------------------------
        // 近くのいきものをさがす格子（毎フレーム、フレームのはじめの位置で作りなおす。メモリは使いまわす）
        // ------------------------------------------------------------------
        const float GridCell = 4f;
        const int GridBuckets = 512;   // 2 のべき乗
        readonly int[] _bucketHead = new int[GridBuckets];
        int[] _gridNext = new int[0];
        int _startCount = -1;
        // 呼ぶところごとに別の入れ物（入れ子で呼んでも、こわれない）
        int[] _gNear = new int[0], _gDisturb = new int[0], _gChain = new int[0], _gSep = new int[0], _gRoll = new int[0];

        static int Bucket(int cx, int cz) => ((cx * 73856093) ^ (cz * 19349663)) & (GridBuckets - 1);

        /// <summary>フレームのはじめの位置・速さを写して、格子を作りなおす（どの順に動かしても、同じ結果になるように）。</summary>
        void CaptureFrameStart()
        {
            if (_gridNext.Length < _mobs.Count)
            {
                int cap = Mathf.NextPowerOfTwo(Mathf.Max(16, _mobs.Count));
                _gridNext = new int[cap];
                _gNear = new int[cap];
                _gDisturb = new int[cap];
                _gChain = new int[cap];
                _gSep = new int[cap];
                _gRoll = new int[cap];
            }
            _startCount = _mobs.Count;
            for (int b = 0; b < GridBuckets; b++) _bucketHead[b] = -1;
            for (int i = 0; i < _mobs.Count; i++)
            {
                var m = _mobs[i];
                m.index = i;
                m.startPos = m.pos;
                m.startVel = m.vel;
                m.startRoll = m.rollVel;
                m.startBlink = m.blink;
                m.startPathS = m.pathS;
                m.startLat = m.lat;
                m.cellX = ShakuMath.CellIndex(m.pos.x, GridCell);
                m.cellZ = ShakuMath.CellIndex(m.pos.z, GridCell);
                int bk = Bucket(m.cellX, m.cellZ);
                _gridNext[i] = _bucketHead[bk];
                _bucketHead[bk] = i;
            }
        }

        /// <summary>
        /// ぶつかり合い（アメンボどうし・まるくなっただんごむしどうし）を、ステップのはじめに 1 組ずつまとめて解く
        /// （同じ重さの弾性衝突：近づく速さを分け合ってはね返る）。2 匹とも、ステップのはじめの速さから同じだけ反対向きに受けるので、
        /// 運動量が保たれ、計算する順番や、どちらが先に動くか（間引き）によらず同じ結果になる。
        /// </summary>
        void ResolveContacts()
        {
            for (int g = 0; g < _contactGroups.Count; g++)
            {
                var list = _contactGroups[g];
                for (int i = 0; i < list.Count; i++)
                    for (int j = i + 1; j < list.Count; j++)
                    {
                        Mob a = list[i], b = list[j];
                        if (a.sp.kind == MobKind.Skater && b.sp.kind == MobKind.Skater)
                        {
                            Vector3 d = a.startPos - b.startPos;
                            d.y = 0f;
                            float dd = d.sqrMagnitude;
                            if (dd >= SkaterContact * SkaterContact || dd <= 1e-6f) continue;
                            Vector3 k = ShakuPhysics.ContactKick(a.startVel, b.startVel, d / Mathf.Sqrt(dd), SkaterRestitution);
                            a.vel += k;
                            b.vel -= k;
                        }
                        else if (a.curled > 0.35f && b.curled > 0.35f)
                        {
                            Vector3 n = a.up + b.up;
                            n = n.sqrMagnitude > 1e-4f ? n.normalized : Vector3.up;
                            Vector3 d = Vector3.ProjectOnPlane(a.startPos - b.startPos, n);
                            float l = d.magnitude;
                            if (l > 0.08f * (a.scale + b.scale) || l < 1e-4f) continue;
                            Vector3 k = ShakuPhysics.ContactKick(a.startRoll, b.startRoll, d / l, 0.7f);
                            a.rollVel += k;
                            b.rollVel -= k;
                        }
                    }
            }
        }

        /// <summary>
        /// テスト用：同じ群れの 2 匹を向かい合わせにぶつけて、まとめて解く。並べる順番を入れかえても同じ結果か（差）、
        /// 運動量が保たれるか（前後の差）、はね返ったか、を返す。いきものの状態は、もとにもどす。
        /// </summary>
        public (float orderDiff, float momentumDiff, bool bounced) CheckContacts(string species, float speed)
        {
            foreach (var list in _contactGroups)
            {
                if (list.Count < 2 || list[0].sp.id != species) continue;
                Mob a = list[0], b = list[1];
                var keep = (a.pos, b.pos, a.vel, b.vel, a.rollVel, b.rollVel, a.curled, b.curled);
                bool ball = species == "pillbug";
                Vector3 side = Vector3.right * (ball ? 0.03f * (a.scale + b.scale) : SkaterContact * 0.3f);   // ふれあう近さ
                Vector3 c = new Vector3(1000f, 0f, 1000f);   // ほかの仲間から遠くはなれた所で
                Vector3 upA = a.up, upB = b.up;
                void Stage()
                {
                    a.pos = c + side;
                    b.pos = c - side;
                    if (ball) { a.curled = b.curled = 3f; a.rollVel = -side.normalized * speed; b.rollVel = side.normalized * speed; a.up = b.up = Vector3.up; }
                    else { a.vel = -side.normalized * speed; b.vel = side.normalized * speed; }
                }
                Vector3 V(Mob m) => ball ? m.rollVel : m.vel;
                Stage();
                CaptureFrameStart();
                Vector3 before = V(a) + V(b);
                ResolveContacts();
                Vector3 a1 = V(a), b1 = V(b);
                Stage();
                list.Reverse();
                CaptureFrameStart();
                ResolveContacts();
                list.Reverse();
                float order = Mathf.Max((V(a) - a1).magnitude, (V(b) - b1).magnitude);
                float momentum = (a1 + b1 - before).magnitude;
                bool bounced = Vector3.Dot(a1 - b1, side) > 0f;
                (a.pos, b.pos, a.vel, b.vel, a.rollVel, b.rollVel, a.curled, b.curled) = keep;
                a.up = upA;
                b.up = upB;
                CaptureFrameStart();
                return (order, momentum, bounced);
            }
            return (float.NaN, float.NaN, false);
        }

        /// <summary>p から r 以内（フレームのはじめの位置で）のいきものの番号を buf に集めて、数を返す。</summary>
        int Gather(Vector3 p, float r, int[] buf)
        {
            int n = 0;
            if (_startCount != _mobs.Count) CaptureFrameStart();
            if (!ShakuPhysics.IsFinite(p) || !float.IsFinite(r)) return 0;
            int x0 = ShakuMath.CellIndex(p.x - r, GridCell), x1 = ShakuMath.CellIndex(p.x + r, GridCell);
            int z0 = ShakuMath.CellIndex(p.z - r, GridCell), z1 = ShakuMath.CellIndex(p.z + r, GridCell);
            // 広すぎる範囲は、まわりのますだけにする（とても大きな r でも、ます目を全部まわらない）
            x1 = Mathf.Min(x1, x0 + 32);
            z1 = Mathf.Min(z1, z0 + 32);
            float r2 = r * r;
            for (int cx = x0; cx <= x1; cx++)
                for (int cz = z0; cz <= z1; cz++)
                    for (int i = _bucketHead[Bucket(cx, cz)]; i >= 0; i = _gridNext[i])
                    {
                        var m = _mobs[i];
                        if (m.cellX != cx || m.cellZ != cz) continue;   // 同じ番号の別のます
                        float ex = m.startPos.x - p.x, ez = m.startPos.z - p.z;
                        if (ex * ex + ez * ez > r2) continue;
                        if (n < buf.Length) buf[n++] = i;
                    }
            return n;
        }

        // 1 フレームで考え直す（行き先をさがす）回数の上限。こえた分は、次のフレームにまわす
        public static int ThinksPerFrame = 6;
        int _thinks;

        /// <summary>行き先さがしなどの重い考えごとを、1 回分使う（このフレームの分がなければ false で、次のフレームにまわす）。</summary>
        bool TakeThink()
        {
            if (_thinks <= 0) return false;
            _thinks--;
            return true;
        }

        // この距離より近いいきものは、毎フレーム動かす（しゃくとりむしと関わるのは、この中だけ）
        public const float NearRange = 10f;

        /// <summary>
        /// 何フレームに 1 回動かすか：しゃくとりむしからの距離と、いきもの自身が動いているかだけで決める
        /// （カメラの向きでは決めない。どこを見ていても、いきものの動きは同じ）。
        /// </summary>
        int UpdateInterval(Mob m)
        {
            float dw2 = (m.pos - _head).sqrMagnitude;
            if (dw2 < NearRange * NearRange) return 1;
            bool busy = m.airborne || m.curSpeed > 0.02f || m.launchAt >= 0f || m.fallVel > 0f || m.chainAt >= 0f
                        || m.skidVel.sqrMagnitude > 1e-6f || m.rollVel.sqrMagnitude > 1e-6f;
            if (dw2 < 25f * 25f) return busy ? 2 : 3;
            if (dw2 < 50f * 50f) return busy ? 3 : 5;
            return busy ? 3 : 6;
        }

        /// <summary>テスト用：p から r 以内のいきものを、格子で数えた数と、全部を見て数えた数。</summary>
        public (int grid, int full) CountWithin(Vector3 p, float r)
        {
            CaptureFrameStart();
            int g = 0, f = 0;
            int n = Gather(p, r, _gNear);
            for (int k = 0; k < n; k++)
                if ((_mobs[_gNear[k]].pos - p).sqrMagnitude <= r * r) g++;
            foreach (var m in _mobs)
                if ((m.pos - p).sqrMagnitude <= r * r) f++;
            return (g, f);
        }

        /// <summary>テスト用：直前のフレームで使った、考えごとの回数。</summary>
        public int ThinksLastFrame => ThinksPerFrame - _thinks;

        /// <summary>テスト用：みんなの「次に考える時刻」を、いまにする（いっせいに考えたくなる）。</summary>
        public void ExpireAllTimers()
        {
            foreach (var m in _mobs) m.timer = 0f;
        }

        /// <summary>テスト用：i 番目の位置・何フレームに 1 回動いているか・すすんだ時間。</summary>
        public Vector3 PositionAt(int i) => _mobs[i].pos;
        /// <summary>テスト用：i 番目の種類・ひとりでしている動き（0 = なし）と、その残り時間。</summary>
        public string SpeciesAt(int i) => _mobs[i].sp.id;
        public int ActAt(int i) => _mobs[i].act;
        public float ActLeftAt(int i) => _mobs[i].act != 0 ? _mobs[i].actDur - _mobs[i].actT : 0f;
        public int IntervalAt(int i) => UpdateInterval(_mobs[i]);
        public float ClockAt(int i) => _mobs[i].anim + _mobs[i].pendingDt;

        void Add(Mesh mesh, Material mat, Matrix4x4 mtx)
        {
            if (mesh == null || mat == null) return;
            // 小さく見えるいきものは、三角形の少ない形で描く（画面での大きさで選ぶ）
            int lod = mesh.lodCount > 1 ? InstancedRenderer.LodFor(_drawDist, _drawRadius, mesh.lodCount) : -1;
            var key = (mesh, mat, lod, _drawShadow, _drawSlot);
            if (!_draw.TryGetValue(key, out var list))
            {
                list = new DrawList();
                _draw[key] = list;
            }
            var b = new Bounds(mtx.GetColumn(3), Vector3.one * (2f * _drawRadius + 1f));
            if (list.m.Count == 0) list.bounds = b;
            else list.bounds.Encapsulate(b);
            list.m.Add(mtx);
        }

        /// <summary>
        /// 体の姿勢（向き・かたむき・ゆれ・つぶれ）を決めて、体の行列を返す。ball は、まるくなっただんごむし（玉の形で描く）。
        /// </summary>
        void BodyPose(Mob m, out Vector3 f, out Vector3 right, out float s, out float moving, out bool ball, out Matrix4x4 body)
        {
            f = ShakuMath.ProjectOnPlaneSafe(m.fwd, m.up, Vector3.forward);
            right = Vector3.Cross(m.up, f).normalized;
            Quaternion rot = Quaternion.LookRotation(-f, m.up);
            // 止まっているときに、きょろきょろ
            if (Mathf.Abs(m.glance) > 0.01f) rot = Quaternion.AngleAxis(m.glance, m.up) * rot;
            // 飛ぶもの：曲がるときは内側へかたむき、上り下りで頭が上下する
            if (Mathf.Abs(m.bank) > 0.01f || Mathf.Abs(m.pitch) > 0.01f)
                rot = Quaternion.AngleAxis(m.bank, f) * Quaternion.AngleAxis(-m.pitch, right) * rot;
            s = m.scale;
            if (m.joy > 0f) s *= 1f + 0.22f * Mathf.Abs(Mathf.Sin(m.joy * Mathf.PI * 4f)) * m.joy;
            Vector3 scale3 = Vector3.one * s;
            bool walker = !m.airborne && (m.sp.kind == MobKind.Crawler || m.sp.kind == MobKind.Marcher || m.sp.kind == MobKind.Pouncer || m.sp.kind == MobKind.Stalker);
            // 加速すると前へ、ブレーキで後ろへ、体がかたむく
            if (walker && !m.sp.sideways && Mathf.Abs(m.accel) > 0.01f) rot = Quaternion.AngleAxis(Mathf.Clamp(m.accel * 6f, -8f, 8f), right) * rot;
            // 休んでいるときは、ゆっくり呼吸する
            if (!m.airborne && m.moveSpeed < 0.02f) scale3 *= 1f + 0.012f * Mathf.Sin(m.anim * 2f + m.phase);
            // 鳥が羽をふくらませる
            if (m.sp.kind == MobKind.Bird && !m.airborne && m.anim < m.puffUntil) scale3 *= 1.08f;
            // 食べものを運ぶアリは、少し体を起こす
            if (m.carrying) rot = Quaternion.AngleAxis(-4f, right) * rot;
            // 着地でよろける
            if (m.wobble > 0f) rot = Quaternion.AngleAxis(Mathf.Sin(m.anim * 12f) * 15f * m.wobble, f) * rot;
            // 警戒する鳥は、頭を上げる
            if (m.alertK > 0f) rot = Quaternion.AngleAxis(-8f * m.alertK, right) * rot;
            // トンボは、ホバリング中は風上へ少しかたむく
            if (m.sp.kind == MobKind.Hover && m.bid != "firefly" && m.airborne && m.vel.sqrMagnitude < 1f)
                rot = Quaternion.AngleAxis(Mathf.Clamp(Vector3.Dot(Wind.At(m.pos), right) * 10f, -12f, 12f), f) * rot;
            if (m.sp.kind == MobKind.Stalker)
            {
                // カマキリは、しゃくとりむしの方へ首をかしげる
                float sideW = Mathf.Sign(Vector3.Dot(_head - m.pos, right));
                rot = Quaternion.AngleAxis(-sideW * 8f * m.raise, f) * rot;
            }
            if (m.bid == "snail" || m.bid == "riversnail")
            {
                // かたつむりの殻は、歩くとゆれ、坂では下へ少しずれる
                if (m.moveSpeed > 0.01f) rot = Quaternion.AngleAxis(Mathf.Sin(m.anim * 1.2f) * 3f, f) * rot;
                Vector3 downhill = Vector3.ProjectOnPlane(Vector3.down, m.up);
                if (downhill.sqrMagnitude > 0.0025f) rot = Quaternion.AngleAxis(-Vector3.Dot(downhill, right) * 6f, f) * rot;
                if (m.retreat <= 0f && m.emerge < 1f) scale3.y *= Mathf.Lerp(0.9f, 1f, m.emerge);   // ゆっくり出てくる
            }
            if (m.bid == "crab" && m.moveSpeed < 0.02f && m.sp.id != "shiomaneki") rot = Quaternion.AngleAxis(Mathf.Sin(m.anim * 3f) * 3f, right) * rot;   // はさみを上げ下げ
            // 跳ぶ前にかがむ・着地でつぶれる
            if (m.crouch > 0f)
            {
                scale3.y *= 1f - 0.25f * m.crouch;
                scale3.z *= 1f + 0.08f * m.crouch;
            }
            if (m.bid == "frog" && !m.airborne)
            {
                // のどがふくらむ呼吸（しゃくとりむしが近いと、どきどき速く）。跳ぶ前はぷるぷる
                float rate = (_head - m.pos).sqrMagnitude < 9f ? 9f : 5f;
                scale3.y *= 1f + 0.035f * Mathf.Pow(Mathf.Max(0f, Mathf.Sin(m.anim * rate + m.phase)), 2f);
                scale3.y *= 1f + 0.05f * Mathf.Sin(m.anim * 20f) * (m.launchAt >= 0f ? m.crouch : 0f);
            }
            else if (m.sp.kind == MobKind.Hopper && !m.airborne)
                scale3 *= 1f + 0.03f * Mathf.Sin(m.anim * 3f + m.phase);
            if ((m.bid == "snail" || m.bid == "riversnail") && m.moveSpeed > 0.01f)
                scale3.z *= 1f + 0.06f * Mathf.Sin(m.anim * 2.4f);   // のびちぢみ（速さの脈と同じリズム）
            if (m.retreat > 0f && m.bid != "yadokari") scale3.y *= 0.9f;   // 殻にひっこむ（ヤドカリの殻は、そのまま）
            if (m.bid == "yadokari" && m.moveSpeed > 0.02f) rot = Quaternion.AngleAxis(Mathf.Sin(m.gait * 2f) * 4f, f) * rot;   // せおった殻が、ゆらゆら
            if (m.sp.kind == MobKind.Hopper && m.airborne) scale3.z *= 1.12f;   // 跳ぶときは体がのびる
            if (m.sp.kind == MobKind.Stalker) rot *= Quaternion.Euler(0f, 0f, Mathf.Sin(m.anim * 1.1f + m.phase) * 4f * (1f + Wind.Gust(Time.time)) * (1f - m.raise));   // 葉のようにゆらゆら（風が強いと大きく）
            // カブトムシは角を持ち上げ、オトシブミはうなずく
            if (m.display > 0f) rot = Quaternion.AngleAxis(-(m.bid == "beetle" ? 16f : m.bid == "kuwagata" ? 13f : 10f) * m.display, right) * rot;
            if (m.sp.kind == MobKind.Bird && !m.airborne && m.resting && m.act == 0)
            {
                // ついばむ（何回かつついては、ひと休み）。ひと休みのときは、頭を上げて飲みこむ
                float burst = Mathf.Clamp01((Mathf.Sin(m.anim * 1.3f + m.phase) + 0.2f) * 5f);
                rot = Quaternion.AngleAxis(25f * Mathf.Max(0f, Mathf.Sin(m.anim * 9f)) * burst - 6f * (1f - burst), right) * rot;
            }
            Vector3 bob = Vector3.zero;
            moving = Mathf.Clamp01(Mathf.Max(m.moveSpeed / Mathf.Max(0.02f, m.sp.speed * 0.25f), Mathf.Abs(m.turnRate) / 90f));
            if (m.sp.kind == MobKind.Bird && m.airborne && m.sp.parts.Length > 0)
            {
                // はばたくと、打ち下ろしで体が持ち上がる（羽と同じリズム）
                float hz = m.sp.parts[0].flapHz * (1f + 0.8f * m.flare);
                float ph = (m.anim + m.phase) * hz * Mathf.PI * 2f;
                bob += m.up * (-0.025f * s * CreatureRig.FlapWave(ph));
            }
            if (m.sp.kind == MobKind.Bird && !m.airborne && !m.resting)
            {
                // 2 本の足で 1 歩ずつ歩く：足が体の真下を通るとき（片足で立つとき）に、体がいちばん高くなる（1 歩に 1 回）。
                // 足どり（m.gait）は、進んだ道のりで進むので、足が地面の上ですべらない
                float stepUp = Mathf.Abs(Mathf.Cos(m.gait));
                if (m.sp.id == "flamingo")
                {
                    // フラミンゴは、ゆったり大きな歩幅で、体を前後にゆらして歩く
                    bob = m.up * (stepUp * 0.05f * s * moving);
                    rot = Quaternion.AngleAxis(Mathf.Sin(m.gait * 2f) * 4f * moving, right) * rot;
                }
                else if (m.bid == "crow")
                {
                    // カラスは、頭をふりながら、のしのし歩く（ふみ出す足の方へ、体が少し左右にゆれる）
                    bob = m.up * (stepUp * 0.04f * s * moving);
                    rot = Quaternion.AngleAxis(Mathf.Sin(m.gait * 2f) * 5f * moving, right) * rot;
                    rot = Quaternion.AngleAxis(Mathf.Sin(m.gait) * 4f * moving, f) * rot;
                }
                else if (m.bid == "hato")
                {
                    // ハトは、ひと足ごとに首を前へつき出しては引く（体ごと前後にかたむける）。首をふるリズムは、足どりに合わせる
                    bob = m.up * (stepUp * 0.025f * s * moving);
                    rot = Quaternion.AngleAxis(Mathf.Sin(m.gait * 2f) * 8f * moving, right) * rot;
                    rot = Quaternion.AngleAxis(Mathf.Sin(m.gait) * 3f * moving, f) * rot;
                }
                else bob = m.up * (SparrowHop(m, moving) * 0.12f * s);   // スズメは両足でちょんちょん（足はたたんでから、のばして着地）
            }
            else if (m.sp.rig != null && m.moveSpeed > 0.02f && !m.airborne && m.sp.kind != MobKind.Bird && m.sp.kind != MobKind.Hopper)
            {
                bob = m.up * (Mathf.Abs(Mathf.Sin(m.gait)) * 0.012f * s);   // 歩くと体が少し上下する
                // 歩くと体が左右にもゆれる（カブトムシは大きく）
                float rollAmp = m.bid == "beetle" || m.bid == "kuwagata" ? 5f : m.bid == "tokage" ? 7f : 2.5f;
                rot = Quaternion.AngleAxis(Mathf.Sin(m.gait) * rollAmp * moving, f) * rot;
            }
            // カマキリ：歩くときは前後にゆれる
            if (m.sp.kind == MobKind.Stalker && m.moveSpeed > 0.01f) bob += f * (Mathf.Sin(m.anim * 6f) * 0.015f * s);
            if (m.retreat > 0f) bob -= m.up * (0.03f * s);
            if (m.bid == "beetle" || m.bid == "kuwagata")
            {
                bob += m.up * (0.04f * m.display * s);                                     // 角を見せるときは、体を高く
                if (m.moveSpeed < 0.02f && m.display < 0.1f) bob -= m.up * (0.02f * s);    // 止まると、どっしり体を下げる
            }
            if (m.sp.kind == MobKind.Skater) bob += Vector3.up * (0.008f * Mathf.Sin(m.anim * 6f + m.phase));   // 波でゆれる
            if (m.bid == "gengorou")
            {
                // 水の中を泳ぐ：ふだんは水面のすぐ下、ときどき深くもぐる。水面では、おしりを上げて息つぎ
                bob -= Vector3.up * ((0.04f + 0.6f * m.dive) * s);   // 息つぎのときは、せなかが水面から出る
                rot = Quaternion.AngleAxis((1f - m.dive) * 12f, right) * Quaternion.AngleAxis(m.dive * -10f, right) * rot;
            }
            if (m.bid == "nanafushi")
            {
                // 風にゆれる小枝のまね：左右にゆらゆら、歩くときは前後にも
                rot = Quaternion.AngleAxis(Mathf.Sin(m.anim * 1.7f + m.phase) * (5f + 5f * Wind.Gust(Time.time)), f) * rot;
                if (m.moveSpeed > 0.005f) bob += f * (Mathf.Sin(m.anim * 3f) * 0.03f * s);
            }
            if (m.bid == "mogura" && m.sp.id == "okojo")
            {
                // オコジョ：岩のすみかの穴から、うしろ足で立ち上がって顔を出し、きょろきょろ見まわす（もぐると、穴の中へ）
                float dv = m.digDown ? m.dig : Mathf.Clamp01(m.dig + 0.1f * Mathf.Sin(m.dig * Mathf.PI * 2f));
                rot = Quaternion.AngleAxis(Mathf.Sin(m.anim * 0.7f + m.phase) * 50f * (1f - dv), Vector3.up) * rot;
                Vector3 hole = new Vector3(m.home.x, _area.Height(m.home.x, m.home.z), m.home.z);
                bob = hole + Vector3.up * (Mathf.Lerp(-6.4f, 0f, 1f - dv) * s) - m.drawPos;
            }
            else if (m.bid == "mogura")
            {
                // モグラ塚の穴から、鼻を上へ向けて顔を出す（もぐると、地面の下へ）
                // 出てくるときは、ためらうように、少し出ては止まりながら
                float dv = m.digDown ? m.dig : Mathf.Clamp01(m.dig + 0.1f * Mathf.Sin(m.dig * Mathf.PI * 2f));
                // 体はモグラ塚の穴（まん中）をまっすぐ通る：鼻を上へ向けてななめに立ち、穴のふちから鼻先と前足が出る
                const float tilt = 62f;
                rot = Quaternion.AngleAxis(-tilt, right) * rot;
                Vector3 bodyUp = rot * Vector3.up;
                Vector3 axis = rot * Vector3.back;   // 鼻先の向き（メッシュの前は -Z）
                Vector3 hole = new Vector3(m.home.x, _area.Height(m.home.x, m.home.z) + MoleHoleRim * s, m.home.z);
                float noseOut = Mathf.Lerp(-0.9f, 1.35f, 1f - dv) * s;   // 穴のふちから、鼻先がどれだけ出るか
                Vector3 origin = hole + axis * (noseOut - MoleNose * s) - bodyUp * (MoleAxisHeight * s);
                bob = origin - m.drawPos;
            }
            else if (m.bid == "okera") bob -= m.up * (0.45f * m.dig * s);   // 土にもぐる
            else if (m.sp.id == "shiomaneki") bob -= m.up * (0.75f * m.dig * s);   // 巣穴にもぐる
            ShrinePose(m, f, right, s, ref rot, ref scale3, ref bob);
            NightPose(m, f, right, s, ref rot, ref scale3, ref bob);
            XmasPose(m, f, right, s, ref rot, ref scale3, ref bob);
            MotionPose(m, f, right, s, moving, walker, ref rot, ref scale3, ref bob);
            var rig = BendOf(m);
            if (rig != null) MoveTurnToNeck(m, rig, f, right, moving, ref rot);   // 見まわす・ついばむ動きは、体ごとではなく、首で（Creatures.Bend.cs）
            Vector3 drawAt = m.drawPos + bob;
            ball = m.bid == "pillbug" && m.curled > 0.35f && m.curlK > 0.5f;   // 体をちぢめてから、くるんと玉になる
            if (ball)
            {
                rot = Quaternion.AngleAxis(m.spin * Mathf.Rad2Deg + Mathf.Sin(m.anim * 8f) * 6f * m.rock, right) * rot;   // 坂をころがり、止まるとゆらゆら
                scale3 *= Mathf.Lerp(0.85f, 1f, (m.curlK - 0.5f) * 2f);
            }
            else if (m.bid == "pillbug" && m.curled > 0.35f)
            {
                // 玉になる前に、体をちぢめる
                scale3.z *= 1f - 0.5f * m.curlK;
                scale3.y *= 1f + 0.25f * m.curlK;
            }
            else if (m.bid == "pillbug" && m.curled > 0f) scale3.z *= Mathf.Lerp(1f, 0.6f, m.curled / 0.35f);   // ゆっくり体をのばす
            if (ball)
            {
                // 玉のメッシュは、地面にふれる点が原点（まん中は、その上）。原点のまわりに回すと地面にうまるので、
                // 玉のまん中を軸に回し、まん中の高さは玉の大きさのまま（地面にふれたまま、ころがる）
                Mesh bm = M(m.sp.body + "_Ball");
                Vector3 c = bm != null ? bm.bounds.center : Vector3.zero;
                body = Matrix4x4.TRS(drawAt + m.up * (c.y * scale3.y), rot, scale3) * Matrix4x4.Translate(-c);
            }
            else body = Matrix4x4.TRS(drawAt, rot, scale3);
        }

        /// <summary>
        /// ひざで曲がる手足 1 本の、足首の行き先（体のローカル。右側の座標）と、足先の角度（度。+ で指先が下がる）。
        /// 歩く（足を地面につけたまま体の進む分だけ後ろへ送り、持ち上げて前へもどす）・跳ぶ（うしろ足をのばす）・
        /// 飛ぶ（足をたたむ）・手入れ（前足で顔を洗う）など。手足の長さは、作ったときの形から決まる。
        /// </summary>
        Vector3 LimbGoal(Mob m, LimbMount[] limbs, int li, bool mirror, float moving, out float pitch)
        {
            var l = limbs[li];
            Vector3 rest = l.ankle;
            float reach = l.Reach;
            bool front = limbs.Length > 1 && li == 0, hind = limbs.Length > 1 && li == limbs.Length - 1;
            float walk = Mathf.Clamp01(moving * 2f);
            float side = mirror ? 1f : 0f;
            string id = m.sp.id;
            Vector3 goal = rest;
            pitch = 0f;

            // 段から落ちている間は、手足をばたばた
            if (m.fallVel > 0.05f && !m.airborne)
                return CreatureRig.StepTarget(l, m.anim * 20f + li + side * 2f, 0.4f * reach, 0.3f * reach, 40f, out pitch);

            // 歩く：左右（4 本足は、ななめの組）がかわりばんこ
            float phase = m.gait + ((li + (mirror ? 1 : 0)) % 2) * Mathf.PI;
            float lift = 0.25f * reach, toes = 30f;
            if (id == "risu" || id == "nezumi")
            {
                // リス・ネズミは、速く走るときは、前足どうし・うしろ足どうしをそろえて、ぴょんぴょん跳ねる
                float bound = Mathf.Clamp01((m.moveSpeed / Mathf.Max(0.1f, m.sp.speed) - 0.35f) * 3f);
                phase = m.gait + Mathf.Lerp(((li + (mirror ? 1 : 0)) % 2) * Mathf.PI, (hind ? Mathf.PI : 0f) + side * 0.35f, bound);
                lift = 0.3f * reach;
            }
            else if (m.bid == "nakiusagi")
            {
                phase = m.gait + (hind ? Mathf.PI * 0.7f : 0f) + side * 0.3f;   // 岩の上を、ちょこちょこ跳ねるように
                lift = 0.3f * reach;
            }
            else if (id == "kameleon") { lift = 0.4f * reach; toes = 45f; }    // 一歩ずつ、足を高く上げて、ゆっくり枝をつかむ
            else if (m.sp.kind == MobKind.Bird) { phase = m.gait + side * Mathf.PI; lift = 0.22f * reach; toes = 40f; }
            if (walk > 0f && !m.airborne)
            {
                goal = Vector3.Lerp(rest, CreatureRig.StepTarget(l, phase, m.sp.stride, lift, toes, out float wp), walk);
                pitch = wp * walk;
            }

            if (m.sp.kind == MobKind.Bird)
            {
                if (m.airborne)
                {
                    // 飛ぶときは、足をおなかの下へたたむ（フラミンゴは、うしろへまっすぐのばす）。
                    // 飛び立つときは、地面をけってから、たたむ。下りる前は、足を前へ出して着地にそなえる
                    bool flam = id == "flamingo";
                    Vector3 tuck = flam ? l.hip + new Vector3(0f, -0.12f, 1f).normalized * reach : l.hip + new Vector3(0f, -0.3f, 0.45f) * reach;
                    float fold = ShakuMath.Smooth01(Mathf.Clamp01(m.t / 0.08f)) * (1f - m.flare);
                    goal = Vector3.Lerp(rest + new Vector3(0f, 0f, -0.15f * reach) * m.flare, tuck, fold);
                    pitch = Mathf.Lerp(-10f * m.flare, flam ? 150f : 70f, fold);
                    return goal;
                }
                // スズメは、両足をそろえて、ちょんちょん跳ねる（跳ぶと足をたたみ、のばして着地）
                float hop = 0f;
                if (m.bid == "sparrow") hop = Mathf.Max(SparrowHop(m, moving), Mathf.Sin(Mathf.PI * m.turnHop));
                // カラスの横っとびも、両足で
                if (m.bid == "crow" && m.anim < m.hopNext) hop = Mathf.Abs(Mathf.Sin((m.hopNext - m.anim) / 0.6f * Mathf.PI * 2f));
                if (hop > 0f || m.bid == "sparrow")
                {
                    goal = rest + new Vector3(0f, 0.32f * reach, -0.12f * reach) * hop;
                    pitch = 30f * hop;
                }
                // フラミンゴは、止まっていると、ときどき片足で立つ（右足をおなかの下へ上げる）
                if (id == "flamingo" && !mirror)
                {
                    float one = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.2f, 0.6f, Mathf.Sin(m.anim * 0.11f + m.phase))) * (1f - walk);
                    goal = Vector3.Lerp(goal, l.hip + new Vector3(0f, -0.42f, 0.06f) * reach, one);
                    pitch = Mathf.Lerp(pitch, 80f, one);
                }
                // のび：片方の羽を下へのばすとき、同じ側の足も、うしろへのばす
                float st = ActEnvelope(m, ActStretch, out _);
                if (st > 0f && !mirror)
                {
                    goal = Vector3.Lerp(goal, rest + new Vector3(0f, 0.12f * reach, 0.4f * reach), st);
                    pitch += 40f * st;
                }
                return goal;
            }

            switch (m.bid)
            {
                case "frog":
                {
                    if (m.airborne)
                    {
                        // 跳ぶ：うしろ足を、うしろへまっすぐのばしてけり出し、空中でまたたたむ。
                        // 前足は、はじめは体にそわせてうしろへ、着地の前に前へのばす
                        float p = Mathf.Clamp01(m.t / Mathf.Max(0.05f, m.dur));
                        if (hind)
                        {
                            float ext = p < 0.12f ? p / 0.12f : p < 0.5f ? 1f : Mathf.Lerp(1f, 0.2f, (p - 0.5f) / 0.5f);
                            goal = Vector3.Lerp(rest, l.hip + new Vector3(0f, -0.3f, 1f).normalized * reach, ext);
                            pitch = 150f * ext;
                        }
                        else
                        {
                            float sweep = Mathf.SmoothStep(0f, 1f, p / 0.2f) * (1f - Mathf.SmoothStep(0f, 1f, (p - 0.45f) / 0.3f));
                            float reachOut = Mathf.SmoothStep(0f, 1f, (p - 0.55f) / 0.3f);
                            goal = Vector3.Lerp(rest, l.hip + new Vector3(0f, -0.35f, 0.8f).normalized * (reach * 0.9f), sweep);
                            goal = Vector3.Lerp(goal, rest + new Vector3(0f, 0.02f, -0.3f) * reach, reachOut);
                            pitch = 60f * sweep - 15f * reachOut;
                        }
                        return goal;
                    }
                    // のび：右のうしろ足を、うしろへぐーっとのばす
                    float arch = ActEnvelope(m, ActStretch, out _);
                    if (hind && !mirror && arch > 0f)
                    {
                        goal = Vector3.Lerp(rest, l.hip + new Vector3(0f, -0.2f, 1f).normalized * reach, 0.85f * arch);
                        pitch = 120f * arch;
                    }
                    // 前足で目をぬぐう（右の前足を目の上まで上げて、こする）
                    float wipe = ActEnvelope(m, ActGroom, out float wk);
                    if (front && !mirror && wipe > 0f)
                    {
                        goal = Vector3.Lerp(rest, l.hip + new Vector3(0f, 0.55f + 0.12f * Mathf.Sin(wk * Mathf.PI * 6f), -0.35f) * reach, wipe);
                        pitch = -40f * wipe;
                    }
                    // 着地したばかりは、前足をふんばる
                    if (front && m.crouch > 0f && m.launchAt < 0f) goal += new Vector3(0f, 0f, -0.12f * reach * m.crouch);
                    return goal;
                }
                case "nakiusagi":
                {
                    if (m.airborne)
                    {
                        // 跳ぶ：うしろ足でけって、前足を前へのばして着地する
                        float p = Mathf.Clamp01(m.t / Mathf.Max(0.05f, m.dur));
                        if (hind)
                        {
                            float ext = p < 0.5f ? 1f : 1f - (p - 0.5f) / 0.5f * 0.8f;
                            goal = Vector3.Lerp(rest, l.hip + new Vector3(0f, -0.35f, 1f).normalized * reach, ext * 0.9f);
                            pitch = 110f * ext;
                        }
                        else
                        {
                            float reachOut = Mathf.SmoothStep(0f, 1f, (p - 0.3f) / 0.5f);
                            goal = rest + new Vector3(0f, 0.25f * (1f - reachOut) + 0.15f * reachOut, 0.15f * (1f - reachOut) - 0.45f * reachOut) * reach;
                            pitch = -20f * reachOut;
                        }
                        return goal;
                    }
                    // 顔をこする：前足を顔の前まで上げて、かわりばんこに
                    float rub = ActEnvelope(m, ActGroom, out _);
                    if (front && rub > 0f)
                    {
                        goal = Vector3.Lerp(goal, l.hip + new Vector3(0f, 0.12f + 0.1f * Mathf.Sin(m.anim * 14f + side * 1.6f), -0.7f) * reach, rub);
                        pitch = Mathf.Lerp(pitch, -50f, rub);
                    }
                    return goal;
                }
                case "tokage":
                {
                    if (id == "risu" || id == "nezumi")
                    {
                        // リスの顔洗い：うしろ足で立って、前足で顔を、こしこし
                        float wash = ActEnvelope(m, ActGroom, out _);
                        if (front && wash > 0f)
                        {
                            goal = Vector3.Lerp(goal, l.hip + new Vector3(0f, 0.3f + 0.12f * Mathf.Sin(m.anim * 16f + side * 1.6f), -0.55f) * reach, wash);
                            pitch = Mathf.Lerp(pitch, -60f, wash);
                        }
                        // 見まわすときは、前足を胸の前にそろえる
                        float look = ActEnvelope(m, ActLook, out _);
                        if (front && look > 0f) goal = Vector3.Lerp(goal, l.hip + new Vector3(0f, -0.3f, -0.45f) * reach, look * 0.7f);
                    }
                    else if (id == "kameleon")
                    {
                        // カメレオン：右の前足を上げたまま、前後にゆらゆら（ふみ出すか、迷っている）
                        float hold = Mathf.Min(1f, ActEnvelope(m, ActSpecial, out _) * 2f);
                        if (front && !mirror && hold > 0f)
                        {
                            goal = Vector3.Lerp(goal, rest + new Vector3(0f, 0.35f, -0.15f + 0.08f * Mathf.Sin(m.anim * 2.2f)) * reach, hold);
                            pitch = Mathf.Lerp(pitch, 45f, hold);
                        }
                    }
                    return goal;
                }
                case "pillbug":
                {
                    // ハリネズミ：まるくなるときは、足をおなかへたたむ
                    float c = m.curled > 0f ? Mathf.Clamp01(Mathf.Max(m.curlK, m.curled / 0.35f)) : 0f;
                    if (c > 0f) goal = Vector3.Lerp(goal, l.hip + new Vector3(0f, -0.35f * reach, 0f), c);
                    // うしろ足で、わきばらをかく
                    float scratch = ActEnvelope(m, ActGroom, out _);
                    if (hind && !mirror && scratch > 0f)
                    {
                        goal = Vector3.Lerp(goal, l.hip + new Vector3(0f, -0.25f + 0.1f * Mathf.Sin(m.anim * 22f), -0.55f) * reach, scratch);
                        pitch = Mathf.Lerp(pitch, -30f, scratch);
                    }
                    return goal;
                }
                case "mogura":
                {
                    // オコジョ：出てくるときは、前足で穴のふちをつかむ。ときどき、前足を胸の前でそろえて、背のびして見まわす。
                    // 見まわすあいだも、前足は小さくゆれる
                    float grip = !m.digDown && m.dig > 0.05f && m.dig < 0.75f ? Mathf.Sin(Mathf.PI * Mathf.InverseLerp(0.75f, 0.05f, m.dig)) : 0f;
                    goal = rest + new Vector3(0f, 0.1f, -0.3f) * (reach * grip);
                    float beg = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.3f, 0.8f, Mathf.Sin(m.anim * 0.5f + m.phase))) * (1f - m.dig);
                    goal = Vector3.Lerp(goal, l.hip + new Vector3(0f, -0.25f, -0.72f) * reach, beg * 0.8f);
                    goal.y += 0.03f * reach * Mathf.Sin(m.anim * 3f + side * 1.3f);
                    pitch = -30f * beg;
                    return goal;
                }
            }
            return goal;
        }

        /// <summary>
        /// スズメの、両足でちょんちょん跳ねる高さ（0〜1）。歩いているときだけ跳ねる（止まると、両足で立つ）。
        /// 体の上下（BodyPose）と、足のたたみ方（LimbGoal）の両方で使う（ぴょんと跳ねて向きを変えるのは、MotionPose で別に）。
        /// </summary>
        static float SparrowHop(Mob m, float moving) => Mathf.Abs(Mathf.Sin(m.anim * 9f)) * Mathf.Clamp01(moving * 2f);

        // モグラのメッシュの大きさ（Blender の make_mogura）：鼻先の前の長さ・体のまん中の線の高さ。モグラ塚の穴のふちの高さ（make_mogura_hill）
        const float MoleNose = 2.95f, MoleAxisHeight = 0.8f, MoleHoleRim = 0.95f;

        /// <summary>
        /// 種ごとの細かな動き（体の姿勢でえがくもの）を、rot・scale3・bob に重ねる。脚と羽の動きは Draw で。
        /// </summary>
        /// <summary>リス・ネズミ（前足で顔を洗い、速く走ると、ぴょんぴょん跳ねる）。</summary>
        static bool Rodent(Mob m) => m.sp.id == "risu" || m.sp.id == "nezumi";

        const int TrailCap = 96;
        const float TrailStep = 0.06f;
        static readonly LegMount MukadeLeg = new LegMount("Mukade_Leg", CreatureRig.MukadeHip, CreatureRig.MukadeHip);
        readonly List<Vector3> _segPos = new List<Vector3>(), _segUp = new List<Vector3>();

        /// <summary>ムカデの道を、うしろへまっすぐのびた形ではじめる（体節がまっすぐならぶ）。</summary>
        static void StartTrail(Mob m)
        {
            m.trail = new Vector3[TrailCap];
            m.trailUp = new Vector3[TrailCap];
            Vector3 back = -ShakuMath.ProjectOnPlaneSafe(m.fwd, m.up, Vector3.forward).normalized;
            for (int j = 0; j < TrailCap; j++)
            {
                m.trail[TrailCap - 1 - j] = m.pos + back * (TrailStep * m.scale * j);
                m.trailUp[TrailCap - 1 - j] = m.up;
            }
            m.trailHead = TrailCap - 1;
            m.trailCount = TrailCap;
        }

        /// <summary>頭が少し進むたびに、通った所を道に足す。</summary>
        static void RecordTrail(Mob m)
        {
            if (m.trailCount > 0 && (m.pos - m.trail[m.trailHead]).sqrMagnitude < TrailStep * m.scale * TrailStep * m.scale) return;
            // 大きくとんだ（場所をうつされた）ときは、道をはじめからにする
            if (m.trailCount > 0 && (m.pos - m.trail[m.trailHead]).sqrMagnitude > 4f) { StartTrail(m); return; }
            m.trailHead = (m.trailHead + 1) % TrailCap;
            m.trail[m.trailHead] = m.pos;
            m.trailUp[m.trailHead] = m.up;
            m.trailCount = Mathf.Min(m.trailCount + 1, TrailCap);
        }

        /// <summary>
        /// ムカデの胴：頭が通った道にそって、体節を 1 つずつならべる（体がくねって、うしろの体節が頭について行く）。
        /// 体節ごとに左右 1 対の脚。脚の動きは、波のように前からうしろへ伝わる。いちばんうしろは、長い脚のおしり。
        /// </summary>
        void DrawMukade(Mob m, float s, float moving)
        {
            Mesh seg = M("Mukade_Seg"), tail = M("Mukade_Tail"), leg = M("Mukade_Leg");
            if (seg == null || m.trailCount == 0) return;
            int n = CreatureRig.MukadeSegments;
            float step = CreatureRig.MukadeSegment * s;
            // 頭から、道を新しい順にたどる
            _segPos.Clear();
            _segUp.Clear();
            _segPos.Add(m.drawPos);
            _segUp.Add(m.up);
            for (int j = 0; j < m.trailCount; j++)
            {
                int k = (m.trailHead - j + TrailCap) % TrailCap;
                _segPos.Add(m.trail[k]);
                _segUp.Add(m.trailUp[k]);
            }
            int a = 0;
            float into = 0f;   // a から a+1 へ、どれだけ進んだか
            Vector3 prev = m.drawPos;
            Vector3 lastDir = -ShakuMath.ProjectOnPlaneSafe(m.fwd, m.up, Vector3.forward).normalized;
            float swing = 24f * moving + 3f, lift = 18f * moving + 2f;
            for (int i = 1; i <= n + 1; i++)
            {
                // 前の体節から step だけ、道にそって進んだ所
                float need = step;
                Vector3 p = prev, up = m.up;
                bool found = false;
                while (a < _segPos.Count - 1)
                {
                    Vector3 A = Vector3.Lerp(_segPos[a], _segPos[a + 1], into);
                    float left = Vector3.Distance(A, _segPos[a + 1]);
                    if (left >= need && left > 1e-5f)
                    {
                        float t = need / left;
                        p = Vector3.Lerp(A, _segPos[a + 1], t);
                        up = Vector3.Lerp(_segUp[a], _segUp[a + 1], into + (1f - into) * t).normalized;
                        into = Mathf.Clamp01(into + (1f - into) * t);
                        found = true;
                        break;
                    }
                    need -= left;
                    a++;
                    into = 0f;
                }
                if (!found)
                {
                    p = prev + lastDir * step;
                    up = _segUp[_segUp.Count - 1];
                }
                Vector3 toward = prev - p;
                if (toward.sqrMagnitude > 1e-8f) lastDir = -toward.normalized;
                Vector3 fwd = ShakuMath.ProjectOnPlaneSafe(-lastDir, up, -lastDir).normalized;
                if (!ShakuPhysics.IsFinite(p) || fwd.sqrMagnitude < 0.5f) return;
                Matrix4x4 segM = Matrix4x4.TRS(p, Quaternion.LookRotation(-fwd, up), Vector3.one * s);
                if (i <= n)
                {
                    Add(seg, assets.creature, segM);
                    if (leg != null && _drawDist < 45f)
                    {
                        float ph = m.gait + i * 0.7f;
                        for (int side = 0; side < 2; side++)
                            Add(leg, assets.creature, segM * CreatureRig.LegMatrix(MukadeLeg, 0, side == 1, ph, swing, lift, GaitKind.Alternate, 2));
                    }
                }
                else if (tail != null) Add(tail, assets.creature, segM);
                prev = p;
            }
        }

        void MotionPose(Mob m, Vector3 f, Vector3 right, float s, float moving, bool walker, ref Quaternion rot, ref Vector3 scale3, ref Vector3 bob)
        {
            // ---- みんなに共通 ----
            if (walker)
            {
                // 坂を上るときは前かがみに、下るときは体を起こす（壁の上ではしない）
                float slope = Vector3.Dot(f, Vector3.up);
                if (Mathf.Abs(slope) > 0.05f && m.up.y > 0.3f) rot = Quaternion.AngleAxis(Mathf.Clamp(slope * 12f, -7f, 7f), right) * rot;
                // 止まると、少しつんのめってから、ばねのようにもどる
                if (Mathf.Abs(m.nod) > 0.005f) rot = Quaternion.AngleAxis(m.nod * 12f, right) * rot;
                // 曲がるときは、曲がる方を先に見る
                if (Mathf.Abs(m.turnRate) > 5f && m.moveSpeed > 0.02f) rot = Quaternion.AngleAxis(Mathf.Clamp(m.turnRate * 0.05f, -7f, 7f), m.up) * rot;
                // 強い風のときは、止まっている小さないきものが体を低くして、風上へ少しかたむく
                float gust = Wind.Gust(Time.time);
                if (gust > 0.7f && m.moveSpeed < 0.05f && ClingsInWind(m))
                {
                    float g = Mathf.Clamp01((gust - 0.7f) / 0.3f);
                    Vector3 w = Vector3.ProjectOnPlane(Wind.At(m.pos), m.up);
                    scale3.y *= 1f - 0.08f * g;
                    if (w.sqrMagnitude > 1e-4f) rot = Quaternion.AngleAxis(5f * g, Vector3.Cross(m.up, -w.normalized)) * rot;
                }
            }
            // しゃくとりむしを乗せていると、重さで体が少し沈み、背中で動かれると、くすぐったそうに体をゆする
            if (m.carryingWorm && !m.airborne)
            {
                bob -= m.up * (0.025f * s);
                if (_headVel.sqrMagnitude > 0.04f) rot = Quaternion.AngleAxis(Mathf.Sin(m.anim * 14f) * 2.5f, f) * rot;
            }
            // 押されたり、殻にひっこんだりした瞬間に、びくっとふるえる
            if (m.flinch > 0f)
            {
                rot = Quaternion.AngleAxis(Mathf.Sin(m.anim * 45f) * 6f * m.flinch, f) * rot;
                scale3.y *= 1f - 0.05f * m.flinch;
            }
            // 着地でつぶれたあと、少しのびてからもとにもどる
            if (!m.airborne && m.launchAt < 0f && m.crouch > 0f && m.crouch < 0.3f) scale3.y *= 1f + 0.06f * Mathf.Sin(m.crouch / 0.3f * Mathf.PI);

            // ---- 種ごと ----
            switch (m.bid)
            {
                case "ant":
                {
                    // 食べものを拾う・おろすときは、頭を下げる
                    if (m.anim < m.bowUntil) rot = Quaternion.AngleAxis(14f * Mathf.Sin(Mathf.PI * Mathf.Clamp01((m.bowUntil - m.anim) / 0.5f)), right) * rot;
                    // 行列から少しはずれたアリは、頭を左右にふって、においの道をさがす
                    float lost = Mathf.Clamp01(Mathf.Abs(m.stray) / 0.2f);
                    if (lost > 0f) rot = Quaternion.AngleAxis(Mathf.Sin(m.anim * 6f + m.phase) * 12f * lost, m.up) * rot;
                    // あわてているアリは、体を低くして走る
                    if (m.anim < m.hurryUntil)
                    {
                        scale3.y *= 0.92f;
                        bob -= m.up * (0.006f * s);
                    }
                    // ヘルメットアリは、立ち止まったとき、ヘルメットをかぶりなおす（うなずく）
                    float fix = ActEnvelope(m, ActSpecial, out float fk);
                    if (fix > 0f) rot = Quaternion.AngleAxis(Mathf.Sin(fk * Mathf.PI * 3f) * 8f * fix, right) * rot;
                    break;
                }
                case "snail":
                case "riversnail":
                {
                    // 殻から出てくるときは、頭から先にのびてくる
                    if (m.retreat <= 0f && m.emerge < 1f) scale3.z *= Mathf.Lerp(0.8f, 1f, m.emerge);
                    // 殻にひっこんでいる間も、ときどき少しだけ顔を出して、ようすを見る
                    if (m.retreat > 0f && m.retreat < 2.2f && Mathf.Sin(m.anim * 1.3f + m.phase) > 0.85f)
                    {
                        scale3.y *= 1.05f;
                        bob += m.up * (0.012f * s);
                    }
                    // ときどき首を高くのばして、まわりをさがす
                    float neck = ActEnvelope(m, ActStretch, out _);
                    if (neck > 0f)
                    {
                        scale3.z *= 1f + 0.1f * neck;
                        rot = Quaternion.AngleAxis(-8f * neck, right) * rot;
                    }
                    break;
                }
                case "butterfly":
                case "monshiro":
                    if (m.airborne)
                    {
                        // はばたくたびに、体が羽と反対に上下する
                        float hz = m.sp.parts.Length > 0 ? m.sp.parts[0].flapHz : 7f;
                        bob -= m.up * (0.025f * s * Mathf.Sin((m.anim + m.phase) * hz * Mathf.PI * 2f));
                    }
                    else rot = Quaternion.AngleAxis(3f * Mathf.Sin(m.anim * 2.5f + m.phase), right) * rot;   // 花の上では、蜜を吸うように頭を小さく上下
                    break;
                case "grasshopper":
                    // 跳ぶ直前に、体を後ろへ引いて力をためる
                    if (m.launchAt >= 0f) bob -= f * (0.04f * s * m.crouch);
                    break;
                case "frog":
                {
                    if (m.airborne) break;
                    // 鳴くときは、のどを大きくふくらませる
                    if (m.anim < m.callUntil)
                    {
                        float c = Mathf.Sin(Mathf.PI * Mathf.Clamp01((m.callUntil - m.anim) / 0.6f));
                        scale3.x *= 1f + 0.08f * c;
                        scale3.y *= 1f + 0.06f * c;
                    }
                    // 近くのしゃくとりむしを見ていると、ときどき跳ぶかまえだけする
                    float feint = ActEnvelope(m, ActSpecial, out _);
                    if (feint > 0f)
                    {
                        scale3.y *= 1f - 0.12f * feint;
                        scale3.z *= 1f + 0.04f * feint;
                    }
                    // ときどき背中をのばして、体をそらす
                    float arch = ActEnvelope(m, ActStretch, out _);
                    if (arch > 0f)
                    {
                        rot = Quaternion.AngleAxis(-10f * arch, right) * rot;
                        scale3.y *= 1f + 0.06f * arch;
                    }
                    break;
                }
                case "sparrow":
                case "crow":
                case "hato":
                {
                    if (m.airborne) break;
                    // スズメは、ぴょんと跳ねて向きを変える
                    if (m.turnHop > 0f) bob += m.up * (Mathf.Sin(Mathf.PI * m.turnHop) * 0.1f * s);
                    // カラスの横っとびは、ぴょん、ぴょんと跳ねる
                    if (m.bid == "crow" && m.anim < m.hopNext) bob += m.up * (Mathf.Abs(Mathf.Sin((m.hopNext - m.anim) / 0.6f * Mathf.PI * 2f)) * 0.15f * s);
                    // カラスは、鳴くとき首をのばして体を前へ出す
                    if (m.bid == "crow" && m.anim < m.callUntil)
                    {
                        float c = Mathf.Sin(Mathf.PI * Mathf.Clamp01((m.callUntil - m.anim) / 0.5f));
                        rot = Quaternion.AngleAxis(12f * c, right) * rot;
                        scale3.z *= 1f + 0.05f * c;
                    }
                    // 尾をぴっと上げる（スズメ）・胸をふくらませて、その場でくるりと回る（ハト）
                    float sp = ActEnvelope(m, ActSpecial, out _);
                    if (sp > 0f && m.bid == "sparrow") rot = Quaternion.AngleAxis(10f * sp, right) * rot;
                    if (sp > 0f && m.bid == "hato")
                    {
                        scale3 *= 1f + 0.1f * sp;
                        rot = Quaternion.AngleAxis(-6f * sp, right) * rot;
                    }
                    // スズメの砂あび：体をふせて、ゆする（羽のばたばたは Draw で）
                    float bath = ActEnvelope(m, ActShake, out _);
                    if (bath > 0f && m.bid == "sparrow")
                    {
                        scale3.y *= 1f - 0.2f * bath;
                        rot = Quaternion.AngleAxis(Mathf.Sin(m.anim * 16f) * 6f * bath, f) * rot;
                    }
                    // のび：片方の羽をのばして、体を少しかたむける
                    float st = ActEnvelope(m, ActStretch, out _);
                    if (st > 0f) rot = Quaternion.AngleAxis(6f * st, f) * Quaternion.AngleAxis(-4f * st, right) * rot;
                    // 羽づくろい：体をひねって、くちばしを羽の中へ
                    float preen = ActEnvelope(m, ActGroom, out _);
                    if (preen > 0f) rot = Quaternion.AngleAxis(30f * preen, m.up) * Quaternion.AngleAxis(18f * preen, right) * Quaternion.AngleAxis(8f * preen, f) * rot;
                    // 首をかしげて、地面を見る
                    float look = ActEnvelope(m, ActLook, out _);
                    if (look > 0f) rot = Quaternion.AngleAxis(14f * look, f) * Quaternion.AngleAxis(6f * look, right) * rot;
                    break;
                }
                case "pillbug":
                    if (m.curled > 0f) break;
                    if (m.sp.id == "harinezumi")
                    {
                        // ハリネズミ：止まっているときは、鼻をくんくん
                        if (m.moveSpeed < 0.02f) rot = Quaternion.AngleAxis(Mathf.Sin(m.anim * 9f) * 3f * Mathf.Max(0f, Mathf.Sin(m.anim * 0.9f + m.phase)), right) * rot;
                        // しゃくとりむしが近づくと、はりを立てて体をふくらませる
                        float near = 1f - Mathf.Clamp01(((_head - m.pos).magnitude - 1.3f) / 1.5f);
                        scale3 *= 1f + 0.08f * near;
                        // ちょこちょこ小走り（1 歩ごとに、体が小さく上下する）
                        if (m.moveSpeed > 0.02f) bob += m.up * (Mathf.Abs(Mathf.Cos(m.gait)) * 0.03f * s * moving);
                        // 鼻を上げて、くんくんにおいをかぐ
                        float sniff = ActEnvelope(m, ActLook, out _);
                        if (sniff > 0f) rot = Quaternion.AngleAxis((-12f + 2f * Mathf.Sin(m.anim * 12f)) * sniff, right) * rot;
                        // うしろ足でわきばらをかくときは、体を反対へかたむける
                        float scr = ActEnvelope(m, ActGroom, out _);
                        if (scr > 0f) rot = Quaternion.AngleAxis(8f * scr + Mathf.Sin(m.anim * 22f) * 1.5f * scr, f) * rot;
                    }
                    else if (m.moveSpeed > 0.02f) rot = Quaternion.AngleAxis(Mathf.Sin(m.anim * 5f + m.phase) * 4f, m.up) * rot;   // 歩くとき、頭を左右にふって触角でさぐる
                    break;
                case "beetle":
                case "kuwagata":
                {
                    // 角で地面をすくうように、頭を下げる
                    float scoop = ActEnvelope(m, ActSpecial, out float sk);
                    if (scoop > 0f)
                    {
                        rot = Quaternion.AngleAxis(14f * scoop, right) * rot;
                        bob += f * (0.03f * s * Mathf.Sin(sk * Mathf.PI * 2f));
                    }
                    // 体をゆらして、脚をふみかえる
                    float shift = ActEnvelope(m, ActShake, out float wk);
                    if (shift > 0f) rot = Quaternion.AngleAxis(Mathf.Sin(wk * Mathf.PI * 4f) * 4f * shift, f) * rot;
                    // クワガタは、おどすとき体を左右にふる
                    if (m.bid == "kuwagata" && m.display > 0.3f) rot = Quaternion.AngleAxis(Mathf.Sin(m.anim * 5f) * 8f * m.display, m.up) * rot;
                    // ヘラクレスオオカブトは、角を見せるとき、角を上下にふる
                    if (m.sp.id == "herakuresu" && m.display > 0.3f) rot = Quaternion.AngleAxis(Mathf.Sin(m.anim * 4f) * 7f * m.display, right) * rot;
                    break;
                }
                case "crab":
                {
                    // 横に走りだすと、進む方へ体をかたむける
                    if (Mathf.Abs(m.accel) > 0.01f) rot = Quaternion.AngleAxis(-Mathf.Clamp(m.accel * 3f, -6f, 6f) * m.sideSign, f) * rot;
                    // 止まっていると、ときどき、はさみで口もとをつつく（体を小さく前後に）
                    float pick = ActEnvelope(m, ActGroom, out float pk);
                    if (pick > 0f) rot = Quaternion.AngleAxis(Mathf.Max(0f, Mathf.Sin(pk * Mathf.PI * 6f)) * 4f * pick, right) * rot;
                    break;
                }
                case "spider":
                    // 跳ぶ前に、おしりをふってねらいを定める
                    if (m.launchAt >= 0f) rot = Quaternion.AngleAxis(Mathf.Sin(m.anim * 22f) * 5f * m.crouch, m.up) * rot;
                    if (m.raise > 0.05f)
                    {
                        // 見つめるときは、体を左右に小さくずらして、きょりをはかり、おなかを上下にふる
                        bob += right * (Mathf.Sin(m.anim * 1.7f + m.phase) * 0.03f * s * m.raise);
                        rot = Quaternion.AngleAxis(Mathf.Sin(m.anim * 7f) * 3f * m.raise, right) * rot;
                    }
                    break;
                case "mantis":
                case "hanakamakiri":
                    // とても近づかれると、体をそらして大きく見せる
                    if (m.raise > 0.9f && (_head - m.pos).sqrMagnitude < 2f * 2f)
                    {
                        float big = (m.raise - 0.9f) * 10f;
                        rot = Quaternion.AngleAxis(-10f * big, right) * rot;
                        scale3.y *= 1f + 0.06f * big;
                    }
                    break;
                case "dragonfly":
                {
                    float tail = ActEnvelope(m, ActSpecial, out float tk);
                    if (m.sp.id == "hae")
                    {
                        // ハエ：前足をすり合わせるあいだ、体を少し起こして、こきざみにゆれる
                        if (tail > 0f) rot = Quaternion.AngleAxis(-8f * tail + 1.5f * tail * Mathf.Sin(tk * 60f), right) * rot;
                        break;
                    }
                    // とまったまま、ときどきおしりを持ち上げる
                    if (tail > 0f) rot = Quaternion.AngleAxis(15f * tail, right) * rot;
                    break;
                }
                case "mukade":
                {
                    // ムカデ：頭を上げて、触角をのばす・おどされると、頭をもっと上げる
                    float st = Mathf.Max(ActEnvelope(m, ActStretch, out _), m.display);
                    if (st > 0f)
                    {
                        rot = Quaternion.AngleAxis(-(14f + 10f * m.display) * st, right) * rot;
                        bob += m.up * (0.04f * s * st);
                    }
                    // 走るときは、頭を左右に小さくふる
                    rot = Quaternion.AngleAxis(Mathf.Sin(m.gait * 0.5f) * 6f * moving, m.up) * rot;
                    break;
                }
                case "firefly":
                    rot = Quaternion.AngleAxis(6f * FireflyGlow(m), right) * rot;   // 光るたびに、おしりを少し持ち上げる
                    break;
                case "waterstrider":
                {
                    // こいだ瞬間に、体が少し後ろへしずむ
                    float kick = Mathf.Pow(1f - Mathf.Repeat(m.rowPhase, 1f), 4f);
                    rot = Quaternion.AngleAxis(-4f * kick, right) * rot;
                    bob -= m.up * (0.006f * s * kick);
                    break;
                }
                case "gengorou":
                {
                    // 後ろ足でこぐたびに、体がぐいっと前へ出る
                    float kick = Mathf.Pow(1f - Mathf.Repeat(m.rowPhase, 1f), 3f);
                    bob += f * (0.04f * s * kick);
                    scale3.z *= 1f + 0.05f * kick;
                    // 水面で息つぎしているときは、ゆらゆらゆれる
                    if (m.dive < 0.15f) rot = Quaternion.AngleAxis(Mathf.Sin(m.anim * 1.6f + m.phase) * 5f * (1f - m.dive / 0.15f), f) * rot;
                    break;
                }
                case "tokage":
                    if (m.sp.id == "yamori")
                    {
                        // ヤモリ：体をくねらせて走る。目をなめるときは、首をかしげる
                        rot = Quaternion.AngleAxis(Mathf.Sin(m.gait) * 8f * moving, m.up) * rot;
                        float lick = ActEnvelope(m, ActGroom, out float lk);
                        if (lick > 0f) rot = Quaternion.AngleAxis(10f * lick * Mathf.Sin(lk * Mathf.PI * 4f), f) * Quaternion.AngleAxis(-6f * lick, right) * rot;
                        float look = ActEnvelope(m, ActLook, out _);
                        if (look > 0f) rot = Quaternion.AngleAxis(Mathf.Sin(m.anim * 2f) * 18f * look, m.up) * rot;
                        break;
                    }
                    if (Rodent(m))
                    {
                        // リス：止まると、しっぽを立てて体を起こす。顔を洗うときは、うしろ足で立ち上がる
                        float still = 1f - Mathf.Clamp01(moving * 3f);
                        rot = Quaternion.AngleAxis(-6f * still, right) * rot;
                        float wash = ActEnvelope(m, ActGroom, out float wk);
                        if (wash > 0f)
                        {
                            rot = Quaternion.AngleAxis(-28f * wash, right) * rot;
                            bob += m.up * (0.25f * s * wash) + f * (Mathf.Sin(wk * Mathf.PI * 8f) * 0.04f * s * wash);
                        }
                        float look = ActEnvelope(m, ActLook, out _);
                        if (look > 0f) rot = Quaternion.AngleAxis(Mathf.Sin(m.anim * 3f) * 25f * look, m.up) * Quaternion.AngleAxis(-18f * look, right) * rot;
                        // 走るときは、ぴょんぴょん、はねるように
                        if (moving > 0.2f) bob += m.up * (Mathf.Abs(Mathf.Sin(m.gait)) * 0.12f * s * moving);
                        break;
                    }
                    if (m.sp.id == "kameleon")
                    {
                        // カメレオンは、前後にゆれながら歩く
                        bob += f * (Mathf.Sin(m.anim * 2.2f + m.phase) * 0.05f * s * Mathf.Max(moving, 0.3f));
                        break;
                    }
                    // 体をくねらせて走る。止まると、前足をつっぱって頭を上げ、ときどき腕立てふせ
                    rot = Quaternion.AngleAxis(Mathf.Sin(m.gait) * 10f * moving, m.up) * rot;
                    rot = Quaternion.AngleAxis(-7f * (1f - Mathf.Clamp01(moving * 3f)), right) * rot;
                    float pushUp = ActEnvelope(m, ActSpecial, out float uk);
                    if (pushUp > 0f) bob += m.up * (Mathf.Abs(Mathf.Sin(uk * Mathf.PI * 3f)) * 0.06f * s);
                    break;
                case "kamikiri":
                {
                    if (m.sp.id == "higurashi")
                    {
                        // ヒグラシ：鳴くあいだ、おなかをふるわせる。おどろくと、ジジッとあばれる
                        if (m.anim < m.callUntil) scale3.z *= 1f + 0.025f * Mathf.Sin(m.anim * 70f);
                        float buzz = ActEnvelope(m, ActAlarm, out _);
                        if (buzz > 0f) rot = Quaternion.AngleAxis(Mathf.Sin(m.anim * 45f) * 7f * buzz, f) * rot;
                        break;
                    }
                    // 歩くとき、頭を左右にふって、長い触角でさぐる
                    if (moving > 0.05f) rot = Quaternion.AngleAxis(Mathf.Sin(m.anim * 4f + m.phase) * 5f * moving, m.up) * rot;
                    // おどろくと、頭を上下にふってキイキイ鳴く
                    float squeak = ActEnvelope(m, ActAlarm, out _);
                    if (squeak > 0f) rot = Quaternion.AngleAxis(Mathf.Sin(m.anim * 30f) * 6f * squeak, right) * rot;
                    break;
                }
                case "kamemushi":
                {
                    float stink = ActEnvelope(m, ActAlarm, out _);
                    if (stink > 0f) rot = Quaternion.AngleAxis(12f * stink, right) * rot;   // においを出すときは、おしりを上げる
                    break;
                }
                case "okera":
                    if (m.dig > 0.02f && m.dig < 0.98f)
                    {
                        // もぐるときは、前足で土をかき出すように体を左右にゆすりながら沈む。出てくるときは、頭から先に
                        if (m.digDown) rot = Quaternion.AngleAxis(Mathf.Sin(m.anim * 18f) * 8f, f) * rot;
                        else rot = Quaternion.AngleAxis(-25f * m.dig, right) * rot;
                    }
                    break;
                case "nakiusagi":
                {
                    if (m.airborne) break;
                    // 歩くときは、ちょこちょこ跳ねるように、体が上下する
                    if (moving > 0.05f) bob += m.up * (Mathf.Abs(Mathf.Sin(m.gait)) * 0.08f * s * moving);
                    // 鳴くときは、体をふくらませて、口もとを上げる
                    if (m.anim < m.callUntil)
                    {
                        float c = Mathf.Sin(Mathf.PI * Mathf.Clamp01((m.callUntil - m.anim) / 0.5f));
                        scale3 *= 1f + 0.06f * c;
                        rot = Quaternion.AngleAxis(-8f * c, right) * rot;
                    }
                    float look = ActEnvelope(m, ActLook, out _);
                    if (look > 0f) rot = Quaternion.AngleAxis(Mathf.Sin(m.anim * 2.5f) * 30f * look, m.up) * Quaternion.AngleAxis(-10f * look, right) * rot;
                    float rub = ActEnvelope(m, ActGroom, out float rk);
                    if (rub > 0f) rot = Quaternion.AngleAxis(10f * rub + Mathf.Sin(rk * Mathf.PI * 10f) * 4f * rub, right) * rot;
                    break;
                }
                case "sanshouuo":
                {
                    // 歩くとき、体を左右にくねらせる。止まると、ときどき首をもたげる
                    rot = Quaternion.AngleAxis(Mathf.Sin(m.gait) * 12f * moving, m.up) * rot;
                    float look = ActEnvelope(m, ActLook, out _);
                    if (look > 0f) rot = Quaternion.AngleAxis(-9f * look, right) * rot;
                    float st = ActEnvelope(m, ActStretch, out _);
                    if (st > 0f) scale3.z *= 1f + 0.06f * st;
                    break;
                }
                case "mogura":
                    // 顔を出しているとき、鼻をくんくん左右にふる
                    if (m.dig < 0.3f) rot = Quaternion.AngleAxis(Mathf.Sin(m.anim * 7f) * 6f * (1f - m.dig / 0.3f), m.up) * rot;
                    break;
            }
            MoreMotion(m, f, right, s, moving, walker, ref rot, ref scale3, ref bob);   // モーション 200（Creatures.Motion2.cs）
        }

        void Draw(Vector3 camPos)
        {
            using var prof = s_CreatureDraw.Auto();   // 処理時間の計測（パフォーマンスの調整用）
            foreach (var l in _draw.Values) l.m.Clear();
            foreach (var l in _bent.Values) l.Clear();
            // 影の届く距離より遠いいきものは、影の絵に描かない（影は見えないので）
            float shadowReach = InstancedRenderer.ShadowDistance() + InstancedRenderer.ShadowMargin;
            // カメラに映らないいきものは描かない（影の分、少し広めに見る）
            bool cull = _viewReady;
            foreach (var m in _mobs)
            {
                float d2 = (m.pos - camPos).sqrMagnitude;
                if (d2 > DrawDistance * DrawDistance) continue;
                if (cull && d2 > 4f && !GeometryUtility.TestPlanesAABB(_viewPlanes, new Bounds(m.drawPos, Vector3.one * (2.5f * m.scale + 1.5f)))) continue;
                BodyPose(m, out _, out _, out float s, out float moving, out bool ball, out Matrix4x4 body);
                var bodyM = M(m.sp.body);
                _drawRadius = (bodyM != null ? bodyM.bounds.extents.magnitude : 0.5f) * m.scale;
                _drawDist = Mathf.Sqrt(d2);
                _drawSlot = _drawRadius > BigBodyRadius ? m.drawSlot : 0;
                _drawShadow = _drawDist - _drawRadius <= shadowReach;

                string bodyMesh = ball ? m.sp.body + "_Ball" : m.sp.body;
                // モグラ塚は、モグラがもぐっていても見える（オコジョの岩のすみかは、地形といっしょに置いてある）
                if (m.bid == "mogura" && m.sp.id != "okojo")
                {
                    // もぐったり出たりするたびに、モグラ塚の土が少しもり上がる
                    float bulge = 1f + 0.2f * Mathf.Sin(Mathf.PI * m.dig);
                    Add(M("Mogura_Hill"), assets.creature, Matrix4x4.TRS(new Vector3(m.home.x, _area.Height(m.home.x, m.home.z), m.home.z), Quaternion.identity, new Vector3(s, s * bulge, s)));
                }
                if (m.dig > 0.97f) continue;   // すっかりもぐっている
                if (ball || !AddBent(m, M(bodyMesh), body, moving)) Add(M(bodyMesh), assets.creature, body);
                if (m.trail != null && d2 < 70f * 70f) DrawMukade(m, s, moving);

                // 脚（遠くは省く）
                if (m.sp.rig != null && d2 < 60f * 60f && !ball && !(m.bid == "yadokari" && m.emerge < 0.6f))
                {
                    var legs = CreatureRig.Legs(m.sp.rig);
                    // 速く歩くほど、脚を大きくふる
                    float speedK = Mathf.Clamp(m.moveSpeed / Mathf.Max(0.02f, m.sp.speed), 0.5f, 1.4f);
                    float swing = m.sp.legSwing * moving * speedK;
                    float lift = m.sp.legLift * moving;
                    float gait = m.gait;
                    if (moving < 0.05f)
                    {
                        // 止まっているときも、ときどき足をもぞもぞ（止まった直後は、脚をそろえる）
                        bool settling = m.anim < m.settleUntil;
                        swing = settling ? 10f : 3f;
                        lift = settling ? 8f : 2f;
                        gait = settling ? m.gait : m.anim * 1.7f + m.phase;
                    }
                    // 歩きだしの一歩は、脚を大きくふり出す。食べものを運ぶアリは、歩幅を小さく
                    else if (m.accel > 0.05f) swing *= 1f + Mathf.Clamp01(m.accel * 0.5f) * 0.5f;
                    if (m.carrying) swing *= 0.75f;
                    // 段から落ちている間は、脚をばたばたさせる
                    if (m.fallVel > 0.05f && !m.airborne) { swing = 30f; lift = 20f; gait = m.anim * 25f; }
                    // スニーカーグモは、止まっているとき足ぶみして、スニーカーを見せる
                    float stomp = m.sp.legSuffix == "_Sneaker" ? ActEnvelope(m, ActSpecial, out _) : 0f;
                    if (stomp > 0f) { swing = 3f; lift = 26f * stomp; gait = m.anim * 9f; }
                    if (m.airborne) { swing = 0f; lift = 10f; gait = 0f; }
                    if (m.anim < m.deadUntil)
                    {
                        // てんとうむしの死んだふり：脚をちぢめて動かない（ときどき、ぴくっ）
                        swing = 0f; lift = 35f; gait = 0f;
                        if (Mathf.Sin(m.anim * 3.1f + m.phase) > 0.94f) { swing = 6f; lift = 28f; gait = m.anim * 30f; }
                    }
                    else if (m.deadUntil > 0f && m.anim - m.deadUntil < 0.6f) { swing = 14f; lift = 14f; gait = m.anim * 22f; }   // 起きるときは、脚をもぞもぞ動かしてから
                    // だんごむしは、まるくなりかけると、脚をおなかにたたむ
                    if (m.bid == "pillbug" && m.curled > 0f) { swing = 0f; lift = 40f * Mathf.Clamp01(Mathf.Max(m.curlK, m.curled / 0.35f)); gait = 0f; }
                    LegMotion(m, moving, ref swing, ref lift, ref gait);   // 坂・ふみかえ・警戒（モーション 200）
                    if (m.bid == "mogura")
                    {
                        // モグラは、もぐるときも出てくるときも、シャベルの前足で左右かわりばんこに土をかく。
                        // 顔を出しているときは、前足を穴のふちにかけて、ときどき土をかき寄せる
                        bool digging = m.dig > 0.02f && m.dig < 0.98f;
                        float scrape = Mathf.Max(0f, Mathf.Sin(m.anim * 0.9f + m.phase) - 0.6f) * 2.5f;
                        swing = digging ? 38f : 6f + 26f * scrape;
                        lift = digging ? 22f : 4f + 12f * scrape;
                        gait = m.anim * (digging ? 11f : 6f);
                    }
                    // ゲンゴロウは、こいで体がぐいっと出るときに、うしろ足で水をうしろへかききる
                    if (m.bid == "gengorou") { swing = m.sp.legSwing; lift = m.sp.legLift; gait = m.gait + Mathf.PI; }
                    var kind = m.sp.gait;
                    // 前脚で顔や触角の手入れ（アリ・てんとうむし）・ヘルメットをかぶりなおす（ヘルメットアリ）・脚をふみかえる（カブトムシ）
                    bool frontGroom = (m.bid == "ant" || m.bid == "ladybug" || m.bid == "pillbug" || MoreFrontGroom(m)) && m.act == ActGroom;
                    float groomK = frontGroom ? ActEnvelope(m, ActGroom, out _) : 0f;
                    float helmetK = m.bid == "ant" && m.sp.IsRare ? ActEnvelope(m, ActSpecial, out _) : 0f;
                    float shiftK = 0f, shiftT = 0f;
                    if (m.bid == "beetle" || m.bid == "kuwagata") shiftK = ActEnvelope(m, ActShake, out shiftT);
                    for (int li = 0; li < legs.Length; li++)
                    {
                        Mesh lm = M(legs[li].mesh + m.sp.legSuffix);
                        if (lm == null) lm = M(legs[li].mesh);
                        for (int side = 0; side < 2; side++)
                        {
                            bool mirror = side == 1;
                            Matrix4x4 legM;
                            if (li == 0 && m.sp.kind == MobKind.Pouncer && m.anim < m.groomUntil)
                            {
                                // ハエトリグモの顔の手入れ：前脚をすばやく動かす
                                legM = CreatureRig.LegMatrix(legs[li], li, mirror, mirror ? Mathf.PI : 0f, 0f, 18f + 10f * Mathf.Sin(m.anim * 16f + (mirror ? 1.5f : 0f)),
                                    GaitKind.Alternate, legs.Length);
                            }
                            else if (li == 0 && m.sp.kind == MobKind.Pouncer && m.raise > 0.05f)
                            {
                                // ハエトリグモ：見つめるときは、前脚を高く上げる
                                legM = CreatureRig.LegMatrix(legs[li], li, mirror, mirror ? Mathf.PI : 0f, 0f, 38f * m.raise + 4f * Mathf.Sin(m.anim * 5f),
                                    GaitKind.Alternate, legs.Length);
                            }
                            else if (li == 0 && groomK > 0f)
                                legM = CreatureRig.LegPose(legs[li], mirror, 25f * groomK, (20f + 14f * Mathf.Sin(m.anim * 16f + (mirror ? 1.5f : 0f))) * groomK);
                            else if (li == 0 && helmetK > 0f) legM = CreatureRig.LegPose(legs[li], mirror, 30f * helmetK, 40f * helmetK);
                            else if (li == 0 && m.bid == "nanafushi" && moving < 0.05f) legM = CreatureRig.LegPose(legs[li], mirror, 35f, 0f);   // 前脚をそろえて前へのばす（小枝のまね）
                            else if (shiftK > 0f)
                                legM = CreatureRig.LegPose(legs[li], mirror, 0f, 12f * shiftK * Mathf.Max(0f, Mathf.Sin(shiftT * Mathf.PI * 4f + (mirror ? Mathf.PI : 0f) + li * 0.8f)));
                            else
                            {
                                float legGait = gait, legSwing = swing, legLift = lift;
                                if (m.bid == "crab") legGait -= li * 0.7f;   // カニの脚は、前から後ろへ波のように動く
                                if (m.bid == "pillbug") legGait += li * 0.9f;   // だんごむしの 7 対の脚は、うしろから前へ波のように動く
                                if (li == 0 && moving > 0.05f)
                                {
                                    if (m.bid == "beetle" || m.bid == "kuwagata") legLift += 10f * moving;   // カブトムシは、前脚を高く上げて前をさぐる
                                    if (m.bid == "nanafushi") legSwing *= 1.5f;                              // ナナフシは、前脚でさぐるように大きくふる
                                }
                                // アメンボは、前脚で水面をたたいて合図する
                                if (li == 0 && m.bid == "waterstrider" && m.act == ActSpecial) legLift = 25f * Mathf.Max(0f, Mathf.Sin(m.actT * 16f));
                                legM = CreatureRig.LegMatrix(legs[li], li, mirror, legGait, legSwing, legLift, kind, legs.Length);
                            }
                            Add(lm, assets.creature, body * legM);
                        }
                    }
                    // ひざで曲がる手足（鳥・カエル・けもの）
                    var limbs = CreatureRig.Limbs(m.sp.rig);
                    for (int li = 0; li < limbs.Length; li++)
                    {
                        var l = limbs[li];
                        Mesh up = M(l.upper), lo = M(l.lower), ft = l.foot != null ? M(l.foot) : null;
                        for (int side = 0; side < 2; side++)
                        {
                            bool mirror = side == 1;
                            Vector3 goal = LimbGoal(m, limbs, li, mirror, moving, out float pitch);
                            CreatureRig.SolveLimb(l, goal, pitch, mirror, out var mu, out var ml, out var mf);
                            Add(up, assets.creature, body * mu);
                            Add(lo, assets.creature, body * ml);
                            if (ft != null) Add(ft, assets.creature, body * mf);
                        }
                    }
                }

                // レアのいきもののまわりには、光のつぶがくるくる回る（気づきやすいように。大きなマンタは、大きな輪で）
                if (m.sp.IsRare)
                {
                    Mesh spark = M("Firefly_Glow");
                    float ring = m.sp.id == "manta" ? 6f : 1f;
                    // 輪の大きさと高さは、体に合わせる（フラミンゴやカメレオンは、足もとではなく体のまわりを回る）
                    float rr = 0.35f * ring * m.scale, rh = 0.25f * ring * m.scale, rs = 0.45f * Mathf.Sqrt(ring);
                    Mesh rb = ring > 1f ? null : M(m.sp.body);
                    if (rb != null)
                    {
                        rr = Mathf.Max(rr, BodyReach(m) * 1.15f);
                        rh = Mathf.Max(rh, rb.bounds.center.y * m.scale);
                        rs = Mathf.Min(1.4f, rs * Mathf.Sqrt(rr / (0.35f * m.scale)));
                    }
                    for (int k = 0; k < 3; k++)
                    {
                        float a = m.anim * 2.2f / Mathf.Sqrt(ring) + k * 2.094f;
                        Vector3 o = new Vector3(Mathf.Cos(a) * rr, rh + 0.08f * ring * m.scale * Mathf.Sin(a * 1.7f), Mathf.Sin(a) * rr);
                        Add(spark, assets.creatureGlow, Matrix4x4.TRS(m.drawPos + o, Quaternion.identity, Vector3.one * rs));
                    }
                }
                bool farParts = d2 > (m.sp.id == "manta" ? 110f : 75f) * (m.sp.id == "manta" ? 110f : 75f);   // 大きなマンタは、遠くからもむなびれが見える
                for (int pi = 0; pi < m.sp.parts.Length && !farParts; pi++)
                {
                    var part = m.sp.parts[pi];
                    Mesh pm = M(part.mesh);
                    if (pm == null) continue;
                    if (part.glow)
                    {
                        // ホタルの光は、仲間とそろっていくリズムで。しゃくとりむしが近いと、明るく光ってあいさつ
                        float pulse = 0.55f + 0.6f * FireflyGlow(m) + ((_head - m.pos).sqrMagnitude < 2.5f * 2.5f ? 0.4f : 0f);
                        Add(pm, assets.creatureGlow, body * Matrix4x4.Scale(Vector3.one * pulse));
                        continue;
                    }
                    if (part.fixedPart)
                    {
                        Add(pm, assets.creature, body);
                        continue;
                    }
                    if (DrawCoastPart(m, part, pm, body, moving)) continue;
                    if (DrawShrinePart(m, part, pm, body)) continue;
                    if (DrawNightPart(m, part, pm, body)) continue;
                    if (DrawXmasPart(m, part, pm, body)) continue;
                    if (part.onlyCarrying)
                    {
                        // 運んでいる食べものは、歩くたびに少しゆれる
                        if (m.carrying) Add(pm, assets.creature, body * Matrix4x4.Translate(part.offset + Vector3.up * (0.006f * Mathf.Sin(m.gait * 2f))));
                        continue;
                    }
                    if (part.mesh == "Mantis_Arm")
                    {
                        // かまを持ち上げる（近づくと高く）。とても近いと、すばやくくり出す
                        float raise = m.raise * 62f + Mathf.Sin(m.anim * 2f + m.phase) * 3f - m.strike * 90f;
                        if (m.anim < m.groomUntil && m.raise < 0.3f) raise = 25f + 10f * Mathf.Sin(m.anim * 9f);   // かまの手入れ
                        raise += 12f * moving * (1f - m.raise);   // 歩くときは、かまをたたんで胸にそえる
                        for (int side = 0; side < 2; side++)
                        {
                            float mm = side == 0 ? 1f : -1f;
                            float sideRaise = raise + mm * 3f * Mathf.Sin(m.anim * 1.3f + m.phase);   // 左右のかまの高さが、少しずれてゆれる
                            var local = Matrix4x4.TRS(new Vector3(part.offset.x * mm, part.offset.y, part.offset.z), Quaternion.Euler(sideRaise, 0f, 0f), new Vector3(mm, 1f, 1f));
                            Add(pm, assets.creature, body * local);
                        }
                        continue;
                    }
                    if (part.mesh == "Hasamimushi_Tail")
                    {
                        // ハサミムシ：おどすときは、はさみを高く持ち上げる。はねをたたむときは、腹をせなかの上へそらせる。歩くときは、少し左右にゆれる
                        float fold = ActEnvelope(m, ActGroom, out float fk);
                        float raise = 48f * m.display + 80f * fold + 4f * Mathf.Sin(m.anim * 1.7f + m.phase);
                        raise += 6f * moving;   // [M] ハサミムシ：歩くときは、はさみを少し持ち上げる
                        float sway = Mathf.Sin(m.gait * 0.5f) * 6f * moving + 8f * fold * Mathf.Sin(fk * Mathf.PI * 6f);
                        Add(pm, assets.creature, body * Matrix4x4.TRS(part.offset, Quaternion.Euler(0f, sway, 0f) * Quaternion.Euler(-raise, 0f, 0f), Vector3.one));
                        continue;
                    }
                    if (part.mesh == "Hae_Arm")
                    {
                        // ハエの前足：ふだんは前について立つ。とまって手をするときは、胸の前で合わせて、こすり合わせる。飛ぶときは、たたむ
                        float rub = m.airborne ? 0f : ActEnvelope(m, ActSpecial, out _);
                        for (int side = 0; side < 2; side++)
                        {
                            float mm = side == 0 ? 1f : -1f;
                            float inward = rub * (38f + 14f * Mathf.Sin(m.anim * 24f + side * Mathf.PI));
                            float lift = m.airborne ? 35f : rub * (32f + 6f * Mathf.Sin(m.anim * 24f + side * Mathf.PI + 1f));
                            var local = Matrix4x4.TRS(new Vector3(part.offset.x * mm, part.offset.y, part.offset.z),
                                Quaternion.Euler(0f, -inward * mm, 0f) * Quaternion.Euler(lift, 0f, 0f), new Vector3(mm, 1f, 1f));
                            Add(pm, assets.creature, body * local);
                        }
                        continue;
                    }
                    if (part.mesh == "Grasshopper_Hind")
                    {
                        // 跳ぶときは後ろ足をけり出す。かがむときは、たたむ
                        float kick = m.airborne ? -38f : 12f * m.crouch;
                        // [M] バッタ：着地の瞬間は、後ろ足をのばして、いきおいを受けとめる
                        if (!m.airborne && m.launchAt < 0f && m.crouch > 0f && !s_NoMoreMotion) kick -= 15f * m.crouch;
                        // 休んでいるときは、後ろ足をこすり合わせて鳴く
                        if (!m.airborne && m.crouch < 0.05f && m.moveSpeed < 0.02f && Mathf.Sin(m.anim * 0.6f + m.phase) > 0.6f)
                            kick += 8f * Mathf.Sin(m.anim * 14f);
                        float scratch = ActEnvelope(m, ActGroom, out _);   // 片方の後ろ足で、体をかく
                        for (int side = 0; side < 2; side++)
                        {
                            float mm = side == 0 ? 1f : -1f;
                            float legKick = kick + (side == 0 ? 30f * scratch * Mathf.Sin(m.anim * 14f) : 0f);
                            var local = Matrix4x4.TRS(new Vector3(part.offset.x * mm, part.offset.y, part.offset.z), Quaternion.Euler(legKick, 0f, 0f), new Vector3(mm, 1f, 1f));
                            Add(pm, assets.creature, body * local);
                        }
                        continue;
                    }
                    if (m.sp.kind == MobKind.Bird)
                    {
                        // 鳥の羽：地上では体の横にたたみ、飛ぶときは広げてはばたく（Blender で作った向きのまま変換）
                        float hz = part.flapHz * (1f + 0.8f * m.flare);   // 着地の前は、はげしく
                        if (m.airborne) hz *= 1f + Mathf.Clamp(m.vel.y * 0.08f, -0.3f, 0.35f);   // 上るときは速く、下りるときはゆっくり
                        float amp = part.flapAmp * (1f + 0.3f * m.flare);
                        if (m.bid == "hato" && m.airborne && m.t < 0.15f) amp *= 1.4f;   // ハトは、飛び立つときに羽を背中で打ち合わせるように大きく
                        float flap = amp * CreatureRig.FlapWave((m.anim + m.phase) * hz * Mathf.PI * 2f);
                        if (m.airborne && m.flare <= 0f)
                        {
                            // 下りるときや、ときどき空の上では、羽を広げたまますべる
                            bool glide = m.vel.y < -1f || Mathf.Sin(m.anim * 0.8f + m.phase) < -0.3f;
                            if (glide) flap = 18f + 6f * Mathf.Sin(m.anim * 4f);
                        }
                        // カラスは、地上でときどき羽を少し広げる。スズメは、ときどき羽をぴっと動かす
                        bool shrug = !m.airborne && ((m.bid == "crow" && m.anim < m.puffUntil) || m.anim < m.flickUntil);
                        if (shrug) flap = m.bid == "crow" ? 8f : 14f * Mathf.Sin(Mathf.Clamp01((m.flickUntil - m.anim) / 0.25f) * Mathf.PI);
                        // 着地した直後は、広げた羽を少しずつとじる
                        bool settling = !m.airborne && m.anim < m.wingSettleUntil;
                        if (settling) { shrug = true; flap = 30f * Mathf.Clamp01((m.wingSettleUntil - m.anim) / 0.35f); }
                        // 飛び立つ直前に、羽を持ち上げる
                        if (!m.airborne && m.launchAt >= 0f) { shrug = true; flap = 40f * m.crouch; }
                        // 左右の羽（ひとりでする動きでは、片方だけ動かすこともある）
                        bool openR = m.airborne || shrug, openL = openR;
                        float flapR = flap, flapL = flap;
                        if (!m.airborne && !shrug && m.act != 0)
                        {
                            float e = Mathf.Sin(Mathf.PI * Mathf.Clamp01(m.actT / m.actDur));
                            if (m.act == ActShake)
                            {
                                // スズメの砂あび（羽をばたばた）・フラミンゴは羽を広げて見せる
                                openR = openL = true;
                                flapR = flapL = m.sp.id == "flamingo" ? 30f * e : 20f * e * Mathf.Abs(Mathf.Sin(m.anim * 20f));
                            }
                            else if (m.act == ActStretch) { openR = true; flapR = -10f * e; }   // のび：片方の羽を下へのばす
                            else if (m.act == ActGroom) { openR = true; flapR = 12f * e; }      // 羽づくろい：片方の羽を少し上げる
                        }
                        // 地上でとじた羽は、体の横にそってたたんだ形（Blender で、体にそわせて作った）
                        Mesh folded = !m.airborne ? M(part.mesh + "Folded") : null;
                        if (!openR && folded != null) Add(folded, assets.creatureWing, body * CreatureRig.BirdWingFolded(true));
                        else Add(pm, assets.creatureWing, body * CreatureRig.BirdWing(m.sp.birdSize, true, !openR, flapR, m.sp.birdShoulder));
                        if (!openL && folded != null) Add(folded, assets.creatureWing, body * CreatureRig.BirdWingFolded(false));
                        else Add(pm, assets.creatureWing, body * CreatureRig.BirdWing(m.sp.birdSize, false, !openL, flapL, m.sp.birdShoulder));
                        continue;
                    }
                    float yaw = part.restYaw;
                    float roll = part.restRoll;
                    // 上るときは速く、下りるときはゆっくりはばたく（チョウは飛び立ち・着地でさらに速く、トンボはダッシュ中に速く）
                    float hzK = 1f + Mathf.Clamp(m.vel.y * 0.15f, -0.3f, 0.4f) + 0.6f * m.flapBoost;
                    if (m.sp.kind == MobKind.Hover) hzK += 0.3f * Mathf.Clamp01(m.vel.magnitude / Mathf.Max(0.1f, m.sp.speed));
                    float flapS = Mathf.Sin((m.anim + m.phase) * part.flapHz * hzK * Mathf.PI * 2f + pi * 1.3f);
                    switch (m.sp.kind)
                    {
                        case MobKind.Flutter:
                            // 止まっているときは羽をゆっくり開いたり閉じたり。ときどき大きく開く
                            // 飛び立つときは、最初のはばたきを大きく打つ
                            roll = m.airborne ? part.restRoll + part.flapAmp * (1f + 0.35f * m.flapBoost) * flapS : 70f + 12f * Mathf.Sin(m.anim * 2f) - 55f * m.openWings;
                            if (!m.airborne)
                            {
                                // モンシロチョウは、とまると羽をとじて立て、開くことは少ない
                                if (m.bid == "monshiro") roll = 80f + 6f * Mathf.Sin(m.anim * 2f) - 20f * m.openWings;
                                // 日なたぼっこ：羽を大きく開いたまま、しばらくじっと（モーション 200）
                                roll = Mathf.Lerp(roll, 18f, ActEnvelope(m, ActStretch, out _));
                                // 風が強いときにとまっていると、羽をとじて風をうけないようにする
                                float gust = Wind.Gust(Time.time);
                                if (gust > 0.6f) roll = Mathf.Lerp(roll, 86f, (gust - 0.6f) / 0.4f);
                            }
                            // ときどき羽を広げたまま、すーっとすべる
                            if (m.airborne && m.vel.y <= 0.2f && Mathf.Sin(m.anim * 0.7f + m.phase) > 0.85f) roll = part.restRoll + 10f;
                            break;
                        case MobKind.Hover:
                            roll = m.resting ? -10f * m.droop : part.flapAmp * flapS;   // とまっているトンボは、羽を広げたまま（少しずつたれる）
                            break;
                        default:
                            roll = part.flapAmp * flapS;
                            break;
                    }
                    // コウモリは、羽を打ち上げるときは羽をすぼめる（打ち下ろしで大きく広げる）
                    float span = 1f;
                    if (m.bid == "koumori" && m.airborne)
                        span = 1f - 0.3f * Mathf.Max(0f, Mathf.Cos((m.anim + m.phase) * part.flapHz * hzK * Mathf.PI * 2f + pi * 1.3f));
                    int sides = part.pair ? 2 : 1;
                    for (int k = 0; k < sides; k++)
                    {
                        float side = k == 0 ? 1f : -1f;
                        var local = Matrix4x4.TRS(new Vector3(part.offset.x * side, part.offset.y, part.offset.z),
                                        Quaternion.Euler(0f, yaw * side, 0f) * Quaternion.Euler(0f, 0f, roll * side), new Vector3(side * span, 1f, 1f));
                        Add(pm, assets.creatureWing, body * local);
                    }
                }
            }
            DrawBent();
            int pool = 0;
            foreach (var kv in _draw)
            {
                var list = kv.Value.m;
                if (list.Count == 0) continue;
                var rp = new RenderParams(kv.Key.Item2)
                {
                    shadowCastingMode = kv.Key.Item4 ? ShadowCastingMode.On : ShadowCastingMode.Off,
                    receiveShadows = true,
                    worldBounds = kv.Value.bounds,
                };
                var mesh = DetailMeshes.Get(kv.Key.Item1, kv.Key.Item3);   // 小さく見える物は、三角形の少ない形
                int per = InstanceBatch.MaxPerCall;
                for (int start = 0; start < list.Count; start += per)
                {
                    int n = Mathf.Min(per, list.Count - start);
                    if (pool >= _pool.Count) _pool.Add(new Matrix4x4[1023]);
                    var arr = _pool[pool++];
                    list.CopyTo(start, arr, 0, n);
                    InstanceBatch.Draw(rp, mesh, arr, n);   // 描く数をそろえる（WebGL）
                }
            }
        }
    }
}
