using System;
using VillageAppearance;

// Для той же сборки, что и VillagePopulation. Вызов после Stats(c) до Divide().
// При загрузке и создании потомка повторно строим снимок по списку traits.
internal sealed partial class VillagePopulation
{
    internal sealed partial class Creature
    {
        internal BodyShape appearanceShape;
    }

    internal static bool RefreshBody(Creature c, Rules rules)
    {
        if(!c.Person || c.resident==null) return false;
        int Level(string id)
        {
            // В проекте пока нет отдельной мутации выносливости.
            if(id=="example.endurance") return 0;
            if(!Enum.TryParse<Mutation>(id,false,out var m) || m.ToString()!=id ||
               !Enum.IsDefined(typeof(Mutation),m)) throw new ArgumentException("Нет мутации "+id);
            return c.Level(m);
        }
        var snapshot=BodyShape.Describe(c.id,c.cycle,rules,Level);
        if(c.appearanceShape==null) c.appearanceShape=new BodyShape(c.id);
        return c.appearanceShape.Accept(snapshot);
    }
}
