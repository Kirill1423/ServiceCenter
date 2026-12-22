// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using ServiceCenter.Assistant;
using ServiceCenter.Telegram.Unigram;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    async Task<BotDraft> PhoneDraft(string input,CancellationToken ct)
    {
        var choice=await PrepareRequest(input,ct);
        ct.ThrowIfCancellationRequested();
        if(choice.History)throw new DraftError(T("История доступна на ПК.","Історія доступна на ПК."));
        var targets=choice.Contacts.Where(c=>c.ChatId>0&&c.Owner>0&&c.ChatId!=c.Owner&&c.ChatId!=botAccess?.BotId)
            .DistinctBy(c=>c.ChatId).Take(10).Select(contact=>new BotTarget(contact.Title,contact.ChatId,
                (progress,token)=>PhoneExchange(choice,contact,progress,token))).ToArray();
        if(targets.Length==0)throw new DraftError(T("Нет доступного личного чата.","Немає доступного особистого чату."));
        return new(choice.Text,targets,DelegationReply.FollowAllowed(input));
    }
    async Task<string> PhoneExchange(ContactChoice choice,AssistantContact person,Action<string> progress,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(conversations.Count>=5||conversations.ContainsKey(person.ChatId))
            throw new DraftError(T("Чат занят или выполняется пять поручений.","Чат зайнято або виконується п’ять доручень."));
        using var life=CancellationTokenSource.CreateLinkedTokenSource(assistantLife.Token,token);
        conversations.Add(person.ChatId,new ChatRun(person.ChatId,person.Title,life));RefreshAssistant();
        try
        {
            var answer=await Exchange(choice,person,(stage,_)=>progress(stage),life.Token);
            life.Token.ThrowIfCancellationRequested();
            string summary=ReplyLabel(answer.Reply)+"\n"+answer.Text;
            if(answer.Reply.State==ReplyState.List)
            {
                await ReviewJarvisList(null,answer.Reply.Titles,life.Token,report=>summary+="\n\n"+report);
                life.Token.ThrowIfCancellationRequested();
            }
            return summary;
        }
        finally{conversations.Remove(person.ChatId);if(!closingWindow)RefreshAssistant();}
    }
    async Task<bool> PhoneRemember(string text,CancellationToken ct)
    {
        if(text.Length is 0 or >400)return false;
        ct.ThrowIfCancellationRequested();
        bool saved=false;
        SubmitChange(new("note",Guid.NewGuid(),text),()=>saved=true);
        await pendingJournal.WaitAsync(ct);
        return saved;
    }
    async Task OpenPhoneChat()
    {
        if(botAccess is not {} config)return;
        try
        {
            if(!PanelVisible("telegram"))ToggleWorkspacePanel("telegram");
            if(assistantOpen)OpenAssistant(false);
            var target=new OpenJarvisChat(config.BotId,config.Username);
            if(TestJarvisTelegram!=null)await TestJarvisTelegram("openJarvisChat",target,telegramLifetime.Token);
            else if(unigramProcess?.Commands is {} commands)
                await commands.Send("openJarvisChat",target,telegramLifetime.Token);
            else throw new IOException();
        }
        catch(OperationCanceledException){}
        catch{ShowNotice(NoticeLevel.Warning,AssistantName,T("Войдите в Unigram и проверьте подключение бота.","Увійдіть в Unigram і перевірте підключення бота."));}
    }
}
