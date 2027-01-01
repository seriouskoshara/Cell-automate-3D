using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;

// Both the window and the batch review render the actual part meshes.
internal sealed class ResidentPortrait : IDisposable
{
    readonly PreviewRenderUtility utility=new();
    readonly List<Mesh> meshes=new();
    readonly Material material=new(Shader.Find("Hidden/ResidentPortrait")) {hideFlags=HideFlags.HideAndDontSave};
    internal BlockModel source;
    internal int triangles;
    internal float height;
    Vector3 cameraOrigin;
    Quaternion cameraTurn;
    float halfSize;

    internal int Pick(Rect area,Vector2 point)
    {
        Vector2 delta=point-area.center;
        var offset=new Vector3(delta.x,-delta.y,0)*(2*halfSize/area.height);
        var ray=new Ray(cameraOrigin+cameraTurn*offset,cameraTurn*Vector3.forward);
        int hit=-1;
        float nearest=float.MaxValue;
        foreach(var b in source.blocks)
            if(b.Hit(ray,out float distance) && distance<nearest)
            {
                hit=b.materialId;
                nearest=distance;
            }
        return hit;
    }

    void Clear()
    {
        foreach(var m in meshes)Object.DestroyImmediate(m);
        meshes.Clear();
        triangles=0;
        ResidentModel.Release(source);
        source=null;
    }

    public void Dispose()
    {
        Clear();
        utility.Cleanup();
        Object.DestroyImmediate(material);
    }

    internal void Set(BlockModel model,float actualHeight)
    {
        Clear();
        source=model;
        height=actualHeight;
        foreach(int part in model.blocks.Select(b=>b.partId).Distinct())
        {
            var mesh=BlockModelMesh.Build(model,part,out _);
            if(!mesh)continue;
            mesh.hideFlags=HideFlags.HideAndDontSave;
            meshes.Add(mesh);
            triangles+=(int)mesh.GetIndexCount(0)/3;
        }
    }

    void Render(Rect rect,float yaw,float pitch,float zoom,Vector2 pan,bool face,float frameHeight)
    {
        var camera=utility.camera;
        camera.clearFlags=CameraClearFlags.SolidColor;
        camera.backgroundColor=new Color(.18f,.17f,.155f);
        camera.nearClipPlane=.1f;
        camera.farClipPlane=72;
        camera.orthographic=true;
        camera.aspect=rect.width/rect.height;
        camera.orthographicSize=Mathf.Max(face?2:frameHeight*.55f,(face?1.7f:3.6f)/camera.aspect)/zoom;
        var turn=Quaternion.Euler(pitch,yaw,0);
        var focus=Vector3.up*(face ? height-1.6f : frameHeight*.5f);
        var shift=new Vector3(-pan.x,pan.y,0)*(2*camera.orthographicSize/rect.height);
        camera.transform.SetPositionAndRotation(focus+turn*(shift+Vector3.back*32),turn);
        cameraOrigin=camera.transform.position;
        cameraTurn=turn;
        halfSize=camera.orthographicSize;
        foreach(var mesh in meshes)utility.DrawMesh(mesh,Matrix4x4.identity,material,0);
        utility.Render();
    }

    internal void Draw(Rect rect,float yaw,float pitch,float zoom,Vector2 pan,bool face)
    {
        utility.BeginPreview(rect,GUIStyle.none);
        // Fit all six bases to one frame. A change of stature moves the crown
        // while the soles stay on the same baseline.
        Render(rect,yaw,pitch,zoom,pan,face,Mathf.Max(14,height));
        GUI.DrawTexture(rect,utility.EndPreview(),ScaleMode.StretchToFill,false);
        if(!face && Mathf.Abs(pitch)<55)
        {
            float Project(float value)=>rect.center.y-(Quaternion.Inverse(cameraTurn)*
                (Vector3.up*value-cameraOrigin)).y*rect.height/(2*halfSize);
            float unit=Project(0)-Project(1);
            Color tint=new Color(.94f,.87f,.76f,.58f);
            for(int i=0;i<=Mathf.Max(14,height);i++)
            {
                float y=Project(i);
                if(y<rect.y+9 || y>rect.yMax-9)continue;
                EditorGUI.DrawRect(new Rect(rect.x+7,y,10,1),tint);
                if(unit>17 || i%2==0)GUI.Label(new Rect(rect.x+21,y-9,24,18),i.ToString(),EditorStyles.whiteMiniLabel);
            }
            float crown=Project(height);
            if(crown>rect.y && crown<rect.yMax)EditorGUI.DrawRect(new Rect(rect.x+5,crown,15,2),new Color(.97f,.61f,.28f));
        }
    }

