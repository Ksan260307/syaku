#ifndef SHAKUTORI_TOON_LIT_INPUT_INCLUDED
#define SHAKUTORI_TOON_LIT_INPUT_INCLUDED

#include "ToonCommon.hlsl"

TEXTURE2D(_BaseMap);    SAMPLER(sampler_BaseMap);
TEXTURE2D(_DetailMap);  SAMPLER(sampler_DetailMap);

CBUFFER_START(UnityPerMaterial)
    float4 _BaseMap_ST;
    half4 _BaseColor;
    half _VertexColorSRGB;
    half4 _ShadowTint;
    half _ShadowThreshold;
    half _ShadowSoftness;
    half _ShadowBrightness;
    half4 _RimColor;
    half _RimStrength;
    half _RimWidth;
    half4 _SpecularColor;
    half _SpecularStrength;
    half _SpecularSize;
    half4 _EmissionColor;
    half _EmissionTint;
    half _GrainStrength;
    half4 _OutlineColor;
    half _OutlineWidth;
    half _OutlineSmoothNormals;
    half _DetailScale;
    half _DetailStrength;
    half _WindStrength;
    half _NearFadeDistance;
    half _Cull;
    half _HueShift;
    half _SatMul;
    half _ValMul;
    half _HueAlong;
    half _Stripes;
    half _StripeDark;
    half _Dots;
    float4 _BendNeckRig;
    float4 _BendTailRig;
CBUFFER_END

// ------------------------------------------------------------------
// いきものの首としっぽを曲げる（Creatures.Bend.cs）。体のメッシュの前は -Z
// _BendNeckRig / _BendTailRig … 曲がる所のまん中 (y, z) と、のびる向き ÷ 長さ (y, z)。種ごとに同じ
// _BendHead … 首の向き（ラジアン。Y・X・Z 軸まわり）と、頭を前へ出す量。_BendTail … しっぽの向き（Y・X・Z 軸まわり）。1 ぴきごと
// ------------------------------------------------------------------
#if defined(_BEND)
UNITY_INSTANCING_BUFFER_START(ShakuBendProps)
    UNITY_DEFINE_INSTANCED_PROP(float4, _BendHead)
    UNITY_DEFINE_INSTANCED_PROP(float4, _BendTail)
UNITY_INSTANCING_BUFFER_END(ShakuBendProps)

float3 ShakuTurnY(float3 v, float a) { float s, c; sincos(a, s, c); return float3(v.x * c + v.z * s, v.y, v.z * c - v.x * s); }
float3 ShakuTurnX(float3 v, float a) { float s, c; sincos(a, s, c); return float3(v.x, v.y * c - v.z * s, v.y * s + v.z * c); }
float3 ShakuTurnZ(float3 v, float a) { float s, c; sincos(a, s, c); return float3(v.x * c - v.y * s, v.x * s + v.y * c, v.z); }
#endif

/// 首から先としっぽの頂点を、なめらかに回す（頂点の位置と法線。メッシュの座標）
void ShakuBend(inout float3 p, inout float3 n)
{
#if defined(_BEND)
    float4 head = UNITY_ACCESS_INSTANCED_PROP(ShakuBendProps, _BendHead);
    float4 tail = UNITY_ACCESS_INSTANCED_PROP(ShakuBendProps, _BendTail);
    // 首：まん中を軸に。曲がる帯の中で少しずつ回し、その先（頭）は、形をくずさず、まるごと回す
    float w = smoothstep(0.0, 1.0, dot(p.yz - _BendNeckRig.xy, _BendNeckRig.zw) + 0.5);
    if (w > 0.0)
    {
        float3 c = float3(0.0, _BendNeckRig.xy);
        float3 a = head.xyz * w;
        p = c + ShakuTurnY(ShakuTurnX(ShakuTurnZ(p - c, a.z), a.y), a.x);
        n = ShakuTurnY(ShakuTurnX(ShakuTurnZ(n, a.z), a.y), a.x);
        p.z -= head.w * w;
    }
    // しっぽ：付け根から先へ、弧をえがいて曲げる（先ほど大きく回る。位置は弧の弦の向き＝半分の角度）
    float t = saturate(dot(p.yz - _BendTailRig.xy, _BendTailRig.zw) + 0.5);
    if (t > 0.0)
    {
        float3 r = float3(0.0, _BendTailRig.xy - 0.5 * _BendTailRig.zw / max(dot(_BendTailRig.zw, _BendTailRig.zw), 1e-6));
        float3 a = tail.xyz * t;
        p = r + ShakuTurnY(ShakuTurnX(ShakuTurnZ(p - r, a.z), a.y * 0.5), a.x * 0.5);
        n = ShakuTurnY(ShakuTurnX(ShakuTurnZ(n, a.z), a.y), a.x);
    }
#endif
}

