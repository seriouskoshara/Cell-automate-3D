using System;
using UnityEngine;
using Room=HousePlan.Room;

internal sealed partial class EstatePlan
{
    internal enum Loss { Leak,Rot,Sag,Fire,Dismantle,MissingSheets,Theft,Tree,Flood,Ceiling,Patch,Collapse,Porch,Stove,Wind }
    internal Loss cause;
    internal static readonly string[] Causes={"Течь у конька","Сгнили венцы","Просадка основания","Пожар",
        "Разбор на доски","Снят шифер","Вынесли вещи","Упало дерево","Вода в погребе","Провал потолка",
        "Заплата на крыше","Обрушение угла","Сняли крыльцо","Разобрали печь","Сорвало скат"};
    internal bool occupied=>condition==HousePlan.Condition.InUse;
    internal bool tended=>occupied&&repair+order>=3;
    internal bool usedGarden;
    internal int rows=>usedGarden?5:!occupied?0:people==1?3:tended?11:6;
    internal int age;
    internal bool renewed;
    internal bool linoleum=>renewed&&occupied&&income>=2&&Roll(decor,201,3)==0;
    void History()
    {
        age=vocation=="role.pensioner"?61+Roll(seed,153,25):29+Roll(seed,153,32);
        if(address==1&&vocation=="role.pensioner")age=82;
        cause=(Loss)Roll(damage,49,Causes.Length);
        if(condition==HousePlan.Condition.Ruin)cause=Roll(damage,51,2)==0?Loss.Fire:Loss.Dismantle;
        events.Add((0,$"Участок у дороги. В семье было {former} чел."));
        if(era>=1){
            events.Add((1,masonry?"Кирпичные стены, ввод со столба":"Сруб, дощатая обшивка, ввод со столба"));
            foreach(var r in rooms)if(r.extension&&r.role==Room.Store)events.Add((1,r.title));
        }
        if(era>=2){
            if(Double)events.Add((2,"Надстроили этаж и пристроили лестницу"));
            if(type==EstateType.Duplex)events.Add((2,"Разделили жильё. Общий проём зашит"));
            if(pattern==3)events.Add((2,"Сарай переоборудован под ремонт техники"));
        }
        if(era>=3){
            events.Add((3,$"Жильцов {people}"));
            if(people<2)foreach(var room in rooms)
                if(room.role==Room.Bedroom&&room!=First(Room.Bedroom)){
                    room.cold=true;
                    events.Add((3,room.title+" теперь служит кладовой"));
                }
        }
        renewed=era==4&&occupied&&repair>=2&&income>0;
        if(era==4){
            if(renewed)events.Add((4,"На переднем скате заменили кровлю"));
            if(linoleum)events.Add((4,"На кухне поверх половиц постелили линолеум"));
            if(years>0)events.Add((4,$"Пустует {years} г."));
            if(condition is HousePlan.Condition.Abandoned or HousePlan.Condition.Ruin)
                events.Add((4,Causes[(int)cause]));
        }
    }
}

internal sealed partial class HousePlan
{
    bool Burnt => estate!=null ? estate.cause==EstatePlan.Loss.Fire : (seed&4)==0;
    int StoveX => estate!=null ? estate.core.width/2-X : 0;
    int BurnSize => 10+estate.years;
    int FireDistance(int x,int z)
    {
        int dx=(estate.damage&1)==0 ? x : estate.core.width-1-x;
        int dz=(estate.damage&2)==0 ? z : estate.core.height-1-z;
        return Math.Abs(dx)+Math.Abs(dz)/2;
    }

    // У пожарища уцелела каменная печь с трубой и обгорели венцы.
    // После разбора остались цоколь и штабель досок в глубине дома.
    void RuinColumn(HouseCatalog c,int x,int z,int k,bool wall,int doorX)
    {
        if(z< -Z+16 && Math.Abs(x-doorX)<=8)return;
        int damage=estate?.damage??seed;
        float patch=VoxelRenderer.Hash((x+X)/6,damage,(z+Z)/6);
        float grain=VoxelRenderer.Hash(x,damage,z);
        int stove=Math.Max(Math.Abs(x-StoveX),Math.Abs(z));
        bool boards=Math.Abs(x-StoveX)<=15 && Math.Abs(z-Z/2)<=5;
        if(!wall && (Burnt ? stove>4 : !boards)){
            float weeds=Mathf.PerlinNoise((damage&1023)+x*.065f,(damage>>10&1023)+z*.065f);
            float threshold=(Burnt ? .73f : .63f)-.005f*(estate?.years??20);
            if(weeds>threshold){
                cells[k]=c.dirt;
                return;
            }
        }
        if(Burnt){
            if(stove<=4){
                int h=stove<=1 ? 33 : 11;
                for(int y=1;y<=h;y++)cells[k+y]=c.stone;
            }else if(wall){
                int h=1+(int)(patch*11+grain*3);
                for(int y=1;y<=h;y++)cells[k+y]=y<=2 || estate?.masonry==true ? c.stone : c.wood;
            }else if(patch>.74f && grain>.32f)cells[k+1]=c.wood;
        }else if(wall){
            if(patch>.24f)cells[k+1]=c.stone;
            if(patch>.73f && grain>.2f)cells[k+2]=c.stone;
        }else if(boards){
            int h=2+2*((z+Z)%3);
            for(int y=1;y<=h;y++)cells[k+y]=c.wood;
        }
    }

