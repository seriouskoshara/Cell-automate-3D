using System;
using System.Collections.Generic;
using UnityEngine;

internal sealed partial class VillagePlan
{
    enum Obstacle { None, Pit, Boulder, Bush }

    struct TrackSection
    {
        internal float center, wheel, grade, wear, turf;
        internal Obstacle obstacle;
        internal int across, along, radius;

        // На подступах след переходит к дуге раньше, чем выравнивается
        // рельеф. Внутри развилки прямая уже не влияет на след колеса.
        internal float WheelDistance(int t,TurnCell turn) =>
            Mathf.Lerp(Math.Abs(Math.Abs(t-center)-wheel),turn.wheel,
                Mathf.SmoothStep(0,1,turn.weight/.8f));
    }

    readonly Dictionary<Vector2Int,List<(Vector3Int root,int height)>> roadShrubs=new();

    // Сначала выбираем препятствия, потом ведём обе колеи по одной траектории.
    // Дробная ось сохраняет плавность поворотов до округления высоты вокселя.
    void PlanTracks()
    {
        var random=new SimRandom((uint)seed);
        for (int i=1;i<lanes.Length;i++)
        {
            var lane=lanes[i];
            var road=lane.tracks;
            if (road==null) continue;
            random.Seed(73,i);
            float phase=noise+17*i;
            for (int s=lane.start;s<=lane.end;s++)
            {
                ref var section=ref road[s-lane.start];
                var p=lane.Point(s,lane.axis[s]);
                int clear=Math.Min(s-lane.start,lane.end-s);
                foreach (var other in lanes)
                    if (other!=lane) clear=Math.Min(clear,other.Edge(p.x,p.z)-lane.half[s]);
                section.wear=Mathf.SmoothStep(0,1,clear/16f);
                if (lane==FarmLane)
                {
                    int dz=s-FarmZ;
                    int access=Math.Min(FarmAccess(dz),Math.Abs(dz-100)-8);
                    section.wear=Math.Min(section.wear,Mathf.SmoothStep(0,1,access/14f));
                }
                // Длинные участки голого грунта между колёсами сменяются
                // дёрном. У калитки снижаем перепад, но сохраняем подход.
                section.turf=.55f*Mathf.PerlinNoise(phase+7,s*.016f)
                    +.45f*Mathf.PerlinNoise(s*.031f,phase+19);
                foreach (var plot in plots)
                    if (plot.lane==lane)
                    {
                        section.wear=Math.Min(section.wear,Mathf.SmoothStep(.6f,1,(Math.Abs(s-plot.Entrance)-9)/15f));
                        if (Math.Abs(s-plot.Entrance)<14) section.turf=Math.Max(section.turf,.52f);
                    }
                float slope=(lane.axis[Math.Min(s+5,lane.end)]-lane.axis[Math.Max(s-5,lane.start)])*.1f;
                section.wheel=playerWidth*Mathf.Sqrt(1+slope*slope);
                section.grade=5*(Mathf.PerlinNoise(phase,s*.009f)-.5f);
                section.center+=5*(Mathf.PerlinNoise(s*.023f,phase)-.5f);
            }

            // Длина манёвра ограничена расстоянием между соседними объездами.
            for (int s=lane.start+36+random.Ri(48);s<lane.end-36;s+=74+random.Ri(55))
            {
                while (s<lane.end-36 && road[s-lane.start].wear<1) s++;
                if (s>=lane.end-36) break;
                var kind=(Obstacle)(1+random.Ri(3));
                int sign=random.Ri(2)*2-1;
                int wheel=Mathf.CeilToInt(road[s-lane.start].wheel);
                int radius=kind==Obstacle.Bush ? 5 : lane.half[s]-wheel<=3 ? 2 : 2+random.Ri(2);
                int offset=kind==Obstacle.Bush ? lane.half[s]+1 : Math.Min(wheel+radius-1,lane.half[s]-radius);
                int t=lane.axis[s]+sign*offset;
                if (kind==Obstacle.Bush) AddShrub(lane.Point(s,t),5+random.Ri(6));
                int reach=23+random.Ri(13);
                for (int d=-reach;d<=reach;d++)
                {
                    ref var section=ref road[s+d-lane.start];
                    float bend=Mathf.SmoothStep(1,0,Math.Abs(d)/(float)reach);
                    float avoid=section.wheel+radius+2-offset;
                    float target=lane.axis[s+d]-sign*Math.Max(1.5f,avoid);
                    section.center=Mathf.Lerp(section.center,target,bend);
                    if (Math.Abs(d)>radius*2) continue;
                    section.obstacle=kind;
                    section.along=d;
                    section.across=t;
                    section.radius=radius;
                }
            }

            for (int s=lane.start;s<=lane.end;s++)
            {
                ref var section=ref road[s-lane.start];
                float room=Math.Max(0,lane.half[s]-section.wheel-1);
                float delta=section.center-lane.axis[s];
                // Тропа исключает препятствия, но не стирает обе колеи улицы.
                if (lane==lanes[1] && Math.Min(BankPath.Edge(s,lane.axis[s]),PondPath.Edge(s,lane.axis[s]))<32)
                    section.wear=Math.Max(.64f,section.wear);
                section.center=lane.axis[s]+Math.Clamp(delta,-room,room)*section.wear;
            }
        }
    }

