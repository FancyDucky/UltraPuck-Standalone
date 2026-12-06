// Ultra Puck: lightning round a card ("aura": "lightning" on a card, Ukulele): jagged bolts crawl round its edge, jumping
// to new shapes many times a second, with forks flicking out now and then and a soft flickering glow. Added to what's
// behind (light), so it never darkens anything.
//   _Size     this quad's width and height (card units), centred on the card
//   _Card     the card's half width, half height and corner radius
//   _Colour   the bolts' colour; _Colour2 the glow's (the card's colour)
//   _Alpha    strength (0 = off); _Seed so cards differ
Shader "UltraPuck/CardLightning"
{
    Properties
    {
        _Size ("Quad width, height", Vector) = (3.6, 4.6, 0, 0)
        _Card ("Card half width, half height, corner", Vector) = (1.25, 1.75, 0.17, 0)
        _Colour ("Bolt colour", Color) = (0.55, 0.8, 1, 1)
        _Colour2 ("Glow colour", Color) = (0.25, 0.9, 0.5, 1)
        _Alpha ("Strength", Float) = 1
        _Seed ("Seed", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Blend One One
        ZWrite Off
        Cull Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            float4 _Size, _Card, _Colour, _Colour2;
            float _Alpha, _Seed;

            struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; };
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }

            float hash (float n) { return frac(sin(n * 12.9898 + _Seed * 7.13) * 43758.5453); }

            // jagged 1D noise (straight lines between random points: a bolt's zigzag), -0.5..0.5, repeating every `period`
            float zig (float x, float period, float s)
            {
                float i = floor(x), f = frac(x);
                return lerp(hash(fmod(i, period) + s), hash(fmod(i + 1.0, period) + s), f) - 0.5;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float2 p = (i.uv - 0.5) * _Size.xy;
                // how far outside the card's rounded edge (negative inside)
                float2 q = abs(p) - (_Card.xy - _Card.z);
                float d = length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - _Card.z;
                // where round the card (0..1), for the bolts' zigzag
                float u = atan2(p.y, p.x) / 6.2831853 + 0.5;
                float t = _Time.y;
                float3 light = 0;
                for (int k = 0; k < 3; k++)
                {
                    // each bolt jumps to a new shape ~12 times a second, out of step with the others
                    float s = floor(t * (11.0 + 3.0 * k) + k * 0.37) * 3.1 + k * 41.0;
                    float n = zig(u * 48.0, 48.0, s) * 0.11 + zig(u * 13.0, 13.0, s + 9.0) * 0.16;
                    float gap = abs(d - (0.07 + 0.05 * k) - n);
                    // only some stretches of the edge are lit at a time
                    float lit = smoothstep(0.12, 0.3, zig(u * 5.0, 5.0, s + 23.0));
                    float core = exp(-gap / 0.010);
                    float glow = exp(-gap / 0.06);
                    light += (lerp(_Colour.rgb, float3(1, 1, 1), 0.7) * core * 1.3 + _Colour.rgb * glow * 0.55) * lit;
                }
                // a fork now and then: a short spike straight out from the edge
                float fs = floor(t * 9.0) * 1.7;
                float at = hash(fs + 3.0);
                float du = abs(frac(u - at + 0.5) - 0.5) * 12.0;       // across the spike
                float along = d / (0.25 + 0.3 * hash(fs + 5.0));          // along it (0 at the edge, 1 at its tip)
                float wob = zig(along * 6.0 + fs, 1000.0, fs) * 0.35;
                float spike = exp(-abs(du + wob) / 0.03) * step(0.0, along) * saturate(1.0 - along) * step(0.55, hash(fs + 8.0));
                light += lerp(_Colour.rgb, float3(1, 1, 1), 0.6) * spike * 1.2;
                // a soft flickering glow in the card's colour, hugging the edge
                float flicker = 0.75 + 0.25 * sin(t * 23.0 + _Seed) * sin(t * 7.3);
                light += _Colour2.rgb * exp(-max(d, 0.0) / 0.22) * 0.35 * flicker * step(-0.02, d);
                // nothing over the card's face, and fade out before the quad's edge
                light *= smoothstep(-0.05, 0.0, d);
                float2 edge = 0.5 - abs(i.uv - 0.5);
                light *= saturate(min(edge.x, edge.y) * 12.0);
                return fixed4(light * _Alpha, 1);
            }
            ENDCG
        }
    }
}
