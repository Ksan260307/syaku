using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Shakutori.Tests
{
    /// <summary>
    /// いきものの首としっぽ（Creatures.Bend.cs・ToonLitInput.hlsl の ShakuBend）：曲がる所が、それぞれのモデルの形に合っている。
    /// 頭の先はまるごと回り、足の付け根は動かず、しっぽは付け根から先へ曲がる。
    /// </summary>
    public class CreatureBendTests
    {
        static IEnumerable<string> Bodies => Creatures.BendingBodies;

        /// <summary>シェーダーと同じ計算：首の回る割合（0 = 体、1 = 頭）。</summary>
        static float HeadWeight(Vector4 rig, Vector3 p) =>
            Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((p.y - rig.x) * rig.z + (p.z - rig.y) * rig.w + 0.5f));

        static float TailWeight(Vector4 rig, Vector3 p) => Mathf.Clamp01((p.y - rig.x) * rig.z + (p.z - rig.y) * rig.w + 0.5f);

        [TestCaseSource(nameof(Bodies))]
        public void Neck_TurnsTheWholeHeadButNotTheLegs(string body)
        {
            var mesh = TestUtil.LoadWorldAssets().Get(body);
            Assert.IsNotNull(mesh, body);
            var (neck, tail, yawMax, pitchMax) = Creatures.BendShape(body);
            var v = mesh.vertices;
            // いちばん前（鼻先・くちばし。前は -Z）は、まるごと頭
            float zMin = v.Min(p => p.z);
            float len = v.Max(p => p.z) - zMin;
            float nose = v.Where(p => p.z < zMin + 0.02f * len).Average(p => HeadWeight(neck, p));
            Assert.Greater(nose, 0.95f, $"{body} の鼻先が、頭といっしょに回らない（{nose:F2}）");
            // 頭は、体ぜんたいより小さい（首より後ろは回らない）
            float share = v.Average(p => HeadWeight(neck, p));
            Assert.Greater(share, 0.04f, $"{body} の頭（{share:P0}）");
            Assert.Less(share, 0.75f, $"{body} の頭（{share:P0}）");
            // 足の付け根は動かない（足が体からはなれて見えない）
            var hips = CreatureRig.Legs(body).Select(l => l.hip).Concat(CreatureRig.Limbs(body).Select(l => l.hip)).ToList();
            foreach (var hip in hips)
            {
                Assert.Less(HeadWeight(neck, hip), 0.3f, $"{body} の足の付け根 {hip} が、頭といっしょに回る");
                Assert.Less(TailWeight(tail, hip), 0.25f, $"{body} の足の付け根 {hip} が、しっぽといっしょに回る");
            }
            Assert.That(yawMax, Is.InRange(15f, 90f), body);
            Assert.That(pitchMax, Is.InRange(10f, 75f), body);
        }

        [TestCaseSource(nameof(Bodies))]
        public void Tail_BendsFromTheRootToTheTip(string body)
        {
            var (neck, tail, _, _) = Creatures.BendShape(body);
            if (tail.y > 1000f) Assert.Pass("しっぽは曲げない");
            var v = TestUtil.LoadWorldAssets().Get(body).vertices;
            float len = v.Max(p => p.z) - v.Min(p => p.z);
            int tip = v.Count(p => TailWeight(tail, p) > 0.75f);
            Assert.Greater(tip, 4, $"{body} のしっぽの先が曲がらない");
            // うしろ足の付け根より前（腹や胸）は、しっぽといっしょに動かない
            var hips = CreatureRig.Legs(body).Select(l => l.hip.z).Concat(CreatureRig.Limbs(body).Select(l => l.hip.z)).ToList();
            float hind = hips.Count > 0 ? hips.Max() : 0f;
            float front = v.Where(p => p.z < hind - 0.02f * len).Max(p => TailWeight(tail, p));
            Assert.Less(front, 0.2f, $"{body} の腹が、しっぽといっしょに曲がる（{front:F2}）");
            // 首としっぽの両方で回る頂点はない
            Assert.IsFalse(v.Any(p => HeadWeight(neck, p) > 0.02f && TailWeight(tail, p) > 0.02f), $"{body} の首としっぽが重なっている");
        }

        [Test]
        public void OnlyTheBodyMaterialBends()
        {
            // 曲げる計算は、いきものの体の材質だけに入れる（草や石の描画を重くしない）
            var a = TestUtil.LoadWorldAssets();
            Assert.IsNotNull(a.creatureBody);
            Assert.AreEqual("Shakutori/ToonLit", a.creatureBody.shader.name);
            Assert.IsTrue(a.creatureBody.IsKeywordEnabled("_BEND"));
            Assert.IsTrue(a.creatureBody.enableInstancing);
            foreach (var m in new[] { a.creature, a.creatureWing, a.prop, a.bark, a.terrain, a.worm }) Assert.IsFalse(m.IsKeywordEnabled("_BEND"), m.name);
            // 見た目は、足などを描くふつうの材質と同じ
            foreach (var f in new[] { "_OutlineWidth", "_RimStrength", "_SpecularStrength", "_SpecularSize", "_ShadowBrightness" })
                Assert.AreEqual(a.creature.GetFloat(f), a.creatureBody.GetFloat(f), 1e-4f, f);
        }

        [Test]
        public void EveryBendingBodyBelongsToASpecies()
        {
            var used = new HashSet<string>(SpeciesCatalog.All.Select(s => s.body));
            foreach (var b in Bodies) Assert.IsTrue(used.Contains(b), b + " を使ういきものがいない");
        }
    }
}
