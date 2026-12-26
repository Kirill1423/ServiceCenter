// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Text.RegularExpressions;

namespace ServiceCenter.Assistant;

internal sealed record PhonePiece(string Path,long Size,DateTime Modified,bool Music)
{
    internal static PhonePiece? Read(string path,bool music)
    {
        if(!System.IO.Path.IsPathFullyQualified(path)||!(music?PhoneMaterial.Sound(path):PhoneMaterial.Song(path)))return null;
        var file=new FileInfo(path);
        if(!file.Exists||file.Length==0||file.Attributes.HasFlag(FileAttributes.ReparsePoint))return null;
        return new(file.FullName,file.Length,file.LastWriteTimeUtc,music);
    }
}
internal sealed record PhoneMaterial(string Name,PhonePiece? Track,Func<CancellationToken,Task<PhonePiece>> Resolve,PhonePiece? Local=null)
{
    internal static bool Song(string file)=>Path.GetExtension(file).ToLowerInvariant() is ".pptx" or ".ppt";
    internal static bool Sound(string file)=>Path.GetExtension(file).ToLowerInvariant() is ".mp3" or ".wav" or ".ogg" or ".m4a" or ".flac" or ".aac" or ".wma";
}

internal sealed partial class JarvisBotSession
{
    internal Func<string,string,CancellationToken,Task<PhoneMaterial[]>>? SendChoices;
    internal Func<string[],CancellationToken,Task<string>>? SendDesktop;
    sealed record FileOffer(string Key,long Expires,long Version,PhoneMaterial[] Items,string Query,bool Pick);
    readonly Dictionary<long,FileOffer> fileOffers=[];
    internal void ForgetSending(long id)=>fileOffers.Remove(id);
    bool SendAllowed(BotPerson person,long version)=>Active&&access.User(person.Id)==person&&person.Has(BotRights.Files)
        &&CanChange?.Invoke()==true&&LockVersion?.Invoke()==version;
    const long FileLimit=49L*1024*1024;

    internal async Task<bool> SendingText(BotPerson person,string text)
    {
        var match=Regex.Match(text,@"^(?<cmd>/send|/musicfile|/tgfile|(?:пришли|скинь|отправь|надішли)(?: мне| мені)? (?:презентацию|презентацію|музыку|музику|песню|пісню|всю очередь|всю чергу))(?:\s+(?<q>.+))?$",RegexOptions.IgnoreCase);
        if(!match.Success)return false;
        long id=person.Id;
        string cmd=match.Groups["cmd"].Value.ToLowerInvariant(),query=match.Groups["q"].Value.Trim();
        string kind=cmd=="/tgfile"?"tg":cmd=="/musicfile"||cmd.Contains("муз")?"music":
            cmd.Contains("всю ")||query.ToLowerInvariant() is "all" or "всю очередь" or "всю чергу"?"all":"song";
        long version=LockVersion?.Invoke()??-1;
        Audit(id,"files."+kind,SendAllowed(person,version)?"requested":"denied",PhoneTarget.Primary);
        if(!SendAllowed(person,version))await Tell(id,Denied());
        else if(query.Length>160||query.Length==0&&kind!="all")await Tell(id,"/send 2 · /send all · /musicfile 2 · /tgfile "+T("название","назва"));
        else if(jobs.ContainsKey(id)||jobs.Count>=3)await Tell(id,T("Дождитесь ответа.","Зачекайте на відповідь."));
        else
        {
            ForgetSending(id);
            _=RunFiles(person,version,async ct=>await FindMaterials(person,version,kind,query,ct));
        }
        return true;
    }

    async Task RunFiles(BotPerson person,long version,Func<CancellationToken,Task> work)
    {
        using var job=CancellationTokenSource.CreateLinkedTokenSource(life.Token);
        jobs[person.Id]=job;
        try{await work(job.Token);}
        catch(Exception)
        {
            if(SendAllowed(person,version))await Tell(person.Id,T("Операция прервана. Проверьте файлы и подключение Telegram на ПК.",
                "Операцію перервано. Перевірте файли й підключення Telegram на ПК."));
        }
        finally{jobs.Remove(person.Id);}
    }

    async Task FindMaterials(BotPerson p,long version,string kind,string query,CancellationToken ct)
    {
        var items=await SendChoices!(kind,query,ct);
        if(ct.IsCancellationRequested||!SendAllowed(p,version))return;
        if(items.Length==0&&(kind!="song"||int.TryParse(query,out _)))
        {
            await Tell(p.Id,T("Подходящих файлов нет. Проверьте очередь, музыку и выбранные чаты на основном ПК.",
                "Відповідних файлів немає. Перевірте чергу, музику й вибрані чати на основному ПК."));return;
        }
        await OfferFiles(p.Id,version,items,query,kind!="all"&&items.Length>1);
    }

