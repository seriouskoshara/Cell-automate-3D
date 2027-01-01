using System;
using System.Linq;
using System.Text;
using UnityEngine;

internal static class RunTests
{
    static void Check(bool ok,string detail)
    {
        if(!ok) throw new InvalidOperationException(detail);
    }

    // Проверка баллистики не зависит от того, в каком порядке планировщик обошёл дворы.
    internal static void EquipBreach(VillagePopulation p,bool blast=true)
    {
        p.Apply(new VillagePopulation.Relic {fixedPart=GunPart.Slot});
        for(int i=0;i<3;i++) p.Apply(new VillagePopulation.Relic {fixedPart=GunPart.Power});
        if(blast)p.Apply(new VillagePopulation.Relic {fixedPart=GunPart.Blast});
    }

    internal static void Census(VillagePlan plan,VillagePopulation p)
    {
        if(!p.Run) Check(p.all.Count(c=>c.Person)==plan.residents-1,"Жильцы и герой");
        else Check(p.all.All(c=>plan.InZone(c.position/.25f)),"Снаружи есть заражённый");
        Check(p.all.Select(c=>c.id).Distinct().Count()==p.all.Count,"ID жителей");
        int yards=plan.farms.Count(f=>f.lot!=0 && f.people>0);
        Check(p.rifles.Count==Mathf.RoundToInt(yards*plan.data.rifleShare) &&
            p.rifles.Select(g=>g.lot).Distinct().Count()==p.rifles.Count &&
            p.rifles.All(g=>g.lot>0 && plan.farms[g.lot].people>0),"Ружья и дворы");
        Check(p.all.All(c=>c.lot<0 || plan.farms[c.lot].people>0),"Обитатель пустого двора");
        if(!p.Run)
        {
            var people=p.all.Where(c=>c.Person).ToArray();
            Check(p.all.Where(c=>!c.Person && c.lot>0).All(c=>people.Any(a=>a.lot==c.lot && a.root==c.owner)),
                "Животное лишилось хозяина");
            foreach(var farm in plan.farms)
            {
                var family=people.Where(c=>c.lot==farm.lot).ToArray();
                Check(family.Length+(farm.lot==0?1:0)==farm.people,"Повтор или пропажа жильца");
                Check(family.Count(c=>c.spouse!=0)==(farm.pair?2:0) &&
                    family.All(c=>c.spouse==0 || family.Any(a=>a!=c && a.root==c.spouse && a.spouse==c.root)),
                    "Связи супругов");
                if(!farm.pair && family.Length>1)
                    Check(family[1].resident.parents.Contains(family[0].root),"Два поколения без брака");
                foreach(var c in family)
                    foreach(int parent in c.resident.parents)
                        Check(p.residents[parent].age>=c.resident.age+18,"Временной цикл в родстве");
            }
            int At(VillagePopulation.Creature c) => c.visiting<0 ? c.lot : c.visiting;
            foreach(var party in people.Where(c=>c.meeting!=null).GroupBy(c=>c.meeting))
            {
                var place=party.Key;
                Check(party.Select(a=>a.company).Distinct().Count()==1,"Дважды занят общий стол");
                Check(party.Select(a=>a.seat).Distinct().Count()==party.Count(),"Двойное место");
                foreach(var c in party)
                    Check(c.company>0 && c.visiting<0 && place.seats[c.seat]==Vector3Int.FloorToInt(c.position/.25f)
                        && party.All(a=>a==c || (a.position-c.position).magnitude>=(c.diameter+a.diameter)*.125f),
                        "Уличная встреча вне мест или пересечение");
            }
            foreach(var party in people.Where(c=>c.company!=0 && c.meeting==null).GroupBy(c=>c.company))
            {
                int lot=At(party.First());
                Check(party.All(c=>At(c)==lot) && party.Any(c=>c.lot==lot),"Гости без хозяина");
            }
            foreach(var room in people.Where(c=>c.meeting==null).GroupBy(At))
            {
                var house=plan.houses[room.Key];
                Check(room.Where(c=>c.company!=0).Select(c=>c.company).Distinct().Count()<=1,"Стол занят дважды");
                foreach(var c in room)
                {
                    var cell=house.Local(Vector3Int.FloorToInt(c.position/.25f));
                    Check(house.FitsResident(cell.x,cell.z),"Житель в мебели");
                    if(c.company!=0) Check(house.gatheringTable.HasValue &&
                        house.layout.At(cell.x,cell.z)==HousePlan.Room.Living,"Компания без места встречи");
                    Check(room.All(a=>a==c || (a.position-c.position).magnitude>=(c.diameter+a.diameter)*.125f),
                        "Пересечение жильцов и гостей");
                }
            }
        }
        if(!p.Run) Check(p.all.Count(c=>c.pen!=null)==plan.farms.Sum(f=>f.pens.Sum(b=>b.group.Length)),"Группы и реестр");
        if(!p.Run) return;
        LootTests.Distribution(plan,p);
        var gun=new Shotgun();
        EquipBreach(p);
        p.Assemble(gun);
        var right=gun.Build(1).round;
        Check(gun.Build(0).round.power==108 && right.payload==GunCard.Blast && right.power==72,"Программы пробоя");
    }

