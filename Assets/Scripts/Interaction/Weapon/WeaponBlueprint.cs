using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;
using K=GunGraph.Kind;

// Сохраняем только схемы. Прогресс, память выстрелов и состояние мира остаются в забеге.
[Serializable]
internal sealed class WeaponBlueprint
{
    [Serializable] public sealed class Card
    {
        public string kind,material;
        public int id;
        public Vector2 pos;
        public int[] links,values;
        public GunGraph.Op[] operations;
    }
    [Serializable] public sealed class Plan
    {
        public bool arranged;
        public Card[] cards;
    }
    public int version,selected;
    public string title;
    public Plan[] plans;
    [NonSerialized] internal string path;

    internal static WeaponBlueprint Capture(string name,int index,NodeWeapon gun,Func<int,GunGraph> graph)
    {
        var saved=new WeaponBlueprint{version=1,title=name.Trim(),selected=index,plans=new Plan[gun.barrels.Count]};
        for(int i=0;i<saved.plans.Length;i++)
        {
            var g=graph(i);
            saved.plans[i]=new Plan{arranged=g.arranged,cards=g.nodes.ConvertAll(n=>new Card{
                id=n.id,kind=n.kind.ToString(),pos=n.pos,
                material=n.kind>=K.Water?gun.materials.entries[n.kind].sourceName:null,
                links=(int[])n.links.Clone(),values=(int[])n.values.Clone(),operations=(GunGraph.Op[])n.operations.Clone()
            }).ToArray()};
        }
        return saved;
    }

    internal NodeWeapon.Barrel[] Restore(NodeWeapon gun)
    {
        if(version!=1 || plans==null || selected<0 || selected>=plans.Length)
            throw new InvalidDataException("Неизвестный формат сборки");
        var result=new NodeWeapon.Barrel[plans.Length];
        for(int i=0;i<plans.Length;i++)
        {
            var g=GunGraph.Restore(plans[i],gun.materials);
            // Можно вернуться к работе над незавершённой схемой.
            BarrelProgram.Compile(g,gun.materials,out var program);
            result[i]=new NodeWeapon.Barrel{graph=g,program=program};
        }
        return result;
    }

    internal static List<WeaponBlueprint> Read(string folder,out int skipped)
    {
        skipped=0;
        var list=new List<WeaponBlueprint>();
        if(!Directory.Exists(folder))return list;
        foreach(var file in Directory.GetFiles(folder,"*.json"))
        {
            try
            {
                var b=JsonUtility.FromJson<WeaponBlueprint>(File.ReadAllText(file));
                if(b==null || b.version!=1 || string.IsNullOrWhiteSpace(b.title) || b.plans==null ||
                    b.selected<0 || b.selected>=b.plans.Length){skipped++;continue;}
                b.path=file;
                list.Add(b);
            }
            catch(Exception e) when(e is IOException or ArgumentException or UnauthorizedAccessException){skipped++;}
        }
        list.Sort((a,b)=>StringComparer.CurrentCultureIgnoreCase.Compare(a.title,b.title));
        return list;
    }

    internal void Write(string folder,string replace=null)
    {
        if(string.IsNullOrWhiteSpace(title))throw new InvalidDataException("Введите название");
        Directory.CreateDirectory(folder);
        string target=replace??Path.Combine(folder,Guid.NewGuid().ToString("N")+".json");
        string tmp=target+".tmp";
        File.WriteAllText(tmp,JsonUtility.ToJson(this));
        if(replace==null)File.Move(tmp,target);
        else File.Replace(tmp,target,null);
        path=target;
    }
}

internal sealed partial class GunGraph
{
    internal static GunGraph Restore(WeaponBlueprint.Plan plan,MaterialTree materials)
    {
        const string broken="Повреждены данные ствола";
        if(plan?.cards==null)throw new InvalidDataException(broken);
        var g=new GunGraph{arranged=plan.arranged};
        var ids=new HashSet<int>();
        int max=0;
        foreach(var c in plan.cards)
        {
            if(c==null || c.id<=0 || c.id>=Stride || !ids.Add(c.id) || !float.IsFinite(c.pos.x) || !float.IsFinite(c.pos.y))
                throw new InvalidDataException(broken);
            K key;
            if(!string.IsNullOrEmpty(c.material))
            {
                var entry=materials.ordered.Find(m=>m.sourceName==c.material && m.key.ToString()==c.kind)
                    ??materials.ordered.Find(m=>m.sourceName==c.material);
                if(entry==null)throw new InvalidDataException("В мире нет вещества «"+c.material+"»");
                key=entry.key;
            }
            else if(!Enum.TryParse(c.kind,out key) || key>=K.Water || !Catalog.ContainsKey(key))
                throw new InvalidDataException("Неизвестная карта «"+c.kind+"»");
            var n=g.Add(key,c.pos.x,c.pos.y);
            if(c.links?.Length!=n.links.Length || c.values?.Length!=n.values.Length ||
                c.operations?.Length!=n.operations.Length || Array.Exists(c.operations,op=>op>Op.Max))
                throw new InvalidDataException("Изменились разъёмы карты «"+n.Def.name+"»");
            n.id=c.id;max=Math.Max(max,n.id);
            c.links.CopyTo(n.links,0);c.values.CopyTo(n.values,0);c.operations.CopyTo(n.operations,0);
            for(int j=0;j<n.Def.settings.Count;j++)
                if(n.values[j]<n.Def.settings[j].min || n.values[j]>n.Def.settings[j].max)throw new InvalidDataException(broken);
        }
        g.serial=max;
        if(g.Find(1)?.kind!=K.Trigger || g.Find(2)?.kind!=K.Fire)throw new InvalidDataException(broken);
        foreach(var n in g.nodes)
            foreach(int wire in n.links)
                if(wire!=0 && (g.Find(wire)==null || Socket(wire)>=g.Find(wire).Def.outputs.Length))
                    throw new InvalidDataException(broken);
        return g;
    }
}