    internal Texture2D Photo(int width,int pixels,float yaw,float pitch,bool face=false)
    {
        var rect=new Rect(0,0,width,pixels);
        utility.BeginStaticPreview(rect);
        Render(rect,yaw,pitch,1,default,face,height);
        return utility.EndStaticPreview();
    }
}

public partial class BlockModelWindow
{
    static readonly string[] studioPages={ "1  Модель", "2  Суставы", "3  Анимация", "4  Меши", "5  Игра", "6  Движение", "7  Петли", "8  Ткань", "9  Персонаж" };
    [SerializeField] WorldController characterWorld;
    [SerializeField] ResidentLook appearance;
    [SerializeField] int rosterSeed=777,characterId=8,characterAge=64,variant;
    [SerializeField] bool initializedLook;
    [SerializeField] int pinned;
    ResidentRoster.Entry[] roster=Array.Empty<ResidentRoster.Entry>();
    string[] rosterNames;
    int rosterIndex;
    readonly int[] previewLevels=new int[Enum.GetValues(typeof(Mutation)).Length];
    static readonly MorphBinding[] standardBindings=MorphBinding.Default();
    MorphBinding[] PreviewBindings=>characterWorld ? characterWorld.evolution.appearance??standardBindings : standardBindings;
    int sectionAxis=2,sectionPlane=4;
    ResidentModel.View bodyView;
    string rosterError,characterHint;
    Vector2 characterScroll,portraitPan;
    float portraitYaw=204,portraitPitch=8,portraitZoom=1;
    bool portraitFace,sectionReverse,redrawPortrait=true,showBindings;
    ResidentPortrait portrait;
    readonly ResidentSection section=new();

    [MenuItem("Tools/Cell Automate 3D/Генератор персонажей")]
    internal static void OpenCharacters()=>GetWindow<BlockModelWindow>("Модели").EnterCharacters();

    void EnterCharacters()
    {
        EndStroke();
        ReleaseMeshes();
        ResetFurniturePreview();
        playing=furniturePicking=false;
        studio=8;
        InitLook();
        Repaint();
    }

    void InitLook()
    {
        if(initializedLook)return;
        initializedLook=true;
        characterWorld=Object.FindAnyObjectByType<WorldController>();
        rosterSeed=ResidentRoster.Seed(characterWorld);
        appearance=ResidentLook.Generate(rosterSeed,characterId,ResidentLook.Build.М2,characterAge);
        appearance.beard=ResidentLook.Beard.Окладистая;
        appearance.top=ResidentLook.Top.Куртка;
        appearance.upper=ResidentLook.Fabric.Синий;
    }

    void ReleasePortrait()
    {
        portrait?.Dispose();
        portrait=null;
        redrawPortrait=true;
    }

    void ChooseResident(int index)
    {
        rosterIndex=index;
        variant=pinned=0;
        Array.Clear(previewLevels,0,previewLevels.Length);
        selectedPreset=null;
        if(index>0)
        {
            var r=roster[index-1];
            appearance=r.look;
            characterAge=r.age;
            characterId=r.id;
            pinned=15;
        }
        characterHint=null;
        redrawPortrait=true;
        GUI.FocusControl(null);
    }

