using System;
using UnityEngine;

internal sealed partial class VillagePlan
{
    void Playground(Common place,int u,int v,ref YardColumn c)
    {
        int a=Math.Abs(u);
        bool lost=place.abandoned;
        var rail=lost ? Finish.Oxide : Finish.Blue;
        if (a>69 || v>118) return;
        if (v<=3 && a>12 || a>=67 || v>=116)
        {
            if (v==1 || a==68 || v==117)
            {
                int s=a==68 ? v : a;
                if (lost && (v<3 && u>28 || u< -65 && v<40 || v>115 && a<18)) return;
                c.Put(4,wood,Finish.Ash);
                if (s%3==0 && VoxelRenderer.Hash(u,seed,v)>.18f)
                    c.Stack(1,7,wood,lost ? Finish.Ash : s%2==0 ? Finish.Sage : Finish.Ochre);
            }
            return;
        }
        if (place.design==Design.Court)
        {
            SportsCourt(u,v,lost,ref c);
            return;
        }
        if (a<=(lost ? 3 : 6) && v<100 || !lost && Math.Abs(v-49)<=5 && a<51) c.Put(0,gravel,Finish.Trodden);
        if (!lost) Bench(u,v-104,ref c);
        // Песочница со стёртыми бортами.
        int rim=Math.Max(Math.Abs(u+35),Math.Abs(v-27));
        if (rim<=15)
        {
            if (rim>=14)
            {
                if (!lost || v>20 || u< -40) c.Stack(1,3,wood,lost ? Finish.Ash : rim==14 ? Finish.Ochre : rail);
            }
            else if (!lost || rim<8) c.Put(0,sand,Finish.Ochre);
        }
        if (place.design==Design.Fort)
        {
            PlayFort(u,v,lost,ref c);
            return;
        }
        // У заброшенных качелей остались обрывки цепей разной длины.
        int x=u+34,z=Math.Abs(v-80);
        if (Math.Abs(x)<=25 && z<=13)
        {
            if (z<9) c.Put(0,dirt,Finish.Dust);
            if (z<=1) c.Stack(24,25,steel,Finish.Oxide);
            if (Math.Abs(x)==24 && z<=12) c.Stack(Math.Max(1,23-2*z),25-2*z,steel,lost ? Finish.Oxide : Finish.Teal);
            int offset=Math.Abs(x);
            if (z==0 && (offset==18 || offset==5) && (!lost || x!=5))
                c.Stack(lost ? x<0 ? 13 : 19 : 6,24,steel,Finish.CastIron);
            if (!lost && offset>=4 && offset<=19 && z<=3) c.Put(6,wood,Finish.Oak);
        }
        // Горка с лестницей, площадкой наверху и загнутым краем спуска.
        int edge=Math.Abs(u-35);
        if (edge<=8 && v>=49 && v<=99)
        {
            if (v<=90)
            {
                int h=Math.Min(19,1+(v-49)/2);
                if (!lost || v<57 || v>74 || edge>=7) c.Stack(Math.Max(1,h-1),h,steel,lost ? Finish.Oxide : Finish.Zinc);
                if (edge==8) c.Stack(h,h+3,steel,Finish.Wine);
                if (edge==7 && (v==66 || v==85 || v==90)) c.Stack(1,h,steel,Finish.Oxide);
            }
            else
            {
                int h=19-2*(v-90);
                if (edge==8) c.Stack(Math.Max(1,h-2),h,steel,Finish.Blue);
                if (v%2==1) c.Put(h,steel,Finish.Ochre);
            }
            if (edge==8 && v>=83 && v<=90)
            {
                if (v==83 || v==90) c.Stack(19,28,steel,Finish.Wine);
                c.Put(28,steel,Finish.Wine);
            }
        }
        // Лесенка-рукоход на ржавых стойках.
        if (u>=17 && u<=54 && v>=19 && v<=32)
        {
            if (v==19 || v==32)
            {
                if (u==17 || u==54) c.Stack(1,20,steel,Finish.Oxide);
                c.Put(20,steel,rail);
            }
            if ((u-17)%5==0 && (!lost || u<=27)) c.Put(20,steel,lost ? Finish.Oxide : Finish.Ochre);
            if (u==17) for (int y=4;y<20;y+=4) c.Put(y,steel,Finish.Ochre);
        }
    }

