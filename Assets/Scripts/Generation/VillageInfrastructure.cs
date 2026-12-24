using System;

// Ответвление от улицы ведёт к хозяйственной территории за последним двором.
internal sealed partial class VillagePlan
{
    void Infrastructure(WorldColumn c)
    {
        int x0=c.x*16,z0=c.z*16;
        // Провод повторяет изгиб улицы. На ступеньке добавляем клетку,
        // чтобы соседние части соединялись гранью даже на стыке колонок.
        var list=nearby[x0/Bin+z0/Bin*Stride];
        if (list!=null)
        foreach (var plot in list)
        {
            if (plot.side<0) continue;
            var lane=plot.lane;
            int first=lane.S(x0,z0),origin=lane.T(x0,z0);
            for (int s=Math.Max(first,plot.start);s<=Math.Min(first+15,plot.end-1);s++)
            {
                int t=lane.axis[s]+25;
                bool pole=s==plot.start || s==plot.end-1 && plot.sharedDepth<0;
                if (!pole && plot.house.condition==HousePlan.Condition.Vacant) continue;
                int next=lane.axis[s+1]+25;
                for (int k=Math.Min(t,next);k<=Math.Max(t,next);k++)
                {
                    if (k<origin || k>=origin+16) continue;
                    int at=lane.vertical ? (s-first)*16+k-origin : (k-origin)*16+s-first;
                    if (pole && t==k)
                        for (int y=1;y<=24;y++) c.ids[at+((Ground+y)<<8)]=wood;
                    else c.ids[at+((Ground+23)<<8)]=rock;
                }
            }
        }
        int end=FarmX;
        if (x0+15<end+44 || x0>end+170 || z0+15<FarmZ+32 || z0>FarmZ+365) return;
        for (int at=0;at<256;at++)
        {
            int dx=x0+(at&15)-end,dz=z0+(at>>4)-FarmZ;
            void Put(int y,byte id) => c.ids[at+((Ground+y)<<8)]=id;
            if (dx<44 || dx>170 || dz<32 || dz>365) continue;
            Put(1,0);
            // Остановка у поворота, затем мастерская, склад и разобранная ферма.
            if (dz<=48 && dx<=57)
            {
                if (dx==57 || dz==32 || dz==48)
                    for (int y=1;y<=15;y++) Put(y,wood);
                else if (dx>=54) for (int y=1;y<=3;y++) Put(y,wood);
                Put(16,rock);
                continue;
            }
            int building=(dz-65)/100;
            int local=dz-65-building*100;
            if (local<0 || local>78) continue;
            if (dx<80)
            {
                if (Math.Abs(local-39)<=11) Put(0,rock);
                continue;
            }
            Put(0,rock);
            bool doorway=dx==80 && Math.Abs(local-39)<=11;
            bool post=(dx-80)%15==0 && local%39==0;
            bool outer=dx==80 || dx==170 || local==0 || local==78;
            if (outer || post)
            {
                int height=building==2 && dx>110 ? 4 : 20;
                for (int y=1;y<=height;y++)
                    if (!doorway || y>=18) Put(y,post ? wood : rock);
            }
            else if (local<15 || local>63)
            {
                // Верстаки, штабеля и уцелевшие перегородки стойл.
                int height=building switch { 0=>4,1=>8,_=>5 };
                bool occupied=building switch { 0=>dx%26<18,1=>dx%16<11,_=>dx%10==0 };
                if (occupied) for (int y=1;y<=height;y++) Put(y,wood);
            }
            if (building!=2 || dx<=110) Put(21,building==0 ? rock : wood);
        }
    }
}
