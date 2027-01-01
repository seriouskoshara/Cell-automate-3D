using UnityEngine;
using static GunPaint;
using Graph=VillagePopulation.ResidentGraph;

internal sealed partial class VillagePopulation
{
    internal sealed partial class Inspector
    {
        static readonly Color playerColor=new Color32(95,235,255,255);
        readonly XenoCanvas networkCanvas=new();
        RenderTexture layer;
        float skew=.23f;
        (Graph.Node focus,Graph.Node hover,Vector2 center,Vector2 size,float zoom,float tilt,
            bool village,bool kin,bool social) drawn;

        void ReleaseNetwork()
        {
            networkCanvas.Dispose();
            ResidentModel.Free(layer);
            layer=null;
        }

        static void TargetBrackets(Rect r,Color color)
        {
            float arm=Mathf.Min(12,r.height*.34f);
            for(int i=0;i<4;i++)
            {
                bool left=(i&1)==0,top=(i&2)==0;
                Box(left?r.x:r.xMax-arm,top?r.y:r.yMax-2,arm,2,color);
                Box(left?r.x:r.xMax-2,top?r.y:r.yMax-arm,2,arm,color);
            }
        }

        // Косоугольная проекция. Центр, масштаб и выбор мышью используют одну
        // плоскость. Высота стойки задаёт поколение, надписи остаются прямыми.
        Vector2 FloorPoint(Vector2 at)
        {
            var d=at-treeCenter;
            return treeSize*.5f+new Vector2(d.x+skew*d.y,d.y)*treeZoom;
        }

        Vector2 FlatDelta(Vector2 delta)=>new Vector2(delta.x-skew*delta.y,delta.y);
        float Lift(Graph.Node n)=>whole?22+Mathf.Min(n.generation,3)*12:n==tree.focus?32:17;
        Vector2 Point(Graph.Node n)=>FloorPoint(n.at)-Vector2.up*(Lift(n)*treeZoom);
        bool Spatial=>!whole && tree.NearHome;

        Rect NodeArea(Graph.Node n)
        {
            var size=new Vector2(Graph.CardWidth,Graph.CardHeight)*treeZoom;
            if(treeZoom<.44f)
            {
                float extent=Mathf.Clamp(treeZoom*78,7,23);
                size=new Vector2(extent*1.5f,extent*1.26f);
            }
            return new Rect(Point(n)-size*.5f,size);
        }

        void Beam(Vector2 a,Vector2 b,Color tint,float weight,bool glow=false)=>
            networkCanvas.Line(a.x,a.y,b.x,b.y,weight,tint.linear,glow);

        void Floor()
        {
            var pivot=FloorPoint(Vector2.zero);
            float step=112*treeZoom;
            while(step<32)step*=2;
            while(step>82)step*=.5f;
            float w=treeSize.x,h=treeSize.y;
            for(float y=pivot.y%step;y<h;y+=step)
                Beam(new Vector2(0,y),new Vector2(w,y),XenoMenu.Alpha(Ice,.035f),1);
            for(float x=(pivot.x-skew*pivot.y)%step-h;x<w+h;x+=step)
                Beam(new Vector2(x,0),new Vector2(x+skew*h,h),XenoMenu.Alpha(Ice,.035f),1);
            foreach(var r in tree.families)
            {
                var a=FloorPoint(r.min);
                var b=a+Vector2.right*(r.width*treeZoom);
                var c=FloorPoint(r.max);
                var d=c-Vector2.right*(r.width*treeZoom);
                if(c.y<0 || a.y>h || Mathf.Max(b.x,c.x)<0 || Mathf.Min(a.x,d.x)>w)continue;
                Color tint=r.Contains(tree.player.at)?playerColor:r.Contains(tree.focus.at)?Gold:Ice;
                networkCanvas.Quad(a,b,c,d,XenoMenu.Alpha(tint,tint==Ice?.055f:.14f).linear);
                Beam(d,c,XenoMenu.Alpha(tint,.26f),1.25f);
                Beam(a,d,XenoMenu.Alpha(tint,.17f),1);
            }
            if(!whole)
            {
                var center=FloorPoint(tree.focus.at);
                for(int i=0;i<72;i++)
                {
                    if(i%6==0)continue;
                    Vector2 Orbit(int j)
                    {
                        float angle=j*Mathf.PI/36;
                        return center+FlatDelta(new Vector2(Mathf.Cos(angle)*202,Mathf.Sin(angle)*106))*treeZoom;
                    }
                    Beam(Orbit(i),Orbit(i+1),XenoMenu.Alpha(Ice,.32f),1.2f);
                }
            }
        }

