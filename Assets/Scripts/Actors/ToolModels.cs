using System.Collections.Generic;
using UnityEngine;

internal sealed partial class VillagePopulation
{
    readonly Dictionary<ToolKind,BlockModel> toolModels=new();
    readonly Dictionary<Implement,GameObject> looseModels=new();

    internal BlockModel ToolModel(ToolKind kind)
    {
        if(toolModels.TryGetValue(kind,out var model)) return model;
        model=ScriptableObject.CreateInstance<BlockModel>();
        model.library=library;
        model.name=village.data.Weapon(kind).title;
        model.swingPath=kind switch
        {
            ToolKind.Axe=>BlockModel.SwingPath.Overhead,
            ToolKind.Fork or ToolKind.Knife=>BlockModel.SwingPath.Thrust,
            _=>BlockModel.SwingPath.Sweep
        };
        model.attachments.Add(new BlockModel.Attachment {name="Хват",key="handle"});
        if(kind!=ToolKind.Knife)
            model.attachments.Add(new BlockModel.Attachment {name="Цевьё",key="front",position=Vector3.forward*1.35f});
        void Block(int x,int y,int z,int material)
        {
            model.blocks.Add(new BlockModel.Block {materialId=material,divisions=2,
                min=new Vector3(x*.5f-.25f,y*.5f-.25f,z*.5f)});
        }
        int end=kind switch { ToolKind.Knife=>1,ToolKind.Axe=>6,ToolKind.Shovel=>8,_=>10 };
        for(int z=kind==ToolKind.Knife?-1:-3;z<end;z++) Block(0,0,z,8);
        switch(kind)
        {
            case ToolKind.Knife:
                for(int x=-1;x<=1;x++) Block(x,0,1,14);
                for(int z=2;z<=5;z++)
                {
                    Block(0,0,z,23);
                    if(z<5) Block(-1,0,z,14);
                }
                break;
            case ToolKind.Fork:
            case ToolKind.Rake:
                int half=kind==ToolKind.Fork?2:4;
                for(int x=-half;x<=half;x++)
                {
                    Block(x,0,end,14);
                    if(kind==ToolKind.Fork && x%2==0)
                        for(int z=1;z<=4;z++) Block(x,0,end+z,23);
                    if(kind==ToolKind.Rake && x%2==0)
                    {
                        Block(x,0,end+1,23);
                        Block(x,-1,end+1,23);
                    }
                }
                break;
            case ToolKind.Axe:
                for(int x=-1;x<=3;x++)
                {
                    int flare=x>1?1:0;
                    for(int z=end-flare;z<=end+1+flare;z++) Block(x,0,z,14);
                }
                for(int z=-2;z<=3;z++) Block(4,0,end+z,23);
                break;
            case ToolKind.Shovel:
                for(int x=-1;x<=1;x++) for(int z=0;z<=3;z++) Block(x,0,end+z,z==3?23:14);
                break;
            case ToolKind.Scythe:
                for(int x=0;x<=8;x++)
                {
                    int z=end-x*x/20;
                    Block(-x,0,z,23);
                    if(x<7) Block(-x,0,z+1,14);
                }
                break;
        }
        var edge=kind switch
        {
            ToolKind.Knife=>new Vector3(0,0,5),
            ToolKind.Fork=>new Vector3(0,0,end+4),
            ToolKind.Axe=>new Vector3(4,0,end),
            ToolKind.Rake=>new Vector3(0,-1,end+1),
            ToolKind.Shovel=>new Vector3(0,0,end+3),
            _=>new Vector3(-8,0,end-3)
        };
        model.attachments.Add(new BlockModel.Attachment {name="Кромка",key="edge",position=edge*.5f});
        toolModels.Add(kind,model);
        return model;
    }