    static void Wall(MaterialLibrary lib,bool diagonal, bool blast)
    {
        var registry=new MaterialRegistry();
        registry.Build(lib,30);
        var e=new TestFixture(registry,777,1,3,6,30).Make(48,32,48);
        var fp=new FreeParticles(e.w,e.ops,registry,128);
        fp.SetLibrary(lib);
        byte hull=fp.hull;
        Check(hull>0 && MaterialStrength.Get("Hull",MatKind.Solid)==250,"Прочность оболочки");
        var v=diagonal ? new Vector3(1,0,1).normalized : Vector3.right;
        var at=new Vector3(16.5f,14.5f,16.5f);
        for(int x=0;x<48;x++)
        for(int z=0;z<48;z++)
        {
            float depth=Vector3.Dot(new Vector3(x-16,0,z-16),v);
            if(depth<0 || depth>=8) continue;
            for(int y=1;y<32;y++) e.ops.Create(e.w.Idx(x,y,z),hull);
        }
        var center=Vector3Int.FloorToInt(at);
        int index=e.w.Idx(16,14,16);
        for(int i=0;i<100;i++) fp.Breach(center,v,i%2==0?32:96);
        Check(e.w.g[index]==hull && fp.dmg[index]==0,"Слабые выстрелы накапливают урон");
        var gun=new Shotgun(lib,registry);
        gun.programs[0]=new[]{GunCard.Stone,GunCard.Power,GunCard.Power,blast?GunCard.Blast:GunCard.Power};
        var shots=new Projectiles(e.w,registry,fp,e.ops,lib);
        try
        {
            var r=gun.Build(0).round;
            for(int i=0;i<12;i++)
            {
                shots.Spawn(at-10*v,v*r.speed,at,r);
                for(int j=0;j<12;j++) shots.Step(.02f);
                if(i==0) Check(fp.dmg[index]>0 && e.w.g[index]==hull,"Усиленный выстрел не оставил урон");
            }
            for(int y=6;y<20;y++)
            for(int x=12;x<32;x++)
            for(int z=12;z<32;z++)
                if(Mathf.Abs((x-16)*v.z-(z-16)*v.x)<=3)
                    Check(e.w.g[e.w.Idx(x,y,z)]==0,$"Неполный пролом {x},{y},{z}, диагональ {diagonal}");
        }
        finally { shots.Dispose(); }
    }

