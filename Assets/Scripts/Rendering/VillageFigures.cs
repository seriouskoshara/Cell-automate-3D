using System.Collections.Generic;
using UnityEngine;
using Creature=VillagePopulation.Creature;
using Joint=ResidentLimbs.Joint;

internal sealed partial class VillagePopulation
{
    internal float TimeSinceFall(Creature c)=>(float)(dangerTime-c.fellAt);
}

// Пока строится оболочка, рисуем те же объёмы, что используются для попадания.
// Поза и видимость читаются из текущего населения каждый кадр.
internal sealed partial class VillageHorizon
{
    readonly Figures figures=new();
    float nearDepth;
    Vector3 forward;
    internal bool Ready=>mesh && plan!=null;

    internal Mesh People(Camera camera,VillagePopulation population,VillageSkins skins=null)
    {
        skins?.Begin(population);
        if(population==null)return null;
        if(obstacles.Count*Group<indices.Count)IndexGeometry(192);
        var pose=camera.transform;
        var eye=pose.position;
        forward=pose.forward;
        nearDepth=camera.farClipPlane;
        var right=pose.right;
        var up=pose.up;
        float tanY=Mathf.Tan(camera.fieldOfView*Mathf.Deg2Rad*.5f),tanX=tanY*camera.aspect;
        figures.Begin();
        foreach(var c in population.all)
        {
            var d=c.position-eye;
            float depth=Vector3.Dot(d,forward);
            // Дальность патрона ограничивает Target, но не видимость.
            if(depth<nearDepth-6 ||
               Mathf.Abs(Vector3.Dot(d,right))>depth*tanX+6 ||
               Mathf.Abs(Vector3.Dot(d,up))>depth*tanY+8 || !Visible(c))continue;
            if(c.Alive && skins!=null)
            {
                if(c.body!=null && depth<nearDepth-2*c.body.height)continue;
                if(skins.Add(c,depth,unit))
                {
                    if(c.rifle!=null && !c.body?.Actor)figures.Rifle(c,unit);
                    continue;
                }
            }
            figures.Draw(c,unit,c.life.Dead ? population.TimeSinceFall(c) : -1);
        }
        skins?.End();
        return figures.End();
    }

    static bool Visible(Creature c)=>c.returnCycle==0 && c.life.conceal<=0 &&
        (c.Alive || c.life.Dead && c.fallen!=null && !c.retired && !c.excluded);

    // Луч и длина в мировых единицах. Активные тела обрабатывает обычный
    // ActorSweep. Здесь они нужны лишь для наведения за дальней плоскостью.
    internal Creature Target(VillagePopulation population,Ray ray,ref float distance,bool aiming)
    {
        Creature best=null;
        float min=0;
        if(aiming)
        {
            float dot=Vector3.Dot(ray.direction,forward);
            if(dot<=0)return null;
            min=(nearDepth-.06f)/dot;
        }
        Vector3 end=ray.GetPoint(distance);
        var lower=Vector3.Min(ray.origin,end);
        var upper=Vector3.Max(ray.origin,end);
        foreach(var c in population.all)
        {
            if(!aiming && c.body!=null)continue;
            var at=c.position;
            if(at.y>upper.y || at.x<lower.x-5 || at.x>upper.x+5 ||
               at.z<lower.z-5 || at.z>upper.z+5 || !c.Alive || c.returnCycle!=0 ||
               aiming && (c.life.conceal>0 || (at-ray.origin).sqrMagnitude>Range*Range))continue;
            float high=c.height*unit,wide=Mathf.Max(high,c.diameter*unit);
            if(at.y+high<lower.y)continue;
            var box=new Bounds(at+Vector3.up*(high*.5f),new Vector3(2*wide,high,2*wide));
            if(!box.IntersectRay(ray,out float t) || t>distance)continue;
            if(figures.Intersect(c,unit,ray,min,ref distance))best=c;
        }
        return best;
    }

    sealed class Figures
    {
        static readonly int[] Faces={0,1,3,2,4,6,7,5,0,4,5,1,2,3,7,6,0,2,6,4,1,5,7,3};
        Vector3[] corners=System.Array.Empty<Vector3>();
        Vector4[] tint=System.Array.Empty<Vector4>();
        int count;
        readonly List<int> faces=new();
        Mesh mesh;
        Vector3 feet,across,front,up;
        float width,height,length;
        bool testing;
        Ray cast;
        float limit,minimum;

