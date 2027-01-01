Shader "Hidden/XenoLight"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            ZWrite Off ZTest Always Cull Off
            Blend One One
            ColorMask RGB
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            TEXTURE2D(_XenoImage); SAMPLER(sampler_XenoImage);
            TEXTURE2D(_XenoStops); SAMPLER(sampler_XenoStops);
            float3 _Origin,_Axis,_Across,_Up;
            float4 _Size; // полуширина, полувысота, отступ от оси, вынос
            float _Opacity;
            half4 _Pulse,_Health,_Goal,_Charge,_Fill;

            // Узкий прямоугольник вокруг обоих пучков. Вне него не читаем
            // глубину и не пересекаем лучи камеры с проекцией.
            void IncludeCorner(float3 p,inout float2 lo,inout float2 hi)
            {
                float4 c=TransformWorldToHClip(p);
                if(c.w<=.001) { lo=-1; hi=1; return; }
                float2 xy=c.xy/c.w;
                lo=min(lo,xy);
                hi=max(hi,xy);
            }

            float4 Vert(uint id : SV_VertexID) : SV_POSITION
            {
                float2 lo=1,hi=-1;
                IncludeCorner(_Origin,lo,hi);
                [unroll] for(int i=0;i<4;i++)
                {
                    float3 v=_Origin+_Across*((i&1)?1:-1)*(_Size.x+_Size.z)
                        +_Up*((i&2)?1:-1)*_Size.y;
                    IncludeCorner(v+_Axis*(_Size.w-.24),lo,hi);
                    IncludeCorner(v+_Axis*(_Size.w+.24),lo,hi);
                }
                float2 corner=float2(id==1 || id>=4,id==2 || id==3 || id==5);
                return float4(clamp(lerp(lo,hi,corner),-1,1),0,1);
            }

            float3 Local(float3 v) { return float3(dot(v,_Across),dot(v,_Up),dot(v,_Axis)); }

            float PixelSize(float distanceToEye)
            {
                float depth=lerp(distanceToEye,1,unity_OrthoParams.w);
                return 2*depth/(_ScaledScreenParams.y*abs(UNITY_MATRIX_P._m11));
            }

            // st от 0 до 1 внутри левой или правой половины атласа.
            float2 Window(float2 xy,float side)
            {
                return .5+.5*(xy-float2(side*_Size.z,0))/_Size.xy;
            }

            float Stop(float2 st,float side)
            {
                float2 uv=float2((st.x+step(0,side))*.5,st.y);
                float4 plane=SAMPLE_TEXTURE2D_LOD(_XenoStops,sampler_XenoStops,uv,0);
                if(dot(plane.xyz,plane.xyz)<.1) return plane.w*2;
                float2 xy=(st*2-1)*_Size.xy+float2(side*_Size.z,0);
                float3 d=_Axis*_Size.w+_Across*xy.x+_Up*xy.y;
                float divisor=dot(plane.xyz,d);
                return divisor<-.00001 ? plane.w/divisor : 0;
            }

            half3 Image(float2 st,float side,float mip)
            {
                float2 uv=float2((st.x+step(0,side))*.5,st.y);
                half3 ink=SAMPLE_TEXTURE2D_LOD(_XenoImage,sampler_XenoImage,uv,mip).rgb;
                half3 tint=side<0 ? (st.y<.5?_Health.rgb:_Pulse.rgb) : (st.y<.5?_Charge.rgb:_Goal.rgb);
                return ink+tint*.017;
            }

            // Отсечение луча камеры плоскостью a+b*t >= 0.
            void ClipRay(float a,float b,inout float lo,inout float hi)
            {
                if(abs(b)<1e-6) { if(a<0) hi=-1; return; }
                float t=-a/b;
                if(b>0) lo=max(lo,t); else hi=min(hi,t);
            }

            half3 Shaft(float3 eye,float3 ray,float distanceToScene,float side)
            {
                float lo=0,hi=distanceToScene;
                float2 x=(_Size.z+float2(-_Size.x,_Size.x))/_Size.w;
                float y=_Size.y/_Size.w;
                ClipRay(eye.z-.025,ray.z,lo,hi);
                ClipRay(_Size.w-eye.z,-ray.z,lo,hi);
                ClipRay(side*eye.x-x.x*eye.z,side*ray.x-x.x*ray.z,lo,hi);
                ClipRay(x.y*eye.z-side*eye.x,x.y*ray.z-side*ray.x,lo,hi);
                ClipRay(y*eye.z-eye.y,y*ray.z-ray.y,lo,hi);
                ClipRay(y*eye.z+eye.y,y*ray.z+ray.y,lo,hi);
                if(hi<=lo) return 0;
                half3 light=0;
                [unroll] for(int i=0;i<3;i++)
                {
                    float3 p=eye+ray*lerp(lo,hi,(i+.5)/3);
                    float t=p.z/_Size.w;
                    float2 st=Window(p.xy/t,side);
                    if(t<Stop(st,side))
                        light+=Image(st,side,5)*(1-.66*t);
                }
                return light*(min(hi-lo,2)*.082/3);
            }

            half4 Frag(float4 pos : SV_POSITION) : SV_Target
            {
                float2 uv=GetNormalizedScreenSpaceUV(pos);
                float raw=SampleSceneDepth(uv);
                #if !UNITY_REVERSED_Z
                    raw=lerp(UNITY_NEAR_CLIP_VALUE,1,raw);
                #endif
                float3 world=ComputeWorldSpacePosition(uv,raw,UNITY_MATRIX_I_VP);
                float3 p=Local(world-_Origin);
                float3 eye=Local(_WorldSpaceCameraPos-_Origin);
                if(unity_OrthoParams.w>0)
                {
                    float3 back=Local(UNITY_MATRIX_V[2].xyz);
                    eye=p+back*dot(eye-p,back);
                }
                float3 delta=p-eye;
                float len=max(.001,length(delta));
                float3 ray=delta/len;
                float side=p.x<0?-1:1;
                float z=p.z/_Size.w;
                half3 light=0;
                // Картинка ложится на реальную поверхность из буфера глубины.
                // В проёме центр, края и соседняя панель проходят независимо.
                if(z>.004 && z<=1)
                {
                    float2 st=Window(p.xy/z,side);
                    if(all(st>0) && all(st<1) && z<=Stop(st,side)+.025/_Size.w)
                    {
                        float mip=log2(max(1,320*PixelSize(len)/(_Size.x*z)));
                        light+=Image(st,side,min(mip,4))*1.12;
                    }
                }

                // На свободных участках остаётся голограмма на дальней плоскости.
                float face=smoothstep(.03,.24,abs(dot(UNITY_MATRIX_V[2].xyz,_Axis)));
                if(face>0 && abs(ray.z)>.00001)
                {
                    float t=(_Size.w-eye.z)/ray.z;
                    float2 xy=eye.xy+t*ray.xy;
                    side=xy.x<0?-1:1;
                    float2 st=Window(xy,side);
                    if(t>0 && t<len && all(st>0) && all(st<1) && Stop(st,side)>1)
                    {
                        float mip=log2(max(1,320*PixelSize(t)/_Size.x));
                        light+=Image(st,side,min(mip,3))*face;
                    }
                }

                // Сверху видны только тонкие светящиеся торцы двух экранов.
                if(face<1 && abs(ray.y)>.00001)
                {
                    [unroll] for(int j=0;j<2;j++)
                    {
                        float t=((j==0?.055:-.055)-eye.y)/ray.y;
                        float2 xz=eye.xz+ray.xz*t;
                        float d=abs(xz.y-_Size.w);
                        side=xz.x<0?-1:1;
                        float2 st=Window(float2(xz.x,(j==0?.5:-.5)*_Size.y),side);
                        if(t>0 && t<len && d<.24 && st.x>0 && st.x<1 && Stop(st,side)>1)
                        {
                            half3 tint=side<0 ? (j==0?_Pulse.rgb:_Health.rgb) : (j==0?_Goal.rgb:_Charge.rgb);
                            float amount=side<0 ? (j==0?_Fill.x:_Fill.y) : (j==0?1:(st.x<.5?_Fill.z:_Fill.w));
                            float brightness=side<0 ? step(st.x,amount) : amount;
                            if(side>0 && j==1 && abs(st.x-.5)<.027) brightness=0;
                            float pixel=max(.004,PixelSize(t));
                            float core=saturate(.5+(.015-d)/pixel);
                            light+=tint*((1-face)*(.11+.89*brightness)*(core+.14*exp2(-170*d*d)));
                        }
                    }
                }
                light+=Shaft(eye,ray,len,-1)+Shaft(eye,ray,len,1);
                return half4(light*_Opacity,0);
            }
            ENDHLSL
        }
    }
}
