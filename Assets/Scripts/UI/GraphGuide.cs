using System;
using UnityEngine;
using K=GunGraph.Kind;
using P=GunGraph.Port;
using static XenoKit;

// Индекс категории один и тот же в каталоге, стопках и сборщике.
// Номер колонки и порядок быстрого перехода зависят от раскладки экрана.
internal static class GraphGuide
{
    static readonly Color[] palette={
        Rgb(0x5DD5FF), // Форма
        Rgb(0xFFB660), // Траектория
        Rgb(0xFF806B), // Действия
        Rgb(0xC897FF), // Условия
        Rgb(0x7EDD85), // Материя
        Rgb(0x82A2FF), // Изменение формы
        Rgb(0xF5D672), // Распределение
        Rgb(0xBCE469), // Характеристики
        Rgb(0xFF83C6), // Силовые поля
        Rgb(0x66E3C5), // Время
        Rgb(0xFF9050), // Операторы
        Rgb(0xE98BFF), // Управление
        Rgb(0xFF738E), // События
        Rgb(0x41E6E7), // Фильтры
        Rgb(0xA6C8FF), // Датчики
        Rgb(0xABA0FF), // Память
        Rgb(0xF4ED9D)  // Математика
    };
    internal static Color Hue(int category)=>palette[category];
    internal static Color Hue(K k)=>Hue(GunGraph.Family(k));
    internal static string Title(K k)=>GunGraph.Families[GunGraph.Family(k)];

    // У некоторых типов несколько источников. Первыми предлагаем простые карты.
    internal static int FirstFamily(P type)=>GunGraph.Family(type switch
    {
        P.Signal=>K.Trigger,P.Shape=>K.Ball,P.Options=>K.Power,P.Material=>K.Water,
        P.Test=>K.Greater,P.Number=>K.Number,P.Filter=>K.Filter,P.Distribution=>K.Filling,
        P.Sample=>K.Sample,P.Projectile=>K.Launch,P.Point=>K.Move,P.Direction=>K.Direction,
        P.Body=>K.Compress,
        _=>throw new ArgumentOutOfRangeException(nameof(type))
    });

    internal readonly struct Query
    {
        const StringComparison Ignore=StringComparison.OrdinalIgnoreCase;
        readonly string word;
        internal readonly P type;
        internal Query(string text)
        {
            word=text.Trim();
            type=P.None;
            if(word.Length==0)return;
            for(P p=P.Signal;p<=P.Body;p++)
                if(word.Equals(GunGraph.PortName(p),Ignore)){type=p;return;}
            // Сохраняем поиск по прежним надписям разъёмов.
            if(word.Equals("Материал",Ignore))type=P.Material;
            else if(word.Equals("Параметры",Ignore))type=P.Options;
            else if(word.Equals("Раскладка",Ignore))type=P.Distribution;
            else if(word.Equals("Да/нет",Ignore))type=P.Test;
        }
        internal int Rank(K k,string name,string hint,bool byInput=false)
        {
            if(word.Length==0)return 0;
            var d=GunGraph.Schema(k);
            var ports=byInput?d.inputs:d.outputs;
            if(type!=P.None && Array.IndexOf(ports,type)<0)return -1;
            if(name.Equals(word,Ignore))return 0;
            if(type!=P.None)return 1;
            if(name.IndexOf(word,Ignore)>=0)return 1;
            if(Title(k).IndexOf(word,Ignore)>=0)return 2;
            foreach(var p in ports)if(GunGraph.PortName(p).IndexOf(word,Ignore)>=0)return 2;
            return hint!=null && hint.IndexOf(word,Ignore)>=0?3:-1;
        }
    }
}
