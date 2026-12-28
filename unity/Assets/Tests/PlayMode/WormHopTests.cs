using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using static Shakutori.Tests.GameHarness;

namespace Shakutori.Tests
{
    /// <summary>
    /// 総合テスト：操作の反応と、ジャンプ：押すとすぐ頭が前へ出る・止まると立ち方にもどる・途中で向きを変えられる・
    /// 頭が先に行きたい方を向く・平らな所の Space でぴょんと跳ぶ・ためると高く・着地したらすぐ歩ける・
    /// つづけて跳べる・壁へ跳ぶとしがみつく・キノコの上で弾む・一段上へ跳びのれる。
    /// </summary>
    public class WormHopTests
    {
        readonly List<GameObject> _temp = new List<GameObject>();

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            yield return Boot();
            yield return StartNewGame();
            Time.captureDeltaTime = 1f / 60f;   // 跳ぶのは一瞬なので、こま落ちで結果がかわらないように、時間のきざみをそろえる
            yield return Seconds(0.3f);
        }

        [TearDown]
        public void TearDown()
        {
            Time.captureDeltaTime = 0f;
            GameInput.SetVirtualSilk(false);
            ResetInput();
            foreach (var go in _temp) if (go != null) Object.Destroy(go);
            _temp.Clear();
        }