    void LoadRoster(int preferred=-1)
    {
        rosterIndex=0;
        rosterNames=null;
        rosterError=null;
        var lib=characterWorld && characterWorld.library ? characterWorld.library :
            AssetDatabase.LoadAssetAtPath<MaterialLibrary>("Assets/MaterialLibrary.asset");
        try
        {
            roster=ResidentRoster.Read(characterWorld,rosterSeed,lib);
            rosterNames=new[]{"Свободная сборка"}.Concat(roster.Select(r=>
                (r.id==0?"Игрок · ":"")+$"Двор {r.lot} · {r.name} · {r.age}"+(r.assigned?" ✦":""))).ToArray();
            int i=Array.FindIndex(roster,r=>preferred<0 ? r.name=="Василий" : r.id==preferred);
            ChooseResident(i<0?Math.Min(roster.Length,1):i+1);
            if(roster.Length==0)rosterError="В этой деревне нет жителей";
        }
        catch(Exception ex){rosterError=ex.Message;}
    }

    void Assign(bool remove)
    {
        var data=characterWorld.villageCatalog;
        Undo.RecordObject(characterWorld,"Облик жителя");
        var list=new List<ResidentAssignment>(data.appearances??Array.Empty<ResidentAssignment>());
        list.RemoveAll(a=>a.Matches(rosterSeed,characterId,data.controlStreet));
        if(!remove)list.Add(new ResidentAssignment{seed=rosterSeed,id=characterId,
            controlStreet=data.controlStreet,look=appearance});
        data.appearances=list.ToArray();
        EditorUtility.SetDirty(characterWorld);
        PrefabUtility.RecordPrefabInstancePropertyModifications(characterWorld);
        LoadRoster(characterId);
        ShowNotification(new GUIContent("Сохраните сцену для следующей генерации"));
    }

    void Reroll()
    {
        var next=ResidentLook.Generate(rosterSeed,characterId,appearance.build,characterAge,
            rosterIndex>0?roster[rosterIndex-1].role:null,++variant);
        next.heightOffset=appearance.heightOffset;
        next.shoulders=appearance.shoulders;next.hips=appearance.hips;
        next.muscle=appearance.muscle;next.fat=appearance.fat;
        bool Locked(int i)=>(pinned&(1<<i))!=0;
        if(Locked(0))next.eyes=appearance.eyes;
        if(Locked(1))next.nose=appearance.nose;
        if(Locked(2))next.ears=appearance.ears;
        if(Locked(3))next.jaw=appearance.jaw;
        if(Locked(4))next.hair=appearance.hair;
        if(Locked(5))next.beard=appearance.beard;
        if(Locked(6))next.tone=appearance.tone;
        if(Locked(7))next.hat=appearance.hat;
        if(Locked(8))next.top=appearance.top;
        if(Locked(9))next.upper=appearance.upper;
        if(Locked(10))next.bottom=appearance.bottom;
        if(Locked(11))next.lower=appearance.lower;
        appearance=next;
        redrawPortrait=true;
    }

    void Slot<T>(string label,ref T value,int slot) where T:Enum
    {
        using var row=new EditorGUILayout.HorizontalScope();
        value=(T)EditorGUILayout.EnumPopup(label,value);
        int mask=1<<slot;
        bool hold=GUILayout.Toggle((pinned&mask)!=0,new GUIContent("","Закрепить при смене варианта"),GUILayout.Width(17));
        pinned=hold?pinned|mask:pinned&~mask;
    }

    ResidentPreset selectedPreset;

