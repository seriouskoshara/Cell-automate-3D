using System;
using UnityEngine;
using K=VillagePlan.ServiceKind;

internal sealed partial class VillagePlan
{
    readonly byte oil;
    // Одна и та же конструкция записывает материалы в колонку или возвращает
    // отделку одной видимой клетки. Поздняя запись перекрывает предыдущую,
    // а при замене материала краска не переходит на новую клетку.
    struct YardColumn
    {
        readonly byte[] ids;
        readonly int at,height;
        readonly byte expected;
        internal Finish finish;
        // На обзорной карте виден верхний материал той же колонки.
        bool overview;
        int highest;
        internal static YardColumn Overview() => new YardColumn{overview=true};

        // at указывает прямо на грунт. Нулевой уровень общий у порога,
        // пола и отделки, в том числе у заглублённых построек.
        internal YardColumn(byte[] ids,int at):this(){this.ids=ids;this.at=at;}
        internal YardColumn(int height,byte id):this(){this.height=height;expected=id;}
        internal bool BareGround(byte dirt)=>ids!=null && ids[at]==dirt && ids[at+256]==0;
        internal void Put(int y,byte id,Finish paint=Finish.Raw)=>Stack(y,y,id,paint);
        internal void Stack(int from,int to,byte id,Finish paint=Finish.Raw)
        {
            if(ids==null){
                if(overview){
                    if(id!=0 && to>=highest){highest=to;finish=paint;}
                    return;
                }
                if(height>=from&&height<=to)finish=id!=0 && id==expected?paint:Finish.Raw;
                return;
            }
            for(int y=from;y<=to;y++)ids[at+(y<<8)]=id;
        }
    }

