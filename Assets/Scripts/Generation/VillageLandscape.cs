using System;
using UnityEngine;

// Поперечные сечения дороги хранятся по её длинной оси. Кривую строим один
// раз на весь мир, включая подходы с обеих сторон границы рабочего окна.
internal sealed partial class VillagePlan
{
    const int WaterLine=Ground-6, Size=VoxelWorld.MapSide;
    readonly int[] channel=new int[Size], banks=new int[Size];
    readonly Lane[] lanes;
    readonly int FarmX,FarmZ,branchSide,pierX,pierZ;
    internal Vector3Int PierEnd => new(pierX,WaterLine+2,pierZ+19);
    bool Pier(int x,int z) => Math.Abs(x-pierX)<=5 && z>=pierZ-8 && z<=pierZ+19;
    internal int MainX(int z) => lanes[0].axis[z];
    internal int RiverCenter(int x) => channel[x];

    sealed class Lane
    {
        internal readonly bool vertical;
        internal readonly int start,end;
        internal readonly int[] axis=new int[Size],half=new int[Size];
        internal Lane(bool vertical,int start,int end,int radius,Func<int,float> curve)
        {
            this.vertical=vertical;
            this.start=start;
            this.end=end;
            for (int s=start;s<=end;s++)
            {
                axis[s]=Mathf.RoundToInt(curve(s));
                float slope=(curve(Math.Min(end,s+4))-curve(Math.Max(start,s-4)))/8;
                half[s]=Mathf.RoundToInt(radius*Mathf.Sqrt(1+slope*slope));
            }
        }

        internal int S(int x,int z) => vertical ? z : x;
        internal int T(int x,int z) => vertical ? x : z;
        internal Vector3Int Point(int s,int t) => vertical ? new(t,Ground,s) : new(s,Ground,t);
        internal int Edge(int x,int z)
        {
            int s=S(x,z),i=Math.Clamp(s,start,end);
            return Math.Max(Math.Abs(s-i),Math.Abs(T(x,z)-axis[i]))-half[i];
        }
    }

