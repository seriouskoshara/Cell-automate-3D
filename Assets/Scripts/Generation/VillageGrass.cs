using System;
using UnityEngine;
using Condition = HousePlan.Condition;

internal sealed partial class VillagePlan
{
    internal const int MaxGrassHeight=9;
    internal bool IsGrass(byte id) => id==grass;

    // У троп к воде одна неровная протоптанная середина. Кромки
    // примяты в разной степени, у настила и берега люди расходятся.
    Footing TrailSurface(Lane lane,int x,int z)
    {
        int s=Math.Clamp(z,lane.start,lane.end);
        float spread=Mathf.SmoothStep(1,0,Math.Min(s-lane.start,lane.end-s)/23f);
        float drift=2.2f*(Mathf.PerlinNoise(noise,s*.057f)-.5f);
        float width=2.25f+spread*1.5f+1.6f*(Mathf.PerlinNoise(x*.077f,noise+z*.077f)-.5f);
        float edge=Math.Abs(x-lane.axis[s]-drift)-width+.72f*(VoxelRenderer.Hash(x,seed+5,z)-.5f);
        return edge<0 ? Footing.Trodden : edge<.95f ? Footing.Pressed :
            edge<1.95f ? Footing.Brushed : Footing.Grass;
    }

    static float GrowthOnPath(Footing footing,float surrounding) => footing switch
    {
        Footing.Trodden or Footing.Pressed => .06f,
        Footing.Brushed => Math.Min(.24f,surrounding),
        _ => surrounding
    };

    // Дёрн сплошной. Куртины и отдельные пучки различаются высотой.
    void GrassClump(byte[] ids,int soil,int x,int z,float neglect)
    {
        if (ids[soil]!=dirt || ids[soil+256]!=0) return;
        float patch=Mathf.PerlinNoise(noise+x*.031f,z*.031f)-.5f;
        float tuft=Mathf.PerlinNoise(x*.139f,noise+z*.139f)-.5f;
        float growth=Mathf.Clamp01(.43f+1.6f*patch+tuft);
        float stem=VoxelRenderer.Hash(x,seed+113,z);
        int height=1+(int)(neglect*(.45f+growth*6.4f)*(.45f+.85f*stem));
        height=Math.Min(height,MaxGrassHeight);
        for (int y=1;y<=height;y++)
        {
            int i=soil+(y<<8);
            if (ids[i]!=0) break;
            ids[i]=grass;
        }
    }

    // Ветошь сохраняется среди зелёной травы. Оттенок общий по всей
    // высоте стебля, границы сухих пятен независимы от границ куртин.
    internal int GrassFinish(int x,int z)
    {
        for (int i=RoadCount;i<lanes.Length;i++)
        {
            var path=lanes[i];
            if (path.Edge(x,z)>0) continue;
            var surface=TrailSurface(path,x,z);
            if (surface==Footing.Pressed) return -(int)Finish.Pressed;
            if (surface==Footing.Brushed) return -(int)Finish.Brushed;
        }
        int clearance=int.MaxValue;
        var plot=FindPlot(x,z,ref clearance,out int street,includeShoulder:true);
        if (plot!=null)
        {
            if(plot.hasHay){
                var hay=new YardColumn(1,grass);
                if(plot.Services(plot.Local(x,z),ref hay,this)&&hay.finish==Finish.Straw)
                    return -(int)Finish.Straw;
            }
            switch (plot.SurfaceAt(plot.lane.S(x,z)-plot.start,street-plot.lane.front))
            {
                case Footing.Trodden: return -(int)Finish.Trodden;
                case Footing.Pressed: return -(int)Finish.Pressed;
                case Footing.Brushed: return -(int)Finish.Brushed;
            }
        }
        float dry=plot?.house.condition switch
        {
            Condition.InUse=>.02f, Condition.Empty=>.10f,
            Condition.Abandoned=>.18f, Condition.Ruin or Condition.Vacant=>.23f, _=>.07f
        };
        if (Math.Abs(z-channel[x])-banks[x]<24 || PondRadiusSquared(x,z)<1.2f) dry*=.25f;
        float weather=Mathf.PerlinNoise(x*.058f+noise,z*.058f)-.5f;
        float roll=VoxelRenderer.Hash(x,seed+127,z);
        if (roll<dry*Mathf.Clamp(1+5*weather,0,3))
            return -(int)(roll<dry*.55f ? Finish.Straw : Finish.Hay);
        return weather>.13f ? -(int)Finish.Olive : weather<-.11f ? -(int)Finish.Sedge : 0;
    }
}
