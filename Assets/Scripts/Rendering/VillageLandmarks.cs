using UnityEngine;

// Локальная система координат повторяет Common.Point и Infrastructure.
// На входе координаты клеток, границы объёмов с обеих сторон включены.
internal sealed partial class VillageHorizon
{
    void Landmarks(bool outer)=>plan.DrawLandmarks(new SiteMesh(this,outer));

    internal struct SiteMesh
    {
        readonly VillageHorizon view;
        readonly bool outer;
        Vector3 zero,u,v;
        internal bool followGround;

        internal SiteMesh(VillageHorizon view,bool outer)
        {
            this.view=view;
            this.outer=outer;
            followGround=false;
            zero=default;
            u=Vector3.right;
            v=Vector3.forward;
        }

        internal bool Begin(Vector3 center,float extent,Vector3 start,Vector3 x,Vector3 z)
        {
            Vector3 delta=center*view.unit-view.origin;
            float radius=Range+Margin+extent*view.unit;
            if(outer!=(delta.x*delta.x+delta.z*delta.z>radius*radius))return false;
            u=x;
            v=z;
            u.y=v.y=0;
            zero=start+(Vector3.right+Vector3.forward-u-v)*.5f;
            return true;
        }

        internal void Floor(int height) => zero.y=height;

        Vector3 P(float x,float z,float y)
        {
            var p=zero+u*x+v*z;
            if(followGround)p.y=view.plan.GroundAt((int)p.x,(int)p.z);
            return p+Up*y;
        }

        internal void Box(int x,int endX,int z,int endZ,int y,int top,Finish paint)
        {
            if(x>endX || z>endZ || y>top)return;
            view.Block(P(x,z,y),u*(endX-x+1),v*(endZ-z+1),top-y+1,.43f,paint);
        }

        // Для длинных стен достаточно одной плоскости. Не закрываем
        // проёмы входов и просветы между колоннами непрозрачной коробкой.
        internal void Panel(int x,int z,int endX,int endZ,int y,int top,Finish paint)
        {
            var a=P(x,z,y);
            var b=P(endX,endZ,y);
            var h=Up*(top-y+1);
            view.Face(a,b,b+h,a+h,Vector3.Cross(b-a,Up),.43f,Wall,paint);
        }

        internal void Slope(float x,float endX,float z,float endZ,float y,float endY,Finish paint)
        {
            view.Face(P(x,z,y),P(endX,z,y),P(endX,endZ,endY),P(x,endZ,endY),Up,.56f,Roof,paint);
        }

        internal void LongRoof(int x,int endX,int z,int endZ,int y,int ridge,Finish paint,Finish wood)
        {
            float mid=(z+endZ)*.5f;
            Slope(x,endX,z,mid,y,ridge,paint);
            Slope(x,endX,mid,endZ,ridge,y,paint);
            for(int i=x;i<=endX;i+=endX-x)
            {
                var top=P(i,mid,ridge);
                view.Face(P(i,z,y),P(i,endZ,y),top,top,u,.3f,Wall,wood);
            }
        }

        internal void Gable(int x,int endX,int z,int endZ,int y,int ridge,Finish paint,Finish wood)
        {
            float mid=(x+endX)*.5f;
            var a=P(mid,z,ridge);
            var b=P(mid,endZ,ridge);
            for(int i=x;i<=endX;i+=endX-x)
                view.Face(P(i,z,y),P(i,endZ,y),b,a,Up,.46f,Roof,paint);
            view.Face(P(x,z,y),P(endX,z,y),a,a,-v,.35f,Wall,wood);
            view.Face(P(x,endZ,y),P(endX,endZ,y),b,b,v,.35f,Wall,wood);
        }