    // Старая улица следует пологой террасе над поймой. Излучины у воды
    // выражены сильнее. Спуск доходит до сухого берега, не перегораживая воду.
    Lane[] Roads(SimRandom rnd,out int farmX,out int farmZ,out int pondX,out int pondZ,out int pierX,out int pierZ)
    {
        float phase=rnd.Rf()*6.28f,lean=rnd.Rf()*.16f-.08f;
        float Valley(int x)
        {
            int d=x-Middle;
            return Road+lean*d+96*(Mathf.Sin(d*.00185f+phase)-Mathf.Sin(phase))
                +30*(Mathf.Sin(d*.0042f-phase)+Mathf.Sin(phase));
        }
        int bank=500+rnd.Ri(130);
        for (int x=0;x<Size;x++)
        {
            float bendPhase=phase+1.6f*Mathf.PerlinNoise(noise,x*.0015f);
            float bends=125*Mathf.Sin(x*.0036f+bendPhase)+54*Mathf.Sin(x*.009f-phase)+18*Mathf.Sin(x*.017f+phase);
            channel[x]=Mathf.RoundToInt(Valley(x)+bank+bends);
            banks[x]=24+Mathf.RoundToInt(32*Mathf.PerlinNoise(x*.004f,noise));
        }

        // Сквозная трасса с плавными поворотами. Сторона выезда и изгибы зависят от семени.
        float slope=(rnd.Ri(2)==0 ? -1 : 1)*(.18f+.3f*rnd.Rf());
        float angle=rnd.Rf()*6.28f;
        int cross=Middle-branchSide*(460+rnd.Ri(140));
        float Highway(int z)
        {
            int d=z-Road;
            return cross+slope*d+105*(Mathf.Sin(angle+d*.0016f)-Mathf.Sin(angle))
                +42*(Mathf.Sin(d*.0032f-angle)+Mathf.Sin(angle));
        }
        var main=new Lane(true,0,Size-1,12,Highway);
        var old=new Lane(false,Middle-2180-rnd.Ri(520),Middle+2180+rnd.Ri(520),10,Valley);
        for (int s=old.start;s<=old.end;s++)
            if (Math.Abs(s-Middle)>1590) old.half[s]=Math.Max(4,10-(Math.Abs(s-Middle)-1590)/85);

        // Дальняя улица огибает луг и возвращается к старой дороге переулком.
        int south=Road-1050-rnd.Ri(330),join=main.axis[south];
        int span=Math.Max(930+rnd.Ri(490),1000+(join-Middle)*branchSide);
        int exit=Middle+branchSide*span,turn=exit-branchSide*240;
        float bow=60+rnd.Ri(120);
        float Low(int x)
        {
            float t=(float)(x-join)/(turn-join);
            return south+340*t-bow*Mathf.Sin(Mathf.PI*t)+32*Mathf.Sin(2*Mathf.PI*t);
        }
        var low=new Lane(false,Math.Min(join,turn),Math.Max(join,turn),9,Low);
        int bottom=low.axis[turn],top=old.axis[exit];
        float Return(int z)
        {
            float t=(float)(z-bottom)/(top-bottom);
            return turn+branchSide*(240*t+52*Mathf.Sin(Mathf.PI*t));
        }
        var link=new Lane(true,bottom,top,8,Return);

        // На другом краю — бывший колхозный проезд с продолжением в поле.
        int yard=Road-500-rnd.Ri(260),fork=main.axis[yard];
        int baseX=fork-branchSide*Math.Max(900,1650+rnd.Ri(340)+(fork-Middle)*branchSide);
        float Out(int x)
        {
            float t=(float)(fork-x)/(fork-baseX);
            return yard-340*t+74*Mathf.Sin(5*t);
        }
        farmX=baseX-36;
        farmZ=Mathf.RoundToInt(Out(baseX))-440;
        int far=baseX-branchSide*(640+rnd.Ri(480));
        var field=new Lane(false,Math.Min(far,fork),Math.Max(far,fork),8,Out);
        var farm=new Lane(true,farmZ,field.axis[baseX],8,_=>baseX);
        int landing=Middle+branchSide*(410+rnd.Ri(290)),from=old.axis[landing];
        float Down(int z) => landing+55*Mathf.Sin((z-from)*.006f);
        int to=from;
        while (to<Size-1)
        {
            int x=Mathf.RoundToInt(Down(to+1));
            if (channel[x]-banks[x]-to<42) break;
            to++;
        }
        int straight=to;
        pierX=Mathf.RoundToInt(Down(straight));
        pierZ=channel[pierX]-banks[pierX];
        var path=new Lane(true,from,pierZ-8,5,z=>Down(Math.Min(straight,z)));

        pondX=Middle+branchSide*(1810+rnd.Ri(90));
        pondZ=old.axis[pondX]-520;
        int px=pondX,pz=pondZ;
        var pondPath=new Lane(true,pz+140,old.axis[px],5,z=>px+48*Mathf.Sin((z-pz-140)*Mathf.PI/380));
        return new[]{main,old,low,link,field,farm,path,pondPath};
    }

    readonly struct Site
    {
        internal readonly Plot plot;
        internal readonly int street,clearance,track,crop;
        internal readonly bool asphalt,field;
        internal bool DirtRoad => track<=0;
        internal Site(VillagePlan plan,int x,int z)
        {
            int distance=plan.lanes[0].Edge(x,z);
            asphalt=distance<=0;
            track=int.MaxValue;
            for (int i=1;i<plan.lanes.Length;i++)
                track=Math.Min(track,plan.lanes[i].Edge(x,z));
            clearance=Math.Min(Math.Min(distance,track)-6,Math.Max(Math.Abs(x-plan.FarmX-96)-96,Math.Abs(z-plan.FarmZ-184)-188));
            plot=plan.FindPlot(x,z,ref clearance,out street);
            crop=clearance>16 ? plan.Field(x,z) : 0;
            field=crop!=0;
        }
    }