    void CharacterControls()
    {
        EditorGUIUtility.labelWidth=110;
        EditorGUI.BeginChangeCheck();
        var owner=(WorldController)EditorGUILayout.ObjectField("Мир",characterWorld,typeof(WorldController),true);
        if(owner!=characterWorld)
        {
            characterWorld=owner;
            rosterSeed=ResidentRoster.Seed(owner);
        }
        using(new EditorGUILayout.HorizontalScope())
        {
            rosterSeed=EditorGUILayout.DelayedIntField("Семя деревни",rosterSeed);
            if(EditorGUI.EndChangeCheck())
            {
                rosterNames=null;
                ChooseResident(0);
            }
            if(GUILayout.Button("Загрузить",GUILayout.Width(90)))LoadRoster();
        }
        if(!string.IsNullOrEmpty(rosterError))EditorGUILayout.HelpBox(rosterError,MessageType.Warning);
        if(rosterNames!=null)
        {
            int index=EditorGUILayout.Popup(rosterIndex,rosterNames);
            if(index!=rosterIndex)ChooseResident(index);
        }
        if(rosterIndex>0)
        {
            var r=roster[rosterIndex-1];
            GUILayout.Label($"{r.occupation} · {r.origin} · №{r.id}",EditorStyles.wordWrappedLabel);
            if(!string.IsNullOrWhiteSpace(r.activity))GUILayout.Label(r.activity,EditorStyles.wordWrappedMiniLabel);
            if(!string.IsNullOrEmpty(r.parents))GUILayout.Label("Родители — "+r.parents,EditorStyles.wordWrappedMiniLabel);
            using(new EditorGUI.DisabledScope(!characterWorld || Application.isPlaying || appearance.build!=r.look.build))
            using(new EditorGUILayout.HorizontalScope())
            {
                if(GUILayout.Button("Закрепить за жителем"))Assign(false);
                if(r.assigned && GUILayout.Button("Сбросить"))Assign(true);
            }
            if(!characterWorld)EditorGUILayout.HelpBox("Чтобы закрепить облик, выберите мир сцены.",MessageType.Info);
            else if(characterWorld.randomSeed || characterWorld.seed!=rosterSeed)
                EditorGUILayout.HelpBox("Для повтора укажите это семя у мира и отключите Random Seed.",MessageType.Info);
            if(GUILayout.Button("Продолжить в свободной сборке"))ChooseResident(0);
        }
        else
        {
            EditorGUI.BeginChangeCheck();
            characterId=EditorGUILayout.DelayedIntField("Номер жителя",characterId);
            characterAge=EditorGUILayout.IntSlider("Возраст",characterAge,18,99);
            if(EditorGUI.EndChangeCheck())
            {
                appearance=ResidentLook.Generate(rosterSeed,characterId,appearance.build,characterAge);
                variant=pinned=0;
            }
        }

        GUILayout.Space(4);
        GUILayout.Label("Телосложение",EditorStyles.boldLabel);
        using(new EditorGUI.DisabledScope(rosterIndex>0))
        {
            int sex=GUILayout.Toolbar(appearance.Woman?1:0,new[]{"Мужчина","Женщина"});
            int size=GUILayout.Toolbar((int)appearance.build%3,new[]{"1 · малый","2 · средний","3 · крупный"});
            var build=(ResidentLook.Build)(sex*3+size);
            if(build!=appearance.build)
            {
                int offset=appearance.heightOffset;
                appearance=ResidentLook.Generate(rosterSeed,characterId,build,characterAge);
                appearance.heightOffset=offset;
                variant=pinned=0;
            }
        }
        appearance.heightOffset=EditorGUILayout.IntSlider("Рост, шаг 1/16",appearance.heightOffset,-5,5);
        appearance.shoulders=EditorGUILayout.IntSlider("Ширина плеч, %",appearance.shoulders,-12,12);
        appearance.hips=EditorGUILayout.IntSlider("Ширина таза, %",appearance.hips,-12,12);
        appearance.muscle=EditorGUILayout.IntSlider("Мускулатура, %",appearance.muscle,-15,15);
        appearance.fat=EditorGUILayout.IntSlider("Жировой слой, %",appearance.fat,-30,60);
        var saved=(ResidentPreset)EditorGUILayout.ObjectField("Загрузить облик",selectedPreset,typeof(ResidentPreset),false);
        if(saved!=selectedPreset)
        {
            selectedPreset=saved;
            if(saved)
            {
                if(rosterIndex>0 && saved.look.build!=appearance.build)ChooseResident(0);
                appearance=saved.look;
            }
        }
        using(new EditorGUILayout.HorizontalScope())
        {
            if(GUILayout.Button("Другой вариант"))Reroll();
            if(GUILayout.Button("Снять фиксацию"))pinned=0;
        }
        using(new EditorGUILayout.HorizontalScope())
        {
            GUILayout.Label("Лицо",EditorStyles.boldLabel);
            GUILayout.FlexibleSpace();
            GUILayout.Label("Закрепить",EditorStyles.miniLabel);
        }
        Slot("Посадка глаз",ref appearance.eyes,0);
        Slot("Нос",ref appearance.nose,1);
        Slot("Уши",ref appearance.ears,2);
        Slot("Челюсть",ref appearance.jaw,3);
        GUILayout.Label("Волосы",EditorStyles.boldLabel);
        Slot("Причёска",ref appearance.hair,4);
        Slot("Борода",ref appearance.beard,5);
        Slot("Цвет",ref appearance.tone,6);
        GUILayout.Label("Одежда",EditorStyles.boldLabel);
        Slot("Головной убор",ref appearance.hat,7);
        Slot("Верх",ref appearance.top,8);
        Slot("Цвет верха",ref appearance.upper,9);
        Slot("Низ",ref appearance.bottom,10);
        Slot("Цвет низа",ref appearance.lower,11);

        GUILayout.Space(5);
        GUILayout.Label("Примерка мутаций",EditorStyles.boldLabel);
        foreach(var mutation in PreviewBindings.Select(b=>b.source).Distinct())
        {
            int id=(int)mutation;
            previewLevels[id]=EditorGUILayout.IntSlider(mutation.ToString(),previewLevels[id],0,6);
        }
        var m=PreviewMorph();
        GUILayout.Label($"Корпус +{m.torso*.1f:0.#}%   Лёгкие +{m.lungs*.1f:0.#}%\nНоги +{m.legs*.1f:0.#}%   Длина +{m.extra}/16",EditorStyles.wordWrappedLabel);
        if(characterWorld)
        {
            showBindings=EditorGUILayout.Foldout(showBindings,"Привязки в настройках мира",true);
            if(showBindings)
            {
                using var settings=new SerializedObject(characterWorld);
                using var disabled=new EditorGUI.DisabledScope(Application.isPlaying);
                using var indent=new EditorGUI.IndentLevelScope();
                EditorGUILayout.PropertyField(settings.FindProperty("evolution.appearance"),new GUIContent("За уровень, ‰"),true);
                if(settings.ApplyModifiedProperties())redrawPortrait=true;
            }
        }
        if(bodyView==ResidentModel.View.Срез && portrait?.source)
        {
            GUILayout.Label("Остаток по объёму",EditorStyles.boldLabel);
            for(int i=55;i<portrait.source.library.materials.Count;i++)
            {
                if(section.total[i]==0)continue;
                var entry=portrait.source.library.materials[i];
                var rect=EditorGUILayout.GetControlRect();
                EditorGUI.DrawRect(new Rect(rect.x,rect.y+4,10,10),entry.color);
                rect.xMin+=16;
                EditorGUI.LabelField(rect,i<=66?entry.name.Substring(0,entry.name.LastIndexOf(' ')):entry.name,
                    (100f*section.retained[i]/section.total[i]).ToString("0.#")+" %");
            }
        }
    }

