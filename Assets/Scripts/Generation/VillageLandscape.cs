using System;
using System.Collections.Generic;
using UnityEngine;

// Поперечные сечения дороги хранятся по её длинной оси. Кривую строим один
// раз на весь мир, включая подходы с обеих сторон границы рабочего окна.
internal sealed partial class VillagePlan
{
    internal const int WaterLine=Ground-16;
    const int Size=VoxelWorld.MapSide, MaxRiverDepth=9;
    readonly int[] channel=new int[Size], banks=new int[Size], floodplain=new int[Size];
    readonly Lane[] lanes;
    Lane FarmLane => lanes[3];
    int RoadCount => lanes.Length-2;
    Lane BankPath => lanes[^2];
    Lane PondPath => lanes[^1];
    readonly int FarmX,FarmZ,branchSide,pierX,pierZ,pondWidth,pondDepth;
    // Знак по Z от старой улицы к реке. На противоположной стороне лежат поля и ферма.
    internal readonly int riverSide;
    internal const int PierReach=33;
    internal Vector3Int PierEnd => new(pierX,WaterLine+2,pierZ+riverSide*PierReach);
    int PierOffset(int z) => (z-pierZ)*riverSide+8;
    bool Pier(int x,int z) => Math.Abs(x-pierX)<=8 && (uint)PierOffset(z)<=PierReach+8;
    internal int MainX(int z) => lanes[0].axis[z];
    internal int RiverCenter(int x) => channel[x];

    sealed class Lane
    {
        internal VillagePlan plan;
        internal readonly bool vertical;
        // from/to сохраняют направление маршрута, start/end ограничивают массивы.
        internal readonly int from,to,start,end,radius,front,maxHalf;
        internal readonly int[] axis=new int[Size],half=new int[Size];
        internal readonly TrackSection[] tracks;
        internal Lane(bool vertical,int from,int to,int radius,Func<int,float> curve,bool rutted=false)
        {
            this.vertical=vertical;
            this.from=from;
            this.to=to;
            start=Math.Min(from,to);
            end=Math.Max(from,to);
            this.radius=radius;
            if (rutted) tracks=new TrackSection[end-start+1];
            for (int s=start;s<=end;s++)
            {
                float center=curve(s);
                axis[s]=Mathf.RoundToInt(center);
                if (tracks!=null) tracks[s-start].center=center;
                float slope=(curve(Math.Min(end,s+4))-curve(Math.Max(start,s-4)))/8;
                half[s]=Mathf.RoundToInt(radius*Mathf.Sqrt(1+slope*slope));
                maxHalf=Math.Max(maxHalf,half[s]);
            }
            front=Math.Max(30,maxHalf+14);
        }

        internal int S(int x,int z) => vertical ? z : x;
        internal int T(int x,int z) => vertical ? x : z;
        internal Vector3Int Point(int s,int t)
        {
            int x=vertical?t:s, z=vertical?s:t;
            // Сначала дороги прокладываются на плане XZ. Привязка высот
            // начинается после выбора русла, переправы и участков.
            return new Vector3Int(x,plan==null ? Ground : plan.GroundAt(x,z),z);
        }
        internal int Edge(int x,int z)
        {
            int s=S(x,z),i=Math.Clamp(s,start,end);
            int across=Math.Abs(T(x,z)-axis[i]),along=Math.Abs(s-i);
            // На торце полоса заканчивается полукругом. Для далёких точек
            // хватает нижней оценки расстояния, как и для остального рельефа.
            if (along>0 && along<=half[i]+128 && across<=half[i]+128)
                return Mathf.RoundToInt(Mathf.Sqrt(across*across+along*along))-half[i];
            return Math.Max(along,across)-half[i];
        }
    }

