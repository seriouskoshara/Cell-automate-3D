using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Role=BlockModel.HouseRole;

// Рисуем исходные клетки BlockModel, в том числе когда пакетный редактор запущен без GPU.
public sealed class UtensilGallery : EditorWindow
{
    readonly Dictionary<BlockModel,Texture2D> images=new();
    BlockModel[] models;
    EstateCompositions.Set[] sets;
    readonly Dictionary<EstateCompositions.Set,Texture2D> previews=new();
    string[] sections;
    int section;
    readonly Dictionary<BlockModel,string> folders=new();
    string Section(BlockModel m)=>folders[m];
    Vector2 scroll;
    string filter="";
    int group;

    [MenuItem("Tools/Cell Automate 3D/Утварь")]
    static void Open()=>GetWindow<UtensilGallery>("Утварь").Show();
    internal static void ShowSet(string title)
    {
        var gallery=GetWindow<UtensilGallery>("Утварь");
        gallery.section=0;gallery.group=3;gallery.filter=title;
        gallery.scroll=Vector2.zero;gallery.Repaint();
    }
    void OnEnable(){minSize=new Vector2(560,400);Reload();}
    void OnDisable()
    {
        foreach(var texture in images.Values)DestroyImmediate(texture);
        foreach(var texture in previews.Values)DestroyImmediate(texture);
        images.Clear();previews.Clear();
    }
    void Reload()
    {
        OnDisable();
        models=HouseFurniture.Utensils().OrderBy(m=>m.houseRole).ThenBy(m=>m.houseVariant).ToArray();
        folders.Clear();
        foreach(var m in models)folders[m]=Path.GetFileName(Path.GetDirectoryName(AssetDatabase.GetAssetPath(m)));
        sets=Recipes(models);
        sections=new[]{"Все разделы"}.Concat(models.Select(Section).Distinct().OrderBy(x=>x)).ToArray();
        section=Math.Min(section,sections.Length-1);
        Repaint();
    }
    void OnProjectChange()=>Reload();

    void OnGUI()
    {
        using(new EditorGUILayout.HorizontalScope(EditorStyles.toolbar)){
            EditorGUI.BeginChangeCheck();
            group=GUILayout.Toolbar(group,new[]{"Все","На опоре","На полу","Композиции"},EditorStyles.toolbarButton);
            section=EditorGUILayout.Popup(section,sections,EditorStyles.toolbarPopup,GUILayout.Width(122));
            filter=GUILayout.TextField(filter,EditorStyles.toolbarSearchField,GUILayout.MinWidth(120));
            if(EditorGUI.EndChangeCheck())scroll=Vector2.zero;
            if(GUILayout.Button("Обновить",EditorStyles.toolbarButton))Reload();
        }
        bool Match(string value)=>value?.IndexOf(filter,StringComparison.CurrentCultureIgnoreCase)>=0;
        bool InSection(BlockModel m)=>section==0||sections[section]==Section(m);
        if(group==3){
            var choices=sets.Where(s=>InSection(s.items[0])&&(Match(s.title)||s.items.Any(m=>Match(m.name)))).ToArray();
            DrawCompositions(choices);
            return;
        }
        var support=group==1?BlockModel.Furnishing.Support.Surface:BlockModel.Furnishing.Support.Floor;
        var shown=models.Where(m=>m&&(group==0||m.furnishing.support==support)&&
            InSection(m)&&(Match(m.name)||Match(m.furnishing.purpose))).ToArray();
        EditorGUILayout.LabelField($"Предметов {shown.Length}    ·    Нажмите на модель, чтобы открыть редактор",EditorStyles.miniLabel);
        int cols=Math.Max(1,(int)(position.width-20)/175);
        float width=(position.width-20)/cols;
        scroll=EditorGUILayout.BeginScrollView(scroll);
        var rect=GUILayoutUtility.GetRect(position.width-22,((shown.Length+cols-1)/cols)*191);
        for(int i=0;i<shown.Length;i++){
            var model=shown[i];int row=i/cols;
            float y=rect.y+row*191;
            if(y+191<scroll.y||y>scroll.y+position.height)continue;
            var cell=new Rect(rect.x+i%cols*width+3,y,width-6,186);
            if(GUI.Button(cell,new GUIContent("",model.name+"\n"+model.furnishing.purpose),EditorStyles.helpBox)){
                Selection.activeObject=model;
                BlockModelWindow.EditProp(model);
            }
            if(Event.current.type!=EventType.Repaint)continue;
            if(!images.TryGetValue(model,out var tex))images[model]=tex=Draw(model,200,156);
            GUI.DrawTexture(new Rect(cell.x+3,cell.y+3,cell.width-6,135),tex,ScaleMode.ScaleToFit);
            GUI.Label(new Rect(cell.x+5,cell.y+139,cell.width-8,20),model.name,EditorStyles.miniBoldLabel);
            var s=HousePlan.Dimensions(model);
            GUI.Label(new Rect(cell.x+5,cell.y+159,cell.width-8,20),
                $"{model.furnishing.mass:0.##} кг    ·    {s.x} × {s.y} × {s.z} кл.",EditorStyles.miniLabel);
        }
        EditorGUILayout.EndScrollView();
    }