    void ChangeModel(Creature c)
    {
        if(c.body==null || !c.body.Actor || c.life.Dead) return;
        var actor=c.body.Actor;
        if(c.altered) Object.Destroy(c.altered);
        actor.model=Appearance(c);
        actor.Rebuild();
        c.mount=new WeaponMount(actor);
        c.mount.SetVisible(c.Weapon!=ToolKind.Fists);
    }

    readonly Dictionary<Company,(GameObject view,BlockModel model)> tabletop=new();

    void ShowTable(Company g)
    {
        if(!g.domino && !g.tea) return;
        var top=g.place.Surface*vs;
        bool visible=g.Active(village.data.hour) && (hero.pos-top).sqrMagnitude<48*48 && Loaded(top);
        if(tabletop.TryGetValue(g,out var record))
        {
            if(!visible || record.view.transform.position!=top)
            {
                Object.Destroy(record.view);
                Object.Destroy(record.model);
                tabletop.Remove(g);
            }
            return;
        }
        if(!visible || g.confirmed<0) return;
        var model=ScriptableObject.CreateInstance<BlockModel>();
        model.library=library;
        void Piece(int x,int y,int z,int material)
        {
            model.blocks.Add(new BlockModel.Block {materialId=material,divisions=4,
                min=new Vector3(x,y,z)*.25f});
        }
        // Четверти клетки вдоль длинной стороны стола. Кости лежат в центре,
        // посуда стоит по краям, не перекрывая партию.
        if(g.domino)
        {
            void Tile(int x,int z,bool cross)
            {
                for(int i=0;i<4;i++)
                for(int j=0;j<2;j++)
                    Piece(x+(cross?j:i),0,z+(cross?i:j),i==1 && j==0?14:23);
            }
            Tile(-10,-4,false); Tile(-5,-4,true); Tile(-2,-2,false);
            Tile(3,-2,false); Tile(8,-2,true); Tile(3,3,false); Tile(-2,3,false);
            Tile(-13,7,false); Tile(-8,7,false); Tile(5,-11,false);
        }
        void Cup(int x,int z,int height)
        {
            for(int y=0;y<height;y++)
            for(int i=0;i<3;i++)
            for(int j=0;j<3;j++)
                Piece(x+i,y,z+j,i==1 && j==1?8:23);
        }
        if(g.tea) { Cup(-17,-9,3);Piece(-14,1,-8,23); }
        if(g.bottle)
        {
            for(int y=0;y<6;y++)
            for(int x=14;x<=16;x++)
            for(int z=5;z<=7;z++)
                Piece(x,y,z,y==3?23:18);
            for(int y=6;y<9;y++) Piece(15,y,6,y==8?23:18);
            Cup(9,8,2);Cup(-9,-12,2);
        }
        var obj=new GameObject(g.title+" • "+g.place.id);
        var actor=obj.AddComponent<BlockModelActor>();
        actor.model=model;actor.cellSize=vs;
        obj.transform.position=top;
        obj.transform.rotation=Quaternion.LookRotation(Vector3.Cross(g.place.inward,Vector3.up),Vector3.up);
        tabletop.Add(g,(obj,model));
    }

    void GroundTools()
    {
        if(!library || hero==null) return;
        foreach(var g in groups) ShowTable(g);
        foreach(var item in tools)
        {
            bool visible=item.holder==0 && (hero.pos-item.position).sqrMagnitude<48*48 && Loaded(item.position);
            if(looseModels.TryGetValue(item,out var obj))
            {
                if(!visible) { Object.Destroy(obj); looseModels.Remove(item); }
                continue;
            }
            if(!visible) continue;
            obj=new GameObject("Инструмент "+item.id);
            var view=obj.AddComponent<BlockModelActor>();
            view.model=ToolModel(item.kind);
            view.cellSize=vs;
            obj.transform.position=item.position+Vector3.up*(vs*.85f);
            obj.transform.rotation=Quaternion.Euler(0,(item.id*71)%360,0);
            looseModels.Add(item,obj);
        }
    }
}
