using System;
using System.Collections.Generic;
using UnityEngine;

internal sealed partial class VillagePopulation : IDisposable
{
    internal sealed partial class Creature
    {
        internal ActorLife life;
        internal PlayerController body;
        internal ActorContact contact;
        internal WeaponMount mount;
        internal float idleSound;
        internal float diameter,height,speed,force,mass,baseSpeed,baseForce,baseMass,baseHealth;
        internal bool Alive => !retired && !life.Dead;
    }

    VoxelWorld world;
    MaterialRegistry registry;
    MaterialLibrary library;
    CellOperations ops;
    PlayerController hero;
    BlockModel human;
    Shooter shooter;
    internal readonly List<Creature> active=new();
    readonly List<Creature> corpses=new();
    readonly Dictionary<Species,BlockModel> shapes=new();
    float refresh;

    internal void Connect(VoxelWorld w,MaterialRegistry reg,CellOperations operations,PlayerController player,
        BlockModel model,MaterialLibrary lib,Shooter shooter)
    {
        world=w; registry=reg; ops=operations; hero=player; human=model; library=lib;this.shooter=shooter;
        opponents.Clear();
        opponents.Add(player);
    }

    static void Size(Creature c)
    {
        (int hp,int width,int tall,float pace,int attack)=c.kind switch
        {
            Species.Human when c.root%3==0 => (150,4,11,2.6f,12),
            Species.Human when c.root%3==2 => (330,6,13,2.1f,18),
            Species.Human => (210,5,12,2.4f,14),
            Species.Bull => (1100,7,11,3f,40),
            Species.Cow => (750,6,10,2.3f,32),
            Species.Horse => (750,6,12,2.3f,32),
            Species.Calf => (280,4,7,2.7f,17),
            Species.Wolf => (160,3,5,4.6f,19),
            Species.Dog when c.root%3==0 => (55,2,3,4.6f,9),
            Species.Dog when c.root%3==2 => (140,3,5,4f,16),
            Species.Dog => (90,3,4,4.3f,12),
            Species.Fox => (50,2,3,4.4f,9),
            Species.Pig => (300,4,5,2.8f,16),
            Species.Boar => (420,5,6,3.8f,30),
            Species.Goat or Species.Sheep => (130,4,6,2.6f,13),
            Species.Ram or Species.Buck => (210,4,6,3f,22),
            Species.Piglet or Species.Kid or Species.Lamb => (65,2,3,3f,8),
            Species.Cat => (30,2,2,4.2f,6),
            Species.Rabbit => (20,2,2,3.6f,3),
            Species.Crow => (8,2,2,5f,4),
            Species.Chick => (2,1,1,1.8f,1),
            Species.Goose => (40,3,4,3f,7),
            Species.Cock => (25,2,3,3f,5),
            _ => (18,2,2,2f,3)
        };
        c.height=tall; c.diameter=width;c.speed=pace;c.force=attack;
        // Диаметр задаёт проход в ограде. Крупный скот сохраняет инерцию при таране.
        c.mass=c.kind switch
        {
            Species.Bull=>4, Species.Cow or Species.Horse=>3.24f,
            _=>Mathf.Max(.12f,width*width*tall/300f)
        };
        c.baseHealth=hp;c.baseForce=attack;c.baseMass=c.mass;c.baseSpeed=pace;
        c.life=new ActorLife(new VitalSettings {maxHP=hp, physical=c.kind==Species.Boar?.25f:0,
            fire=c.kind is Species.Sheep or Species.Ram ? -.5f : 0});
    }