    // Две башенки, переход и качалка из одной длинной доски.
    void PlayFort(int u,int v,bool lost,ref YardColumn c)
    {
        int x=Math.Abs(u),z=Math.Abs(v-78);
        int tower=Math.Abs(x-35);
        if (tower<=16 && z<=15)
        {
            bool roof=!lost || u<0;
            if (tower==11 && z==11) c.Stack(1,roof ? 36 : 19,wood,Finish.Log);
            if (tower<=13 && z<=13)
            {
                c.Stack(13,14,wood,Finish.Boards);
                if (z==12 || x==47 && z>6)
                {
                    if (tower%4==0) c.Stack(15,23,wood,lost ? Finish.Ash : Finish.Cream);
                    c.Put(23,wood,Finish.Wine);
                }
            }
            if (roof)
            {
                int h=34+(16-Math.Max(tower,z))/2;
                c.Stack(h,h+1,wood,lost ? Finish.Ash : u<0 ? Finish.Blue : Finish.Wine);
            }
        }
        if (x<=21 && z<=6 && (!lost || x>8))
        {
            c.Stack(13,14,wood,lost ? Finish.Ash : Finish.Oak);
            if (z==6)
            {
                if (x%5==0) c.Stack(15,23,wood,Finish.Boards);
                c.Put(23,wood,Finish.Ochre);
            }
        }
        if (x>=49 && x<=55 && z<=5)
        {
            int h=1+2*(55-x);
            if (z==5) c.Stack(h,h+2,steel,Finish.Oxide);
            if (x%2==1) c.Put(h,steel,Finish.Zinc);
        }
        if (Math.Abs(u-35)>21 || Math.Abs(v-26)>5) return;
        int offset=u-35;
        if (Math.Abs(offset)<=2) c.Stack(1,8,steel,Finish.Oxide);
        int board=lost ? 2 : 8+offset/4;
        if (Math.Abs(v-26)<=2 && (!lost || offset<4)) c.Stack(board-1,board,wood,lost ? Finish.Ash : Finish.Ochre);
        if (!lost && Math.Abs(offset)>=16) c.Put(board+1,wood,Finish.Blue);
    }

    void SportsCourt(int u,int v,bool lost,ref YardColumn c)
    {
        int x=Math.Abs(u),z=Math.Abs(v-60);
        bool worn=lost && Mathf.PerlinNoise((seed&511)+u*.06f,v*.06f)>.4f;
        if (x<=52 && z<=35 && !worn)
        {
            int circle=x*x+z*z;
            bool line=x==51 || z==34 || x==0 || circle>=144 && circle<169;
            c.Put(0,line ? rock : gravel,line ? Finish.Lime : Finish.Dust);
        }
        if (x>=51 && x<=61 && z<=15)
        {
            // От одних ворот на заброшенной площадке остались стойка и нижняя обвязка.
            bool broken=lost && u>0;
            if (z==15)
            {
                if (x==51) c.Stack(1,broken && v<60 ? 4 : 20,steel,lost ? Finish.Oxide : Finish.Cream);
                c.Put(1,steel,Finish.Oxide);
                if (!broken) c.Stack(1+(61-x)*2,3+(61-x)*2,steel,Finish.Oxide);
            }
            if (x==51 && !broken) c.Put(20,steel,lost ? Finish.Oxide : Finish.Cream);
            if (x==61) c.Put(1,steel,Finish.Oxide);
        }
        if (x>=13 && (!lost || u<0)) Bench(u-26*Math.Sign(u),v-102,ref c);
        if (x>=19 && x<=55 && v>=10 && v<=19)
        {
            // Цветные полукруглые бордюры вдоль поля.
            int r=(x-19)%10-4;
            if (Math.Abs(r)<=3 && v<=13)
            {
                int h=6-r*r/2;
                c.Stack(Math.Max(1,h-2),h,rock,lost ? Finish.Tar : u<0 ? Finish.Blue : Finish.Ochre);
            }
        }
    }
}