    // Старая улица следует пологой террасе над поймой. Излучины у воды
    // выражены сильнее. Спуск доходит до сухого берега, не перегораживая воду.
    Lane[] Roads(SimRandom rnd,SimRandom land,out int farmX,out int farmZ,out int pondX,out int pondZ,out int pierX,out int pierZ,out int bridgeZ)
    {
        bool control=data.controlStreet;
        float phase=rnd.Rf()*6.28f,lean=(rnd.Rf()-.5f)*.34f;
        float wave=.0008f+.0016f*land.Rf();
        float bend=(.06f+.095f*land.Rf())/wave;
        float Valley(int x)
        {
            int d=x-Middle;
            // На контрольной улице задан прямой участок с липой между домами 3 и 5.
            if(data.controlStreet) return Road+d*.025f;
            // При длинной волне амплитуда больше, а уклон вдоль фасадов ограничен.
            return Road+lean*d+bend*(Mathf.Sin(d*wave+phase)-Mathf.Sin(phase))
                +16*(Mathf.Sin(d*.0042f-phase)+Mathf.Sin(phase));
        }
        int bank=control ? 680+rnd.Ri(130) : 630+rnd.Ri(701);
        float meander=control ? .0036f : .00135f+.0026f*land.Rf();
        float sweep=control ? 125 : .48f/meander;
        int width=control ? 24 : 20+land.Ri(23);
        for (int x=0;x<Size;x++)
        {
            float bendPhase=phase+1.6f*Mathf.PerlinNoise(noise,x*.0015f);
            float bends=sweep*Mathf.Sin(x*meander+bendPhase)+54*Mathf.Sin(x*.009f-phase)+18*Mathf.Sin(x*.017f+phase);
            // Оставляем сухую террасу для стартового двора даже на внутреннем изгибе.
            float distance=control ? bank+bends : Math.Max(520,bank+bends);
            channel[x]=Mathf.RoundToInt(Valley(x)+riverSide*distance);
            banks[x]=Math.Clamp(width+Mathf.RoundToInt((control ? 32 : 24)*Mathf.PerlinNoise(x*.004f,noise)),20,66);
        }

        // Сквозная трасса с плавными поворотами. Сторона выезда и изгибы зависят от семени.
        float slope=(rnd.Ri(2)==0 ? -1 : 1)*(.18f+.3f*rnd.Rf());
        float angle=rnd.Rf()*6.28f;
        int cross=Middle-branchSide*(control ? 460+rnd.Ri(140) : 390+rnd.Ri(621));
        float Highway(float z)
        {
            float d=z-Road;
            return cross+slope*d+105*(Mathf.Sin(angle+d*.0016f)-Mathf.Sin(angle))
                +42*(Mathf.Sin(d*.0032f-angle)+Mathf.Sin(angle));
        }
        // Выбираем пересечение с руслом, выпрямляем подходы. За пределами
        // пролёта ограничиваем только те изгибы, которые снова упёрлись бы в трассу.
        int crossing=Road;
        while (riverSide*(channel[Mathf.RoundToInt(Highway(crossing))]-crossing)>0) crossing+=riverSide;
        bridgeZ=crossing;
        int bridgeX=Mathf.RoundToInt(Highway(crossing));
        int radius=laneWidth*laneCount/2+1;
        for (int x=0;x<Size;x++)
        {
            int dx=Math.Max(0,Math.Abs(x-bridgeX)-radius-playerWidth-6);
            float blend=Mathf.SmoothStep(0,1,dx/180f);
            int shift=Mathf.RoundToInt((channel[x]-crossing)*blend);
            channel[x]=crossing+Math.Clamp(shift,-dx,dx);
            banks[x]=Mathf.RoundToInt(Mathf.Lerp(banks[bridgeX],banks[x],blend));
        }
        // Ограничиваем излом на переходе от прямого русла под мостом
        // к естественному изгибу, не сдвигая ось пролёта.
        for (int step=-1;step<=1;step+=2)
        for (int x=bridgeX+step;(uint)x<Size;x+=step)
            channel[x]=Math.Clamp(channel[x],channel[x-step]-2,channel[x-step]+2);
        float Approach(int z)
        {
            int d=z-crossing;
            float t=Math.Max(0,Math.Abs(d)-96);
            // Плавно набираем исходный уклон на первых 64 клетках.
            return Highway(crossing+Math.Sign(d)*(t<64 ? t*t/128 : t-32));
        }
        var main=new Lane(true,0,Size-1,radius,Approach);
        MeasureHighway(Approach,crossing);
        int street=2*playerWidth,track=playerWidth+3;
        var old=new Lane(false,Middle-3030-rnd.Ri(520),Middle+3030+rnd.Ri(520),street,Valley,rutted:true);
        for (int s=old.start;s<=old.end;s++)
            if (Math.Abs(s-Middle)>1590) old.half[s]=Math.Max(track,old.half[s]-(Math.Abs(s-Middle)-1590)/85);

        // Обязательный подъезд к ферме заканчивается полевой колеёй.
        int yard=Road-riverSide*(680+rnd.Ri(461)),fork=main.axis[yard];
        int baseX=fork-branchSide*Math.Max(980,1510+rnd.Ri(820)+(fork-Middle)*branchSide);
        float fall=160+land.Ri(230);
        float Out(int x)
        {
            float t=(float)(fork-x)/(fork-baseX);
            return yard+.6f*(Valley(x)-Valley(fork))+riverSide*(-fall*t+56*Mathf.Sin(5*t));
        }
        farmX=baseX-32;
        int far=baseX-branchSide*(420+rnd.Ri(620));
        var field=new Lane(false,fork,far,track,Out,rutted:true);
        int gate=field.axis[baseX];
        farmZ=gate-(riverSide>0 ? 660 : -100);
        var farm=new Lane(true,gate,gate-riverSide*660,track,_=>baseX,rutted:true);

        // Две тропы резервируем до роста уличной сети.
        int landing=Middle+branchSide*(380+rnd.Ri(800));
        int from=old.axis[landing];
        float Down(int z) => landing+55*Mathf.Sin((z-from)*.006f);
        int to=from;
        while (true)
        {
            int x=Mathf.RoundToInt(Down(to+riverSide));
            if (riverSide*(channel[x]-to)-banks[x]<42) break;
            to+=riverSide;
        }
        pierX=Mathf.RoundToInt(Down(to));
        pierZ=channel[pierX]-riverSide*banks[pierX];
        var path=new Lane(true,from,pierZ-8*riverSide,5,z=>Down(riverSide*(z-to)>0 ? to : z));

        pondX=Middle+branchSide*(1250+rnd.Ri(1350));
        pondZ=old.axis[pondX]-riverSide*(410+land.Ri(541));
        int px=pondX,shore=pondZ+riverSide*Mathf.RoundToInt(pondDepth*.92f);
        var pondPath=new Lane(true,shore,old.axis[px],5,
            z=>px+48*Mathf.Sin((z-shore)*Mathf.PI/(old.axis[px]-shore)));

        var roads=new List<Lane>{main,old,field,farm};
        int crossX=old.start;
        while (crossX<old.end && crossX<main.axis[old.axis[crossX]]) crossX++;
        junctions.Add(new Junction(0,1,old.Point(crossX,old.axis[crossX])));
        junctions.Add(new Junction(0,2,field.Point(fork,yard)));
        junctions.Add(new Junction(2,3,farm.Point(gate,baseX)));
        GrowRoads(roads,path,pondPath);
        roads.Add(path);
        roads.Add(pondPath);
        return roads.ToArray();
    }