    BlockModel Shape(Species kind)
    {
        if(shapes.TryGetValue(kind,out var model)) return model;
        if(kind==Species.Human)
        {
            if(!human) return null;
            model=UnityEngine.Object.Instantiate(human);
            for(int i=0;i<model.blocks.Count;i++)
            {
                var block=model.blocks[i];
                // Цвет куртки и пятна заражения на голове. Модель героя остаётся общей для его оружия.
                if(block.materialId==10) block.materialId=18;
                if(block.min.y>=10 && block.materialId==8) block.materialId=block.min.x>=0?17:5;
                model.blocks[i]=block;
            }
            shapes.Add(kind,model);
            return model;
        }
        model=ScriptableObject.CreateInstance<BlockModel>();
        model.name=kind.ToString();
        model.library=library;
        shapes.Add(kind,model);
        bool bird=kind is Species.Chick or Species.Hen or Species.Cock or Species.Crow or Species.Goose or Species.Duck;
        bool horns=kind is Species.Bull or Species.Cow or Species.Ram or Species.Buck or Species.Goat;
        int hide=kind switch
        {
            Species.Cow or Species.Sheep or Species.Ram or Species.Goose or Species.Rabbit => 23,
            Species.Wolf or Species.Goat => 1,
            Species.Bull or Species.Crow or Species.Boar or Species.Cat => 14,
            Species.Pig or Species.Piglet => 26, Species.Chick => 3, _ => 8
        };
        void Box(int id,int x,int y,int z,int width,int height,int depth)
        {
            for(int i=0;i<width;i++)
            for(int j=0;j<height;j++)
            for(int k=0;k<depth;k++)
                model.blocks.Add(new BlockModel.Block {materialId=id,divisions=1,min=new Vector3(i+x,j+y,k+z)});
        }
        bool canine=kind is Species.Dog or Species.Wolf or Species.Fox;
        bool cattle=kind is Species.Bull or Species.Cow or Species.Calf;
        bool pig=kind is Species.Pig or Species.Piglet or Species.Boar;
        int length=cattle || kind==Species.Horse?5:bird?2:3;
        int width=canine || bird || kind==Species.Cat?2:3;
        Box(hide,-width,2,-length,width*2,3,length+2);
        // Пятна на спине и цвет загривка видны сверху.
        if(kind==Species.Bull)
        {
            Box(hide,-3,5,-2,6,1,4);
            Box(hide,-2,6,0,4,1,2);
        }
        else if(cattle)
        {
            Box(14,-3,5,-4,3,1,3);
            Box(14,1,5,-1,2,1,3);
        }
        else if(kind==Species.Cat)
        {
            Box(23,-1,2,2,2,2,1);
            Box(hide,0,5,-length-1,1,3,1);
            Box(23,0,7,-length-2,1,1,1);
        }
        else if(canine) Box(kind==Species.Dog?23:14,-2,5,-2,4,1,2);
        else if(kind==Species.Boar) Box(5,-1,5,-2,2,1,4);
        else if(bird)
        {
            int wing=kind==Species.Crow?4:1;
            Box(hide,2,3,-2,wing,1,3);
            Box(hide,-2-wing,3,-2,wing,1,3);
        }
        for(int i=-2;i<=1;i+=3)
        {
            Box(bird?3:hide,i,0,bird?0:1,1,2,1);
            if(!bird) Box(hide,i,0,-length,1,2,1);
            if(horns)
            {
                Box(3,i<0?-4:2,6,2,2,1,1);
                Box(3,i<0?-4:3,7,2,1,1,2);
            }
            if(canine || pig || kind is Species.Cat or Species.Rabbit)
                Box(canine?14:hide,i,7,2,1,kind==Species.Rabbit?3:1,1);
        }
        Box(hide,-2,4,2,4,3,2);
        Box(bird?3:pig?26:14,-1,5,4,2,pig?2:1,canine?2:1);
        for(int i=-2;i<=1;i+=3) Box(10,i,6,4,1,1,1);
        if(kind==Species.Cock) Box(10,0,7,2,1,1,2);
        if(kind==Species.Boar)
        {
            Box(20,-2,5,4,1,1,2);
            Box(20,1,5,4,1,1,2);
        }
        Box(hide,0,4,-length-1,1,1,1);
        if(!bird && kind!=Species.Cat) Box(kind==Species.Fox?20:hide,0,5,-length-2,1,1,2);
        return model;
    }

    bool Loaded(Vector3 position)
    {
        var p=Vector3Int.FloorToInt(position/vs);
        return world.In(p.x,p.y,p.z) && world.ContainsXZ(p.x-10,p.z-10) &&
            world.ContainsXZ(p.x+10,p.z+10) && world.chunkLoaded[world.ChunkOf(world.Idx(p.x,p.y,p.z))];
    }

    static bool Overlap(Vector3 at,PlayerController self,PlayerController other)
    {
        var offset=at-other.pos;
        float reach=self.radius+other.radius;
        return offset.y<other.height && offset.y> -self.height && offset.x*offset.x+offset.z*offset.z<reach*reach;
    }

    PlayerController CreateBody(Creature c)
    {
        var body=new PlayerController(world,registry,Appearance(c),vs*c.height/12,c.diameter,persistentLife:c.life)
            {species=c.kind,height=c.height*vs,radius=c.diameter*.5f*vs,walkSpeed=c.speed};
        if(body.Actor && !c.Person)
        {
            // Высота уже подогнана по модели. Ширину и длину задаём независимо,
            // чтобы узкий корпус не укорачивал шею, хвост или размах крыльев.
            var extent=BlockModelActor.ModelBounds(Shape(c.kind)).size;
            float width=c.kind switch { Species.Crow=>5, Species.Cat=>1.15f, _=>c.diameter };
            float length=c.kind switch
            {
                Species.Bull or Species.Horse=>14, Species.Cow=>13, Species.Calf=>8,
                Species.Cat=>3.6f, Species.Crow=>3,
                Species.Wolf or Species.Dog or Species.Fox=>1.65f*c.height,
                Species.Boar or Species.Pig=>1.6f*c.height,
                _=>1.3f*c.height
            };
            float unit=c.height/extent.y;
            body.Actor.transform.localScale=new Vector3(width/(unit*extent.x),1,length/(unit*extent.z));
        }
        return body;
    }