        // Восемь граней на пояс купола. Радиус и высоты те же, что у колонок.
        static readonly Vector2[] circle={
            new(1,0),new(.707f,.707f),new(0,1),new(-.707f,.707f),
            new(-1,0),new(-.707f,-.707f),new(0,-1),new(.707f,-.707f)
        };
        internal void Ring(int x,int z,int y,int top,int bottomRadius,int topRadius,Finish paint)
        {
            var a=P(x+.5f,z+.5f,y);
            var b=P(x+.5f,z+.5f,top);
            Vector3 last=u;
            for(int i=1;i<=circle.Length;i++)
            {
                var dir=circle[i%circle.Length];
                var next=u*dir.x+v*dir.y;
                view.Face(a+last*bottomRadius,a+next*bottomRadius,b+next*topRadius,b+last*topRadius,
                    last+next,.54f+.14f*dir.y,Roof,paint);
                last=next;
            }
        }

        internal void Spire(int x,int z,float radius,int y,int top,Finish paint)
        {
            var peak=P(x+.5f,z+.5f,top+1);
            var a=P(x+.5f-radius,z+.5f-radius,y);
            var b=a+u*(2*radius);
            var c=b+v*(2*radius);
            var d=a+v*(2*radius);
            view.Face(a,b,peak,peak,Up,.42f,Roof,paint);
            view.Face(b,c,peak,peak,Up,.55f,Roof,paint);
            view.Face(c,d,peak,peak,Up,.63f,Roof,paint);
            view.Face(d,a,peak,peak,Up,.5f,Roof,paint);
        }
    }
}

internal sealed partial class VillagePlan
{
    internal void DrawLandmarks(VillageHorizon.SiteMesh m)
    {
        foreach(var p in commons)
        {
            int side=p.kind==CommonKind.Shop ? p.Right : p.kind==CommonKind.Playground ? p.wearSide : 1;
            var start=p.Point(0,0);
            var center=p.Center;
            if(!m.Begin(center,160,start,p.Point(side,0)-start,p.Point(0,1)-start))continue;
            m.Floor(center.y);
            if(p.kind==CommonKind.Shop)ShopMesh(m,p);
            else if(p.kind==CommonKind.Church)ChurchMesh(m,p);
            else PlaygroundMesh(m,p);
        }

        var farm=new Vector3(FarmX,GroundAt(FarmX+54,FarmZ+60),FarmZ);
        if(m.Begin(farm+new Vector3(138,0,280),320,farm,Vector3.right,Vector3.forward))
        {
            // Остановка открыта со стороны проезда.
            m.Box(44,64,47,72,24,24,Finish.Zinc);
            m.Box(44,44,50,69,25,27,Finish.Blue);
            m.Panel(65,47,65,73,3,20,Finish.Zinc);
            for(int z=47;z<=72;z+=25)
            {
                m.Panel(53,z,65,z,3,20,Finish.Zinc);
                for(int x=44;x<=64;x+=10)m.Box(x,x,z,z,1,23,Finish.Pine);
            }
            m.Box(60,63,48,71,5,5,Finish.Oak);
            if(lines.enabled)
            {
                m.Floor(StationCenter.y);
                m.Box(69,87,88,112,2,23,Finish.Lime);
                m.Box(68,88,87,113,24,24,Finish.Slate);
                m.Box(67,89,86,114,1,1,Finish.Paver);
                m.Box(68,68,92,108,2,20,Finish.Pine);
            }
            for(int i=0;i<3;i++)
            {
                m.Floor(GroundAt(FarmX+173,FarmZ+157+150*i));
                BarnMesh(m,i);
            }
        }

        var bridge=new Vector3(MainX(bridgeZ),HighwayY,bridgeZ);
        int w=BridgeHalfWidth,l=BridgeHalfLength;
        if(m.Begin(bridge,w+l,bridge,Vector3.right,Vector3.forward))
        {
            m.Box(-w,w,-l,l,-1,0,Finish.Paver);
            for(int s=-1;s<=1;s+=2)
            {
                int x=w*s;
                m.Box(x,x,-l,l,4,4,Finish.Teal);
                m.Box(x,x,-l,l,6,6,Finish.Cream);
                m.Box(x-(s>0?playerWidth+1:0),x+(s<0?playerWidth+1:0),-l,l,1,1,Finish.PaverLight);
                for(int z=-l/8*8;z<=l;z+=8)m.Box(x,x,z,z,2,5,Finish.Teal);
                int support=s*(RiverHalfWidth*2/3);
                m.Box(-w,w,support-2,support+2,-2,-2,Finish.PaverDark);
                const int foot=WaterLine-HighwayY-MaxRiverDepth;
                for(int j=-1;j<=1;j+=2)
                    m.Box(j*(w-4)-1,j*(w-4)+1,support-2,support+2,foot,-3,Finish.Ridge);
                m.Box(-1,1,support-2,support+2,foot,-3,Finish.Ridge);
            }
        }
        var pier=new Vector3(pierX,WaterLine,pierZ);
        if(m.Begin(pier,PierReach+10,pier,Vector3.right,Vector3.forward*riverSide))
        {
            m.Box(-8,8,-8,PierReach,2,2,Finish.Oak);
            for(int x=-6;x<=6;x+=12)
            for(int z=-8;z<=PierReach;z+=9)m.Box(x,x,z,z,-6,1,Finish.Umber);
        }
    }