        GameObject Box(Vector3 center, Vector3 size, string name = "TestBox")
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.layer = ShakuConst.SurfaceLayer;
            go.transform.position = center;
            go.transform.localScale = size;
            go.GetComponent<Renderer>().enabled = false;
            _temp.Add(go);
            Physics.SyncTransforms();
            return go;
        }

        Vector3 _top;

        IEnumerator OnDeck(string name = "TestBox")
        {
            _top = TopSurface(ForestLayout.Spawn) + new Vector3(0f, 3.5f, 0f);
            Box(_top + new Vector3(0f, -0.2f, 0f), new Vector3(14f, 0.4f, 14f), name);
            Worm.Spawn(_top + new Vector3(0f, 0f, -3f), Vector3.forward);
            yield return FaceCamera(Vector3.forward);
            yield return Seconds(1.2f);
        }

        /// <summary>seconds だけ押して、はなす。</summary>
        IEnumerator PressHop(float seconds)
        {
            GameInput.SetVirtualSilk(true);
            yield return null;
            float t0 = Time.time;
            while (Time.time - t0 < seconds) yield return null;
            GameInput.SetVirtualSilk(false);
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator PressingForward_MovesTheHeadRightAway()
        {
            yield return OnDeck();
            // 高い所に出てきて、体を起こして見わたしている間でも、押したらすぐ歩きだす
            GameInput.VirtualMove = Vector2.up;
            yield return Seconds(0.1f);
            Assert.AreEqual(InchwormController.Mode.Reach, Worm.State, $"体を起こしていても、すぐ頭から出る（起きあがり {Worm.RearAmount:0.00}）");
            ResetInput();
            yield return Seconds(1f);
            yield return WaitUntil(() => Worm.State == InchwormController.Mode.Idle && Worm.RearAmount < 0.05f, 4f, "ふつうに立つ");
            Vector3 h0 = Worm.body.HeadCenter;
            GameInput.VirtualMove = Vector2.up;
            var log = new System.Text.StringBuilder();
            for (float t = 0f; t < 0.2f; t += Time.deltaTime)
            {
                log.Append($" [{t:0.00}s {Worm.State} 起きあがり={Worm.RearAmount:0.00} 頭={Vector3.Dot(Worm.body.HeadCenter - h0, Vector3.forward):0.000} 足の間={Vector3.Distance(Worm.HeadPoint, Worm.TailPoint):0.00}]");
                yield return null;
            }
            float moved = Vector3.Dot(Worm.body.HeadCenter - h0, Vector3.forward);
            Assert.Greater(moved, 0.1f, "押して 0.2 秒で、頭が前へ出ている" + log);
            // 歩いて止まると、のびきったままにせず、立ち方にもどる
            yield return Seconds(1.5f);
            ResetInput();
            yield return Seconds(1f);
            Assert.AreEqual(InchwormController.Mode.Idle, Worm.State);
            Assert.Less(Vector3.Distance(Worm.HeadPoint, Worm.TailPoint), 0.88f, "尾を引きよせて、次にすぐ動ける形で立つ");
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator HeadLooksWhereTheStickPoints_AndTheStepBends()
        {
            yield return OnDeck();
            yield return Hold(Vector2.up, 1.2f);
            GameInput.VirtualMove = Vector2.up;
            yield return WaitUntil(() => Worm.State == InchwormController.Mode.Reach, 2f, "伸び");
            int steers = Worm.SteerCount, pivots = Worm.QuickPivots;
            float neck = 0f;
            yield return Hold(new Vector2(0.7f, 0.7f), 0.25f, () => neck = Mathf.Max(neck, Worm.Neck.x));
            Assert.Greater(neck, 8f, "頭が、先に右をむく");
            yield return Hold(new Vector2(0.7f, 0.7f), 0.8f);
            Assert.IsTrue(Worm.SteerCount > steers || Worm.QuickPivots > pivots, "伸びている途中でも、向きを変えられる");
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator MovingAway_WhileCoiling_ForgetsTheHop()
        {
            yield return OnDeck();
            int hops = Worm.HopCount;
            GameInput.SetVirtualSilk(true);
            yield return Seconds(0.2f);
            Assert.IsTrue(Worm.IsCoiling, "ためている");
            // ためている途中で、ほかの場所へうつる（地図の移動・安全な場所へもどる、と同じ）
            Vector3 to = _top + new Vector3(5f, 0f, 4f);
            Worm.Spawn(to, Vector3.forward);
            Assert.IsFalse(Worm.IsCoiling, "ためは、わすれる");
            yield return Seconds(0.3f);
            GameInput.SetVirtualSilk(false);
            yield return Seconds(0.8f);
            Assert.AreEqual(hops, Worm.HopCount, "うつった先で、かってに跳ばない");
            Assert.Less(Vector3.Distance(Worm.TailPoint, to), 1f, "うつった先にいる");
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator Space_HopsForward_AndLandsReadyToWalk()
        {
            yield return OnDeck();
            int hops = Worm.HopCount, falls = SaveSystem.Data.falls;
            Vector3 p0 = Worm.CenterPosition;
            GameInput.VirtualMove = Vector2.up;
            yield return PressHop(0.02f);
            yield return WaitUntil(() => Worm.IsHopping, 0.5f, "跳ぶ");
            float high = 0f;
            yield return WaitUntil(() => { high = Mathf.Max(high, Worm.CenterPosition.y - p0.y); return !Worm.IsHopping; }, 3f, "着地");
            Assert.AreEqual(hops + 1, Worm.HopCount);
            Assert.Greater(high, 0.3f, "跳び上がる");
            Assert.Less(high, 1.1f, "ちょん押しは、小さく");
            Assert.Greater(Vector3.Dot(Worm.CenterPosition - p0, Vector3.forward), 0.8f, "前へ進む");
            Assert.AreEqual(falls, SaveSystem.Data.falls, "落ちた回数には数えない");
            yield return Seconds(0.15f);
            Assert.IsTrue(Worm.IsMoving, "着地したら、すぐ歩きだす");
            Assert.Greater(Vector3.Dot(Worm.Heading, Vector3.forward), 0.8f, "前を向いて着く");
        }

        /// <summary>カメラが見下ろしている角度（度。+ が下）。</summary>
        static float LookDown => Mathf.Asin(Mathf.Clamp(-Cam.transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg;

        [UnityTest, Timeout(120000)]
        public IEnumerator HoppingAlong_DoesNotTipTheCameraDown()
        {
            yield return OnDeck();
            // 台のはしから、前へ何度も跳ぶ（とちゅうで台から落ちないように、うしろから）
            Worm.Spawn(_top + new Vector3(0f, 0f, -6f), Vector3.forward);
            yield return FaceCamera(Vector3.forward);
            yield return Seconds(1f);
            float before = LookDown, most = before;
            for (int i = 0; i < 4; i++)
            {
                int hops = Worm.HopCount;
                GameInput.VirtualMove = Vector2.up;
                yield return PressHop(0.1f);
                yield return WaitUntil(() => Worm.HopCount > hops, 1f, "跳ぶ");
                yield return WaitUntil(() => { most = Mathf.Max(most, LookDown); return !Worm.IsHopping; }, 3f, "着地");
                Assert.IsFalse(Worm.IsFalling, $"台の上に着地している（{i + 1} 回目、{Worm.CenterPosition - _top}）");
                ResetInput();
                yield return Seconds(0.2f);
            }
            Assert.Less(most, before + 4f, $"跳んでいるあいだも、下を向かない（{before:0.0} 度 → 最大 {most:0.0} 度）");
            Assert.AreEqual(before, LookDown, 2f, "何度跳んでも、カメラの角度はそのまま");
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator FallingFromHigh_LooksDown_ThenTheCameraComesBack()
        {
            yield return OnDeck();
            // 広い台の上の、高い壁から手をはなす
            Box(_top + new Vector3(0f, 4f, 0f), new Vector3(0.4f, 8f, 2f));
            float x = _top.x + 0.2f, y = _top.y + 6.5f;
            Worm.Spawn(new Vector3(x, y - 0.4f, _top.z), Vector3.right, new Vector3(x, y + 0.4f, _top.z), Vector3.right);
            yield return FaceCamera(Vector3.forward);
            yield return Seconds(1f);
            float before = LookDown, most = before;
            Worm.LetGo();
            yield return WaitUntil(() => Worm.IsFalling, 1f, "手をはなす");
            yield return WaitUntil(() => { most = Mathf.Max(most, LookDown); return !Worm.IsFalling; }, 6f, "着地");
            Assert.Greater(most, before + 8f, $"高い所から落ちているときは、落ちる先を見る（{before:0.0} 度 → 最大 {most:0.0} 度）");
            yield return Seconds(2.5f);
            Assert.AreEqual(before, LookDown, 2f, "着地したら、もとの角度にもどる");
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator HoldingSpace_HopsHigher_AndABufferedPressHopsAgain()
        {
            yield return OnDeck();
            float y0 = Worm.CenterPosition.y;
            float low = 0f, high = 0f;
            yield return PressHop(0.02f);
            yield return WaitUntil(() => Worm.IsHopping, 0.5f, "跳ぶ");
            yield return WaitUntil(() => { low = Mathf.Max(low, Worm.CenterPosition.y - y0); return !Worm.IsHopping; }, 3f, "着地");
            yield return Seconds(0.6f);
            yield return PressHop(0.6f);
            yield return WaitUntil(() => Worm.IsHopping, 1f, "ためて跳ぶ");
            int hops = Worm.HopCount;
            bool pressed = false;
            yield return WaitUntil(() =>
            {
                high = Mathf.Max(high, Worm.CenterPosition.y - y0);
                // 下りてきて、着く少し前に、もう一度
                if (!pressed && Worm.AirVelocity.y < -2f && Worm.CenterPosition.y - y0 < 0.35f) { pressed = true; GameInput.SetVirtualSilk(true); }
                return !Worm.IsHopping;
            }, 3f, "着地");
            GameInput.SetVirtualSilk(false);
            Assert.Greater(high, low * 1.5f, $"ためるほど高く low={low:0.00} high={high:0.00}");
            Assert.IsTrue(pressed);
            yield return WaitUntil(() => Worm.HopCount > hops, 0.6f, "着地の前に押しておくと、つづけて跳ぶ");
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator Hopping_GetsOntoALedge_AndGrabsAWall()
        {
            yield return OnDeck();
            // 体の高さの何倍もある段へ、ためて跳びのる（または、しがみついて登る）
            Box(_top + new Vector3(0f, 0.3f, 1.2f), new Vector3(4f, 0.6f, 5f));
            GameInput.VirtualMove = Vector2.up;
            yield return WaitUntil(() => Worm.HeadPoint.z > _top.z - 2.3f, 4f, "段の手前");
            yield return PressHop(0.4f);
            yield return WaitUntil(() => Worm.TailPoint.y > _top.y + 0.55f, 5f, "段の上");
            // 高い壁へ跳ぶと、しがみつく
            Worm.Spawn(_top + new Vector3(-5f, 0f, 0f), Vector3.forward);
            Box(_top + new Vector3(-5f, 2f, 3f), new Vector3(3f, 4f, 0.6f));
            ResetInput();
            yield return FaceCamera(Vector3.forward);
            yield return Seconds(0.8f);
            GameInput.VirtualMove = Vector2.up;
            yield return WaitUntil(() => Worm.HeadPoint.z > _top.z + 1.2f, 4f, "壁の手前");
            yield return PressHop(0.3f);
            yield return WaitUntil(() => Worm.SurfaceUp.y < 0.5f && Worm.HeadPoint.y > _top.y + 0.3f, 4f, "壁にしがみつく");
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator Mushroom_IsATrampoline()
        {
            yield return OnDeck("Mushroom_Test");
            Assert.AreEqual("mushroom", ShakuPhysics.MaterialOf(_temp[0].GetComponent<Collider>()).name, "キノコの材質");
            float y0 = Worm.CenterPosition.y, first = 0f, second = 0f;
            int bounces = 0;
            System.Action<float> count = _ => bounces++;
            Worm.Bounced += count;
            GameInput.SetVirtualSilk(true);
            yield return Seconds(0.12f);
            GameInput.SetVirtualSilk(false);
            yield return WaitUntil(() => Worm.IsHopping, 0.5f, "跳ぶ");
            GameInput.SetVirtualSilk(true);   // 押したまま着地すると、もっと高く
            yield return WaitUntil(() =>
            {
                float h = Worm.CenterPosition.y - y0;
                if (bounces == 0) first = Mathf.Max(first, h); else second = Mathf.Max(second, h);
                return bounces >= 2 || !Worm.IsHopping;
            }, 6f, "弾む");
            GameInput.SetVirtualSilk(false);
            Worm.Bounced -= count;
            Assert.GreaterOrEqual(bounces, 1, "キノコの上では弾む");
            Assert.Greater(second, first * 1.15f, $"押していると、もっと高く弾む first={first:0.00} second={second:0.00}");
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator Edge_KeepsItsOldMeaning()
        {
            yield return OnDeck();
            // 台のふち：Space は、いままでどおり糸
            Worm.Spawn(_top + new Vector3(0f, 0f, 6.1f), Vector3.forward);
            yield return Seconds(0.6f);
            GameInput.VirtualMove = Vector2.up * 0.5f;
            yield return WaitUntil(() => Worm.CanDropSilk, 3f, "ふち");
            ResetInput();
            int hops = Worm.HopCount;
            yield return PressHop(0.05f);
            yield return Seconds(0.1f);
            Assert.AreEqual(InchwormController.Mode.Hang, Worm.State, "ふちでは、糸でぶら下がる");
            Assert.AreEqual(hops, Worm.HopCount);
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator Leaning_OverTheEdge_SpaceStillShootsSilk()
        {
            yield return OnDeck();
            // ふちから押しつづけて、のり出した（落ちかけた）ときに Space：落ちずに、糸でぶら下がる
            Worm.Spawn(_top + new Vector3(0f, 0f, 5.6f), Vector3.forward);
            yield return Seconds(0.6f);
            GameInput.VirtualMove = Vector2.up;
            yield return WaitUntil(() => Worm.IsAboutToFall && Worm.CanDropSilk, 6f, "のり出す");
            GameInput.SetVirtualSilk(true);
            yield return Seconds(0.05f);
            GameInput.SetVirtualSilk(false);
            yield return Seconds(0.05f);
            Assert.AreEqual(InchwormController.Mode.Hang, Worm.State, "落ちかけても、糸でぶら下がれる");
            ResetInput();
            yield return Seconds(0.6f);
            Assert.AreEqual(InchwormController.Mode.Hang, Worm.State, "あとから落ちない");
        }
    }
}