    async Task OfferFiles(long id,long version,PhoneMaterial[] items,string query,bool pick)
    {
        string key=Guid.NewGuid().ToString("N");
        fileOffers[id]=new(key,Environment.TickCount64+120000,version,items,query,pick);
        var keys=new List<object[]>();
        void Add(string title,string action)=>keys.Add([Key(title,"file:"+key+":"+action)]);
        string body=T("Основной ПК · ","Основний ПК · ");
        if(items.Length==0)
        {
            body+=T("Песня не найдена.","Пісню не знайдено.");
            Add(T("Искать в выбранных чатах","Шукати у вибраних чатах"),"tg");
        }
        else if(pick)
        {
            body+=T("Выберите файл","Виберіть файл");
            for(int n=0;n<items.Length;n++)Add($"{n+1}. "+items[n].Name,n.ToString());
        }
        else
        {
            body+=T("Файлов","Файлів")+" · "+items.Length+"\n"+string.Join("\n",items.Take(10).Select(x=>x.Name));
            if(items.Length>10)body+="\n…";
            var music=items.Where(i=>i.Track!=null).Select(i=>i.Track!).Distinct().ToArray();
            if(items.All(x=>x.Local==null||x.Local.Size<=FileLimit))
            {
                Add(T("Прислать мне","Надіслати мені"),"self");
                if(music.Any(x=>x.Size>FileLimit))body+=T("\nКрупное сопровождение. Запросите трек отдельно через /musicfile.","\nВеликий супровід. Запитайте трек окремо через /musicfile.");
                else if(music.Length>0)
                    Add(T("Мне с музыкой · ","Мені з музикою · ")+music.Length,"music");
            }
            else body+=T("\nКрупный файл. Используйте Unigram.","\nВеликий файл. Скористайтеся Unigram.");
            if(items.Length>100&&items.Any(x=>x.Local?.Size>FileLimit))body+=T("\nВыберите крупные файлы отдельно по номеру через /send.","\nВиберіть великі файли окремо за номером через /send.");
            if(items.Length<=100)Add(items[0].Local?.Music==true?T("Показать трек на ПК","Показати трек на ПК"):
                T("Выбрать адресата на ПК","Вибрати адресата на ПК"),"pc");
        }
        Add(T("Отмена","Скасувати"),"cancel");
        await Tell(id,body,new{inline_keyboard=keys});
    }

    internal string SendingClick(long actor,string data)
    {
        var parts=data.Split(':');
        if(parts.Length!=3||!fileOffers.TryGetValue(actor,out var offer)||parts[1]!=offer.Key||
            Environment.TickCount64>=offer.Expires||access.User(actor) is not {} p||!SendAllowed(p,offer.Version))
            return T("Запрос недоступен","Запит недоступний");
        if(jobs.ContainsKey(actor)||jobs.Count>=3)return T("Повторите позже","Повторіть пізніше");
        fileOffers.Remove(actor);
        string action=parts[2];
        if(action=="cancel")return T("Отменено","Скасовано");
        _=RunFiles(p,offer.Version,async ct=>{
            if(offer.Pick)
            {
                if(int.TryParse(action,out int n)&&n>=0&&n<offer.Items.Length)
                    await OfferFiles(actor,offer.Version,[offer.Items[n]],offer.Query,false);
            }
            else if(offer.Items.Length==0&&action=="tg")await FindMaterials(p,offer.Version,"tg",offer.Query,ct);
            else if(offer.Items.Length>0&&action is "pc" or "music" or "self")
                await DeliverFiles(p,offer,action,ct);
        });
        return T("Запрос принят","Запит прийнято");
    }

    async Task DeliverFiles(BotPerson p,FileOffer offer,string action,CancellationToken ct)
    {
        var files=new List<PhonePiece>();
        bool Allowed()=>!ct.IsCancellationRequested&&SendAllowed(p,offer.Version);
        foreach(var item in offer.Items)
        {
            if(!Allowed())return;
            files.Add(await item.Resolve(ct));
            if(action=="music"&&item.Track!=null)files.Add(item.Track);
        }
        if(!Allowed())return;
        var batch=files.DistinctBy(f=>f.Path,StringComparer.OrdinalIgnoreCase).ToArray();
        if(batch.Any(x=>PhonePiece.Read(x.Path,x.Music)!=x))throw new IOException();
        if(action=="pc")
        {
            if(batch.Length>100)return;
            string result=await SendDesktop!(batch.Select(f=>f.Path).ToArray(),ct);
            Audit(p.Id,"files.pc","requested",PhoneTarget.Primary);
            if(Allowed())await Tell(p.Id,result);
            return;
        }
        if(batch.Any(x=>x.Size>FileLimit))
        {
            await Tell(p.Id,T("Файл слишком большой. Выберите отправку на ПК.","Файл завеликий. Виберіть надсилання на ПК."));
            await OfferFiles(p.Id,offer.Version,offer.Items,offer.Query,false);return;
        }
        int sent=0;
        foreach(var file in batch)
        {
            if(!Allowed())return;
            try
            {
                if(PhonePiece.Read(file.Path,file.Music)!=file)throw new IOException();
                await api.SendFile(p.Id,file.Path,ct);
                sent++;
            }
            catch(Exception){break;}
        }
        Audit(p.Id,"files.sent",sent==batch.Length?"sent":sent==0?"failed":"partial",PhoneTarget.Primary);
        if(Allowed())await Tell(p.Id,T("Отправлено","Надіслано")+$" · {sent}/{batch.Length}");
    }
}
