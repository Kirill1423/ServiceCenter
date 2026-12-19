using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace ServiceCenter;
public sealed record BibleVerse(string Book,int Chapter,int Number,string Text);
public sealed record BibleBook(string Key,string Name,string Aliases,int Order,int Chapters=0)
{
    public override string ToString()=>Name;
}
public sealed record BibleTranslation(string Id,string Name,string ShortName,string Language,string Copyright,string Source,string Warning,int Books,int Verses)
{
    public override string ToString()=>ShortName+" · "+Name;
}
public sealed record BibleImportCandidate(string Source,string Entry,string Name,string Format)
{
    public override string ToString()=>Name+" · "+Format;
}
public sealed class BibleImportData
{
    public string Id="",Name="",ShortName="",Language="",Copyright="",Source="",Warning="";
    public List<BibleBook> Books=new();public List<BibleVerse> Verses=new();
}
public sealed record BibleRow(BibleVerse Verse,string Reference,string Primary,string Secondary="")
{
    public string Display=>Reference+"  "+Primary;
    public string NumberedText=>Verse.Number+". "+Primary;
    public override string ToString()=>Display;
}
public static class BibleText
{
    public static string Normalize(string text)=>Regex.Replace(text.Normalize(NormalizationForm.FormKC).ToLowerInvariant().Replace('ё','е'),@"[^\p{L}\p{Nd}]+"," ").Trim();
    public static string BookKey(string text)
    {
        text=Regex.Replace(text,@"^(\d)\s*-?\s*[аяеа]\b","$1",RegexOptions.IgnoreCase);
        return LibraryService.Normalize(text).Replace(" ","");
    }
    public static string Plain(string html)
    {
        html=Regex.Replace(html,@"<(s|m|f|script|style)\b[^>]*>.*?</\1\s*>","",RegexOptions.IgnoreCase|RegexOptions.Singleline);
        html=Regex.Replace(html,@"<h[1-6]\b[^>]*>.*?</h[1-6]\s*>","",RegexOptions.IgnoreCase|RegexOptions.Singleline);
        html=Regex.Replace(html,@"<a\b[^>]*href\s*=\s*['""#][^>]*>.*?</a>","",RegexOptions.IgnoreCase|RegexOptions.Singleline);
        html=Regex.Replace(html,@"<(?:br|pb)\b[^>]*>|</(?:p|h\d|div)\s*>"," ",RegexOptions.IgnoreCase);
        html=Regex.Replace(html,@"<[^>]*>","");return Regex.Replace(System.Net.WebUtility.HtmlDecode(html),@"\s+"," ").Trim();
    }
}
public static class BibleBooks
{
    static readonly Dictionary<string,HashSet<string>> aliases=new();
    static readonly Dictionary<string,string> names=new();
    static BibleBooks()
    {
        using var input=typeof(BibleBooks).Assembly.GetManifestResourceStream("ServiceCenter.Bible.BookAliases.tsv")!;using var reader=new StreamReader(input);string? line;
        while((line=reader.ReadLine())!=null){var parts=line.Split('\t');if(parts.Length<3)continue;names.TryAdd(parts[0],parts[1]);Add(parts[1],parts[0]);foreach(string alias in parts[2].Split(' ',StringSplitOptions.RemoveEmptyEntries))Add(alias,parts[0]);}
        foreach(var pair in new[]{("Ісус Навин","60"),("Виход","20"),("Голосіння","310"),("Анґей","440"),("Премудрість","270"),("Сирах","280"),("Юдит","180"),("Варух","320")})Add(pair.Item1,pair.Item2);
    }
    static void Add(string alias,string key){string normalized=BibleText.BookKey(alias);if(normalized.Length==0)return;if(!aliases.TryGetValue(normalized,out var set))aliases[normalized]=set=new();set.Add(key);}
    public static string? Canonical(string name,string shorthand="")
    {
        if(aliases.TryGetValue(BibleText.BookKey(name),out var exact)&&exact.Count==1)return exact.First();
        var votes=new Dictionary<string,int>();foreach(string token in shorthand.Split(' ',StringSplitOptions.RemoveEmptyEntries))if(aliases.TryGetValue(BibleText.BookKey(token),out var ids)&&ids.Count==1){string id=ids.First();votes[id]=votes.GetValueOrDefault(id)+1;}
        var ordered=votes.OrderByDescending(v=>v.Value).ToList();return ordered.Count>0&&(ordered.Count==1||ordered[0].Value>ordered[1].Value)?ordered[0].Key:null;
    }
    public static string Name(string key)=>names.GetValueOrDefault(key,key);
    public static BibleBook Resolve(IEnumerable<BibleBook> books,string query)
    {
        string key=BibleText.BookKey(query);var list=books.ToList();var exact=list.Where(b=>BibleText.BookKey(b.Name)==key||b.Aliases.Split(' ',StringSplitOptions.RemoveEmptyEntries).Any(a=>BibleText.BookKey(a)==key)).ToList();
        if(exact.Count==1)return exact[0];if(exact.Count>1)throw new InvalidDataException("Неоднозначная книга / Неоднозначна книга: "+string.Join(", ",exact.Select(b=>b.Name)));
        string? canonical=Canonical(query);if(canonical!=null&&list.FirstOrDefault(b=>b.Key==canonical) is BibleBook found)return found;
        throw new InvalidDataException("Книга не найдена в переводе / Книгу не знайдено в перекладі");
    }
}
public sealed record BibleReference(BibleBook Book,int Chapter,int First,int Last)
{
    public static BibleReference Parse(string query,IEnumerable<BibleBook> books)
    {
        var match=Regex.Match(query.Trim(),@"^(?<book>.+?)\s*(?<chapter>\d+)\s*(?:[:.,\s]\s*(?<verse>\d+)(?:\s*[-–—]\s*(?<last>\d+))?)?\s*$");
        if(!match.Success)throw new InvalidDataException("Пример ссылки: Быт 1 4 или Ін 3:16–18 / Приклад: Бут 1:4");
        var book=BibleBooks.Resolve(books,match.Groups["book"].Value);int chapter=int.Parse(match.Groups["chapter"].Value);int first=match.Groups["verse"].Success?int.Parse(match.Groups["verse"].Value):1,last=match.Groups["last"].Success?int.Parse(match.Groups["last"].Value):match.Groups["verse"].Success?first:999;
        if(chapter<1||chapter>book.Chapters||first<1||first>999||last<first||last>999)throw new InvalidDataException("Неверная глава или диапазон стихов / Невірний розділ або діапазон віршів");return new(book,chapter,first,last);
    }
}
