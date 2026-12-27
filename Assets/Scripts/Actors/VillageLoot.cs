using System.Collections.Generic;
using UnityEngine;

internal sealed partial class VillagePopulation
{
    internal sealed partial class Creature
    {
        internal readonly List<long> rights=new();
    }
    internal bool Run => village.ImpactMode;
    internal readonly List<Relic> drops=new(),bag=new();
    readonly HashSet<long> paid=new();
    readonly HashSet<int> splits=new();
    readonly HashSet<int> forkRoots=new();
    readonly HashSet<int> rewardedDeaths=new();
    internal int RunShards=>loadout.rack.shards;
    internal int RunArtifacts=>loadout.rack.items.Count;
    internal bool AwardShard(int creatureId)
    {
        if(!Run || !rewardedDeaths.Add(creatureId)) return false;
        loadout.rack.shards++;
        pickup=$"+1 осколок   •   Всего {loadout.rack.shards}";
        pickupTime=2.2f;
        return true;
    }
    string pickup;
    float pickupTime;
    void Stash(Relic item)
    {
        var bundle=item.Part switch
        {
            GunPart.Artifact=>item.artifact,
            GunPart.Timer=>new GunArtifact(GunNode.Barrel,new GunStep(GunOp.Timer),new GunStep(GunOp.Guide)),
            GunPart.Split=>new GunArtifact(GunNode.Barrel,new GunStep(GunOp.Split,4),new GunStep(GunOp.Fan)),
            GunPart.Trail when item.substance!=0=>new GunArtifact(GunNode.Barrel,new GunStep(GunOp.Trail,item.substance),new GunStep(GunOp.Wave)),
            GunPart.Boost or GunPart.Trail=>new GunArtifact(GunNode.Receiver,new GunStep(GunOp.Damage,1.1f),new GunStep(GunOp.Stability,1.25f)),
            _=>null
        };
        if(bundle!=null) loadout.rack.Add(bundle);
        else if(item.slot || item.Part is GunPart.Substance or GunPart.Power ||
            RunParts.Shell(item.Part)!=GunCard.Empty && !item.component)
        {
            Apply(item);
            if(shooter!=null) Assemble(shooter.RunGun);
        }
        else
        {
            if(parts.Has(item.Part) || bag.Exists(other=>other.Part==item.Part)) return;
            bag.Add(item);
        }
        pickup=item.Title;
        pickupTime=2.2f;
    }

    static readonly GunPart[] finds={GunPart.Spray,GunPart.Generator,GunPart.Displacer,
        GunPart.Absorber,GunPart.Compressor,GunPart.Exchange,GunPart.Replicator,GunPart.Reflector,
        GunPart.LongScope,GunPart.Damper,GunPart.Converter,GunPart.Blast,GunPart.Scope,GunPart.Stock};

    internal void Components()
    {
        // Детали на центральной улице доступны до первого импульса с обеих сторон.
        var start=village.StreetPoint(village.home);
        for(int side=-1;side<=1;side+=2)
        for(int i=0;i<5;i++)
        {
            int x=start.x+side*(45+i*85);
            var position=new Vector3(x+.5f,VillagePlan.Ground+1,village.RouteZ(x)+.5f)*vs;
            drops.Add(new Relic {position=position,component=true,slot=i==0,kind=i==3?Mutation.Detonation:Mutation.Strength});
        }
        void Cache(Vector3Int at,GunPart part)
        {
            if(village.InZone(at)) drops.Add(new Relic {position=((Vector3)at+Vector3.one*.5f)*vs,fixedPart=part});
        }
        for(int j=0;j<10;j++)
        {
            int side=(j&1)==0 ? 1 : -1;
            int x=start.x+side*(70+48*(j/2));
            Cache(new Vector3Int(x,VillagePlan.Ground+1,village.RouteZ(x)+side*4),finds[j]);
        }
        // Центр удара совпадает с кроватью. Образец лежит на удалённом конце улицы.
        int site=start.x+460;
        Cache(new Vector3Int(site,VillagePlan.Ground+1,village.RouteZ(site)),GunPart.Sample);
        int converter=start.x-215;
        Cache(new Vector3Int(converter,VillagePlan.Ground+1,village.RouteZ(converter)),GunPart.Converter);
        for(int i=1;i<village.houses.Length;i++)
        {
            var house=village.houses[i];
            if(house.household==HousePlan.Household.Workshop) Cache(house.entry,GunPart.Stock);
            if(all.Exists(c=>c.Person && c.lot==i && c.resident?.role=="role.hunter"))
                Cache(house.entry,GunPart.Scope);
        }
    }

