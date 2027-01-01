using System;
using System.Collections.Generic;
using K=GunGraph.Kind;

internal sealed partial class NodeWeapon
{
    internal bool Sandbox {get;private set;}
    // Черновик живёт до конца забега. В него можно сохранить и незавершённую
    // программу. Времена перезарядки, память и летящие снаряды не копируются.
    GunGraph[] experiment;
    internal int? ExperimentBarrel {get;private set;}

    internal void RememberExperiment(GunGraph[] graphs,int index)
    {
        experiment=graphs;
        ExperimentBarrel=index;
    }

    internal NodeWeapon OpenSandbox(Func<int,GunGraph> current)
    {
        var lab=new NodeWeapon{materials=materials,Sandbox=true};
        foreach(var pair in GunGraph.Catalog)
            if(pair.Key<K.Water && pair.Value.weight>0)lab.stock.Add(pair.Key);
        foreach(var entry in materials.ordered)lab.stock.Add(entry.key);
        lab.stock.Sort((a,b)=>{
            int diff=GunGraph.Family(a).CompareTo(GunGraph.Family(b));
            return diff!=0?diff:a.CompareTo(b);
        });
        int count=experiment?.Length??barrels.Count;
        for(int i=0;i<count;i++)
        {
            var g=(experiment==null?current(i):experiment[i]).Copy();
            BarrelProgram.Compile(g,materials,out var plan);
            lab.barrels.Add(new Barrel{graph=g,program=plan});
        }
        return lab;
    }

    // Меняем только программы и недостающие ресурсы. Объекты стволов уже
    // могут быть в очереди перезарядки или участвовать в отложенном залпе.
    internal string ImportSandbox(NodeWeapon source)
    {
        if(Sandbox || source==null || !source.Sandbox || source.barrels.Count==0)
            return "Для импорта нужна сборка из песочницы";
        if(source.materials!=materials)return "Библиотека изменилась. Откройте мастерскую заново.";
        int count=source.barrels.Count;
        var plans=new BarrelProgram[count];
        var needed=new Dictionary<K,int>();
        // Сначала проверяем всю сборку. Не затронутые импортом стволы
        // сохраняют свои программы и продолжают занимать установленные карты.
        for(int i=0;i<Math.Max(count,barrels.Count);i++)
        {
            var g=i<count?source.barrels[i].graph:barrels[i].graph;
            if(i<count)
            {
                string problem=BarrelProgram.Compile(g,materials,out plans[i]);
                if(problem!=null)return $"Ствол {i+1} · {problem}";
            }
            foreach(var n in g.nodes)
            {
                if(n.Def.weight==0)continue;
                needed.TryGetValue(n.kind,out int copies);
                needed[n.kind]=copies+1;
            }
        }
        foreach(var pair in needed)
        {
            if(pair.Value<=Owned(pair.Key))continue;
            if(!owned.ContainsKey(pair.Key))stock.Insert(0,pair.Key);
            owned[pair.Key]=pair.Value;
        }
        for(int i=0;i<count;i++)
        {
            if(i==barrels.Count)barrels.Add(new Barrel());
            var graph=source.barrels[i].graph;
            barrels[i].capacity=Math.Max(barrels[i].capacity,graph.Weight);
            Install(i,graph,plans[i]);
        }
        lastIssue=null;
        return null;
    }
}
