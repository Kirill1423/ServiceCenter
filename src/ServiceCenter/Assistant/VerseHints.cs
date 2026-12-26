using System.IO;
using System.Text.RegularExpressions;

namespace ServiceCenter.Assistant;

public sealed record VerseHint(string Translation,string Reference,BibleVerse Verse);
public static partial class VerseHints
{
    // Normalize spoken numbers in Russian and Ukrainian before resolving against the installed books.
    static readonly Dictionary<string,int> numbers=Build();
    static Dictionary<string,int> Build()
    {
        var words=new Dictionary<string,int>();
        void Add(int start,int step,string list)
        {
            foreach(string group in list.Split(' '))
            {
                foreach(string word in group.Split('/'))words[word]=start;
                start+=step;
            }
        }
        Add(1,1,"один/одна/первый/первая/перший/перша два/две/дві/второй/вторая/другий/друга три/третий/третья/третій/третя четыре/четвертый/четвертая/чотири/четвертий/четверта пять/пятый/пятая/пятий/пята шесть/шестой/шестая/шість/шостий/шоста семь/седьмой/седьмая/сім/сьомий/сьома восемь/восьмой/восьмая/вісім/восьмий/восьма девять/девятый/девятая/девятий/девята десять/десятый/десятая/десятий/десята");
        Add(11,1,"одиннадцать/одинадцять двенадцать/дванадцять тринадцать/тринадцять четырнадцать/чотирнадцять пятнадцать/пятнадцять шестнадцать/шістнадцять семнадцать/сімнадцять восемнадцать/вісімнадцять девятнадцать/девятнадцять");
        Add(20,10,"двадцать/двадцять тридцать/тридцять сорок пятьдесят/пятдесят шестьдесят/шістдесят семьдесят/сімдесят восемьдесят/вісімдесят девяносто сто");
        foreach(var pair in words.ToArray().Where(p=>p.Value>=11&&p.Value<=39))
            foreach(var end in new[]{"ый","ая","ий","а"})words[pair.Key.TrimEnd('ь')+end]=pair.Value;
        foreach(var pair in words.ToArray().Where(p=>p.Value>=11&&p.Value<=39&&p.Key.EndsWith("ять")))
            foreach(var end in new[]{"ий","а"})words[pair.Key[..^3]+"ят"+end]=pair.Value;
        Add(1,1,"первого/первую/першого второго/вторую/другого третьего/третью/третього четвертого/четвертую пятого/пятую шестого/шостого седьмого/сьомого восьмого девятого десятого");
        foreach(var pair in words.ToArray().Where(p=>p.Key.EndsWith("ый")||p.Key.EndsWith("ий")))
            words.TryAdd(pair.Key[..^2]+"ого",pair.Value);
        return words;
    }
    static readonly Regex Place=new(@"(?<!\S)(?<book>(?:[123] )?\p{L}{2,24}(?: \p{L}{2,20}){0,2}) (?:глав[аеуы] |розділ[іу]? )?(?<c>[0-9]{1,3}) (?:(?:глав[аеуы]|розділ[іу]?|стих[аеу]?|вірш[іау]?|з|с) ){0,3}(?<v>[0-9]{1,3})(?!\S)",RegexOptions.RightToLeft,TimeSpan.FromMilliseconds(100));
    public static VerseHint? Find(BibleStore bible,string translation,string text,CancellationToken token=default,bool referenceOnly=false)
    {
        string raw=BibleText.Normalize(text.Length>520?text[^520..]:text);
        string normal=Spoken(raw);
        var books=bible.Books(translation);
        string Name(BibleVerse v)=>(books.FirstOrDefault(b=>b.Key==v.Book)?.Name??v.Book)+" "+v.Chapter+":"+v.Number;
        int explicitEnd=-1;
        VerseHint? hit=null;

        foreach(Match match in Place.Matches(normal))
        {
            token.ThrowIfCancellationRequested();
            var title=match.Groups["book"].Value.Split(' ');
            for(int i=0;i<title.Length;i++)
            {
                if(i>0&&int.TryParse(title[i-1],out _))break;
                try
                {
                    var book=BibleBooks.Resolve(books,string.Join(' ',title.Skip(i)));
                    var verse=bible.Verse(translation,book.Key,int.Parse(match.Groups["c"].Value),int.Parse(match.Groups["v"].Value));
                    if(verse!=null){hit=new(translation,Name(verse),verse);explicitEnd=match.Index+match.Length;}
                    break;
                }
                catch(InvalidDataException){}
            }
            if(hit!=null)break;
        }
        if(referenceOnly)return hit;
        if(hit!=null&&explicitEnd+45>=normal.Length)return hit;
        // Require a unique phrase of at least five words. Avoid treating a common fragment as a verse.
        var quote=raw.Split(' ',StringSplitOptions.RemoveEmptyEntries).TakeLast(20).ToArray();
        for(int end=quote.Length;end>=5;end--)
        {
            token.ThrowIfCancellationRequested();
            string phrase=string.Join(' ',quote[(end-5)..end]);
            if(phrase.Length<18||phrase.Length>240||phrase.Any(char.IsDigit))continue;
            var result=bible.Search(translation,phrase,true,0,token);
            if(result.Total==1&&result.Rows.Count==1)return new(translation,Name(result.Rows[0]),result.Rows[0]);
        }
        return hit;
    }
    static string Spoken(string raw)
    {
        var words=raw.Replace("перше послання до ","1 ").Replace("друге послання до ","2 ").Replace("первое послание к ","1 ").Replace("второе послание к ","2 ").Replace("перше послання","1").Replace("друге послання","2").Replace("первое послание","1").Replace("второе послание","2").Replace("євангеліє від ","").Replace("п ят","пят").Replace("дев ят","девят").Split(' ',StringSplitOptions.RemoveEmptyEntries);
        for(int i=0;i<words.Length;i++)
            if(numbers.TryGetValue(words[i],out var n))
            {
                if(n>=20&&n%10==0&&i+1<words.Length&&numbers.TryGetValue(words[i+1],out var unit)&&unit<10)
                {n+=unit;words[i+1]="";}
                words[i]=n.ToString();
            }
        return string.Join(' ',words.Where(w=>w.Length!=0));
    }
}