ShakuToonParams ShakuGetParams()
{
    ShakuToonParams p;
    p.shadowTint = _ShadowTint.rgb;
    p.threshold = _ShadowThreshold;
    p.softness = _ShadowSoftness;
    p.shadowBrightness = _ShadowBrightness;
    p.rimColor = _RimColor.rgb;
    p.rimStrength = _RimStrength;
    p.rimWidth = _RimWidth;
    p.specColor = _SpecularColor.rgb;
    p.specStrength = _SpecularStrength;
    p.specSize = _SpecularSize;
    return p;
}

float3 ShakuDeformWS(float3 positionWS, half vertexAlpha)
{
#if defined(_WIND)
    positionWS = ShakuApplyWind(positionWS, vertexAlpha, _WindStrength, ShakuObjectPhase());
#endif
    return positionWS;
}

half3 ShakuAlbedo(half4 vcolor, float2 uv, float3 positionWS)
{
    half3 albedo = _BaseColor.rgb * ShakuVertexColor(vcolor.rgb, _VertexColorSRGB);
    albedo *= SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv).rgb;
#if defined(_HUE_SHIFT)
    // しゃくとりむしのきせかえ：uv.x は体のどこか（尾 0 → 頭 1）、uv.y は体のまわりの角度（0〜1）
    albedo = ShakuHueShift(albedo, _HueShift + _HueAlong * uv.x, _SatMul, _ValMul);
    // しま：体の前後に、こい帯
    albedo *= 1.0h - _StripeDark * step(0.5h, frac(uv.x * _Stripes)) * step(0.5h, _Stripes);
    // 水玉：体のまわりに 8 つ、前後に 26 の、まるい白い点
    float2 cell = frac(float2(uv.x * 26.0, uv.y * 8.0)) - 0.5;
    half dotK = smoothstep(0.24h, 0.18h, length(cell)) * _Dots;
    albedo = lerp(albedo, half3(0.95h, 0.92h, 0.93h), dotK);
#endif
#if defined(_GRAIN)
    // もくめ：板・角材・丸太の、長い向きにそったすじ。座標は Blender でつける（build_forest_kit.py の wood_grain）
    // たての座標が 500 より大きい所だけ（1000 = 木、2000 = 松の葉など、細いすじだけ）。ほかの物の座標は 0
    if (uv.y > 500.0)
    {
        half wood = step(uv.y, 1500.0);
        float2 g = float2(uv.x, uv.y - (wood > 0.5h ? 1000.0 : 2000.0));
        half gk = _GrainStrength * saturate(1.5h - distance(positionWS, _WorldSpaceCameraPos.xyz) / 40.0h);
        half warp = SAMPLE_TEXTURE2D(_DetailMap, sampler_DetailMap, g * float2(0.12, 0.022)).g;
        half2 fib = SAMPLE_TEXTURE2D(_DetailMap, sampler_DetailMap, g * lerp(float2(1.1, 0.16), float2(0.85, 0.04), wood)).rg - 0.5h;
        // 年輪のすじ：ゆがめた横の座標で、くりかえす線
        float ring = frac(g.x * 1.15 + warp * 4.0);
        half ln = (1.0h - smoothstep(0.0h, 0.16h, ring)) + smoothstep(0.72h, 1.0h, ring);
        albedo *= 1.0h + gk * lerp((fib.r + fib.g) * 1.7h, fib.r * 0.75h + 0.05h - ln * 0.26h, wood);
    }
