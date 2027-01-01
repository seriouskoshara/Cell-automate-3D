using System.Collections.Generic;
using UnityEngine;
using Role=BlockModel.HouseRole;
using Item=HousePlan.Item;

internal sealed partial class HousePlan
{
    // Сарай может находиться далеко за пределами окна, в котором виден сам дом.
    internal readonly List<Item> shedItems=new();
}

internal sealed partial class VillagePlan
{
    sealed partial class Plot
    {
        internal void FurnishShed(HouseCatalog catalog)
        {
            var e=house.estate;
            if(!house.HasRoof||house.condition==HousePlan.Condition.Abandoned)return;
            var goods=house.shedItems;
            int angle=lane.vertical?(side>0?3:1):(side>0?2:0);
            int stock=e?.stock??house.seed;
            int Choice(int slot,int n)=>EstatePlan.Roll(stock,10000+slot,n);

            // Карман задаётся от переднего левого угла сарая, проход по оси свободен.
            Item Put(Role role,int x,int z,int w,int d,int y=1,float radius=0)
            {
                int slot=1000+x+37*z;
                if(y<0)slot+=y*113;
                BlockModel m;
                if(y<0&&role==Role.Pantry){
                    var stores=catalog.cellarStores;
                    if(stores.Count==0)return default;
                    m=stores[Choice(47,stores.Count)];
                }else m=catalog.Pick(role,stock,slot);
                var shape=HousePlan.Dimensions(m);
                int ceiling=y==LowerShelf+1?LowerShelf+ShelfPitch:y<0?0:22;
                if(shape.x>w||shape.z>d||shape.y+y>ceiling||m.furnishing.since>(e?.era??4))return default;
                bool floor=y==1||y==1-CellarDepth;
                if(floor&&m.furnishing.support==BlockModel.Furnishing.Support.Surface||
                    !floor&&m.furnishing.support==BlockModel.Furnishing.Support.Floor)return default;
                var first=shed.min+new Vector2Int(x+(w-shape.x)/2,z+(d-shape.z)/2);
                var a=YardPoint(this,first)+Vector3Int.up*y;
                var b=YardPoint(this,first+new Vector2Int(shape.x-1,shape.z-1))+Vector3Int.up*(y+shape.y-1);
                var min=Vector3Int.Min(a,b);
                var bounds=new BoundsInt(min,Vector3Int.Max(a,b)-min+Vector3Int.one);
                var corner=HousePlan.Rotate(shape-Vector3Int.one,angle);
                var item=new Item(HousePlan.Room.Store,m,min-Vector3Int.Min(corner,Vector3Int.zero),angle,
                    bounds,catalog.Paint(m),Mathf.Max(radius,((Vector3)bounds.size).magnitude*.5f));
                goods.Add(item);
                return item;
            }
            foreach(var lot in buildings){
                if(lot.kind!=ServiceKind.Cellar)continue;
                int x=lot.rect.x-shed.x,z=lot.rect.y-shed.y;
                Put(Role.Pantry,x+3,z+37,8,8,1-CellarDepth);
                Put(Role.Sack,x+14,z+37,8,8,1-CellarDepth);
                int jars=house.condition==HousePlan.Condition.Empty?Choice(46,3):2+Choice(46,3);
                for(int j=0;j<jars;j++)
                    Put(Role.Jar,x+3,z+ShelfZ+1+3*(j/2),2,2,LowerShelf+1+(j%2)*ShelfPitch);
            }
            if(e==null)return;
            Put(Choice(1,4) switch{0=>Role.Barrow,1=>Role.WateringCan,2=>Role.Outbuilding,_=>Role.FarmStock},3,5,8,16);
            Put(workshop?Role.Jerrycan:Choice(2,2)==0?Role.Bucket:Role.Basin,shed.width-11,4,8,8);
            Put(Choice(3,3) switch{0=>Role.ChoppingBlock,1=>Role.Sack,_=>Role.Pantry},4,shed.height-19,7,8);
            // Длинный инвентарь лежит вдоль стены, за передним ведром.
            // От заднего верстака и центрального прохода его отделяет свободная полоса.
            if(e.occupied||Choice(5,2)==0)
                Put(Choice(6,5)<3?Role.FieldTools:Role.ShedGear,shed.width-11,14,8,16);
            if(!workshop)return;
            var rack=Put(Role.ToolShelf,shed.width-12,31,9,7);
            if(rack.model)OnTop(rack,Role.Tools,shed.width-12,31,9,7);
            var table=Put(Role.Table,shed.width-21,shed.height-13,17,10);
            if(!table.model)return;
            OnTop(table,e.address==11||Choice(4,2)==0?Role.Vice:Role.Grinder,shed.width-21,shed.height-13,17,10);

            void OnTop(Item basis,Role role,int x,int z,int w,int d)
            {
                var size=HousePlan.Dimensions(basis.model);
                // У пользовательского верстака могут быть вырезы в столешнице.
                var occupied=new HashSet<Vector3Int>();
                foreach(var b in basis.model.blocks)occupied.Add(basis.World(Vector3Int.RoundToInt(b.min)));
                var tool=Put(role,x+(w-size.x)/2,z+(d-size.z)/2,size.x,size.z,1+size.y,basis.windowRadius*3);
                if(!tool.model)return;
                foreach(var b in tool.model.blocks)
                    if(b.min.y==0&&!occupied.Contains(tool.World(Vector3Int.RoundToInt(b.min))-Vector3Int.up)){
                        goods.RemoveAt(goods.Count-1);
                        return;
                    }
            }
        }
    }
}
