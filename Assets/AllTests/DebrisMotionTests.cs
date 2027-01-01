using System;
using UnityEngine;

public partial class FreeParticles
{
    internal static void TestDebrisMotion(MaterialLibrary library,MaterialRegistry registry)
    {
        static void Check(bool ok,string message)
        {
            if(!ok)throw new InvalidOperationException("Обломки • "+message);
        }
        byte id=GunMaterial.Resolve(GunCard.Stone,library,registry);
        var world=new VoxelWorld(32,32,32);
        var ops=new CellOperations(world){previewOnly=true};
        ops.SetKinds(registry.kind);
        var fp=new FreeParticles(world,ops,registry,128);
        fp.SetLibrary(library);
        var fx=new ShotEffects{waves=new ImpactWaves(world,registry)};
        fp.waves=fx.waves;
        var random=UnityEngine.Random.state;
        try
        {
            using(var range=new DebrisRange(library,registry,fp))
            {
                var sim=range.particles;
                for(int i=0;i<24;i++)range.Advance();
                Check(sim.DetailCount>20 && sim.count==0,"полигон не создал разлёт");
                foreach(var d in sim.details)
                    if(d.material!=0)Check(Mathf.Abs(d.position.z-26.5f)<.5f,"скачок из стены при появлении");
                for(int i=0;i<7;i++)range.Advance();
                int drawn=sim.BuildDetails();
                Check(drawn>sim.DetailCount && drawn<=MaxPixels,"отдельный бюджет пикселей");
                var middle=new Vector3Int(24,9,26);
                int seedAtHit=VoxelRenderer.PixelSeed(middle);
                int start=0;
                bool centerFound=false;
                for(int i=0;i<sim.detailCount;i++)
                {
                    var source=sim.details[i];
                    var pieces=source.pixels;
                    Check(pieces.count is 6 or 16 or 64,"неожиданный размер скола");
                    ulong seen=0;
                    for(int j=0;j<pieces.count;j++)
                    {
                        ref readonly var v=ref sim.visualData[start++];
                        int index=PieceIndex(pieces,j);
                        Check((seen&(1UL<<index))==0 && (pieces.count==64 || index<16),"повтор или неверная грань");
                        seen|=1UL<<index;
                        Check(v.pixel.x==pieces.seed && v.pixel.y==index && v.position.w==.25f,
                            "ключ, цвет или размер пикселя");
                        if(pieces.count!=64)continue;
                        centerFound=true;
                        Check(pieces.seed==seedAtHit,"ключ центральной клетки");
                        int xyz=index;
                        Vector3 local=PieceCenter(index);
                        for(int axis=0;axis<3;axis++,xyz>>=2)
                            Check(local[axis]==(xyz%4+.5f)*.25f-.5f,"начало разлёта вне рисунка");
                    }
                }
                Check(centerFound && start==drawn,"центр полного раскола");
                sim.detailBudget=sim.detailCount+65;
                int reduced=sim.BuildDetails();
                Check(reduced<=sim.detailBudget,"превышение лимита при смене настроек");
                for(int i=0;i<reduced;i++)
                    Check(sim.visualData[i].position.w==.25f,"уже летящие сколы собрались в целый куб");
                sim.detailBudget=2048;
                Check(sim.BuildDetails()==reduced,"исчезнувшие сколы вернулись в полёте");
                for(int i=0;i<49;i++)range.Advance();
                var sample=(Detail[])sim.details.Clone();
                int n=sim.DetailCount;
                sim.pixelVoxels=false;
                range.Replay(DebrisKind.Blast);
                for(int i=0;i<80;i++)range.Advance();
                Check(sim.BuildDetails()==n,"выключение пикселей");
                Check(n==sim.DetailCount && n>0,"число кубов в повторе");
                for(int i=0;i<n;i++)
                    Check(sample[i].position.Equals(sim.details[i].position) &&
                        sample[i].rotation.Equals(sim.details[i].rotation),"разный повтор выстрела");
                sim.pixelVoxels=true;
                sim.motion.impulse=.2f;
                range.Replay(DebrisKind.Blast);
                for(int i=0;i<80;i++)range.Advance();
                Check(sim.details[0].position!=sample[0].position && fp.motion.impulse==1,"изоляция настроек");
                Check(random.Equals(UnityEngine.Random.state),"полигон изменил случайность игры");
            }
            uint seed=77;
            var floor=new Vector3(15.5f,1.5f,15.5f);
            for(int x=0;x<32;x++)for(int z=0;z<32;z++)ops.Create(world.Idx(x,0,z),id);
            void Add(Vector3 pos,Vector3 velocity)=>fp.Cube(pos,velocity,id,library.materials[id],
                Color.cyan,null,false,ref seed);
            Add(floor+Vector3.up*5,new Vector3(8,0,0));
            bool bounced=false,slid=false,flat=false;
            for(int t=0;t<270 && fp.detailCount>0;t++)
            {
                fp.Step(DebrisStep);
                if(fp.detailCount==0)break;
                var d=fp.details[0];
                Check(d.position.y>=1.499f,"куб ушёл под пол");
                bounced|=d.velocity.y>1;
                slid|=d.position.y<1.501f && d.velocity.y==0 && d.velocity.x>.1f;
                flat|=d.landed && Quaternion.Angle(d.rotation,Flat(d.rotation))<.1f;
            }
            Check(bounced && slid && flat && fp.detailCount==0,"отскок, скольжение и посадка на грань");

            int ledge=world.Idx(15,4,15);
            ops.Create(ledge,id);
            Add(floor+Vector3.up*4,default);
            fp.Step(.05f);
            Check(fp.details[0].landed,"нет опоры");
            ops.Clear(ledge);
            fp.Step(.05f);
            Check(!fp.details[0].landed && fp.details[0].velocity.y<0,"куб завис при потере опоры");
            fp.Clear();

            Add(floor+Vector3.up*5,Vector3.right*18);
            Add(floor+Vector3.up*5+Vector3.right*1.1f,Vector3.zero);
            fp.Step(.025f);
            Check(fp.details[1].velocity.x>3,"нет передачи импульса между кубами");
            fp.Clear();

            int cell=world.Idx(15,7,15);
            ops.Create(cell,id);
            fp.returnDebrisToWorld=true;
            fp.removalPercent=0;
            fp.Explode(15,7,15,1,512,1,Vector3.forward,fx,Color.cyan,DebrisKind.Pellet);
            Check(fp.count==1 && fp.detailCount==1 && fp.visuals[0].represented,"одна клетка, один куб");
            Check(fp.details[0].pixels.count==16 && fp.count==1 && fp.detailCount==1,"пиксели изменили физический пул");
            for(int i=0;i<320 && fp.count>0;i++)
            {
                fp.Step(DebrisStep);
                if(fp.count!=0)Check(fp.Position(0)==fp.details[0].position,"позиция вещества не совпала с кубом");
            }
            Check(fp.count==0 && fp.detailCount==0 && fp.landedCount==1 && fp.lostCount==0,
                "после возврата в сетку осталась светящаяся копия");
            for(int j=0;j<6;j++)
            {
                int i=world.Idx(6+j,6+j,6);
                ops.Create(i,id);
                fp.Crumble(i,default);
            }
            fp.Step(.025f);
            fp.detailBudget=2;
            fp.Step(.025f);
            Check(fp.detailCount==2,"снижение лимита в полёте");
            for(int j=0;j<240 && fp.count>0;j++)fp.Step(1f/60);
            Check(fp.count==0 && fp.detailCount==0 && fp.landedCount==7 && fp.lostCount==0,"возврат после смены лимита");
        }
        finally
        {
            fx.waves.Clear();
            fp.Dispose();
            UnityEngine.Random.state=random;
        }
    }
}
