using System;
using System.Collections.Generic;
using UnityEngine;
using Role=BlockModel.HouseRole;
using Space=EstatePlan.Space;

internal sealed partial class HousePlan
{
    internal readonly List<(int space,string title)> scenes=new();

    // Любая расстановка оставляет полосу от каждой двери до общей точки комнаты.
    // Держим эти полосы отдельно от сетки, по которой ставятся физические тела.
    List<RectInt> Reserves(Space r)
    {
        var areas=new List<RectInt>();
        var rect=r.rect;
        if(r.role==Room.Bedroom&&rect.width<30)
            r.target=new Vector2Int(rect.x+4,r.target.y);
        if(estate.Double && r.rect.x>estate.stairs.x-14){
            var stairs=estate.stairs;
            // Запас вдоль марша и обе площадки. Даже ведро или один
            // сапог в этой полосе перекрывает проход крупному жителю.
            areas.Add(new RectInt(rect.x,stairs.y-9,stairs.xMax-rect.x,stairs.height+18));
            r.target=new Vector2Int(rect.x+4,r.target.y);
        }
        var center=r.target;
        areas.Add(new RectInt(center.x-3,center.y-3,7,7));
        foreach(var op in estate.openings){
            if(op.window||op.boarded||op.a!=r&&op.b!=r)continue;
            var n=op.a==r?op.normal:-op.normal;
            var pt=op.at-n*3;
            if(op.leaf){
                const int width=HouseLayout.DoorWidth, margin=HouseLayout.DoorHalf+2;
                areas.Add(new RectInt(op.at.x-margin,op.at.y-margin,2*margin+1,2*margin+1));
                // За площадкой перед проёмом свободный край ещё проходит дугу
                // радиусом в ширину двери. Петля стоит во втором слое стены.
                for(int depth=margin;depth<=width;depth++){
                    var row=op.at+op.normal-n*depth;
                    float near=depth-.5f;
                    int reach=Mathf.CeilToInt(Mathf.Sqrt(width*width-near*near));
                    var a=row-op.Across*margin;
                    var b=row+op.Across*(reach-HouseLayout.DoorHalf-1);
                    var min=Vector2Int.Min(a,b);
                    areas.Add(new RectInt(min,Vector2Int.Max(a,b)-min+Vector2Int.one));
                }
            }
            int x=Math.Min(pt.x,center.x)-3,z=Math.Min(pt.y,center.y)-3;
            int w=Math.Abs(pt.x-center.x)+7,d=Math.Abs(pt.y-center.y)+7;
            if(n.x!=0){
                areas.Add(new RectInt(x,pt.y-3,w,7));
                areas.Add(new RectInt(center.x-3,z,7,d));
            }else{
                areas.Add(new RectInt(pt.x-3,z,7,d));
                areas.Add(new RectInt(x,center.y-3,w,7));
            }
        }
        return areas;
    }

