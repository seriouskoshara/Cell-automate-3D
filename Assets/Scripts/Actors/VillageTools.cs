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
        internal int holder,graftHand;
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
        internal bool ToolGrafted=>tool?.graftHand>0;
        internal string GraftTitle=>!ToolGrafted?"":Weapon switch
        {
            ToolKind.Knife=>"Быстрый укол",
            ToolKind.Fork=>"Гарпун",
            ToolKind.Axe=>"Удар обухом",
            ToolKind.Rake=>"Подсечка",
            ToolKind.Shovel=>"Подброс",
            ToolKind.Scythe=>"Боковой взмах",
            _=>""
        };

        internal void UnhandTool()
        {
            Mark((ToolGrafted?"Отделён предмет · ":"Оставлен предмет · ")+tool.kind);
            tool.position=position;
            tool.holder=tool.graftHand=0;
            tool=null;
        }

        // Keep ownership on the one real implement through sleep and division.
        // A second working palm cannot take the fused handle after amputation.
        internal void SyncToolGraft()
        {
            if(tool==null || motor==null)return;
            int hand=motor.graftGrip?motor.hand:0;
            if(hand==tool.graftHand)return;
            refreshGrip=true;
            if(ToolGrafted)
            {
                body?.BreakStrike();
                UnhandTool();
                mount?.SetVisible(false);
                return;
            }
            tool.graftHand=hand;
            gripHand=hand;
            Mark($"Прирастание · {Gear.title} · кисть №{hand} · {GraftTitle}");
        }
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

    internal void DropTool(Creature c,bool rebuild=true)
    {
        if(c.tool==null) return;
        c.UnhandTool();
        Stats(c);
        if(rebuild)ChangeEquipment(c);
        debug?.Log(c,"Оставил инструмент");
    }

    internal bool TakeTool(Creature c,Implement item)
    {
        if(!c.Person || !c.CanGrip || c.resident==null || !c.Alive || c.rifle!=null || c.ToolGrafted || item.holder!=0 ||
            (c.position-item.position).sqrMagnitude>1.8f*1.8f ||
            c.body!=null && !Clear(c.body.Bounds.center,item.position+Vector3.up*vs)) return false;
        DropTool(c,rebuild:false);
        c.Mark("Взят предмет · "+item.kind);
        item.holder=c.id;item.position=c.position;
        c.tool=item;
        c.SyncToolGraft();
        Stats(c);
        if(looseModels.Remove(item,out var model)) Object.Destroy(model);
        ChangeEquipment(c);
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
