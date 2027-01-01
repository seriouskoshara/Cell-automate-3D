using UnityEngine;

// Круг в мировых единицах. Перспектива камеры задаёт его видимую форму,
// толщина контура и размер центральной точки остаются в пикселях.
internal sealed class AimCone
{
    const int Steps=64;
    static readonly Vector2[] circle=UnitCircle();
    readonly Vector2[] rim=new Vector2[Steps];
    readonly bool[] clipped=new bool[Steps];
    Material ink;

    static Vector2[] UnitCircle()
    {
        var points=new Vector2[Steps];
        for(int i=0;i<Steps;i++)
        {
            float a=i*(2*Mathf.PI/Steps);
            points[i]=new Vector2(Mathf.Cos(a),Mathf.Sin(a));
        }
        return points;
    }

    internal void Draw(Camera camera,Vector2 point,Vector3 center,Vector3 normal,float radius,
        Color color,Color dot,int loaded,bool sight=false,float kick=0,float hit=0)
    {
        if(!ink)ink=new Material(Resources.Load<Shader>("AimCone")){hideFlags=HideFlags.HideAndDontSave};
        float scale=Mathf.Clamp(camera.pixelHeight/1920f,.4f,1);
        GL.PushMatrix();
        try
        {
            GL.LoadPixelMatrix(0,camera.pixelWidth,0,camera.pixelHeight);
            if(!ink.SetPass(0))return;
            if(radius>0 && normal!=Vector3.zero)
                Ring(camera,center,normal,radius,color,sight?1.3f:Mathf.Max(1.65f,2.5f*scale),loaded,sight);
            if(!sight)
            {
                Dot(point,dot,Mathf.Max(1.6f,2.5f*scale));
                if(hit>0 || kick>0)Feedback(point,dot,Mathf.Max(.72f,scale),kick,hit);
            }
        }
        finally { GL.PopMatrix(); }
    }

    void Ring(Camera camera,Vector3 center,Vector3 normal,float radius,Color color,float width,int loaded,bool sight)
    {
        var right=Vector3.Cross(normal,Mathf.Abs(normal.y)<.9f ? Vector3.up : Vector3.forward).normalized;
        var up=Vector3.Cross(normal,right);
        for(int i=0;i<Steps;i++)
        {
            Vector3 p=center+(right*circle[i].x+up*circle[i].y)*radius;
            Vector3 screen=camera.WorldToScreenPoint(p);
            clipped[i]=screen.z<=camera.nearClipPlane;
            if(clipped[i] && !sight)return;
            rim[i]=screen;
        }
        float half=width*.5f, span=half+1.5f;
        // Делим уже спроецированный контур: левая дуга всегда отвечает за ЛКМ.
        float cx=camera.WorldToScreenPoint(center).x;
        Color empty=color;
        empty.a=.26f;
        GL.Begin(GL.QUADS);
        for(int i=0;i<Steps;i++)
        {
            int next=(i+1)%Steps;
            if(clipped[i] || clipped[next])continue;
            bool left=rim[i].x<cx;
            if(sight ? i%4==3 : left!=(rim[next].x<cx)) continue;
            GL.Color((loaded & (left?Shotgun.Left:Shotgun.Right))!=0 ? color : empty);
            Edge(i,1);
            Edge(next,-1);
        }
        GL.End();

        void Edge(int j,float sign)
        {
            int after=(j+1)%Steps,before=(j+Steps-1)%Steps;
            var tangent=rim[clipped[after]?j:after]-rim[clipped[before]?j:before];
            var offset=Vector2.Perpendicular(tangent.normalized)*span;
            GL.TexCoord3(-span*sign,0,half);
            GL.Vertex(rim[j]-offset*sign);
            GL.TexCoord3(span*sign,0,half);
            GL.Vertex(rim[j]+offset*sign);
        }
    }

    // Срезы по сторонам точки расходятся на спуске. На подтверждённом
    // контакте сходятся по диагонали. Дуги осыпи не меняют радиус.
    static void Feedback(Vector2 p,Color color,float scale,float kick,float hit)
    {
        float t=hit>0?hit:Mathf.Clamp01(kick);
        float inner=(hit>0?6+9*t*t:7+12*kick)*scale;
        float length=(hit>0?9:5)*scale*(.45f+.55f*t);
        float half=hit>0?1.45f*scale:scale, span=half+1.5f;
        color.a*=hit>0?Mathf.Min(1,t*3):t*.8f;
        GL.Begin(GL.QUADS);
        GL.Color(color);
        for(int i=hit>0?8:0;i<Steps;i+=Steps/4)
        {
            var dir=circle[i];
            var width=Vector2.Perpendicular(dir)*span;
            var a=p+dir*inner;
            var b=a+dir*length;
            GL.TexCoord3(-span,0,half);GL.Vertex(a-width);
            GL.TexCoord3(span,0,half);GL.Vertex(a+width);
            GL.TexCoord3(span,0,half);GL.Vertex(b+width);
            GL.TexCoord3(-span,0,half);GL.Vertex(b-width);
        }
        GL.End();
    }

    static void Dot(Vector2 point,Color color,float radius)
    {
        float span=radius+1.5f;
        GL.Begin(GL.TRIANGLE_STRIP);
        GL.Color(color);
        for(int i=0;i<4;i++)
        {
            float x=(i&1)==0 ? -span : span;
            float y=i<2 ? -span : span;
            GL.TexCoord3(x,y,radius);
            GL.Vertex3(point.x+x,point.y+y,0);
        }
        GL.End();
    }

    internal void Dispose()
    {
        if(ink)Object.Destroy(ink);
    }
}