    internal static Vector3Int Dimensions(BlockModel m)
    {
        var max=Vector3Int.zero;
        foreach(var b in m.blocks)max=Vector3Int.Max(max,Vector3Int.RoundToInt(b.min)+Vector3Int.one);
        return max;
    }
    void Furnish(HouseCatalog catalog,out Vector3Int spawnBed,out Vector2Int? gathering)
    {
        Vector3Int firstBed=default;
        Vector2Int? table=null;
        bool lost=condition==Condition.Abandoned;
        bool stripped=lost&&estate.cause==EstatePlan.Loss.Theft;
        foreach(var room in estate.rooms)
        {
            var r=room.rect;
            int floor=room.floor*EstatePlan.Storey;
            var occupied=Reserves(room);
            int Choice(int key,int count)=>EstatePlan.Roll(estate.stock,room.id*97+key,count);
            bool workshop=estate.pattern==3||estate.vocation=="role.mechanic";
            if(estate.Double&&room.floor>0)foreach(var flue in flues)occupied.Add(flue);
            bool Fits(RectInt area)
            {
                if(area.xMin<r.xMin||area.yMin<r.yMin||area.xMax>r.xMax||area.yMax>r.yMax)return false;
                foreach(var other in occupied)if(other.Overlaps(area))return false;
                return true;
            }
            Item Place(BlockModel model,Vector3Int size,int u,int y,int v,int angle,float backing=0)
            {
                var min=new Vector3Int(u-X,y,v-Z);
                var opposite=Rotate(size-Vector3Int.one,angle);
                var origin=min-Vector3Int.Min(opposite,Vector3Int.zero);
                var end=min+Vector3Int.Max(opposite,-opposite);
                var a=center+Rotate(min,turns);var b=center+Rotate(end,turns);
                var bounds=new BoundsInt(Vector3Int.Min(a,b),Vector3Int.Max(a,b)-Vector3Int.Min(a,b)+Vector3Int.one);
                foreach(var block in model.blocks){
                    var p=origin+Rotate(Vector3Int.RoundToInt(block.min),angle);
                    if(Occupied(p.x,p.y,p.z))throw new InvalidOperationException($"ГХ {seed} {model.name} пересечение {p}");
                    furnished[Index(p.x,p.y,p.z)]=true;
                }
                var item=new Item(room.role,model,center+Rotate(origin,turns),(turns+angle)&3,bounds,catalog.Paint(model),
                    Math.Max(((Vector3)bounds.size).magnitude*.5f,backing));
                items.Add(item);
                return item;
            }
            void Group(Item basis,int x,int y,int z,int w,int d,string label,params Role[] set)
            {
                int angle=(basis.turns-turns)&3;
                int count=0,cursor=1,capacity=basis.model.furnishing.capacity;
                int span=angle%2==0?w:d,depth=angle%2==0?d:w;
                foreach(var role in set){
                    if(capacity>0&&count>=capacity)break;
                    var small=catalog.Pick(role,estate.stock,room.id*17+cursor);
                    var s=Dimensions(small);
                    if(s.x+cursor>span||s.z>depth||y+s.y>floor+Ceiling||small.furnishing.since>estate.era||
                        small.furnishing.support==BlockModel.Furnishing.Support.Floor)continue;
                    int u=x+(angle switch{0=>cursor,2=>span-cursor-s.x,_=>(depth-s.z)/2});
                    int v=z+(angle switch{3=>cursor,1=>span-cursor-s.x,_=>(depth-s.z)/2});
                    bool supported=true;
                    for(int i=u;i<u+(angle%2==0?s.x:s.z);i++)for(int j=v;j<v+(angle%2==0?s.z:s.x);j++)
                        if(!furnished[Index(i-X,y-1,j-Z)])supported=false;
                    if(!supported)continue;
                    Place(small,s,u,y,v,angle,basis.windowRadius+((Vector3)basis.bounds.size).magnitude);
                    if(count++==0)scenes.Add((room.id,string.IsNullOrWhiteSpace(basis.model.furnishing.purpose)?label:basis.model.furnishing.purpose));
                    cursor+=s.x+1;
                }
            }
            bool Arrange(Item basis,Vector3Int size,int angle,int top,int slot)
            {
                int key=20000+room.id*1000+(int)basis.role*4+slot*2;
                var set=catalog.compositions.Choose(estate,room.role,key,size,floor+Ceiling-top,
                    basis.model.furnishing.capacity,scenes);
                if(set==null)return false;
                var spots=set.Layout(size.x,size.z);
                var origin=Local(basis.origin);
                // В пользовательской модели могут быть отверстия. Проверяем всю
                // опору до установки первой вещи, включая поворот мебели у стены.
                foreach(var spot in spots){
                    foreach(var offset in spot.area.allPositionsWithin){
                        var p=origin+Rotate(new Vector3Int(offset.x,0,offset.y),angle);
                        if(!furnished[Index(p.x,top-1,p.z)])return false;
                    }
                }
                for(int i=0;i<spots.Length;i++){
                    var spot=spots[i];
                    var rect=spot.area;
                    var a=origin+Rotate(new Vector3Int(rect.x,0,rect.y),angle);
                    var b=origin+Rotate(new Vector3Int(rect.xMax-1,0,rect.yMax-1),angle);
                    var low=Vector3Int.Min(a,b);
                    Place(set.items[i],spot.size,low.x+X,top,low.z+Z,(angle+spot.turn)&3,
                        basis.windowRadius+((Vector3)basis.bounds.size).magnitude);
                }
                scenes.Add((room.id,set.title));
                return true;
            }
            bool Fit(Role role,int slot=0)
            {
                var model=catalog.Pick(role,estate.stock,room.id*11+(role is Role.FootGear or Role.Boots?0:slot));
                if(model.furnishing.since>estate.era||model.furnishing.support==BlockModel.Furnishing.Support.Surface)return false;
                var size=Dimensions(model);
                if(size.y>=Ceiling)return false;
                int start=EstatePlan.Roll(estate.stock,room.id*31+(int)role+slot,4);
                for(int pass=0;pass<4;pass++){
                    int angle=(start+pass)%4;
                    int width=angle%2==0?size.x:size.z,depth=angle%2==0?size.z:size.x;
                    int slack=(angle%2==0?r.width-width:r.height-depth);
                    for(int k=0;k<=slack;k++){
                        int shift=k%2==0?k/2:slack-k/2;
                        int x=angle switch{1=>r.x,3=>r.xMax-width,_=>r.x+shift};
                        int z=angle switch{0=>r.y,2=>r.yMax-depth,_=>r.y+shift};
                        var area=new RectInt(x,z,width,depth);
                        if(!Fits(area))continue;
                        int gap=model.furnishing.clearance;
                        if(gap>0){
                            var face=Rotate(Vector3Int.forward,angle);
                            var approach=area;approach.position+=new Vector2Int(face.x,face.z)*gap;
                            if(!Fits(approach))continue;
                            occupied.Add(approach);
                        }
                        occupied.Add(area);
                        var it=Place(model,size,x,floor+1,z,angle);
                        var mid=new Vector2Int(x+width/2-X,z+depth/2-Z);
                        if(role==Role.Bed&&firstBed==default)firstBed=World(mid.x,floor+6,mid.y);
                        if(role==Role.Heater){
                            int ax=x+width/2-1,az=z+depth/2-1;
                            flues.Add(new RectInt(ax,az,3,3));
                            for(int i=ax;i<ax+3;i++)for(int j=az;j<az+3;j++)
                            for(int y=floor+1+size.y;y<=estate.Top(i,j)+3;y++)cells[Index(i-X,y,j-Z)]=catalog.stone;
                        }
                        if(role==Role.Table&&room.role==Room.Living&&table==null)table=mid;
                        bool surface=role is Role.Table or Role.WritingDesk or Role.Preparation or Role.WorkshopBench;
                        if(lost||room.cold&&!surface)return true;
                        int top=floor+1+size.y;
                        if(!estate.occupied&&surface&&room.role==Room.Kitchen){
                            if(Choice(38,3)==0)Set("Остались банки",Role.Jar,Role.Jar);
                            return true;
                        }
                        if((surface||role==Role.Stand&&room.role==Room.Bedroom)&&
                            (role!=Role.Table&&role!=Role.Stand||Choice(23,5)!=0)&&
                            Arrange(it,size,angle,top,slot))return true;
                        void Set(string label,params Role[] set)=>Group(it,x,top,z,width,depth,label,set);
                        if(role==Role.Stand&&room.role==Room.Bedroom){
                            if(estate.vocation is "role.nurse" or "role.pensioner")Set("Лекарства у кровати",Role.Medicine,Role.Cup);
                            else switch(Choice(1,4)){
                                case 0:Set("Снимок в рамке",Role.Photo,Role.Books);break;
                                case 1:Set("Чтение перед сном",Role.Lamp,Role.Books);break;
                                case 2:Set("Ранний подъём",Role.Clock,Role.Cup);break;
                                default:Set("Книга и лампа",Role.Books,Role.Lamp);break;
                            }
                        }
                        if(role==Role.Stand&&room.role==Room.Living)
                            Set("Телевизор на тумбе",Role.TV);
                        if(role==Role.Table){
                            if(room.role==Room.Store){
                                if(workshop)Set("Мелкий ремонт",Choice(2,2)==0?Role.Vice:Role.Tools,Role.Jar);
                                else Set("К весне",Role.Seedlings,Role.Jar);
                            }else if(room.role==Room.Kitchen){
                                if(estate.vocation=="role.pensioner"||Choice(3,5)==0)Set("Чай на двоих",Role.Kettle,Role.Cup);
                                else if(household==Household.Company)Set("После посиделок",Role.Bottle,Role.Cup,Role.Jar);
                                else switch(Choice(4,5)){
                                    case 0:Set("Хлеб и молоко",Role.MilkCan,Role.Bread);break;
                                    case 1:Set("К обеду",Role.Pot,Role.Plates,Role.Cup);break;
                                    case 2:Set("Соленья",Role.Jar,Role.Jar,Role.Bread);break;
                                    case 3:Set("К чаю",Role.Kettle,Role.Cup);break;
                                    default:Set("Завтрак",Role.Plates,Role.Bread);break;
                                }
                            }else if(estate.vocation=="role.fisher")Set("К утренней рыбалке",Role.Tackle,Role.Thermos);
                            else if(estate.vocation=="role.hunter")Set("Собрано в дорогу",Role.Thermos,Role.Radio,Role.Cup);
                            else switch(Choice(5,7)){
                                case 0:Set("Глажка белья",Role.Iron,Role.Cup);break;
                                case 1:Set("Раскрыли машинку",Role.Sewing,Role.Cup);break;
                                case 2:Set("Телефон и записи",Role.Phone,Role.Books);break;
                                case 3:Set("Семейный альбом",Role.Photo,Role.Books);break;
                                case 4 when estate.occupied:Set("У окна",Role.Flower,Role.Books);break;
                                case 5:Set("Под лампой",Role.Lamp,Role.Photo);break;
                                default:Set("Радио и чай",Role.Radio,Role.Cup);break;
                            }
                        }
                        return true;
                    }
                }
                return false;
            }
            switch(room.role){
                case Room.Bedroom:
                    if(!room.cold && !Fit(Role.Bed))estate.issues.Add("Нет кровати · "+room.title);
                    if(room.cold)Fit(Role.Crate);
                    if(!stripped&&(room.cold||Choice(10,4)==0))Fit(Role.Suitcase);
                    if(estate.people>1&&!room.cold&&estate.First(Room.Bedroom)==room)Fit(Role.Bed,1);
                    if(!stripped)Fit(Role.Stand);
                    if(!lost&&!room.cold){
                        Fit(Role.BedroomStorage);
                        if(Choice(24,3)==0)Fit(Role.WritingDesk);
                    }
                    break;
                case Room.Living:
                    if(!stripped)Fit(Role.Table);
                    if(lost||Choice(25,2)==0||!Fit(Role.DayFurniture))Fit(Role.Sofa);
                    if(!lost){
                        Fit(Role.Stand);Fit(Role.Stool);
                        if(Choice(11,2)==0)Fit(Role.Chair);else Fit(Role.Seating);
                        if(Choice(26,3)!=0)Fit(Role.FrontStorage);
                        if(Choice(27,2)==0)Fit(Role.WritingDesk);
                    }
                    break;
                case Room.Kitchen:
                    if(!lost||estate.cause!=EstatePlan.Loss.Stove)Fit(Role.Heater);
                    if(!stripped)Fit(Role.Table);
                    if(!lost){
                        if(Choice(34,3)!=0||!Fit(Role.CookingRange))Fit(Role.Stove);
                        if(Choice(35,3)!=0||!Fit(Role.Icebox))Fit(Role.Fridge);
                        Fit(Role.Stool);
                        if(Choice(12,3)==0)Fit(Role.KitchenStorage);
                        else if(!Fit(Role.Dresser))Fit(Role.Cupboard);
                        if(Choice(13,2)==0&&(Choice(36,3)!=0||!Fit(Role.KitchenSink)))Fit(Role.Washstand);
                        if(Choice(14,3)==0)Fit(Role.Bucket);
                        if(Choice(28,2)==0)Fit(Role.Preparation);
                        if(Choice(29,3)==0)Fit(Role.Seating);
                    }
                    if(!estate.masonry&&Choice(15,2)==0)Fit(Role.WoodBin);
                    break;
                case Room.Hall:
                    Fit(Role.Cupboard);
                    if(!stripped)Fit(Role.Bench);
                    if(!lost){
                        if(Choice(16,3)==0&&(Choice(37,2)==0||!Fit(Role.Laundry)))Fit(Role.Washer);
                        if(estate.occupied){
                            var shoe=Choice(30,3)==0?Role.Boots:Role.FootGear;
                            if(Fit(shoe))Fit(shoe,1);
                        }
                        if(Choice(31,4)!=0)Fit(Role.HallGear);
                        if(Choice(32,2)==0)Fit(Role.HallBaggage);
                        if(Choice(17,2)==0)Fit(Role.Basket);
                    }
                    break;
                case Room.Store:
                    if(!lost){
                        if(Choice(18,3)==0||!Fit(Role.WorkshopBench))Fit(Role.Table);
                    }
                    Fit(Role.Chest);Fit(Role.Crate);
                    if(!lost){
                        Fit(workshop?Role.Jerrycan:Role.Sack);
                        Fit(Choice(19,2)==0?Role.Basin:Role.WateringCan);
                        Fit(workshop?Role.Outbuilding:Role.Pantry);
                        if(Choice(33,2)==0)Fit(Role.FarmStock);
                    }
                    break;
            }
            if(estate.order<2&&room.role is Room.Store or Room.Hall)Fit(Role.Crate,2);
        }
        spawnBed=firstBed;gathering=table;
    }
    readonly List<RectInt> flues=new();
}
