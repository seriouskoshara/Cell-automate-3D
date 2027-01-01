using System;
using System.Text;
using System.Collections.Generic;
using UnityEngine;
using Role=BlockModel.HouseRole;
using Condition=HousePlan.Condition;

internal static class EstateTests
{
    static void CheckDamage(HouseCatalog catalog,StringBuilder log)
    {
        var settings=new EstateSettings{architecture=EstateType.Hut};
        var center=new Vector3Int(180,32,200);
        var plan=new EstatePlan(777,7,settings,Condition.Ruin,HousePlan.Household.Single);
        // Поменяем только причину разрушения на одном и том же фундаменте.
        foreach (bool fire in new[]{true,false})
        {
            plan.cause=fire ? EstatePlan.Loss.Fire : EstatePlan.Loss.Dismantle;
            var h=new HousePlan(catalog,plan,center,0);
            int x=plan.core.width/2-h.X;
            if ((h.At(x,20,0)==catalog.stone)!=fire || h.At(plan.Front.at.x-h.X,1,-h.Z)!=0 ||
                h.items.Count!=0 || h.panes.Count!=0 || !fire && h.At(x,2,h.Z/2)!=catalog.wood)
                throw new InvalidOperationException("Пожарище, разобранный дом или проход к ним");
        }
        var abandoned=new EstatePlan(779,7,settings,Condition.Abandoned,HousePlan.Household.Single);
        foreach (var loss in new[]{EstatePlan.Loss.Fire,EstatePlan.Loss.Dismantle,EstatePlan.Loss.MissingSheets})
        {
            abandoned.cause=loss;
            var h=new HousePlan(catalog,abandoned,center,1);
            int missing=0,stripped=0,through=0;
            for (int z=0;z<abandoned.core.height;z++)
            for (int x=0;x<abandoned.core.width;x++)
            {
                int top=abandoned.Top(x,z);
                if (h.At(x-h.X,top+1,z-h.Z)!=0)continue;
                missing++;
                if (h.At(x-h.X,top,z-h.Z)==catalog.wood)stripped++;
                if (h.At(x-h.X,HousePlan.Ceiling,z-h.Z)==0)through++;
            }
            if (missing==0 || (through>0)!=(loss==EstatePlan.Loss.Fire) ||
                loss==EstatePlan.Loss.MissingSheets && stripped!=missing ||
                loss==EstatePlan.Loss.Dismantle && (stripped==0 || stripped==missing))
                throw new InvalidOperationException("Повреждение крыши · "+loss);
        }
        log.AppendLine("PASS ГХ пожар, разобранный дом, снятый шифер и сохранность перекрытий");
    }

