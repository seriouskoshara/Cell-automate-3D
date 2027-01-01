using UnityEditor;
using UnityEngine;
using static XenoKit;

public sealed partial class XenoBench
{
    static readonly (Color color,string role)[] palette={
        (Ink,"Фон"),(Surface,"Панель"),(Line,"Линия"),(Muted,"Подпись"),(Bone,"Текст"),
        (Signal,"Действие"),(Life,"Жизнь"),(Sensor,"Датчик"),(Alarm,"Угроза")
    };

    double copiedUntil;
    bool example;

    void Reference()
    {
        float mid=(Top+Bottom)*.5f;
        const float left=38, right=962, width=440;
        Rule(left,Top+32,1364,"ПАЛИТРА   /   sRGB",Signal);
        bool copied=EditorApplication.timeSinceStartup<copiedUntil;
        ui.Code(new Rect(765,Top+20,637,42),copied?"HEX СКОПИРОВАН":"НАЖМИТЕ НА ЦВЕТ, ЧТОБЫ СКОПИРОВАТЬ HEX",copied?Life:Muted,16,1);
        for(int i=0;i<palette.Length;i++)
        {
            var (color,role)=palette[i];
            var swatch=new Rect(left+153*i,Top+82,140,110);
            string hex="#"+ColorUtility.ToHtmlStringRGB(color);
            Box(swatch.x,swatch.y,140,52,Line);
            Box(swatch.x+1,swatch.y+1,138,50,color);
            if(Over(swatch))Brackets(new Rect(swatch.x-3,swatch.y-3,146,58),Bone,10);
            ui.Text(new Rect(swatch.x,swatch.y+55,140,31),role,Bone,18,Face.Bold);
            ui.Code(new Rect(swatch.x,swatch.y+85,140,23),hex,Muted,16);
            if(Hit(swatch))
            {
                EditorGUIUtility.systemCopyBuffer=hex;
                copiedUntil=EditorApplication.timeSinceStartup+1.4;
                Repaint();
            }
        }

        float y=mid-106;
        Rule(left,y,862,"ПИСЬМО   /   XENO",Signal);
        Rule(right,y,width,"КОМАНДЫ",Signal);
        Sample(y+44,Face.Mincho,66,"MINCHO","Заголовок и тревога",Heart);
        Sample(y+133,Face.Gothic,32,"GOTHIC","Подпись и шкала",Words.health);
        Sample(y+222,Face.Stencil,42,"STENCIL","Маркировка",Words.charge);
        float b=Bottom-101;
        ui.Text(new Rect(left,b,262,68),"ИМПУЛЬС",Bone,50,Face.Title,-1,.85f);
        ui.Text(new Rect(left+315,b,220,68),"Здоровье",Bone,22,Face.Bold);
        ui.Text(new Rect(left+540,b,137,68),hp.ToString("000"),Vitals,60,Face.Number);
        ui.Code(new Rect(left+688,b,173,68),"HP  /  100",Muted,22,1);

        if(ui.Action(new Rect(right,y+53,width,50),"ВЫБРАТЬ","ENTER"))example=true;
        if(ui.Action(new Rect(right,y+115,width,50),"ОТМЕНИТЬ","ESC",ActionStyle.Secondary))example=false;
        ui.Action(new Rect(right,y+177,width,50),"НЕДОСТУПНО","",ActionStyle.Locked);
        if(ui.Action(new Rect(right,y+239,width,50),"ПРОВЕРИТЬ ТРЕВОГУ","T",ActionStyle.Danger))Go(2);
        ui.Code(new Rect(right,b,width,32),example?"ВЫБРАНО":Critical?"УГРОЗА":"ЗДОРОВЬЕ",example?Signal:Vitals,16);
        ui.Code(new Rect(right,b,width,32),hp+" / 100",Bone,18,1);
        Meter(new Rect(right,b+41,width,16),hp*.01f,example?Signal:Vitals);

        void Sample(float row,Face face,int size,string name,string purpose,string value)
        {
            ui.Text(new Rect(left,row,308,80),value,Signal,size,face);
            ui.Code(new Rect(left+315,row,203,80),name,Bone,21);
            ui.Code(new Rect(left+501,row,80,80),size.ToString(),Muted,17);
            ui.Text(new Rect(left+593,row,270,80),purpose,Bone,18);
            Box(left,row+83,862,1,Line);
        }
    }
}