    // Линзы грунта продолжаются от дороги к въездам через границы колонок.
    // В колее и ямах местами вскрывается глина, вокруг камня больше щебня.
    byte RoadSoil(int x,int z,float wear,float rubble,out byte subsoil)
    {
        float grain=Mathf.PerlinNoise(noise+x*.034f,z*.034f);
        float fine=Mathf.PerlinNoise(x*.11f,z*.11f+noise);
        float mix=.64f*grain+.36f*fine;
        float stones=Mathf.PerlinNoise(x*.061f,noise+z*.061f)+rubble;
        subsoil=mix<.45f ? clay : dirt;
        // На границе отложений земля перемежается с отдельными вкраплениями.
        float scatter=VoxelRenderer.Hash(x,seed+43,z);
        if (scatter<Mathf.SmoothStep(0,.84f,(stones-.55f)/.3f)) return gravel;
        if (mix<.32f+.075f*wear+.09f*(scatter-.5f)) return clay;
        if (mix>.68f-.055f*wear+.14f*(scatter-.5f)) return sand;
        return dirt;
    }

    static void LaySoil(byte[] ids,int top,byte cover,byte subsoil)
    {
        ids[top]=cover;
        ids[top-256]=ids[top-512]=subsoil;
    }

    // Уплотнённая подсыпка держит вес. Поверх неё рассыпан мелкий
    // щебень, отдельные камешки встречаются и за краем подсыпки.
    internal int LooseStones(int x,int y,int z,byte id)
    {
        if (y<WaterLine) return 0;
        if (id==gravel)
        {
            float patch=Mathf.PerlinNoise(noise+x*.14f,z*.14f);
            return Math.Clamp((int)(4*patch+2*VoxelRenderer.Hash(x,seed+257,z)-.45f),0,4);
        }
        if (id!=dirt && id!=clay || VoxelRenderer.Hash(x,seed+261,z)>.14f) return 0;
        var site=new Site(this,x,z);
        return site.DirtRoad || site.pavedEdge>0 && site.pavedEdge<=8 ? 1 : 0;
    }

    internal byte PebbleMaterial => rock;

