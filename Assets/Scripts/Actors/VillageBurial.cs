using System.Collections.Generic;
using UnityEngine;

internal sealed partial class VillagePopulation
{
    internal sealed partial class Creature
    {
        // >0 — ждёт импульса, -1 — перестроен и ждёт освобождения своей точки.
        internal int returnCycle,burialRoll=-1;
        internal Vector2 burialSize,unfoldedSize;
    }

    static bool CannotWalk(Creature c)
    {
        if(c.motor!=null)return c.motor.supports==0 || c.motor.Crawling;
        if(c.life.tissue is TissueBody t)return !t.CanWalk;
        // При отключённом воксельном уроне ползание задаёт маска утраченных ног.
        return c.missing!=0 && c.LegPace<=.18f;
    }

    internal bool TryBurial(int activeIndex)
    {
        var c=active[activeIndex];
        if(!growthEnabled || config?.tissueGrowth!=true || config.burialChance<=0 ||
            c.burialRoll==clock.cycle || c.returnCycle!=0 || !c.Alive || c.growing>0 ||
            !CannotWalk(c) || !c.body.Grounded || !village.InZone(c.body.pos/vs))return false;
        c.burialRoll=clock.cycle;
        if(GrowthCatalog.Seed(village.Seed,c.id,clock.cycle,37)>=2147483648d*config.burialChance)return false;

        c.returnCycle=clock.cycle+1;
        c.burialSize=new Vector2(c.body.radius,c.body.height);
        c.life.impulse=default;
        c.ClearPath();
        c.intent=Intent.Idle;
        c.charge=c.memory=c.walkUntil=0;
        GroundWave(c.body.pos,c.body.radius);
        Sleep(activeIndex,closing:true);
        return true;
    }

    // У пятки на краю ступеньки может быть воздух. Ищем опору внутри
    // основания контроллера, пока не найдена первая открытая грань.
    void GroundWave(Vector3 at,float radius)
    {
        var waves=shooter?.Shots?.Effects?.waves;
        if(waves==null)return;
        var foot=Vector3Int.FloorToInt((at-Vector3.up*.02f)/vs);
        bool Start(Vector3Int p)
        {
            using var wave=waves.Begin(p,Vector3Int.up,area:true);
            return waves.Started;
        }
        if(Start(foot))return;
        var box=PlayerController.CellBox(at,vs,radius,vs);
        for(int z=box.zMin;z<box.zMax;z++)
        for(int x=box.xMin;x<box.xMax;x++)
            if((x!=foot.x || z!=foot.z) && Start(new Vector3Int(x,foot.y,z)))return;
    }

    // Сетка коллизий уже не видит ушедшего врага. На долю секунды
    // оставляем только его последнюю позу, без перестройки мешей ран.
    readonly List<(PlayerController body,float elapsed)> sinking=new();
    void Sink(PlayerController body)
    {
        var actor=body.Actor;
        actor.BeginFall();
        actor.tissue?.ClearVolumes();
        actor.tissue=null;
        sinking.Add((body,0));
    }

    void AdvanceSinking(float dt,ActorLife only=null)
    {
        const float duration=.45f;
        for(int i=sinking.Count-1;i>=0;i--)
        {
            var (body,elapsed)=sinking[i];
            if(only!=null && body.life!=only)continue;
            elapsed+=dt;
            if(elapsed>=duration || !body.Actor)
            {
                body.Dispose();
                sinking.RemoveAt(i);
                continue;
            }
            body.Visual.position=body.pos-Vector3.up*(body.height+vs)*Mathf.SmoothStep(0,1,elapsed/duration);
            sinking[i]=(body,elapsed);
        }
    }

    // В узком проходе оставляем прежний объём, пока увеличившееся тело
    // не сможет расправиться. Повторяем только на редком такте населения.
    void FitGrowth(Creature c,PlayerController body,bool measure=false)
    {
        if(measure)c.unfoldedSize=new Vector2(body.radius,body.height);
        else if(body.radius>c.burialSize.x || body.height>c.burialSize.y)
        {
            // GrowthMotor уже подобрал новый объём при смене опоры.
            c.burialSize=default;
            return;
        }
        float radius=c.unfoldedSize.x,height=c.unfoldedSize.y;
        if(OccupiedByActor(c,body.pos,radius,height) ||
            PlayerController.Blocked(world,registry,body.pos,vs,radius,height,out _,body))
        {
            body.radius=Mathf.Min(body.radius,c.burialSize.x);
            body.height=Mathf.Min(body.height,c.burialSize.y);
            return;
        }
        body.radius=radius;
        body.height=height;
        c.ClearPath();
        neighbors.widest=Mathf.Max(neighbors.widest,radius);
        c.burialSize=default;
    }
}
