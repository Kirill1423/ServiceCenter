// SPDX-License-Identifier: GPL-3.0-only
using System.Text.Json;
using System.Windows.Controls;
using ServiceCenter;
using ServiceCenter.Assistant;
using ServiceCenter.Telegram.Unigram;

static partial class JarvisChecks
{
    static async Task Assignments(MainWindow w,PhoneApi mock)
    {
        var session=Get<JarvisBotSession>(w,"phoneBot");
        var admin=session.Requests.Single();
        Check(session.Decide(admin,true,0,true),"Admin for shared assignment checks");
        var sent=new List<Delegation>();
        int released=0;
        bool opened=false,hold=false;
        long seq=10;
        var bob=new AssistantContact(1,300,42,"Богдан");
        string[] incoming=[];
        w.JarvisPollMs=12;
        w.TestJarvisTelegram=(kind,data,ct)=>{
            ct.ThrowIfCancellationRequested();
            if(kind=="openJarvisChat")opened=data is OpenJarvisChat(123456789L,"Jarvis_TestBot");
            if(kind=="assistantDelegate")
            {
                sent.Add((Delegation)data);
                incoming=sent.Count==1?["На какой день?"]:["1. Наша песня","2. Песня 2"];
            }
            if(kind=="assistantEnd")released++;
            object result=kind=="assistantContacts"?new[]{bob,bob with{ChatId=43,Title="Богдан К."}}:
                new TaskUpdate("sent",kind=="assistantRead"&&!hold?incoming:[]);
            return Task.FromResult(JsonSerializer.SerializeToElement(result,BridgeProtocol.JsonOptions));
        };
        var pin=Get<Button>(w,"phonePin");Click(pin);
        Check(opened&&pin.Parent is DockPanel{Parent:Grid host}&&host.Children.Count==3&&host.Children[0]==pin.Parent,"Pinned bot opens by verified ID without a token");
        static string Body(JsonElement m)=>m.GetProperty("text").GetString()!;
        static string Key(JsonElement m,int row=0)=>m.GetProperty("reply_markup").GetProperty("inline_keyboard")[row][0].GetProperty("callback_data").GetString()!;
        async Task Update(long actor,string text,bool button=false)
        {
            long n=seq++;
            mock.Updates.Writer.TryWrite([button?Press(n,actor,text):Msg(n,actor,text)]);
            await Wait(()=>mock.LastOffset==n+1);
        }
        await Update(11,"/start");await Update(10,Key(mock.Sent.Last()),true);
        await Update(10,"Джарвис, узнай у «Богдан» список песен на завтра");
        Check(Body(mock.Sent.Last()).Contains("Черновик"),"Draft result · "+Body(mock.Sent.Last()));
        var draft=mock.Sent.Last();
        Check(Body(draft).Contains("завтра")&&sent.Count==0&&Key(draft,1)!=Key(draft),"Two recipients, no sending before selection");
        await Update(11,Key(draft,1),true);
        Check(sent.Count==0,"Another operator cannot approve a private draft");
        await Update(10,Key(draft,1),true);
        await Update(10,Key(draft,1),true);
        await Wait(()=>mock.Sent.Any(m=>Body(m).Contains("Точных совпадений")));
        Check(sent.Count==2&&sent.All(x=>x.Contact.ChatId==43)&&sent[1].Question.Contains("завтра")&&released==2,
            "One confirmed send, one scoped follow-up, list report and replay guard");
        await Update(11,"Какие песни завтра будут?");
        Check(Body(mock.Sent.Last()).Contains("Наша песня")&&sent.Count==2,"Answer from existing assignment without a repeated send");
        await Update(11,"Какие песни сегодня будут?");
        Check(!Body(mock.Sent.Last()).Contains("Наша песня"),"Do not confuse tomorrow with today");
        await Update(11,"/tasks");var board=mock.Sent.Last();
        Check(Body(board).Contains("Богдан К.")&&!Body(board).Contains("Черновик"),"Shared list shows confirmed task");
        await Update(11,Key(board),true);
        Check(Body(mock.Sent.Last()).Contains("Наша песня"),"Other authorized operator can view result");
        await Update(10,"Напиши Богдан: Принесите микрофон");var discarded=Key(mock.Sent.Last());
        await Update(10,"/cancel");await Update(10,discarded,true);
        Check(sent.Count==2,"Discarded draft cannot be sent");
        hold=true;
        await Update(10,"Напиши Богдан: Принесите микрофон");await Update(10,Key(mock.Sent.Last()),true);
        await Wait(()=>sent.Count==3);
        await Update(11,"/tasks");await Update(11,Key(mock.Sent.Last()),true);
        await Update(11,Key(mock.Sent.Last()),true);
        await Wait(()=>released==3&&mock.Sent.Any(x=>Body(x).Contains("Остановил оператор")));
        Check(sent.Count==3&&mock.Sent.Last().GetProperty("chat_id").GetInt64()==10,"Peer stops waiting, author receives report");
        await Update(11,"Запомни роль теста");Check(Body(mock.Sent.Last()).Contains("прав"),"Memory writes restricted");
        await Update(10,"Запомни хор в 12");await Update(11,"/memory");
        Check(Body(mock.Sent.Last()).Contains("хор в 12"),"Shared notes visible across private chats");
        using var desktop=new CancellationTokenSource();
        var done=session.TrackDesktop("Василий",93,"Встреча",desktop);
        await Update(11,"Какие поручения сейчас активны?");
        Check(Body(mock.Sent.Last()).Contains("Оператор ПК"),"Desktop assignment visible to permitted users");
        await Update(11,Key(mock.Sent.Last()),true);
        await Update(11,Key(mock.Sent.Last()),true);
        Check(desktop.IsCancellationRequested,"Phone can cancel a desktop assignment");
        done!("Завершено","");
        await Update(11,"Напиши Богдан: Тест");var pending=Key(mock.Sent.Last());
        var access=Get<JarvisBotAccess>(w,"botAccess");
        var restricted=access.User(11)! with{Rights=BotRights.Chat};
        access.Change(Get<StateStore>(w,"store").DirectoryPath+"/jarvis-bot.dpapi",0,11,restricted,"rights");
        await Update(11,pending,true);await Update(11,"/tasks");
        Check(sent.Count==3&&Body(mock.Sent.Last()).Contains("прав"),"Revoked delegation permission rechecked before sending and listing");
        w.TestJarvisTelegram=null;
    }
}