    ResidentMorph PreviewMorph()=>ResidentMorph.Preview(appearance,PreviewBindings,key=>previewLevels[(int)key]);

    BlockModel CreatePreview(ResidentModel.View view)
    {
        var template=characterWorld && characterWorld.playerModel ? characterWorld.playerModel :
            AssetDatabase.LoadAssetAtPath<BlockModel>("Assets/Механик 3.asset");
        var result=ResidentModel.Create(appearance,PreviewMorph(),template,view,sectionPlane,sectionAxis,section,sectionReverse);
        var grip=result.rig.MainPoint(result);
        if(grip!=null)grip.mounted=null;
        return result;
    }

    void SaveCharacter(bool recipe)
    {
        string title=recipe?"Облик":"Модель";
        string who=rosterIndex>0?roster[rosterIndex-1].name:appearance.build.ToString();
        string path=EditorUtility.SaveFilePanelInProject("Сохранить "+title.ToLower(),title+" "+who,"asset","");
        if(string.IsNullOrEmpty(path))return;
        path=AssetDatabase.GenerateUniqueAssetPath(path);
        if(recipe)
        {
            var item=CreateInstance<ResidentPreset>();
            item.look=appearance;
            AssetDatabase.CreateAsset(item,path);
            selectedPreset=item;
        }
        else
        {
            var asset=CreatePreview(bodyView);
            StoreCharacter(asset,path);
            model=asset;
            studio=tool=0;
            ReleasePortrait();
            ClearSelection();
            ResetVisibility();
            angles.Clear();
            point=null;
            activePart=0;
            guestModel=null;
            placingPoint=pickingPivot=false;
            Frame();
            yaw=204;
            pitch=8;
        }
        EditorGUIUtility.PingObject(AssetDatabase.LoadMainAssetAtPath(path));
        Repaint();
    }

