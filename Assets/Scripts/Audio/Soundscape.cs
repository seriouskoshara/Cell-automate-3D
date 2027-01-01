using UnityEngine;

internal sealed partial class WorldAudio
{
    static readonly string[] beds={"Wind","Cricket","Stream","Fire","NightWind"};
    readonly Voice[] ambient=new Voice[beds.Length];
    readonly float[] target=new float[beds.Length];
    float nextScan;

    byte Cell(Vector3 metres,bool bodies=false)
    {
        var p=Vector3Int.FloorToInt(metres/vs);
        if(!world.In(p.x,p.y,p.z)) return 0;
        int i=world.Idx(p.x,p.y,p.z);
        if(!world.chunkLoaded[world.ChunkOf(i)]) return 0;
        if(bodies && BodyManager.ContactMaterial(world,i,out byte id,out _)) return id;
        return world.g[i];
    }

    bool Liquid(byte id) => id<reg.n && reg.kind[id]==MatKind.Liquid;
    string Material(byte id) => id<library.materials.Count ? library.materials[id].name : "";

    internal float Obstruction(Vector3 a,Vector3 b)
    {
        Vector3 ray=b-a;
        int n=Mathf.Min(240,Mathf.CeilToInt(ray.magnitude/vs*1.35f));
        float thickness=0;
        int previous=-1;
        for(int i=2;i<n-1 && thickness<3;i++)
        {
            var p=Vector3Int.FloorToInt((a+ray*((float)i/n))/vs);
            if(!world.In(p.x,p.y,p.z)) continue;
            int k=world.Idx(p.x,p.y,p.z);
            if(k==previous || !world.chunkLoaded[world.ChunkOf(k)]) continue;
            previous=k;
            byte id=world.g[k];
            if(id==0 && BodyManager.ContactMaterial(world,k,out byte m,out _)) id=m;
            if(id==0 || id>=reg.n || reg.kind[id]!=MatKind.Solid) continue;
            thickness+=Material(id) switch { "Glass"=>.5f,"ChainLink" or "Провод"=>.05f,_=>1 };
        }
        return Mathf.Clamp01(thickness*.42f);
    }

    void Environment(float dt,float night)
    {
        for(int i=0;i<ambient.Length;i++)
        {
            var v=ambient[i];
            if(v==null)
            {
                var clip=Pick(beds[i]);
                if(!clip) continue;
                var obj=new GameObject(beds[i]);
                obj.transform.SetParent(root.transform,false);
                var source=obj.AddComponent<AudioSource>();
                source.clip=clip;
                source.playOnAwake=false;
                source.loop=true;
                source.volume=0;
                source.Play();
                ambient[i]=new Voice { source=source,filter=obj.AddComponent<AudioLowPassFilter>(),
                    bus=SoundBus.Ambient,local=i is not (2 or 3),radius=14 };
            }
        }
        bool scan=time>=nextScan;
        if(scan)
        {
            nextScan=time+.28f;
            float cover=Obstruction(ears,ears+Vector3.up*9);
            float sky=1-Mathf.SmoothStep(0,1,cover*1.6f);
            float hush=1-.76f*tension;
            target[0]=(.09f+.18f*sky)*(1-.55f*night)*hush;
            target[1]=(.005f+.028f*night)*sky*hush*hush;
            target[4]=(.11f+.35f*sky)*night*hush;
            foreach(var bed in ambient)
                if(bed!=null && bed.local) bed.obstruction=settings.occlusion?1-sky:0;
            // Редкая выборка вокруг слушателя, независимо от размеров окна.
            float water=196,fire=196,wood=36;
            Vector3 timber=default;
            int moving=0;
            var center=Vector3Int.FloorToInt(ears/vs);
            int step=Mathf.Max(1,Mathf.RoundToInt(.75f/vs));
            for(int z=-12;z<=12;z++)
            for(int x=-12;x<=12;x++)
            for(int y=-7;y<=4;y++)
            {
                int u=center.x+x*step,h=center.y+y*step,v=center.z+z*step;
                if(!world.In(u,h,v)) continue;
                int k=world.Idx(u,h,v);
                if(world.moved[k] && world.chunkLoaded[world.ChunkOf(k)]) moving++;
                byte id=world.g[k];
                if(id==0 || !world.chunkLoaded[world.ChunkOf(k)]) continue;
                string material=Material(id);
                if(material is not ("Water" or "Fire" or "BurningWood" or "Wood")) continue;
                Vector3 p=new Vector3(u+.5f,h+.5f,v+.5f)*vs;
                float sq=(p-ears).sqrMagnitude;
                if(material=="Wood")
                {
                    if(sky<.5f && y>=0 && sq>2 && sq<wood) { timber=p; wood=sq; }
                    continue;
                }
                bool wet=material=="Water";
                int index=wet?2:3;
                if(sq>=(wet?water:fire) || ambient[index]==null) continue;
                if(wet) water=sq; else fire=sq;
                ambient[index].position=p;
            }
            target[2]=water<196?.47f:0;
            target[3]=fire<196?.74f:0;
            NightCall(night,sky,wood<36,timber);
            if(fire<36 || moving>=100) Music?.Activity.Raise(MusicState.Pressure);
            else if(fire<196 || moving>=12) Music?.Activity.Raise(MusicState.Growth);
        }
        for(int i=0;i<ambient.Length;i++)
        {
            var v=ambient[i];
            if(v==null) continue;
            v.gain=Mathf.MoveTowards(v.gain,target[i],dt*(v.local?.19f:.48f));
            Mix(v,scan && !v.local);
        }
    }

    internal static string StepKey(string material,bool wet,bool slow) => wet ? "Wade" : material switch
    {
        "Wood" or "BurningWood" or "Branch"=>"Wood",
        "Grass" or "Leaves" or "Хлопок"=>slow?"GrassSlow":"Grass",
        "Stone" or "Bedrock" or "Asphalt" or "RoadPaint" or "Clay" or "Steel" or "Hull" or "Ice" or "Glass"=>"Hard",
        "ChainLink" or "Провод"=>"Metal",
        "Mud" or "WetSand"=>"Wade",
        _=>"Gravel"
    };

    internal void Foot(Vector3 pos,bool hero,Species kind,float strength,bool slow)
    {
        if(hero) Music?.Activity.Raise(MusicState.Growth);
        if(!hero && !Near(pos,15)) return;
        byte top=Cell(pos+Vector3.up*(.3f*vs));
        bool wet=Liquid(top);
        string ground=Material(top!=0 && (wet || Material(top)=="Grass") ? top : Cell(pos-Vector3.up*(.25f*vs),true));
        string key=StepKey(ground,wet,slow);
        float pitch=ground switch { "Sand" or "Dirt"=>.79f,"Mud"=>.65f,"Ice"=>1.23f,_=>1 };
        if(kind is Species.Bull or Species.Cow or Species.Horse) pitch*=.71f;
        else if(kind is not Species.Human) pitch*=1.23f;
        float gain=hero?.68f:kind==Species.Human?.6f:.36f;
        if(key is "Grass" or "GrassSlow")
        {
            gain*=.66f;
            pitch*=.92f;
        }
        else if(key is "Wade" or "Metal") gain*=.52f;
        else gain*=.88f;
        Play(key,SoundBus.Step,pos,gain*strength,15,pitch*Vary(.09f),local:hero);
    }
}