    static EstateCompositions.Set[] Recipes(IEnumerable<BlockModel> source)
    {
        return source.Where(m=>m.houseRole>=Role.TeaThings&&m.houseRole<Role.BedroomStorage&&
                !string.IsNullOrWhiteSpace(m.furnishing.purpose))
            .GroupBy(m=>(m.houseRole,m.furnishing.purpose)).Select(g=>{
                var s=new EstateCompositions.Set(g.Key.purpose);
                foreach(var m in g.OrderBy(m=>m.houseVariant))s.Add(m);
                return s;
            }).ToArray();
    }
    void DrawCompositions(EstateCompositions.Set[] shown)
    {
        EditorGUILayout.LabelField($"Композиции {shown.Length} из {sets.Length}    ·    Нажмите на сцену, чтобы открыть её предметы",EditorStyles.miniLabel);
        int cols=Math.Max(1,(int)(position.width-20)/244);
        float width=(position.width-20)/cols;
        scroll=EditorGUILayout.BeginScrollView(scroll);
        var rect=GUILayoutUtility.GetRect(position.width-22,((shown.Length+cols-1)/cols)*243);
        string selected=null;
        for(int i=0;i<shown.Length;i++){
            var recipe=shown[i];float y=rect.y+i/cols*243;
            if(y+243<scroll.y||y>scroll.y+position.height)continue;
            var cell=new Rect(rect.x+i%cols*width+3,y,width-6,237);
            if(GUI.Button(cell,GUIContent.none,EditorStyles.helpBox))selected=recipe.title;
            if(Event.current.type!=EventType.Repaint)continue;
            if(!previews.TryGetValue(recipe,out var tex))previews[recipe]=tex=Display(recipe,300,188);
            var view=new Rect(cell.x+3,cell.y+3,cell.width-6,157);
            if(tex)GUI.DrawTexture(view,tex,ScaleMode.ScaleToFit);
            else GUI.Label(view,"Проверьте состав и размеры",EditorStyles.centeredGreyMiniLabel);
            GUI.Label(new Rect(cell.x+6,y+164,cell.width-10,20),recipe.title,EditorStyles.boldLabel);
            GUI.Label(new Rect(cell.x+6,y+185,cell.width-10,49),string.Join(", ",recipe.items.Select(m=>m.name)),EditorStyles.wordWrappedMiniLabel);
        }
        EditorGUILayout.EndScrollView();
        if(selected!=null){group=1;filter=selected;scroll=Vector2.zero;Repaint();}
    }

    // Для карточки используем ту же раскладку, что в доме. Временный BlockModel
    // нужен только для проекции общей столешницы в редакторе.
    static Texture2D Display(EstateCompositions.Set recipe,int width,int height)
    {
        var layout=recipe.Layout(11,8);
        if(layout==null)return null;
        var model=CreateInstance<BlockModel>();
        try{
            model.library=recipe.items[0].library;
            for(int x=0;x<11;x++)for(int z=0;z<8;z++)
                model.blocks.Add(new BlockModel.Block{min=new Vector3Int(x,0,z),divisions=1,
                    houseFinish=(byte)(z%3==1?Finish.Oak:Finish.Boards)});
            for(int i=0;i<layout.Length;i++){
                var spot=layout[i];
                var corner=HousePlan.Rotate(spot.size-Vector3Int.one,spot.turn);
                var p=new Vector3Int(spot.area.x,1,spot.area.y)-Vector3Int.Min(corner,Vector3Int.zero);
                foreach(var b in recipe.items[i].blocks){
                    var block=b;
                    block.min=p+HousePlan.Rotate(Vector3Int.RoundToInt(b.min),spot.turn);
                    model.blocks.Add(block);
                }
            }
            return Draw(model,width,height);
        }finally{DestroyImmediate(model);}
    }