    int Field(int x,int z)
    {
        int south=lanes[1].axis[Math.Clamp(x,lanes[1].start,lanes[1].end)]-z;
        if (south<180 || south>2350 || Math.Abs(x-Middle)>2900 || PondRadiusSquared(x,z)<2) return 0;
        float edge=Mathf.PerlinNoise(x*.003f,z*.003f+noise)-.5f;
        float u=(x-Middle)*branchSide+(z-Road)*.18f+edge*220;
        float v=south+110*edge;
        bool Patch(float cx,float cz,float w,float h,float incline)
        {
            float dx=(u-cx)/w,dz=(v-cz+(u-cx)*incline)/h;
            return dx*dx*dx*dx+dz*dz*dz*dz<1;
        }
        if (Patch(-1740,590,730,254,-.15f) || Patch(450,1850,820,290,.19f)) return 1;
        if (Patch(-1780,1650,870,380,.1f) || Patch(1770,1070,590,420,-.24f)) return 2;
        return Patch(45,551,510,165,.13f) ? 3 : 0;
    }

    static int Furrow(int x,int z,int crop) => crop switch
    {
        1=>x+z/5,
        2=>z-x/6,
        _=>x-z/3
    };

    float PondRadiusSquared(int x,int z)
    {
        int dx=x-pondX,dz=z-pondZ;
        return dx*dx/19600f+dz*dz/8100f;
    }

    bool Forest(int x,int z,Site site)
    {
        int shore=Math.Abs(z-channel[x])-banks[x];
        if (site.clearance<=7 || site.field || shore<10 || PondRadiusSquared(x,z)<1.15f) return false;
        if (shore<60 && Mathf.PerlinNoise(x*.012f,noise+z*.01f)>.51f) return true;
        float grove=Mathf.PerlinNoise(noise+x*.0012f,noise+z*.0012f);
        float edge=Mathf.PerlinNoise(noise+x*.004f,z*.004f);
        float scrub=Mathf.PerlinNoise(x*.015f,z*.015f+noise);
        float clearing=Mathf.Clamp01(1-Mathf.Sqrt((x-Middle)*(x-Middle)+(z-Road)*(z-Road))/2700f);
        return .55f*grove+.30f*edge+.15f*scrub>=.46f+.22f*clearing;
    }

    internal string Landmark(int x,int z)
    {
        var site=new Site(this,x,z);
        bool river=Math.Abs(z-channel[x])<=banks[x];
        if (site.asphalt) return river ? "Мост" : "Асфальт";
        if (Pier(x,z)) return "Мостки";
        if (site.DirtRoad) return "Просёлок";
        if (river) return "Река";
        if (PondRadiusSquared(x,z)<.72f) return "Пруд";
        if (site.field) return "Поле";
        return Forest(x,z,site) ? "Лес" : null;
    }

    // Высота дна независима от полотна. Вода проходит под настилом моста.
    int Elevation(int x,int z,Site site,out int surface)
    {
        surface=0;
        int bank=Math.Abs(z-channel[x])-banks[x];
        if (bank<=0)
        {
            surface=WaterLine;
            return WaterLine-1-Math.Min(8,-bank/4);
        }
        int height=Ground;
        if (site.clearance>0)
        {
            float large=Mathf.PerlinNoise(noise+x*.0012f,z*.0012f);
            float small=Mathf.PerlinNoise(x*.009f,noise+z*.009f);
            height+=Mathf.RoundToInt((large*30+small*6-16)*Math.Min(1f,site.clearance/96f));
        }
        if (bank<96)
        {
            int shore=WaterLine+Math.Min(6,bank/4);
            return Mathf.RoundToInt(Mathf.Lerp(shore,height,(bank-24)/72f));
        }
        float radius=PondRadiusSquared(x,z);
        if (radius<2)
        {
            height=Mathf.RoundToInt(Mathf.Lerp(Ground-9+radius*9,height,radius-1));
            if (radius<1 && height<Ground-2) surface=Ground-2;
        }
        return height;
    }
}
