using System;
using System.IO;
using System.IO.Compression;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
internal sealed class GrowthArchive
{
    [Serializable]
    internal sealed class Entry
    {
        public int id,parent,generation,humanity;
        public bool retired,dead;
        public string name;
        public Species species;
        public ResidentLook look;
        public int extra,torso,lungs,legs;
        internal ResidentMorph Morph=>new(look,extra,torso,lungs,legs);
        public GrowthEvent[] history;
        public GrowthEvent final;
        public string[] notes;
        public float turn;
        public Vector3 normal;

        internal GrowthBody Build(BlockModel model,int index,out GrowthEvent e)
        {
            bool last=index<0;
            e=last?final:history[index];
            var b=VillagePopulation.Replay(new GrowthBody(model,species==Species.Human),
                history,last?history.Length:index);
            VillagePopulation.Cut(b,e.damage,e.cuts);
            e.Load(b);
            GrowthSeries.Validate(b);
            return b;
        }
    }

    public int version=GrowthCatalog.Version,seed;
    public string date;
    public List<Entry> records=new();
    internal static string PathName=>Path.Combine(Application.isBatchMode?"Logs":Application.persistentDataPath,"growth-last.json.gz");

    internal void Write(string path)
    {
        var temp=path+".new";
        using(var file=File.Create(temp))
        using(var gzip=new GZipStream(file,System.IO.Compression.CompressionLevel.Fastest))
        using(var writer=new StreamWriter(gzip))writer.Write(JsonUtility.ToJson(this));
        if(File.Exists(path))File.Replace(temp,path,null);
        else File.Move(temp,path);
    }
    internal static GrowthArchive Read(string path)
    {
        using var file=File.OpenRead(path);
        using var gzip=new GZipStream(file,CompressionMode.Decompress);
        using var reader=new StreamReader(gzip);
        var data=JsonUtility.FromJson<GrowthArchive>(reader.ReadToEnd());
        if(data==null || data.version!=GrowthCatalog.Version || data.records==null || data.records.Count==0)
            throw new InvalidDataException("Нет записей этой версии");
        return data;
    }
}

internal sealed partial class VillagePopulation
{
    bool growthSaved;
    internal GrowthArchive CollectGrowth()
    {
        var result=new GrowthArchive{seed=village.Seed,date=DateTime.Now.ToString("yyyy-MM-dd HH:mm")};
        var seen=new HashSet<int>();
        void Record(Creature c)
        {
            if(!c.HasGrowth && !c.retired || !seen.Add(c.id))return;
            var state=new GrowthEvent{damage=c.missing,cuts=c.cuts.ToArray()};
            if(c.anatomy!=null)state.Record(c.anatomy);
            else
            {
                var ids=new SortedSet<int>(c.condition.Keys);ids.UnionWith(c.contents.Keys);
                int n=ids.Count;
                state.stateParts=new int[n];state.injuries=new float[n];state.controls=new float[n];state.contents=new float[n];
                int i=0;
                foreach(int key in ids)
                {
                    state.stateParts[i]=key;
                    if(c.condition.TryGetValue(key,out var p)){state.controls[i]=p.control;state.injuries[i]=p.injury;}
                    else state.controls[i]=1;
                    c.contents.TryGetValue(key,out state.contents[i]);i++;
                }
            }
            result.records.Add(new GrowthArchive.Entry{id=c.id,parent=c.parent,generation=c.generation,humanity=c.humanity,
                look=c.Person?LookForGrowth(c):default,species=c.kind,name=c.name,retired=c.retired,dead=!c.Alive,
                extra=c.morph.extra,torso=c.morph.torso,lungs=c.morph.lungs,legs=c.morph.legs,
                history=c.history.ToArray(),notes=c.changes.ToArray(),final=state,
                turn=c.motor!=null?1:c.turn,normal=c.motor?.normal??c.resting});
        }
        foreach(var c in archive)Record(c);
        foreach(var c in all)Record(c);
        result.records.Sort((a,b)=>a.id.CompareTo(b.id));
        return result;
    }

    internal void SaveGrowth()
    {
        if(growthSaved || !growthEnabled || Application.isBatchMode)return;
        growthSaved=true;
        try
        {
            var data=CollectGrowth();
            if(data.records.Count>0)data.Write(GrowthArchive.PathName);
        }
        catch(Exception e){Debug.LogError("Не удалось сохранить историю роста • "+e.Message);}
    }
}
