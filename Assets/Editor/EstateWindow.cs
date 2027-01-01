using System;
using System.IO;
using UnityEditor;
using UnityEngine;

public sealed class EstateWindow : EditorWindow
{
    [Serializable] sealed class Recipe
    {
        public int version=EstatePlan.Version,seed=777,lot;
        public EstateSettings settings=new();
        public bool control=true;
        public int occupied=55;
    }
    [SerializeField] Recipe recipe=new();
    [SerializeField] int mode;
    [SerializeField] bool routes=true;
    [SerializeField] float rotation=28;
    Vector2 scroll;
    VillagePlan village;
    HouseCatalog catalog;
    Texture2D view;
    string error;
    static readonly string[] Modes={"Двор","Комнаты","Этаж","Крыша","3D","Срез 3D"};

    [MenuItem("Tools/Cell Automate 3D/Хозяйства")]
    static void Open()
    {
        var e=GetWindow<EstateWindow>("Хозяйства");
        e.minSize=new Vector2(790,600);e.Build();
    }
    void ReleaseView(){if(view) DestroyImmediate(view);view=null;}
    void OnDisable(){ReleaseView();catalog?.Dispose();catalog=null;village=null;}
    void Build()
    {
        OnDisable();error=null;
        try{
            var world=FindAnyObjectByType<WorldController>();
            var lib=world&&world.library ? world.library : AssetDatabase.LoadAssetAtPath<MaterialLibrary>("Assets/MaterialLibrary.asset");
            if(!lib) throw new InvalidOperationException("Не найдена MaterialLibrary");
            catalog=new HouseCatalog(lib,world?world.houseModels:null);
            var data=world?world.villageCatalog.Snapshot():new VillageCatalog();
            data.controlStreet=recipe.control;
            recipe.settings.enabled=true;
            village=new VillagePlan(catalog,lib,recipe.seed,false,recipe.occupied,world?world.playerDiameterCells:5,
                world?world.powerLines:null,data,recipe.settings);
            recipe.lot=Math.Clamp(recipe.lot,0,village.houses.Length-1);
        }catch(Exception e){error=e.ToString();}
        Repaint();
    }
    void FromScene()
    {
        var world=FindAnyObjectByType<WorldController>();
        if(!world){error="Откройте сцену с WorldController";return;}
        recipe=new Recipe{seed=world.seed,occupied=world.occupiedPercent,control=world.villageCatalog.controlStreet,
            settings=JsonUtility.FromJson<EstateSettings>(JsonUtility.ToJson(world.estates))};
        Build();
    }
    void FileAction(bool save)
    {
        string path=save?EditorUtility.SaveFilePanel("Сохранить семена",Application.dataPath,"Хозяйство-"+recipe.seed,"json"):
            EditorUtility.OpenFilePanel("Открыть рецепт",Application.dataPath,"json");
        if(string.IsNullOrEmpty(path))return;
        try{
            if(save){
                Build();
                if(village!=null)File.WriteAllText(path,JsonUtility.ToJson(recipe,true));
                return;
            }
            var data=JsonUtility.FromJson<Recipe>(File.ReadAllText(path));
            if(data?.settings==null||data.version!=EstatePlan.Version||data.settings.era is <0 or >4||
                !Enum.IsDefined(typeof(EstateType),data.settings.architecture))
                throw new InvalidDataException("Проверьте версию и параметры рецепта");
            recipe=data;Build();
        }catch(Exception e){error=e.Message;}
    }
    void OnGUI()
    {
        using var row=new EditorGUILayout.HorizontalScope();
        using(var controls=new EditorGUILayout.VerticalScope(GUILayout.Width(270)))
        {
            scroll=EditorGUILayout.BeginScrollView(scroll);
            var cfg=recipe.settings;
            recipe.seed=EditorGUILayout.IntField("Семя деревни",recipe.seed);
            recipe.control=EditorGUILayout.Toggle("Контрольная улица",recipe.control);
            recipe.occupied=EditorGUILayout.IntSlider("Заселённость",recipe.occupied,15,85);
            cfg.architecture=(EstateType)EditorGUILayout.EnumPopup("Застройка",cfg.architecture);
            cfg.era=EditorGUILayout.Popup("Период",cfg.era,EstatePlan.Periods);
            EditorGUILayout.LabelField("Меняется только выбранное семя",EditorStyles.miniLabel);
            void Seed(string title,ref int salt)
            {
                using var line=new EditorGUILayout.HorizontalScope();
                salt=EditorGUILayout.IntField(title,salt);
                if(GUILayout.Button("+",GUILayout.Width(28))) {salt++;Build();}
            }
            Seed("План",ref cfg.construction);Seed("Жильцы",ref cfg.family);
            Seed("Обшивка",ref cfg.finish);Seed("Двор",ref cfg.yard);
            Seed("Мебель",ref cfg.furniture);Seed("Повреждения",ref cfg.decay);
            Seed("Сад",ref cfg.garden);
            if(GUILayout.Button("Построить",GUILayout.Height(25)))Build();
            if(GUILayout.Button("Взять настройки сцены"))FromScene();
            if(village!=null&&error!=null)EditorGUILayout.HelpBox(error,MessageType.Warning);
            using(new EditorGUILayout.HorizontalScope()){
                if(GUILayout.Button("Сохранить"))FileAction(true);
                if(GUILayout.Button("Открыть"))FileAction(false);
            }
            if(village!=null)
            {
                int next=EditorGUILayout.IntSlider("Адрес",recipe.lot,0,village.houses.Length-1);
                if(next!=recipe.lot){recipe.lot=next;ReleaseView();}
                var h=village.houses[next];var plan=h.estate;
                EditorGUILayout.Space();
                EditorGUILayout.LabelField(plan.Title,EditorStyles.boldLabel);
                EditorGUILayout.LabelField($"По стенам {plan.width} × {plan.depth} кл.   •   {h.layout.insideArea:F1} м²");
                EditorGUILayout.LabelField(EstatePlan.Roofs[plan.roof]+"   ·   "+EstatePlan.Uses[plan.pattern]);
                var land=village.InspectEstate(next);
                EditorGUILayout.LabelField($"Двор {land.width} × {land.depth} кл.   •   Жильцов {plan.people}");
                foreach(var e in plan.events) EditorGUILayout.LabelField(EstatePlan.Periods[e.period]+" · "+e.change,EditorStyles.wordWrappedMiniLabel);
                foreach(var r in plan.rooms)EditorGUILayout.LabelField($"{r.floor+1}   {r.title}   {r.rect.width} × {r.rect.height}   {r.Area:F1} м²",EditorStyles.miniLabel);
                if(mode==0){
                    foreach(var b in land.buildings){
                        if(b.kind is VillagePlan.ServiceKind.Privy or VillagePlan.ServiceKind.Cellar){
                            string label=b.kind==VillagePlan.ServiceKind.Privy?"Уборная · охра":"Погреб · тёмно-зелёный";
                            if(GUILayout.Button(new GUIContent(label,"Фасад и разрез"),EditorStyles.linkLabel))
                                EstateUtilityPreview.Open(village,next,b);
                        }else EditorGUILayout.LabelField(b.title,EditorStyles.miniLabel);
                    }
                    if(h.shedItems.Count>0)EditorGUILayout.LabelField("Инвентарь",EditorStyles.miniBoldLabel);
                    foreach(var it in h.shedItems)EditorGUILayout.LabelField(
                        it.bounds.yMin<VillagePlan.Ground?"Погреб · "+it.model.name:
                        "Сарай · "+(it.role==BlockModel.HouseRole.Table?"Верстак":it.model.name),EditorStyles.miniLabel);
                }else{
                    EditorGUILayout.LabelField($"Предметов в доме {h.items.Count}   ·   Сцен {h.scenes.Count}",EditorStyles.miniBoldLabel);
                    foreach(var (room,label) in h.scenes){
                        string name=plan.rooms[room-1].title+" · "+label;
                        if(h.items.Exists(i=>i.role>=BlockModel.HouseRole.TeaThings&&i.role<BlockModel.HouseRole.BedroomStorage&&
                            i.model.furnishing.purpose==label)){
                            if(GUILayout.Button(new GUIContent(name,"Показать комплект в каталоге утвари"),EditorStyles.linkLabel))
                                UtensilGallery.ShowSet(label);
                        }else EditorGUILayout.LabelField(name,EditorStyles.wordWrappedMiniLabel);
                    }
                }
                foreach(var issue in plan.issues)EditorGUILayout.HelpBox(issue,MessageType.Warning);
            }
            EditorGUILayout.EndScrollView();
        }
        using var pane=new EditorGUILayout.VerticalScope();
        if(village==null){EditorGUILayout.HelpBox(error??"Нажмите «Построить»",MessageType.Info);return;}
        EditorGUI.BeginChangeCheck();
        mode=GUILayout.Toolbar(mode,Modes);
        if(mode>=4)rotation=EditorGUILayout.Slider("Поворот",rotation,0,360);
        routes=EditorGUILayout.Toggle("Пути и доступ",routes);
        if(EditorGUI.EndChangeCheck())ReleaseView();
        var area=GUILayoutUtility.GetRect(200,10000,200,10000,GUILayout.ExpandHeight(true));
        if(Event.current.type==EventType.Repaint){
            view??=EstatePreview.Draw(village,recipe.lot,mode,routes,rotation);
            GUI.DrawTexture(area,view,ScaleMode.ScaleToFit);
        }
        using var strip=new EditorGUILayout.HorizontalScope(GUILayout.Height(90));
        int start=Math.Min(recipe.lot/16*16,village.houses.Length-16);
        for(int i=start;i<start+16;i++){
            var rect=GUILayoutUtility.GetRect(20,1000,90,90);
            if(GUI.Button(rect,new GUIContent("",village.houses[i].estate.Title),EditorStyles.miniButton)){
                recipe.lot=i;ReleaseView();
            }
            if(Event.current.type==EventType.Repaint){
                EstatePreview.Thumbnail(village.houses[i],rect,i==recipe.lot);
                GUI.Label(new Rect(rect.x,rect.yMax-22,rect.width,18),i.ToString(),EditorStyles.centeredGreyMiniLabel);
            }
        }
    }
}