    internal static void StoreCharacter(BlockModel asset,string path)
    {
        AssetDatabase.CreateAsset(asset,path);
        AssetDatabase.AddObjectToAsset(asset.library,asset);
        EditorUtility.SetDirty(asset);
        AssetDatabase.SaveAssetIfDirty(asset);
    }

    void FramePortrait(float horizontal,float vertical,bool face=false)
    {
        portraitYaw=horizontal;
        portraitPitch=vertical;
        portraitFace=face;
        portraitPan=default;
        portraitZoom=1;
    }

    string MaterialHint(int id)
    {
        if(id<=0)return null;
        var name=portrait.source.library.materials[id].name;
        if(id<=66 && name.LastIndexOf(' ')>0)name=name.Substring(0,name.LastIndexOf(' '));
        string part=id switch
        {
            <12=>$"{name} · {appearance.nose} нос · {appearance.eyes.ToString().ToLower()} посадка глаз",
            <19=>$"{appearance.hair} · {appearance.tone} · борода — {appearance.beard.ToString().ToLower()}",
            <26=>$"{appearance.top} · {appearance.upper}",
            <32=>$"{appearance.hat}",
            <39=>$"{appearance.bottom} · {appearance.lower}",
            >=46 and <=50 when appearance.hat==ResidentLook.Hat.Косынка=>"Хлопок · косынка и отделка",
            _=>name
        };
        if(id>=55 && bodyView==ResidentModel.View.Срез && section.total[id]>0)
            return $"{part} · осталось {section.retained[id]} из {section.total[id]} долей объёма";
        if(rosterIndex<=0)return part;
        var person=roster[rosterIndex-1];
        if(appearance.Equals(person.look) && person.assigned)return part+" · закреплено за жителем";
        if(id<12 && !string.IsNullOrEmpty(person.parents))return part+" · родня — "+person.parents;
        if(id>=19 && id<26 && appearance.top==person.look.top && variant==0)
            return part+" · "+person.name+" · "+person.occupation;
        return part;
    }

