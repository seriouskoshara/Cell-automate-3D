using System;
using System.Collections.Generic;

// Нет зависимости от сцены. Поля DTO совместимы с JsonUtility.
namespace VillageAppearance
{
    [Serializable]
    public struct Binding
    {
        public string source, target;
        public int perLevel;
    }

    [Serializable]
    public sealed class Rules
    {
        public Binding[] rules;
    }

    [Serializable]
    public struct Change
    {
        public string target;
        public int permille;
    }

    [Serializable]
    public sealed class BodyMessage
    {
        public int version, actorId, revision;
        public Change[] changes;
    }

    [Flags]
    public enum Rebuild
    {
        None=0, Torso=1, Lungs=2, Legs=4, Joints=8, Clothes=16, Bounds=32
    }

    public sealed class BodyShape
    {
        static readonly string[] Names={"torso.girth","lungs.volume","legs.girth","legs.length"};
        public static string Channel(int index)=>Names[index];
        static readonly Rebuild[] Affected={
            Rebuild.Torso | Rebuild.Joints | Rebuild.Clothes | Rebuild.Bounds,
            Rebuild.Lungs,
            Rebuild.Legs | Rebuild.Clothes | Rebuild.Bounds,
            Rebuild.Legs | Rebuild.Joints | Rebuild.Clothes | Rebuild.Bounds
        };

        // Считает целевой результат относительно исходной основы, включая нули.
        public static BodyMessage Describe(int actorId,int revision,Rules rules,Func<string,int> level)
        {
            if(revision<0 || rules?.rules==null || level==null) throw new ArgumentException();
            var totals=new Change[Names.Length];
            for(int i=0;i<Names.Length;i++) totals[i].target=Names[i];
            foreach(var rule in rules.rules)
            {
                int i=Array.IndexOf(Names,rule.target);
                if(i<0 || string.IsNullOrEmpty(rule.source)) throw new ArgumentException("Некорректная привязка");
                int n=level(rule.source);
                if(n<0) throw new ArgumentOutOfRangeException(nameof(level));
                checked { totals[i].permille+=rule.perLevel*n; }
            }
            return new BodyMessage {version=1,actorId=actorId,revision=revision,changes=totals};
        }

        public readonly int ActorId;
        public int Revision { get; private set; } = -1;
        public Rebuild Pending { get; private set; }
        int[] values=new int[Names.Length];

        public BodyShape(int actorId) { ActorId=actorId; }
        public int Permille(string target)
        {
            int index=Array.IndexOf(Names,target);
            if(index<0) throw new ArgumentException(nameof(target));
            return values[index];
        }

        // true означает принятие новой ревизии. Для отложенной сборки используем Pending.
        public bool Accept(BodyMessage message)
        {
            if(message==null || message.version!=1 || message.actorId!=ActorId || message.revision<0)
                throw new ArgumentException("Неверная версия или адрес");
            if(message.revision<Revision) return false;
            if(message.changes==null || message.changes.Length!=Names.Length)
                throw new ArgumentException("Неполный снимок");
            var next=new int[Names.Length];
            int seen=0;
            var changed=Rebuild.None;
            foreach(var c in message.changes)
            {
                int i=Array.IndexOf(Names,c.target);
                if(i<0 || (seen & (1<<i))!=0 || c.permille<=-1000)
                    throw new ArgumentException("Ошибка канала "+c.target);
                seen|=1<<i;
                next[i]=c.permille;
                if(values[i]!=next[i]) changed|=Affected[i];
            }
            if(message.revision==Revision)
            {
                if(changed!=Rebuild.None) throw new InvalidOperationException("Конфликт ревизий");
                return false;
            }
            values=next;
            Pending|=changed;
            Revision=message.revision;
            return true;
        }

        public void Built(int revision)
        {
            if(revision==Revision) Pending=Rebuild.None;
        }
    }
}
