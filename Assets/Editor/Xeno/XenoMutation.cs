using UnityEngine;
using static XenoKit;

public sealed partial class XenoBench
{
    void Rule(float x,float y,float width,string title,Color color)
    {
        Box(x,y+30,width,1,Line);
        Box(x,y+29,45,3,color);
        ui.Code(new Rect(x,y-6,width,30),title,color,17);
    }

    void Mutation()
    {
        const float left=38,w=412,right=1102,rw=300;
        float cy=(Top+Bottom)/2;
        var active=GrowthCatalog.byId[recipes[program]];
        int cost=active.cost;
        int remaining=72-cost;

        // Слева — решение игрока. Схема меняет только активную выноску.
        ui.Stripes(new Rect(left,Top+37,62,14),Signal,16);
        ui.Code(new Rect(left+77,Top+29,w-77,30),"04   /   ОРГАНЫ",Signal,18);
        ui.Text(new Rect(left-4,Top+70,w+4,77),Heart,Signal,82,Face.Mincho);
        ui.Text(new Rect(left-3,Top+143,w+4,84),"СЕРДЦЕ",Bone,90,Face.Title,-1,.86f);
        float y=cy-65;
        Rule(left,y,w,"ПРОГРАММА РОСТА",Muted);
        ui.Code(new Rect(left,y-6,w,30),"ЦЕНА",Muted,16,1);
        for(int i=0;i<recipes.Length;i++)
        {
            var item=GrowthCatalog.byId[recipes[i]];
            var row=new Rect(left,y+42+56*i,w,52);
            if(Hit(row))SelectProgram(i);
            bool on=program==i;
            Color fg=on?Ink:Over(row)?Signal:Bone;
            if(on || Over(row))Box(row.x,row.y,w,row.height,on?Signal:Surface);
            else Box(left,row.yMax,w,1,Line);
            ui.Code(new Rect(left+12,row.y,34,52),keys[i],on?Ink:Muted,17);
            ui.Text(new Rect(left+56,row.y,279,52),item.title,fg,20,Face.Bold,-1,.94f);
            ui.Code(new Rect(left+338,row.y,62,52),"−"+item.cost+" H",on?Ink:Signal,18,1);
        }
        float bottom=Bottom-166;
        ui.Code(new Rect(left,bottom,w,30),"ЧЕЛОВЕЧНОСТЬ",Muted,17);
        ui.Code(new Rect(left,bottom,345,30),applied?"ИТОГ":"72  →",Bone,20,1);
        ui.Code(new Rect(left,bottom,w,30),remaining+" H",applied?Life:Signal,20,1);
        Meter(new Rect(left,bottom+40,w,11),(applied?remaining:72)*.01f,Bone,40,remaining*.01f);
        if(ui.Action(new Rect(left,Bottom-92,w,56),applied?"ВЕРНУТЬ ОБРАЗЕЦ":"ПОДАТЬ ИМПУЛЬС",
            "ENTER",applied?ActionStyle.Secondary:ActionStyle.Primary))Confirm();

        Specimen(776,cy,Mathf.Min(610,Bottom-Top-64));
        Rule(right,Top+34,rw,"НОСИТЕЛЬ",Muted);
        ui.Code(new Rect(right,Top+28,rw,30),"№ 0777",Bone,18,1);
        ui.Dot(right+7,Top+98,6,Vitals);
        ui.Text(new Rect(right+26,Top+73,rw-30,50),hp==0?"НЕТ СИГНАЛА":Critical?"УГРОЗА ЖИЗНИ":"СТАБИЛЕН",Vitals,22,Face.Bold);
        float pulse=cy-170;
        ui.Text(new Rect(right,pulse,150,30),Words.pulse,Sensor,24,Face.Gothic);
        ui.Code(new Rect(right,pulse,rw,30),"ПУЛЬС",Sensor,16,1);
        ui.Text(new Rect(right-1,pulse+29,195,94),Rate.ToString("000"),Bone,94,Face.Number);
        ui.Code(new Rect(right,pulse+74,rw,40),"УД / МИН",Muted,17,1);
        Wave(new Rect(right,pulse+135,rw,86),Critical?Alarm:Sensor);
        float health=cy+94;
        ui.Code(new Rect(right,health,165,30),"ЗДОРОВЬЕ",Muted,17);
        ui.Code(new Rect(right,health,rw,30),hp+" / 100",Vitals,20,1);
        Meter(new Rect(right,health+40,rw,14),hp*.01f,Vitals,25);
        float note=Bottom-163;
        Rule(right,note,rw,applied?"ИМПУЛЬС ПРИНЯТ":"ТОЧКА РОСТА",applied?Life:Muted);
        ui.Text(new Rect(right,note+44,rw,32),"Грудная клетка",Bone,22,Face.Bold);
        ui.Code(new Rect(right,note+85,rw,34),$"УЗЕЛ {active.part:00}  /  {active.id.ToUpperInvariant()}",Signal,17);
    }

