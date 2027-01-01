internal static class GunNames
{
    internal static string Shell(GunCard card)=>card switch
    {
        GunCard.Buckshot=>"Дробь",
        GunCard.Open=>"Без оболочки", GunCard.Deposit=>"Капсула", GunCard.Blast=>"Взрыв",
        GunCard.Convert=>"Превращатель", GunCard.Spray=>"Распылитель", GunCard.Generator=>"Генератор",
        GunCard.Displacer=>"Вытеснитель", GunCard.Absorber=>"Поглотитель", GunCard.Compressor=>"Сжиматель",
        GunCard.Exchange=>"Обменник", GunCard.Replicator=>"Репликатор", GunCard.Reflector=>"Отражатель",
        _=>"Прямой удар"
    };

    internal static string Trigger(GunRound r)=>r.trigger switch
    {
        GunCard.Immediate=>"Сразу у дула", GunCard.Remote=>"По выстрелу",
        GunCard.Timer=>$"Через {r.TimerSeconds:0.##} с", GunCard.Expiry=>"Через 1 с",
        GunCard.Contact=>"Контакт", _=>"Без носителя"
    };

    internal static string Help(GunCard card)=>card switch
    {
        GunCard.Open=>"Выпуск у дула. След, наведение и триггер отключены.",
        GunCard.Buckshot=>"Девять дробин летят конусом. Вблизи в одну цель попадают сразу несколько.",
        GunCard.Deposit=>"Оставляет порцию основы на месте удара.",
        GunCard.Blast=>"Взрыв разбрасывает осколки из основы.",
        GunCard.Convert=>"Меняет занятые клетки в сфере независимо от прочности.",
        GunCard.Spray=>"Конус вдоль выстрела. Радиус задаёт ширину, объём — количество.",
        GunCard.Generator=>"Выпускает весь объём за цикл. База 4 цикла/с в течение 5 с.",
        GunCard.Displacer=>"Вырывает слои, выбрасывает их наружу и заполняет выемку основой.",
        GunCard.Absorber=>"Удаляет класс основы. Ёмкость 16 клеток за единицу объёма.",
        GunCard.Compressor=>"Собирает вещество из 2R в шар до R. Бьёт и притягивает врагов.",
        GunCard.Exchange=>"Особый паз. Два попадания меняют местами две области.",
        GunCard.Replicator=>"Превращает соседей от очагов основы, пока есть контакт.",
        GunCard.Reflector=>"Оставляет половину заряда за отскок. Работает до разрушения.",
        _=>""
    };
}
