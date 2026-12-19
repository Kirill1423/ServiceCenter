using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace ServiceCenter;
public static class BibleImporter
{
    const int FileLimit=128_000_000;
    static BibleImporter()=>Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    static string Decode(byte[] bytes,string fallback="")
    {
        if(bytes.Length>=2&&(bytes[0]==255&&bytes[1]==254||bytes[0]==254&&bytes[1]==255)){using var reader=new StreamReader(new MemoryStream(bytes),Encoding.UTF8,true);return reader.ReadToEnd();}
        string head=Encoding.Latin1.GetString(bytes,0,Math.Min(bytes.Length,12000));string encoding=Regex.Match(head,@"charset\s*=\s*['"" ]*([\w-]+)",RegexOptions.IgnoreCase).Groups[1].Value;
        if(encoding==""||encoding.Equals("x-user-defined",StringComparison.OrdinalIgnoreCase))encoding=Regex.Match(head,@"(?im)^DefaultEncoding\s*=\s*(\S+)").Groups[1].Value;
        if(encoding=="")encoding=fallback;
        if(encoding!=""){try{return Encoding.GetEncoding(encoding,EncoderFallback.ExceptionFallback,DecoderFallback.ExceptionFallback).GetString(bytes).TrimStart('\uFEFF');}catch(DecoderFallbackException){throw new InvalidDataException("Повреждён текст или неверная кодировка / Пошкоджений текст або невірне кодування");}catch(ArgumentException){}}
        try{return new UTF8Encoding(false,true).GetString(bytes).TrimStart('\uFEFF');}catch(DecoderFallbackException){return Encoding.GetEncoding(1251).GetString(bytes);}
    }
    static byte[] FileBytes(string path){var info=new FileInfo(path);if(info.Length>FileLimit)throw new InvalidDataException("Файл модуля больше 128 МБ / Файл модуля більший за 128 МБ");return File.ReadAllBytes(path);}
    static Dictionary<string,string> Fields(string text)
    {
        var fields=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);foreach(string line in text.Split('\n')){var m=Regex.Match(line,@"^\s*(\w+)\s*=\s*(.*?)\s*$");if(m.Success)fields[m.Groups[1].Value]=m.Groups[2].Value;}return fields;
    }
    static string Value(Dictionary<string,string> fields,string name,string fallback="")=>fields.GetValueOrDefault(name,fallback).Trim();
    static string ZipName(string name)
    {
        name=name.Replace('\\','/');if(name.StartsWith('/')||name.Contains(':')||name.Split('/').Any(x=>x==".."))throw new InvalidDataException("Небезопасный путь в архиве / Небезпечний шлях в архіві");return name.TrimStart('.','/');
    }
    static Dictionary<string,ZipArchiveEntry> Entries(ZipArchive zip)
    {
        if(zip.Entries.Count>10000||zip.Entries.Sum(e=>e.Length)>512_000_000)throw new InvalidDataException("Архив модуля слишком большой / Архів модуля завеликий");var entries=new Dictionary<string,ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach(var entry in zip.Entries){string name=ZipName(entry.FullName);if(entry.Name=="")continue;if(!entries.TryAdd(name,entry))throw new InvalidDataException("Повторяющийся путь в архиве / Шлях в архіві повторюється");}return entries;
    }
    static byte[] ZipBytes(ZipArchiveEntry entry){if(entry.Length>FileLimit)throw new InvalidDataException("Слишком большой файл в архиве / Завеликий файл в архіві");using var input=entry.Open();using var output=new MemoryStream();input.CopyTo(output);return output.ToArray();}
    public static List<BibleImportCandidate> Discover(string source)
    {
        var result=new List<BibleImportCandidate>();
        if(Directory.Exists(source))
        {
            var options=new EnumerationOptions{RecurseSubdirectories=true,IgnoreInaccessible=true,AttributesToSkip=FileAttributes.ReparsePoint,MaxRecursionDepth=12};
            foreach(string file in Directory.EnumerateFiles(source,"*",options)){if(Path.GetFileName(file).Equals("bibleqt.ini",StringComparison.OrdinalIgnoreCase)||Path.GetExtension(file).Equals(".SQLite3",StringComparison.OrdinalIgnoreCase))result.AddRange(Discover(file));if(result.Count>500)throw new InvalidDataException("Больше 500 модулей: выберите папку конкретного перевода / Понад 500 модулів: оберіть папку перекладу");}
        }
        else if(Path.GetExtension(source).Equals(".zip",StringComparison.OrdinalIgnoreCase))
        {
            using var zip=ZipFile.OpenRead(source);foreach(var pair in Entries(zip)){string name=pair.Key;if(Path.GetFileName(name).Equals("bibleqt.ini",StringComparison.OrdinalIgnoreCase)){var metadata=Fields(Decode(ZipBytes(pair.Value)));if(Value(metadata,"Bible").Equals("N",StringComparison.OrdinalIgnoreCase))continue;result.Add(new(source,name,Value(metadata,"BibleName",Path.GetFileNameWithoutExtension(source)),"BibleQuote / VisioBible"));}else if(name.EndsWith(".SQLite3",StringComparison.OrdinalIgnoreCase))result.Add(new(source,name,Path.GetFileNameWithoutExtension(name),"MyBible"));}
        }
        else if(Path.GetFileName(source).Equals("bibleqt.ini",StringComparison.OrdinalIgnoreCase))
        {
            var metadata=Fields(Decode(FileBytes(source)));if(Value(metadata,"Bible").Equals("N",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Это не библейский модуль / Це не біблійний модуль");result.Add(new(source,"",Value(metadata,"BibleName",Path.GetFileName(Path.GetDirectoryName(source))??"Bible"),"BibleQuote / VisioBible"));
        }
        else if(Path.GetExtension(source).Equals(".SQLite3",StringComparison.OrdinalIgnoreCase))result.Add(new(source,"",Path.GetFileNameWithoutExtension(source),"MyBible"));
        else throw new InvalidDataException("Нужна папка BibleQuote, Bibleqt.ini, ZIP или MyBible .SQLite3. VBM — песенник, VBI — индекс. / Потрібна папка BibleQuote, Bibleqt.ini, ZIP або MyBible .SQLite3.");
        return result;
    }
    public static BibleImportData Read(BibleImportCandidate candidate,CancellationToken token=default)
    {
        BibleImportData data;
        if(candidate.Entry!="")
        {
            using var zip=ZipFile.OpenRead(candidate.Source);var entries=Entries(zip);
            if(candidate.Format=="MyBible"){string temp=Path.Combine(Path.GetTempPath(),"ServiceCenter-Bible-"+Guid.NewGuid().ToString("N")+".SQLite3");try{File.WriteAllBytes(temp,ZipBytes(entries[candidate.Entry]));data=ReadMyBible(temp,token);}finally{File.Delete(temp);}}
            else{string folder=candidate.Entry[..(candidate.Entry.LastIndexOf('/')+1)];byte[] ini=ZipBytes(entries[candidate.Entry]);data=ReadQuote(ini,relative=>{string name=ZipName(folder+relative.Replace('\\','/'));return entries.TryGetValue(name,out var entry)?ZipBytes(entry):throw new InvalidDataException("Нет файла книги / Немає файла книги: "+relative);},token);}
        }
        else if(candidate.Format=="MyBible")data=ReadMyBible(candidate.Source,token);
        else
        {
            string directory=Path.GetFullPath(Path.GetDirectoryName(candidate.Source)!)+Path.DirectorySeparatorChar;data=ReadQuote(FileBytes(candidate.Source),relative=>{
                string path=Path.GetFullPath(Path.Combine(directory,relative));if(!path.StartsWith(directory,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Файл книги вне папки модуля / Файл книги поза папкою модуля");
                string current=directory;foreach(string segment in Path.GetRelativePath(directory,path).Split(Path.DirectorySeparatorChar)){current=Path.Combine(current,segment);if(File.Exists(current)||Directory.Exists(current))if((File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("Ссылки на файлы вне модуля не поддерживаются / Посилання поза модулем не підтримуються");}return FileBytes(path);
            },token);
        }
        if(candidate.Format=="MyBible"){data.ShortName=Path.GetFileNameWithoutExtension(candidate.Entry==""?candidate.Source:candidate.Entry);if(data.Name.StartsWith("ServiceCenter-Bible-",StringComparison.Ordinal))data.Name=data.ShortName;}
        data.Source=Path.GetFullPath(candidate.Source)+(candidate.Entry==""?"":"!"+candidate.Entry);Validate(data);return data;
    }
    static BibleImportData ReadQuote(byte[] iniBytes,Func<string,byte[]> read,CancellationToken token)
    {
        string ini=Decode(iniBytes);var sections=Regex.Split(ini,@"(?im)^\s*PathName\s*=");var metadata=Fields(sections[0]);var data=new BibleImportData{Name=Value(metadata,"BibleName","Библия / Біблія"),ShortName=Value(metadata,"BibleShortName","Bible"),Language=Value(metadata,"Language"),Copyright=Value(metadata,"Copyright")};
        if(sections.Length<2)throw new InvalidDataException("В Bibleqt.ini нет книг / У Bibleqt.ini немає книг");
        if(int.TryParse(Value(metadata,"BookQty"),out int expected)&&expected!=sections.Length-1)data.Warning=$"Заявлено книг / Заявлено книг: {expected}; описано: {sections.Length-1}.";
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);hash.AppendData(iniBytes);var redirects=new List<(string Key,int Book,int Chapter)>();
        for(int i=1;i<sections.Length;i++)
        {
            token.ThrowIfCancellationRequested();string section="PathName="+sections[i];var fields=Fields(section);string relative=Value(fields,"PathName"),name=Value(fields,"FullName",Path.GetFileNameWithoutExtension(relative)),aliases=Value(fields,"ShortName");byte[] bytes=read(relative);hash.AppendData(Encoding.UTF8.GetBytes(relative));hash.AppendData(bytes);string html=Decode(bytes,Value(metadata,"DefaultEncoding"));string key=BibleBooks.Canonical(name,aliases)??"x:"+BibleText.BookKey(name);
            string chapterSign=Value(fields,"ChapterSign",Value(metadata,"ChapterSign","<h4>")),verseSign=Value(fields,"VerseSign",Value(metadata,"VerseSign","<p>"));
            int turkoniakBook=Turkoniak2022.Identify(data.ShortName,bytes);
            if(turkoniakBook!=0)data.Warning+=$" {name}: применены поправки разметки издания / застосовано виправлення розмітки видання.";
            MatchCollection chapters=Regex.Matches(html,Tag(chapterSign),RegexOptions.IgnoreCase);int declared=int.TryParse(Value(fields,"ChapterQty"),out int quantity)?quantity:chapters.Count;
            int skip=Value(metadata,"ChapterZero").Equals("Y",StringComparison.OrdinalIgnoreCase)?1:0;if(chapters.Count<=skip)throw new InvalidDataException(name+": нет разделителей глав / немає роздільників розділів");
            data.Books.Add(new(key,name,aliases,i,declared));int actualChapter=0;
            var redirect=Regex.Match(html,@"href\s*=\s*['""]go\s+\S+\s+(\d+)\s+(\d+)['""]",RegexOptions.IgnoreCase);
            if(redirect.Success&&!Regex.IsMatch(html,Tag(verseSign)+@"\s*\d",RegexOptions.IgnoreCase)){redirects.Add((key,int.Parse(redirect.Groups[1].Value),int.Parse(redirect.Groups[2].Value)));continue;}
            for(int c=skip;c<chapters.Count;c++)
            {
                int previous=0;int start=chapters[c].Index+chapters[c].Length,end=c+1<chapters.Count?chapters[c+1].Index:html.Length;string chapter=html[start..end];var markers=Regex.Matches(chapter,Tag(verseSign),RegexOptions.IgnoreCase);int count=0;string header=markers.Count>0?chapter[..markers[0].Index]:chapter;var heading=Regex.Match(BibleText.Plain(header),@"(\d{1,3})\s*$");if(!heading.Success)heading=Regex.Match(header,@"<h6\b[^>]*>\s*(\d{1,3})[.\s]",RegexOptions.IgnoreCase);actualChapter=heading.Success?int.Parse(heading.Groups[1].Value):c-skip+1;
                for(int v=0;v<markers.Count;v++)
                {
                    int offset=markers[v].Index+markers[v].Length,finish=v+1<markers.Count?markers[v+1].Index:chapter.Length;
                    string? block=Turkoniak2022.Correct(turkoniakBook,actualChapter,v,chapter[offset..finish]);
                    if(block is null)continue;
                    string text=BibleText.Plain(block);var number=Regex.Match(text,@"^\(?(\d{1,3})\)?(?:\s*[-–—]\s*\(?(\d{1,3})\)?)?[.\s\u00A0]*");
                    if(!number.Success){if(text.Length==0||count==0)continue;throw new InvalidDataException($"{name} {c-skip+1}: не найден номер стиха / не знайдено номер вірша.");}
                    int first=int.Parse(number.Groups[1].Value),last=number.Groups[2].Success?int.Parse(number.Groups[2].Value):first;if(first<1||last<first||last>999)throw new InvalidDataException("Неверный номер стиха / Невірний номер вірша");
                    if(first==1&&previous>1)throw new InvalidDataException($"{name} {actualChapter}: нет разделителя следующей главы / немає роздільника наступного розділу. Проверьте исходник / Перевірте джерело.");
                    data.Verses.Add(new(key,actualChapter,first,text[number.Length..].Trim()));for(int n=first+1;n<=last;n++)data.Verses.Add(new(key,actualChapter,n,""));previous=last;count++;
                }
                if(count==0)throw new InvalidDataException($"{name} {c-skip+1}: нет стихов / немає віршів.");
            }
            int actual=data.Verses.Where(v=>v.Book==key).Select(v=>v.Chapter).DefaultIfEmpty().Max();data.Books[^1]=data.Books[^1] with{Chapters=actual};if(actual!=declared)data.Warning+=$" {name}: в тексте глав / у тексті розділів {actual}, в описании / в описі {declared}.";
        }
        foreach(var redirect in redirects){var target=data.Books.FirstOrDefault(b=>b.Order==redirect.Book)??throw new InvalidDataException("Не найдена книга по внутренней ссылке / Книгу за внутрішнім посиланням не знайдено");var verses=data.Verses.Where(v=>v.Book==target.Key&&v.Chapter==redirect.Chapter).ToList();if(verses.Count==0)throw new InvalidDataException("Внутренняя ссылка на пустую главу / Внутрішнє посилання на порожній розділ");data.Verses.AddRange(verses.Select(v=>v with{Book=redirect.Key,Chapter=1}));}
        data.Id=Convert.ToHexString(hash.GetHashAndReset());return data;
    }
    static string Tag(string sign){var tag=Regex.Match(sign,@"<\s*([\w]+)");if(!tag.Success)throw new InvalidDataException("Неподдерживаемый разделитель модуля / Непідтримуваний роздільник модуля");return @"<\s*"+Regex.Escape(tag.Groups[1].Value)+@"\b[^>]*>";}
    static BibleImportData ReadMyBible(string path,CancellationToken token)
    {
        if(new FileInfo(path).Length>FileLimit)throw new InvalidDataException("MyBible больше 128 МБ / MyBible більший за 128 МБ");
        using var connection=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path,Mode=SqliteOpenMode.ReadOnly,Pooling=false}.ToString());connection.Open();using var cmd=connection.CreateCommand();cmd.CommandText="PRAGMA query_only=ON;PRAGMA trusted_schema=OFF;PRAGMA quick_check;";if((string?)cmd.ExecuteScalar()!="ok")throw new InvalidDataException("Повреждена база MyBible / Пошкоджена база MyBible");
        cmd.CommandText="SELECT name,value FROM info";var info=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);using(var r=cmd.ExecuteReader()){while(r.Read())info[r.GetString(0)]=r.IsDBNull(1)?"":r.GetValue(1).ToString()??"";}
        var data=new BibleImportData{Name=Value(info,"description",Path.GetFileNameWithoutExtension(path)),ShortName=Path.GetFileNameWithoutExtension(path),Language=Value(info,"language"),Copyright=Value(info,"detailed_info")};
        var map=new Dictionary<int,string>();cmd.CommandText="SELECT book_number,short_name,long_name FROM books ORDER BY book_number";using(var r=cmd.ExecuteReader()){int order=0;while(r.Read()){int id=r.GetInt32(0);string name=r.GetString(2),shortName=r.GetString(1);map.Add(id,id.ToString(System.Globalization.CultureInfo.InvariantCulture));data.Books.Add(new(id.ToString(),name,shortName,++order));}}
        cmd.CommandText="SELECT book_number,chapter,verse,text FROM verses ORDER BY book_number,chapter,verse";using(var r=cmd.ExecuteReader()){while(r.Read()){token.ThrowIfCancellationRequested();int book=r.GetInt32(0);if(!map.TryGetValue(book,out string? key))throw new InvalidDataException("Стих с неизвестной книгой / Вірш з невідомою книгою");data.Verses.Add(new(key,r.GetInt32(1),r.GetInt32(2),r.IsDBNull(3)?"":BibleText.Plain(r.GetString(3))));if(data.Verses.Count>1_000_000)throw new InvalidDataException("Слишком много стихов / Забагато віршів");}}
        data.Books=data.Books.Select(b=>b with{Chapters=data.Verses.Where(v=>v.Book==b.Key).Select(v=>v.Chapter).DefaultIfEmpty().Max()}).Where(b=>b.Chapters>0).ToList();data.Id=Convert.ToHexString(SHA256.HashData(FileBytes(path)));return data;
    }
    static void Validate(BibleImportData data)
    {
        if(data.Books.Count==0||data.Verses.Count==0)throw new InvalidDataException("Модуль без библейского текста / Модуль без біблійного тексту");
        if(data.Books.Select(b=>b.Key).Distinct().Count()!=data.Books.Count)throw new InvalidDataException("В модуле неоднозначно названы книги / У модулі неоднозначно названо книги");
        data.Verses=data.Verses.GroupBy(v=>(v.Book,v.Chapter,v.Number)).Select(group=>{var text=group.Where(v=>v.Text!="").Distinct().ToList();if(text.Count>1)throw new InvalidDataException($"Разные тексты одного стиха / Різні тексти одного вірша: {data.Books.First(b=>b.Key==group.Key.Book).Name} {group.Key.Chapter}:{group.Key.Number}");return text.FirstOrDefault()??group.First();}).ToList();
        var seen=new HashSet<(string,int,int)>();foreach(var verse in data.Verses){if(verse.Chapter<1||verse.Number<1||verse.Chapter>200||verse.Number>999||verse.Text.Length>50000||!seen.Add((verse.Book,verse.Chapter,verse.Number)))throw new InvalidDataException($"Повторный или неверный стих / Повторний або невірний вірш: {data.Books.First(b=>b.Key==verse.Book).Name} {verse.Chapter}:{verse.Number}");}
        if(data.Verses.Any(v=>v.Text.Contains('\uFFFD')))throw new InvalidDataException("Ошибка декодирования текста / Помилка декодування тексту");
        foreach(var book in data.Books){var chapters=data.Verses.Where(v=>v.Book==book.Key).Select(v=>v.Chapter).Distinct().ToList();if(chapters.Count!=book.Chapters)throw new InvalidDataException(book.Name+": пропуск главы / пропуск розділу");}
    }
}
