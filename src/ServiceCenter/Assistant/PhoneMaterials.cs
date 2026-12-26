// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ServiceCenter.Assistant;

internal sealed record PhoneChange(string Preview,Func<CancellationToken,Task<string>> Apply);
internal sealed partial class JarvisBotSession
{
    internal Func<string,string,string,CancellationToken,Task<string>>? Incoming {get;init;}
    internal Func<string,CancellationToken,Task<string>>? Transcribe {get;init;}
    internal Func<string,CancellationToken,Task<PhoneChange>>? EditPreview {get;init;}
    internal Func<bool>? CanChange {get;init;}
    internal Func<long>? LockVersion {get;init;}
    sealed record Material(string Type,string File="",string Name="",string Text="",PhoneChange? Change=null)
    {
        internal readonly string Nonce=Guid.NewGuid().ToString("N");
        internal readonly long Until=Environment.TickCount64+180000;
        internal long Version;
        internal readonly Dictionary<string,BotRights> Options=[];
    }
    readonly Dictionary<long,Material> materials=[];
    string MaterialHelp(BotPerson person)=>Incoming==null?"":T("Материалы на основном ПК · пришлите фото, файл, голосовое или перешлите список.\n",
        "Матеріали на основному ПК · надішліть фото, файл, голосове або перешліть список.\n")+
        (person.Has(BotRights.Files)?"/send 2 · /send all · /musicfile 2 · /tgfile\n":"")+
        (person.Has(BotRights.Edit)?T("/edit Замени «слово» на «текст»\n","/edit Заміни «слово» на «текст»\n"):"");