    Finish RuinFinish(int x,int y,int z)
    {
        if(!Burnt){
            if(y==0)return Finish.Paver;
            if(Math.Abs(x-StoveX)<=15 && Math.Abs(z-Z/2)<=5)return y%2==0 ? Finish.Boards : Finish.Oak;
            return Finish.PaverDark;
        }
        if(y>0 && Math.Abs(x-StoveX)<=4 && Math.Abs(z)<=4)return y>30 ? Finish.Tar : Finish.Brick;
        float ash=VoxelRenderer.Hash(x/3,estate?.damage??seed,z/3);
        if(y==0)return ash<.1f ? Finish.Ash : ash<.42f ? Finish.Ridge : Finish.Patch;
        return ash<.2f ? Finish.Umber : Finish.Tar;
    }

    bool HasFlue(int x,int z)
    {
        foreach(var flue in flues)if(flue.Contains(new Vector2Int(x,z)))return true;
        return false;
    }

    void Weather(HouseCatalog c)
    {
        if(condition!=Condition.Abandoned)return;
        var p=estate;
        // Эти события уже учтены в планировке двора и обстановке.
        if(p.cause is EstatePlan.Loss.Theft or EstatePlan.Loss.Flood or EstatePlan.Loss.Porch or EstatePlan.Loss.Stove)return;
        int cx=EstatePlan.Roll(p.damage,13,p.core.width-20)+10;
        int cz=EstatePlan.Roll(p.damage,14,p.core.height-20)+10;
        int size=5+p.years,ceil=p.levels*EstatePlan.Storey;
        bool along=p.roof is 1 or 7 or 8;
        for(int z=0;z<p.depth;z++)
        for(int x=0;x<p.width;x++){
            if(!p.Inside(x,z) || HasFlue(x,z))continue;
            int dx=x-cx,dz=z-cz,dist=dx*dx+dz*dz;
            int edge=Math.Min(Math.Min(x,p.width-x-1),Math.Min(z,p.depth-z-1));
            int k=Index(x-X,0,z-Z),top=p.Top(x,z);
            int ragged=(int)(VoxelRenderer.Hash(x/3,p.damage,z/3)*5);
            bool patch=dist<size*size+ragged*size;
            // Не удаляем проёмы с петлями и отдельными листами стекла.
            void Breach(int bottom)=>Array.Clear(cells,k+bottom,Layers-bottom);
            switch(p.cause){
                case EstatePlan.Loss.Patch:
                    if(patch)cells[k+top+1]=c.wood;
                    break;
                case EstatePlan.Loss.Rot:
                    if(edge<=1 && Math.Abs(dx)<size)Array.Clear(cells,k+1,Math.Min(6,(size-Math.Abs(dx))/2));
                    break;
                case EstatePlan.Loss.Sag:
                    if(x+z<size*2)Array.Clear(cells,k+1,Math.Min(6,1+(size*2-x-z)/5));
                    break;
                case EstatePlan.Loss.Tree:
                    if(Math.Abs(dx-dz/2)<3+size/4)Breach(ceil-1);
                    break;
                case EstatePlan.Loss.Fire:
                    if(FireDistance(x,z)<BurnSize+ragged)Breach(ceil-3);
                    break;
                case EstatePlan.Loss.Collapse:
                    if(x+z<size*3+ragged)Breach(ceil-3);
                    break;
                case EstatePlan.Loss.Dismantle:
                    if(Math.Abs(along ? dz : dx)<=size){
                        cells[k+top+1]=0;
                        if((along ? z : x)%9!=0)cells[k+top]=0;
                    }
                    break;
                case EstatePlan.Loss.Wind:
                    if((along ? x : z)<size+ragged && Math.Abs(along ? dz : dx)<size*2)Breach(top);
                    break;
                case EstatePlan.Loss.MissingSheets:
                    if(Math.Abs((along ? z : x)/11-(along ? cz : cx)/11)<=p.years/8 &&
                        Math.Abs((along ? x : z)/15-(along ? cx : cz)/15)<=1)cells[k+top+1]=0;
                    break;
                case EstatePlan.Loss.Leak:
                    if(patch)Breach(top-1);
                    break;
                case EstatePlan.Loss.Ceiling:
                    if(patch)Breach(ceil-1);
                    break;
            }
        }
    }
}