    void CharacterPage()
    {
        InitLook();
        int page=GUI.Toolbar(new Rect(8,39,position.width-16,26),8,studioPages);
        if(page!=8)
        {
            studio=page;
            tool=page==0?0:page>=6?5:4;
            ReleasePortrait();
            if(model)Frame();
            Repaint();
            return;
        }
        GUILayout.BeginArea(new Rect(8,6,position.width-16,26));
        GUILayout.BeginHorizontal();
        GUILayout.Label("Жители деревни",EditorStyles.boldLabel,GUILayout.Width(135));
        if(GUILayout.Button("Сохранить облик",GUILayout.Width(155)))SaveCharacter(true);
        using(new EditorGUI.DisabledScope(portrait==null || !portrait.source || portrait.source.blocks.Count==0))
            if(GUILayout.Button(bodyView==ResidentModel.View.Внешность?"Создать копию модели":"Копия видимой части",GUILayout.Width(185)))SaveCharacter(false);
        GUILayout.FlexibleSpace();
        if(GUILayout.Button("Справка",GUILayout.Width(88)))BlockModelGuide.OpenAt(15);
        GUILayout.EndHorizontal();
        GUILayout.EndArea();
        if(studio!=8)return;

        float left=Mathf.Clamp(position.width*.305f,318,365);
        EditorGUI.BeginChangeCheck();
        GUILayout.BeginArea(new Rect(8,74,left-12,position.height-82));
        characterScroll=GUILayout.BeginScrollView(characterScroll);
        CharacterControls();
        GUILayout.EndScrollView();
        GUILayout.EndArea();
        var area=new Rect(left+4,74,position.width-left-12,position.height-82);
        var view=(ResidentModel.View)GUI.Toolbar(new Rect(area.x,area.y,area.width,24),(int)bodyView,Enum.GetNames(typeof(ResidentModel.View)));
        if(view!=bodyView)
        {
            bodyView=view;
            FramePortrait(view==ResidentModel.View.Срез?180:204,view==ResidentModel.View.Срез?0:8);
            sectionAxis=2;sectionPlane=4;sectionReverse=false;
        }
        area.yMin+=30;
        if(bodyView==ResidentModel.View.Срез)
        {
            int axis=GUI.Toolbar(new Rect(area.x,area.y,105,22),sectionAxis,new[]{"X","Y","Z"});
            bool flip=GUI.Toggle(new Rect(area.xMax-112,area.y+2,112,22),sectionReverse,"Обратная");
            if(axis!=sectionAxis || flip!=sectionReverse)
            {
                if(axis!=sectionAxis)sectionPlane=axis==1?appearance.Height*2/3:0;
                sectionAxis=axis;sectionReverse=flip;
                FramePortrait(axis==0?(flip?90:270):(flip?0:180),axis==1?(flip?-90:90):0);
            }
            int limit=axis==1?appearance.Height+PreviewMorph().extra:axis==0?64:40;
            sectionPlane=EditorGUI.IntSlider(new Rect(area.x+114,area.y+2,area.width-237,22),sectionPlane,axis==1?0:-limit,limit);
            area.yMin+=28;
        }
        if(EditorGUI.EndChangeCheck()){redrawPortrait=true;characterHint=null;}
        float w=area.width/5;
        string[] poses={"Общий","Анфас","Профиль","Лицо","Сверху"};
        for(int i=0;i<5;i++)
            if(GUI.Button(new Rect(area.x+i*w,area.y,w-2,21),poses[i]))
                FramePortrait(i==0?204:i==2?270:180,i==4?90:i==0?8:0,i==3);
        area.yMin+=26;
        area.yMax-=49;
        var ev=Event.current;
        if(area.Contains(ev.mousePosition))
        {
            if(ev.type==EventType.MouseDown && ev.button==0 && portrait?.source)
            {
                characterHint=MaterialHint(portrait.Pick(area,ev.mousePosition));
                Repaint();
            }
            if(ev.type==EventType.ScrollWheel)
            {
                portraitZoom=Mathf.Clamp(portraitZoom*Mathf.Exp(-ev.delta.y*.045f),.5f,10);
                ev.Use();Repaint();
            }
            if(ev.type==EventType.MouseDrag)
            {
                if(ev.button==2)portraitPan+=ev.delta;
                else
                {
                    portraitYaw+=ev.delta.x*.55f;
                    portraitPitch=Mathf.Clamp(portraitPitch+ev.delta.y*.55f,-90,90);
                }
                ev.Use();Repaint();
            }
        }
        if(ev.type!=EventType.Repaint)return;
        portrait??=new ResidentPortrait();
        if(redrawPortrait)
        {
            portrait.Set(CreatePreview(bodyView),(appearance.Height+PreviewMorph().extra)/16f);
            redrawPortrait=false;
        }
        portrait.Draw(area,portraitYaw,portraitPitch,portraitZoom,portraitPan,portraitFace);
        GUI.Label(new Rect(area.x,area.yMax+3,area.width,20),
            $"{appearance.build}   ·   Рост {portrait.height:0.####} кл.   ·   Блоков {portrait.source.blocks.Count:N0}   ·   Треугольников {portrait.triangles:N0}",EditorStyles.boldLabel);
        GUI.Label(new Rect(area.x,area.yMax+24,area.width,22),characterHint??"ЛКМ — деталь    •    ПКМ — вращение    •    СКМ — сдвиг    •    Колесо — масштаб",EditorStyles.miniLabel);
    }
}
