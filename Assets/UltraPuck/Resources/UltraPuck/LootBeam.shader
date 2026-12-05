// Ultra Puck: a loot beam ("aura": "beam" on a card, Choose): a column of light rising out of the card into the sky,
// like a rare drop. A bright core with a soft halo, wider at the foot, streaks running up it, its colour drifting
// between two colours, and little sparkles riding up. Drawn behind the card (the card hides its foot) and added to
// what's behind (light), so it never darkens anything.
//   _Size     this quad's width and height (card units); its foot is the bottom edge, centred
//   _Colour / _Colour2   the two colours it drifts between
//   _Alpha    strength (0 = off); _Reach how much of the height it fills (1 = all, less in grids); _Seed so beams differ
Shader "UltraPuck/LootBeam"
{
    Properties
    {
        _Size ("Quad width, height", Vector) = (3.6, 14, 0, 0)
        _Colour ("Colour", Color) = (1, 0.37, 0.64, 1)
        _Colour2 ("Second colour", Color) = (0.55, 0.45, 1, 1)
        _Alpha ("Strength", Float) = 1
        _Reach ("Reach (part of the height)", Float) = 1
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

            float4 _Size, _Colour, _Colour2;
            float _Alpha, _Reach, _Seed;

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

            fixed4 frag (v2f i) : SV_Target
            {
                float t = _Time.y;
                float x = (i.uv.x - 0.5) * _Size.x;
                float y = i.uv.y * _Size.y;
                float reach = max(0.01, _Size.y * _Reach);
                float up = y / reach;
                if (up >= 1.0) return fixed4(0, 0, 0, 0);
                // fades as it rises, and a gentle fade in at the very foot (under the card anyway)
                float fade = pow(1.0 - up, 1.4) * saturate(y / 0.4);
                // wider at the foot, a little sway
                float widen = 1.0 + 0.6 * saturate(1.0 - y / 3.0);
                x -= 0.06 * sin(y * 0.9 - t * 1.7 + _Seed);
                float core = exp(-pow(x / (0.11 * widen), 2.0)) * (0.85 + 0.15 * sin(t * 13.0 + y * 1.3));
                float halo = exp(-pow(x / (0.5 * widen), 2.0));
                // streaks running up
                float s = 0.5 + 0.5 * sin(y * 2.3 - t * 7.0 + sin(x * 7.0 + _Seed) * 1.5);
                float streak = pow(s, 7.0) * exp(-pow(x / (0.32 * widen), 2.0));
                // the colour drifts between the two along the beam and over time
                float3 col = lerp(_Colour.rgb, _Colour2.rgb, 0.5 + 0.5 * sin(y * 0.45 - t * 1.6 + _Seed));
                float3 light = lerp(col, float3(1, 1, 1), 0.65) * core * 1.1 + col * (halo * 0.38 + streak * 0.55);
                light *= fade;
                // sparkles riding up the beam
                float3 sparks = 0;
                for (int k = 0; k < 9; k++)
                {
                    float h1 = hash(k + 1.0), h2 = hash(k + 31.0), h3 = hash(k + 57.0);
                    float rise = frac(t * (0.07 + 0.08 * h2) + h3);
                    float2 p = float2((h1 - 0.5) * 1.3 * (1.0 - rise * 0.5), rise * reach * 0.95);
                    float2 d = float2(x, y) - p;
                    float r2 = dot(d, d);
                    // a soft dot with a little four-pointed glint
                    float glint = exp(-r2 / 0.0035) + 0.5 * exp(-abs(d.x) / 0.012 - abs(d.y) / 0.11) + 0.5 * exp(-abs(d.y) / 0.012 - abs(d.x) / 0.11);
                    float twinkle = 0.6 + 0.4 * sin(t * (6.0 + 5.0 * h1) + k);
                    sparks += lerp(col, float3(1, 1, 1), 0.5) * glint * twinkle * sin(rise * 3.14159);
                }
                float3 rgb = (light + sparks * 0.9) * _Alpha;
                return fixed4(rgb, 1);
            }
            ENDCG
        }
    }
}