    sealed partial class Plot
    {
        internal bool Services(Vector2Int p,ref YardColumn c,VillagePlan v)
        {
            foreach(var place in buildings){
                var r=place.rect;
                if(!r.Contains(p))continue;
                int x=p.x-r.x,z=p.y-r.y,sx=r.width,sz=r.height;
                int a=Math.Min(x,sx-1-x),b=Math.Min(z,sz-1-z),edge=Math.Min(a,b);
                int dx=Math.Abs(x-sx/2);
                bool post=a==0&&b==0;
                var k=place.kind;
                bool worn=house.condition>=HousePlan.Condition.Abandoned;
                var roof=worn?Finish.Oxide:((house.seed+(int)k)&7) switch {
                    0=>Finish.Pine,1 or 2=>Finish.Oxide,3 or 4=>Finish.Zinc,_=>Finish.Slate};
                var boards=worn?Finish.Ash:(x+z)%4==0?Finish.Oak:Finish.Boards;
                switch(k){
                    case K.Privy:case K.Cellar:
                        if(k==K.Privy)Privy(place,x,z,ref c,v);
                        else Cellar(place,x,z,ref c,v);
                        if(z==0&&dx<=YardDoorHalf&&house.condition<HousePlan.Condition.Ruin)c.Put(0,v.wood,Finish.Boards);
                        if(c.BareGround(v.dirt))c.Put(1,v.grass);
                        return true;
                    case K.Fuel:case K.Tank:
                        int radius=(x-4)*(x-4)+(z-4)*(z-4);
                        if(radius>20)return false;
                        c.Put(1,v.steel,Finish.Ridge);
                        bool fuel=k==K.Fuel&&v.oil!=0;
                        if(radius>=11){
                            c.Stack(2,9,v.steel,fuel?Finish.Oxide:Finish.Teal);
                            c.Put(3,v.steel,Finish.Ridge);
                            c.Put(7,v.steel,Finish.Ridge);
                            c.Put(9,v.steel,Finish.Zinc);
                        }else{
                            c.Stack(2,7,fuel?v.oil:v.water);
                            if(fuel)c.Put(9,v.steel,Finish.Oxide);
                        }
                        return true;
                    case K.Greenhouse:case K.Frame:
                        bool frame=z%8==0 || b==0;
                        int h=16+a/2;
                        var metal=k==K.Greenhouse?Finish.Seam:worn?Finish.Oxide:Finish.Ridge;
                        if(a==0||b==0&&dx>6){
                            if(frame)c.Stack(1,h,v.steel,metal);
                            else if(k==K.Greenhouse)c.Stack(1,h,v.houseGlass);
                        }
                        if(frame)c.Put(h,v.steel,Finish.Zinc);
                        else if(k==K.Greenhouse)c.Put(h,v.houseGlass);
                        if(a>2&&a<8&&b>1)c.Put(1,v.dirt,Finish.Umber);
                        return true;
                    case K.Hives:case K.Box:
                        if(x%10<7 && z%12<8){
                            if(k==K.Hives){
                                var hive=((x/10+2*(z/12))%3) switch {0=>Finish.Blue,1=>Finish.Ochre,_=>Finish.Sage};
                                c.Stack(1,7,v.wood,hive);
                                c.Put(1,v.wood,Finish.Walnut);
                                c.Put(6,v.wood,Finish.Cream);
                                if(z%12==0 && x%10 is >=2 and <=4)c.Put(2,v.wood,Finish.CastIron);
                                c.Put(8,v.steel,Finish.Zinc);
                            }else{
                                c.Stack(1,3,v.wood,x%10 is 0 or 6?Finish.Umber:Finish.Boards);
                                c.Put(4,v.wood,Finish.Oak);
                            }
                        }
                        return true;
                    case K.Compost:
                        if(edge==0)c.Stack(1,6,v.wood,post?Finish.Umber:Finish.Ash);
                        else c.Stack(1,3+(x+z)%3,v.dirt,(x+z)%3==0?Finish.Moss:Finish.Umber);
                        return true;
                    case K.BreadOven:
                        if(a>4&&b>4){
                            c.Stack(1,8,v.rock,Finish.Brick);
                            if(z==5&&dx<=2)c.Stack(3,6,v.rock,Finish.CastIron);
                            c.Put(9,v.rock,Finish.CastIron);
                            if(dx<2&&z>sz-9){
                                c.Stack(9,25,v.rock,Finish.Brick);
                                c.Put(26,v.rock,Finish.Umber);
                            }
                        }
                        return true;
                    case K.Shed:case K.Hay:case K.Gazebo:case K.Canopy:
                        if(post)c.Stack(1,22,v.wood,k==K.Gazebo?Finish.Pine:Finish.Walnut);
                        if(k==K.Shed&&a>=2&&b>3&&z>sz/2)c.Stack(1,7+x%4,v.wood,z==sz-4?Finish.Ochre:Finish.Log);
                        if(k==K.Hay&&edge>2&&dx>4)c.Stack(1,13,v.grass,Finish.Straw);
                        if(k==K.Gazebo&&edge==2&&z>4)c.Stack(1,4,v.wood,Finish.Oak);
                        if(a==0)c.Stack(19,22,v.wood,k==K.Gazebo?Finish.Teal:Finish.Umber);
                        c.Put(21+z/10,v.wood,boards);
                        c.Put(22+z/10,v.rock,x%10==0?Finish.Ridge:roof);
                        return true;
                    default:
                        int top=22+a/3;
                        int opening=k==K.Garage?10:6;
                        bool gap=z==0&&dx<=opening;
                        if(edge==0){
                            byte wall=k is K.Garage or K.Pump?v.rock:v.wood;
                            var siding=k switch {K.Shower=>Finish.Teal,K.SummerKitchen=>Finish.Sage,
                                K.Workshop=>Finish.Dado,K.Coop=>Finish.Ash,K.Garage=>Finish.Brick,
                                K.Pump=>Finish.Lime,_=>boards};
                            var trim=k switch {K.SummerKitchen or K.Shower=>Finish.Cream,
                                K.Garage=>Finish.Ridge,K.Workshop or K.Pump=>Finish.Pine,_=>Finish.Umber};
                            c.Stack(gap?19:1,top-1,wall,post?trim:siding);
                            if(!gap)c.Put(1,wall,wall==v.rock?Finish.PaverDark:Finish.Walnut);
                            if(z==0&&dx<=opening+1)c.Stack(gap?19:1,19,wall,trim);
                        }
                        c.Put(0,v.wood,Finish.Boards);
                        c.Put(top-1,v.wood,Finish.Umber);
                        c.Put(top,v.rock,dx==0||z%11==0?Finish.Ridge:roof);
                        if(k==K.Shower&&edge>3)c.Stack(top+1,top+5,v.steel,Finish.CastIron);
                        if(k==K.Pump&&dx<3&&b>4)c.Stack(1,6,v.steel,Finish.Pine);
                        if(k==K.Coop&&b==3&&z>sz/2)c.Stack(1,4,v.wood,Finish.Oak);
                        if(k is K.Workshop or K.SummerKitchen &&z>sz-8&&edge>0){
                            if(a==1||z==sz-2)c.Stack(1,8,v.wood,Finish.Walnut);
                            c.Put(8,v.wood,k==K.Workshop?Finish.Oak:Finish.Enamel);
                            if(k==K.SummerKitchen&&x<8){
                                c.Stack(1,9,v.rock,Finish.Lime);
                                c.Put(10,v.rock,Finish.CastIron);
                            }
                        }
                        return true;
                }
            }
            return false;
        }
    }
    readonly byte houseGlass;
}