    static void BarnMesh(VillageHorizon.SiteMesh m,int building)
    {
        int z=98+building*150,end=building==2 ? 150 : 242;
        var paint=building==0 ? Finish.Lime : Finish.Brick;
        var roof=building==1 ? Finish.Oxide : Finish.Slate;
        int ridge=34+59/(building==0 ? 6 : 4);
        m.Panel(104,z,104,z+44,1,30,paint);
        m.Panel(104,z+75,104,z+119,1,30,paint);
        m.Panel(104,z+44,104,z+75,24,30,paint);
        m.Panel(243,z,243,z+119,1,building==2 ? 6 : 30,paint);
        // На полуразобранной ферме второй фронтон стоит у обрыва крыши.
        m.Panel(104,z,104,z+119,31,33,Finish.Umber);
        m.Panel(end+1,z,end+1,z+119,31,33,Finish.Umber);
        for(int edge=z;edge<=z+119;edge+=119)
        {
            int low=building==0 ? 12 : 21;
            m.Panel(104,edge,end+1,edge,1,low-1,paint);
            m.Panel(104,edge,end+1,edge,27,30,paint);
            for(int x=104;x<end;x+=23)
            {
                m.Panel(x,edge,x+4,edge,low,26,paint);
                m.Panel(x+19,edge,x+23,edge,low,26,paint);
                m.Panel(x+11,edge,x+12,edge,low,26,Finish.Umber);
                if(building==0)m.Panel(x+4,edge,x+19,edge,20,20,Finish.Umber);
            }
            m.Panel(end,edge,end+1,edge,low,26,Finish.Umber);
            if(building==2)m.Panel(151,edge,243,edge,1,6,paint);
        }
        m.LongRoof(104,end+1,z,z+119,34,ridge,roof,Finish.Umber);
        // Первая ось попадает в открытый въезд. Над ним уже есть перемычка.
        for(int x=127;x<242;x+=23)
            m.Box(x,x,z+59,z+59,1,x>end?6:30,Finish.Umber);
    }