    float TrackSurface(int x,int z,Site site,out byte cover,out byte subsoil,out bool blade)
    {
        blade=false;
        var lane=site.unpaved;
        int s=lane.S(x,z),t=lane.T(x,z);
        if (lane.tracks==null)
        {
            var footing=TrailSurface(lane,x,z);
            blade=footing!=Footing.Trodden;
            cover=RoadSoil(x,z,.35f,0,out subsoil);
            if (blade) cover=dirt;
            return 0;
        }
        s=Math.Clamp(s,lane.start,lane.end);
        ref readonly var section=ref lane.tracks[s-lane.start];
        float offset=Math.Abs(t-section.center);
        float blend=site.turn.weight;
        float wheel=section.WheelDistance(t,site.turn);
        float traffic=Mathf.Lerp(section.wear,.8f,blend);
        float soil=Mathf.PerlinNoise(x*.049f+noise,z*.049f);
        float scatter=VoxelRenderer.Hash(x,seed,z);
        float edge=Mathf.SmoothStep(0,1,-site.track/4f);
        // Оба колеса катятся по одному продольному профилю. Отдельные
        // камешки меняют цвет грунта, но не высоту целого вокселя.
        float relief=section.grade*edge*(1-blend);
        float shape=0;
        if (section.obstacle is Obstacle.Pit or Obstacle.Boulder)
        {
            float u=(t-section.across)/(float)section.radius;
            float v=section.along/(section.radius*1.6f);
            shape=1-u*u-v*v+(scatter-.5f)*.24f;
        }
        float wear=Mathf.SmoothStep(1,0,wheel/2.5f)*traffic;
        if (section.obstacle==Obstacle.Pit && shape>0) wear=1;
        float rubble=section.obstacle==Obstacle.Boulder ? .22f*Mathf.Clamp01(1+shape*.4f) : 0;
        float apron=Mathf.Clamp01(1-site.pavedEdge/14f);
        cover=RoadSoil(x,z,wear,rubble+apron*.26f,out subsoil);
        if (apron>.65f && scatter<apron) cover=gravel;
        // Две непрерывные продавленные полосы и пологие края следа.
        float softness=Mathf.PerlinNoise(noise+z*.032f,x*.032f);
        if (cover==gravel) softness*=.55f;
        else if (cover==clay) softness*=.8f;
        else if (cover==sand) softness=Mathf.Lerp(softness,1,.28f);
        float tread=.78f+.54f*softness;
        float contact=1-Mathf.SmoothStep(0,1,(wheel-tread+.35f)/.92f);
        float depth=contact*(1+Mathf.SmoothStep(0,1,(softness-.62f)/.28f));
        // Перед двором сглаживаем продольный уклон сильнее, чем отпечаток шин.
        // Невысокий гребень грунтовки. На съезде с шоссе оставляем
        // только уклон готовой насыпи, без ям и двойной ступени.
        // Округляем один раз вместе со склоном, чтобы изменения рельефа
        // и глубины колеи не складывались в двойную ступень.
        float h=(edge+relief*traffic-depth)*traffic;
        if (site.pavedEdge<=10) { cover=gravel; return 0; }

        if (shape>0)
        {
            if (section.obstacle==Obstacle.Pit)
            {
                h-=2.2f*shape;
                if (shape>.48f) cover=subsoil;
            }
            else
            {
                cover=rock;
                h+=2.6f*shape;
            }
        }
        else if (wheel>tread+.5f)
        {
            // Сначала вытаптывают середину, затем края. На развилке
            // остаются островки травы между дугами, по которым едут.
            float margin=1.04f+1.6f*(soil-.5f)+.52f*(scatter-.5f);
            bool ridge=offset<section.wheel && blend<.5f;
            float grassiness=section.turf+.32f*(soil-.5f)+.11f*(scatter-.5f);
            float scuff=Mathf.Clamp01(1-traffic*1.65f);
            blade=wheel>tread+margin+scuff*(ridge ? 3 : 1.3f) &&
                (!ridge || grassiness>.34f) && (traffic>.12f || site.track>=-1);
            if (blade && lane==lanes[1] && !ridge)
            {
                var path=(t-section.center)*riverSide>0 ? BankPath : PondPath;
                if (path.Edge(x,z)<=0 && TrailSurface(path,x,z)==Footing.Trodden) blade=false;
            }
            if (blade) cover=dirt;
        }
        // На самой кромке след сходит на нет перед нетронутой обочиной.
        return site.track==0 ? Mathf.Clamp(h,-.75f,.75f) : h;
    }

    // Укатанная земля в следе темнее рыхлой обочины. Цвет идёт по оси
    // колеса и сохраняет пятна песка и камня на грунтовке.
    internal bool InRut(int x,int z)
    {
        var turn=TurnAt(x,z);
        if (turn.weight>0)
        {
            var road=new Site(this,x,z).unpaved;
            if (road.tracks==null) return false;
            int s=Math.Clamp(road.S(x,z),road.start,road.end);
            ref readonly var section=ref road.tracks[s-road.start];
            return section.WheelDistance(road.T(x,z),turn)<1.15f;
        }
        foreach(var lane in lanes)
        {
            if(lane.tracks==null) continue;
            int s=lane.S(x,z);
            if(s<lane.start || s>lane.end) continue;
            ref readonly var section=ref lane.tracks[s-lane.start];
            if(section.wear<.5f) continue;
            float offset=Math.Abs(lane.T(x,z)-section.center);
            if(Math.Abs(offset-section.wheel)<1.15f) return true;
        }
        return false;
    }

