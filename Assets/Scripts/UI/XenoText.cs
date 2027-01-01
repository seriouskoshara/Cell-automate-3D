// В словаре остаются настоящие слова. Кириллические кодовые точки
// нужны только для выбора глифов в имеющихся шрифтах Xeno.
internal static class XenoText
{
    internal sealed class Vocabulary
    {
        internal readonly string pulse,health,target,shot,charge,cycle,enemies,shards,left,right,danger;
        internal readonly string game,settings,materials,reactions,map,residents,workshop,sandbox,tree,pause;
        internal Vocabulary(bool et)
        {
            pulse=Encode(et?"impulss":"pultsua",et);
            health=Encode(et?"tervis":"osasuna",et);
            target=Encode(et?"sihtmärk":"helburua",et);
            shot=Encode(et?"haavlid":"perdigoiak",et);
            charge=Encode(et?"laeng":"karga",et);
            cycle=Encode(et?"tsükkel":"zikloa",et);
            enemies=Encode(et?"vaenlased":"etsaiak",et);
            shards=Encode(et?"killud":"zatiak",et);
            left=Encode(et?"vasak":"ezkerra",et);
            right=Encode(et?"parem":"eskuina",et);
            danger=Encode(et?"oht":"arriskua",et);
            game=Encode(et?"mäng":"jokoa",et);
            settings=Encode(et?"seaded":"ezarpenak",et);
            materials=Encode(et?"ained":"gaiak",et);
            reactions=Encode(et?"reaktsioonid":"erreakzioak",et);
            map=Encode(et?"kaart":"mapa",et);
            residents=Encode(et?"elanikud":"biztanleak",et);
            workshop=Encode(et?"töökoda":"lantegia",et);
            sandbox=Encode(et?"liivakast":"harea kutxa",et);
            tree=Encode(et?"sugupuu":"leinu",et);
            pause=Encode(et?"paus":"eten",et);
        }
    }

    internal static readonly Vocabulary Basque=new(false),Estonian=new(true);

    internal static string Encode(string word,bool estonian)
    {
        const string alphabet="абцдефгхийклмнопюрстувшжыз";
        string text=word.ToLowerInvariant();
        if(!estonian)
            text=text.Replace("ts","щ").Replace("tx","ч").Replace("tz","ё").Replace("rr","я")
                .Replace("ll","э").Replace("tt","ь").Replace("dd","ъ");
        var letters=text.ToCharArray();
        for(int i=0;i<letters.Length;i++)
        {
            char c=letters[i];
            letters[i]=c>='a' && c<='z' ? alphabet[c-'a'] : c switch {
                'ä'=>'ё','ö'=>'э','ü'=>'я','õ'=>'щ','š'=>'ч','ž'=>'ь',_=>c
            };
        }
        return new string(letters);
    }
}
