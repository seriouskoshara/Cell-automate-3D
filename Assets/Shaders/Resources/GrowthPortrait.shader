Shader "Hidden/GrowthPortrait"
{
    Properties { [HideInInspector] _Cull("Cull", Float) = 2 }
    SubShader
    {
        Pass
        {
            Cull [_Cull]
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #include "UnityCG.cginc"
            #include "../ResidentFabric.hlsl"
            float4x4 _ShellPose[512];
            float4 _Eyes, _Expression; // outer edge, height, depth, half-height; fear, pain, jaw, lip
            float4 _Site, _Outward;   // rest-space incision and radius, normal and part
            float4 _Trauma;           // opening, recoil, internal, first new part
            float _Growth, _VisibleOrgan, _CoveredMouth;
            float4 _Division; // screen side, spread, torso centre and half height
            float _Strain, _Release;

            struct Pixel {
                float4 pos:SV_POSITION;
                float3 rgb:COLOR;
                float3 n:TEXCOORD0;
                float3 rest:TEXCOORD1;
                float2 tag:TEXCOORD2;
                float4 screen:TEXCOORD3;
            };

            // Local axes let the two wound margins follow a rotating limb.
            float3 Incision(float3 p)
            {
                float3 n=_Outward.xyz;
                float3 u=normalize(cross(n,abs(n.y)>.9?float3(0,0,1):float3(0,1,0)));
                float3 d=(p-_Site.xyz)/_Site.w;
                float2 q=float2(dot(d,u),dot(d,cross(u,n)));
                q.x+=q.y*.29+.046*sin(q.y*13)+.022*sin(q.y*29);
                return float3(q,dot(d,n));
            }

            Pixel vert(appdata_full v)
            {
                Pixel o;
                o.rest=abs(v.texcoord1.w)>=256?v.texcoord1.xyz:v.vertex.xyz;
                o.tag=v.texcoord.xy;
                o.rgb=v.color.rgb;
                float3 p=o.rest;
                if(o.tag.y==5 && _Eyes.w>0 && p.z>0)
                {
                    float front=smoothstep(_Eyes.z-.73,_Eyes.z-.12,p.z);
                    float eyeY=p.y-_Eyes.y;
                    float cheek=1-smoothstep(_Eyes.x,_Eyes.x+.22,abs(p.x));
                    float lid=1-smoothstep(_Eyes.w,.135+_Eyes.w,abs(eyeY));
                    float brow=smoothstep(.04,.12,eyeY)*(1-smoothstep(.21,.32,eyeY));
                    float inner=1-saturate(abs(p.x)/_Eyes.x);
                    float widen=min(1.48,.046/_Eyes.w);
                    v.vertex.y+=front*cheek*(eyeY*lid*(_Expression.x*widen-_Expression.y*.89)
                        +brow*(_Expression.x*(.052+.073*inner)+_Expression.y*(.018-.116*inner)));
                    float jaw=1-smoothstep(_Expression.w-.075,_Expression.w+.045,p.y);
                    jaw*=smoothstep(_Expression.w-.58,_Expression.w-.29,p.y)*(1-.47*_CoveredMouth);
                    v.vertex.y-=jaw*front*_Expression.z*.215;
                    v.vertex.z-=jaw*front*_Expression.z*.055;
                }
                if(_Trauma.x>0 && o.tag.y==_Outward.w && _Trauma.z<.5)
                {
                    float3 q=Incision(p);
                    float rim=(1-smoothstep(.58,1.08,length(q.xy*float2(1.65,1))))*
                        (1-smoothstep(.32,.97,abs(q.z)));
                    float split=smoothstep(.006,.185,abs(q.x));
                    float3 axis=normalize(cross(_Outward.xyz,abs(_Outward.y)>.9?float3(0,0,1):float3(0,1,0)));
                    v.vertex.xyz+=_Trauma.x*rim*_Site.w*(axis*clamp(q.x*12,-1,1)*.14+
                        _Outward.xyz*lerp(-.22,.19,split));
                }
                if(v.texcoord.w>0 && abs(v.texcoord1.w)>=256)
                {
                    float4x4 delta=mul(unity_WorldToObject,_ShellPose[(uint)v.texcoord.z]);
                    v.vertex=lerp(v.vertex,mul(delta,v.vertex),v.texcoord.w);
                    v.normal=lerp(v.normal,mul((float3x3)delta,v.normal),v.texcoord.w);
                }
                if(_Division.x!=0)
                {
                    // The inherited side keeps its shape. The new half unfolds
                    // from the midline, shoulders first, with a delayed waist.
                    float side=_Division.x;
                    float level=(p.y-_Division.z)/_Division.w;
                    float middle=1-smoothstep(.04,.64,abs(level+.05));
                    float grow=smoothstep(.005+.095*middle,.59+.38*middle,_Division.y);
                    float4 world=mul(unity_ObjectToWorld,v.vertex);
                    float inner=saturate(.5+p.x*side*6);
                    world.x+=side*inner*(1-grow)*abs(p.x);
                    // Keep a narrow bridge between the two torsos until recoil.
                    float tether=(1-_Release)*middle*smoothstep(.06,.68,_Division.y);
                    float innerEdge=smoothstep(-.55,.65,p.x*side);
                    world.x=lerp(world.x,side*.002,tether*innerEdge);
                    o.pos=mul(UNITY_MATRIX_VP,world);
                }
                else o.pos=UnityObjectToClipPos(v.vertex);
                o.screen=ComputeScreenPos(o.pos);
                o.n=normalize(mul((float3x3)UNITY_MATRIX_IT_MV,v.normal));
                return o;
            }

            half4 frag(Pixel i, float facing:VFACE):SV_Target
            {
                float gloss,power,wrap;
                float3 c=ResidentAlbedo(i.rgb,i.rest*16,i.tag,gloss,power,wrap);
                float3 n=normalize(i.n);
                float3 p=i.rest;
                if(i.tag.y==5 && _Eyes.w>0 && p.z>_Eyes.z-.24)
                {
                    // The shirt flag adds .25 to every material tag. Keep the
                    // moving beard and moustache opaque in front of the lips.
                    float m=round(i.tag.x);
                    if(m>=1 && m<=8 && _CoveredMouth<.5)
                    {
                        float x=abs(p.x), open=_Expression.z;
                        float2 lip=float2(x/(.19+.106*open),
                            (p.y-_Expression.w+.028+.036*open+.04*open*x*x*14)/(.025+.044*open));
                        float d=length(lip);
                        float3 mouth=lerp(float3(.048,.008,.015),float3(.44,.082,.08),smoothstep(.74,1.05,d));
                        float teeth=smoothstep(.43,.58,lip.y)*(1-smoothstep(.75,.91,lip.y));
                        mouth=lerp(mouth,float3(.84,.72,.56),teeth*(.86+.14*cos(x*88)));
                        c=lerp(c,mouth,(1-smoothstep(1,1.16,d))*saturate(open*6));
                    }
                    else if(m>=9 && m<=11 && abs(p.y-_Eyes.y)<=_Eyes.w+.01)
                    {
                        c=lerp(c,float3(.12,.044,.034),_Expression.y);
                        gloss=m==9?.09:.27;power=53;
                    }
                }
                float wet=0;
                if(_Strain>0 || _Division.x!=0)
                {
                    float y=(p.y-_Division.z)/max(.01,_Division.w);
                    float seam=abs(p.x+.034*sin(19*y)+.018*sin(41*y));
                    float ridge=(1-smoothstep(.015,.14,seam))*_Strain;
                    float raw=smoothstep(-.04,.12,p.x*_Division.x)*_Strain;
                    float fibre=.78+.22*sin(42*p.y+7*sin(6*p.x)+sin(p.z*17));
                    c=lerp(c,float3(.72,.084,.046)*fibre,saturate(ridge+.65*raw));
                    gloss+=.34*(raw+ridge);
                }
                bool oldTissue=i.tag.y<_Trauma.w && i.tag.y!=_VisibleOrgan;
                if(_Trauma.x>0 && (i.tag.y==_Outward.w || (_Trauma.z>.5 && oldTissue && i.tag.y>=17)))
                {
                    float3 q=Incision(p);
                    float spread=_Trauma.x;
                    float depth=_Trauma.z>.5?step(-.45,q.z):1-smoothstep(.45,1.1,abs(q.z));
                    float width=lerp(.24,.91,_Trauma.z)*spread;
                    float d=length(float2(q.x/max(.001,width),q.y/(.24+.74*spread)));
                    float striae=.5+.5*sin(q.y*68+q.x*29+2.4*sin(q.y*21));
                    d+=.105*striae;
                    if(_Trauma.z>.5 && depth>.5)clip(d-.86);
                    // Inside a lateral cut, the far lining can be front-facing.
                    // Keep the outside shirt pattern out of the cavity.
                    if(_Trauma.z>.5 && depth<.5 && d<.94)
                    {
                        c=float3(.155,.022,.031)*(.86+.24*striae);
                        gloss=.08;
                    }
                    wet=depth*(1-smoothstep(.88,1.48,d))*saturate(spread*6);
                    float3 meat=lerp(float3(.095,.003,.012),float3(.82,.09,.062),smoothstep(.4,.96,d));
                    meat*=.66+.44*striae;
                    c=lerp(c,meat,wet);
                    gloss+=wet*.37;
                }
                if(!oldTissue)
                {
                    c=lerp(c,c*float3(1.26,.58,.54),.65*_Growth);
                    gloss+=.16*_Growth;
                }
                float3 key=normalize(float3(-.64,.98,.51));
                float diffuse=saturate((dot(n,key)+wrap)/(1+wrap));
                float spec=pow(saturate(dot(n,normalize(key+float3(0,0,1)))),power);
                float rim=pow(saturate(dot(n,normalize(float3(.92,.44,-.34)))),2.5);
                float3 rgb=c*(float3(.245,.263,.315)+float3(.9,1.01,1.08)*diffuse);
                rgb+=gloss*spec*float3(1,.93,.87)+rim*float3(.67,.14,.085)*(.34+c);
                if(_Trauma.z>.5 && !oldTissue)rgb+=float3(.24,.018,.014)*_Trauma.x;
                // Only an open cross-section exposes the reverse side of the host.
                if(facing<0)
                {
                    float fibres=sin(42*p.y+5*sin(7*p.x)+sin(p.z*17));
                    rgb=float3(.155,.022,.031)*(.86+.18*fibres+.46*abs(n.z));
                }
                rgb+=float3(.34,.028,.009)*(wet*.5+_Trauma.y*(.15+rim));
                float2 uv=i.screen.xy/i.screen.w-.5;
                rgb*=1-.56*smoothstep(.23,.66,length(uv));
                rgb+=(CoatNoise(floor(i.pos.xy))-.5)*.032;
                #ifndef UNITY_COLORSPACE_GAMMA
                rgb=GammaToLinearSpace(rgb);
                #endif
                return half4(rgb,1);
            }
            ENDCG
        }
    }
}
