using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using static Shakutori.Tests.GameHarness;

namespace Shakutori.Tests
{
    /// <summary>
    /// 総合テスト：いきものの首としっぽ（Creatures.Bend.cs）。しゃくとりむしを目で追う・見まわすときは体ではなく首が回る・
    /// 歩く鳥の首ふり・首の曲がる体も、まとめ描きで描かれる。
    /// </summary>
    public class CreatureBendPlayTests
    {
        static Creatures C => GM.creatures;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            yield return Boot();
            yield return StartNewGame();
            yield return Seconds(0.3f);
        }

        [TearDown]
        public void TearDown() => ResetInput();

        /// <summary>体の向きが、進む向きから左右へ何度ずれているか・上下へ何度かたむいているか。</summary>
        static Vector2 BodyTurn(string id)
        {
            var info = C.Info(id);
            Vector3 bf = -(Vector3)C.BodyMatrixOf(id).GetColumn(2);
            bf.Normalize();
            float yaw = Vector3.SignedAngle(Vector3.ProjectOnPlane(info.fwd, info.up), Vector3.ProjectOnPlane(bf, info.up), info.up);
            return new Vector2(yaw, Mathf.Asin(Mathf.Clamp(Vector3.Dot(bf, info.up), -1f, 1f)) * Mathf.Rad2Deg);
        }

        [UnityTest, Timeout(180000)]
        public IEnumerator Mantis_FollowsTheWormWithItsHead()
        {
            foreach (float side in new[] { 1f, -1f })
            {
                var info = C.Info("mantis");
                Vector3 right = Vector3.Cross(info.up, info.fwd).normalized;
                Vector3 at = info.pos + right * (1.5f * side) + info.fwd * 0.5f;
                Worm.Spawn(TopSurface(new Vector2(at.x, at.z)), -right * side);
                // 目をはなす（よそ見をする）こともあるので、少し待って、しっかり向いた時を見る
                // （体を使う、ほかのしぐさのとちゅうは、のぞく）
                float best = 0f, body = 99f;
                for (float t = 0f; t < 10f && !(best * side > 25f && body < 15f); t += Time.deltaTime)
                {
                    yield return null;
                    float yaw = C.BendOfMob("mantis").head.x;
                    if (yaw * side > best * side) best = yaw;
                    if (yaw * side > 25f) body = Mathf.Min(body, Mathf.Abs(BodyTurn("mantis").x));
                }
                Assert.Greater(best * side, 25f, side > 0f ? "右のしゃくとりむしの方へ、首を向ける" : "左のしゃくとりむしの方へ、首を向ける");
                Assert.Less(body, 15f, "体は、そのまま");
            }
        }

        [UnityTest, Timeout(180000)]
        public IEnumerator Crow_LooksAroundWithItsHeadAndKeepsItsBodyStill()
        {
            Vector3 c = C.PositionOf("crow");
            Place(new Vector2(c.x + 22f, c.z), Vector3.left);   // 遠くから
            float head = 0f, down = 0f, body = 0f, tilt = 0f, bobLo = 0f, bobHi = 0f;
            for (float t = 0f; t < 25f && (head < 12f || down < 15f || bobHi - bobLo < 0.5f); t += Time.deltaTime)
            {
                yield return null;
                var info = C.Info("crow");
                var bend = C.BendOfMob("crow");
                bobLo = Mathf.Min(bobLo, bend.forward);
                bobHi = Mathf.Max(bobHi, bend.forward);
                if (info.airborne || info.moveSpeed > 0.02f || info.act != 0) continue;
                head = Mathf.Max(head, Mathf.Abs(bend.head.x));
                down = Mathf.Max(down, bend.head.y);
                var turn = BodyTurn("crow");
                body = Mathf.Max(body, Mathf.Abs(turn.x));
                tilt = Mathf.Max(tilt, Mathf.Abs(turn.y));
            }
            Assert.Greater(head, 12f, "首で見まわす");
            Assert.Greater(down, 15f, "首で、足もとをついばむ");
            Assert.Less(body, head, "体は、首より小さくしか回らない");
            Assert.Less(tilt, 14f, "ついばむときも、体は大きくかたむかない（足が地面からはなれない）");
            Assert.Greater(bobHi - bobLo, 0.5f, "歩くとき、頭を前後にふる");
        }

        [UnityTest, Timeout(180000)]
        public IEnumerator Bends_StayInRangeForEveryCreature()
        {
            // 首としっぽの角度は、いつも決まったはばの中（ばねがはね上がって、首がねじ切れない）
            for (float t = 0f; t < 8f; t += Time.deltaTime)
            {
                yield return null;
                foreach (var id in C.SpeciesHere())
                {
                    string body = SpeciesCatalog.Get(id).body;
                    if (!Creatures.CanBend(body)) continue;
                    var (_, _, yawMax, pitchMax) = Creatures.BendShape(body);
                    var b = C.BendOfMob(id);
                    Assert.LessOrEqual(Mathf.Abs(b.head.x), yawMax + 0.01f, id);
                    Assert.LessOrEqual(Mathf.Abs(b.head.y), pitchMax + 0.01f, id);
                    Assert.LessOrEqual(Mathf.Abs(b.tail.x), 90f, id + " のしっぽ（左右）");
                    Assert.LessOrEqual(Mathf.Abs(b.tail.y), 110f, id + " のしっぽ（上下）");
                    Assert.IsFalse(float.IsNaN(b.head.x + b.head.y + b.head.z + b.tail.x + b.tail.y + b.forward), id);
                }
            }
        }
    }
}