    internal static string SafePhoneFile(string raw)
    {
        string name=Regex.Replace(raw,@"[^\p{L}\p{M}\p{N} ._()\-]","_").Trim(' ','.');
        if(name.Length>120)name=name[..100]+Path.GetExtension(name);
        if(Regex.IsMatch(name,@"(?i)^(con|prn|aux|nul|com\d|lpt\d)\s*\."))name="_"+name;
        return name;
    }
    async Task<bool> MaterialMessage(BotPerson p,JsonElement message,string text)
    {
        bool forward=message.TryGetProperty("forward_origin",out _);
        if(Incoming==null)return forward;
        long id=p.Id;
        JsonElement item;
        string name,kind;
        if(message.TryGetProperty("voice",out item))
        {
            if(Num(item,"file_size")>8*1024*1024||Num(item,"duration")>120){await Tell(id,T("Голосовое до двух минут и 8 МБ.","Голосове до двох хвилин і 8 МБ."));return true;}
            kind="voice";name="voice.ogg";
        }
        else if(message.TryGetProperty("photo",out var photos)&&photos.ValueKind==JsonValueKind.Array&&photos.GetArrayLength()>0)
        {item=photos[photos.GetArrayLength()-1];kind="photo";name="photo.jpg";}
        else if(message.TryGetProperty("audio",out item)||message.TryGetProperty("document",out item))
        {
            name=SafePhoneFile(Str(item,"file_name"));
            kind=Path.GetExtension(name).ToLowerInvariant() switch{
                ".pptx" or ".ppt"=>"slide",".png" or ".jpg" or ".jpeg" or ".bmp"=>"photo",
                ".mp3" or ".flac" or ".wav" or ".ogg" or ".m4a" or ".aac" or ".wma" or ".aif" or ".aiff"=>"audio",_=>""};
            if(kind==""){await Tell(id,T("Пришлите PPTX, PPT, изображение или аудио.","Надішліть PPTX, PPT, зображення або аудіо."));return true;}
        }
        else if(forward)
        {
            if(text.Length>0)await OfferMaterial(p,new("text",Text:text));
            else await Tell(id,T("Нет доступного текста или файла.","Немає доступного тексту чи файлу."));
            return true;
        }
        else if(text=="/edit"||text.StartsWith("/edit ",StringComparison.Ordinal))
        {
            if(!p.Has(BotRights.Edit)||CanChange?.Invoke()!=true){Audit(id,"edit","denied");await Tell(id,Denied());}
            else if(text.Length is <7 or >600)await Tell(id,T("/edit Замени «слово» на «текст»","/edit Заміни «слово» на «текст»"));
            else await StartMaterial(p,new("edit",Text:text[6..].Trim()){Version=LockVersion?.Invoke()??0},"edit");
            return true;
        }
        else return false;
        if(Num(item,"file_size")>JarvisBotApi.IncomingLimit||Str(item,"file_id").Length is 0 or >512)
        {await Tell(id,T("Пришлите файл до 20 МБ.","Надішліть файл до 20 МБ."));return true;}
        await OfferMaterial(p,new(kind,Str(item,"file_id"),name));return true;
    }
    async Task OfferMaterial(BotPerson p,Material m)
    {
        var keys=new List<object[]>();
        void Add(string action,string label,BotRights right)
        {
            if(action is "save" or "music" or "attach" or "queue")right|=BotRights.Import;
            if(action=="voice")right|=BotRights.Voice;
            if(action is "search" or "tgsearch")right=BotRights.Search;
            if(!p.Has(right))return;
            m.Options.Add(action,right);
            keys.Add([Key(label,"material:"+m.Nonce+":"+action)]);
        }
        switch(m.Type)
        {
            case "voice":Add("voice",T("Расшифровать","Розпізнати"),BotRights.Chat);break;
            case "slide":Add("queue",T("Сохранить в очередь","Зберегти до черги"),BotRights.Projector);
                Add("save",T("Только сохранить","Лише зберегти"),BotRights.Projector);break;
            case "audio":
                Add("music",T("В плейлист","До плейлиста"),BotRights.Media);
                Add("attach",T("Прикрепить к открытой песне","Прикріпити до відкритої пісні"),BotRights.Media);
                Add("save",T("Только сохранить","Лише зберегти"),BotRights.Media);break;
            case "change":Add("apply",T("Сохранить с резервной копией","Зберегти з резервною копією"),BotRights.Edit);break;
            default:
                if(m.Type=="photo")Add("ocr",T("Распознать текст","Розпізнати текст"),BotRights.Chat);
                else
                {
                    if(m.Type=="transcript")Add("draft",T("Подготовить поручение","Підготувати доручення"),BotRights.Send|BotRights.Chat);
                    Add("ask",T("Обсудить с Джарвисом","Обговорити з Джарвісом"),BotRights.Chat);
                    if(p.Admin&&m.Text.Length<=400)Add("note",T("В общие заметки","До спільних нотаток"),BotRights.Chat);
                }
                Add("search",T("Поиск песен на ПК","Пошук пісень на ПК"),BotRights.Status);
                Add("tgsearch",T("Поиск в выбранных чатах","Пошук у вибраних чатах"),BotRights.Status);
                break;
        }
        if(keys.Count==0){await Tell(p.Id,Denied());return;}
        keys.Add([Key(T("Отмена","Скасувати"),"material:"+m.Nonce+":cancel")]);
        m.Version=LockVersion?.Invoke()??0;
        materials[p.Id]=m;
        await Tell(p.Id,T("Основной ПК · выберите действие","Основний ПК · виберіть дію")+"\n"+(m.Change?.Preview??(m.Text.Length>0?m.Text:m.Name)),new{inline_keyboard=keys});
    }
    static bool Writes(string action)=>action is "save" or "music" or "attach" or "queue" or "note" or "apply" or "edit";
    async Task MaterialClick(long id,string data,string q,CancellationToken ct)
    {
        var parts=data.Split(':');
        if(parts.Length!=3||access.User(id) is not {} person||!materials.TryGetValue(id,out var m)||parts[1]!=m.Nonce||
            Environment.TickCount64>=m.Until||parts[2]!="cancel"&&(!m.Options.TryGetValue(parts[2],out var right)||!person.Has(right)))
        {await api.Acknowledge(q,T("Недоступно","Недоступно"),ct);return;}
        materials.Remove(id);
        var action=parts[2];
        await api.Acknowledge(q,action=="cancel"?T("Отменено","Скасовано"):T("Принято","Прийнято"),ct);
        if(action=="cancel"||!Active||access.User(id)!=person)return;
        Audit(id,"material."+action,"requested",PhoneTarget.Primary);
        if(action=="draft")
        {
            if(CanChange?.Invoke()!=true||m.Version!=LockVersion?.Invoke()){await Tell(id,Denied());return;}
            var phrase=m.Text.Trim().TrimEnd('.','!','?');
            if(!await SendingText(person,phrase)&&!await AssignmentText(person,phrase))
                await Tell(id,T("Уточните поручение текстом.","Уточніть доручення текстом."));
            return;
        }
        if(action=="ask")
        {
            if(jobs.Count>=3||jobs.ContainsKey(id)){await Tell(id,T("Джарвис занят","Джарвіс зайнятий"));return;}
            _=Answer(id,m.Text);return;
        }
        await StartMaterial(person,m,action);
    }
    async Task StartMaterial(BotPerson p,Material m,string action)
    {
        if(jobs.Count>=3||jobs.ContainsKey(p.Id)){await Tell(p.Id,T("Джарвис занят","Джарвіс зайнятий"));return;}
        var task=CancellationTokenSource.CreateLinkedTokenSource(life.Token);
        task.CancelAfter(TimeSpan.FromMinutes(3));jobs[p.Id]=task;
        _=ProcessMaterial(p,m,action,task);
    }
    async Task ProcessMaterial(BotPerson person,Material item,string action,CancellationTokenSource task)
    {
        long id=person.Id;
        string path="",folder="";
        var ct=task.Token;
        bool Allowed()=>Active&&!ct.IsCancellationRequested&&access.User(id)==person;
        bool Locked()=>Writes(action)&&(CanChange?.Invoke()!=true||LockVersion?.Invoke()!=item.Version);
        try
        {
            if(Locked()){await Tell(id,Denied());return;}
            if(item.File.Length>0)
            {
                folder=Directory.CreateTempSubdirectory("ServiceCenter-").FullName;
                path=Path.Combine(folder,item.Name);
                await api.Download(item.File,path,ct);
            }
            if(!Allowed())return;
            if(Locked()){await Tell(id,Denied());return;}
            if(action=="edit")
            {
                var change=await EditPreview!(item.Text,ct);
                if(Allowed()&&!Locked()){Audit(id,"edit","preview");await OfferMaterial(person,new("change",Change:change));}
                return;
            }
            string result=action switch{
                "apply"=>await item.Change!.Apply(ct),
                "voice"=>await Transcribe!(path,ct),
                _=>await Incoming!(action,path,item.Text,ct)};
            if(!Allowed())return;
            if(action=="apply")Audit(id,"edit","saved",PhoneTarget.Primary);
            if(action=="voice"&&result.Trim().Length==0)await Tell(id,T("Речь не распознана.","Мовлення не розпізнано."));
            else if(action=="voice")await OfferMaterial(person,new("transcript",Text:result.Trim()));
            else await Tell(id,result);
        }
        catch(Exception)
        {
            if(Active&&access.User(id)==person)Audit(id,"material."+action,"failed");
            if(Active&&access.User(id)==person)
                await Tell(id,action=="voice"?T("Не удалось распознать голос. Проверьте компонент распознавания на основном ПК.","Не вдалося розпізнати голос. Перевірте компонент розпізнавання на основному ПК."):
                    T("Действие не выполнено. Проверьте файл, открытый слайд и доступ на ПК.","Дію не виконано. Перевірте файл, відкритий слайд і доступ на ПК."));
        }
        finally
        {
            jobs.Remove(id);task.Dispose();
            try{if(path!="")File.Delete(path);if(folder!="")Directory.Delete(folder);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
}