    internal void Loot(Creature c)
    {
        var random=new SimRandom((uint)village.Seed);
        if(Run && library!=null && registry!=null)
        {
            random.Seed(1939,c.id);
            int roll=random.Ri(4);
            if(roll==0)
                drops.Add(new Relic {position=c.position,fixedPart=finds[random.Ri(finds.Length)]});
            else if(roll==1)
            {
                var node=(GunNode)random.Ri(2);
                drops.Add(new Relic {position=c.position,fixedPart=GunPart.Artifact,
                    artifact=GunArtifact.Generate(village.Seed,~c.id,node,library)});
            }
            else if(registry.n>1)
            {
                int start=random.Ri(registry.n-1);
                for(int i=0;i<registry.n-1;i++)
                {
                    byte id=(byte)(1+(start+i)%(registry.n-1));
                    var mat=library.materials[id];
                    if(mat.name is "Stone" or "Sand" or "Oil" or "Water" ||
                        parts.bodies.Contains(GunMaterial.Body(id))) continue;
                    drops.Add(new Relic {position=c.position,fixedPart=GunPart.Substance,
                        substance=id,substanceName=mat.name});
                    break;
                }
            }
        }
        random.Seed(781,c.id);
        int n=c.traits.Count;
        if(n>0 && random.Rf()<Mathf.Min(1,.1f+.15f*n))
        {
            int start=random.Ri(n);
            for(int j=0;j<n;j++)
            {
                int i=(start+j)%n;
                if(!paid.Add(c.rights[i])) continue;
                drops.Add(new Relic {kind=c.traits[i],substance=c.substance,position=c.position});
                if(c.traits[i]==Mutation.Reflex)
                    drops.Add(new Relic {position=c.position,fixedPart=GunPart.Mark});
                break;
            }
        }
        foreach(int parent in c.ancestors)
            if(!splits.Contains(parent) && !all.Exists(other=>other.Alive && other.ancestors.Contains(parent)))
            {
                splits.Add(parent);
                if(c.ancestors.Count>1 && forkRoots.Add(c.root))
                    drops.Add(new Relic {position=c.position,fixedPart=GunPart.Fork});
                drops.Add(new Relic {position=c.position,split=true});
            }
    }

    internal bool won;
    internal bool Ended => won || hero.life.Dead;
    Vector3 previous;
    bool traversing;
    float Radius(Vector3 position) => new Vector2(position.x/vs-village.impact.x,position.z/vs-village.impact.z).magnitude;
    internal void CheckExit(Vector3 position,float radius,float dt)
    {
        if(won) return;
        float r=Radius(position),before=Radius(previous);
        // Переход через стену занимает несколько шагов. Скачок координат не засчитываем.
        float speedLimit=Mathf.Max(30,hero?.DodgeSpeedLimit??0);
        bool step=(position-previous).sqrMagnitude <= Mathf.Pow(.5f+Mathf.Min(.05f,dt)*speedLimit,2);
        if(!step || r<village.InsideRadius) traversing=false;
        else if(before<village.InsideRadius) traversing=true;
        if(traversing && r>=village.outerRadius+radius/vs) won=true;
        previous=position;
    }

    internal void DrawRun(bool paused,Camera cam)
    {
        if(Ended)
        {
            GUI.Box(new Rect(Screen.width/2-180,Screen.height/2-34,360,68),
                (won?"Вы выбрались из деревни":"Вы погибли • "+hero.life.Last.source)+
                $"\nВремя {clock.elapsed/60:F1} мин    Циклов {clock.cycle}\nR — начать заново");
            return;
        }
        if(Event.current.type!=EventType.Repaint) return;
        var target=new Vector3(village.impact.x*vs,hero.pos.y,village.impact.z*vs);
        var delta=hero.pos-target;
        string goal=$"До оболочки {Mathf.Max(0,village.InsideRadius*vs-delta.magnitude):F0} м";
        var gun=shooter?.RunGun;
        bool slot=parts.Has(GunPart.Slot),blast=parts.Has(GunPart.Blast);
        int power=parts.power;
        int storedPower=0;
        bool storedBlast=false;
        foreach(var item in bag)
        {
            if(item.Part==GunPart.Power) storedPower++;
            if(item.Part==GunPart.Blast) storedBlast=true;
        }
        bool ready=gun!=null && shooter.CanBreach;
        bool inBag=slot && power+storedPower>=2 && (blast || storedBlast || power+storedPower>=3);
        if(!ready && inBag) goal="G — собрать для прорыва";
        if(!ready && !inBag)
        {
            Relic nearest=null;
            foreach(var d in drops)
                if(d.component && (!d.slot || !slot) &&
                    (d.slot || d.kind!=Mutation.Detonation || !blast && !storedBlast) &&
                    (nearest==null ||
                    (d.position-hero.pos).sqrMagnitude<(nearest.position-hero.pos).sqrMagnitude)) nearest=d;
            if(nearest!=null)
            {
                delta=nearest.position-hero.pos;
                goal=$"{nearest.Title} на улице • {delta.magnitude:F0} м";
            }
        }
        if(cam && (ready || !inBag))
        {
            var dir=cam.WorldToScreenPoint(hero.pos+delta.normalized)-cam.WorldToScreenPoint(hero.pos);
            goal+="   "+"→↗↑↖←↙↓↘"[(Mathf.RoundToInt(Mathf.Atan2(dir.y,dir.x)*4/Mathf.PI)+8)%8];
        }
        shooter?.DrawRunHud();
        float top=paused?GameTabs.Height:0;
        if(pickupTime>0) GUI.Box(new Rect(Screen.width/2-145,top+102,290,25),pickup+"   ·   G");
        string status=paused?"Пауза · "+residents[0].fullName:gun?.Remaining>0?"Перелом":$"Патрон {gun?.Next+1}";
        GUI.Box(new Rect(Screen.width/2-300,top+8,600,32),
            $"{status}    ПКМ прицел   Shift бег   G мастерская ({bag.Count})   Осколки {loadout.rack.shards}   L зарядить");
        GUI.Box(new Rect(Screen.width/2-220,top+71,440,24),goal+"    •    R — заново");
    }

