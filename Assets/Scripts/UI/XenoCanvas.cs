using UnityEngine;

// Рисуем в координатах окна. Смена текстуры завершает пакет примитивов.
// Глифы берём из атласов Unity, без отдельных Canvas и камер для каждой панели.
internal sealed class XenoCanvas
{
    const int Size=64;
    const string Cyrillic="абвгдеёжзийклмнопрстуфхцчшщъыьэюя";
    const string Latin="abcdefghijklmnopqrstuvwxyz";
    const string Symbols=" 0123456789.,:!?+-#%/()";
    const string Common=Symbols+Cyrillic;
    static readonly string Glyphs=Common+Cyrillic.ToUpperInvariant();
    static readonly string Captions=Glyphs+Latin+Latin.ToUpperInvariant()+"×—·•";
    internal Font Gothic,Mincho,Stencil,Plain;
    internal float opacity;
    Material ink;
    Texture current;
    bool refresh;
    Matrix4x4 map;

    internal void Begin(int width,int height)
    {
        if(!ink)
        {
            ink=new Material(Resources.Load<Shader>("XenoHud")){hideFlags=HideFlags.HideAndDontSave};
            Gothic=Resources.Load<Font>("Fonts/XenoGothic");
            Mincho=Resources.Load<Font>("Fonts/XenoMincho");
            Stencil=Resources.Load<Font>("Fonts/XenoStencil");
            Plain=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            Font.textureRebuilt+=Rebuild;
            refresh=true;
        }
        if(refresh)
        {
            Gothic.RequestCharactersInTexture(Glyphs,Size);
            Mincho.RequestCharactersInTexture(Glyphs,Size);
            Stencil.RequestCharactersInTexture(Glyphs,Size);
            Plain.RequestCharactersInTexture(Captions,Size,FontStyle.Bold);
            refresh=false;
        }
        GL.PushMatrix();
        GL.LoadPixelMatrix(0,width,height,0);
        map=Matrix4x4.identity;
    }

    internal void Plane(Matrix4x4 matrix)=>map=matrix;
    internal Vector2 LocalDirection(Vector2 point,Vector2 screenDirection)
    {
        // Компенсируем поворот панели, чтобы стрелка всегда указывала на цель.
        Vector2 start=map.MultiplyPoint(point);
        Vector2 end=map.inverse.MultiplyPoint(start+screenDirection);
        return (end-point).normalized;
    }
    void Rebuild(Font f)
    {
        if(f==Plain || f==Gothic || f==Stencil || f==Mincho) refresh=true;
    }
    void Flush()
    {
        if(current) GL.End();
        current=null;
    }

    internal void End()
    {
        Flush();
        GL.PopMatrix();
    }
    internal void Dispose()
    {
        Font.textureRebuilt-=Rebuild;
        if(ink) Object.Destroy(ink);
    }

    void Use(Texture tex,Color color)
    {
        if(tex!=current)
        {
            Flush();
            current=tex;
            ink.SetTexture("_MainTex",tex);
            ink.SetPass(0);
            GL.Begin(GL.QUADS);
        }
        color.a*=opacity;
        GL.Color(color);
    }

    void Vertex(Vector2 p,Vector2 uv=default)
    {
        var v=map.MultiplyPoint(p);
        GL.TexCoord3(uv.x,uv.y,0);
        GL.Vertex3(v.x,v.y,0);
    }
    internal void Quad(Vector2 a,Vector2 b,Vector2 c,Vector2 d,Color color)
    {
        Use(Texture2D.whiteTexture,color);
        Vertex(a); Vertex(b); Vertex(c); Vertex(d);
    }
    internal void Rect(float x,float y,float w,float h,Color color)=>
        Quad(new(x,y),new(x+w,y),new(x+w,y+h),new(x,y+h),color);
    internal void Line(float x,float y,float x2,float y2,float width,Color color,bool glow=false,bool pixels=false)
    {
        // Запас в один пиксель для сглаживания наклонных линий в шейдере.
        Vector2 a=map.MultiplyPoint(new Vector3(x,y));
        Vector2 b=map.MultiplyPoint(new Vector3(x2,y2));
        float length=(b-a).magnitude;
        if(length<.001f) return;
        Vector2 n=Vector2.Perpendicular((b-a)/length);
        float scale=pixels ? 1 : length/new Vector2(x2-x,y2-y).magnitude;
        float half=Mathf.Max(.42f,width*scale*.5f);
        float span=glow?half*3:half+1;
        if(glow) half=-half;
        Use(Texture2D.whiteTexture,color);
        GL.TexCoord3(-span,0,half);
        GL.Vertex(a-n*span);
        GL.TexCoord3(-span,1,half);
        GL.Vertex(b-n*span);
        GL.TexCoord3(span,1,half);
        GL.Vertex(b+n*span);
        GL.TexCoord3(span,0,half);
        GL.Vertex(a+n*span);
    }

    // Размер задан по видимой части строки, т.к. у Xeno и системного шрифта
    // разные базовые линии и поля. Положительное выравнивание прижимает вправо.
    internal void Text(string value,float x,float y,float w,float h,Color color,int align=-1,Font font=null)
    {
        if(string.IsNullOrEmpty(value) || h<=0) return;
        // Получение атласа может вызвать его загрузку при первом показе Tab.
        if(current==Texture2D.whiteTexture) Flush();
        font=font?font:Plain;
        var style=font==Plain ? FontStyle.Bold : FontStyle.Normal;
        int length=0,top=int.MinValue,bottom=int.MaxValue;
        foreach(char ch in value)
        {
            if(!font.GetCharacterInfo(ch,out var c,Size,style)) continue;
            length+=c.advance;
            if(ch==' ') continue;
            top=Mathf.Max(top,c.maxY);
            bottom=Mathf.Min(bottom,c.minY);
        }
        if(length<=0 || top<=bottom) return;
        float sy=Mathf.Min(h/(top-bottom),w/length*1.12f);
        float sx=Mathf.Min(sy,w/length);
        float cursor=x+(w-length*sx)*(align+1)*.5f;
        float baseline=y+(h+(top+bottom)*sy)*.5f;
        Use(font.material.mainTexture,color);
        foreach(char ch in value)
        {
            if(!font.GetCharacterInfo(ch,out var c,Size,style)) continue;
            if(ch!=' ')
            {
                float l=cursor+c.minX*sx,r=cursor+c.maxX*sx;
                float t=baseline-c.maxY*sy,b=baseline-c.minY*sy;
                Vertex(new(l,t),c.uvTopLeft);
                Vertex(new(r,t),c.uvTopRight);
                Vertex(new(r,b),c.uvBottomRight);
                Vertex(new(l,b),c.uvBottomLeft);
            }
            cursor+=c.advance*sx;
        }
    }
}
