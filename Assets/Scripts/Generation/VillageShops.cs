using System;
using UnityEngine;

internal sealed partial class VillagePlan
{
    // Семь строк на букву. Вывеска выложена окрашенными клетками на фасаде.
    static readonly byte[] groceries={
        31,17,17,17,17,17,17, 30,17,17,30,16,16,16, 14,17,17,17,17,17,14,
        14,10,10,10,10,31,17, 17,17,17,15,1,1,14, 17,18,20,24,20,18,17,
        31,4,4,4,4,4,4, 17,17,17,29,21,21,29
    };

    static readonly byte[] kioskSign={
        7,9,9,9,9,9,17, 14,17,17,31,17,17,17, 30,17,17,30,17,17,30,
        17,18,20,24,20,18,17, 14,17,17,31,17,17,17
    };
    static readonly byte[] cooperativeSign={
        15,16,16,16,16,16,15, 31,16,16,30,16,16,31, 7,9,9,9,9,9,17,
        16,16,16,30,17,17,30, 31,17,17,17,17,17,17, 14,17,17,17,17,17,14
    };

    void Shop(Common place,int u,int v,ref YardColumn c)
    {
        bool kiosk=place.design==Design.Kiosk,coop=place.design==Design.Cooperative;
        bool lost=place.abandoned;
        int a=Math.Abs(u),front=place.ShopFront,along=v-front;
        int width=kiosk ? 36 : coop ? 61 : 52;
        int depth=kiosk ? 46 : coop ? 72 : 64;
        int d=Math.Abs(along-depth/2);
        int damaged=u*place.wearSide;
        bool mottled=VoxelRenderer.Hash((u+80)/5,seed,v/6)<.35f;
        var boards=lost ? Finish.Ash : kiosk ? Finish.Blue : Finish.Sage;
        var trim=lost ? Finish.Umber : coop ? Finish.Wine : Finish.Pine;
        // Крыльцо у лавки деревянное, у кирпичного сельпо широкая разгрузочная площадка.
        if (along<0 && (a<=width-10 || a<=width+7 && along>=-18) && (!lost || a<=5 || !mottled))
        {
            if (kiosk && along>=-17) c.Put(0,wood,v%6==0 ? Finish.Umber : Finish.Boards);
            else c.Put(0,rock,(u+84)%14==0 || v%9==0 ? Finish.Ridge : Finish.Paver);
        }
        if (!lost) Bench(u+width,along+7,ref c);
        if (u>=width-13 && u<=width+2 && along>=-14 && along<=-5)
        {
            int h=lost ? 3 : u>width-6 ? 6 : 12;
            c.Stack(1,h,wood,lost ? Finish.Ash : Finish.Oak);
            if (along==-14)
                for (int y=3;y<h;y+=6) c.Put(y,wood,Finish.Umber);
        }

        int canopy=kiosk ? 33 : coop ? 48 : 37;
        if (a<=canopy && along>=-15 && along<=-1)
        {
            bool support=a==canopy-2 || coop && a==18;
            if (support && along==-14)
                c.Stack(1,lost && damaged>0 ? 8 : 21,coop ? rock : steel,lost ? Finish.Oxide : Finish.Lime);
            if (!lost || damaged<=-7)
            {
                int y=coop ? 22 : 21+(along+15)/5;
                var stripe=(u+canopy)/5%2==0 ? Finish.Wine : Finish.Cream;
                c.Stack(y,y+1,coop ? rock : steel,lost ? Finish.Oxide : coop ? Finish.Lime : kiosk ? Finish.Blue : stripe);
            }
        }
        if (a<width && along==-1)
        {
            var sign=kiosk ? kioskSign : coop ? cooperativeSign : groceries;
            c.Stack(24,33,wood,lost && mottled ? Finish.Ash : trim);
            int k=u+sign.Length/7*3-1;
            if (k>=0 && k/6<sign.Length/7 && k%6<5 && (!lost || (k/6+place.wearSide)%3!=0))
                for (int y=0;y<7;y++)
                    if ((sign[k/6*7+y] & (16>>(k%6)))!=0) c.Put(32-y,wood,lost ? Finish.Lime : Finish.Cream);
        }
        if (a>width+3 || along< -3 || along>depth+3) return;
        bool wall=a>=width-2 || along<=2 || along>=depth-2;
        if (a<=width && along>=0 && along<=depth)
        {
            c.Put(0,kiosk ? wood : rock,lost ? Finish.Dust : kiosk ? Finish.Boards : Finish.Linoleum);
            if (wall)
            {
                if (along>2 || a>7)
                {
                    c.Stack(1,5,rock,Finish.PaverDark);
                    c.Stack(6,23,coop ? rock : wood,coop ? Finish.Brick : kiosk ? Finish.Log : boards);
                    if (a>=width-3 && !coop) c.Stack(6,23,wood,trim);
                }
                c.Stack(24,34,coop ? rock : wood,coop ? Finish.Lime : boards);
                int window=a-place.WindowStart;
                if (along<=2 && window>=0 && window<2*place.WindowHalf+2)
                {
                    c.Stack(9,20,0);
                    if (along==0)
                    {
                        if (window==place.WindowHalf || window==place.WindowHalf+1) c.Stack(9,20,wood,Finish.Cream);
                        if (lost)
                        {
                            // Одна витрина заколочена, у второй осталась косая распорка.
                            if (damaged>0)
                            {
                                c.Stack(10,12,wood,Finish.Ash);
                                c.Stack(16,18,wood,Finish.Umber);
                            }
                            else c.Stack(9+window/3,11+window/3,wood,Finish.Ash);
                        }
                    }
                    c.Put(8,wood,Finish.Cream);
                }
            }
            else
            {
                int counter=kiosk ? 28 : 35;
                if (along>=counter && along<=counter+6 && u>=5-width && u<=width-22)
                {
                    c.Stack(1,9,wood,lost ? Finish.Ash : Finish.Teal);
                    c.Put(10,wood,lost ? Finish.Oak : Finish.Cream);
                    if (!lost && u>=3 && u<=10 && along>=counter+2) c.Stack(11,14,steel,Finish.Ash);
                }
                if (along>=depth-10 && a<=width-8 || !kiosk && a>=width-9 && along>=11 && along<=31)
                {
                    for (int y=2;y<=22;y+=5)
                    {
                        if (lost && y>8 && damaged>0) break;
                        c.Put(y,wood,lost ? Finish.Ash : Finish.Oak);
                        if (!lost && VoxelRenderer.Hash(u/4,seed+y,v/4)<.28f) c.Stack(y+1,y+3,wood,Finish.Ochre);
                    }
                    if (along==depth-3 || a==width-3) c.Stack(1,22,wood,Finish.Walnut);
                }
            }
        }

        // Разные профили кровли. В прорехе видны поперечные балки.
        int roof=coop ? 36 : kiosk ? 35+(width+3-a)/2 : 35+(depth/2+3-d)/3;
        if (wall && a<=width && along>=0 && along<=depth)
            c.Stack(34,roof-1,coop ? rock : wood,coop ? Finish.Brick : boards);
        bool gap=lost && damaged>=7 && damaged<width-6 && Math.Abs(along-depth/2)<10+(a/6)%3;
        if (gap)
        {
            if (a%8==0) c.Stack(roof-1,roof,wood,Finish.Umber);
        }
        else c.Stack(roof-1,roof,coop ? rock : steel,coop ? Finish.Tar :
            lost || mottled ? Finish.Oxide : kiosk ? Finish.Teal : Finish.Slate);
        if (coop && (a>=width+1 || along<=-1 || along>depth)) c.Stack(37,39,rock,Finish.Lime);
    }
}
