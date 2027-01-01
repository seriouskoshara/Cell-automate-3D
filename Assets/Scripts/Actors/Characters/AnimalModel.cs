using System;
using UnityEngine;

// Как у жителей, метка хранит и материал, и владельца клетки. Сетка и палитра
// создаются один раз на вид, положение суставов остаётся индивидуальным.
internal sealed class AnimalModel
{
    internal const int Body=1, Neck=2, Head=3, Tail=4;
    internal const int Width=112, Depth=112, Height=64;
    static readonly ushort[] mainGrid=new ushort[Width*Depth*Height];
    readonly ushort[] grid;
    const int Coat=1, Shade=2, Light=3, Cream=4, Dark=5, Nose=6, Eye=7, Gold=8,
        Pink=9, Horn=10, Red=11, Amber=12, Green=13, White=14, Slate=15, Brown=16;
    readonly Species kind;
    readonly BlockModel model;
    readonly bool young, bovine, wool, goat, pig, horse, rabbit, cat, canine;

    internal static bool Bird(Species k) => k is Species.Hen or Species.Cock or Species.Chick
        or Species.Duck or Species.Goose or Species.Crow;

    AnimalModel(Species k,ushort[] cells,bool surfaceOnly=false)
    {
        grid=cells;
        kind=k;
        young=k is Species.Calf or Species.Piglet or Species.Lamb or Species.Kid or Species.Chick;
        bovine=k is Species.Cow or Species.Bull or Species.Calf;
        wool=k is Species.Sheep or Species.Ram or Species.Lamb;
        goat=k is Species.Goat or Species.Buck or Species.Kid;
        pig=k is Species.Pig or Species.Piglet or Species.Boar;
        horse=k==Species.Horse;
        rabbit=k==Species.Rabbit;
        cat=k==Species.Cat;
        canine=k is Species.Dog or Species.Wolf or Species.Fox;
        if(surfaceOnly)return;
        model=ScriptableObject.CreateInstance<BlockModel>();
        model.name=k.ToString();
        model.residentGrid=true;
        model.anatomyShell=true;
        model.library=Palette(k);
        model.rig=new BlockRig {
            enabled=true, animal=k, spine=Body, head=Head,
            leftLeg=new BlockRig.Chain(5,6,7), rightLeg=new BlockRig.Chain(8,9,10),
            leftArm=new BlockRig.Chain(11,12,13), rightArm=new BlockRig.Chain(14,15,16),
            handWeight=0, primary="", support=""
        };
    }

    void Fill()
    {
        Array.Clear(grid,0,Width*Depth*Height);
        if(Bird(kind)) Plumage();
        else Mammal();
    }

    // У горизонта свой рабочий буфер. На фоновом потоке не создаём
    // ScriptableObject и не трогаем модель, используемую симуляцией.
    internal static Color32[] Surface(Species kind,ushort[] cells)
    {
        new AnimalModel(kind,cells,surfaceOnly:true).Fill();
        var rgb=CoatColors(kind);
        var colors=new Color32[rgb.Length];
        for(int i=0;i<colors.Length;i++)colors[i]=Tint(rgb[i],i);
        return colors;
    }

    internal static BlockModel Create(Species kind)
    {
        if(kind==Species.Human) throw new ArgumentException(nameof(kind));
        var a=new AnimalModel(kind,mainGrid);
        a.Fill();
        a.Tissues();
        var m=a.model;
        ResidentModel.Emit(m,mainGrid,Width,Depth,Height);
        var leg=m.rig.leftLeg;
        float reach=m.GetPart(leg.upper).pivot.y-m.GetPart(leg.end).pivot.y;
        m.rig.stride=reach*(a.rabbit?1.48f:Bird(kind)?1.05f:a.pig?1.24f:.96f);
        m.rig.lift=reach*(a.horse?.27f:.32f);
        m.rig.probe=reach*.43f;
        return m;
    }

