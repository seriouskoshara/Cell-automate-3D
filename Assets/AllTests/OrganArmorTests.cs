#if UNITY_EDITOR
using System;
using System.Text;
using UnityEngine;

public static class OrganArmorTests
{
    static void Check(bool success,string reason)
    {
        if(!success)throw new InvalidOperationException("Защита органов · "+reason);
    }

    public static void Run(StringBuilder report=null)
    {
        foreach(var species in new[]{Species.Human,Species.Dog,Species.Crow})
        {
            bool human=species==Species.Human;
            var source=human?ResidentModel.Create(ResidentLook.Generate(777,1,ResidentLook.Build.М2,55)):
                AnimalModel.Create(species);
            try
            {
                var b=new GrowthBody(source,human);
                foreach(string id in new[]{"HeartShield","LungShutters","BrainCrown"})
                {
                    var e=GrowthEvent.Signal(id,777,1,1,0,forced:GrowthError.None);
                    var grown=GrowthRun.Apply(b,e);
                    GrowthSeries.Validate(grown);
                    int count=id=="HeartShield"?1:2;
                    Check(grown.tick>0 && grown.next==b.next+count,species+" · "+id+" · "+grown.status);
                    for(int i=b.next;i<grown.next;i++)
                        Check(grown.Usable(i) && grown.nodes[i].armor>0,species+" · нет пластины "+i);
                    for(int i=17;i<=20;i++)
                        Check(grown.nodes[i].volume==b.nodes[i].volume,"вытеснен орган "+i);
                    Check(GrowthSeries.Digest(GrowthRun.Apply(b,e.Copy()))==GrowthSeries.Digest(grown),
                        "расхождение повтора "+id);
                    b=grown;
                }
                if(human)CheckHit(source,b);
            }
            finally{ResidentModel.Release(source);}
        }
        report?.AppendLine("PASS Пластины сердца, лёгких и мозга, локальная защита и пробитие");
    }

    static void CheckHit(BlockModel source,GrowthBody body)
    {
        var m=body.Materialize(source);
        var go=new GameObject("Проверка пластин"){hideFlags=HideFlags.HideAndDontSave};
        try
        {
            var actor=go.AddComponent<BlockModelActor>();
            actor.model=m;actor.Rebuild();
            var contact=new GrowthContact(actor,body);
            var center=body.nodes[20].bounds.center;
            // Aim through the centre of the heart voxel. On M2 its bounds
            // centre is already at y=129.5/16. Adding half a cell there
            // makes the ray coplanar with the faces of both rows of armour.
            var sample=((Vector3)Vector3Int.FloorToInt(center*16)+Vector3.one*.5f)/16;
            var point=actor.Surfaces[14].transform.TransformPoint(sample);
            var axis=-actor.Surfaces[14].transform.forward;
            var ray=new Ray(point-axis*5,axis);
            float distance=10;
            Check(contact.Raycast(ray,ref distance,out var surface) && surface==actor.Surfaces[32],
                $"прямой луч к сердцу не попал в щит · {surface?.name} · {distance}");
            var hit=new ActorHit(3,DamageType.Physical,"Проверка",ray.GetPoint(distance+.001f),shotDirection:axis);
            var open=m.blocks.Find(block=>block.partId==14 && block.Box.center.y<center.y-1);
            var other=actor.Surfaces[14].transform.TransformPoint(open.Box.center);
            Check(contact.Protection(hit)<.3f && contact.Part(other)==14 &&
                contact.Protection(new ActorHit(3,DamageType.Physical,"Проверка",other))==1,
                "локальное сопротивление HP");
            var tissue=actor.tissue=TissueBody.Create(m,true,new BodyScars(),actor,body);
            int chest=tissue.parts[14].count,shield=tissue.parts[32].count;
            Check(contact.Protection(hit)==1 && tissue.Damage(hit,3) && tissue.parts[32].count<shield &&
                tissue.parts[14].count==chest,"внешний слой не поглотил слабое попадание");
            tissue.Finish(hit);
            TissueTests.Erase(tissue,32);
            distance=10;
            Check(tissue.Alive && !tissue.Linked(32) && contact.Raycast(ray,ref distance,out surface) &&
                surface==actor.Surfaces[14],"разрушенный щит продолжает закрывать грудную клетку");
        }
        finally{ResidentModel.Free(go);ResidentModel.Release(m);}
    }
}
#endif
