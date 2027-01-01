using System.Collections.Generic;
using UnityEngine;

internal sealed partial class VillagePopulation
{
    internal sealed partial class Creature
    {
        internal readonly List<long> rights=new();
    }
    internal bool Run => village.ImpactMode;
    internal readonly List<Relic> drops=new();
    readonly HashSet<long> paid=new();
    readonly HashSet<int> splits=new();
    readonly HashSet<int> rewardedDeaths=new();
    internal int RunShards=>shooter?.RunGun.nodes?.Points??loadout.rack.shards;
    internal int RunArtifacts=>loadout.rack.items.Count;
    internal bool AwardShard(int creatureId)
    {
        if(!Run || !rewardedDeaths.Add(creatureId)) return false;
        if(shooter?.RunGun.nodes is NodeWeapon nodes)
        {
            if(!nodes.Kill(creatureId))return false;
            pickup=$"+1 очко развития   •   Всего {nodes.Points}";
            pickupTime=2.2f;
            return true;
        }
        loadout.rack.shards++;
        pickup=$"+1 осколок   •   Всего {loadout.rack.shards}";
        pickupTime=2.2f;
        return true;
    }
    string pickup;
    float pickupTime;
    int pickedThisStep;
    void Stash(Relic item)
    {
        if(!Apply(item))return;
        pickedThisStep++;
        pickup=pickedThisStep==1 ? item.Title : $"Новые находки ×{pickedThisStep}";
        if(shooter?.RunGun.nodes is NodeWeapon weapon)pickup=$"+{pickedThisStep}   •   Очки развития   {weapon.Points}";
        pickupTime=2.2f;
        var fx=shooter?.Shots?.Effects;
        if(fx==null)return;
        Vector3 from=item.position/vs, to=hero.Bounds.center/vs;
        Color tint=item.substance!=0 && item.substance<library.materials.Count?
            ShotAppearance.Neon(library.materials[item.substance].color,Color.cyan):GunPaint.Mint;
        fx.Pickup(from,to,shooter.PickupTarget,tint);
    }

