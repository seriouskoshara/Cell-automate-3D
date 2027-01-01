using System;
using UnityEngine;

internal sealed partial class VillagePlan
{
    void Cross(int u,int v,int y,ref YardColumn c)
    {
        if (v!=0) return;
        if (u==0) c.Stack(y,y+13,steel,Finish.Brass);
        if (Math.Abs(u)<=4) c.Put(y+8,steel,Finish.Brass);
        if (Math.Abs(u)<=2)
        {
            c.Put(y+11,steel,Finish.Brass);
            c.Put(y+3+Math.Sign(u),steel,Finish.Brass);
        }
    }

    // Радиусы горизонтальных срезов луковичной главы от шейки до шпиля.
    static readonly int[] dome={10,12,14,15,16,16,16,16,16,15,15,14,13,12,11,9,8,7,5,4,3,2,2,1};
    void Church(Common place,int u,int v,ref YardColumn c)
    {
        int a=Math.Abs(u);
        bool lost=place.abandoned,red=place.design==Design.FiveDomes;
        int side=u*place.wearSide;
        float wear=VoxelRenderer.Hash(u,seed+231,v);
        var plaster=lost && VoxelRenderer.Hash(u/5,seed,v/6)<.37f ? Finish.Ash :
            red || wear<.12f ? Finish.Brick : Finish.Lime;
        var metal=lost ? Finish.Oxide : red ? Finish.Blue : Finish.Pine;
        // Каменные столбики, сохранившиеся пролёты решётки и ворота с калиткой.
        if (a>104 || v>208) return;
        if (a>=101 || v<=3 || v>=205)
        {
            if (v>3 || a>=13)
            {
                bool gate=v<=3 && a<=18;
                int along=a>=101 ? v : a;
                if (lost && (side>99 && v>=57 && v<101 || v<=3 && side<=-56 && side>=-74))
                {
                    if (wear>.25f) c.Stack(1,1+along%4,rock,Finish.Brick);
                    return;
                }
                if (gate || along%26<=3 || along>=101 && along<=104)
                {
                    int h=gate ? 22 : 14;
                    c.Stack(1,h,rock,Finish.Brick);
                    c.Stack(h,h+1,rock,Finish.Lime);
                }
                else if (a==102 || v==1 || v==206)
                {
                    c.Stack(1,2,rock,Finish.PaverDark);
                    c.Put(4,steel,Finish.CastIron);
                    c.Put(11,steel,Finish.CastIron);
                    if (along%3==0 && wear>.06f) c.Stack(3,12,steel,Finish.CastIron);
                }
                return;
            }
        }
        if (a<=9 && v<=72 || a<=84 && Math.Abs(v-31)<=5 ||
            a>=48 && a<=55 && v>=31 && v<=178 || a<52 && Math.Abs(v-178)<=4)
            if (!lost || a<=4 || wear>.48f)
                c.Put(0,rock,wear>.16f ? Finish.Paver : Finish.PaverDark);
        if (!lost) Bench(side-51,v-40,ref c);
        Bench(side+51,v-40,ref c);
        if (place.design==Design.Timber)
        {
            LogChurch(u,v,side,lost,ref c);
            return;
        }
        // Трапезная, алтарная апсида и отдельный высокий четверик над входом.
        int d=Math.Abs(v-113);
        int apse=u*u+(v-145)*(v-145);
        bool nave=a<=35 && v>=78 && v<=148;
        bool altar=v>148 && apse<=23*23;
        bool tower=a<=19 && v>=46 && v<=79;
        if (!nave && !altar && !tower && (a>38 || d>39) && (a>22 || v<43 || v>79)) return;
        if (nave || tower || altar)
        {
            c.Put(0,wood,Finish.Boards);
            int h=tower ? 53 : altar ? 29 : 39;
            bool wall=tower ? a>=17 || v<49 && a>8 :
                altar ? apse>20*20 : a>=33 || v<=80 && a>=17 || v>=146 && a>=21;
            if (wall)
            {
                int bay=Math.Abs((v-79)%23-11);
                bool window=nave && a>=33 && bay<=4;
                c.Stack(1,5,rock,Finish.Ridge);
                c.Stack(6,h,rock,plaster);
                if (window)
                {
                    c.Stack(13,30-bay*bay/4,0);
                    if (a==34)
                    {
                        if (bay==0) c.Stack(13,30,wood,Finish.Umber);
                        c.Put(22,wood,Finish.Umber);
                        if (lost && side<0) c.Stack(14+bay,16+bay,wood,Finish.Ash);
                    }
                }
                if (nave && (bay==10 || bay==11)) c.Stack(5,38,rock,Finish.Cream);
            }
            if (tower)
            {
                if (v<49 && a<=8) c.Stack(24-a*a/12,53,rock,Finish.Lime);
                c.Stack(32,34,rock,Finish.Cream);
                if (a<13 && v<=49 || a>=17 && Math.Abs(v-62)<12) c.Stack(38,49,0);
                if (!lost && a<=4 && Math.Abs(v-62)<=4)
                {
                    c.Stack(41,42,steel,Finish.Brass);
                    if (a<=3 && Math.Abs(v-62)<=3) c.Stack(43,47,steel,Finish.Brass);
                    if (u==0 && v==62) c.Stack(48,54,steel,Finish.CastIron);
                }
            }
            if (altar) c.Stack(30,32,rock,metal);
            if (a<=23 && v==143)
            {
                c.Stack(1,19,wood,Finish.Walnut);
                if (a%10<=2) c.Stack(6,18,wood,Finish.Brass);
            }
            if (a>=22 && a<=28 && v>=94 && v<=128 && v%14==0) c.Stack(1,5,wood,Finish.Oak);
        }
        if (a<=38 && d<=39)
        {
            int r=Math.Max(a,d);
            int roof=42+(38-r)/2;
            // Обвал на одном скате открывает обрешётку и часть зала.
            bool gap=lost && side>=19 && side<=36 && Math.Abs(v-113)<10+(side/4)%4;
            if (!gap)
            {
                c.Stack(39,41,rock,Finish.Cream);
                c.Stack(roof-1,roof,steel,wear<.08f ? Finish.Oxide : metal);
            }
            else if (v%6==0) c.Stack(roof-2,roof-1,wood,Finish.Umber);
            int rr=u*u+d*d;
            if (rr<=12*12) c.Stack(53,66,rock,rr>=100 && (a+d)%3==0 ? Finish.Cream : Finish.Lime);
            if (rr<=16*16)
                for (int i=0;i<dome.Length;i++)
                    if (rr<=dome[i]*dome[i]) c.Put(67+i,steel,a%5==0 && !lost ? Finish.Teal : metal);
            Cross(u,v-113,91,ref c);
            if (red)
            {
                int dx=a-24,dz=d-24,corner=dx*dx+dz*dz;
                if (corner<=25) c.Stack(roof,60,rock,Finish.Cream);
                if (corner<=64)
                    for (int i=0;i<dome.Length;i+=2)
                        if (corner*4<=dome[i]*dome[i]) c.Put(61+i/2,steel,lost ? Finish.Ridge : Finish.Brass);
                if (corner==0) c.Stack(73,80,steel,Finish.Brass);
                if (dz==0 && Math.Abs(dx)<=2) c.Put(77,steel,Finish.Brass);
            }
        }
        if (a<=22 && v>=43 && v<=81)
        {
            int edge=Math.Max(a,Math.Abs(v-62));
            c.Stack(53,55,rock,Finish.Cream);
            int roof=56+22-edge;
            c.Stack(roof-1,roof,steel,metal);
            if (!lost) Cross(u,v-62,79,ref c);
        }
    }

