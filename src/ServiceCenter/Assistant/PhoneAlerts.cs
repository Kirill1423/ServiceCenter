// SPDX-License-Identifier: GPL-3.0-only
namespace ServiceCenter.Assistant;

[Flags]
internal enum BotAlerts
{
    Progress=1,Results=2,Requests=4,Assignments=8,Link=16,Display=32,Guard=64,
    Shared=Assignments|Link|Display|Guard, All=Progress|Results|Requests|Shared,Default=All&~Assignments
}
internal static class BotAlertRules
{
    internal static BotAlerts Available(BotPerson p)=>
        (p.Admin?BotAlerts.Requests:0)|
        (p.Has(BotRights.Send|BotRights.Chat)?BotAlerts.Progress|BotAlerts.Results|BotAlerts.Assignments:0)|
        (p.Has(BotRights.Status)?BotAlerts.Link|BotAlerts.Display|BotAlerts.Guard:0);

    internal static readonly (BotAlerts Kind,string Ru,string Ua)[] Categories=[
        (BotAlerts.Progress,"Мои поручения · отправка","Мої доручення · надсилання"),
        (BotAlerts.Results,"Мои поручения · итог","Мої доручення · підсумок"),
        (BotAlerts.Requests,"Заявки на доступ","Заявки на доступ"),
        (BotAlerts.Assignments,"Завершение других поручений","Завершення інших доручень"),
        (BotAlerts.Link,"Связь между ПК","Зв’язок між ПК"),
        (BotAlerts.Display,"Подключение проекторов","Підключення проєкторів"),
        (BotAlerts.Guard,"Блокировка управления","Блокування керування")];
}

internal sealed partial class JarvisBotSession
{
    readonly Dictionary<long,(string Key,long Until)> alertMenus=[];
    async Task AlertMenu(BotPerson person)
    {
        var id=person.Id;
        string key=Guid.NewGuid().ToString("N");
        alertMenus[id]=(key,Environment.TickCount64+300000);
        var rows=new List<object[]>();
        foreach(var (flag,ru,ua) in BotAlertRules.Categories)
        {
            if(!BotAlertRules.Available(person).HasFlag(flag))continue;
            if((flag&BotAlerts.Shared)!=0&&!access.SharedAlerts.HasFlag(flag))continue;
            rows.Add([Key((access.Subscribed(id,flag)?"✓ ":"○ ")+T(ru,ua),$"alerts:{key}:{(int)flag}")]);
        }
        if(rows.Count==0){await Tell(id,Denied());return;}
        await Tell(id,T("Ваши уведомления · без звука\nНажмите, чтобы изменить. ✓ — включено. Ответы на команды приходят всегда.",
            "Ваші сповіщення · без звуку\nНатисніть, щоб змінити. ✓ — увімкнено. Відповіді на команди надходять завжди."),new{inline_keyboard=rows});
    }
    async Task AlertClick(long id,string data,string query,CancellationToken token)
    {
        string[] parts=data.Split(':');
        string result=T("Откройте /notifications заново","Відкрийте /notifications знову");
        var person=access.User(id);
        bool saved=false;
        if(person!=null&&parts.Length==3&&alertMenus.TryGetValue(id,out var menu)&&menu.Key==parts[1]&&
            menu.Until>Environment.TickCount64&&int.TryParse(parts[2],out int number)&&
            BotAlertRules.Categories.Any(x=>(int)x.Kind==number)&&BotAlertRules.Available(person).HasFlag((BotAlerts)number)&&
            (((BotAlerts)number&BotAlerts.Shared)==0||access.SharedAlerts.HasFlag((BotAlerts)number)))
        {
            alertMenus.Remove(id);
            try{saved=access.SaveAlerts(file,id,access.Preferences(id)^(BotAlerts)number);}
            catch(Exception){saved=false;}
            result=saved?T("Сохранено","Збережено"):T("Не удалось сохранить","Не вдалося зберегти");
        }
        await api.Acknowledge(query,result,token);
        if(saved&&Active&&person!=null&&access.User(id)==person)await AlertMenu(person);
    }

    void SharedAssignment(Assignment item)
    {
        if(!Active||!Ready)return;
        _=Broadcast(BotAlerts.Assignments,T("Завершено общее поручение · ","Завершено спільне доручення · ")+
            item.At.ToString("HH:mm")+" · /tasks",item.Owner.Id);
    }
    async Task Broadcast(BotAlerts category,string text,long except=0)
    {
        foreach(var person in access.People)
        {
            if(!Active||!Ready)return;
            if(person.Id==except||!access.Subscribed(person.Id,category))continue;
            await Tell(person.Id,text);
        }
    }

    readonly bool?[] previous=new bool?[5],candidate=new bool?[5];
    internal void Observe(bool? linked,bool locked,bool? lost,bool? otherLocked,bool? otherLost)
    {
        if(!Active||!Ready)return;
        // Baseline after start or reconnection. Require two successive readings for a change.
        var events=new Dictionary<BotAlerts,List<string>>();
        void Check(int index,bool? value,BotAlerts category,string whenTrue,string whenFalse)
        {
            if(previous[index]==null||value==null){previous[index]=candidate[index]=value;return;}
            if(candidate[index]!=value){candidate[index]=value;return;}
            if(previous[index]==value)return;
            previous[index]=value;
            if(!events.TryGetValue(category,out var lines))events[category]=lines=[];
            lines.Add(value.Value?whenTrue:whenFalse);
        }
        Check(0,linked,BotAlerts.Link,T("Связь со вторым ПК восстановлена","Зв’язок із другим ПК відновлено"),
            T("Нет связи со вторым ПК","Немає зв’язку з другим ПК"));
        void Screen(int n,string label,bool? guard,bool? missing)
        {
            Check(n,guard,BotAlerts.Guard,label+T("управление заблокировано","керування заблоковано"),label+T("управление разрешено","керування дозволено"));
            Check(n+1,missing,BotAlerts.Display,label+T("проектор отключён","проєктор відключено"),label+T("проектор снова подключён","проєктор знову підключено"));
        }
        Screen(1,T("Основной ПК · ","Основний ПК · "),locked,lost);
        Screen(3,T("Второй ПК · ","Другий ПК · "),otherLocked,otherLost);
        foreach(var (category,lines) in events)_=Broadcast(category,string.Join("\n",lines));
    }
}