        internal void Begin()=>count=0;
        internal Mesh End()
        {
            if(count==0)return null;
            if(!mesh)
            {
                mesh=new Mesh {name="Village figures",hideFlags=HideFlags.HideAndDontSave};
                mesh.MarkDynamic();
            }
            bool resized=mesh.vertexCount!=count;
            if(resized)mesh.Clear();
            if(count>65535 && mesh.indexFormat!=UnityEngine.Rendering.IndexFormat.UInt32)
                mesh.indexFormat=UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(corners,0,count);
            mesh.SetUVs(0,tint,0,count);
            if(resized)mesh.SetIndices(faces,0,count*3,MeshTopology.Quads,0);
            else mesh.RecalculateBounds();
            return mesh;
        }

        internal void Dispose()
        {
            if(mesh)Object.Destroy(mesh);
            mesh=null;
        }

        internal void Draw(Creature c,float unit,float fall)
        {
            testing=false;
            Prepare(c,unit);
            if(fall>=0)
            {
                // За пределом физики не запускаем второй решатель падения.
                // Наклоняем силуэт по ходу удара и оставляем его на грунте.
                float t=Mathf.Clamp01(fall/.62f);
                var axis=Vector3.Cross(up,c.life.Last.WoundAxis);
                var rotation=Quaternion.AngleAxis(90*t*t,axis.sqrMagnitude>.001f?axis:across);
                up=rotation*up;front=rotation*front;across=rotation*across;
                feet.y+=.078f*height*t;
            }
            Parts(c);
        }

        internal bool Intersect(Creature c,float unit,Ray ray,float min,ref float distance)
        {
            testing=true;
            Prepare(c,unit);
            Vector3 Local(Vector3 d)=>new(Vector3.Dot(d,across),d.y,Vector3.Dot(d,front));
            cast=new Ray(Local(ray.origin-feet),Local(ray.direction));
            limit=distance;
            minimum=min;
            Parts(c);
            if(limit>=distance)return false;
            distance=limit;
            return true;
        }

        void Prepare(Creature c,float unit)
        {
            feet=c.position;
            up=Vector3.up;
            front=c.facing;
            front.y=0;
            front=front.sqrMagnitude>.0001f ? front.normalized :
                Quaternion.Euler(0,c.id*71%360,0)*Vector3.forward;
            across=new Vector3(front.z,0,-front.x);
            height=c.height*unit;
            width=c.diameter*unit;
            length=c.Person ? height : AnimalModel.BodyLength(c.profile)*unit*c.sizeFactor;
        }

        // x, y, z в долях ширины, высоты и длины данной особи.
        void Block(float x,float y,float z,float w,float h,float l,int color,bool solid=true)
        {
            if(testing)
            {
                if(!solid)return;
                var b=new Bounds(new Vector3(x*width,y*height,z*length),new Vector3(w*width,h*height,l*length));
                if(b.IntersectRay(cast,out float t) && t>=minimum && t<limit)limit=t;
                return;
            }
            var p=feet+across*((x-w*.5f)*width)+up*((y-h*.5f)*height)+front*((z-l*.5f)*length);
            var dx=across*(w*width);
            var dy=up*(h*height);
            var dz=front*(l*length);
            // По восемь вершин на блок. Сохраняем порядок сложения для обеих
            // граней, каждый раз передаём только заполненную часть массивов.
            int i=count;
            count+=8;
            if(count>corners.Length)
            {
                int size=Mathf.Max(256,2*corners.Length);
                System.Array.Resize(ref corners,size);
                System.Array.Resize(ref tint,size);
            }
            var x1=p+dx;
            var z1=p+dz;
            var xz=z1+dx;
            corners[i]=p; corners[i+1]=x1; corners[i+2]=p+dy; corners[i+3]=x1+dy;
            corners[i+4]=z1; corners[i+5]=xz; corners[i+6]=z1+dy; corners[i+7]=xz+dy;
            var tone=new Vector4(.48f,0,11,color);
            for(int j=i;j<count;j++)tint[j]=tone;
            if(faces.Count==i*3)
                foreach(int k in Faces)faces.Add(i+k);
        }

