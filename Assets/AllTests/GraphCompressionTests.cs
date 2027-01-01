using System;
using System.Collections.Generic;
using UnityEngine;
using K=GunGraph.Kind;
using Node=GunGraph.Node;

internal static class GraphCompressionTests
{
    static void Check(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException("Сжатие РО · "+message);
    }

    internal static void Run(MaterialLibrary lib,MaterialRegistry reg)
    {
        var gun=new NodeWeapon(lib,reg);
        var w=new VoxelWorld(64,64,64);
        var ops=new CellOperations(w){previewOnly=true};
        ops.SetKinds(reg.kind);
        var fp=new FreeParticles(w,ops,reg,128);
        fp.SetLibrary(lib);
        var shots=new Projectiles(w,reg,fp,ops,lib);
        byte wood=gun.ids[K.Wood],ice=gun.ids[K.Ice];
        int At(int x,int y=0,int z=0)=>w.Idx(x,16+y,16+z);
        Vector3 Center(int x)=>new(x+.5f,16.5f,16.5f);
        Node Add(GunGraph g,K kind,params int[] links)
        {
            var n=g.Add(kind,0,0);
            links.CopyTo(n.links,0);
            return n;
        }
        void Wire(GunGraph g,Node compress,int setting,int value)
        {
            var number=Add(g,K.Number);
            number.value=value;
            compress.Link(compress.Def.settings[setting].input,number.id);
        }
        void Activate(GunGraph g,int x)
        {
            string error=BarrelProgram.Compile(g,gun.materials,out var program);
            Check(error==null,error);
            gun.bank.numbers.Clear();
            shots.LaunchGraph(gun,program,Center(x),Center(x+4));
        }
        try
        {
            // Сечение сферы захвата R×2 плоскостью стены — диск из 49 клеток.
            byte Wall(int y,int z)=>z==0 && y==3?ice:z==0 && y==-3?fp.hull:wood;
            for(int y=-5;y<=5;y++)for(int z=-5;z<=5;z++)ops.Create(At(17,y,z),Wall(y,z));
            var hit=GunGraph.Basic(K.Ball,false);
            var filter=Add(hit,K.Filter,Add(hit,K.Wood).id);
            var cross=Add(hit,K.Cross);
            var effect=Add(hit,K.Compress,2,0,0,filter.id,cross.id);
            Wire(hit,effect,0,2);
            Add(hit,K.Remember,effect.id,effect.Wire(1));
            var saved=WeaponBlueprint.Capture("Сжатие",0,gun,_=>hit);
            var disk=JsonUtility.FromJson<WeaponBlueprint>(JsonUtility.ToJson(saved));
            var restored=disk.Restore(gun)[0];
            Check(disk.version==1 && restored.program!=null && restored.graph.Find(effect.id).kind==K.Compress,
                "восстановление чертежа v1");
            shots.LaunchGraph(gun,restored.program,Center(12),Center(20));
            shots.Step(.05f);
            var bodies=w.rangeBodies;
            Check(shots.GraphContacts==1 && shots.GraphCount==0 && bodies && bodies.BodyCount==1 &&
                gun.memory==47 && bodies.AbsorbedCount==47 && bodies.CompressedSize==9,"стена 47 → 9");
            for(int y=-5;y<=5;y++)for(int z=-5;z<=5;z++)
            {
                byte original=Wall(y,z);
                bool taken=y*y+z*z<=16 && original==wood;
                Check(w.g[At(17,y,z)]==(taken?0:original),$"граница и фильтр в ({y}, {z})");
            }
            var expected=new HashSet<Vector3Int>();
            for(int i=-2;i<=2;i++){expected.Add(Vector3Int.up*i);expected.Add(Vector3Int.forward*i);}
            bodies.DrawRange((point,id)=>Check(id==wood && expected.Remove(Vector3Int.RoundToInt(point-Center(17))),
                "положение и состав креста без ядра"));
            Check(expected.Count==0,"полный крест");

            // Без шага физики между попаданием и повтором тело ещё на месте.
            var direct=new GunGraph();
            var trigger=Add(direct,K.Trigger);
            var target=Add(direct,K.Target);target.value=1;
            var repeat=Add(direct,K.Compress,trigger.id,0,0,target.id);
            Wire(direct,repeat,1,4);
            var record=Add(direct,K.Remember,repeat.id,repeat.Wire(1));
            Activate(direct,17);
            Check(gun.memory==9 && bodies.BodyCount==1 && bodies.CompressedSize==3 && w.g[At(17,5)]==wood,
                "только тело, округление 9 / 4 вверх и удаление старого тела");

            // Сдвинутый куб захватывает углы, но не соседнюю клетку. Hull внутри защищён без фильтра.
            for(int x=39;x<=41;x++)for(int y=-1;y<=1;y++)for(int z=-1;z<=1;z++)
                ops.Create(At(x,y,z),x==41 && y==1 && z==1?fp.hull:wood);
            ops.Create(At(42),wood);
            var cube=Add(direct,K.Cube);cube.value=3;
            var offset=Add(direct,K.Move,trigger.Wire(1),trigger.Wire(2));offset.value=3;
            repeat.links[1]=cube.id;repeat.links[2]=offset.id;repeat.links[3]=0;
            repeat.value=1;
            repeat.links[repeat.Def.settings[1].input]=0;
            var distance=Add(direct,K.Direction,trigger.Wire(1),repeat.Wire(2));
            Add(direct,K.Remember,record.id,distance.Wire(1)).value=1;
            Activate(direct,37);
            Check(gun.memory==26 && gun.bank.numbers[1]==3 && bodies.CompressedSize==7 &&
                w.g[At(39,-1,-1)]==0 && w.g[At(41,1,1)]==fp.hull && w.g[At(42)]==wood,
                "центр, куб захвата, Hull и ограничение сферой R=1");
            int count=bodies.BodyCount;
            Activate(direct,53);
            Check(gun.bank.numbers.TryGetValue(0,out float empty) && empty==0 && bodies.BodyCount==count,
                "пустой захват завершает цепочку без нового тела");

            // Минимальная схема из стартового ствола с одной покупкой.
            var basic=GunGraph.Basic(K.Ball,false);
            Add(basic,K.Compress,2);
            Check(gun.Collect(1) && gun.Buy(K.Compress) && gun.Apply(0,basic)==null,"покупка и установка");
            for(int x=32;x<=40;x++)for(int y=24;y<=40;y++)for(int z=24;z<=40;z++)
                ops.Create(w.Idx(x,y,z),wood);
            var wall=new Vector3(32.5f,32.5f,32.5f);
            shots.LaunchGraph(gun,gun.barrels[0].program,wall-Vector3.right*5,wall);
            shots.Step(.05f);
            Check(bodies.AbsorbedCount==1153 && bodies.CompressedSize==257 && bodies.BodyCount==count+1 &&
                w.g[w.Idx(40,32,32)]==0 && w.g[w.Idx(40,33,32)]==wood,"шар R=4 при попадании в стену");

            // Две далёкие точки не должны вызвать выделение огромного массива
            // или удаление исходных клеток при отказе.
            var sparse=GraphShape.Pack(new[]{Vector3.one*24,Vector3.one*(-24)});
            ops.Create(w.Idx(39,32,32),ice);
            string issue=null;
            bool created=bodies.Compress(new Vector3Int(32,32,32),new GunRound{radius=4},0,fp,
                form:new GraphShape.Mask(sparse,Quaternion.identity),report:message=>issue=message);
            Check(!created && issue!=null && bodies.BodyCount==count+1 && w.g[w.Idx(39,32,32)]==ice,
                "отказ без частичного сжатия");
        }
        finally{shots.Dispose();fp.Dispose();}
    }
}