    // У асфальта щебёночная обочина. Вдоль просёлка трава у колеи
    // переходит в траву двора без ещё одной полосы земли по краю.
    void Verge(byte[] ids,int top,int x,int z,Site site,out float neglect)
    {
        neglect=0;
        var plot=site.plot;
        bool paved=site.pavedEdge<=7 || site.pavedEdge<site.track;
        int edge=Math.Min(site.track,site.pavedEdge);
        float fringe=edge+3*(Mathf.PerlinNoise(noise+x*.09f,z*.09f)-.5f);
        float shoulder=site.pavedEdge+3.6f*(Mathf.PerlinNoise(x*.046f,noise+z*.046f)-.5f);
        if (paved && (site.pavedEdge<=4 || shoulder<6.5f))
        {
            byte cover=RoadSoil(x,z,0,.12f,out byte subsoil);
            if (site.pavedEdge<=4 || VoxelRenderer.Hash(x,seed+63,z)<(6.6f-shoulder)*.45f) cover=gravel;
            else if (cover==dirt) neglect=.13f;
            LaySoil(ids,top,cover,subsoil);
        }
        else
        {
            float reach=Mathf.Clamp01((fringe-(paved ? 8 : 4))/10f);
            float idle=plot==null ? .57f : plot.house.condition switch
            {
                HousePlan.Condition.InUse=>.32f, HousePlan.Condition.Empty=>.58f, _=>.85f
            };
            neglect=Mathf.Lerp(.16f,idle,reach);
            if (plot!=null)
                neglect=GrowthOnPath(plot.SurfaceAt(plot.lane.S(x,z)-plot.start,site.street-plot.lane.front),neglect);
        }
    }

    void AddShrub(Vector3Int root,int height)
    {
        int reach=height<=4 ? 2 : 5;
        for (int z=(root.z-reach)>>4;z<=(root.z+reach)>>4;z++)
        for (int x=(root.x-reach)>>4;x<=(root.x+reach)>>4;x++)
        {
            var key=new Vector2Int(x,z);
            if (!roadShrubs.TryGetValue(key,out var list)) roadShrubs.Add(key,list=new());
            list.Add((root,height));
        }
    }

    void PlanLowShrubs()
    {
        // Кусты у объездов выбраны до установки дворовых площадок.
        foreach (var list in roadShrubs.Values)
        for (int i=0;i<list.Count;i++)
        {
            var (root,height)=list[i];
            root.y=WalkHeight(root.x,root.z);
            list[i]=(root,height);
        }
        var random=new SimRandom((uint)seed);
        for (int i=1;i<lanes.Length;i++)
        {
            var lane=lanes[i];
            if (lane.tracks==null) continue;
            random.Seed(79,i);
            for (int s=lane.start+38;s<lane.end-38;s+=29+random.Ri(51))
            {
                ref readonly var section=ref lane.tracks[s-lane.start];
                if (section.wear<1 || section.obstacle!=Obstacle.None || section.turf<.41f) continue;
                int side=random.Ri(3)-1;
                var p=lane.Point(s,Mathf.RoundToInt(section.center+side*(section.wheel+3.6f)));
                var site=new Site(this,p.x,p.z);
                if (site.unpaved!=lane || site.turn.weight>0 || site.pavedEdge<=16) continue;
                float h=SurfaceHeight(p.x,p.z,site,out int wet);
                if (wet!=0) continue;
                if (site.DirtRoad)
                {
                    h+=TrackSurface(p.x,p.z,site,out _,out _,out bool blade);
                    if (!blade) continue;
                }
                p.y=Mathf.RoundToInt(h);
                AddShrub(p,(side==0 ? 2 : 3)+random.Ri(2));
            }
        }
    }

    void RoadShrubs(WorldColumn c,TreeGenerator trees)
    {
        if (!roadShrubs.TryGetValue(new Vector2Int(c.x,c.z),out var list)) return;
        foreach (var (root,height) in list)
            trees.Shrub(root,height);
    }
}
