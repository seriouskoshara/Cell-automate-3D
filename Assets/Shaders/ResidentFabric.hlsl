#ifndef CELL_RESIDENT_FABRIC
#define CELL_RESIDENT_FABRIC
float CoatNoise(float2 cell)
{
    float3 q=frac(cell.xyx*float3(.1031,.1030,.0973));
    q+=dot(q,q.yzx+33.33);
    return frac((q.x+q.y)*q.z);
}
// Короткие неоднородности в исходных координатах материала.
float TissueNoise(float2 p)
{
    float2 cell=floor(p);
    float2 t=smoothstep(0,1,frac(p));
    return lerp(lerp(CoatNoise(cell),CoatNoise(cell+float2(1,0)),t.x),
                lerp(CoatNoise(cell+float2(0,1)),CoatNoise(cell+1),t.x),t.y);
}
// Rest-space patterns are independent of walking, ragdoll and camera pose.
// The palette remains the source of the cloth dye, wound and burn tints.
float3 ResidentAlbedo(float3 baseColor, float3 p, float2 tag, float wound,
                      out float gloss, out float shininess, out float wrap, out float absorption)
{
    float m=round(tag.x),part=round(tag.y);
    // p измеряется в ячейках тела. Частота узора падает плавно, когда
    // одна ячейка занимает меньше пикселя, включая наклонные поверхности.
    float3 footprint=fwidth(p);
    float stepSize=max(footprint.x,max(footprint.y,footprint.z));
    float detail=1-smoothstep(.35,1.18,stepSize);
    float2 tissueUV=float2(p.x+.37*p.z,p.y-.41*p.z);
    gloss=.06;
    shininess=21;
    wrap=.08;
    absorption=0;
    float3 c=baseColor;
    if(part<0 && (m<=16 || (m>=102 && m<=105)))
    {
        bool bird=part< -512;
        float bone=-part-(bird?512:0);
        if(m==14 && bone==3)
        {
            c=float3(.99,.97,.91);
            gloss=.36;
            wrap=.48;
        }
        else if(m==7 || (m==6 && bone==3) || m==10 || (bird && m==8))
        {
            gloss=m==7?.72:.32;
            shininess=m==7?56:35;
            wrap=.04;
        }
        else if(bird || m==102)
        {
            // Stagger the overlapping feather tips across the flank.
            float along=bone==4?-p.z:bone>=11?abs(p.x)*.48-p.z:-p.y-.34*p.z;
            float across=bone>=11?p.z*.38+abs(p.x)*.12:p.x*.33+p.z*.21;
            float row=along*.31;
            float u=frac(across+.5*floor(row))-.5;
            float v=frac(row)-u*u*1.35;
            float edge=1-smoothstep(.02,.17,abs(v));
            float barb=sin(31*abs(u)-11*v);
            c*=1.02-.19*edge+.045*barb+.07*(1-abs(u)*2);
            gloss=.14;
            shininess=23;
            wrap=.18;
        }
        else
        {
            // Short directional hairs in rest space, following the flank
            // on the torso and flowing down towards the paws on the legs.
            float flow=bone>=5?p.y:p.z;
            float crossHair=bone>=5?p.x+.54*p.z:p.y+.67*abs(p.x);
            float f=crossHair+.17*flow+.21*sin(.58*flow+.3*crossHair);
            float2 strand=float2(flow*.68+f*.23,f*3.1);
            float2 cell=floor(strand);
            float2 t=smoothstep(0,1,frac(strand));
            float fibre=lerp(lerp(CoatNoise(cell),CoatNoise(cell+float2(1,0)),t.x),
                lerp(CoatNoise(cell+float2(0,1)),CoatNoise(cell+1),t.x),t.y);
            c*=.93+.18*fibre+.022*sin(f*2.7+.55*flow);
            gloss=.065;
            wrap=.24;
            shininess=12;
        }
    }
    else if(m>=19 && m<=54)
    {
        if(m>=39 && m<=45)
        {
            gloss=.21;
            shininess=32;
        }
        else
        {
            gloss=.03;
            shininess=8;
            float weave=sin(dot(p,float3(6,7,5)))*sin(dot(p,float3(5,-6,7)));
            c*=1+.04*weave*(1-smoothstep(.13,.41,stepSize));
            if(m==19 || m==21 || m==22 || m==24)
            {
                bool torso=part==14;
                float x=torso?p.x:p.x-sign(p.x)*lerp(30,25,saturate((p.y-119)/28));
                float a=atan2(x,p.z*(torso?1.2:.9)+.0001);
                float2 uv=float2(a*(torso?12:5)/6.2831853,(p.y+1)/12);
                uv+=float2(.026*sin(p.y*.33),.033*sin(5*a+p.y*.23));
                float2 stripe=abs(frac(uv+.5)-.5);
                float2 bars=1-smoothstep(.15,.19,stripe);
                float2 thread=1-smoothstep(.014,.046,stripe);
                // Only shirt materials get the overlaid checks.
                if(tag.x-m>.1)
                {
                    c*=1.1-.27*(bars.x+bars.y);
                    c=lerp(c,float3(.84,.72,.56),.62*max(thread.x,thread.y)*(1-smoothstep(.5,1.7,stepSize)));
                }
            }
        }
    }
    else if(m>=9 && m<=11 || m==100 || m==101)
    {
        // A small catchlight keeps the direction of the gaze visible.
        gloss=.48;
        shininess=59;
        wrap=.06;
    }
    else if(m<=8 || m==81)
    {
        wrap=.29;
        gloss=.12;
        shininess=28;
        c*=float3(1.02,.98,.95);
    }
    else if(m==80 || m==94)
    {
        // Мышцы груди расходятся от грудины, на конечностях идут вдоль оси.
        float2 flow=part==14?float2(p.y-.24*abs(p.x)+p.z*.27,p.x):float2(tissueUV.x,p.y);
        float grain=TissueNoise(flow*float2(1.35,.27));
        float fibre=(grain-.5)*detail;
        c*=(m==94?float3(1,.95,.89):float3(.97,.73,.75))*(.91+.44*fibre);
        gloss=.35+.26*fibre;
        shininess=36;
    }
    else if(m==55 || m==83 || m==89 || m==92 || m==95 || m==96 || (m>=57 && m<=63))
    {
        bool lung=m==58 || m==59;
        float fleck=TissueNoise(tissueUV*.28+m);
        float pore=lung?CoatNoise(floor(tissueUV*1.14))-.5:0;
        float variation=(fleck-.5)*(1-smoothstep(1.15,3.8,stepSize));
        c*=float3(.96,.82,.84)*(.88+.43*variation+.24*pore*detail);
        gloss=(lung?.26:.48)+.22*variation;
        shininess=lung?26:53;
        wrap=.13;
    }
    else if(m==84)
    {
        // Матовый зернистый промежуточный слой.
        float grain=CoatNoise(floor(tissueUV*.98))-.5;
        c*=.93+.26*grain*detail;
        gloss=.16;
        shininess=21;
    }
    else if(m>=12 && m<=18)
    {
        c*=1+.093*sin(p.x*4.3+p.z*3.88+.34*sin(p.y));
    }
    else if(m==56 || m==64 || m==65 || m==82 || m==93)
    {
        c*=.95+.19*detail*(CoatNoise(floor(tissueUV))-.5);
        gloss=.09;
        shininess=18;
    }
    if(wound>.01)
    {
        float wet=(TissueNoise(tissueUV*.62)-.5)*(1-smoothstep(1,2.1,stepSize));
        if(m>=19 && m<=54)
        {
            // Пропитка неоднородна по краям, срез темнее отдельных нитей.
            absorption=smoothstep(.08,.47,wound+wet*.31);
            float2 yarn=tissueUV*float2(1.3,1.04);
            float2 id=floor(yarn);
            float2 f=abs(frac(yarn)-.5);
            float warp=step(.51,CoatNoise(float2(id.x,floor(id.y*.36))));
            float weft=step(.68,CoatNoise(float2(floor(id.x*.37),id.y+23)));
            float ends=max(warp*(1-smoothstep(.04,.22,f.x)),weft*(1-smoothstep(.03,.18,f.y)));
            ends*=detail*smoothstep(.43,.48,wound);
            c=lerp(c,float3(.83,.63,.44),ends*.68);
            absorption*=1-.59*ends;
            gloss=lerp(gloss,.16,absorption);
        }
        else if(m!=56 && m!=64 && m!=65 && m!=82 && m!=93 && m!=97 && m!=98)
        {
            absorption=saturate(.64+.33*wound+wet*.34);
            gloss=lerp(gloss,.87+wet*.47,wound);
            shininess=lerp(shininess,34+wet*25,wound);
        }
    }
    return c;
}
float3 ResidentAlbedo(float3 baseColor,float3 p,float2 tag,out float gloss,out float shininess,out float wrap)
{
    float absorption;
    return ResidentAlbedo(baseColor,p,tag,0,gloss,shininess,wrap,absorption);
}
#endif