#endif
#if defined(_TERRAIN)
    // 模様の座標：地面は上から見た座標。切り立った所（石垣・がけ）は、横から見た座標にする（上からのままだと、たてに引きのばされて、すじになる）
    float3 faceN = abs(normalize(cross(ddy(positionWS), ddx(positionWS))));
    float2 pg = positionWS.xz;
    if (faceN.y < 0.5) pg = float2(faceN.x > faceN.z ? positionWS.z : positionWS.x, positionWS.y * 1.15);
    half d1 = SAMPLE_TEXTURE2D(_DetailMap, sampler_DetailMap, pg * _DetailScale).r;
    half d2 = SAMPLE_TEXTURE2D(_DetailMap, sampler_DetailMap, pg * _DetailScale * 0.173 + 0.31).g;
    half d = (d1 * 0.6h + d2 * 0.4h) - 0.5h;
    albedo *= 1.0h + d * _DetailStrength * 2.0h;
    albedo = lerp(albedo, albedo * half3(1.06h, 1.02h, 0.9h), saturate(d2 - 0.5h) * _DetailStrength);
    // 近くの地面の、こまかな模様（しゃくとりむしの目の高さで、手前の地面がのっぺりしないように）。
    // 遠くは、ちらつかないように消す。色で、草・砂・雪を見分ける
    float camDist = distance(positionWS, _WorldSpaceCameraPos.xyz);
    half nearK = saturate(1.6h - camDist / 28.0h);
    half4 fa = SAMPLE_TEXTURE2D(_DetailMap, sampler_DetailMap, pg * 0.55);
    half4 fb = SAMPLE_TEXTURE2D(_DetailMap, sampler_DetailMap, pg * 1.7 + 0.37);
    half greenK = saturate((albedo.g - max(albedo.r, albedo.b)) * 10.0h);
    half whiteK = saturate((min(albedo.r, min(albedo.g, albedo.b)) - 0.5h) * 5.0h);
    half sandK = saturate((albedo.r - albedo.b) * 4.0h - 0.35h) * (1.0h - greenK) * (1.0h - whiteK);
    // つぶのざらつきと、小石・土くれ（緑でない所に、こい点）
    half grain = (fa.r * 0.5h + fb.r * 0.5h) - 0.5h;
    albedo *= 1.0h + grain * _ShakuGround.x * nearK * 1.4h;
    half pb = max(SAMPLE_TEXTURE2D(_DetailMap, sampler_DetailMap, pg * 0.13).b,
                  SAMPLE_TEXTURE2D(_DetailMap, sampler_DetailMap, pg * 0.29 + 0.61).b * 0.75h);
    albedo *= 1.0h - pb * (1.0h - greenK * 0.7h) * (1.0h - whiteK) * _ShakuGround.x * nearK * 0.45h;
    // 草の株のむら（緑の所：明るい株と、こいすき間。細長くすると、手前で流れたように見える）
    half st = SAMPLE_TEXTURE2D(_DetailMap, sampler_DetailMap, float2(positionWS.x * 1.25 + positionWS.z * 0.2, positionWS.z * 1.05 - positionWS.x * 0.15)).g - 0.5h;
    albedo *= 1.0h + st * greenK * _ShakuGround.y * nearK * 1.6h;
    // 砂紋（風のつけた、ゆるい波の線）
    half rip = sin(dot(positionWS.xz, float2(0.83, 0.55)) * 2.6 + d2 * 10.0) * 0.5h + 0.5h;
    albedo *= 1.0h - rip * rip * sandK * _ShakuGround.z * saturate(1.4h - camDist / 50.0h) * 0.16h;
    // 雪のきらめき（見る所がかわると、光る点もかわる）
    // （光る点は動かさず、見る所によって、点く点がかわる）
    half sp = SAMPLE_TEXTURE2D(_DetailMap, sampler_DetailMap, positionWS.xz * 0.07).a;
    half tw = SAMPLE_TEXTURE2D(_DetailMap, sampler_DetailMap, positionWS.xz * 0.21 + _WorldSpaceCameraPos.xz * 0.08).g;
    albedo += sp * smoothstep(0.5h, 0.65h, tw) * whiteK * _ShakuGround.w * nearK * 2.0h;
#endif
    return albedo;
}

void ShakuNearFade(float3 positionWS, float4 positionCS)
{
#if defined(_NEAR_FADE)
    float dist = distance(positionWS, _WorldSpaceCameraPos.xyz);
    float fade = saturate((dist - _NearFadeDistance * 0.4) / max(_NearFadeDistance, 0.001));
    clip(fade - ShakuBayer4(positionCS.xy));
#endif
}

#endif