    static Texture2D Draw(BlockModel model,int width,int height)
    {
        var pixels=new Color32[width*height];
        Color paper=new Color32(239,231,211,255);
        var dims=(Vector3)HousePlan.Dimensions(model);
        Vector2 Project(Vector3 a)=>new(.866f*a.x-.5f*a.z,.843f*a.y-.269f*a.x-.466f*a.z);
        var box=Project(new Vector3(dims.x,0,-dims.z));
        float tall=.843f*dims.y+.269f*dims.x+.466f*dims.z;
        float scale=Mathf.Min(width*.81f/box.x,height*.77f/tall);
        Vector2 center=new(width*.5f,height*.52f);
        Vector2 origin=center-Project(dims*.5f)*scale;
        Vector2 ex=Project(Vector3.right)*scale,ey=Project(Vector3.up)*scale,ez=Project(Vector3.forward)*scale;
        float bottom=center.y-dims.y*.42f*scale;
        for(int y=0;y<height;y++)for(int x=0;x<width;x++){
            float a=(x-width*.49f)/(box.x*.54f*scale);
            float b=(y-bottom)/(.25f*scale*(dims.x+dims.z));
            float shade=Mathf.Max(0,1-a*a-b*b);
            pixels[x+width*y]=Color.Lerp(paper,new Color32(100,74,45,255),shade*.32f);
        }
        void Face(Vector2 p,Vector2 u,Vector2 v,Color tint,float light)
        {
            float inv=1/(u.x*v.y-u.y*v.x);
            var min=Vector2Int.FloorToInt(p+Vector2.Min(u,Vector2.zero)+Vector2.Min(v,Vector2.zero));
            var max=Vector2Int.CeilToInt(p+Vector2.Max(u,Vector2.zero)+Vector2.Max(v,Vector2.zero));
            for(int j=Math.Max(0,min.y);j<Math.Min(max.y,height);j++)
            for(int i=Math.Max(0,min.x);i<Math.Min(max.x,width);i++){
                float dx=i+.5f-p.x,dy=j+.5f-p.y;
                float s=(dx*v.y-dy*v.x)*inv,t=(dy*u.x-dx*u.y)*inv;
                if(s<-.00001f||s>1.00001f||t<-.00001f||t>1.00001f)continue;
                Color col=tint*(light+(.025f*(t-.5f)));
                col.a=1;pixels[i+j*width]=col;
            }
        }
        var used=model.blocks.Select(b=>Vector3Int.RoundToInt(b.min)).ToHashSet();
        foreach(var b in model.blocks.OrderBy(b=>b.min.x+b.min.y+b.min.z)){
            var cell=Vector3Int.RoundToInt(b.min);
            var p=origin+Project(cell)*scale;
            Color color=b.houseFinish is >0 and <64?(Color)VillagePalette.Color((Finish)b.houseFinish):
                model.library.materials[b.materialId].color;
            if(!used.Contains(cell+Vector3Int.right))Face(p+ex,ez,ey,color,.71f);
            if(!used.Contains(cell+Vector3Int.forward))Face(p+ez,ex,ey,color,.94f);
            if(!used.Contains(cell+Vector3Int.up))Face(p+ey,ex,ez,color,1.10f);
        }
        var tex=new Texture2D(width,height,TextureFormat.RGBA32,false){hideFlags=HideFlags.HideAndDontSave};
        tex.SetPixels32(pixels);tex.Apply();return tex;
    }

    public static void Sheet()
    {
        var models=HouseFurniture.Utensils();
        var sets=Recipes(models);
        void Page(string name,int columns,int rows,int width,int height,Func<int,Texture2D> make)
        {
            var page=new Texture2D(columns*width,rows*height,TextureFormat.RGBA32,false);
            for(int i=0;i<columns*rows;i++){
                var texture=make(i);
                if(!texture)throw new InvalidOperationException(name+" · "+i);
                page.SetPixels(i%columns*width,(rows-i/columns-1)*height,width,height,texture.GetPixels());
                DestroyImmediate(texture);
            }
            page.Apply();
            File.WriteAllBytes("Library/"+name+".png",page.EncodeToPNG());
            DestroyImmediate(page);
        }
        var selection=new[]{"Мёд с пасеки","Уха из окуня","Сбивают масло","Закатывают огурцы",
            "Комнатный лимон","Письмо из города","Внуки на каникулах","Чаепитие кукол",
            "С кассеты на кассету","Правят топорище","Чинят табурет","Подвязывают помидоры"};
        Page("Tabletops",4,3,358,254,i=>Display(sets.First(s=>s.title==selection[i]),358,254));
        string[] sample={"Платяной шкаф","Этажерка","Кресло на полозьях","Кухонный комод","Детская кроватка","Буфет высокий",
            "Письменный стол","Машинка с отжимом","Плита четырёхконфорочная","Скамья для гостей","Вешалка на ножке","Обувная полка",
            "Прикроватная тумбочка","Панцирная кровать","Книжный шкаф","Перекладина для одежды","Туалетный столик","Кресло мягкое",
            "Верстак столярный","Бочка для воды","Сани для дров","Лестница приставная","Коса с косовищем","Улей пустой"};
        Page("Furniture",6,4,236,190,i=>Draw(models.First(m=>m.name==sample[i]),236,190));
        Role[] roles={Role.Dresser,Role.Kettle,Role.MilkCan,Role.Pot,Role.Washstand,Role.Chair,
            Role.Radio,Role.Sewing,Role.Lamp,Role.Clock,Role.Phone,Role.Flower,
            Role.Bench,Role.Basket,Role.WateringCan,Role.Washer,Role.Barrow,Role.Bucket,
            Role.Suitcase,Role.Vice,Role.Tools,Role.Grinder,Role.Jerrycan,Role.Tackle};
        const int w=202,h=164;
        Page("Utensils",6,4,w,h,i=>Draw(models.First(m=>m.houseRole==roles[i]&&m.houseVariant==0),w,h));
    }
}

public partial class BlockModelWindow
{
    internal static void EditProp(BlockModel asset)
    {
        var e=GetWindow<BlockModelWindow>("Модели");
        e.EndStroke();e.ClearSelection();e.ReleaseMeshes();
        e.model=asset;e.brush=1;e.autoGrid=true;e.activePart=0;e.studio=0;e.tool=0;
        e.ResetVisibility();e.Frame();e.Repaint();
    }
}