    static void ShopMesh(VillageHorizon.SiteMesh m,Common p)
    {
        bool kiosk=p.design==Design.Kiosk,coop=p.design==Design.Cooperative;
        int w=kiosk ? 36 : coop ? 61 : 52;
        int depth=kiosk ? 46 : coop ? 72 : 64;
        int front=p.ShopFront,back=front+depth+1;
        int canopy=kiosk ? 33 : coop ? 48 : 37;
        var boards=p.abandoned ? Finish.Ash : kiosk ? Finish.Blue : Finish.Sage;
        var paint=coop ? Finish.Brick : kiosk ? Finish.Log : boards;
        var roof=coop ? Finish.Tar : p.abandoned ? Finish.Oxide : kiosk ? Finish.Teal : Finish.Slate;
        var trim=p.abandoned ? Finish.Umber : coop ? Finish.Wine : Finish.Pine;
        int eave=coop ? 34 : kiosk ? 36 : 35;
        m.Panel(-w,back,w+1,back,1,eave,paint);
        m.Panel(-w,front,-w,back,1,eave,paint);
        m.Panel(w+1,front,w+1,back,1,eave,paint);
        m.Panel(-w,front,w+1,front,24,eave,boards);
        m.Box(1-w,w-1,front-1,front-1,24,33,trim);
        for(int s=-1;s<=1;s+=2)
        {
            int a=p.WindowStart,b=a+2*p.WindowHalf+2;
            int edge=s<0?1:0;
            void Front(int x,int last,int y,int top)=>
                m.Panel(edge+s*x,front,edge+s*last,front,y,top,paint);
            Front(8,a,1,23);
            Front(b,w+1,1,23);
            Front(a,b,1,8);
            Front(a,b,21,23);
            int mullion=s*(a+p.WindowHalf);
            if(!p.abandoned)m.Box(mullion-edge,mullion+1-edge,front,front,9,20,Finish.Cream);
            else
            {
                // Разбиваем импост в местах, где доски заменяют раму в Shop.
                // Так у пересекающихся деталей нет совпадающих лицевых граней.
                void Board(int from,int to,int y,Finish finish)
                {
                    int x=s*from,last=s*to;
                    m.Box(Mathf.Min(x,last),Mathf.Max(x,last),front,front,y,y+2,finish);
                }
                if(s==p.wearSide)
                {
                    Board(a,b-1,10,Finish.Ash);
                    Board(a,b-1,16,Finish.Umber);
                    m.Box(mullion-edge,mullion+1-edge,front,front,9,9,Finish.Cream);
                    m.Box(mullion-edge,mullion+1-edge,front,front,13,15,Finish.Cream);
                    m.Box(mullion-edge,mullion+1-edge,front,front,19,20,Finish.Cream);
                }
                else
                {
                    for(int i=a;i<b;i+=3)Board(i,Mathf.Min(i+2,b-1),9+(i-a)/3,Finish.Ash);
                    for(int i=p.WindowHalf;i<=p.WindowHalf+1;i++)
                    {
                        int x=s*(a+i),y=9+i/3;
                        m.Box(x,x,front,front,9,y-1,Finish.Cream);
                        m.Box(x,x,front,front,y+3,20,Finish.Cream);
                    }
                }
            }
            int post=s*(canopy-2);
            m.Box(post,post,front-14,front-14,1,p.abandoned && s==p.wearSide?8:21,Finish.Lime);
            if(coop)m.Box(18*s,18*s,front-14,front-14,1,21,Finish.Lime);
        }
        int lo=p.abandoned && p.wearSide<0 ? 7 : -canopy;
        int hi=p.abandoned && p.wearSide>0 ? -7 : canopy;
        m.Box(lo,hi,front-15,front-1,22,23,p.abandoned?Finish.Oxide:coop?Finish.Lime:kiosk?Finish.Blue:Finish.Wine);
        int counter=front+(kiosk?28:35);
        m.Box(5-w,w-22,counter,counter+6,1,9,p.abandoned?Finish.Ash:Finish.Teal);
        m.Box(5-w,w-22,counter,counter+6,10,10,p.abandoned?Finish.Oak:Finish.Cream);
        if(kiosk)
        {
            int ridge=36+(w+3)/2;
            m.Gable(-w-3,w+4,front-3,back+3,36,ridge,roof,boards);
        }
        else if(coop)m.Box(-w-3,w+3,front-3,back+2,35,39,Finish.Lime);
        else m.LongRoof(-w-3,w+4,front-3,back+3,36,36+(depth/2+3)/3,roof,boards);
    }