    readonly struct Site
    {
        internal readonly Plot plot;
        internal readonly Common place;
        internal readonly Lane unpaved;
        internal readonly TurnCell turn;
        internal readonly int street,clearance,track,crop,pavedEdge;
        internal readonly bool asphalt,field;
        internal bool DirtRoad => track<=0;
        internal Site(VillagePlan plan,int x,int z)
        {
            pavedEdge=plan.lanes[0].Edge(x,z);
            asphalt=pavedEdge<=0;
            track=int.MaxValue;
            unpaved=null;
            for (int i=1;i<plan.lanes.Length;i++)
            {
                int edge=plan.lanes[i].Edge(x,z);
                if (edge>=track) continue;
                track=edge;
                unpaved=plan.lanes[i];
            }
            turn=track<=20 ? plan.TurnAt(x,z) : default;
            if (turn.weight>0)
            {
                float fade=Mathf.SmoothStep(1,0,Math.Max(0,turn.edge-2)/5);
                track=Mathf.RoundToInt(Mathf.Lerp(track,turn.edge,turn.weight*fade));
            }
            // Скруглённые раструбы примыканий. Слой подсыпки повторяет
            // высоту откоса, а на самом асфальте край остаётся прямым.
            if (pavedEdge>0 && pavedEdge<16 && track<16 && unpaved.tracks!=null)
                track-=Flare(pavedEdge,16);
            clearance=Math.Min(Math.Min(pavedEdge,track)-6,Math.Max(Math.Abs(x-plan.FarmX-138)-138,Math.Abs(z-plan.FarmZ-278)-282));
            place=plan.CommonAt(x,z,ref clearance);
            plot=plan.FindPlot(x,z,ref clearance,out street);
            crop=clearance>16 ? plan.Field(x,z) : 0;
            field=crop!=0;
        }
    }

    readonly float groveScale,forestThreshold,clearingRadius,relief;
    readonly (int x,int z,int w,int h,float slope,int crop)[] fields;

