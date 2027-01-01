using System;
using UnityEngine;
using Room = HousePlan.Room;

// Все размеры целочисленные. Соседи делят одну стену, проёмы вычисляются по пересечению сторон.
internal sealed partial class EstatePlan
{
    // Карниз + 2, подъём до 18, труба ещё на 3 клетки. Нулевой слой занят полом.
    internal int height=>Storey*levels+RoofSpace;
    internal int ridge;
    internal Space stairHall;
    Space Add(Room role,string name,int x,int z,int right,int back,bool annex=false,int floor=0)
    {
        var r=new RectInt(x+Wall,z+Wall,right-x-2*Wall,back-z-2*Wall);
        if(r.width<15||r.height<15)throw new InvalidOperationException(name+" "+r);
        var s=new Space{id=rooms.Count+1,role=role,title=name,rect=r,floor=floor,
            extension=annex,cold=annex || role==Room.Store,target=new Vector2Int(r.x+r.width/2,r.y+r.height/2)};
        rooms.Add(s);
        return s;
    }
    void Open(Space a,Space b,int x,int z,Vector2Int dir,bool window=false,bool leaf=false,bool boarded=false)
    {
        openings.Add(new Opening{id=openings.Count+1,a=a,b=b,at=new Vector2Int(x,z),normal=dir,
            window=window,boarded=boarded,leaf=leaf});
    }
    void Join(Space a,Space b,bool leaf=false,bool blocked=false)
    {
        var p=a.rect;var q=b.rect;
        if(p.xMin==q.xMax+Wall || p.yMin==q.yMax+Wall){Join(b,a,leaf,blocked);return;}
        bool along=p.xMax+Wall==q.xMin;
        int lo=along?Math.Max(p.yMin,q.yMin):Math.Max(p.xMin,q.xMin);
        int hi=along?Math.Min(p.yMax,q.yMax):Math.Min(p.xMax,q.xMax);
        if(hi-lo<15 || !along && p.yMax+Wall!=q.yMin)
            throw new InvalidOperationException($"Нет общей стены {a.title} {b.title} {p} {q}");
        int mid=(lo+hi)/2;
        Open(a,b,along?p.xMax:mid,along?mid:p.yMax,along?Vector2Int.right:Vector2Int.up,false,leaf,blocked);
    }
    void Entry(Space s,bool rear=false)
    {
        Open(s,null,s.target.x,rear?s.rect.yMax:s.rect.yMin-1,rear?Vector2Int.up:Vector2Int.down,false,true);
    }
    void BuildRooms()
    {
        int R(int i,int n)=>Roll(structure,i,n);
        width=81+R(10,6)*2;depth=73+R(11,5)*2;

        int w=width,d=depth;
        Space hall,bed,kitchen,living;
        switch(type){
        case EstateType.Hut:
        case EstateType.Five:
        case EstateType.Wing:
        case EstateType.Summer:
        case EstateType.Covered:
        {
            bool small=type==EstateType.Hut;
            bool extra=type==EstateType.Covered || type==EstateType.Wing && era>=1 || type==EstateType.Summer && era>=3;
            int side=small?41+R(10,3)*2:53+R(10,4)*2;
            w=width=side+(small?22:34);
            d=depth=small?51+R(11,4)*2:67+R(11,4)*2;
            int cut=small?26:35+R(13,4);
            bool veranda=type==EstateType.Summer&&extra;
            int tail=extra? (type==EstateType.Covered?24:20):0;
            int end=d+tail;
            hall=Add(Room.Hall,veranda?"Веранда":"Сени",side-2,0,w,cut+2,true);
            living=Add(Room.Living,small?"Изба":"Горница",0,0,side,cut+2);
            kitchen=Add(Room.Kitchen,"Кухня",0,cut,side,d);
            bed=Add(Room.Bedroom,"Спальня",side-2,cut,w,d);
            Entry(hall);Join(hall,living);Join(living,kitchen);Join(kitchen,bed);
            if(!small&&(R(16,2)==0||type==EstateType.Summer))Join(hall,bed);
            if(extra){
                bool covered=type==EstateType.Covered;
                int left=covered?0:side-26;
                var annex=Add(Room.Store,covered?"Крытый двор":type==EstateType.Summer?"Летняя кухня":"Прируб",
                    left,d-2,w,end,true);
                Join(kitchen,annex);Entry(annex,true);
                if(covered)Join(bed,annex);
                depth=end;
            }
            core=new RectInt(0,0,side,d);
            break;
        }
        case EstateType.Duplex:
        case EstateType.Generations:
        {
            w=width=99+R(31,5)*2;
            d=depth=81+R(32,5)*2;
            int half=w/2;
            Space last=null;
            for(int i=0;i<2;i++){
                int a=i==0?0:half-1,b=i==0?half+1:w;
                living=Add(Room.Living,i==0?"Зал":"Малая горница",a,0,b,31);
                kitchen=Add(Room.Kitchen,i==0?"Кухня":"Вторая кухня",a,29,b,56);
                bed=Add(Room.Bedroom,i==0?"Спальня":"Детская",a,54,b,d);
                Entry(living);Join(living,kitchen);Join(kitchen,bed);
                if(i==1)Join(last,living,false,type==EstateType.Duplex&&era>=2);
                last=living;
            }
            core=new RectInt(0,0,w,d);
            break;
        }
        case EstateType.Tower:
        case EstateType.Unfinished:
        {
            w=width=95+2*R(40,5);d=depth=83+2*R(41,4);
            int section=w-25;
            levels=era>=2?2:1;
            hall=Add(Room.Hall,"Лестничный холл",section,0,w,d);
            Entry(hall);
            living=Add(Room.Living,"Зал",0,0,section+2,37);
            kitchen=Add(Room.Kitchen,"Кухня",0,35,39,d);
            bed=Add(Room.Bedroom,"Спальня",37,35,section+2,d);
            Join(hall,living);Join(kitchen,living);Join(kitchen,bed);
            if(Double){
                stairs=new RectInt(section+11,16,11,54);
                stairHall=Add(Room.Corridor,"Площадка",section,0,w,d,false,1);
                var upper=Add(Room.Bedroom,"Верхняя спальня",0,0,section+2,40,false,1);
                var other=Add(Room.Store,type==EstateType.Unfinished?"Без отделки":"Мастерская",0,38,section+2,d,false,1);
                Join(upper,other);Join(other,stairHall);Join(upper,stairHall);
            }
            core=new RectInt(0,0,w,d);
            break;
        }
        default:
        {
            bool six=type==EstateType.Six,brick=type==EstateType.Brick;
            int lane=six?21:23;
            w=width=95+2*R(20,6);d=depth=79+2*R(21,5);
            int left=(w-lane)/2+R(22,3)-1,right=left+lane-2;
            int cross=brick?43:37;
            hall=Add(Room.Hall,six?"Сени":"Прихожая",left,0,right+2,24);
            var passage=Add(Room.Corridor,"Коридор",left,22,right+2,d);
            Entry(hall);Join(hall,passage);
            bool swap=R(25,2)==0;
            int lx=swap?right:0,rx=swap?w:left+2;
            int ax=swap?0:right,bx=swap?left+2:w;
            kitchen=Add(Room.Kitchen,"Кухня",ax,0,bx,cross+2);
            living=Add(Room.Living,"Гостиная",lx,0,rx,brick?cross+2:44);
            bed=Add(Room.Bedroom,"Спальня",lx,brick?cross:42,rx,d);
            var spare=Add(six?Room.Bedroom:Room.Store,six?"Детская":vocation=="role.mechanic"?"Мастерская":"Кладовая",ax,cross,bx,d);
            Join(kitchen,hall);Join(living,hall);Join(bed,passage);Join(spare,passage);
            if(six||era>=3 && repair>=2)Join(kitchen,spare);
            if(brick||six)Entry(passage,true);
            core=new RectInt(0,0,w,d);
            break;
        }}
        ridge=core.width/2;
        foreach(var room in rooms)
        {
            var r=room.rect;
            void Side(Vector2Int p,Vector2Int dir)
            {
                if(At(p.x+2*dir.x,p.y+2*dir.y,room.floor)!=null)return;
                foreach(var op in openings)
                    if(op.a.floor==room.floor && (op.at-p).sqrMagnitude<17*17)return;
                bool boarded=condition==HousePlan.Condition.Abandoned &&
                    Roll(damage,room.id+openings.Count,100)<8+years*3;
                Open(room,null,p.x,p.y,dir,true,false,boarded);
            }
            if(r.yMin==2)Side(new Vector2Int(room.target.x,1),Vector2Int.down);
            if(r.xMin==2)Side(new Vector2Int(1,room.target.y),Vector2Int.left);
            if(r.xMax==width-2)Side(new Vector2Int(width-2,room.target.y),Vector2Int.right);
            if(r.yMax==depth-2)Side(new Vector2Int(room.target.x,depth-2),Vector2Int.up);
        }
    }

    // Конёк идёт по основному срубу. Прируб имеет собственный пониженный скат.
    internal int Top(int x,int z)
    {
        int eave=Storey*levels+2, a=Math.Min(x,core.width-1-x),b=Math.Min(z,core.height-1-z);
        if(b<0)return eave+Math.Max(0,6+b/4);
        if(a<0)return eave+Math.Max(0,8+a/4);
        int rise=roof switch{
            0=>a*14/ridge,1=>b*18/(core.height/2),2=>Math.Min(a,b)*18/Math.Min(ridge,core.height/2),
            3=>Math.Min(a*17/ridge,(b+10)*17/(core.height/2)),
            4=>Math.Min(a,10)+Math.Max(0,a-10)*8/(ridge-10),5=>Math.Min(x/2,(core.width-1-x)/3),
            6=>Math.Min(a,Math.Abs(x-ridge))/2,7=>z/8,8=>b/4,_=>a*18/ridge};
        return eave+Math.Min(18,rise);
    }
}