    static void ChurchMesh(VillageHorizon.SiteMesh m,Common p)
    {
        bool timber=p.design==Design.Timber,red=p.design==Design.FiveDomes,lost=p.abandoned;
        var wall=lost ? Finish.Ash : timber ? Finish.Log : red ? Finish.Brick : Finish.Lime;
        var roof=lost ? Finish.Oxide : red ? Finish.Blue : Finish.Pine;
        // Кирпичные столбы и обвязка с открытыми воротами.
        m.followGround=true;
        for(int side=-1;side<=1;side+=2)
        {
            int x=side*102;
            m.Box(15*side-2,15*side+2,0,3,1,23,Finish.Brick);
            for(int z=0;z<=208;z+=26)
            {
                if(lost && side==p.wearSide && z>=57 && z<101)continue;
                m.Box(x-1,x+1,z,z+2,1,15,Finish.Brick);
            }
            for(int i=1;i<=3;i++)
            {
                int a=side*26*i;
                m.Box(a-1,a+1,0,3,1,15,Finish.Brick);
                m.Box(a-1,a+1,205,208,1,15,Finish.Brick);
            }
            m.Panel(side*13,1,x,1,11,11,Finish.CastIron);
            m.Panel(x,1,x,207,11,11,Finish.CastIron);
        }
        m.Panel(-102,207,103,207,11,11,Finish.CastIron);
        m.followGround=false;

        // Основной зал. Стекло и дверные проёмы оставлены открытыми.
        int w=timber?36:35,front=timber?80:78,back=timber?153:149;
        int floor=timber?12:13,top=timber?26:30,eave=timber?37:39;
        int z0=timber?108:90,step=timber?16:23;
        for(int s=-1;s<=1;s+=2)
        {
            int x=s<0?-w:w+1;
            int shift=s>0?0:1;
            if(!timber)
            {
                m.Panel(shift+17*s,front,x,front,1,eave,wall);
                m.Panel(shift+21*s,back,x,back,1,eave,wall);
            }
            if(timber)
            {
                m.Panel(shift+9*s,front,shift+20*s,front,1,eave,wall);
                m.Panel(shift+20*s,front,x,96,1,eave,wall);
                m.Panel(shift+20*s,back,x,137,1,eave,wall);
            }
            int near=timber?96:front,far=timber?137:back;
            m.Panel(x,near,x,far,1,floor-1,wall);
            m.Panel(x,near,x,far,top+1,eave,wall);
            for(int z=z0;z<far;z+=step)
            {
                m.Panel(x,near,x,z-4,floor,top,wall);
                m.Panel(x,z,x,z+1,floor,top,Finish.Umber);
                m.Panel(x,z-4,x,z+5,timber?21:22,timber?21:22,Finish.Umber);
                for(int bay=-4;bay<=4;bay++)
                {
                    if(!timber && Mathf.Abs(bay)>=2)
                        m.Panel(x,z+bay,x,z+bay+1,31-bay*bay/4,30,wall);
                    if(lost && s!=p.wearSide)
                    {
                        int board=(timber?13:14)+Mathf.Abs(bay);
                        int frame=(timber?35:34)*s;
                        m.Box(frame,frame,z+bay,z+bay,board,board+2,Finish.Ash);
                    }
                }
                near=z+5;
            }
            m.Panel(x,near,x,far,floor,top,wall);
        }
        m.Panel(-20,back,21,back,1,eave,wall);
        if(timber)
        {
            int bell=-76*p.wearSide;
            m.Floor(p.Point(bell,96).y);
            m.Box(bell-16,bell+16,80,112,36,37,Finish.Ash);
            m.Spire(bell,96,16.5f,38,55,Finish.Ridge);
            for(int x=bell-11;x<=bell+11;x+=22)
            for(int z=85;z<=107;z+=22)m.Box(x-1,x+1,z-1,z+1,1,36,Finish.Log);
            m.Floor(p.Center.y);
            m.Panel(-18,47,-8,47,1,25,wall);
            m.Panel(9,47,19,47,1,25,wall);
            m.Panel(-8,47,9,47,22,25,wall);
            m.Panel(-18,47,-18,80,1,25,wall);
            m.Panel(19,47,19,80,1,25,wall);
            m.Panel(-9,80,10,80,22,36,wall);
            m.Panel(-17,145,18,145,1,18,Finish.Walnut);
            m.Gable(-21,22,44,80,27,38,roof,wall);
            m.Spire(0,116,40.5f,38,58,roof);
            m.Box(-16,16,100,132,49,59,wall);
            m.Spire(0,116,18.5f,60,98,lost?Finish.Ridge:Finish.Teal);
            m.Box(-3,3,113,119,94,99,Finish.Brass);
            CrossMesh(m,0,116,100);
            return;
        }
        m.Box(-21,21,149,161,1,29,wall);
        m.Box(-12,12,162,168,1,29,wall);
        m.Box(-21,21,149,161,30,32,roof);
        m.Box(-12,12,162,168,30,32,roof);
        m.Box(-38,38,74,152,39,41,Finish.Cream);
        m.Spire(0,113,38.5f,42,61,roof);
        m.Box(-10,10,103,123,54,66,Finish.Lime);
        DomeMesh(m,0,113,67,1,roof);
        CrossMesh(m,0,113,91);
        if(red)
        {
            for(int x=-24;x<=24;x+=48)
            for(int z=89;z<=137;z+=48)
            {
                m.Box(x-4,x+4,z-4,z+4,49,60,Finish.Cream);
                DomeMesh(m,x,z,61,2,lost?Finish.Ridge:Finish.Brass);
                m.Box(x,x,z,z,73,80,Finish.Brass);
                m.Box(x-2,x+2,z,z,77,77,Finish.Brass);
            }
        }
        // Звонница открыта над входом.
        for(int s=-1;s<=1;s+=2)
        {
            int x=s<0?-19:20;
            m.Panel(s<0?-8:9,46,x,46,1,23,wall);
            for(int i=4;i<=8;i++)
                m.Panel(s*i,46,s*i+1,46,24-i*i/12,23,Finish.Lime);
            m.Panel(x,46,x,80,1,37,wall);
            m.Panel(x,46,x,80,50,53,wall);
            int post=s*17;
            m.Box(post-2,post+2,46,50,38,49,wall);
            m.Box(post-2,post+2,74,78,38,49,wall);
        }
        m.Panel(-19,46,20,46,24,37,wall);
        m.Panel(-19,46,20,46,50,53,wall);
        m.Panel(-23,143,24,143,1,19,Finish.Walnut);
        m.Box(-22,22,43,81,53,55,Finish.Cream);
        m.Spire(0,62,22.5f,56,78,roof);
        if(!lost)
        {
            m.Box(-3,3,59,65,41,47,Finish.Brass);
            m.Box(0,0,62,62,48,53,Finish.CastIron);
            CrossMesh(m,0,62,79);
        }
    }