    internal static Vector3 Scale(CreatureProfile c,BlockModel model)
    {
        var extent=BlockModelActor.ModelBounds(model).size;
        float width=BodyWidth(c);
        float length=BodyLength(c);
        float unit=c.height/extent.y;
        return new Vector3(width/(unit*extent.x),1,length/(unit*extent.z));
    }

    internal static float BodyWidth(CreatureProfile c)=>c.kind switch
        { Species.Crow=>5, Species.Cat=>1.15f, _=>c.diameter };

    internal static float BodyLength(CreatureProfile c)=>c.kind switch
        {
            Species.Bull or Species.Horse=>14, Species.Cow=>13, Species.Calf=>8,
            Species.Cat=>3.6f, Species.Crow=>3,
            Species.Wolf or Species.Dog or Species.Fox=>1.65f*c.height,
            Species.Boar or Species.Pig=>1.6f*c.height,
            _=>1.3f*c.height
        };

    internal static int CoatColor(Species k)=>k switch {
            Species.Cat=>0x626071, Species.Dog=>0xb47944, Species.Wolf=>0x858480,
            Species.Fox=>0xd36429, Species.Rabbit=>0xb8a893, Species.Horse=>0x975034,
            Species.Cow=>0xeee1c6, Species.Calf=>0xc58a5d, Species.Bull=>0x473632,
            Species.Goat=>0xbaa48a, Species.Buck=>0x8c6448, Species.Kid=>0xe7d2ab,
            Species.Sheep=>0xe0d4b8, Species.Ram=>0xb8a78d, Species.Lamb=>0xf2e5c7,
            Species.Pig=>0xe4a290, Species.Piglet=>0xf5bca4, Species.Boar=>0x6a4e40,
            Species.Crow=>0x343448, Species.Goose=>0xe9e6d9, Species.Duck=>0xada99d,
            Species.Chick=>0xffd260, Species.Cock=>0xa33f23, _=>0xc98045
        };

    static int[] CoatColors(Species k)
    {
        int coat=CoatColor(k);
        return new[]{0,coat,coat,coat,0xffedce,0x34282b,0x201e26,0x100f19,0xf6a527,
            0xcb716b,0xdac29a,0xc93225,0xe3ad43,0x20625a,0xfff9ec,0x505568,0x73432a};
    }