    internal enum Pair { Automatic, Manual, Fan, Nodes }
    internal static void Escape(VillagePlan plan,MaterialLibrary lib,StringBuilder report,Pair mode=Pair.Automatic)
    {
        const float vs=.25f;
        int x=plan.impact.x+plan.InsideRadius,z=plan.impact.z;
        var reg=new MaterialRegistry();
        reg.Build(lib,30);
        var e=new TestFixture(reg,777,1,3,6,30).Make(96,256,96);
        var w=e.w;
        var fp=new FreeParticles(w,e.ops,reg,64);
        fp.SetLibrary(lib);
        var generator=new ColumnGenerator(plan.Seed,256,new GenSettings(),lib,plan);
        var col=new WorldColumn(16);
        w.SetWindow((x>>4)-2,(z>>4)-2);
        for(int i=0;i<6;i++)
        for(int j=0;j<6;j++)
        {
            col.Reset((x>>4)-2+i,(z>>4)-2+j);
            generator.Fill(col);
            col.IndexMaterials();
            col.Install(w,e.ops,fp);
        }
        var walker=new PlayerController(w,reg){height=12*vs,radius=3*vs};
        using var campaign=new VillagePopulation(plan,vs);
        var gun=new Shotgun(lib,reg);
        if(mode==Pair.Nodes)
        {
            gun.nodes=RemasterTests.Breach(campaign,lib,reg);
        }
        else
        {
            EquipBreach(campaign);
            campaign.Assemble(gun);
        }
        if(mode is Pair.Manual or Pair.Fan)
        {
            campaign.Connect(w,reg,e.ops,walker,null,lib,null);
            var draft=new VillagePopulation.Draft(campaign);
            if(mode==Pair.Fan)
            {
                draft.build.manual=true;
                for(int side=0;side<2;side++)
                {
                    int id=draft.Rack.Add(new GunArtifact(GunNode.Barrel,new GunStep(GunOp.Split,4),new GunStep(GunOp.Fan)));
                    draft.Rack.Put(GunNode.Barrel,side,0,id);
                }
                draft.Refresh();
                Check(draft.preview.Preview(0).round.ContactEnergy==27 &&
                    draft.preview.Preview(1).round.ContactEnergy==36,"Разделённый заряд ниже порога");
                // Для прорыва заменить деление полными копиями на обоих дулах.
                draft.BreachPair();
                draft.build.manual=true;
                for(int side=0;side<2;side++)
                {
                    int id=draft.Rack.Add(new GunArtifact(GunNode.Barrel,new GunStep(GunOp.Multiply,2),new GunStep(GunOp.Repeat)));
                    draft.Rack.Put(GunNode.Barrel,side,0,id);
                }
            }
            else
            {
                Check(draft.build.SetShell(draft.parts,1,GunCard.Deposit),"Вторая пуля без взрыва");
                draft.Rack.Put(GunNode.Receiver,1,2,5);
            }
            draft.Refresh();
            Check(draft.Commit(gun),"Сборка для маршрута");
        }
        var shots=new Projectiles(w,reg,fp,e.ops,lib);
        try
        {
            int y=60;
            while(y>0 && !reg.Walkable(w.g[w.Idx(x-10,y,z)])) y--;
            var start=new Vector3(x-10,y+3,z+.5f)*vs;
            walker.pos=start;
            void Walk(int steps)
            {
                for(int i=0;i<steps && !campaign.won;i++)
                {
                    walker.Step(.02f,0,vs,1,0,i==23 || i==49);
                    campaign.CheckExit(walker.pos,walker.radius,.02f);
                }
            }
            Walk(70);
            Check(!campaign.won && walker.pos.x/vs<x,"Проход без оружия");
            int count=0, peak=0;
            var muzzle=new Vector3(x-10,y+9.5f,z+.5f);
            if(mode==Pair.Nodes)
            {
                var nodes=gun.nodes;
                nodes.launch=p=>shots.LaunchGraph(nodes,p,muzzle,muzzle+Vector3.right*14);
                foreach(int dy in new[]{5,12})
                {
                    muzzle.y=y+dy;
                    int low=dy==5?1:8,high=dy==5?7:13;
                    bool Closed()
                    {
                        for(int h=low;h<=high;h++)
                        for(int u=-3;u<=3;u++)
                        for(int d=-1;d<=9;d++)
                            if(w.g[w.Idx(x+d,y+h,z+u)]==fp.hull)return true;
                        return false;
                    }
                    for(int i=0;i<20 && Closed();i++)
                    {
                        Check(nodes.Pull(),"Спуск на маршруте");
                        peak=Math.Max(peak,shots.GraphCount);
                        for(int step=0;step<12;step++)shots.Step(.02f);
                        count++;
                        Check(nodes.Reload(),"R на маршруте");nodes.Step(nodes.Remaining+.01f);
                    }
                    if(Closed())
                    {
                        for(int h=low;h<=high;h++)
                        for(int u=-3;u<=3;u++)
                        for(int d=-1;d<=9;d++)
                        {
                            int cell=w.Idx(x+d,y+h,z+u);
                            Check(w.g[cell]!=fp.hull,$"Оболочка осталась в ({d},{h},{u}), урон {fp.dmg[cell]}, касаний {shots.GraphContacts}, цель {shots.LastGraphHit}, загружена {w.chunkLoaded[w.ChunkOf(cell)]}");
                        }
                    }
                }
            }
            while(mode!=Pair.Nodes && count<12 && Enumerable.Range(0,9).Any(i=>w.g[w.Idx(x+i,y+9,z)]==fp.hull))
            {
                gun.Tick(2);
                Check(gun.Fire(out var shot),"Очередь оружия");
                for(int j=0;j<shot.Count;j++)
                {
                    var offset=shot.SplitOffset(j);
                    var dir=new Vector3(1,offset.y,-offset.x).normalized;
                    shots.Spawn(muzzle,dir*shot.Branch(j).speed,muzzle+dir*10,shot.Branch(j));
                }
                peak=Math.Max(peak,shots.Count);
                for(int i=0;i<10;i++) shots.Step(.02f);
                count++;
            }
            // Выгрузка и восстановление всех колонок, затронутых прорезью.
            for(int i=x>>4;i<=(x+9)>>4;i++)
            for(int j=(z-6)>>4;j<=(z+6)>>4;j++)
            {
                col.Capture(w,fp,i,j);
                col.IndexMaterials();
                col.Install(w,e.ops,fp);
            }
            Walk(90);
            Check(campaign.won,$"Не прошёл через пролом {count} выстрелов, {walker.pos/vs}, стена {x}, грунт {y}");
            report.AppendLine($"PASS Выход 6 × 12 после возврата колонок, семя {plan.Seed}, {mode}, выстрелов {count}, пик пуль {peak}");
        }
        finally { walker.Dispose(); shots.Dispose(); fp.Dispose(); }
    }