    void Collect(float dt)
    {
        if(Ended) return;
        CheckExit(hero.pos,hero.radius,dt);
        if(won) { world?.sound?.Cue("Pickup",.75f,.6f); return; }
        pickupTime-=dt;
        bool picked=false;
        foreach(var rifle in rifles)
        {
            if(rifle.holder!=0 || (rifle.position-hero.pos).sqrMagnitude>2.25f ||
                !Clear(hero.Bounds.center,rifle.position+Vector3.up*vs)) continue;
            rifle.holder=-1; // Герой разобрал ружьё. Возвращать его двору уже нельзя.
            picked=true;
            Stash(new Relic {kind=Mutation.Reflex});
        }
        for(int i=drops.Count-1;i>=0;i--)
        {
            var item=drops[i];
            if((hero.pos-item.position).sqrMagnitude>3*3) continue;
            Stash(item);
            picked=true;
            drops.RemoveAt(i);
        }
        if(picked) world?.sound?.Cue("Pickup",.52f);
    }

    internal void Markers(Camera camera)
    {
        if(!camera || Ended) return;
        // Короткое предупреждение над видимой угрозой. Маркеры не выдают людей за стеной.
        foreach(var c in active)
        {
            if(!c.Alive || !c.visible) continue;
            string action=c.diving ? "Пике" : c.growing>0 ? "Митоз" : c.callTime>0 ? "Зов" :
                c.shotFlash>0 ? "Огонь" : c.charge>0 ? "Таран" :
                c.rifle?.rounds==0 ? "Заряжает" : c.intent==Intent.Flank ? "Обход" :
                c.intent==Intent.Reposition ? "Манёвр" : c.anger>0 ? "Ярость" : null;
            if(action==null && c.life.HP>=c.life.Max) continue;
            var at=camera.WorldToScreenPoint(c.body.Bounds.center+Vector3.up*c.body.height*.6f);
            if(at.z<=0) continue;
            float left=at.x-32,top=Screen.height-at.y-8;
            var old=GUI.color;
            GUI.color=Color.black;
            GUI.DrawTexture(new Rect(left-1,top-1,66,6),Texture2D.whiteTexture);
            GUI.color=action!=null ? new Color(1,.35f,.2f) : new Color(.7f,.9f,.3f);
            GUI.DrawTexture(new Rect(left,top,64*c.life.HP/c.life.Max,4),Texture2D.whiteTexture);
            GUI.color=old;
            if(action!=null) GUI.Box(new Rect(left-10,top-24,84,22),action);
        }
        foreach(var rifle in rifles)
        {
            if(rifle.holder!=0 || (rifle.position-hero.pos).sqrMagnitude>24*24) continue;
            var at=camera.WorldToScreenPoint(rifle.position);
            if(at.z>0) GUI.Box(new Rect(at.x-50,Screen.height-at.y-11,100,22),"Ружьё");
        }
        foreach(var item in drops)
        {
            if((item.position-hero.pos).sqrMagnitude>48*48) continue;
            var p=camera.WorldToScreenPoint(item.position);
            if(p.z>0) GUI.Box(new Rect(p.x-55,Screen.height-p.y-11,110,22),"◆ "+item.Title);
        }
    }
}
