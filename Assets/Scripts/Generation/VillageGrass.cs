using System;
using UnityEngine;
using Condition = HousePlan.Condition;

internal sealed partial class VillagePlan
{
    internal const int MaxGrassHeight=9;
    internal bool IsGrass(byte id) => id==grass;

    // Крупные пятна задают проплешины и высокие заросли, мелкие — пучки
    // внутри них. Разброс высоты отдельных стеблей не зависит от всхожести.
    void GrassClump(byte[] ids,int soil,int x,int z,float neglect)
    {
        if (ids[soil]!=dirt || ids[soil+256]!=0) return;
        float patch=Mathf.PerlinNoise(noise+x*.031f,z*.031f)-.5f;
        float tuft=Mathf.PerlinNoise(x*.139f,noise+z*.139f)-.5f;
        float growth=Mathf.Clamp01(.43f+1.6f*patch+tuft);
        // На скошенном участке остаётся низкий дёрн. Запущенность в первую
        // очередь меняет высоту, проплешины сохраняются на сухих пятнах.
        float cover=.68f+.12f*neglect+.36f*growth;
        if (VoxelRenderer.Hash(x,seed,z)>=cover) return;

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
        int clearance=int.MaxValue;
        var plot=FindPlot(x,z,ref clearance,out _);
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