    // Сельская шатровая церковь. Звонница стоит во дворе на четырёх столбах.
    void LogChurch(int u,int v,int side,bool lost,ref YardColumn c)
    {
        int a=Math.Abs(u),d=Math.Abs(v-116);
        int bell=Math.Max(Math.Abs(side+76),Math.Abs(v-96));
        if (bell<=16)
        {
            if (Math.Abs(side+76) is >=10 and <=12 && Math.Abs(v-96) is >=10 and <=12)
                c.Stack(1,36,wood,Finish.Log);
            c.Stack(36,37,wood,Finish.Ash);
            c.Stack(38+16-bell,39+16-bell,wood,Finish.Ridge);
            if (!lost)
            {
                if (bell<=4) c.Stack(23,24,steel,Finish.Brass);
                if (bell<=3) c.Stack(25,30,steel,Finish.Brass);
                if (bell==0) c.Stack(31,35,steel,Finish.CastIron);
            }
            return;
        }
        var woodwork=lost ? Finish.Ash : Finish.Log;
        if (v>=44 && v<80 && a<=21)
        {
            if (a<=18 && v>=47)
            {
                c.Put(0,wood,Finish.Boards);
                if (a>=16 || v<=49 && a>8) c.Stack(1,25,wood,woodwork);
                if (v<=49 || v>=77) c.Stack(22,36-a/2,wood,woodwork);
            }
            c.Stack(36-a/2,37-a/2,wood,lost ? Finish.Umber : Finish.Pine);
        }
        // Восьмигранный сруб с прирубом и узкими окнами.
        int r=Math.Max(Math.Max(a,d),(a+d)*5/7);
        if (r>40) return;
        if (r<=36)
        {
            c.Put(0,wood,Finish.Oak);
            if (r>=34 && !(v<=83 && a<=9))
            {
                c.Stack(1,4,rock,Finish.PaverDark);
                c.Stack(5,37,wood,woodwork);
                if (a>=34 && Math.Abs(d-8)<=4)
                {
                    c.Stack(12,26,0);
                    if (a==35)
                    {
                        if (d==8) c.Stack(12,26,wood,Finish.Cream);
                        c.Put(21,wood,Finish.Cream);
                        if (lost) c.Stack(13,16,wood,Finish.Umber);
                    }
                }
            }
            if (v==145 && a<=17) c.Stack(1,18,wood,Finish.Walnut);
        }
        int roof=38+(40-r)/2;
        if (!lost || side<19 || d>10 || v%7==0)
            c.Stack(roof-1,roof,wood,lost ? Finish.Ash : Finish.Pine);
        if (r>18) return;
        c.Stack(roof,59,wood,woodwork);
        c.Stack(60+(18-r)*2,62+(18-r)*2,wood,lost ? Finish.Ridge : Finish.Teal);
        if (r<=5) c.Stack(94,99,steel,lost ? Finish.Oxide : Finish.Brass);
        Cross(u,v-116,100,ref c);
    }
}
