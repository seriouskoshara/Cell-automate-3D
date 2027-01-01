Shader "Hidden/VillageSky"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        ZWrite Off ZTest LEqual Cull Off
        Blend Off
        ColorMask RGB

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
        #include "../CellAmbient.hlsl"
        float4 _SkyTime; // доля ночи, свет луны, рассеянный свет, ветер
        float4 _CellMoonAxis;
        float4 _TreeFocus; // центр XZ и радиус подробных крон, готовность всей карты

        float4 _VillageGrid; // клетки на единицу, уровень земли, план деревни, предел рельефа
        float4 _VillagePalette[64];

        // Только пустые пиксели игровой камеры. Небо и дальняя геометрия
        // не перекрывают ближние воксели на границе проекций.
        void BackgroundOnly(float4 pos)
        {
            float raw=SampleSceneDepth(GetNormalizedScreenSpaceUV(pos));
            clip(1e-7-abs(raw-UNITY_RAW_FAR_CLIP_VALUE));
        }

        float4 DistantPosition(float3 world)
        {
            float4 pos=TransformWorldToHClip(world);
            // Единый Z для пейзажа, фигур и оболочек за дальней плоскостью.
            float n=max(.01,_ProjectionParams.z-.06);
            float f=max(n+1,_VillageGrid.w);
            float z=f*(pos.w-n)/(f-n);
            pos.z=UNITY_NEAR_CLIP_VALUE*pos.w+
                (UNITY_RAW_FAR_CLIP_VALUE-UNITY_NEAR_CLIP_VALUE)*z;
            return pos;
        }

        // Своя смена цветов суток есть только у самого неба.
        half3 AtmosphereLight(half3 day,half3 night)
        {
            float level=min(1.7,_SkyTime.z*3.333)*(.28+.72*saturate(_SkyTime.y*3.125));
            return lerp(day,night*level,_SkyTime.x);
        }
        half3 DistantLight(half3 albedo,half diffuse=1,half up=1)
        {
            return CellAmbient(albedo*(diffuse*CellExposure()),albedo,up,1);
        }
        float Hash(float2 p)
        {
            float3 q=frac(p.xyx*float3(.1031,.103,.0973));
            q+=dot(q,q.yzx+33.33);
            return frac((q.x+q.y)*q.z);
        }
        float Noise(float2 p)
        {
            float2 b=floor(p),t=frac(p);
            t=t*t*(3-2*t);
            return lerp(lerp(Hash(b),Hash(b+float2(1,0)),t.x),
                        lerp(Hash(b+float2(0,1)),Hash(b+1),t.x),t.y);
        }
        half3 Turf()
        {
            return half3(.012,.024,.016);
        }
        half3 Ground(float2 world,float dist,half wet=0,half field=0,half slope=1)
        {
            if(dist>=_VillageGrid.w)return Turf();
            float2 cell=floor(world*_VillageGrid.x);
            float grain=Hash(cell);
            float clumps=Noise(cell*.063);
            float meadow=Noise(floor(cell*.25)*.067);
            float patch=smoothstep(.22,.80,.55*meadow+.45*clumps);
            half3 grass=Turf();
            grass*=lerp(half3(.46,.51,.56),half3(1.95,1.54,1.22),patch);
            grass*=slope*(.87+.26*grain);
            grass*=lerp(1,half3(2.6,1.9,.85),smoothstep(.26,.72,field));
            half3 water=half3(.044,.109,.13);
            grass=lerp(grass,water*(.74+.55*grain),smoothstep(.38,.57,wet));
            return grass;
        }
        ENDHLSL

        Pass
        {
            Name "Sky"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag

            struct V { float4 pos:SV_POSITION; float3 ray:TEXCOORD0; };
            V Vert(uint id:SV_VertexID)
            {
                V o;
                o.pos=GetFullScreenTriangleVertexPosition(id);
                float3 dir=mul(UNITY_MATRIX_I_P,o.pos).xyz;
                o.ray=mul((float3x3)UNITY_MATRIX_I_V,dir);
                o.pos.z=UNITY_RAW_FAR_CLIP_VALUE;
                return o;
            }

            half3 Atmosphere(float3 d,half3 horizon)
            {
                float night=_SkyTime.x;
                float3 axis=_CellMoonAxis.xyz;
                float glow=saturate(_SkyTime.y*3.125);
                half3 zenith=AtmosphereLight(half3(.086,.26,.56),half3(.002,.006,.026));

                float altitude=saturate(d.y);
                half3 sky=lerp(horizon,zenith,1-exp2(-altitude*5));
                float twilight=4*night*(1-night);
                sky+=half3(.36,.11,.025)*twilight*exp2(-altitude*12);
                // Неподвижные звёзды в стереографической проекции, без шва на севере.
                float2 stars=d.xz*(195/(1+altitude));
                float star=Hash(floor(stars));
                float2 st=frac(stars)-.5;
                sky+=night*max(0,(star-.987)*26)*saturate(1-dot(st,st)*55)*smoothstep(.04,.31,altitude);

                float r2=dot(d-axis,d-axis);
                float halo=exp2(-r2*72);
                sky+=glow*night*half3(.10,.15,.25)*(halo*.68+exp2(-r2*12)*.32);
                if(r2<.0016)
                {
                    float2 uv=float2(dot(d,cross(float3(0,1,0),axis)),d.y-axis.y)*32;
                    float relief=.61*Noise(uv*2.7+14)+.27*Noise(uv*7)+.12*Noise(uv*19);
                    float rock=.45+.53*smoothstep(.22,.62,relief)-.09*dot(uv,uv);
                    float disk=1-smoothstep(.00088,.00102,r2);
                    sky=lerp(sky,half3(.94,.97,1)*rock,glow*night*disk);
                }
                // Пологая облачность движется над наблюдателем, не за камерой.
                float2 p=d.xz/(altitude+.13)*1.3+float2(_SkyTime.w*.005,1.3);
                float vapor=.58*Noise(p)+.28*Noise(p*2.7)+.14*Noise(p*7.1);
                float cloud=smoothstep(.49,.74,vapor)*smoothstep(.01,.14,altitude);
                half3 mist=AtmosphereLight(half3(.88,.9,.95),half3(.026,.043,.088));
                mist+=half3(.08,.12,.17)*halo*glow*night;
                return lerp(sky,mist,cloud*.81);
            }

            half4 Frag(V i):SV_Target
            {
                BackgroundOnly(i.pos);
                float3 d=normalize(i.ray);
                half3 horizon=AtmosphereLight(half3(.40,.63,.88),half3(.024,.052,.13));
                float2 bearing=d.xz*rsqrt(max(1e-6,dot(d.xz,d.xz)));
                float height=d.y/max(.001,length(d.xz));
                half3 result;
                if(height<0)
                {
                    float t=max(.01,_WorldSpaceCameraPos.y-_VillageGrid.y)/max(.00001,-height);
                    result=DistantLight(_VillageGrid.z>.5 ? Ground(_WorldSpaceCameraPos.xz+bearing*t,t) : Turf());
                }
                else result=Atmosphere(d,horizon);
                return half4(result,1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "Distant village"
            Cull Off ZWrite On
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            struct V { float4 pos:SV_POSITION; float3 world:TEXCOORD0; float4 data:TEXCOORD1; float3 leaf:TEXCOORD2; };
            V Vert(float3 world:POSITION,float4 data:TEXCOORD0)
            {
                V o;
                float2 d=world.xz-_WorldSpaceCameraPos.xz;
                bool skip=data.z==10 && _TreeFocus.w>.5;
                if(data.z==14)
                {
                    // Две неподвижные плоскости заменяются объёмным деревом
                    // по координатам одного и того же корня в плане.
                    float2 halfWidth=float2(max(0,data.y),max(0,-data.y));
                    float2 root=world.xz-halfWidth*(2*data.x-1)-.5/_VillageGrid.x;
                    float2 delta=root-_TreeFocus.xy;
                    skip=dot(delta,delta)<=_TreeFocus.z*_TreeFocus.z;
                }
                else world.xz+=float2(-d.y,d.x)*rsqrt(max(1e-5,dot(d,d)))*data.y;
                o.pos=DistantPosition(world);
                o.world=world;
                o.data=data;
                uint corner=(uint)data.w;
                o.leaf=float3((corner^(corner>>1))&1u,(corner>>2)&1u,(corner>>1)&1u)*2-1;
                if(skip)o.pos=float4(0,0,0,-1);
                return o;
            }
            half4 Frag(V i):SV_Target
            {
                BackgroundOnly(i.pos);
                float3 eye=_WorldSpaceCameraPos-i.world;
                float dist=length(eye);
                // Пока собирается карта, всё ограничено временным рельефом.
                if(_TreeFocus.w<.5)clip(_VillageGrid.w*_VillageGrid.w-dot(eye.xz,eye.xz));
                float3 cell=i.world*_VillageGrid.x;
                float tone=i.data.x;
                int kind=(int)round(i.data.z);
                if(kind==17)
                {
                    float panel=Hash(floor(cell.xz*.03125));
                    half3 shield=half3(.045,.054,.062)*(.78+.18*panel+.25*saturate(cell.y/105));
                    return half4(DistantLight(shield,1,0),1);
                }
                if(kind==13 || kind==14)
                {
                    // Дальний лес. Ступени в мировых клетках, разреженные
                    // края, ярусы у хвойных и округлая листва у садовых.
                    bool fir=i.data.w>1.5;
                    float h=i.data.w-(fir ? 2 : 0);
                    float u=abs(2*tone-1);
                    float3 p=floor(cell+.01);
                    float needle=Hash(p.xz+p.y*float2(5,11));
                    float tuft=Hash(floor(p.xz*.25)+floor(p.y*.25)*float2(7,3));
                    float width=fir ? min(1,pow(saturate(1-h),.78)*1.37+.03)*(.55+.45*frac(p.y*.2))
                        : sqrt(saturate(1-pow(abs(h-.69)*3.2,2)));
                    width*=.54+.35*tuft+.25*needle;
                    bool leaves=h>(fir?.27:.38) && width>u;
                    if(!leaves)clip(min(.088-u,.87-h));
                    half3 barkOrLeaf=leaves ? half3(.018,.040,.008) : half3(.022,.012,.008);
                    return half4(DistantLight(barkOrLeaf*(.48+.42*tuft+.34*needle+.25*h),1,h),1);
                }
                if(kind==12 || kind==16)
                {
                    // Дискретная высота и сухие кончики в клетках той же
                    // величины, что у травы перед дальней плоскостью.
                    float2 at=floor(cell.xz+.01);
                    float tuft=Noise(at*.12);
                    float stem=Hash(at);
                    float h=floor((.5+tuft*4.6)*(.4+stem*.95));
                    if(tone>.5)h=1+step(.73,tuft);
                    clip(h-i.data.w);
                    half3 blade=Turf()*(.63+1.08*tuft+.41*stem)*(.49+.23*floor(i.data.w));
                    if(stem>.9)blade*=half3(2.4,1.66,.8);
                    return half4(DistantLight(blade),1);
                }
                float pixel=max(fwidth(cell.x),max(fwidth(cell.y),fwidth(cell.z)));
                half detail=1-smoothstep(.34,1.38,pixel);
                float3 normal=normalize(cross(ddy(i.world),ddx(i.world)));
                normal*=dot(normal,eye)<0 ? -1 : 1;
                float along=abs(normal.z)>abs(normal.x)?cell.x:cell.z;
                if(kind==10 || kind==15)
                {
                    half slope=clamp(1+dot(normal.xz,float2(.83,-.65)),.68,1.34);
                    return half4(DistantLight(Ground(i.world.xz,dist,tone,i.data.w,slope),1,normal.y),1);
                }
                if(tone<0)
                {
                    half3 grass=Ground(i.world.xz,dist);
                    float side=abs(tone+1.1);
                    float grain=Hash(floor(cell.xz));
                    float rut=1-smoothstep(.095,.23,abs(side-i.data.z)+.04*(grain-.5));
                    half3 earth=half3(.043,.024,.016);
                    float path=(.09+.91*rut)*(1-smoothstep(.73,1,side));
                    if(i.data.w>.5)
                    {
                        earth=half3(.021,.024,.026);
                        path=1-smoothstep(.9,1,side);
                    }
                    return half4(DistantLight(lerp(grass,earth*(.66+grain*.64),path)),1);
                }

                int finish=clamp((int)round(i.data.w),0,63);
                if(kind==9 && Noise(floor(float2(along,cell.y))*float2(.13,.21))<.7)
                    finish=finish==7?8:finish==8?6:5; // известь, кирпич, дерево
                float4 paint=_VillagePalette[finish];
                half3 pigment=i.data.w>.5 ? paint.rgb : half3(.39,.34,.29);
                if(kind==4)pigment=half3(.12,.18,.21);
                if(kind==6)pigment=lerp(half3(.15,.23,.095),half3(.39,.50,.21),saturate(tone*1.6));
                if(kind==8)pigment=half3(.09,.08,.08);
                if(kind==11)
                {
                    uint rgb=(uint)round(i.data.w);
                    pigment=half3((rgb>>16)&255u,(rgb>>8)&255u,rgb&255u)*(1.0/255.0);
                }
                #ifndef UNITY_COLORSPACE_GAMMA
                    pigment=SRGBToLinear(pigment);
                #endif
                float2 tile=float2(along,cell.y);
                if(kind==2)tile=cell.xz;
                float noise=Hash(floor(tile));
                float tex=1+detail*(noise-.5)*.11;
                if(kind==6)
                {
                    // Кластер листьев прорежен по краям в мировых клетках.
                    // Рисунок неподвижен при переводе взгляда и смене FOV.
                    float3 local=abs(i.leaf);
                    float edge=dot(local,local)-1;
                    float3 patch=floor(cell+.02*normal);
                    float leaf=Hash(patch.xz+patch.y*float2(13,7));
                    float bunch=Hash(floor(patch.xz*.5)+floor(patch.y*.5)*float2(19,5));
                    clip(.14+.55*leaf+.41*bunch-edge);
                    tex*=.58+.39*leaf+.38*bunch;
                }
                if(kind==1 || kind==9)
                {
                    float row=cell.y*(paint.w==3?.5:1);
                    float joint=abs(frac(row+.5)-.5);
                    if(paint.w==4)
                    {
                        joint=min(.5*abs(frac(row*2+.5)-.5),2*abs(frac(.5*(along+floor(row*2))+.5)-.5));
                        float mortar=(1-smoothstep(.012,.036+pixel*.35,joint))*(1-smoothstep(.1,.35,pixel));
                        pigment=lerp(pigment,half3(.38,.30,.21),mortar*.54);
                    }
                    else if(paint.w>1)tex*=1-detail*.23*(1-smoothstep(.01,.085+pixel*.27,joint));
                }
                if(kind==2)tex*=1-detail*.19*step(.88,frac((cell.x+cell.z)*.25));
                if(kind==5 || kind==18)
                {
                    // При периоде меньше пикселя сохраняем долю покрытия.
                    // Иначе вдоль улицы за раз исчезают целые пролёты.
                    float coverage=step(.4,frac(along*.5));
                    float average=.6;
                    float footprint=fwidth(along)*.5;
                    if(kind==18)
                    {
                        float2 wire=float2(tone+cell.y,tone-cell.y);
                        float2 gap=abs(frac(wire)-.5);
                        coverage=step(min(gap.x,gap.y),.08);
                        average=.2944;
                        footprint=max(fwidth(tone),fwidth(cell.y));
                        tone=.39;
                    }
                    float screen=frac(52.982*frac(dot(floor(i.pos.xy),float2(.06711056,.00583715))));
                    clip(lerp(coverage,average,smoothstep(.22,.85,footprint))-screen-.0001);
                }
                float sideLight=.75+.25*dot(normal.xz,float2(.8,-.6));
                float moon=saturate(dot(normal,_CellMoonAxis.xyz));
                if(kind==11)
                {
                    return half4(DistantLight(pigment,(.28+.28*moon)*sideLight,normal.y),1);
                }
                half diffuse=(.20+.39*tone)*sideLight;
                if(kind==9)diffuse*=.74;
                tex*=.62+.38*smoothstep(0,3,i.world.y-_VillageGrid.y);
                if(kind==6)
                {
                    // Тень под ветками и освещённые верхушки видны и ночью.
                    tex*=.49+.87*tone+.48*moon;
                }
                return half4(DistantLight(pigment*tex,diffuse,normal.y),1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "Distant skins"
            ZWrite On Cull Back
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex SkinVert
            #pragma fragment SkinFrag
            float4 _SkinMotion; // шаг, человек, птица, упрощённая оболочка
            struct SkinV
            {
                float4 pos:SV_POSITION;
                float3 world:TEXCOORD0;
                half3 normal:TEXCOORD1;
                half3 color:TEXCOORD2;
            };
            SkinV SkinVert(float3 p:POSITION,float3 normal:NORMAL,half4 color:COLOR,float2 tag:TEXCOORD0)
            {
                SkinV o;
                if(_SkinMotion.w>0 && _SkinMotion.x!=0)
                {
                    // Сдвиг растёт к ступне, у бедра он равен нулю.
                    float side=0;
                    if(_SkinMotion.y>0)
                    {
                        if(tag.x<=2 || (tag.x>=6 && tag.x<=9))
                            side=(tag.x==1 || tag.x==6 || tag.x==8) ? -1 : 1;
                    }
                    else if(tag.x>=5 && (tag.x<11 || _SkinMotion.z==0))
                        side=(tag.x<8 || tag.x>=14) ? -1 : 1;
                    p.z+=side*_SkinMotion.x*.08*saturate(1-p.y*2.7);
                }
                o.world=TransformObjectToWorld(p);
                o.pos=DistantPosition(o.world);
                o.normal=TransformObjectToWorldNormal(normal);
                o.color=color.rgb;
                #ifndef UNITY_COLORSPACE_GAMMA
                    o.color=SRGBToLinear(o.color);
                #endif
                return o;
            }
            half4 SkinFrag(SkinV i):SV_Target
            {
                BackgroundOnly(i.pos);
                float2 d=_WorldSpaceCameraPos.xz-i.world.xz;
                if(_TreeFocus.w<.5)clip(_VillageGrid.w*_VillageGrid.w-dot(d,d));
                half3 n=normalize(i.normal);
                half side=.75h+.25h*dot(n.xz,half2(.8,-.6));
                half moon=saturate(dot(n,_CellMoonAxis.xyz));
                return half4(DistantLight(i.color,(.28h+.28h*moon)*side,n.y),1);
            }
            ENDHLSL
        }
    }
}