    // Пашни тянутся вдоль доступных проездов. Отступы от воды и дворов
    // общие для обзорной карты и для клеток мира.
    (int,int,int,int,float,int)[] PlanFields(SimRandom rnd)
    {
        var result=new (int,int,int,int,float,int)[4+rnd.Ri(6)];
        for (int i=0;i<result.Length;i++)
        {
            var road=lanes[i==0 ? 2 : rnd.Ri(RoadCount)];
            int s=road.start+rnd.Ri(road.end-road.start);
            if (road==lanes[0]) s=Road-riverSide*(700+rnd.Ri(1800));
            int gap=440+rnd.Ri(530);
            int side=road==lanes[1] ? -riverSide : rnd.Ri(2)*2-1;
            var p=road.Point(s,road.axis[s]+gap*side);
            int length=430+rnd.Ri(510),width=210+rnd.Ri(260);
            result[i]=(p.x,p.z,road.vertical ? width : length,road.vertical ? length : width,
                rnd.Rf()*.6f-.3f,1+rnd.Ri(3));
        }
        return result;
    }

    int Field(int x,int z)
    {
        if (PondRadiusSquared(x,z)<2 || Math.Abs(z-channel[x])<banks[x]+100) return 0;
        float edge=0;
        bool sampled=false;
        foreach (var p in fields)
        {
            int u=x-p.x,v=z-p.z;
            if (Math.Abs(u)>p.w+120 || Math.Abs(v)>p.h+380) continue;
            if (!sampled)
            {
                edge=Mathf.PerlinNoise(x*.003f,z*.003f+noise)-.5f;
                sampled=true;
            }
            float dx=(u+edge*180)/p.w,dz=(v+u*p.slope+edge*120)/p.h;
            if (dx*dx*dx*dx+dz*dz*dz*dz<1) return p.crop;
        }
        return 0;
    }

    static int Furrow(int x,int z,int crop) => crop switch
    {
        1=>x+z/5,
        2=>z-x/6,
        _=>x-z/3
    };

    float PondRadiusSquared(int x,int z)
    {
        float dx=(x-pondX)/(float)pondWidth,dz=(z-pondZ)/(float)pondDepth;
        return dx*dx+dz*dz;
    }

    bool Forest(int x,int z,Site site)
    {
        int shore=Math.Abs(z-channel[x])-banks[x];
        if (site.clearance<=7 || site.field || shore<10 || PondRadiusSquared(x,z)<1.15f) return false;
        if (shore<60 && Mathf.PerlinNoise(x*.012f,noise+z*.01f)>.51f) return true;
        float grove=Mathf.PerlinNoise(noise+x*groveScale,noise+z*groveScale);
        float edge=Mathf.PerlinNoise(noise+x*.004f,z*.004f);
        float scrub=Mathf.PerlinNoise(x*.015f,z*.015f+noise);
        float clearing=Mathf.Clamp01(1-Mathf.Sqrt((x-Middle)*(x-Middle)+(z-Road)*(z-Road))/clearingRadius);
        return .55f*grove+.30f*edge+.15f*scrub>=forestThreshold+.22f*clearing;
    }

    internal string Landmark(int x,int z)
    {
        var site=new Site(this,x,z);
        bool river=Math.Abs(z-channel[x])<=banks[x];
        if (OnBridge(x,z)) return "Мост";
        if (StationAt(x,z)) return "Трансформаторная будка";
        if (site.asphalt) return "Асфальт";
        if (Pier(x,z)) return "Мостки";
        if (site.place!=null) return site.place.Title;
        if (site.DirtRoad) return site.unpaved.tracks==null ? "Тропа" : "Просёлок";
        if (river) return "Река";
        if (PondRadiusSquared(x,z)<.72f) return "Пруд";
        if (site.field) return "Поле";
        return Forest(x,z,site) ? "Лес" : null;
    }

    // Исходная оценка для GrowRoads. Трассировка улиц и адреса зависят от неё.
    float NaturalRise(int x,int z) =>
        (Mathf.PerlinNoise(noise+x*.0012f,z*.0012f)-.5f)*relief+
        (Mathf.PerlinNoise(x*.009f,noise+z*.009f)-.5f)*6+2;

    // Одна сетка на весь забег. Шаг 8 м при размере клетки 0,25 м.
    // Крайний ряд и столбец нужны для интерполяции у границ мира.
    const int LandStep=32, LandSide=Size/LandStep+1;
    readonly float[] elevations;

