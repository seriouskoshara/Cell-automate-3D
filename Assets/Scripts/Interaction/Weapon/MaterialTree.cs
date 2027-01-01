using System.Collections.Generic;
using UnityEngine;
using K=GunGraph.Kind;
using CellRules;

// Карта знаний одного оружия. Реакции — снимок тех же скомпилированных правил,
// которыми пользуется мир. Один путь требует всех его входов, разные пути равноправны.
internal sealed class MaterialTree
{
    internal sealed class Entry
    {
        internal K key;
        internal string sourceName;
        internal GunGraph.Definition def;
        internal Color color;
        internal MatKind kind;
        internal readonly List<Path> paths=new();
        internal readonly List<Entry> children=new();
        internal int level=int.MaxValue;
        internal bool Base=>level==0;
    }
    internal sealed class Path
    {
        internal Entry[] inputs;
        internal int Active(NodeWeapon gun)
        {
            int count=0;
            foreach(var input in inputs)if(gun.Owned(input.key)>0)count++;
            return count;
        }
        internal bool Ready(NodeWeapon gun)=>Active(gun)==inputs.Length;
        internal int Depth=>inputs.Length==1?inputs[0].level:Mathf.Max(inputs[0].level,inputs[1].level);
        internal string Title=>inputs.Length==1?inputs[0].def.name:inputs[0].def.name+" + "+inputs[1].def.name;
    }
    internal readonly Dictionary<K,Entry> entries=new();
    internal readonly List<Entry> ordered=new();
    internal readonly Dictionary<K,byte> ids=new();
    internal readonly float[] density;
    internal readonly K startMaterial;

    static string Name(string name)=>name switch
    {
        "Ash"=>"Зола","Leaves"=>"Листья","Grass"=>"Трава","LeafWater"=>"Лиственная вода",
        "Asphalt"=>"Асфальт","Gravel"=>"Гравий","RoadPaint"=>"Разметка","ChainLink"=>"Сетка",
        "Clay"=>"Глина","Blood"=>"Кровь","Cotton"=>"Хлопок","Wire"=>"Провод",
        _=>GunStep.MaterialName(name)
    };
    internal MaterialTree(MaterialLibrary lib,MaterialRegistry reg)
    {
        density=new float[reg.n];
        var index=new Entry[reg.n];
        var known=new Dictionary<string,K>();
        foreach(K k in GunGraph.Catalog.Keys)if(k>=K.Water)
            known[k==K.FireMatter?"Fire":k.ToString()]=k;
        for(int i=1;i<reg.n;i++)
        {
            var m=lib.materials[i];
            density[i]=m.density;
            if(m.kind==MatKind.Empty || m.name is "Air" or "Bedrock" or "Hull" || m.indestructible ||
                string.IsNullOrWhiteSpace(m.name))continue;
            bool named=known.TryGetValue(m.name,out K k);
            if(!named || entries.ContainsKey(k))k=(K)(GunGraph.LibraryStart+i);
            var def=GunGraph.Catalog.TryGetValue(k,out var d)?d:
                new GunGraph.Definition(Name(m.name),"Материал снаряда, следа или выпуска при касании.",1,GunGraph.Port.Material);
            var node=new Entry{key=k,sourceName=m.name,def=def,color=m.color,kind=m.kind};
            entries.Add(k,node);ordered.Add(node);index[i]=node;ids[k]=(byte)i;
        }
        void Connect(Entry a,Entry b,int product)
        {
            var target=index[product];
            if(target==null || target==a || target==b)return;
            if(a==b)b=null;
            foreach(var path in target.paths)
            {
                var old=path.inputs;
                if(b==null?old.Length==1 && old[0]==a:
                    old.Length==2 && (old[0]==a && old[1]==b || old[0]==b && old[1]==a))return;
            }
            target.paths.Add(new Path{inputs=b==null?new[]{a}:new[]{a,b}});
            if(!a.children.Contains(target))a.children.Add(target);
            if(b!=null && !b.children.Contains(target))b.children.Add(target);
        }
        void Read(Entry a,Entry b,CompiledRule rule)
        {
            if(rule==null)return;
            for(int s=0;s<rule.sets.Length;s++)
            {
                if(rule.thresholds[s]<=(s==0?0:rule.thresholds[s-1]))continue;
                foreach(var row in rule.sets[s])
                    if(row.mat!=0 && row.src.chance>0 && (row.src.action==ResultAction.SetMaterial ||
                        row.src.action==ResultAction.Call && row.function?.needsMaterial==true))Connect(a,b,row.mat);
            }
        }
        for(int i=1;i<index.Length;i++)
        {
            var a=index[i];if(a==null)continue;
            if(lib.materials[i].lifetime>0 && reg.decay[i]!=0)Connect(a,null,reg.decay[i]);
            Read(a,null,reg.tickRules[i]);
            for(int j=i;j<index.Length;j++)if(index[j]!=null)
                Read(a,index[j],reg.contacts[i*reg.n+j]);
        }
        // Вода, земля и другие исходные вещества доступны и при наличии обратной
        // реакции (например, огонь высушивает грязь). Для новых циклов находим вход.
        foreach(var e in ordered)
            if(e.paths.Count==0 || e.key is K.Water or K.Dirt or K.Sand or K.FireMatter or K.Wood or K.Ice or K.Acid)
                e.level=0;
        while(true)
        {
            bool changed=false;
            foreach(var e in ordered)foreach(var path in e.paths)
            {
                int depth=path.Depth;
                if(depth==int.MaxValue || depth+1>=e.level)continue;
                e.level=depth+1;changed=true;
            }
            if(changed)continue;
            var first=ordered.Find(e=>e.level==int.MaxValue);
            if(first==null)break;
            // Идём от недоступного продукта до самой петли. Открываем вход внутри
            // петли, а не зависимый от неё конечный продукт.
            var seen=new HashSet<Entry>();
            while(seen.Add(first))first=System.Array.Find(first.paths[0].inputs,x=>x.level==int.MaxValue);
            first.level=0;
        }
        foreach(var item in ordered)
            item.paths.Sort((a,b)=>a.Depth!=b.Depth?a.Depth.CompareTo(b.Depth):a.inputs[0].key.CompareTo(b.inputs[0].key));
        // Только для новых стволов. При смене библиотеки установленные карты не подменяем.
        startMaterial=ids.ContainsKey(K.Sand)?K.Sand:ordered.Find(e=>e.Base)?.key??K.Sand;
    }
    internal bool Unlocked(NodeWeapon gun,Entry entry)
    {
        if(entry.Base || gun.Owned(entry.key)>0)return true;
        foreach(var path in entry.paths)if(path.Ready(gun))return true;
        return false;
    }
}
