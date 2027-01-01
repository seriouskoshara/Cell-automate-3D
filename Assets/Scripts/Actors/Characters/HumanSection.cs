using static UnityEngine.Mathf;
using M=GrowthBody;

// A cross section perpendicular to the long axis of a bone. No model, scene
// or mutable scratch storage: the growth worker samples the same function.
internal readonly struct HumanSection
{
    internal enum Segment { Thigh, Shin, UpperArm, Forearm, Palm, Foot, Digit }
    readonly Segment segment;
    readonly float t,girth,depth,centre,radius,fat;
    internal readonly float reach;
    internal static float Belly(float t,float mid,float span)
    {
        float a=(t-mid)/span;
        return Max(0,1-a*a);
    }
    static float Sq(float x)=>x*x;

    internal HumanSection(Segment segment,float t,float girth,float fat=1)
    {
        this.segment=segment;
        this.t=Clamp01(t);
        this.girth=Max(.16f,girth);
        this.fat=fat;
        float a=this.t;
        centre=0;
        switch(segment)
        {
            case Segment.Thigh:
                radius=9.4f-3.6f*a+1.5f*Belly(a,.39f,.39f)+.72f*Belly(a,.93f,.09f);
                depth=radius*1.10f+1.45f*Belly(a,.26f,.37f);
                break;
            case Segment.Shin:
                radius=5.94f-2.65f*a+1.69f*Belly(a,.34f,.39f)+.9f*Belly(a,.91f,.1f);
                depth=radius+.9f*Belly(a,.33f,.33f);
                centre=-1.24f*Belly(a,.38f,.34f);
                break;
            case Segment.UpperArm:
                radius=6.9f-2.05f*a+1.22f*Belly(a,.18f,.31f)+.74f*Belly(a,.63f,.28f);
                depth=radius+1.74f*Belly(a,.58f,.39f);
                break;
            case Segment.Forearm:
                radius=5.1f-2.1f*a+1.3f*Belly(a,.3f,.34f);
                depth=radius+.67f;
                break;
            case Segment.Palm:
                radius=3.36f+1.6f*Belly(a,.66f,.66f);
                depth=3.2f-.9f*a;
                break;
            case Segment.Foot:
                radius=4.25f+1.96f*Belly(a,.85f,.36f);
                depth=3.1f+2.42f*Belly(a,.12f,.58f);
                centre=depth-5.3f+1.38f*Belly(a,.41f,.25f);
                break;
            default:
                radius=1.48f-.34f*a+.16f*Belly(a,.53f,.12f);
                depth=radius;
                break;
        }
        reach=Max(radius,depth+Abs(centre))*this.girth+2;
    }

    // u is lateral (positive outwards), v points to the front of the
    // limb or the instep. A negative margin is outside the skin.
    internal int Sample(float lateral,float front,out float margin)
    {
        float u=lateral/girth,v=front/girth-centre;
        float w=radius,h=depth;
        bool tendon=false;
        float bone;
        switch(segment)
        {
            case Segment.Thigh:
                if(v>0)
                {
                    h+=2*Belly(u,1-4*t,4)*Belly(t,.46f,.4f);
                    h+=1.55f*Belly(u,0,3)*Belly(t,1,.12f);
                    w+=1.1f*Belly(t,u>0?.36f:.72f,.24f);
                }
                else h+=1.4f*Belly(Abs(u),3.7f,3.8f)*Belly(t,.48f,.42f);
                tendon=t>.73f && Abs(u)<1.9f && v>0;
                bone=2.14f+1.54f*Belly(t,.98f,.15f)+1.4f*Belly(t,0,.12f);
                break;
            case Segment.Shin:
                if(v<0)h+=1.68f*Belly(t,.37f,.37f)*Belly(Abs(u),2.6f,3.1f);
                else h+=.92f*Belly(t,.39f,.45f)*Belly(u,1-2*t,2);
                tendon=t>.48f && v<0 && Abs(u)<1.4f;
                bone=1.6f+1.6f*Belly(t,0,.15f);
                break;
            case Segment.UpperArm:
                h+=1.22f*Belly(u,0,4)*Belly(t,v>0?.6f:.41f,.31f);
                tendon=t>.7f && v>0 && Abs(u)<1.5f;
                bone=1.75f+1.4f*Belly(t,0,.21f);
                break;
            case Segment.Forearm:
                tendon=t>.57f && Abs(u)<1.9f;
                bone=1.17f;
                break;
            case Segment.Foot:
                if(u<0 && v<0)h-=1.7f*Belly(t,.46f,.33f)*Belly(u,-2.8f,3);
                tendon=v>0 && t>.4f && Abs(u)<1;
                bone=1.68f;
                break;
            case Segment.Palm:
                tendon=v>0;
                bone=1.44f;
                break;
            default: bone=.72f;break;
        }
        float radial=Sq(u/w)+Sq(v/h);
        margin=(1-Sqrt(radial))*Min(w,h)*girth;
        if(margin<0)return 0;
        float b=v+centre;
        bool skeleton=Sq(u)+Sq(b)<Sq(bone);
        if(segment==Segment.Shin)skeleton|=Sq(u-2.52f)+Sq(b+.7f)<1.09f;
        if(segment==Segment.Forearm)skeleton|=Sq(u+1.74f)+Sq(b)<1.07f;
        if(segment==Segment.Foot || segment==Segment.Palm)
            skeleton|=Abs(v)<1 && Abs(u)<w*.74f && Abs(u-Round(u/2)*2)<.71f;
        if(skeleton && margin>.23f)return 56;
        if(margin<1.06f)return 1;
        if(tendon && margin<3.12f)return M.Tendon;
        if(margin<1.05f+1.24f*fat*girth)return M.Fat;
        return M.Muscle;
    }

    internal static float DigitLength(int index,int count,bool hand,int side)
    {
        int order=side<0?count-1-index:index;
        if(hand && count>=4 && order==0)return 5.2f;
        return hand?9.8f-Abs(order-count*.5f)*1.46f:7.6f-.78f*order;
    }
}
