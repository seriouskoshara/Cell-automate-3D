Shader "Hidden/M2/MaterialStudy"
{
    SubShader
    {
        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct Pixel {
                float4 pos : SV_POSITION;
                float3 n : TEXCOORD0;
                float3 rest : TEXCOORD1;
                float2 tag : TEXCOORD2;
                float4 tint : COLOR;
            };
            Pixel vert(appdata_full v)
            {
                Pixel o;
                o.pos=UnityObjectToClipPos(v.vertex);
                o.n=mul((float3x3)UNITY_MATRIX_IT_MV,v.normal);
                o.rest=v.texcoord1.xyz;
                o.tag=v.texcoord.xy;
                o.tint=v.color;
                return o;
            }

            // Wrap the tartan around the rib cage and each sleeve. The period
            // is an integer fraction of a turn, so the back seam matches.
            float3 plaid(float3 p,float part)
            {
                bool torso=part==14;
                float x=torso?p.x:p.x-sign(p.x)*lerp(30,25,saturate((p.y-119)/28));
                float angle=atan2(x,p.z*(torso?1.22:.91));
                float2 uv=float2(angle*(torso?12:5)/6.2831853,(p.y+1)/12);
                uv+=float2(.026*sin(p.y*.33),.033*sin(5*angle+p.y*.23));
                float2 dist=abs(frac(uv+.5)-.5);
                float2 band=1-smoothstep(.15,.185,dist);
                float2 thread=1-smoothstep(.015,.043,dist);
                float3 cloth=lerp(float3(.64,.217,.138),float3(.188,.068,.071),
                    (band.x+band.y)*.45);
                return lerp(cloth,float3(.91,.64,.41),.74*max(thread.x,thread.y));
            }

            half4 frag(Pixel i) : SV_Target
            {
                float3 n=normalize(i.n),p=i.rest;
                float kind=round(i.tag.x),part=round(i.tag.y);
                float3 albedo=i.tint.rgb;
                float ao=i.tint.a;
                float gloss=.065,power=20,wrap=.06;
                float3 tint=float3(1,.95,.89);
                // Fibre direction follows the dorsal thigh and shin even
                // when the entire creature is upside down.
                bool dorsal=part>=32 && fmod(part,8)<2;
                float3 axis=dorsal?p.xzy:p;
                float u=axis.x*.79+axis.z*.63+.41*sin(axis.y*.24+axis.x*.35);
                float fibre=sin(5.1*u+.27*axis.y)+.4*sin(9.4*u-.3*axis.y);
                // Young muscle wraps the four dorsal sockets of this M2.
                if(part>=32 && fmod(part,8)==0)
                {
                    float2 hip=float2(fmod(part,16)==0?-13:13,part<48?103.5:143);
                    float2 radial=p.xy-hip;
                    float angle=atan2(radial.y,radial.x);
                    float strand=angle+.045*sin(angle*5+p.z*.22)+.014*p.z;
                    fibre=.57*sin(strand*35)+.32*sin(strand*51)+.38*sin(strand*11+p.z*.38);
                    float edge=saturate((36+p.z+fibre*2)*.07);
                    albedo*=lerp(float3(1,1,1),float3(.88,.52,.57),edge*edge);
                }
                if(kind==0) // skin
                {
                    wrap=.28;
                    gloss=.11;
                    power=26;
                    albedo=albedo*float3(1.01,.98,.95);
                    if(dorsal)albedo*=1+.013*fibre;
                    tint=float3(1,.79,.69);
                }
                else if(kind==1 || kind==2) // exposed tissue, tendon
                {
                    albedo*=float3(1.04,1.02,1.01)*(.98+.19*fibre);
                    wrap=.16;
                    power=47;
                    gloss=.26+.14*fibre;
                    tint=float3(1,.77,.71);
                }
                else if(kind==3) // bone
                {
                    gloss=.19;
                    power=35;
                }
                else if(kind==4) // hair
                {
                    albedo*=1+.11*fibre;
                    gloss=.075;
                }
                else if(kind==5 || kind==6) // tartan, wool and trousers
                {
                    if(kind==5)albedo=plaid(p,part);
                    float weave=sin(dot(p,float3(6,7,5)))*sin(dot(p,float3(5,-6,7)));
                    albedo*=1+.046*weave;
                    gloss=.032;
                    power=7;
                }
                else if(kind==7) // leather
                {
                    gloss=.207;
                    power=29;
                }

                float3 key=normalize(float3(-.6,.9,.72));
                float diffuse=saturate((dot(n,key)+wrap)/(1+wrap));
                float spec=pow(saturate(dot(n,normalize(key+float3(0,0,1)))),power);
                float rim=saturate(dot(n,normalize(float3(.94,.48,-.4))));
                float3 light=float3(.35,.394,.51)+float3(.92,.82,.71)*diffuse;
                float3 rgb=albedo*light+gloss*spec*tint;
                rgb+=rim*rim*float3(.34,.48,.56)*(.35+albedo);
                rgb*=ao;
                #ifndef UNITY_COLORSPACE_GAMMA
                rgb=GammaToLinearSpace(rgb);
                #endif
                return half4(rgb,1);
            }
            ENDCG
        }
    }
}
