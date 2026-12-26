// SPDX-License-Identifier: GPL-3.0-only
namespace ServiceCenter.Assistant;

internal sealed partial class JarvisBotSession
{
    readonly Dictionary<long,(string Key,long Until)> personalMenus=[];
    async Task<bool> PersonalText(BotPerson person,string text)
    {
        if(text is not ("/new" or "/personal")&&!text.StartsWith("/personal ",StringComparison.Ordinal))return false;
        long id=person.Id;
        if(!person.Has(BotRights.Chat)){await Tell(id,Denied());return true;}
        if(jobs.ContainsKey(id))
        {
            await Tell(id,T("Дождитесь окончания запроса.","Дочекайтеся завершення запиту."));return true;
        }
        if(text=="/new")
        {
            conversations.Remove(id);offers.Remove(id);materials.Remove(id);ForgetSending(id);personalMenus.Remove(id);
            targets.Remove(id);Audit(id,"new","finished");
            await Tell(id,T("Новый разговор · основной ПК. Заметки и уже запущенные поручения сохранены.",
                "Нова розмова · основний ПК. Нотатки й уже запущені доручення збережено."));
            return true;
        }
        if(text!="/personal")
        {
            var note=text[10..].Trim();
            var notes=access.PersonalFor(id);
            if(note.Length is 0 or >200){await Tell(id,T("Укажите от 1 до 200 символов.","Вкажіть від 1 до 200 символів."));return true;}
            if(!notes.Contains(note,StringComparer.OrdinalIgnoreCase))
            {
                if(notes.Length>=12){await Tell(id,T("Удалите одну запись в /personal.","Видаліть один запис у /personal."));return true;}
                if(!access.SavePersonal(file,id,[..notes,note])){await Tell(id,T("Запись не сохранена.","Запис не збережено."));return true;}
                Audit(id,"personal","saved");
            }
        }
        await PersonalList(id);return true;
    }
    async Task PersonalList(long id)
    {
        var notes=access.PersonalFor(id);
        string key=Guid.NewGuid().ToString("N");
        personalMenus[id]=(key,Environment.TickCount64+180000);
        var rows=notes.Select((n,i)=>Key(T("Удалить ","Видалити ")+(i+1),$"personal:{key}:{i}")).Chunk(3).ToArray();
        string title=T("Личные заметки","Особисті нотатки")+$" · {notes.Length}/12\n";
        await Tell(id,title+string.Join("\n",notes.Select((n,i)=>$"{i+1}. {n}"))+
            T("\n/personal текст — запомнить для Вашего чата. Заметки хранятся на основном ПК и используются моделью для ответов Вам. Не сохраняйте пароли и коды.\n/new — начать новый разговор.",
              "\n/personal текст — запам’ятати для Вашого чату. Нотатки зберігаються на основному ПК й використовуються моделлю для відповідей Вам. Не зберігайте паролі й коди.\n/new — почати нову розмову."),
            rows.Length==0?null:new{inline_keyboard=rows});
    }
    async Task PersonalClick(long id,string data,string query,CancellationToken token)
    {
        var parts=data.Split(':');var notes=access.PersonalFor(id);
        bool saved=false;
        if(parts.Length==3&&access.User(id)?.Has(BotRights.Chat)==true&&!jobs.ContainsKey(id)&&
            personalMenus.TryGetValue(id,out var menu)&&menu.Key==parts[1]&&menu.Until>Environment.TickCount64&&
            int.TryParse(parts[2],out int i)&&i>=0&&i<notes.Length)
        {
            personalMenus.Remove(id);
            saved=access.SavePersonal(file,id,notes.Where((x,n)=>n!=i).ToArray());
            if(saved){conversations.Remove(id);Audit(id,"personal","removed");}
        }
        await api.Acknowledge(query,saved?T("Запись удалена","Запис видалено"):T("Откройте /personal заново","Відкрийте /personal знову"),token);
        if(saved&&Active&&access.User(id)?.Has(BotRights.Chat)==true)await PersonalList(id);
    }
}