    internal static void CheckRun(VillagePlan plan,MaterialLibrary lib,StringBuilder report)
    {
        LootTests.Catalog();
        report.AppendLine("PASS Л02 · снимок каталога, проверка ID, узлов, материалов и шансов");
        VillagePopulation.CheckBaseline(report);
        VillagePopulation.CheckProfiles(report);
        var timer=new EvolutionClock(new float[]{1,2,4,8});
        var marks=new[]{1,3,7,15,23,31};
        timer.Advance(0,_=>throw new InvalidOperationException("Пауза"));
        for(int i=0;i<marks.Length;i++)
        {
            timer.Advance(marks[i]*60-timer.elapsed-.25,_=>throw new InvalidOperationException("Ранний импульс"));
            timer.Advance(.25,n=>Check(n==i+1,"Номер цикла"));
            Check(timer.cycle==i+1,"Пропущен импульс");
        }
        var fast=new EvolutionClock(new[]{.1f});
        fast.Advance(18,_=>{});
        Check(fast.cycle==3,"Дробный интервал");
        report.AppendLine("PASS Импульсы 1/3/7/15/23/31, пауза, три шага за кадр");
        using var p=new VillagePopulation(plan,.25f);
        using var copy=new VillagePopulation(plan,.25f);
        Census(plan,p);
        Check(p.rifles.Select(g=>(g.lot,g.holder)).SequenceEqual(copy.rifles.Select(g=>(g.lot,g.holder))),
            "Повторяемость выдачи ружей");
        report.AppendLine($"PASS Ружья • дворов без дома игрока {plan.farms.Count(f=>f.lot>0 && f.people>0)}, ружей {p.rifles.Count}, в руках в зоне {p.all.Count(c=>c.rifle!=null)}");
        var config=new EvolutionSettings { mutationChance=1,division=0,perLevel=0 };
        p.Configure(config);
        copy.Configure(config);
        copy.all.Reverse();
        p.Mutate(1);
        p.Mutate(1);
        copy.Mutate(1);
        Check(p.all.All(c=>c.traits.Count==1 && copy.all.Any(a=>a.id==c.id && a.position==c.position &&
            a.kind==c.kind && c.traits.SequenceEqual(a.traits))),"Зависимость эволюции от порядка");
        p.CheckStatOrder(copy,report);
        var parent=p.all.First(c=>c.rifle!=null);
        // Переносим единственный экземпляр на участника стенда, остальные жители исключаются.
        var holder=p.all.First(c=>c.carriedFind?.Part==GunPart.Fork);
        var fork=holder.carriedFind;
        holder.carriedFind=null;
        parent.carriedFind=fork;
        fork.carrier=parent.id;
        parent.scars=new BodyScars();
        parent.scars.Remember(11,new Vector3Int(0,102,0));
        parent.life.SetFraction(.5f);
        var rifle=parent.rifle;
        config.division=1;
        p.Configure(config);
        p.all.RemoveAll(c=>c!=parent);
        p.Mutate(2);
        Check(p.all.Count==2 && !parent.life.Dead,"Первый митоз");
        var siblings=p.all.ToArray();
        siblings[0].scars.Repair(11);
        Check(siblings[0].scars.Count==0 && siblings[1].scars.Count==1 && parent.scars.Count==1,
            "Независимые повреждения потомков");
        p.Mutate(3);
        Check(p.all.Count==4 && p.all.Count(c=>c.rifle==rifle && rifle.holder==c.id)==1 &&
            p.all.All(c=>c.generation==2 && Mathf.Approximately(c.life.HP/c.life.Max,.5f)),"Наследование митоза");
        foreach(var c in p.all)
        {
            c.life.Hit(new ActorHit(100000,DamageType.Physical,"Тест"));
            p.Loot(c);
        }
        Check(p.drops.Count(d=>d.fixedPart==GunPart.Fork)==1 && p.drops.Contains(fork),"Одна развилка на карту");
        Check(p.drops.Count(d=>d.split)==3,"Гарантированные награды трёх делений");
        var origin=(Vector3)plan.impact*.25f;
        p.CheckExit(origin,.75f,.05f);
        p.CheckExit(origin+Vector3.right*(plan.outerRadius+4)*.25f,.75f,.05f);
        Check(!p.won,"Выход телепортом");
        for(int r=plan.InsideRadius-1;r<=plan.outerRadius+3;r++)
            p.CheckExit(origin+Vector3.right*r*.25f,.75f,.05f);
        Check(p.won,"Выход за край");
        report.AppendLine("PASS Реестр, порядок мутаций, митоз 1 → 2 → 4, один ТОЗ, награды, граница");
        if(Application.isPlaying)
        {
            WorkshopTests.Run(plan,lib,report);
            Escape(plan,lib,report);
        }
        Wall(lib,false,false);
        Wall(lib,true,true);
        report.AppendLine("PASS Стык чанков, порог 100, физические снаряды 108 и 144, прямой и диагональный пролом");
    }
}
