using System;
using System.Collections.Generic;
using UnityEngine;

internal sealed partial class VillagePlan
{
    enum Obstacle { None, Pit, Boulder, Bush }

    struct TrackSection
    {
        internal float center, wheel, grade, wear;
        internal Obstacle obstacle;
        internal int across, along, radius;
    }

    readonly List<(Vector3Int root,int height)> roadShrubs=new();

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
                    section.wear=Math.Min(section.wear,Mathf.SmoothStep(0,1,FarmAccess(s-FarmZ)/14f));
                // На въезде перепады меньше, а обочины оставляем свободными.
                foreach (var plot in plots)
                    if (plot.lane==lane)
                        section.wear=Math.Min(section.wear,Mathf.SmoothStep(.6f,1,(Math.Abs(s-plot.Entrance)-9)/15f));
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
                int offset=kind==Obstacle.Bush ? lane.half[s]+1 : wheel+radius-1;
                int t=lane.axis[s]+sign*offset;
                if (kind==Obstacle.Bush) roadShrubs.Add((lane.Point(s,t),5+random.Ri(6)));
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
                    section.across=lane.axis[s+d]+sign*offset;
                    section.radius=radius;
                }
            }

            for (int s=lane.start;s<=lane.end;s++)
            {
                ref var section=ref road[s-lane.start];
                float room=Math.Max(0,lane.half[s]-section.wheel-1);
                float delta=section.center-lane.axis[s];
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

    int TrackSurface(int x,int z,Site site,out byte cover,out byte subsoil,out bool blade)
    {
        blade=false;
        var lane=site.unpaved;
        int s=lane.S(x,z),t=lane.T(x,z);
        if (lane.tracks==null || s<lane.start || s>lane.end)
        {
            cover=RoadSoil(x,z,0,0,out subsoil);
            return 0;
        }
        ref readonly var section=ref lane.tracks[s-lane.start];
        float offset=Math.Abs(t-section.center);
        float wheel=Math.Abs(offset-section.wheel);
        float soil=Mathf.PerlinNoise(x*.049f+noise,z*.049f);
        float scatter=VoxelRenderer.Hash(x,seed,z);
        float edge=Mathf.SmoothStep(0,1,-site.track/4f);
        // Оба колеса катятся по одному продольному профилю. Отдельные
        // камешки меняют цвет грунта, но не высоту целого вокселя.
        float relief=section.grade*edge;
        float shape=0;
        if (section.obstacle is Obstacle.Pit or Obstacle.Boulder)
        {
            float u=(t-section.across)/(float)section.radius;
            float v=section.along/(section.radius*1.6f);
            shape=1-u*u-v*v+(scatter-.5f)*.24f;
        }
        float wear=Mathf.SmoothStep(1,0,wheel/2.5f)*section.wear;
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
        float h=Mathf.Round((edge+relief*section.wear)*section.wear)-depth*section.wear;
        if (site.pavedEdge<=10) { cover=gravel; return 0; }

        if (shape>0)
        {
            if (section.obstacle==Obstacle.Pit) h-=2.2f*shape;
            else
            {
                cover=rock;
                h+=2.6f*shape;
            }
        }
        else if (wheel>tread+.5f && section.wear>.6f)
        {
            float distance=Mathf.SmoothStep(0,1,(wheel-tread-.5f)/1.6f);
            float growth=offset<section.wheel ? .77f : .88f;
            blade=scatter<distance*(growth+.8f*(soil-.5f));
            if (blade) cover=dirt;
        }
        return Mathf.RoundToInt(h);
    }

    // Укатанная земля в следе темнее рыхлой обочины. Цвет идёт по оси
    // колеса и сохраняет пятна песка и камня на грунтовке.
    internal bool InRut(int x,int z)
    {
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

    bool GrassAt(int x,int z,float density)
    {
        float patch=Mathf.PerlinNoise(x*.047f,noise+z*.047f);
        return VoxelRenderer.Hash(x,seed,z)<density+1.25f*(patch-.5f);
    }

    // Кромка осыпается на обочину. У примыкания просёлка щебень заходит
    // дальше, а перед калиткой тропа постепенно расширяется к дороге.
    void Verge(byte[] ids,int top,int x,int z,Site site,out float neglect)
    {
        neglect=0;
        var plot=site.plot;
        bool paved=site.pavedEdge<site.track;
        int edge=Math.Min(site.track,site.pavedEdge);
        if (plot!=null)
        {
            var lane=plot.lane;
            int s=lane.S(x,z);
            int flare=Math.Max(0,6-edge);
            if (Math.Abs(s-plot.Entrance)<=HouseFurniture.WicketWidth/2+flare)
            {
                byte soil=RoadSoil(x,z,.7f,0,out byte subsoil);
                LaySoil(ids,top,lane==lanes[0] ? gravel : soil,subsoil);
                return;
            }
        }
        float scatter=VoxelRenderer.Hash(x,seed+57,z);
        float fringe=edge+scatter*1.6f+2*(Mathf.PerlinNoise(noise+x*.09f,z*.09f)-.5f);
        if (paved && fringe<8.5f || !paved && fringe<2.8f)
        {
            byte cover=RoadSoil(x,z,0,paved ? .18f : 0,out byte subsoil);
            if (paved && (edge<=3 || fringe<5.6f)) cover=gravel;
            LaySoil(ids,top,cover,subsoil);
            if (fringe>(paved ? 6 : 0) && GrassAt(x,z,paved ? .5f : .73f)) ids[top+256]=grass;
        }
        else
        {
            float reach=Mathf.Clamp01((fringe-(paved ? 8 : 4))/10f);
            float idle=plot==null ? .57f : plot.house.condition switch
            {
                HousePlan.Condition.InUse=>.32f, HousePlan.Condition.Empty=>.58f, _=>.85f
            };
            neglect=Mathf.Lerp(.16f,idle,reach);
        }
    }

    void RoadShrubs(WorldColumn c,TreeGenerator trees)
    {
        int x=c.x*16,z=c.z*16;
        foreach (var (root,height) in roadShrubs)
            if (root.x>=x-5 && root.x<=x+20 && root.z>=z-5 && root.z<=z+20)
                trees.Shrub(root,height);
    }
}
