using System;
using UnityEngine;

internal static class ImpactWaveTests
{
    static void Check(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException("Ударная волна • "+message);
    }

    internal static void Run(MaterialLibrary lib,MaterialRegistry reg)
    {
        var world=new VoxelWorld(32,32,32);
        var ops=new CellOperations(world){previewOnly=true};
        ops.SetKinds(reg.kind);
        var particles=new FreeParticles(world,ops,reg,128);
        particles.SetLibrary(lib);
        var shots=new Projectiles(world,reg,particles,ops,lib);
        var waves=shots.Effects.waves;
        var stone=GunMaterial.Resolve(GunCard.Stone,lib,reg);
        var random=UnityEngine.Random.state;
        try
        {
            var c=new Vector3Int(14,14,20);
            var n=Vector3Int.back;
            ops.Create(world.Idx(c.x,c.y,c.z),GunMaterial.Resolve(GunCard.Water,lib,reg));
            using(waves.Begin(c,n))waves.Changed(c);
            Check(waves.Count==0,"волна на поверхности воды");
            int Index(Vector3Int p)=>world.Idx(p.x,p.y,p.z);
            var neighbour=c+Vector3Int.right;
            var far=c+Vector3Int.right*4;
            for(int x=4;x<=26;x++)
            for(int y=4;y<=26;y++)ops.Create(world.Idx(x,y,20),stone);
            float Depth(Vector3Int p)=>waves.TryCell(p,out var pose)?2*Vector3.Dot(pose.offset,n):0;
            for(int r=3;r<=7;r++)
            {
                waves.ResetReplay();
                waves.Radius=r;
                using(waves.Begin(c,n)) { }
                waves.Step(.065f);
                waves.Evaluate();
                Check(Depth(c)<-.25f && Depth(neighbour)==0,"нет местного вдавливания до выхода фронта");
                waves.Evaluate(strengthPercent:200);
                Check(waves.TryCell(c,out var dent) && dent.scale.z>0 && dent.scale.z<1,
                    "усиленное вдавливание вывернуло куб");
                waves.Step(.13f);
                waves.Evaluate();
                float single=Depth(c);
                Check(single>.4f && Depth(far)==0,"гребень или задержка фронта");
                Check(waves.TryCell(c,out var pose) && pose.scale.x<1 && pose.scale.z>1,
                    "ориентация движения по нормали");
                waves.Evaluate(strengthPercent:50);
                Check(Mathf.Approximately(Depth(c),single*.5f) && waves.TryCell(c,out var half) &&
                    Mathf.Approximately(half.scale.x,(1+pose.scale.x)*.5f),"половина амплитуды и зазора");
                waves.Evaluate(strengthPercent:200);
                Check(Mathf.Approximately(Depth(c),single*2) && waves.TryCell(c,out var strong) &&
                    strong.scale.x>=.9099f,"двойная амплитуда или предел зазора");
                waves.Evaluate(strengthPercent:0);
                Check(!waves.TryCell(c,out _) && !waves.AffectsChunk(world.ChunkOf(Index(c))),
                    "при нуле осталась деформация");
                waves.Evaluate(strengthPercent:new RenderOptions().impactWaveStrength);
                Check(Depth(c)==single,"смена силы на паузе не вернула исходную волну");
                var m=Matrix4x4.TRS(new Vector3(3,5,7),Quaternion.Euler(0,90,0),Vector3.one*.25f);
                var back=m.MultiplyPoint3x4(Vector3.forward*.5f);
                pose.Apply(ref m);
                Check((m.MultiplyPoint3x4(Vector3.forward*.5f)-back).sqrMagnitude<1e-10f,
                    "смещается задняя грань повёрнутого предмета");
                waves.Step(0);
                waves.Evaluate(0);
                Check(Depth(c)==single && waves.TryCell(c,out pose) && pose.scale.x==1,
                    "пауза или смена зазора меняет движение");
                waves.Step(.105f);
                waves.Evaluate();
                Check(Depth(neighbour)>0 && waves.AffectsChunk(world.ChunkOf(Index(neighbour))),
                    "поверхность не дошла до соседнего куба");
                float trough=Depth(c);
                waves.Step(.165f);
                waves.Evaluate();
                Check(Depth(c)>trough,"нет второго гребня");
                Check(waves.TryCell(far,out _)==(r>=4),"граница радиуса");
                waves.Step(1.2f);
                waves.Evaluate();
                Check(waves.Count==0 && !waves.AffectsChunk(world.ChunkOf(Index(c))) && Depth(c)==0,
                    "после затухания осталась деформация");

                waves.ResetReplay();
                using(waves.Begin(c,n)) { }
                using(waves.Begin(c,n)) { }
                waves.Step(.195f);
                waves.Evaluate();
                Check(Depth(c)>single && Depth(c)<1.9f,"ограниченное усиление двух ударов");
            }
            Check(random.Equals(UnityEngine.Random.state),"волна изменила случайность игры");
            waves.Clear();
            using(waves.Begin(c,n)) { }
            waves.Step(.31f);
            waves.Evaluate();
            Check(Depth(c)>0 && Depth(neighbour)>0,"контакт не виден до разрушения");
            ops.Clear(Index(c));
            waves.Evaluate();
            Check(Depth(c)==0 && Depth(neighbour)>0,"деформация на удалённом кубе");
            ops.Create(Index(c),stone);
            waves.Evaluate();
            Check(Depth(c)==0,"новый куб унаследовал старую волну");
            waves.Clear();

            var edge=new Vector3Int(26,14,20);
            var separated=edge+Vector3Int.right*2;
            ops.Create(Index(separated),stone);
            using(waves.Begin(edge,n)) { }
            waves.Step(.6f);
            waves.Evaluate();
            Check(!waves.TryCell(separated,out _),"волна перепрыгнула через пустую клетку");
            shots.Clear();

            // Одна стена, разные источники выстрела.
            var start=new Vector3(14.5f,14.5f,16.5f);
            var round=Shooter.ResidentRound;
            round.power=0;
            void Fire(int source)=>shots.Spawn(start,Vector3.forward*130,start+Vector3.forward*4,
                round,Vector3.forward*5,source);
            Fire(1);
            Check(waves.Count==0,"обычное ружьё противника создало волну");
            round.payload=GunCard.Buckshot;
            round.trigger=GunCard.Contact;
            Fire(0);
            Check(waves.Count>0,"нет волны от дроби игрока");
            shots.Clear();
            round.payload=GunCard.Convert;
            round.body=GunCard.Sand;
            Fire(0);
            waves.Step(.3f);
            waves.Evaluate();
            Check(Depth(neighbour)>0,"превращённая клетка без волны");
            waves.Step(2);
            Check(world.g[world.Idx(15,14,20)]==GunMaterial.Resolve(GunCard.Sand,lib,reg),
                "затухание отменило превращение");
            for(int x=12;x<=16;x++)
            for(int y=12;y<=16;y++) ops.Transform(world.Idx(x,y,20),stone);
            shots.Clear();
            round.body=GunCard.Water;
            round.payload=GunCard.Blast;
            var water=ShotAppearance.Resolve(round,lib,reg);
            Check(water.Impact==water.core && water.Impact!=water.edge,"вместо воды видна окраска оболочки");

            particles.Clear();
            Check(particles.TryAddTrail(start,stone,Vector3.forward*60),"не удалось выпустить спецснаряд");
            particles.IlluminateLast(Color.magenta,contact:true);
            for(int j=0;j<4;j++)particles.Step(.02f);
            Check(waves.Count>0,"нет волны от спецснаряда существа");
            Check(world.g[world.Idx(14,14,20)]==stone,"волна изменила вещество");
            shots.Clear();
            particles.Clear();
            particles.CheckBlink(stone);

            // Настоящий луч в позе жителя. Остальные дробины сюда не примешиваются.
            using var target=new WeaponRange(lib,reg,new RunLoadout(),new RunParts(),WeaponRange.Target.Resident);
            Vector3 startPoint=target.muzzle;
            Vector3 delta=target.aim-startPoint;
            var pellet=Shooter.ResidentRound;
            pellet.payload=GunCard.Buckshot;
            pellet.trigger=GunCard.Contact;
            target.shots.Spawn(startPoint,delta.normalized*130,target.aim,pellet,delta,0);
            Check(target.Hits==1 && target.shots.Effects.waves.Count==0,
                $"волна на жителе • попаданий {target.Hits}");
            target.shots.Spawn(startPoint,Vector3.down*130,startPoint-Vector3.up*8,pellet,Vector3.down*8,0);
            Check(target.shots.Effects.waves.Count>0,"отключилась и волна на полу рядом с жителем");
        }
        finally
        {
            UnityEngine.Random.state=random;
            shots.Dispose();
            particles.Dispose();
        }
    }
}

public partial class FreeParticles
{
    internal void CheckBlink(byte material)
    {
        var group=new ImpactWaves.Group {until=waves.Now+.9};
        uint seed=17;
        Cube(new Vector3(6,4,6),default,material,library.materials[material],Color.cyan,
            group,false,ref seed);
        int blinks=0;
        bool off=false,landed=false;
        for(int i=0;i<200 && detailCount>0;i++)
        {
            waves.Step(.01f);
            StepDetails(.01f);
            if(detailCount==0)break;
            ref var d=ref details[0];
            bool dark=LightLevel(d)==0;
            landed|=d.landed;
            if(dark && (!d.landed || waves.Now<group.until))
                throw new InvalidOperationException("Мигание до посадки или до конца волны");
            if(dark && !off)blinks++;
            off=dark;
        }
        if(!landed || blinks!=2 || detailCount!=0 || count!=0)
            throw new InvalidOperationException("Посадка, два мигания и исчезновение декоративного куба");
    }
}