    internal void Loot(Creature c)
    {
        if(!Run || c.retired || c.excluded || !lootDeaths.Add(c.id))return;
        ReleaseFind(c);
        if(shooter?.RunGun.nodes!=null)return;
        var random=new SimRandom((uint)village.Seed);
        if(Run && library!=null && registry!=null)
        {
            random.Seed(1939,c.id);
            int roll=random.Ri(4);
            if(roll==1)
            {
                var node=(GunNode)random.Ri(2);
                drops.Add(new Relic {id=++nextDrop,position=c.position+Vector3.up*vs,fixedPart=GunPart.Artifact,
                    artifact=GunArtifact.Generate(village.Seed,~c.id,node,library)});
            }
            else if(roll>1 && registry.n>1)
            {
                int start=random.Ri(registry.n-1);
                for(int i=0;i<registry.n-1;i++)
                {
                    byte id=(byte)(1+(start+i)%(registry.n-1));
                    var mat=library.materials[id];
                    if(mat.name is "Stone" or "Sand" or "Oil" or "Water" ||
                        parts.bodies.Contains(GunMaterial.Body(id))) continue;
                    drops.Add(new Relic {id=++nextDrop,position=c.position+Vector3.up*vs,fixedPart=GunPart.Substance,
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
                drops.Add(new Relic {id=++nextDrop,kind=c.traits[i],substance=c.substance,position=c.position+Vector3.up*vs});
                break;
            }
        }
        foreach(int parent in c.ancestors)
            if(!splits.Contains(parent) && !all.Exists(other=>other.Alive && other.ancestors.Contains(parent)))
            {
                splits.Add(parent);
                drops.Add(new Relic {id=++nextDrop,position=c.position+Vector3.up*vs,split=true});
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

    internal readonly XenoProjection projection=new();

    internal void DrawRun(bool paused,Camera cam,RenderOptions options)
    {
        if(Ended)
        {
            float width=Mathf.Min(440,Screen.width-16);
            var r=new Rect((Screen.width-width)/2,won?Screen.height/2-70:Mathf.Max(0,Screen.height-162),width,136);
            var color=won?GunPaint.Mint:GunPaint.Red;
            XenoMenu.Frame(r,color,64);
            XenoMenu.Title(r.x+18,r.y+8,width-34,won?"Вы выбрались из деревни":"Вы погибли • "+hero.life.Last.source,
                won?XenoMenu.Words.target:XenoMenu.Words.danger,color,19);
            GunPaint.Label(r.x+18,r.y+71,width-36,26,$"Время {clock.elapsed/60:F1} мин    ·    Циклов {clock.cycle}",GunPaint.Text,16);
            GunPaint.Label(r.x+18,r.y+98,width-36,26,"R   Начать заново",color,15,true);
            return;
        }
        if(Event.current.type!=EventType.Repaint) return;
        DrawProjection(cam,options);
        float top=paused?GameTabs.Height:0;
        if(pickupTime>0) XenoMenu.Banner(new Rect(Screen.width/2-145,top+102,290,25),pickup+"   ·   G",GunPaint.Mint);
        if(paused)
        {
            float width=Mathf.Min(522,Screen.width-16);
            var r=new Rect((Screen.width-width)/2,top+12,width,64);
            XenoMenu.Frame(r,GunPaint.Gold);
            XenoMenu.Title(r.x+18,r.y+8,92,"Пауза",XenoMenu.Words.pause,GunPaint.Gold);
            GunPaint.Label(r.x+118,r.y+8,width-136,24,residents[0].fullName,GunPaint.Text,16,true);
            GunPaint.Label(r.x+118,r.y+32,width-136,24,"Tab   Проекция      ·      R   Заново",GunPaint.Soft,14);
        }
    }

    internal Material PrepareProjection(Camera cam,RenderOptions options)
    {
        if(!cam || shooter==null || clock==null || projection.Open>=1 ||
            options.panelTransparency>=100 && projection.Open<=0)
            return null;
        return shooter.ProjectHud(options,ProjectionData(cam),vs);
    }

    internal void DrawProjection(Camera cam,RenderOptions options)
    {
        if(!cam || shooter==null || clock==null || projection.Open<=0) return;
        shooter.DrawRunHud(cam,options,ProjectionData(cam));
    }

    XenoHud.Readout ProjectionData(Camera cam)
    {
        var target=new Vector3(village.impact.x*vs,hero.pos.y,village.impact.z*vs);
        var delta=hero.pos-target;
        string goal="До оболочки";
        float distance=Mathf.Max(0,village.InsideRadius*vs-delta.magnitude);
        bool slot=parts.Has(GunPart.Slot),blast=parts.Has(GunPart.Blast);
        bool ready=shooter.CanBreach;
        bool remaster=shooter.RunGun.nodes!=null;
        bool inBag=!ready && !remaster && shooter.BreachReady(parts);
        if(!ready && inBag) goal="G — собрать для прорыва";
        if(!ready && !inBag)
        {
            Relic nearest=null;
            foreach(var d in drops)
                if(d.essential && (remaster || d.Part==GunPart.Slot && !slot ||
                    d.Part==GunPart.Power && parts.power<3 || d.Part==GunPart.Blast && !blast) &&
                    (nearest==null || (d.position-hero.pos).sqrMagnitude<(nearest.position-hero.pos).sqrMagnitude)) nearest=d;
            if(nearest!=null)
            {
                delta=nearest.position-hero.pos;
                goal=remaster?"Очко развития":nearest.Title;
                distance=delta.magnitude;
            }
            else if(parts.CanBreach)
            {
                goal="Порог выше штатной сборки · G — проверить выстрел";
                inBag=true;
            }
        }
        // Взгляд вниз не меняет азимут. Под камерой точка опоры героя
        // может оказаться за ближней плоскостью проекции.
        var dir=hero.Actor && hero.Actor.EyeView ?
            new Vector3(Vector3.Dot(cam.transform.right,delta),Vector3.Dot(Vector3.Cross(cam.transform.right,Vector3.up),delta),0) :
            cam.WorldToScreenPoint(hero.pos+delta.normalized)-cam.WorldToScreenPoint(hero.pos);
        return new XenoHud.Readout {
            open=projection.Open, seconds=(int)System.Math.Ceiling(clock.Remaining),
            fraction=clock.FractionLeft, alert=clock.Remaining<=config.warningSeconds,
            cycle=clock.cycle,enemies=projection.Open>0?Living:0,shards=RunShards,unread=UnreadCount,
            goal=goal,workshop=inBag,metres=Mathf.RoundToInt(distance),bearing=Mathf.Atan2(dir.x,dir.y)
        };
    }

    internal bool CanCollect(Relic item)
    {
        if(item.collected || !Locate(item) || (hero.pos-item.position).sqrMagnitude>9)return false;
        return Clear(hero.Bounds.center,item.position);
    }

    void Collect(float dt)
    {
        if(Ended) return;
        CheckExit(hero.pos,hero.radius,dt);
        if(won) { world?.sound?.Cue("Pickup",.75f,.6f); return; }
        pickupTime-=dt;
        pickedThisStep=0;
        foreach(var rifle in rifles)
        {
            if(rifle.holder!=0 || (rifle.position-hero.pos).sqrMagnitude>2.25f ||
                !Clear(hero.Bounds.center,rifle.position+Vector3.up*vs)) continue;
            rifle.holder=-1; // Герой разобрал ружьё. Возвращать его двору уже нельзя.
            Stash(new Relic {id=-(1+rifles.IndexOf(rifle)),kind=Mutation.Reflex,position=rifle.position});
        }
        for(int i=drops.Count-1;i>=0;i--)
        {
            var item=drops[i];
            if(!CanCollect(item))continue;
            Stash(item);
            if(item.furniture.HasValue)fixtures.Remove(item.furniture.Value);
            drops.RemoveAt(i);
        }
        if(pickedThisStep>0) world?.sound?.Cue("Pickup",.27f,.82f);
    }

    Texture2D findAtlas;
    internal void Markers(Camera camera)
    {
        if(!camera || Ended) return;
        // Короткое предупреждение над видимой угрозой. Маркеры не выдают людей за стеной.
        foreach(var c in active)
        {
            if(!c.Alive || !c.visible || c.body.HiddenFromPlayer) continue;
            string action=c.diving ? "Пике" : c.growing>0 ? "Митоз" : c.callTime>0 ? "Зов" :
                c.shotFlash>0 ? "Огонь" : c.charge>0 ? "Таран" :
                c.rifle?.rounds==0 ? "Заряжает" : c.intent==Intent.Flank ? "Обход" :
                c.intent==Intent.Reposition ? "Манёвр" : c.anger>0 ? "Ярость" : null;
            var tissue=c.life.tissue;
            if(tissue!=null && action==null)action=c.motor is {Hopping:true} or {UsesHands:true}?c.motor.Gait:
                c.LegPace==0?"Не движется":(c.motor?.Crawling??!tissue.CanWalk)?"Ползёт":
                (c.motor?.footCount??tissue.Feet)==1?"Хромает":c.Person && tissue.Hands==0?"Нет хвата":
                c.woundMarkerUntil>dangerTime?"Ранен":null;
            if(action==null && c.life.HP>=c.life.Max) continue;
            var at=camera.WorldToScreenPoint(c.body.Bounds.center+Vector3.up*c.body.height*.6f);
            if(at.z<=0) continue;
            float left=at.x-32,top=Screen.height-at.y-8;
            var old=GUI.color;
            if(tissue==null)
            {
                GUI.color=Color.black;
                GUI.DrawTexture(new Rect(left-1,top-1,66,6),Texture2D.whiteTexture);
                GUI.color=action!=null ? new Color(1,.35f,.2f) : new Color(.7f,.9f,.3f);
                GUI.DrawTexture(new Rect(left,top,64*c.life.HP/c.life.Max,4),Texture2D.whiteTexture);
            }
            GUI.color=old;
            if(action!=null) XenoMenu.Banner(new Rect(left-10,top-24,84,22),action,GunPaint.Red,12);
        }
        foreach(var rifle in rifles)
        {
            if(rifle.holder!=0 || (rifle.position-hero.pos).sqrMagnitude>24*24) continue;
            var at=camera.WorldToScreenPoint(rifle.position);
            if(at.z>0) XenoMenu.Banner(new Rect(at.x-50,Screen.height-at.y-11,100,22),"Ружьё",GunPaint.Gold,13);
        }
        foreach(var item in drops)
        {
            if(!Locate(item,false) || (item.position-hero.pos).sqrMagnitude>15*15 || !Clear(hero.Bounds.center,item.position))continue;
            var p=camera.WorldToScreenPoint(item.position);
            if(p.z<=0)continue;
            var point=new Vector2(p.x,Screen.height-p.y);
            float pulse=.68f+Mathf.Sin(Time.time*3.2f)*.2f;
            bool remaster=shooter?.RunGun.nodes!=null;
            bool cube=!remaster && item.Part==GunPart.Substance;
            bool plate=!remaster && item.Part is (GunPart.Artifact or GunPart.Power or GunPart.Boost or >=GunPart.Timer and <=GunPart.Reserve);
            if((plate || cube) && !findAtlas)findAtlas=Resources.Load<Texture2D>("Inventory");
            if((plate || cube) && findAtlas)
            {
                var previous=GUI.color;
                var color=cube?library.materials[item.substance].color:Color.white;
                color.a=.7f+.3f*pulse;
                GUI.color=color;
                GUI.DrawTextureWithTexCoords(new Rect(point.x-15,point.y-9,30,18),findAtlas,new Rect(0,cube?0:.5f,1,.5f));
                GUI.color=previous;
            }
            else
            {
                GunPaint.Box(point.x-6,point.y-4,12,8,new Color(.4f,1,.84f,pulse));
                GunPaint.Box(point.x-5,point.y-3,10,6,GunPaint.Ink);
            }
            if((point-Event.current.mousePosition).sqrMagnitude<18*18)
                XenoMenu.Banner(new Rect(point.x-128,point.y-31,256,23),remaster?"+1 очко развития":item.Title,GunPaint.Mint,13);
        }
    }
}