    void Wake(Creature c)
    {
        var body=CreateBody(c);
        // При повторном входе в окно предпочтительна последняя позиция.
        for(int i=0;i<97;i++)
        {
            float angle=i*Mathf.PI/4;
            int r=(i+7)/8;
            var at=c.position+new Vector3(Mathf.Round(Mathf.Cos(angle)*r),0,Mathf.Round(Mathf.Sin(angle)*r))*vs;
            if(!body.Fits(at,vs)) continue;
            if(c.growing>0 && !Clear(c.birth+Vector3.up*body.height*.5f,at+Vector3.up*body.height*.5f)) continue;
            bool occupied=Overlap(at,body,hero);
            foreach(var other in active)
                if(Overlap(at,body,other.body)) { occupied=true;break; }
            if(occupied) continue;
            body.pos=c.position=at;
            body.Step(0,0,vs,0,0,false);
            c.body=body;
            c.idleSound=1.5f+(c.id%19)*.46f;
            if(clock!=null) c.memory=Mathf.Max(0,c.memory-(float)(clock.elapsed-c.asleepSince));
            c.think=0;
            c.rest=1+(c.id%9)*.35f;
            if(c.facing==default) c.facing=Quaternion.Euler(0,(c.id*71)%360,0)*Vector3.forward;
            c.contact=new ActorContact(body,world,ops,registry,vs);
            if(c.Person && body.Actor)
            {
                c.mount=new WeaponMount(body.Actor);
                c.mount.SetVisible(c.rifle!=null);
            }
            active.Add(c);
            return;
        }
        body.Dispose();
        if(c.altered) UnityEngine.Object.Destroy(c.altered);
    }

    void Sleep(int i)
    {
        var c=active[i];
        c.position=c.body.pos;
        if(c.fallen!=null) corpses.Add(c);
        else
        {
            c.body.Dispose();
            if(c.altered) UnityEngine.Object.Destroy(c.altered);
        }
        c.body=null;c.mount=null;c.contact=null;
        ForgetSight(c);
        c.path.Clear();
        c.requested=false;c.routeDelay=c.retry=c.tacticTime=c.progressTime=0;
        c.waypoint=c.position;
        c.asleepSince=clock?.elapsed??0;
        active.RemoveAt(i);
    }

    void UnloadCorpse(int i)
    {
        var c=corpses[i];
        c.fallen.Unload();
        if(c.altered) UnityEngine.Object.Destroy(c.altered);
        corpses.RemoveAt(i);
    }

    internal void Tick(float dt)
    {
        if(won || dt<=0) return;
        diveDelay-=Mathf.Min(.05f,dt);
        foreach(var c in active)
            if(!c.retired && c.life.Dead && c.fallen==null) Death(c);
        for(int i=active.Count-1;i>=0;i--)
        {
            var c=active[i];
            if(!c.Alive || !Loaded(c.position)) Sleep(i);
        }
        for(int i=corpses.Count-1;i>=0;i--)
        {
            var c=corpses[i];
            if(!Loaded(c.position)) UnloadCorpse(i);
            else c.fallen.Step(dt);
        }
        if(!hero.life.Dead) TimeStep(dt);
        if(Run) Collect(dt);
        if(won) return;
        refresh-=dt;
        if(refresh<=0)
        {
            refresh=.3f;
            foreach(var c in all)
            {
                if(c.body!=null || c.fallen?.Visible==true || !Loaded(c.position)) continue;
                if(c.Alive) Wake(c);
                else if(c.fallen!=null)
                {
                    c.fallen.Attach(CreateBody(c));
                    corpses.Add(c);
                }
            }
        }
        ProcessRoutes();
        // Сначала общее состояние на начало шага. Соседи видят один и тот
        // же состав группы до перемещения, выстрелов и подбора оружия.
        foreach(var c in active)
        {
            c.contact.Update(dt);
            if(c.Alive && !hero.life.Dead && c.growing<=0) Sense(c,dt);
        }
        foreach(var c in active)
            if(c.Alive && c.visible && c.growing<=0) Formation(c);
        foreach(var c in active)
        {
            if(!c.Alive || hero.life.Dead) continue;
            if(c.growing>0 && c.body.Actor)
            {
                c.growing=Mathf.Max(0,c.growing-dt);
                float t=1-c.growing/1.25f;
                if(c.altered && Mathf.FloorToInt(4*t)!=c.growthStage)
                {
                    Regrow(c,Shape(c.kind));
                    c.body.Actor.Rebuild();
                    c.mount?.SetVisible(c.rifle!=null);
                }
                c.body.Actor.transform.position=Vector3.Lerp(c.birth,c.body.pos,Mathf.SmoothStep(0,1,t*3));
                continue;
            }
            Emit(c,dt,false);
            world.sound?.Idle(c,dt);
            Behave(c,dt);
            c.body.PrepareRig(dt,vs);
            c.position=c.body.pos;
        }
    }

    public void Dispose()
    {
        while(active.Count>0) Sleep(active.Count-1);
        while(corpses.Count>0) UnloadCorpse(corpses.Count-1);
        foreach(var shape in shapes.Values) UnityEngine.Object.Destroy(shape);
        shapes.Clear();
    }
}
