using System;

// Следы прежних хозяев на контрольной улице. У техники сняты детали,
// проход к сараю по оси калитки остаётся свободен.
internal sealed partial class VillagePlan
{
    bool ControlDetail(Plot p,int u,int d,int v,ref YardColumn c)
    {
        int lot=p.farm.lot;
        int x=u-9;
        if(lot==3 && Math.Abs(x)<=2 && Math.Abs(d-43)<=7)
        {
            int z=d-43;
            int rim=(Math.Abs(z)-5)*(Math.Abs(z)-5);
            if(x==0)
            {
                for(int h=-2;h<=2;h++) if(rim+h*h is >=2 and <=5) c.Put(3+h,steel,Finish.Tar);
                for(int h=3;h<=5;h++) if(Math.Abs(z)<=4 || z==5) c.Put(h,steel,Finish.Ridge);
                if(z>=-4 && z<=0) c.Put(6,wood,Finish.Walnut);
                if(z>=1 && z<=3) c.Put(6,paint,Finish.Wine);
                if(z==5) { c.Put(6,steel,Finish.Zinc);c.Put(7,steel,Finish.Cream); }
            }
            if(z==5) c.Put(8,steel,Finish.CastIron);
            if(x==1 && z==-1) for(int h=1;h<=3;h++) c.Put(h,steel,Finish.Ridge);
            return true;
        }
        if(lot==11 && Math.Abs(x)<=5)
        {
            bool first=d<71;
            int z=d-(first?53:88);
            if(Math.Abs(z)>12) return false;
            var enamel=first?Finish.Dado:Finish.Oxide;
            bool arch=Math.Abs(x)>=4 && Math.Abs(Math.Abs(z)-8)<=2;
            if(Math.Abs(x)==3 && Math.Abs(z)==8)
                for(int h=1;h<4;h++) c.Put(h,rock,Finish.PaverDark);
            if(!arch) c.Put(4,steel,Finish.Ridge);
            bool edge=Math.Abs(x)==5 || Math.Abs(z)==12;
            if(edge && !arch && !(x==5 && Math.Abs(z)<4))
                for(int h=5;h<=7;h++) c.Put(h,steel,h==5?Finish.Umber:enamel);
            if((Math.Abs(x)==4 && Math.Abs(z)==5) || (x==-4 && z==0))
                for(int h=5;h<=11;h++) c.Put(h,steel,enamel);
            if(first && Math.Abs(x)<=4 && Math.Abs(z)<=5) c.Put(11,steel,Finish.Seam);
            if(z<=-6 && z>=-10 && Math.Abs(x)<4 && first) c.Put(6,wood,Finish.Oak);
            return true;
        }
        if(lot==12 && Math.Abs(p.start+u-p.Door)<=5 && v>=23 && v<=29)
        {
            for(int y=1;y<=4+(u*5+v*3)%5;y++) c.Put(y,y%3==0?rock:wood,y%3==0?Finish.Dust:Finish.Ash);
            return true;
        }
        return false;
    }
}
