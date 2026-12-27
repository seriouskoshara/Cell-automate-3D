#if UNITY_EDITOR
using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;

// Стенд в реальной сцене. Вызывается только из HouseCheck.Campaign в отдельном процессе.
public sealed class RunScenario
{
    readonly List<double> frames=new();
    int previous=-1;
    double last;
    VillagePopulation original;
    public bool Tick(WorldController owner,double seconds)
    {
        if(previous==Time.frameCount) return false;
        previous=Time.frameCount;
        owner.JoinSimulation();
        var p=owner.Population;
        if(p==null || !p.Run) throw new InvalidOperationException("Нет забега");
        if(original==null)
        {
            original=p;
            var report=new System.Text.StringBuilder();
            foreach(RunTests.Pair mode in Enum.GetValues(typeof(RunTests.Pair)))
                RunTests.Escape(owner.TestVillage,owner.library,report,mode);
            p.TestAI(report);
            Debug.Log(report.ToString());
            p.Scenario(owner.TestParticles);
            last=seconds;
            return false;
        }
        frames.Add((seconds-last)*1000);
        last=seconds;
        if(frames.Count==120)
        {
            var sorted=frames.OrderBy(t=>t).ToArray();
            Debug.Log($"SCENE {frames.Count} frames p95={sorted[113]:F2} ms, active={p.active.Count}, total={p.all.Count}, heap={GC.GetTotalMemory(false)/1048576} MiB");
            owner.Player.life.Hit(new ActorHit(100000,DamageType.Physical,"Завершение проверки"));
        }
        if(frames.Count==122)
        {
            if(!p.Ended || !owner.paused) throw new InvalidOperationException("Попытка продолжается после смерти");
            owner.TestRestart();
        }
        if(frames.Count<125) return false;
        if(p==original || p.Ended || owner.paused || p.clock.cycle!=0 || p.bag.Count!=0 ||
            owner.Player.life.Max!=owner.playerVitals.maxHP || owner.Player.life.HP!=owner.Player.life.Max)
            throw new InvalidOperationException("Сброс попытки");
        Debug.Log("PASS Смерть, сброс таймера, добычи, здоровья и реестра");
        return true;
    }
}

