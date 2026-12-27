using System;

// Следы прежних хозяев на контрольной улице. У техники сняты детали,
// проход к сараю по оси калитки остаётся свободен.
internal sealed partial class VillagePlan
{
    bool ControlDetail(Plot p,int u,int d,int v,byte[] ids,int at)
    {
        int lot=p.farm.lot;
        void Set(int y,byte id)=>ids[at+((Ground+y)<<8)]=id;
        int x=u-9;
        if(lot==3 && Math.Abs(x)<=2 && Math.Abs(d-43)<=7)
        {
            int z=d-43;
            int rim=(Math.Abs(z)-5)*(Math.Abs(z)-5);
            if(x==0)
            {
                for(int h=-2;h<=2;h++) if(rim+h*h is >=2 and <=5) Set(3+h,steel);
                for(int h=3;h<=5;h++) if(Math.Abs(z)<=4 || z==5) Set(h,steel);
                if(z>=-4 && z<=0) Set(6,wood);
                if(z>=1 && z<=3) Set(6,paint);
                if(z==5) { Set(6,steel);Set(7,steel); }
            }
            if(z==5) Set(8,steel);
            if(x==1 && z==-1) for(int h=1;h<=3;h++) Set(h,steel);
            return true;
        }
        if(lot==11 && Math.Abs(x)<=5)
        {
            bool first=d<71;
            int z=d-(first?53:88);
            if(Math.Abs(z)>12) return false;
            bool arch=Math.Abs(x)>=4 && Math.Abs(Math.Abs(z)-8)<=2;
            if(Math.Abs(x)==3 && Math.Abs(z)==8)
                for(int h=1;h<4;h++) Set(h,rock);
            if(!arch) Set(4,steel);
            bool edge=Math.Abs(x)==5 || Math.Abs(z)==12;
            if(edge && !arch && !(x==5 && Math.Abs(z)<4))
                for(int h=5;h<=7;h++) Set(h,steel);
            if((Math.Abs(x)==4 && Math.Abs(z)==5) || (x==-4 && z==0))
                for(int h=5;h<=11;h++) Set(h,steel);
            if(first && Math.Abs(x)<=4 && Math.Abs(z)<=5) Set(11,steel);
            if(z<=-6 && z>=-10 && Math.Abs(x)<4 && first) Set(6,wood);
            return true;
        }
        if(lot==12 && Math.Abs(p.start+u-p.Door)<=5 && v>=23 && v<=29)
        {
            for(int y=1;y<=4+(u*5+v*3)%5;y++) Set(y,y%3==0?rock:wood);
            return true;
        }
        return false;
    }
}