    float[] PlanRelief()
    {
        // На изгибе ось и ширина русла могут измениться одновременно.
        // Расширяем только сухую пойму, чтобы её край смещался максимум
        // на две клетки за шаг. Положение воды и участков не меняется.
        Array.Copy(banks,floodplain,Size);
        for (int dir=-1;dir<=1;dir+=2)
        for (int x=dir>0 ? 1 : Size-2;(uint)x<Size;x+=dir)
        {
            int shift=Math.Abs(channel[x]-channel[x-dir]);
            floodplain[x]=Math.Max(floodplain[x],floodplain[x-dir]+shift-2);
        }

        var grid=new float[LandSide*LandSide];

        var rnd=new SimRandom((uint)seed);
        rnd.Seed(106,0);
        float angle=rnd.Rf()*Mathf.PI;
        float scale=1f/(2100+1300*rnd.Rf());
        float cos=Mathf.Cos(angle)*scale,sin=Mathf.Sin(angle)*scale;
        float valleyWidth=520+420*rnd.Rf();
        for (int j=0;j<LandSide;j++)
        for (int i=0;i<LandSide;i++)
        {
            int k=i+j*LandSide;
            int x=i*LandStep,z=j*LandStep;
            // Участки протяжённостью в сотни метров. Направление общего
            // уклона, ширина гряд и изгибы водоразделов меняются с семенем.
            float u=x*cos+z*sin, v=z*cos-x*sin;
            float bend=Mathf.PerlinNoise(47+u,noise+v)-.5f;
            float region=Mathf.PerlinNoise(noise+u+.65f*bend,19+.73f*v)-.47f;
            float fold=Mathf.PerlinNoise(31+u*2.7f,noise+v*2.1f)-.47f;
            float rise=Mathf.SmoothStep(-10,50,.39f+1.65f*region+.45f*fold);

            // Долина проходит и через застройку. Только подходы к мосту
            // должны совпасть с высотой неподвижного пролёта.
            int ix=Math.Min(x,Size-1);
            int bank=Math.Abs(z-channel[ix])-banks[ix];
            float valley=Mathf.SmoothStep(0,1,(bank-8)/valleyWidth);
            int dx=Math.Abs(x-MainX(bridgeZ))-BridgeHalfWidth-48;
            int dz=Math.Abs(z-bridgeZ)-BridgeHalfLength-32;
            float approach=Mathf.SmoothStep(0,1,Math.Max(dx,dz)/220f);
            grid[k]=Mathf.Lerp(WaterLine+2-Ground,rise,valley)*approach;
        }
        return grid;
    }

    float RegionalRise(int x,int z)
    {
        int k=x/LandStep+z/LandStep*LandSide;
        float u=x%LandStep/(float)LandStep,v=z%LandStep/(float)LandStep;
        float a=Mathf.LerpUnclamped(elevations[k],elevations[k+1],u);
        float b=Mathf.LerpUnclamped(elevations[k+LandSide],elevations[k+LandSide+1],u);
        return Mathf.LerpUnclamped(a,b,v);
    }

    // Высота дна независима от полотна. Вода проходит под настилом моста.
    int Elevation(int x,int z,Site site,out int surface)
        => Mathf.RoundToInt(SurfaceHeight(x,z,site,out surface));

    float SurfaceHeight(int x,int z,Site site,out int surface)
    {
        surface=0;
        int bank=Math.Abs(z-channel[x])-banks[x];
        if (bank<=0)
        {
            surface=WaterLine;
            return WaterLine-Math.Min(MaxRiverDepth,1-bank/4);
        }
        // Под пролётом остаётся естественное дно. У торцов насыпь
        // расширяется на ширину тротуаров, затем сужается до обочин.
        int end=Math.Abs(z-bridgeZ)-BridgeHalfLength;
        int flare=Math.Max(0,BridgeHalfWidth-lanes[0].radius-Math.Max(1,end));
        int edge=site.pavedEdge-flare;
        if (site.asphalt && end>0) return RoadDeck(x,z);
        if (edge<=12 && end>0) return GroundProfile(x,z)+RoadLift(edge);
        float radius=PondRadiusSquared(x,z);
        if (radius<=1)
        {
            int height=Mathf.RoundToInt(Ground-9+radius*9);
            if (height<Ground-2) surface=Ground-2;
            return height;
        }
        float ground=GroundProfile(x,z);
        // Уточняем берег между узлами сетки. У моста оставляем клин
        // грунта под обоими устоями, у пристани подходим к настилу вровень.
        if (bank>=40 || site.plot!=null || site.place!=null) return ground;
        int bankTop=WaterLine+Math.Max(0,Math.Abs(z-channel[x])-floodplain[x])/2;
        float abutment=Ground+RoadLift(edge)-Math.Max(0,1-end)-Math.Max(0,edge-12);
        ground=Math.Max(Math.Min(ground,bankTop),abutment);
        if (Math.Abs(x-pierX)<24)
        {
            int dz=PierOffset(z);
            int gap=Math.Max(0,Math.Abs(x-pierX)-8)+Math.Max(0,Math.Max(-dz,dz-PierReach-8));
            ground=Math.Min(ground,WaterLine+2+gap);
        }
        return ground;
    }
}
