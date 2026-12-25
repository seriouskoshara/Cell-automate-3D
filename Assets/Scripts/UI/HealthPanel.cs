using UnityEngine;

// IMGUI читает только снимок профилей и состояние персонажей. Команды забирает следующий Update.
internal sealed class HealthPanel
{
    bool expanded, help, toggle, reset, clean, hasEnemy, enemyTarget;
    float previousHP, flash;
    byte apply;
    string note;
    GUIStyle text, title, guide;
    static readonly Color green = new Color(.32f,.85f,.63f);
    static readonly Color red = new Color(1,.38f,.26f);

    internal void Apply(ActorCombat combat,PlayerController player,SurfaceCatalog catalog)
    {
        if (player.life.HP < previousHP) flash = .25f;
        previousHP = player.life.HP;
        flash = Mathf.Max(0,flash-Time.deltaTime);
        if (reset) combat.Respawn();
        else if (toggle) combat.ToggleEnemy();
        var target = enemyTarget ? combat.Enemy : player;
        if (target != null && !target.life.Dead)
        {
            if (clean) target.life.surface.Clear();
            if (apply > 0) target.life.surface.Apply(apply,.5f,catalog);
        }
        apply = 0;
        toggle = reset = clean = false;
        hasEnemy = combat.Enemy != null;
        if (!hasEnemy) enemyTarget = false;
        note = combat.message;
    }

    internal void Controls(byte id,SurfaceCatalog catalog)
    {
        if (catalog == null) return;
        expanded = GUILayout.Toggle(expanded, expanded ? "▼  Здоровье и эффекты" : "▶  Здоровье и эффекты  •  Справка","button");
        if (!expanded) return;
        if (GUILayout.Button(hasEnemy ? "Убрать противника" : "Вызвать противника")) toggle = true;
        if (!string.IsNullOrEmpty(note)) GUILayout.Label(note);
        if (hasEnemy) enemyTarget = GUILayout.Toolbar(enemyTarget ? 1 : 0,new[]{"На себя","На противника"}) == 1;
        if (id > 0 && id < catalog.profiles.Length)
        {
            var role = catalog.profiles[id].role;
            if (role == SurfaceRole.None || role == SurfaceRole.Smoke)
                GUILayout.Label(catalog.names[id]+" • не наносится на слой");
            else if (GUILayout.Button("Нанести 50%  •  "+catalog.names[id])) apply = id;
        }
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Очистить слой")) clean = true;
        if (GUILayout.Button("На старт  (T)")) reset = true;
        GUILayout.EndHorizontal();
        help = GUILayout.Toggle(help,"Как это работает","button");
        if (!help) return;
        guide ??= new GUIStyle(GUI.skin.label) { wordWrap = true, richText = true, padding = new RectOffset(6,6,6,6) };
        GUILayout.Label(
            "<b>Проверка за минуту</b>\nВыберите Oil в палитре ниже и нажмите «Нанести 50%». Затем нанесите Fire. Следите за HP и скоростью справа. Нанесите Water или войдите в воду. Повторите с Water и Ice.\n\n"+
            "<b>Покрытие</b>\nУ каждого вещества своя шкала. Чем больше вещества, тем сильнее эффект. Вода и масло замедляют. Масло усиливает и продлевает горение. Вода гасит огонь и смывает масло и грязь. Мокрые ноги на земле собирают грязь. Лёд замораживает воду на теле, затем оттаивает. Песок помогает тушить огонь.\n\n"+
            "<b>Опасности</b>\nГорение передаётся при касании и поджигает дерево. Следите за воздухом под водой и в дыму. Опасны падение, удар предмета, осколки и собственный взрыв. На нуле HP нажмите T. Мир сохранится, противник исчезнет.\n\n"+
            "<b>Тренировка</b>\nВыйдите на ровную площадку. Вызовите противника, выберите цель для нанесения. F включает оружие, ЛКМ стреляет, G открывает мастерскую. Цель идёт напрямик и бьёт вблизи. Пробел ставит бой на паузу. Перед правкой карт включите паузу.\n\n"+
            "<b>Настройка</b>\nВ редакторе материалов откройте «Воздействие на персонажа». Скорости заданы в долях покрытия за секунду, штрафы и урон действуют при 100%. В конструкторе реакций можно отключить пару для слоя.",guide);
    }