    void Specimen(float cx,float cy,float size)
    {
        const float width=574;
        float top=Top+36,bottom=Bottom-36,x=cx-width*.5f;
        var field=new Rect(x,top,width,bottom-top);
        ui.Grid(field,Tint(Sensor,.105f),41);
        Brackets(field,Tint(Sensor,.65f),22);
        for(int i=1;i<14;i++)
        {
            float px=x+41*i;
            Box(px,top,1,5,Line);
            Box(px,bottom-5,1,5,Line);
        }
        if(guides)
        {
            Image(new Rect(cx-size/2,cy-size/2,size,size),dial,Tint(Signal,.84f));
            Cross(cx,top+36,Signal);
            Cross(cx,bottom-36,Signal);
            Cross(x+14,cy,Signal);
            Cross(x+width-14,cy,Signal);
        }
        float scale=size*.884f;
        var specimen=new Rect(cx-scale*.48f,cy-scale*.5f,scale,scale);
        if(heart)Image(specimen,heart,Color.white,ScaleMode.ScaleToFit);
        else ui.Text(field,Heart,Signal,90,Face.Mincho,0);
        ui.Code(new Rect(x+16,top+12,130,26),"FIG. 14",Muted);
        ui.Text(new Rect(x+width-176,top+12,160,29),Words.health,Sensor,23,Face.Stencil,1);
        if(guides)
        {
            Pin(1,cx-size*.097f,cy-size*.13f,x+33,cy-size*.28f);
            Pin(0,cx+size*.088f,cy-size*.04f,x+width-33,cy-size*.22f);
            Pin(2,cx-size*.077f,cy+size*.13f,x+33,cy+size*.3f);
        }
        var toggle=new Rect(x+width-164,bottom-47,150,36);
        var c=Over(toggle)?Bone:Sensor;
        ui.Code(toggle,guides?"СКРЫТЬ МЕТКИ":"ПОКАЗАТЬ МЕТКИ",c,16,1);
        if(Hit(toggle))guides=!guides;
        ui.Code(new Rect(x+15,bottom-47,120,36),keys[program]+" / 03",Muted);
    }

    void Pin(int index,float x,float y,float endX,float endY)
    {
        var key=new Rect(endX-19,endY-15,38,30);
        var spot=new Rect(x-15,y-15,30,30);
        bool hit=Hit(key);
        if(Hit(spot) || hit)SelectProgram(index);
        bool selected=index==program;
        Color color=selected?Life:Over(key) || Over(spot)?Bone:Sensor;
        float elbow=x+Mathf.Sign(endX-x)*Mathf.Abs(endY-y);
        ui.Trace(x,y,elbow,endY,color);
        ui.Trace(elbow,endY,endX,endY,color);
        float phase=Mathf.Repeat(beat*2,1);
        if(selected && hp>0)ui.Dot(x,y,10+phase*23,Tint(color,(1-phase)*.29f));
        ui.Dot(x,y,8,Ink);
        ui.Dot(x,y,5,color);
        if(selected)Brackets(new Rect(x-15,y-15,30,30),color,8);
        Box(key.x,key.y,key.width,key.height,selected?color:Ink);
        if(!selected)Brackets(key,color,5,1);
        ui.Code(key,keys[index],selected?Ink:color,18,0);
    }

    static readonly Vector2[] pulseShape={
        new(0,0),new(.12f,0),new(.17f,.11f),new(.22f,0),new(.31f,0),new(.35f,-.2f),
        new(.40f,1),new(.45f,-.65f),new(.49f,.13f),new(.53f,0),new(.65f,0),
        new(.73f,.24f),new(.8f,.08f),new(.85f,0),new(1,0)
    };

    void Wave(Rect r,Color color)
    {
        if(Event.current.type!=EventType.Repaint)return;
        ui.Grid(r,Tint(color,.26f),r.width/12);
        float mid=r.center.y+3;
        float height=hp>0?r.height*.5f:0;
        for(int j=0;j<2;j++)
        for(int i=1;i<pulseShape.Length;i++)
        {
            var a=pulseShape[i-1];var b=pulseShape[i];
            float t=(a.x+j)*.5f;
            float age=Mathf.Repeat(beat-t,1);
            ui.Trace(r.x+r.width*t,mid-height*a.y,r.x+r.width*(b.x+j)*.5f,mid-height*b.y,
                Tint(color,hp==0?1:1-.63f*age),2);
        }
        if(hp>0)Box(r.x+beat*r.width,r.y,1,r.height,Tint(color,.55f));
    }
}
