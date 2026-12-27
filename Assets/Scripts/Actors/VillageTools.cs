using System.Collections.Generic;
using System.Linq;
using UnityEngine;

internal sealed partial class VillagePopulation
{
    internal sealed class Implement
    {
        internal readonly int id,lot;
        internal readonly ToolKind kind;
        internal readonly Vector3 origin;
        internal Vector3 position;
        internal int holder;
        internal Implement(int lot,ToolKind kind,Vector3 position)
        {
            this.lot=lot;this.kind=kind;
            id=lot*100+(int)kind;
            this.position=origin=position;
        }
    }

    internal readonly List<Implement> tools=new();
    internal sealed partial class Creature
    {
        internal Implement tool;
        internal ToolKind Weapon => rifle!=null ? ToolKind.Rifle : tool?.kind??ToolKind.Fists;
        internal VillageCatalog.Tool Gear => resident.settings.Weapon(Weapon);
    }

    void PlaceTools()
    {
        var random=new SimRandom((uint)village.Seed);
        foreach(var f in village.farms)
        {
            if(f.people==0 || f.lot==0) continue;
            var y=village.yards[f.lot];
            var available=all.Where(c=>c.Person && c.lot==f.lot && c.meeting==null && c.rifle==null).ToList();
            foreach(var kind in new[]{ToolKind.Knife,ToolKind.Axe,ToolKind.Fork,ToolKind.Shovel,ToolKind.Rake,ToolKind.Scythe})
            {
                random.Seed(1810+(int)kind,f.lot);
                if(kind!=ToolKind.Knife && random.Rf()>(kind==ToolKind.Fork && y.animals>0?.85f:.38f)) continue;
                var cell=village.ToolCell(f.lot,kind);
                var at=((Vector3)cell+new Vector3(.5f,0,.5f))*vs;
                var tool=new Implement(f.lot,kind,at);
                tools.Add(tool);
                if(available.Count==0 || random.Rf()>.55f) continue;
                var holder=available.OrderByDescending(c=>c.resident.craft).ThenBy(c=>c.id).First();
                // Занятие началось до падения. Предмет уже принесли из места хранения.
                holder.activity=kind switch
                {
                    ToolKind.Knife=>"Готовит",ToolKind.Axe=>"Колет дрова",ToolKind.Fork=>"Кормит скот",
                    ToolKind.Scythe=>"Косит",_=>"Работает во дворе"
                };
                holder.tool=tool;
                tool.holder=holder.id;
                tool.position=holder.position;
                available.Remove(holder);
            }
        }
    }

    internal void DropTool(Creature c)
    {
        if(c.tool==null) return;
        c.tool.position=c.position;
        c.tool.holder=0;
        c.tool=null;
        Stats(c);
        ChangeModel(c);
        debug?.Log(c,"Оставил инструмент");
    }

    internal bool TakeTool(Creature c,Implement item)
    {
        if(!c.Person || !c.CanGrip || c.resident==null || !c.Alive || c.rifle!=null || item.holder!=0 ||
            (c.position-item.position).sqrMagnitude>1.8f*1.8f ||
            c.body!=null && !Clear(c.body.Bounds.center,item.position+Vector3.up*vs)) return false;
        DropTool(c);
        item.holder=c.id;item.position=c.position;
        c.tool=item;
        Stats(c);
        if(looseModels.Remove(item,out var model)) Object.Destroy(model);
        ChangeModel(c);
        debug?.Log(c,"Взял "+c.Gear.title);
        return true;
    }

    bool FindTool(Creature c,float range,ref Vector3 goal)
    {
        if(!c.CanGrip || c.resident==null) return false;
        if(c.tool!=null) return range<7 || c.skill!=Skill.Hunter;
        if(range<2) return false;
        Implement best=null;
        float cost=range<6?4:64;
        foreach(var item in tools)
        {
            if(item.holder!=0) continue;
            float d=(c.position-item.position).sqrMagnitude;
            if(d>=cost || !Clear(c.body.Bounds.center,item.position+Vector3.up*vs)) continue;
            cost=d;best=item;
        }
        if(best==null) return false;
        if(!TakeTool(c,best)) { goal=best.position;c.intent=Intent.Fetch; }
        return true;
    }
}
