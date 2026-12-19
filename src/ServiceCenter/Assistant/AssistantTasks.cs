using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using ServiceCenter.Telegram.Unigram;

namespace ServiceCenter.Assistant;

public sealed class AssistantTasks(Func<string,object,CancellationToken,Task<JsonElement>> send)
{
    public static bool IsRequest(string text)=>Regex.IsMatch(text,@"(?i)^(?:пожалуйста[ ,]+|будь ласка[ ,]+)?(?:попроси|попросіть|уточни|запитай|спроси|напиши в (?:телеграм|тг|telegram))\b");
    public static bool IdentityQuestion(string text)=>Regex.IsMatch(BibleText.Normalize(text),
        @"^(?:(?:привет|привіт|а|это|це|ты|ти|вы|ви|точно|что|хто|кто|же|таки|не|случайно|випадково|вообще) )*(?:бот|робот|ии|ші|ai|человек|людина|нейросеть|нейромережа|чат гпт|chatgpt|искусственный интеллект|штучний інтелект)(?: (?:что ли|или бот|чи бот|пишет|пише|да|так))?$|^(?:а )?(?:кто ты|ты кто|вы кто|кто вы|хто ти|ти хто|хто ви|ви хто|кто это пишет|хто це пише)$");
    public static string ListQuestion(bool uk,int hour)
    {
        string hello=hour is >=5 and <12?(uk?"Доброго ранку":"Доброе утро"):hour is >=12 and <18?(uk?"Добрий день":"Добрый день"):
            hour is >=18 and <23?(uk?"Добрий вечір":"Добрый вечер"):(uk?"Вітаю":"Здравствуйте");
        return hello+(uk?"! Надішліть, будь ласка, список пісень на сьогодні.":"! Пришлите, пожалуйста, список песен на сегодня.");
    }
    public async Task<AssistantContact[]> Search(string name,CancellationToken token)
    {
        var result=await send("assistantContacts",new ContactSearch(name.Trim()),token);
        return result.Deserialize<AssistantContact[]>(BridgeProtocol.JsonOptions)??[];
    }
    public async Task<PrivateLine[]> History(AssistantContact contact,CancellationToken token)
    {
        var result=await send("assistantHistory",new PrivateHistory(contact,20),token);
        return result.Deserialize<PrivateLine[]>(BridgeProtocol.JsonOptions)??[];
    }
    public async Task Follow(Delegation job,Action<string> progress,Action<string[]> received,CancellationToken token,int pollMs=2500)
    {
        var ticket=new TaskTicket(job.TaskId,job.Contact.Account,job.Contact.Owner);
        using var hour=CancellationTokenSource.CreateLinkedTokenSource(token);hour.CancelAfter(TimeSpan.FromHours(1));
        string? state=null;int seen=0;bool declared=false;
        try
        {
            token.ThrowIfCancellationRequested();
            var result=await send("assistantDelegate",job,hour.Token);
            while(true)
            {
                hour.Token.ThrowIfCancellationRequested();
                var update=result.Deserialize<TaskUpdate>(BridgeProtocol.JsonOptions)??throw new InvalidDataException();
                if(update.State is not ("pending" or "sent"))throw new IOException("Telegram не отправил сообщение / Telegram не надіслав повідомлення.");
                if(state!=update.State){state=update.State;progress(state);}
                if(state=="sent"&&update.Lines.Length>seen)
                {
                    var incoming=update.Lines[seen..];seen=update.Lines.Length;
                    if(incoming.Any(IdentityQuestion)&&!declared)
                    {
                        hour.Token.ThrowIfCancellationRequested();
                        await send("assistantIdentify",ticket,hour.Token);declared=true;progress("identified");
                    }
                    if(incoming.Any(t=>!IdentityQuestion(t))||seen==12)
                    {
                        // Allow a multi-message list to arrive together.
                        await Task.Delay(pollMs,hour.Token);
                        var final=await send("assistantRead",ticket,hour.Token);
                        var more=final.Deserialize<TaskUpdate>(BridgeProtocol.JsonOptions)?.Lines??[];
                        if(!declared&&more.Skip(seen).Any(IdentityQuestion))
                        {await send("assistantIdentify",ticket,hour.Token);progress("identified");}
                        hour.Token.ThrowIfCancellationRequested();
                        received(more.Length>seen?[..incoming,..more.Skip(seen)]:incoming);return;
                    }
                    else progress("waiting");
                }
                await Task.Delay(pollMs,hour.Token);
                result=await send("assistantRead",ticket,hour.Token);
            }
        }
        finally
        {
            using var cleanup=new CancellationTokenSource(TimeSpan.FromSeconds(3));
            try{await send("assistantEnd",ticket,cleanup.Token);}
            catch(Exception){/* The native session also expires. Never retry the original send. */}
        }
    }
}