    static Color Tint(int rgb,int i)
    {
        var c=new Color32((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb,255);
        Color tint=(Color)c*(i==Shade?.74f:i==Light?1.14f:1);
        tint.a=1;
        return tint;
    }

    static MaterialLibrary Palette(Species k)
    {
        var colors=CoatColors(k);
        var lib=ScriptableObject.CreateInstance<MaterialLibrary>();
        lib.name="Палитра · "+k;
        void Dye(int i,int rgb)
        {
            lib.materials.Add(new MatDef {id=i,color=Tint(rgb,i),name=k+" "+i,
                colorVariation=0,kind=i==0?MatKind.Empty:MatKind.Solid});
        }
        for(int i=0;i<colors.Length;i++) Dye(i,colors[i]);
        for(int i=colors.Length;i<55;i++)Dye(i,colors[Coat]);
        // Номера тканей совпадают с палитрой жителей.
        int[] tissues={0x955551,0xe6d4ad,0xd89696,0xba6569,0xc26c70,0x952936,
            0x7d3931,0xba7962,0xa66556,0xf1dfbb,0xe8cda3,0xba5b58};
        for(int i=0;i<tissues.Length;i++) Dye(55+i,tissues[i]);
        GrowthBody.AddTissues(lib,false);
        return lib;
    }

    static Vector3 P(float x,float y,float z)=>new Vector3(x,y,z);

    void Joint(int id,string name,int parent,Vector3 pivot,int mirror=0)
    {
        if(model is null)return;
        model.parts.Add(new BlockModel.Part {id=id,name=name,parentId=parent,pivot=pivot/16,mirrorId=mirror,
            flexibleJoint=parent!=0 && parent!=Body});
    }

    // Keep an intact coat on the moving parts. Bone and muscle sit beneath
    // that coat and become visible in sections and on the walls of wounds.
    static readonly int[] neighbours={1,-1,Width,-Width,Width*Depth,-Width*Depth};
    void Tissues()
    {
        bool bird=Bird(kind);
        float mid=model.GetPart(Body).pivot.y*16;
        int plane=Width*Depth;
        for(int i=plane;i<grid.Length-plane;i++)
        {
            int part=grid[i]>>8,m=grid[i]&255;
            if(part==0 || part==Head || m>56)continue;
            bool exposed=false;
            foreach(int d in neighbours)if(grid[i+d]>>8!=part){exposed=true;break;}
            if(exposed)
            {
                if(m is 55 or 56)grid[i]=(ushort)((part<<8)|Coat);
                continue;
            }
            if(m==56)continue;
            int tissue=GrowthBody.Muscle;
            if(part==Body)
            {
                if(m!=55)tissue=GrowthBody.Fat;
                else
                {
                    float y=i/plane+.5f-mid;
                    float x=i%Width+.5f-Width/2;
                    float z=i/Width%Depth+.5f-Depth/2;
                    if(z>0 && z<10 && Mathf.Repeat(z-.22f*y,2.6f)<1.15f &&
                        Mathf.Abs(x)>3 && y> -3 && y<5 && grid[i+(x<0?-1:1)]%256<17)tissue=56;
                }
            }
            else if(part==Tail || part==Neck)
            {
                if(part==Tail)tissue=GrowthBody.Tendon;
            }
            else if(bird && part>=11)
            {
                if(part==12 || part==15)continue;
                tissue=GrowthBody.Muscle;
            }
            else if((part-5)%3!=0)tissue=GrowthBody.Tendon;
            grid[i]=(ushort)((part<<8)|tissue);
        }
    }

    // Эллипсоиды и плавно сужающиеся сегменты. Рисунок шкуры вычисляется
    // в координатах тела до разбивки на суставы и не скользит при движении.
    void Oval(int part,int mat,Vector3 p,float rx,float ry,float rz)
    {
        for(int y=Mathf.Max(0,Mathf.FloorToInt(p.y-ry));y<p.y+ry;y++)
        for(int z=Mathf.FloorToInt(p.z-rz);z<p.z+rz;z++)
        {
            float dy=(y+.5f-p.y)/ry,dz=(z+.5f-p.z)/rz;
            float span=1-dy*dy-dz*dz;
            if(span<=0)continue;
            float dx=rx*Mathf.Sqrt(span);
            int i=(y*Depth+z+Depth/2)*Width+Width/2;
            for(int x=Mathf.CeilToInt(p.x-dx-.5f);x+.5f<=p.x+dx;x++)
            {
                int color=mat==Coat?Mark(part,Mathf.Abs(x+.5f),y+.5f,z+.5f):mat;
                grid[i+x]=(ushort)((part<<8)|color);
            }
        }
    }

    void Stroke(int part,int mat,Vector3 a,Vector3 b,float start,float end)
    {
        int n=Mathf.Max(1,Mathf.CeilToInt((b-a).magnitude));
        for(int i=0;i<=n;i++)
        {
            float t=(float)i/n,d=Mathf.Lerp(start,end,t);
            Oval(part,mat,Vector3.Lerp(a,b,t),d,d,d);
        }
    }

    int Mark(int part,float x,float y,float z)
    {
        if(part==Body)
        {
            if(kind==Species.Cow && (Square(z+11)+Square(y-30)<108 ||
                Square(z-7)+Square(y-22)<61 || z>11 && y>29))return Dark;
            if(kind==Species.Calf && (z< -6 || z>10) && y>20)return Cream;
            if(kind==Species.Dog && y>=23 && z<8 && z> -14)return Dark;
            if(kind==Species.Wolf && y>24+x*.65f)return Slate;
            if(kind==Species.Cat && y>23 && Mathf.Repeat(z+x*.42f,6)<2)return Dark;
            if(kind==Species.Duck && z>5)return Brown;
            if(kind==Species.Crow)return Slate;
            if((canine || cat || rabbit) && y<20 && z> -11)return Cream;
            if(wool && Mathf.Repeat(x*.7f+y+z*.55f,5)<1)return Light;
        }
        if(part==Head && x<1.6f && (horse || kind is Species.Dog or Species.Calf or Species.Goat))return Cream;
        if(part>=5 && y<7 && (horse || kind is Species.Cat or Species.Dog))return Cream;
        if(part>=5 && y<10 && (kind==Species.Fox || goat))return Dark;
        return Coat;
    }
    static float Square(float x)=>x*x;

    void Core(Vector3 center,Vector3 neck,Vector3 skull,Vector3 tail)
    {
        Joint(Body,"Корпус",0,center);
        Joint(Neck,"Шея",Body,neck);
        Joint(Head,"Голова",Neck,skull);
        Joint(Tail,"Хвост",Body,tail);
    }

    void Anatomy(Vector3 center,Vector3 head,float length,float width,float height)
    {
        Oval(Body,55,center,width*.81f,height*.76f,length*.84f);
        Oval(Body,63,center+P(0,-height*.23f,-length*.37f),width*.56f,height*.35f,length*.28f);
        Oval(Body,62,center+P(-width*.21f,0,-length*.06f),width*.32f,height*.29f,length*.19f);
        Oval(Body,61,center+P(width*.22f,-height*.13f,0),width*.31f,height*.25f,length*.18f);
        for(int s=-1;s<=1;s+=2)
            Oval(Body,s<0?58:59,center+P(s*width*.29f,1,length*.33f),width*.25f,height*.35f,length*.24f);
        Oval(Body,60,center+P(-1,-height*.22f,length*.4f),2,2.1f,2);
        Stroke(Body,64,center+P(0,height*.55f,-length*.68f),center+P(0,height*.55f,length*.65f),1.3f,1.3f);
        Oval(Body,65,center+P(0,1,-length*.61f),width*.53f,2,2);
        Oval(Head,56,head,4,4,4);
        Oval(Head,57,head,3,3,3);
    }

    void Mammal()
    {
        bool bull=kind==Species.Bull,boar=kind==Species.Boar;
        float y=horse?30:bovine?27:pig?18:rabbit?17:cat?21:23;
        float length=horse || bovine?21:pig?18:rabbit?13:young?14:17;
        float width=horse?8.5f:bovine?10:pig?10:rabbit?8:cat?6:canine?7:wool?10:8;
        float height=bull?12:bovine || horse || wool || pig?10:cat?6.5f:rabbit?9:8;
        var center=P(0,y,0);
        var neck=P(0,y+3,length*.64f);
        var skull=P(0,y+(horse?16:bovine?7:goat || wool?12:pig?3:rabbit?9:10),
            length+(horse?5:rabbit?2:4));
        var tail=P(0,y+height*.4f,-length+2);
        Core(center,neck,skull,tail);
        Oval(Body,Coat,center,width,height,length);
        Oval(Body,Coat,center+P(0,0,-length*.55f),width*.94f,height*.95f,length*.56f);
        Oval(Body,Coat,center+P(0,0,length*.53f),width,height*(bull || boar?1.27f:1.04f),length*.54f);
        if(horse || canine || cat || bovine)
        {
            // Shoulder blades, deep chest and haunches change the silhouette
            // without moving the gait's contact points.
            Oval(Body,Coat,center+P(0,-height*.42f,length*.48f),width*.84f,height*.82f,length*.42f);
            for(int s=-1;s<=1;s+=2)
            {
                Oval(Body,Coat,center+P(s*width*.73f,1,length*.56f),width*.39f,height*.97f,length*.32f);
                Oval(Body,Coat,center+P(s*width*.68f,0,-length*.63f),width*.46f,height*.94f,length*.38f);
            }
        }
        if(wool)
            for(int j=-12;j<=12;j+=5)
            for(int s=-1;s<=1;s+=2)
                Oval(Body,Coat,P(s*5,y+4,j),5.8f,6.8f,5.3f);
        if(kind==Species.Cow)Oval(Body,Pink,P(0,y-9,-10),5,4,5);
        if(boar || kind==Species.Wolf)
            for(int j=-8;j<16;j+=2)
                Stroke(Body,Dark,P(0,y+6,j),P(0,y+height+2+j*.15f,j-4),2.6f,1);
        Stroke(Neck,Coat,neck,skull,bull?10:width*.87f,horse?5:bovine?7:5.2f);
        if(horse)
        {
            Stroke(Neck,Dark,neck+P(0,7,-4),skull+P(0,4,-4),2.5f,2.3f);
            for(int i=0;i<10;i++)
            {
                var mane=Vector3.Lerp(neck,skull,i/10f)+P(-2,6,-3);
                Stroke(Neck,Dark,mane,mane+P(-3,-8,-2),2,1.3f);
            }
        }
        if(canine || cat)Stroke(Neck,Cream,neck+P(0,-3,4),skull+P(0,-3,2),4,3);
        Face(skull);
        Brush(tail);
        Anatomy(center,skull,length,width,height);
        for(int i=0;i<4;i++)
        {
            bool front=i>=2;
            int side=i%2==0?-1:1;
            float z=(front?1:-1)*length*(rabbit?.59f:.65f);
            var hip=P(side*width*.66f,y-1,z);
            var knee=P(hip.x,y*.54f,z+(front?-2:rabbit?5:3));
            var ankle=P(hip.x,2,z+(front?1:rabbit?-3:-1));
            Leg(i,hip,knee,ankle,width*(rabbit && !front?.57f:bovine || pig?.31f:.34f));
        }
    }

    void Face(Vector3 h)
    {
        bool boar=kind==Species.Boar;
        float size=bovine?7:young || rabbit?6.8f:6;
        Oval(Head,Coat,h,size,size,size+1);
        var muzzle=h+P(0,horse?-7:pig?-1:-3,horse?9:cat || rabbit?5:canine || boar?10:7);
        float snout=bovine?5:horse?4.5f:pig?4:cat?2.3f:3;
        Stroke(Head,cat || rabbit?Cream:Coat,h,muzzle,size-.6f,snout);
        if(horse || canine || bovine || cat)
        {
            Oval(Head,Shade,muzzle+P(0,-snout*.63f,-1),snout*.89f,snout*.56f,snout*1.1f);
            for(int side=-1;side<=1;side+=2)
                Oval(Head,Light,h+P(side*size*.61f,2.65f,size*.61f),2.25f,1.15f,2.2f);
        }
        var nose=muzzle+P(0,0,snout*.85f);
        if(cat || canine)
            for(int s=-1;s<=1;s+=2)Oval(Head,Cream,muzzle+P(s*1.6f,-.5f,0),2,1.9f,2);
        Oval(Head,pig && !boar || kind==Species.Cow || rabbit || cat?Pink:Nose,nose,
            cat || rabbit?1.3f:pig?4.4f:snout*.95f,cat || rabbit?1.1f:pig?3.5f:snout*.6f,1.7f);
        if(goat && !young)Stroke(Head,Dark,muzzle+P(0,-2,-1),muzzle+P(0,kind==Species.Buck?-11:-7,-2),2,1);
        for(int s=-1;s<=1;s+=2)
        {
            var eye=h+P(s*size*.73f,1.3f,size*.68f);
            Oval(Head,cat || canine?Amber:Dark,eye,1.75f,1.68f,1.7f);
            Oval(Head,Eye,eye+P(s*.64f,0,.72f),1.18f,1.39f,1.17f);
            // Snap the highlight to an exposed eye cell even on the
            // smallest heads. A floating sub-voxel spot disappears at rest.
            int glint=-1;
            float best=float.MaxValue;
            var aim=eye+P(s*1.35f,.83f,1.38f);
            for(int y=(int)eye.y-1;y<=eye.y+2;y++)
            for(int z=(int)eye.z-1;z<=eye.z+3;z++)
            for(int x=(int)eye.x-3;x<=eye.x+3;x++)
            {
                int at=(y*Depth+z+Depth/2)*Width+x+Width/2;
                if(grid[at]!=((Head<<8)|Eye) || grid[at+s]!=0 && grid[at+Width]!=0)continue;
                float dist=(aim-P(x+.5f,y+.5f,z+.5f)).sqrMagnitude;
                if(dist<best){best=dist;glint=at;}
            }
            if(glint>=0)grid[glint]=(Head<<8)|White;
            if(pig || bovine || horse)Oval(Head,Eye,nose+P(s*2,.4f,1.3f),1,1.2f,1);
            if(boar)Stroke(Head,Horn,muzzle+P(s*3,-2,0),muzzle+P(s*6,3,1),1.6f,.7f);
            bool floppy=bovine || wool || goat || kind==Species.Dog;
            var baseEar=h+P(s*3.6f,4,-1);
            var tip=h+P(s*(floppy?10:rabbit?6:5),rabbit?21:floppy?kind==Species.Dog?-2:3:11,rabbit?-5:-2);
            Stroke(Head,kind==Species.Dog?Dark:Coat,baseEar,tip,rabbit?2.8f:3.1f,floppy || rabbit?1.6f:.8f);
            if(!floppy)Stroke(Head,pig || rabbit || cat?Pink:Dark,baseEar+P(0,1,2.4f),tip+P(0,-1,1),1.45f,.8f);
            if(young)continue;
            var root=h+P(s*4,4,0);
            if(bovine)
            {
                var joint=h+P(s*10,6,1);
                Stroke(Head,Horn,root,joint,2.2f,1.8f);
                Stroke(Head,Horn,joint,h+P(s*12,10,kind==Species.Bull?6:1),1.8f,.7f);
            }
            if(goat)
            {
                var joint=h+P(s*5,11,-2);
                Stroke(Head,Horn,root,joint,2,1.4f);
                Stroke(Head,Horn,joint,h+P(s*7,kind==Species.Buck?16:13,-10),1.4f,.7f);
            }
            if(kind==Species.Ram)
            {
                for(int j=0;j<=32;j++)
                {
                    float t=j*.17f,r=8-j*.14f;
                    Oval(Head,j%4==0?Brown:Horn,h+P(s*(6+j*.16f),r*Mathf.Cos(t),-r*Mathf.Sin(t)),2.2f,2.4f,2.3f);
                }
            }
        }
    }

    void Brush(Vector3 p)
    {
        if(wool || goat || rabbit)
        {
            Oval(Tail,rabbit?White:Light,p+P(0,2,-3),3.2f,4,4);
            return;
        }
        if(pig && kind!=Species.Boar)
        {
            for(int j=0;j<20;j++)Oval(Tail,Pink,p+P(0,4-3*Mathf.Cos(j*.31f),-5-3*Mathf.Sin(j*.31f)),1.3f,1.3f,1.3f);
            Stroke(Tail,Coat,p,p+P(0,1,-5),1.6f,1.2f);
            return;
        }
        var mid=p+P(0,cat?10:kind==Species.Dog?6:-5,canine?-12:-6);
        var end=mid+P(0,cat?7:canine?-6:horse?-19:bovine?-15:-6,cat?4:canine?-10:-3);
        float r=kind==Species.Fox?4.8f:horse?3.8f:canine?3:cat?1.9f:1.2f;
        Stroke(Tail,horse?Dark:Coat,p,mid,2,r);
        Stroke(Tail,horse?Dark:Shade,mid,end,r,1.5f);
        Stroke(Tail,cat || kind==Species.Fox?Cream:Dark,Vector3.Lerp(mid,end,.72f),end,2.2f,1.5f);
    }

    void Leg(int index,Vector3 hip,Vector3 joint,Vector3 ankle,float r)
    {
        int id=5+3*index,pair=id+(index%2==0?3:-3);
        bool bird=Bird(kind),paw=cat || rabbit || canine;
        string side=(bird?"":index<2?"Задняя ":"Передняя ")+(index%2==0?"левая":"правая");
        Joint(id,side+(index<2?" · бедро":" · плечо"),Body,hip,pair);
        Joint(id+1,side+(index<2?" · голень":" · предплечье"),id,joint,pair+1);
        Joint(id+2,side+(bird || paw?" · лапа":" · копыто"),id+1,ankle,pair+2);
        int color=bird?kind==Species.Crow?Nose:Gold:Coat;
        Stroke(id,Coat,hip,joint,r*1.38f,r*.78f);
        if(!bird)
        {
            bool hind=index<2;
            var belly=Vector3.Lerp(hip,joint,.38f)+P(0,0,hind?-r*.49f:r*.39f);
            Oval(id,Coat,belly,r*1.27f,(hip.y-joint.y)*.58f,r*(hind?1.61f:1.29f));
            var hock=Vector3.Lerp(joint,ankle,.32f)+P(0,0,hind?-r*.65f:r*.25f);
            Stroke(id+1,color,joint,hock,r*.88f,r*.97f);
            Stroke(id+1,color,hock,ankle,r*.94f,r*.52f);
        }
        if(index<2 && !bird)Oval(id,Coat,hip+P(0,-3,1),r*1.35f,r*2,r*1.8f);
        Stroke(id+1,color,joint,ankle,r*.8f,r*.59f);
        if(!bird)
        {
            Stroke(id,56,hip,Vector3.Lerp(hip,joint,.78f),1.1f,.75f);
            if(r>2.65f)Stroke(id+1,56,Vector3.Lerp(joint,ankle,.14f),Vector3.Lerp(joint,ankle,.7f),.8f,.72f);
        }
        if(bird)
        {
            if(kind is Species.Duck or Species.Goose) Oval(id+2,Gold,ankle+P(0,-.8f,2),3.6f,1.1f,4.2f);
            for(int j=-1;j<=1;j++) Stroke(id+2,color,ankle,ankle+P(3*j,-1,5-Mathf.Abs(j)),1.3f,.9f);
        }
        else
        {
            float reach=rabbit && index<2?5:2.8f;
            Oval(id+2,paw?Coat:Dark,ankle+P(0,0,reach-2),paw?2.4f:r*.92f,2,reach);
            if(paw)for(int j=-1;j<=1;j++)
                Oval(id+2,kind==Species.Fox?Dark:Light,ankle+P(j*1.5f,-.6f,2*reach-2.1f-.4f*Mathf.Abs(j)),1.08f,1.38f,1.45f);
            else if(!horse)for(int s=-1;s<=1;s+=2)
                Oval(id+2,Dark,ankle+P(s*r*.45f,-.45f,2.66f),r*.41f,1.48f,1.82f);
        }
    }

    void Plumage()
    {
        bool goose=kind==Species.Goose,duck=kind==Species.Duck,crow=kind==Species.Crow;
        bool rooster=kind==Species.Cock,water=goose || duck;
        float y=goose?19:duck?14:17;
        var center=P(0,y,0);
        var neck=P(0,y+3,8);
        var head=P(0,y+(goose?22:crow?5:water?10:14),crow?15:water?14:10);
        var tail=P(0,y+3,-11);
        Core(center,neck,head,tail);
        float length=young?11:15;
        Oval(Body,Coat,center,9,young?10:8,length);
        Oval(Body,Coat,center+P(0,-2.3f,4),7.8f,young?8:7,length*.74f);
        int hood=duck?Green:rooster?Gold:Coat;
        Stroke(Neck,hood,neck,head,rooster?7:5,goose?3.2f:4);
        if(duck) Oval(Neck,White,neck+P(0,3,2),5.5f,1.4f,5.5f);
        Oval(Head,hood,head,young?8:6,young?8:6,young?8:6);
        if(rooster || kind==Species.Hen)
        {
            for(int i=-1;i<=1;i++)Oval(Head,Red,head+P(0,6,i*3),1.7f,rooster?4.6f:2.6f,2.1f);
            Oval(Head,Red,head+P(0,-4,4),2,rooster?4:2,2);
        }
        if(water)Oval(Head,Gold,head+P(0,-2,8),3.7f,1.8f,5);
        else Stroke(Head,crow?Nose:Gold,head+P(0,-1,4),head+P(0,-2,crow?14:young?12:10),3.2f,1);
        Anatomy(center,head,length,9,8);
        for(int j=-3;j<=3;j++)
        {
            int color=rooster?j%2==0?Green:Dark:crow?Nose:Shade;
            var end=tail+P(j*2.2f,rooster?14-Mathf.Abs(j):water || crow?0:6,crow?-15:rooster?-12:-6);
            Stroke(Tail,color,tail+P(j,0,0),end,2.5f,1.4f);
            if(rooster)Stroke(Tail,color,end,end+P(0,-4,-7),1.5f,1);
        }
        for(int i=0;i<2;i++)
        {
            int s=i==0?-1:1;
            var eye=head+P(s*(young?5.8f:4.6f),1,young?5.2f:3.6f);
            Oval(Head,crow?Slate:Amber,eye,1.9f,2,2);
            Oval(Head,Eye,eye+P(s*.6f,0,.5f),1.5f,1.6f,1.5f);
            Oval(Head,White,eye+P(s*1.1f,.8f,1.4f),.68f,.68f,.68f);
            Leg(i,P(4*s,y-1,0),P(4*s,y*.46f,-3),P(4*s,1.7f,0),1.65f);
        }
        for(int i=0;i<2;i++)
        {
            int s=i==0?-1:1,id=11+i*3,pair=25-id;
            var shoulder=P(s*6,y+3,5);
            var wrist=P(s*(crow?26:9),y+2,crow?3:-5);
            Joint(id,i==0?"Левое крыло":"Правое крыло",Body,shoulder,pair);
            Joint(id+1,"Маховые перья",id,wrist,pair+1);
            if(crow)
            {
                Oval(id,Coat,P(s*16,y+2,1),13,2.8f,9);
                for(int j=0;j<7;j++)
                {
                    var p=wrist+P(0,0,4-j*2.15f);
                    Stroke(id+1,j%2==0?Nose:Coat,p,p+P(s*(24-j*1.7f),-1,-3-j),2.3f,1.1f);
                }
            }
            else
            {
                Oval(id,rooster?Brown:Shade,P(s*8,y+1,0),3.5f,6,10);
                for(int j=0;j<4;j++)
                {
                    var root=P(s*9.4f,y+4.4f-j*1.9f,3.8f-j*.65f);
                    Stroke(id,j%2==0?Light:Coat,root,root+P(s*.78f,-1.85f,-9+j*.44f),1.68f,.78f);
                }
                for(int j=0;j<5;j++)
                    Stroke(id+1,duck && j<3?Green:j%2==0?Light:Coat,wrist+P(s,2-j*1.4f,2),
                        wrist+P(0,3-j,-10+j),1.7f,1.2f);
            }
        }
    }
}