internal sealed partial class VillagePopulation
{
    internal void Scenario(FreeParticles fp)
    {
        void Assert(bool ok,string name)
        {
            if(!ok) throw new InvalidOperationException(name);
        }
        // Перенос пары во двор героя сокращает время до проверки.
        var husband=all.First(c=>c.spouse!=0 && c.rifle!=null);
        var partner=all.First(c=>c.root==husband.spouse);
        for(int i=active.Count-1;i>=0;i--) Sleep(i);
        // Ищем два свободных соседних места в пределах прямой видимости.
        var start=Vector3Int.FloorToInt(hero.pos/vs);
        bool paired=false;
        for(int z=-40;z<=40 && !paired;z+=8)
        for(int x=-40;x<=32 && !paired;x+=8)
        {
            var a=new Vector3(start.x+x+.5f,VillagePlan.Ground+1,start.z+z+.5f)*vs;
            var b=a+Vector3.right*(8*vs);
            if(!Loaded(a) || !Loaded(b) || !hero.Fits(a,vs) || !hero.Fits(b,vs) ||
                hero.Fits(a-Vector3.up*vs,vs) || hero.Fits(b-Vector3.up*vs,vs) ||
                !Clear(b+Vector3.up*(6*vs),a+Vector3.up*vs)) continue;
            husband.position=a;
            partner.position=b;
            Wake(husband);
            Wake(partner);
            paired=husband.body!=null && partner.body!=null &&
                Clear(partner.body.Bounds.center,husband.position+Vector3.up*vs);
            if(!paired) while(active.Count>0) Sleep(active.Count-1);
        }
        Assert(paired,"Пара не разместилась на стенде");
        var gun=husband.rifle;
        var end=husband.position+Vector3.up*vs;
        var eye=partner.body.Bounds.center;
        var mid=Vector3Int.FloorToInt(Vector3.Lerp(eye,end,.5f)/vs);
        int block=world.Idx(mid.x,mid.y,mid.z);
        Assert(world.g[block]==0,"Контрольная точка видимости");
        ops.Create(block,1);
        Assert(!Clear(eye,end),"Видимость сквозь камень");
        partner.visible=false;
        Noise(husband.position,10);
        Assert(partner.memory>0 && partner.lastSeen==husband.position,"Память шума");
        ops.Clear(block);
        Assert(Clear(eye,end),"Видимость после разрушения");
        Debug.Log("PASS Укрытие, слышимость выстрела и видимость после пролома");
        husband.life.Hit(new ActorHit(10,DamageType.Physical,"Проверка"));
        husband.life.surface.Coat(6,.25f);
        var saved=husband.position;
        for(int n=0;n<2;n++)
        {
            Sleep(active.IndexOf(husband));
            Wake(husband);
            Assert(husband.body!=null && husband.position==saved && husband.life.HP==husband.life.Max-10 &&
                husband.life.surface[6]==.25f && husband.rifle==gun,"Возврат раненого");
        }
        var center=husband.body.Bounds.center/vs;
        Assert(!fp.combat.Projectile(center,Vector3.forward,new GunRound {damage=1},1,0,husband.id),"Самопопадание");
        Assert(fp.combat.Projectile(center,Vector3.forward,new GunRound {damage=1},1,0,partner.id),"Попадание союзника");
        Assert(husband.life.HP==husband.life.Max-40,"Прямой урон");
        float mass=fp.InFlightMass();
        husband.traits.Add(Mutation.Emitter);
        husband.rights.Add(-1);
        husband.substance=(byte)library.materials.FindIndex(m=>m.name=="Water");
        husband.emission=Emission.Pulse;
        husband.accumulator=6;
        Emit(husband,0,false);
        Assert(emitted>0 && Mathf.Approximately(fp.InFlightMass()-mass,emitted) &&
            Mathf.Approximately(husband.reserve,12-emitted),"Баланс источника");
        Debug.Log($"PASS Две выгрузки, позиция, покрытие, ТОЗ, дружественный огонь, эмиттер воды {emitted}");
        husband.life.Hit(new ActorHit(10000,DamageType.Physical,"Проверка смерти"));
        Death(husband);
        Assert(partner.furious && gun.holder==0,"Ярость супруга или освобождение ружья");
        Sleep(active.IndexOf(husband));
        var opts=new EvolutionSettings { division=1,pool=new[]{Mutation.Vitality} };
        Configure(opts);
        int before=all.Count;
        clock.Advance(60,Impulse);
        Assert(all.Count==before*2-1 && husband.cycle==0,"Митоз погибшего");
        refresh=0;
        Tick(.01f);
        Assert(active.Exists(c=>c.root==partner.root && c.growing>0),"Активная ветвь после митоза");
        Apply(new Relic {kind=Mutation.Vitality},true);
        bag.Add(new Relic {kind=Mutation.Armor});
        Debug.Log("PASS Ярость супруга, гибель, пропуск погибшего, митоз активной модели");
    }
}
// В отличие от лабораторного боя, состав двора, оружие, заборы и двери
// берутся из генератора. Переставляем только героя к входу в жилой дом.
public sealed class StreetFight
{
    int frame=-1,frames,movingShots,totalShots;
    double start;
    float hp;
    bool struck;
    Vector3Int entry;
    bool started;
    readonly Dictionary<int,(Vector3 at,int shots)> samples=new();
    public bool Tick(WorldController owner)
    {
        if(frame==Time.frameCount) return false;
        frame=Time.frameCount;
        owner.JoinSimulation();
        var p=owner.Population;
        var hero=owner.Player;
        float vs=owner.voxelSize;
        if(entry==default)
        {
            var resident=p.all.Where(a=>a.Person && a.rifle!=null && a.lot>0 && a.visiting<0)
                .OrderBy(a=>(hero.pos-a.position).sqrMagnitude).First();
            entry=owner.TestVillage.houses[resident.lot].entry;
            Debug.Log($"СХВАТКА дом {resident.lot}, житель {resident.id}, вход {entry}, игрок {hero.pos/vs}, загружено {p.active.Count}");
            hero.life.settings.maxHP=2000;
        }
        if(!started)
        {
            var grid=owner.Grid;
            if(!grid.ContainsXZ(entry.x-12,entry.z-12) || !grid.ContainsXZ(entry.x+12,entry.z+12))
            {
                int x=Mathf.Clamp(entry.x,grid.MinX+24,grid.MaxX-24);
                hero.pos=new Vector3(x+.5f,VillagePlan.Ground+1,owner.TestVillage.RouteZ(x)+.5f)*vs;
                return false;
            }
            hero.houseSpawn=entry;
            hero.Respawn(vs);
            started=true;
        }
        frames++;
        if(frames==20)
        {
            start=p.clock.elapsed;
            hp=hero.life.HP;
            p.Noise(hero.pos,48);
            Debug.Log($"СХВАТКА сигнал с {hero.pos/vs}, активны {p.active.Count}");
        }
        if(frames<20) return false;
        foreach(var a in p.active)
        {
            if(samples.TryGetValue(a.id,out var prev) && a.shots>prev.shots)
            {
                totalShots++;
                if((prev.at-a.position).sqrMagnitude>.000001f) movingShots++;
            }
            samples[a.id]=(a.position,a.shots);
        }
        if(hero.life.HP<hp && hero.life.Last.source is "Пуля" or "Атака заражённого") struck=true;
        if(p.clock.elapsed-start<15) return false;
        foreach(var a in p.active.Where(a=>a.Person || a.kind==Species.Dog).Take(12))
            Debug.Log($"СХВАТКА {a.id} {a.kind} сдвиг {Vector3.Distance(a.spawn,a.position):F2}, {a.intent}, цель {a.visible}, ружьё {a.rifle!=null}, выстрелов {a.shots}, до героя {Vector3.Distance(hero.pos,a.position):F1}, путь {a.path.Count}");
        Debug.Log($"СХВАТКА 15 с, шагов {frames-19}, активны {p.active.Count}, выстрелов {totalShots}, в движении {movingShots}, потеря HP {hp-hero.life.HP}, урон от заражённых {struck}");
        if(movingShots==0 || !struck) throw new InvalidOperationException("Нет боя у жилого дома");
        Debug.Log("PASS Уличный бой в сгенерированной деревне");
        return true;
    }
}
#endif