    static void Fill(Rect area,Color color)
    {
        var old = GUI.color;
        GUI.color = color;
        GUI.DrawTexture(area,Texture2D.whiteTexture);
        GUI.color = old;
    }

    internal static void Death(ActorLife life)
    {
        var panel = new Rect((Screen.width-324)*.5f,Screen.height*.58f,324,72);
        Fill(panel,new Color(.16f,.04f,.04f,.95f));
        GUI.Label(panel,"Вы погибли\n"+life.Last.source+"\nT  •  вернуться на старт",GUI.skin.box);
    }

    internal void Draw(PlayerController player,ActorCombat combat,SurfaceCatalog c,Camera camera)
    {
        if (c == null || Event.current.type != EventType.Repaint) return;
        text ??= new GUIStyle(GUI.skin.label) { fontSize = 13, normal = { textColor = Color.white }, clipping = TextClipping.Clip };
        title ??= new GUIStyle(text) { fontStyle = FontStyle.Bold };
        var life = player.life;
        if (flash > 0 && !life.Dead)
        {
            var edge = new Color(1,.16f,.08f,flash*2.5f);
            Fill(new Rect(0,0,Screen.width,5),edge);
            Fill(new Rect(0,Screen.height-5,Screen.width,5),edge);
            Fill(new Rect(0,0,5,Screen.height),edge);
            Fill(new Rect(Screen.width-5,0,5,Screen.height),edge);
        }
        float x = Screen.width-256;
        float y = 16;
        void Line(string message,Color tint,bool bold = false)
        {
            Fill(new Rect(x,y,240,23),new Color(.035f,.055f,.08f,.93f));
            var style = bold ? title : text;
            style.normal.textColor = tint;
            GUI.Label(new Rect(x+8,y+1,224,21),message,style);
            y += 23;
        }
        void State(ActorLife actor,string label,Color color)
        {
            Line($"{label}    {Mathf.CeilToInt(actor.HP)} / {actor.Max:0} HP",color,true);
            Fill(new Rect(x,y,240,4),Color.black);
            Fill(new Rect(x,y,240*actor.HP/actor.Max,4),color);
            y += 4;
            if (actor.breath < ActorLife.BreathTime) Line($"Воздух   {actor.breath:0.0} с",Color.cyan);
            var layer = actor.surface;
            if (layer.steam > .01f) Line("Вода испаряется",Color.cyan);
            for (int i = 1; i < c.profiles.Length; i++)
            {
                if (layer[i] < .005f || c.profiles[i].role is SurfaceRole.Dirt or SurfaceRole.Ice or SurfaceRole.Sand) continue;
                Line($"{c.names[i]}   {layer[i]*100:0}%",i == c.fire ? red : Color.white);
            }
            if (layer.Walk < .999f || layer.Jump < .999f)
                Line($"Ход {layer.Walk:P0}    Прыжок {layer.Jump:P0}",Color.yellow);
            if (layer.Reload < .999f) Line($"Темп перезарядки   {layer.Reload:P0}",Color.yellow);
        }
        State(life,"Вы",life.HP > life.Max*.3f ? green : red);
        if (life.HP < life.Max && !life.Dead) Line("Последний урон • "+life.Last.source,red);
        if (life.Dead) Death(life);
        var foe = combat.Enemy;
        if (foe == null) return;
        y += 8;
        State(foe.life,"Противник",red);
        var screen = camera.WorldToScreenPoint(foe.pos+Vector3.up*foe.height);
        if (screen.z <= 0) return;
        var bar = new Rect(screen.x-35,Screen.height-screen.y-14,70,6);
        Fill(bar,Color.black);
        bar.width *= foe.life.HP/foe.life.Max;
        Fill(bar,red);
    }
}