    internal static void Run(StringBuilder log,MaterialLibrary library)
    {
        using var catalog=new HouseCatalog(library,null);
        var utensils=HouseFurniture.Utensils();
        var directions=new[]{Vector3Int.right,Vector3Int.left,Vector3Int.forward,Vector3Int.back,Vector3Int.up,Vector3Int.down};
        foreach(var m in utensils){
            // Отдельные куски после первого же повреждения отвалятся сами.
            // Проверяем связность по граням, как при разделении тел.
            var cells=new HashSet<Vector3Int>();
            foreach(var b in m.blocks){
                if(b.houseFinish is 0 or >=64)throw new InvalidOperationException("Нет отделки · "+m.name);
                cells.Add(Vector3Int.RoundToInt(b.min));
            }
            var stack=new Stack<Vector3Int>();
            stack.Push(Vector3Int.RoundToInt(m.blocks[0].min));
            while(stack.Count>0){
                var p=stack.Pop();
                if(!cells.Remove(p))continue;
                foreach(var d in directions)if(cells.Contains(p+d))stack.Push(p+d);
            }
            if(cells.Count>0||!m.furnishing.worldGrid||!(m.furnishing.mass>0)||float.IsInfinity(m.furnishing.mass))
                throw new InvalidOperationException("Проверьте связность, сетку и массу · "+m.name);
        }
        log.AppendLine($"PASS Утварь · отделка, связность и массы моделей ({utensils.Length})");
        foreach(var door in new[]{catalog.privyDoor,catalog.cellarDoor})
            if(!door.blocks.Exists(b=>b.houseFinish==(byte)Finish.CastIron)||door.blocks.Exists(b=>b.houseFinish==0))
                throw new InvalidOperationException("Отделка створки · "+door.name);
        CheckDamage(catalog,log);
        var settings=new EstateSettings();
        for(int i=0;i<100;i++){
            var low=new EstatePlan(i,0,settings,Condition.InUse,HousePlan.Household.Single,hero:true,allowTower:false);
            if(low.height+4>64)throw new InvalidOperationException("Высота одиночного стенда");
        }
        int models=0;
        for(int i=1;i<=12;i++){
            int seed=776+i;
            settings.architecture=(EstateType)i;
            settings.furniture=0;
            HousePlan Make(int turns,int floor=32)=>new(catalog,new EstatePlan(seed,i,settings,Condition.InUse,HousePlan.Household.Single),
                new Vector3Int(180,floor,200),turns);
            var a=Make(0);var b=Make(i%4,24+i*3);
            var p=a.estate;
            void Assert(bool value,string label){if(!value)throw new InvalidOperationException($"ГХ {p.Title} {seed} · {label}");}
            Assert(a.bed!=default&&b.Local(b.bed)==a.Local(a.bed),"Поворот кровати");
            Assert(a.Local(a.entry)==b.Local(b.entry) && a.Local(a.anchor)==b.Local(b.anchor),
                "Высота крыльца и крепления двери");
            Assert(a.items.Count==b.items.Count,"Поворот обстановки");
            for(int j=0;j<a.items.Count;j++){
                var u=a.items[j];var v=b.items[j];
                Assert(u.role==v.role&&a.Local(u.origin)==b.Local(v.origin),"Координаты предмета");
                if(u.role==Role.Door){
                    Assert(v.model.blocks.Exists(b=>b.houseFinish==(byte)Finish.Brass)&&
                        !v.model.blocks.Exists(b=>b.houseFinish==0),"Ручка и полотно");
                    continue;
                }
                foreach(var block in v.model.blocks){
                    var cell=Vector3Int.RoundToInt(block.min);
                    Assert(v.paint!=null && v.paint[cell.x,cell.y,cell.z]!=Finish.Raw,"Отделка мебели");
                    var point=v.World(cell);
                    var local=b.Local(point);
                    Assert(v.bounds.Contains(point)&&b.At(local.x,local.y,local.z)==0,"Наложение модели");
                }
            }
            models+=a.items.Count;
            foreach(var r in p.rooms)
                if(r.floor==0)Assert(a.FitsResident(r.target.x-a.X,r.target.y-a.Z),"Место в "+r.title);
            foreach(var r in p.rooms)if(r.role==HousePlan.Room.Kitchen)
                foreach(var cell in r.rect.allPositionsWithin){
                    int x=cell.x-a.X,z=cell.y-a.Z;
                    var paint=(Finish)(-a.Coating(x,0,z,a.At(x,0,z)));
                    Assert(p.linoleum?paint is Finish.Linoleum or Finish.LinoleumSeam:
                        paint is Finish.FloorPaint or Finish.FloorShade or Finish.FloorWear,"Пол кухни");
                }
            settings.furniture++;
            var other=Make(0);
            Assert(other.estate.structure==a.estate.structure&&other.estate.stock!=a.estate.stock&&
                a.estate.openings.Count==other.estate.openings.Count&&a.estate.Area==other.estate.Area,"Семена");
        }
        log.AppendLine($"PASS ГХ 12 семейств, {models} моделей, повороты, проходы, независимость обстановки");

        // В этом прирубе у конца распахнутой задней двери раньше стояла бочка.
        var wing=new EstatePlan(1957,1181,new EstateSettings{architecture=EstateType.Wing},
            Condition.InUse,HousePlan.Household.Single);
        var house=new HousePlan(catalog,wing,new Vector3Int(180,32,200),1);
        var rear=house.otherDoors[0];
        var inward=Vector3Int.RoundToInt(Vector3.Cross(rear.across,Vector3.up));
        var tip=rear.anchor+inward*HouseLayout.DoorWidth;
        for(int x=-1;x<=2;x++)
        for(int y=0;y<HouseLayout.DoorHeight;y++){
            var p=house.Local(tip+rear.across*x+Vector3Int.up*y);
            if(house.Occupied(p.x,p.y,p.z))throw new InvalidOperationException("Перекрыт ход задней двери");
        }
        log.AppendLine("PASS ГХ мебель вне хода задней двери");
    }
}

internal sealed partial class VillagePlan
{
    // Собираем каждый тип независимо от того, выпал ли он в этом забеге.
    internal void CheckServiceFinishes(StringBuilder log)
    {
        var source=plots[0];
        var plot=new Plot(source.lane,source.start,source.landWidth,source.side,source.depth,source.skew){house=home};
        const int baseY=41;
        var cells=new byte[256*80];
        var kinds=(ServiceKind[])Enum.GetValues(typeof(ServiceKind));
        foreach(var kind in kinds){
            var size=kind switch {
                ServiceKind.Privy=>new Vector2Int(15,18),ServiceKind.Cellar=>new Vector2Int(25,49),
                ServiceKind.Fuel or ServiceKind.Tank=>new Vector2Int(9,9),_=>new Vector2Int(25,28)};
            var lot=new ServiceLot(kind,new RectInt(Vector2Int.zero,size));
            plot.buildings.Clear();
            plot.buildings.Add(lot);
            var shades=new HashSet<Finish>();
            foreach(var p in lot.rect.allPositionsWithin){
                var column=new YardColumn(cells,baseY<<8);
                plot.Services(p,ref column,this);
                for(int y=0;y<80;y++){
                    byte id=cells[y<<8];
                    cells[y<<8]=0;
                    if(id==0||id==houseGlass||id==water||id==oil)continue;
                    var sample=new YardColumn(y-baseY,id);
                    plot.Services(p,ref sample,this);
                    if(sample.finish==Finish.Raw)throw new InvalidOperationException($"Нет отделки · {lot.title} {p} y={y-baseY}");
                    shades.Add(sample.finish);
                }
            }
            if(shades.Count<2)throw new InvalidOperationException("Не различаются детали · "+lot.title);
        }
        log.AppendLine($"PASS Отделка надворных построек · проверено типов {kinds.Length}");
    }
}
