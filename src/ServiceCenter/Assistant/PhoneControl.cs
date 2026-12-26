// SPDX-License-Identifier: GPL-3.0-only
namespace ServiceCenter.Assistant;

internal enum PhoneTarget { Primary, Secondary, Both }
internal enum PhoneAction { Status, Show, Hide, Next, Previous, Lock, Unlock, Queue, Open, Verse, Find, Music, Video, Shot }

internal sealed partial class JarvisBotSession
{
    readonly Dictionary<long,PhoneTarget> targets=[];
    internal Func<PhoneTarget,PhoneAction,string,CancellationToken,Task<string>>? Control {get;init;}
    string TargetName(PhoneTarget target)=>target switch{
        PhoneTarget.Secondary=>T("Второй ПК","Другий ПК"),
        PhoneTarget.Both=>T("Оба ПК","Обидва ПК"),
        _=>T("Основной ПК","Основний ПК")};
    string Controls(BotPerson p)=>T("/pc 1 — основной · /pc 2 — второй · /pc both — оба",
        "/pc 1 — основний · /pc 2 — другий · /pc both — обидва")+
        (p.Has(BotRights.Projector)?T("\n/show — показать · /hide — скрыть\n/next — далее · /prev — назад",
        "\n/show — показати · /hide — сховати\n/next — далі · /prev — назад"):"")+
        (p.Has(BotRights.Queue)?"\n/queue 1":"")+(p.Has(BotRights.Search)?"\n/find "+T("текст или ссылка","текст або посилання"):"")+
        (p.Has(BotRights.Projector)?"\n/open 2":"")+(p.Has(BotRights.Verse|BotRights.Projector)?"\n/verse Ін 3:16":"")+(p.Has(BotRights.Shot)?"\n/shot":"")+
        (p.Has(BotRights.Media)?"\n/music play|pause|stop":"")+(p.Has(BotRights.Video)?"\n/video play|pause|stop"+(p.Has(BotRights.Projector)?"|show":""):"")+
        (p.Admin?T("\n/lock — запретить управление · /unlock — разрешить","\n/lock — заборонити керування · /unlock — дозволити"):"");
    async Task<bool> PhoneText(BotPerson person,string text,long age)
    {
        if(Control==null)return false;
        var id=person.Id;
        var key=text.ToLowerInvariant();
        if(key=="/pc"||key.StartsWith("/pc "))
        {
            if(age is < -2 or > 5)await Tell(id,T("Повторите выбор ПК.","Повторіть вибір ПК."));
            else
            {
                PhoneTarget? choice=key switch{"/pc 1"=>PhoneTarget.Primary,"/pc 2"=>PhoneTarget.Secondary,"/pc both"=>PhoneTarget.Both,_=>null};
                if(choice.HasValue){targets[id]=choice.Value;Audit(id,"pc","selected",choice.Value);}
                await Tell(id,TargetName(targets.GetValueOrDefault(id))+"\n"+Controls(person));
            }
            return true;
        }
        int split=key.IndexOf(' ');
        string arg=split<0?"":text[(split+1)..].Trim();
        PhoneAction? action=key.Split(' ')[0] switch{
            "/queue"=>PhoneAction.Queue,"/open"=>PhoneAction.Open,"/find"=>PhoneAction.Find,
            "/verse"=>PhoneAction.Verse,"/music"=>PhoneAction.Music,"/video"=>PhoneAction.Video,"/shot"=>PhoneAction.Shot,
            _=>key switch{
            "/status" or "состояние" or "стан"=>PhoneAction.Status,
            "/show" or "на экран" or "на екран"=>PhoneAction.Show,
            "/hide" or "скрыть слайд" or "сховати слайд"=>PhoneAction.Hide,
            "/next" or "следующий слайд" or "наступний слайд"=>PhoneAction.Next,
            "/prev" or "предыдущий слайд" or "попередній слайд"=>PhoneAction.Previous,
            "/lock"=>PhoneAction.Lock,"/unlock"=>PhoneAction.Unlock,_=>null}};
        if(action==null)return false;
        bool allowed=action switch{
            PhoneAction.Status=>person.Has(BotRights.Status),
            PhoneAction.Queue=>person.Has(BotRights.Queue),
            PhoneAction.Find=>person.Has(BotRights.Search),
            PhoneAction.Verse=>person.Has(BotRights.Verse|BotRights.Projector),
            PhoneAction.Shot=>person.Has(BotRights.Shot),
            PhoneAction.Music=>person.Has(BotRights.Media),
            PhoneAction.Video=>person.Has(BotRights.Video)&&(arg!="show"||person.Has(BotRights.Projector)),
            PhoneAction.Lock or PhoneAction.Unlock=>person.Admin,
            _=>person.Has(BotRights.Projector)};
        bool stale=action is not (PhoneAction.Status or PhoneAction.Find or PhoneAction.Queue)&&(age is < -2 or > 5);
        Audit(id,action.Value.ToString(),!allowed?"denied":arg.Length>160?"invalid":stale?"expired":"requested",targets.GetValueOrDefault(id));
        if(!allowed)await Tell(id,Denied());
        else if(arg.Length>160)await Tell(id,Controls(person));
        else if(stale)
            await Tell(id,T("Команда устарела. Повторите её.","Команда застаріла. Повторіть її."));
        else
        {
            var target=targets.GetValueOrDefault(id);
            var answer=await Control(target,action.Value,arg,life.Token);
            if(!Active||access.User(id)!=person)return true;
            if(action!=PhoneAction.Shot)await Tell(id,answer);
            else foreach(var part in answer.Split("\n\n"))
            {
                if(!Active||access.User(id)!=person)break;
                int offset=part.IndexOf("jpeg:",StringComparison.Ordinal);
                if(offset<0){await Tell(id,part);continue;}
                try{await api.SendOutput(id,part[..offset].TrimEnd(' ','·'),Convert.FromBase64String(part[(offset+5)..]),life.Token);}
                catch(Exception)when(Active){await Tell(id,T("Не удалось отправить кадр.","Не вдалося надіслати кадр."));}
            }
        }
        return true;
    }
}