    static void CrossMesh(VillageHorizon.SiteMesh m,int x,int z,int y)
    {
        m.Box(x,x,z,z,y,y+13,Finish.Brass);
        m.Box(x-4,x+4,z,z,y+8,y+8,Finish.Brass);
        m.Box(x-2,x+2,z,z,y+11,y+11,Finish.Brass);
    }

    static void DomeMesh(VillageHorizon.SiteMesh m,int x,int z,int y,int scale,Finish paint)
    {
        // Профиль главы из Church. Уменьшенные главы повторяют каждый второй срез.
        for(int i=0;i<dome.Length;i+=4)
        {
            int a=dome[i]/scale,b=i+4==dome.Length?0:dome[i+4]/scale;
            m.Ring(x,z,y+i/scale,y+(i+4)/scale,a,b,paint);
        }
    }

    static void PlaygroundMesh(VillageHorizon.SiteMesh m,Common p)
    {
        bool lost=p.abandoned;
        var rail=lost?Finish.Oxide:Finish.Blue;
        m.followGround=true;
        for(int s=-1;s<=1;s+=2)
        {
            int side=68*s;
            m.Panel(side,lost && s<0 ? 40 : 1,side,117,4,4,Finish.Ash);
            m.Panel(13*s,1,lost && s>0?28:side,1,4,4,Finish.Ash);
            m.Panel(lost?18*s:0,117,side,117,4,4,Finish.Ash);
        }
        m.followGround=false;
        if(p.design==Design.Court)
        {
            m.Floor(p.Point(0,60).y);
            m.Slope(-52,53,25,96,1.05f,1.05f,Finish.Dust);
            for(int x=-51;x<=51;x+=102)
            {
                bool broken=lost && x>0;
                m.Box(x,x,45,45,1,broken?4:20,rail);
                m.Box(x,x,75,75,1,20,rail);
                if(!broken)m.Box(x,x,45,75,20,20,rail);
            }
            return;
        }
        m.Floor(p.Point(-35*p.wearSide,27).y);
        m.Box(-50,-20,12,42,1,1,Finish.Ochre);
        for(int x=-50;x<=-20;x+=30)m.Box(x,x,12,42,2,3,rail);
        for(int z=12;z<=42;z+=30)m.Box(-49,-21,z,z,2,3,rail);
        if(p.design==Design.Fort)
        {
            m.Floor(p.Point(0,78).y);
            for(int tower=-35;tower<=35;tower+=70)
            {
                bool roof=!lost || tower<0;
                for(int x=tower-11;x<=tower+11;x+=22)
                for(int z=67;z<=89;z+=22)m.Box(x,x,z,z,1,roof?36:19,Finish.Log);
                m.Box(tower-13,tower+13,65,91,13,14,Finish.Boards);
                if(roof)m.Spire(tower,78,16.5f,34,43,tower<0?Finish.Blue:Finish.Wine);
                m.Box(tower-13,tower+13,66,66,23,23,Finish.Wine);
                m.Box(tower-13,tower+13,90,90,23,23,Finish.Wine);
            }
            m.Box(-21,lost?-9:21,72,84,13,14,Finish.Oak);
            if(lost)m.Box(9,21,72,84,13,14,Finish.Ash);
            return;
        }
        m.Floor(p.Point(-34*p.wearSide,80).y);
        m.Box(-59,-9,79,81,24,25,Finish.Oxide);
        for(int x=-58;x<=-10;x+=48)
        {
            m.Slope(x,x+1,68,80,1,25,rail);
            m.Slope(x,x+1,80,92,25,1,rail);
        }
        for(int s=-1;s<=1;s+=2)
        {
            int a=-34+s*18,b=-34+s*5;
            m.Box(a,a,80,80,lost?13:6,24,Finish.CastIron);
            if(lost)continue;
            m.Box(b,b,80,80,6,24,Finish.CastIron);
            m.Box(Mathf.Min(a,b),Mathf.Max(a,b),77,83,6,6,Finish.Oak);
        }
        m.Floor(p.Point(35*p.wearSide,74).y);
        m.Slope(27,44,49,86,1,20,lost?Finish.Oxide:Finish.Zinc);
        m.Box(27,43,86,90,19,19,rail);
        for(int x=27;x<=43;x+=16)m.Box(x,x,90,90,1,28,Finish.Wine);
        m.Floor(p.Point(35*p.wearSide,25).y);
        for(int z=19;z<=32;z+=13)
        {
            for(int x=17;x<=54;x+=37)m.Box(x,x,z,z,1,20,Finish.Oxide);
            m.Box(17,54,z,z,20,20,rail);
        }
    }
}