        // Локальные связи идут над сеткой, с тонкой тенью на плоскости.
        // В общем виде социальные дуги раскрываются только по выбору и наведению.
        void Arc(Graph.Node from,Graph.Node to,Color color,bool active,bool spouse=false)
        {
            Vector2 a=Point(from),b=Point(to);
            float lift=Mathf.Min(active?88:20,(b-a).magnitude*.19f);
            if(Mathf.Max(a.x,b.x)<0 || Mathf.Min(a.x,b.x)>treeSize.x ||
                Mathf.Max(a.y,b.y)<0 || Mathf.Min(a.y,b.y)-lift>treeSize.y)return;
            int steps=active?16:4;
            Vector2 prev=a;
            for(int i=1;i<=steps;i++)
            {
                float t=(float)i/steps;
                var next=Vector2.Lerp(a,b,t)-Vector2.up*(4*lift*t*(1-t));
                if(active)
                {
                    Beam(prev,next,XenoMenu.Alpha(color,.14f),4,true);
                    if(spouse)Beam(prev+Vector2.up*4,next+Vector2.up*4,color,1.3f);
                }
                Beam(prev,next,XenoMenu.Alpha(color,active?.91f:.32f),active?1.8f:1);
                prev=next;
            }
        }

        void Links(Graph.Node source)
        {
            foreach(var edge in source.edges)
                if(Visible(edge))Arc(source,edge.Other(source),RelationColor(edge),true,showKin && edge.kind==Graph.Kind.Spouse);
        }

        void Beacon(Graph.Node node,Graph.Node under)
        {
            var p=Point(node);
            var floor=FloorPoint(node.at);
            var area=NodeArea(node);
            if(area.xMax<0 || area.xMin>treeSize.x || area.yMax<0 || area.yMin>treeSize.y)return;
            bool selected=node==tree.focus,hot=node==under;
            Color tint=node.Player?playerColor:selected?Gold:hot?Text:node.person.present?Mint:Soft;
            Beam(p,floor,XenoMenu.Alpha(tint,.6f),2);
            if(treeZoom>=.44f)
            {
                var r=area;
                var a=r.min+new Vector2(5,r.height);
                var b=r.max;
                var drop=new Vector2(5,7);
                networkCanvas.Quad(a,b,b+drop,a+drop,XenoMenu.Alpha(tint,.21f).linear);
                networkCanvas.Quad(b,new Vector2(b.x,r.y+4),new Vector2(b.x,r.y+4)+drop,b+drop,XenoMenu.Alpha(tint,.37f).linear);
                return;
            }
            float radius=area.width*.38f;
            if(node.Player || selected || hot)radius=Mathf.Max(6,radius);
            Vector2 left=p-Vector2.right*radius,right=p+Vector2.right*radius;
            Vector2 up=p-Vector2.up*(radius*.53f),down=p+Vector2.up*(radius*.53f);
            Vector2 basePoint=Vector2.up*(radius*.64f);
            networkCanvas.Quad(left,down,down+basePoint,left+basePoint,(tint*.52f).linear);
            networkCanvas.Quad(down,right,right+basePoint,down+basePoint,(tint*.31f).linear);
            networkCanvas.Quad(left,up,right,down,XenoMenu.Alpha(tint,selected || hot || node.Player?1:.76f).linear);
            if(selected || hot || node.Player)Beam(up,down,tint,6,true);
        }

        void DrawNetwork(Graph.Node under)
        {
            var state=(tree.focus,under,treeCenter,treeSize,treeZoom,skew,whole,showKin,showSocial);
            if(!layer || !layer.IsCreated() || state!=drawn)
            {
                RenderNetwork(under);
                drawn=state;
            }
            GUI.DrawTexture(new Rect(Vector2.zero,treeSize),layer,ScaleMode.StretchToFill,false);
        }

        void RenderNetwork(Graph.Node under)
        {
            int w=Mathf.CeilToInt(treeSize.x*1.5f),h=Mathf.CeilToInt(treeSize.y*1.5f);
            if(!layer || layer.width!=w || layer.height!=h)
            {
                ResidentModel.Free(layer);
                layer=new RenderTexture(w,h,0,RenderTextureFormat.ARGB32) {
                    name="Xeno · Связи",hideFlags=HideFlags.HideAndDontSave
                };
            }
            var prior=RenderTexture.active;
            bool srgb=GL.sRGBWrite;
            try
            {
                RenderTexture.active=layer;
                GL.sRGBWrite=layer.sRGB;
                GL.Clear(false,true,Ink.linear);
                networkCanvas.opacity=1;
                networkCanvas.Begin(w,h);
                try
                {
                    networkCanvas.Plane(Matrix4x4.Scale(new Vector3(w/treeSize.x,h/treeSize.y,1)));
                    Floor();
                    if(whole && showKin)
                        foreach(var e in tree.edges)
                            if(e.Family && e.kind!=Graph.Kind.Sibling && !e.Touches(tree.focus) && !e.Touches(under))
                                Arc(e.a,e.b,RelationColor(e),false);
                    Links(tree.focus);
                    if(whole && under!=null && under!=tree.focus)Links(under);
                    foreach(var n in tree.visible)Beacon(n,under);
                }
                finally{networkCanvas.End();}
            }
            finally
            {
                RenderTexture.active=prior;
                GL.sRGBWrite=srgb;
            }
        }
    }
}
