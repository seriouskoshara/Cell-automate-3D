using System.Collections.Generic;
using UnityEngine;

internal sealed partial class HousePlan
{
    // У многосекционного дома берём образцы на основной части крыши.
    internal Vector3Int RoofPoint(int i,int j)
    {
        int x=(estate?.core.width??(2*X+1))*i/4;
        int z=(estate?.core.height??(2*Z+1))*j/4;
        int y=estate==null ? Roof(z-Z) : estate.Top(x,z);
        return World(x-X,y,z-Z);
    }
}

internal sealed partial class VillageHorizon
{
    // Состояние вида сохраняется при выходе из первого лица. Для генератора
    // план остаётся неизменным, номера слотов окна здесь не хранятся.
    readonly HashSet<int> missingRoofs=new();
    HousePlan[] observed;
    int nextRoof;
    int RoofRevision { get; set; }
    internal bool RoofGone(int lot)=>missingRoofs.Contains(lot);

    // Вызывается после JoinSimulation до запуска следующего тика. Проверяем
    // максимум одну крышу. Неполные данные не меняют последний результат.
    internal void ObserveRoofs(VoxelWorld world,VillagePlan village)
    {
        if(observed!=village?.houses)
        {
            observed=village?.houses;
            missingRoofs.Clear();
            nextRoof=0;
            RoofRevision++;
        }
        if(observed==null || observed.Length==0)return;
        for(int step=0;step<Mathf.Min(8,observed.Length);step++)
        {
            int lot=nextRoof++;
            if(nextRoof==observed.Length)nextRoof=0;
            var h=observed[lot];
            if(!h.HasRoof || !world.ContainsXZ(h.center.x,h.center.z))continue;
            int intact=0;
            for(int i=1;i<=3;i++)
            for(int j=1;j<=3;j++)
            {
                var p=h.RoofPoint(i,j);
                if(!world.In(p.x,p.y,p.z) || p.y+1>=world.sy)return;
                int a=world.Idx(p.x,p.y,p.z),b=world.Idx(p.x,p.y+1,p.z);
                if(!world.chunkLoaded[world.ChunkOf(a)] || !world.chunkLoaded[world.ChunkOf(b)])return;
                if(world.g[a]!=0 || world.g[b]!=0)intact++;
            }
            // Одна пробоина и остатки крыши не должны переключать весь дом.
            if(intact<=1 && missingRoofs.Add(lot) || intact>=5 && missingRoofs.Remove(lot))
                RoofRevision++;
            return;
        }
    }
}
