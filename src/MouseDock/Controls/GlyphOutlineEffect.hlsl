sampler2D glyph : register(s0);
float4 outline : register(c0);
float4 screenStep : register(c1);

float4 main(float2 uv : TEXCOORD0) : COLOR
{
    float2 dx = screenStep.xy;
    float2 dy = screenStep.zw;
    float4 ink = tex2D(glyph, uv);
    // 只扩展字形的透明度，取相邻像素形成一圈细边。
    float coverage = max(tex2D(glyph, uv + dx * 1.4).a, tex2D(glyph, uv - dx * 1.4).a);
    coverage = max(coverage, max(tex2D(glyph, uv + dy * 1.4).a, tex2D(glyph, uv - dy * 1.4).a));
    coverage = max(coverage, max(tex2D(glyph, uv + dx + dy).a, tex2D(glyph, uv - dx - dy).a));
    coverage = max(coverage, max(tex2D(glyph, uv + dx - dy).a, tex2D(glyph, uv - dx + dy).a));
    return ink + float4(outline.rgb, 1) * (coverage * (1 - ink.a));
}