        // Средние оттенки слоёв 15, 22 и 35 ResidentKit. Загрузка
        // полной сетки жителя при первом взгляде на улицу не требуется.
        static readonly int[] Hair={0x513e2e,0x926f49,0x776c5b,0x7f7666};
        static readonly int[] Coat={0x505d6b,0x63785c,0x904c42,0x5d5c6e,0xbda785};
        static readonly int[] Pants={0x3a4351,0x64564c,0x3a3b3a,0x4c573e};

        void Parts(Creature c)
        {
            if(!c.Person){Animal(c.kind);return;}
            var look=c.resident?.look ?? default;
            int coat=Coat[(int)look.upper],legs=Pants[(int)look.lower];
            const int skin=0xd3936d,boots=0x302f2c;
            bool armed=c.rifle!=null;
            float build=.53f+look.shoulders*.007f+look.fat*.0014f;
            float depth=.147f+look.fat*.0009f;
            bool Has(Joint left,int index=0)=>(c.missing & (1<<((int)left+index)))==0;
            Block(0,.68f,0,build,.18f,depth,coat);
            Block(0,.533f,0,build*.91f,.14f,depth*.96f,coat);
            Block(0,.443f,0,.495f,.081f,.145f,legs);
            if(Has(Joint.Head))
            {
                Block(0,.794f,.009f,.203f,.072f,.096f,skin);
                Block(0,.862f,.024f,.301f,.084f,.123f,skin);
                Block(0,.924f,.013f,.354f,.081f,.155f,skin);
                Block(0,.969f,.008f,.342f,.062f,.151f,look.hat==ResidentLook.Hat.Нет ? Hair[(int)look.tone] : 0x5c4d40);
                if(look.hat==ResidentLook.Hat.Кепка)Block(0,.954f,.094f,.36f,.019f,.09f,0x483c32,false);
            }
            if(look.bottom==ResidentLook.Bottom.Юбка)Block(0,.34f,0,.56f,.2f,.173f,legs);
            float step=c.drive.sqrMagnitude>.01f || c.path.Count>0 ?
                .086f*Mathf.Sin(3.7f*(feet.x+feet.z)+c.id) : .03f;
            for(int s=-1;s<=1;s+=2)
            {
                int j=s<0?0:1;
                float side=s*(build*.5f+.061f);
                float stride=s*step;
                if(Has(Joint.LeftHip,j))Block(s*.132f,.332f,stride*.46f,.213f,.19f,.113f,legs);
                if(Has(Joint.LeftKnee,j))Block(s*.146f,.158f,stride,.183f,.192f,.097f,legs);
                if(Has(Joint.LeftAnkle,j))Block(s*.15f,.04f,stride+.024f,.202f,.08f,.147f,boots);
                if(Has(Joint.LeftShoulder,j))Block(side,.646f,0,.154f,.193f,.096f,coat);
                if(Has(Joint.LeftElbow,j))
                    Block(side,armed?.568f:.47f,armed?.09f:.02f-stride*.46f,.14f,armed?.083f:.2f,armed?.21f:.086f,
                        look.top==ResidentLook.Top.Футболка?skin:coat);
                if(Has(Joint.LeftWrist,j))
                    Block(armed?s*.18f:side,armed?.577f:.347f,armed?.164f:.028f-stride*.57f,armed?.30f:.136f,.08f,.074f,skin);
            }
            if(armed)Rifle();
        }

        internal void Rifle(Creature c,float unit)
        {
            testing=false;
            Prepare(c,unit);
            Rifle();
        }

        void Rifle()
        {
            Block(.084f,.622f,.182f,.13f,.069f,.261f,0x5c402c,false);
            Block(.084f,.649f,.364f,.091f,.035f,.258f,0x31343b,false);
        }

        void Animal(Species kind)
        {
            int coat=AnimalModel.CoatColor(kind);
            bool bird=AnimalModel.Bird(kind);
            bool longNeck=kind is Species.Horse or Species.Goose;
            Block(0,.505f,-.09f,.91f,.42f,.73f,coat);
            Block(0,longNeck?.717f:.694f,.246f,.5f,.39f,.20f,coat);
            Block(0,.836f,.351f,.61f,.328f,.28f,coat);
            if(!bird)Block(0,.77f,.471f,.48f,.16f,.128f,0x473632);
            for(int s=-1;s<=1;s+=2)
            {
                Block(s*.291f,.18f,bird?0:.19f,.202f,.36f,.123f,coat);
                if(!bird)Block(s*.291f,.18f,-.328f,.222f,.36f,.133f,coat);
            }
        }
    }
}
