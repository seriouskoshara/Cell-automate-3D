using System;
using System.IO;
using System.Text.Json;
using System.Collections.Generic;
using VillageAppearance;

var json=new JsonSerializerOptions{IncludeFields=true};
var rules=JsonSerializer.Deserialize<Rules>(File.ReadAllText("engine/rules.json"),json);
void Check(bool ok){if(!ok)throw new Exception("Test failed");}
var c=new VillagePopulation.Creature {id=8,cycle=1};
c.traits.Add(Mutation.Haste);
c.traits.Add(Mutation.Haste);
Check(VillagePopulation.RefreshBody(c,rules));
Check(!VillagePopulation.RefreshBody(c,rules));
var body=c.appearanceShape;
Check(body.Permille("legs.length")==160 && body.Permille("torso.girth")==0);
Check(body.Pending.HasFlag(Rebuild.Joints));
body.Built(0); Check(body.Pending!=Rebuild.None);
body.Built(1); Check(body.Pending==Rebuild.None);
foreach(var test in new[]{"Chest","Run","M2"}) {
    int Count(string key)=>test=="Chest" && key=="example.endurance" || test=="Run" && key=="Haste"?2:0;
    var doc=BodyShape.Describe(8,1,rules,Count);
    var expected=JsonSerializer.Deserialize<BodyMessage>(File.ReadAllText("output/"+test+"/event.json"),json);
    Check(JsonSerializer.Serialize(doc,json)==JsonSerializer.Serialize(expected,json));
}
var wrong=BodyShape.Describe(8,2,rules,key=>1);
wrong.changes[2].target=wrong.changes[3].target;
try{body.Accept(wrong);Check(false);}catch(ArgumentException){}
Check(body.Revision==1 && body.Permille("legs.length")==160);
c.traits.Clear(); c.cycle++;
Check(VillagePopulation.RefreshBody(c,rules));Check(body.Permille("legs.length")==0);
Check(!body.Accept(BodyShape.Describe(8,1,rules,key=>2)));
Console.WriteLine("C# OK. 3 snapshots match JS. Stale, duplicate, malformed and removal cases passed.");

// Минимальная замена объекта игры только для теста без запуска сцены.
public enum Mutation { Haste }
internal sealed partial class VillagePopulation
{
    internal sealed partial class Creature
    {
        public int id,cycle;
        public bool Person=true;
        public object resident=new object();
        public List<Mutation> traits=new List<Mutation>();
        public int Level(Mutation mutation)=>traits.FindAll(x=>x==mutation).Count;
    }
}
