// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using System.Windows;
using System.Windows.Controls;
using ServiceCenter;
using ServiceCenter.Assistant;

static partial class JarvisChecks
{
    static string TestKey=>"123456789:"+new string('x',35);
    sealed class PhoneApi:HttpMessageHandler
    {
        internal Channel<object[]> Updates=Channel.CreateUnbounded<object[]>();
        internal List<JsonElement> Sent=[];
        internal bool Conflict,FailNext,PhotoSent;
        internal byte[] Sample=[];
        internal int Downloaded;
        internal long LastOffset=-5;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r,CancellationToken ct)
        {
            if(r.RequestUri!.Segments[^1]=="file_1.pptx")
            {
                Downloaded++;
                return new(HttpStatusCode.OK){Content=new ByteArrayContent(Sample)};
            }
            if(r.RequestUri!.Segments[^1]=="sendPhoto")
            {
                var parts=((MultipartFormDataContent)r.Content!).ToDictionary(x=>x.Headers.ContentDisposition!.Name!.Trim('"'));
                PhotoSent=await parts["disable_notification"].ReadAsStringAsync(ct)=="true"&&
                    await parts["chat_id"].ReadAsStringAsync(ct)=="12345"&&
                    (await parts["photo"].ReadAsByteArrayAsync(ct)) is [255,216,255,217];
                return new(HttpStatusCode.OK){Content=new StringContent("{\"ok\":true,\"result\":true}",Encoding.UTF8,"application/json")};
            }
            using var doc=JsonDocument.Parse(await r.Content!.ReadAsStringAsync(ct));
            var data=doc.RootElement;
            object result;
            switch(r.RequestUri!.Segments[^1])
            {
                case "getFile":result=new{file_path="documents/file_1.pptx"};break;
                case "getMe":result=new{id=123456789L,username="Jarvis_TestBot",is_bot=true};break;
                case "getWebhookInfo":result=new{url=Conflict?"https://example.org":""};break;
                case "getUpdates":
                    LastOffset=data.GetProperty("offset").GetInt64();
                    result=await Updates.Reader.ReadAsync(ct);if(FailNext){FailNext=false;throw new HttpRequestException("offline");}break;
                case "sendMessage":Sent.Add(data.Clone());result=true;break;
                case "answerCallbackQuery":result=true;break;
                default:throw new InvalidOperationException();
            }
            return new(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(new{ok=true,result}),Encoding.UTF8,"application/json")};
        }
    }
    static object Msg(long n,long id,string text,string type="private",int age=0)=>new{update_id=n,message=new{
        from=new{id,first_name="Оператор",is_bot=false},chat=new{id,type},text,date=DateTimeOffset.UtcNow.AddSeconds(-age).ToUnixTimeSeconds()}};
    static object Press(long n,long id,string data)=>new{update_id=n,callback_query=new{id="button",from=new{id},
        message=new{chat=new{id,type="private"}},data}};
    static async Task PhoneAccess()
    {
        string file=Path.Combine(root,"test.dpapi");
        var mock=new PhoneApi{Conflict=true};using var http=new HttpClient(mock);
        var api=new JarvisBotApi(TestKey,http);
        try{await api.Identity(default);throw new Exception("Webhook conflict missed");}
        catch(BotFailure e){Check(e.Status==409&&!e.ToString().Contains(TestKey),"Webhook conflict, no token in errors");}
        mock.Conflict=false;
        await api.SendOutput(12345,"ПК",[255,216,255,217],default);
        Check(mock.PhotoSent,"Silent output attachment delivered to the selected chat");
        var (bot,name)=await api.Identity(default);
        var config=new JarvisBotAccess(bot,name,TestKey,log:[new(DateTimeOffset.UtcNow.AddDays(-31),1,"expired",2)]);
        config.Save(file);config=JarvisBotAccess.Load(file);
        Check(config.Log.Length==0&&!Encoding.UTF8.GetString(File.ReadAllBytes(file)).Contains(TestKey),"Protected bot storage and 30 day retention");
        var prompts=new List<Turn[]>();
        var slow=new TaskCompletionSource<string>();
        JarvisBotSession New()=>new(api,config,file,false,()=>true,_=>{},_=>{},
            (turns,token)=>{prompts.Add(turns);return turns[^1].content=="slow"?slow.Task:Task.FromResult("ответ");},()=>"ready",()=>"память");
        var session=New();var run=session.Run();
        void Push(params object[] data)=>mock.Updates.Writer.TryWrite(data);
        const long admin=5088776633L,other=6000100010L;
        Check(mock.LastOffset==-1,"Flush pending updates at service start");
        Push(Msg(40,admin,"/start"));await Wait(()=>mock.LastOffset==41);
        Push(Msg(41,other,"/start","group"),Msg(42,other,"/start",age:150),Msg(43,admin,"/start"));
        await Wait(()=>mock.LastOffset==44);
        Check(session.Requests.Length==1&&mock.Sent.Count==1&&config.People.Length==0,"Only fresh private requests, never first-user admin");
        var first=session.Requests.Single();
        Check(!session.Decide(first,true,other,true)&&session.Decide(first,true,0,true)&&!session.Decide(first,true,0,true),"Local bootstrap, one-time request");
        Check(!config.Change(file,0,admin,null,"remove")&&JarvisBotAccess.Load(file).User(admin)?.Admin==true,"Last admin retained on disk");
        Push(Msg(44,other,"/start"),Msg(45,other,"/start"),Msg(46,other,"secret"));
        await Wait(()=>mock.LastOffset==47);
        var key=mock.Sent.Last().GetProperty("reply_markup").GetProperty("inline_keyboard")[0][0].GetProperty("callback_data").GetString()!;
        Push(Press(47,other,key));await Wait(()=>mock.LastOffset==48);
        Check(prompts.Count==0&&config.User(other)==null&&session.Requests.Length==1,"No self approval, no unknown chats reach the model");
        Push(Press(48,admin,key),Press(49,admin,key));await Wait(()=>mock.LastOffset==50);
        Check(config.User(other) is {Admin:false} op&&op.Has(BotRights.Edit)&&!op.Has(BotRights.Delete)&&config.Log.Length==2,"Phone approval, slide editing permission, callback replay blocked");
        Push(Msg(50,admin,"private"),Msg(51,other,"other"),Msg(51,other,"duplicate"),Msg(52,other,"/status"),
            new{update_id=53,message=new{from=new{id=other,is_bot=false},chat=new{id=other,type="private"},forward_origin=new{},date=DateTimeOffset.UtcNow.ToUnixTimeSeconds(),text="forwarded"}});
        await Wait(()=>mock.LastOffset==54);
        Check(prompts.Count==2&&prompts[1].All(x=>!x.content.Contains("private"))&&mock.Sent.Last().GetProperty("text").GetString()=="ready","Private turns, status and duplicate/forward guards");
        config.Change(file,0,other,config.User(other)! with{Rights=BotRights.Status},"rights");
        Push(Msg(54,other,"blocked"),Msg(55,admin,"slow"));await Wait(()=>mock.LastOffset==56);
        int sent=mock.Sent.Count;session.Stop();slow.SetResult("late");
        try{await run;}catch(OperationCanceledException){}
        await Task.Delay(35);
        Check(prompts.Count==3&&mock.Sent.Count==sent,"Revoked permission and cancelled late response");
        var restored=New();var reconnect=restored.Run();
        Push(Msg(56,admin,"offline"));await Wait(()=>mock.LastOffset==57);
        mock.FailNext=true;Push(Msg(57,admin,"disconnect"));
        await Wait(()=>!mock.FailNext);
        Push(Press(58,admin,key),Msg(59,admin,"old",age:300),Msg(60,admin,"/status"));
        await Wait(()=>mock.LastOffset==61);
        Check(mock.Sent.Count==sent+1&&mock.Sent.Last().GetProperty("text").GetString()=="ready"&&prompts.Count==3,
            "Reconnect resumes cursor, skips stale commands and old approvals");
        restored.Stop();try{await reconnect;}catch(OperationCanceledException){}
        int applied=0,processed=0;
        long version=1;
        var routed=new List<(PhoneTarget,PhoneAction)>();
        Check(PhonePhrases.Parse("Джарвис, пожалуйста, на обоих ПК покажи следующий слайд!") is ("/next",PhoneTarget.Both)
            &&PhonePhrases.Parse("Постав музику на паузу на другому ПК") is ("/music pause",PhoneTarget.Secondary)
            &&PhonePhrases.Parse("Виведи Ів 3:16 на екран") is ("/verse ів 3:16",null)
            &&PhonePhrases.Parse("Найди в Библии Бог есть любовь") is ("/find бог есть любовь",null)
            &&PhonePhrases.Parse("Выведи видео на экран") is ("/video show",null)
            &&PhonePhrases.Parse("Открой песню № 2 из очереди") is ("/open 2",null),"RU/UK operator phrases and exact arguments");
        Check(new[]{"Не покажи слайд","Покажи слайд?","Как включи музыку","Следующий слайд и останови видео",
            "Покажи слайд\nна втором ПК","Покажи слайд на втором ПК на обоих ПК","Разблокируй управление","/next"}
            .All(s=>PhonePhrases.Parse(s)==null),"No embedded, ambiguous or administrative phrases");
        var test=new JarvisBotSession(api,config,file,false,()=>true,_=>{},_=>{},(_,_)=>Task.FromResult(""),()=>"ready",()=>"")
        {CanChange=()=>true,LockVersion=()=>version,
            Incoming=(a,path,t,c)=>{processed++;return Task.FromResult("received");},
            EditPreview=(text,ct)=>Task.FromResult(new PhoneChange("preview",_=>{applied++;return Task.FromResult("saved");})),
            Control=(target,action,arg,_)=>{routed.Add((target,action));return Task.FromResult("ok");}};
        var loop=test.Run();Push(Msg(61,admin,"/next"));await Wait(()=>mock.LastOffset==62);
        Push(Msg(62,admin,"/pc both"),Msg(63,admin,"/next"),Msg(64,other,"/status"),Msg(65,other,"/unlock"),
            Msg(66,other,"Покажи слайд"),Msg(67,admin,"Скрой слайд",age:20),Msg(68,admin,"/pc 2"),Msg(69,admin,"/unlock"));
        await Wait(()=>mock.LastOffset==70);
        Push(Msg(70,other,"/queue"),Msg(71,other,"/shot"),Msg(72,other,"/music play"),
            Msg(73,admin,"На основному ПК постав відео на паузу"),Msg(74,admin,"/verse Ін 3:16"),Msg(75,admin,"Открой песню 2"));
        await Wait(()=>mock.LastOffset==76);
        Check(routed.SequenceEqual([(PhoneTarget.Both,PhoneAction.Next),(PhoneTarget.Primary,PhoneAction.Status),
            (PhoneTarget.Secondary,PhoneAction.Unlock),(PhoneTarget.Primary,PhoneAction.Queue),
            (PhoneTarget.Primary,PhoneAction.Video),(PhoneTarget.Secondary,PhoneAction.Verse),(PhoneTarget.Secondary,PhoneAction.Open)]),"Private targets, one-off routing, admin unlock, projector permission and expiry");
        string Option(int row)=>mock.Sent.Last().GetProperty("reply_markup").GetProperty("inline_keyboard")[row][0].GetProperty("callback_data").GetString()!;
        Push(new{update_id=76,message=new{from=new{id=admin,is_bot=false},chat=new{id=admin,type="private"},
            date=DateTimeOffset.UtcNow.ToUnixTimeSeconds(),forward_origin=new{},text="/next"}});
        await Wait(()=>mock.LastOffset==77);
        var note=Option(1);
        Check(routed.Count==7&&processed==0,"Forwarded commands treated as material");
        Push(Press(77,other,note),Press(78,admin,note),Press(79,admin,note));
        await Wait(()=>mock.LastOffset==80);
        Check(processed==1,"Only the owner can process a forwarded message once");
        Push(Msg(80,admin,"/edit исправь"));
        await Wait(()=>mock.LastOffset==81);
        string change=Option(0);version++;
        Push(Press(81,admin,change));await Wait(()=>mock.LastOffset==82);
        Check(applied==0,"Guard invalidates slide confirmation");
        Push(Msg(82,admin,"/edit исправь"));await Wait(()=>mock.LastOffset==83);
        change=Option(0);Push(Press(83,admin,change),Press(84,admin,change));await Wait(()=>mock.LastOffset==85);
        Check(applied==1,"Explicit single-use slide edit");
        Check(!JarvisBotSession.SafePhoneFile("../../test.pptx").Contains('/'),"No remote directory names");
        mock.Sample=[1,2,3];
        Push(new{update_id=85,message=new{from=new{id=admin,is_bot=false},chat=new{id=admin,type="private"},
            date=DateTimeOffset.UtcNow.ToUnixTimeSeconds(),document=new{file_name="../test.pptx",file_size=3,file_id="File1"}}});
        await Wait(()=>mock.LastOffset==86);
        Check(mock.Downloaded==0,"No download until action selected");
        var save=Option(1);
        Push(Press(86,other,save),Press(87,admin,save),Press(88,admin,save));
        await Wait(()=>mock.LastOffset==89&&processed==2);
        Check(mock.Downloaded==1,"One scoped material download");
        Push(Msg(89,other,"/notifications"));await Wait(()=>mock.LastOffset==90);
        var toggle=Option(0);
        Check(toggle.EndsWith(":"+((int)BotAlerts.Link)),"Only relevant notification switches");
        Push(Press(90,admin,toggle),Press(91,other,toggle),Press(92,other,toggle));await Wait(()=>mock.LastOffset==93);
        var loaded=JarvisBotAccess.Load(file);
        Check(!loaded.Subscribed(other,BotAlerts.Link)&&loaded.Subscribed(admin,BotAlerts.Link),"Private, persistent single-use toggle");
        int start=mock.Sent.Count;
        test.Observe(true,false,false,false,false);
        test.Observe(false,false,false,null,null);
        test.Observe(true,false,false,false,false);
        Check(mock.Sent.Count==start,"No startup or transient link alert");
        for(int i=0;i<4;i++)test.Observe(false,false,false,null,null);
        await Wait(()=>mock.Sent.Count>start);
        Check(mock.Sent.Count==start+1&&mock.Sent.Last().GetProperty("chat_id").GetInt64()==admin&&
            mock.Sent.Last().GetProperty("disable_notification").GetBoolean(),"One silent alert for subscribed operator");
        config.SaveAlerts(file,0,BotAlerts.Shared&~BotAlerts.Display);
        for(int i=0;i<3;i++)test.Observe(false,false,true,null,null);
        Check(mock.Sent.Count==start+1&&!JarvisBotAccess.Load(file).Subscribed(admin,BotAlerts.Display),"PC policy overrides individual choice");
        config.SaveAlerts(file,admin,config.Preferences(admin)|BotAlerts.Assignments);
        using var desktopLife=new CancellationTokenSource();
        test.TrackDesktop("hidden name",45,"hidden request",desktopLife)!("done","hidden reply");
        await Wait(()=>mock.Sent.Count==start+2);
        Check(!mock.Sent.Last().ToString().Contains("hidden"),"Shared notification omits private assignment contents");
        var legacy=new BotPerson(other,"Legacy",Rights:(BotRights)63);
        Check(legacy.Effective==BotRights.Operator&&!legacy.Has(BotRights.Delete),"Existing operator permissions preserved");
        var limited=config.User(other)! with{Rights=BotRights.Custom|BotRights.Media|BotRights.Projector};
        config.Change(file,0,other,limited,"rights");test.Forget(other);
        int before=routed.Count;
        Push(Msg(93,other,"/show"),Msg(94,other,"/shot"),Msg(95,other,"/music pause"),Msg(96,other,"/video play"),
            Msg(97,other,"/verse private_marker"),Msg(98,other,"/edit private_marker"),Msg(99,other,"/send private_marker"));
        await Wait(()=>mock.LastOffset==100);
        Check(routed.Skip(before).SequenceEqual([(PhoneTarget.Primary,PhoneAction.Show),(PhoneTarget.Primary,PhoneAction.Music)]),
            "Independent presentation, snapshot, music, video and verse permissions");
        var history=JarvisBotAccess.Load(file);
        Check(history.User(other)==limited&&history.Log.Any(e=>e.Actor==other&&e.Action=="Shot"&&e.Result=="denied")&&
            history.Log.Any(e=>e.Device==PhoneTarget.Both&&e.Action=="Next")&&
            !JsonSerializer.Serialize(history.Log).Contains("private_marker"),"Protected audit retains actor and target but no content");
        test.Stop();try{await loop;}catch(OperationCanceledException){}
        config.Change(file,0,other,new BotPerson(other,"Second"),"rights");
        prompts.Clear();
        var memoryBot=New();var runMemory=memoryBot.Run();
        Push(Msg(100,admin,"offline"));await Wait(()=>mock.LastOffset==101);
        Push(Msg(101,admin,"/personal private_alf"),Msg(102,other,"/personal private_bet"));
        await Wait(()=>mock.LastOffset==103);
        string remove=Option(0);
        var persisted=JarvisBotAccess.Load(file);
        Check(persisted.PersonalFor(admin).Single()=="private_alf"&&persisted.PersonalFor(other).Single()=="private_bet"&&
            !JsonSerializer.Serialize(persisted.Log).Contains("private_")&&!Encoding.UTF8.GetString(File.ReadAllBytes(file)).Contains("private_"),"Protected personal memory outside activity log");
        Push(Press(103,admin,remove),Msg(104,admin,"question A"),Msg(105,other,"question B"));
        await Wait(()=>mock.LastOffset==106&&prompts.Count==2);
        Check(prompts[0][0].content.Contains("private_alf")&&!prompts[0][0].content.Contains("private_bet")&&
            prompts[1][0].content.Contains("private_bet")&&!prompts[1][0].content.Contains("private_alf"),"Each phone gets its own facts only");
        Push(Msg(106,admin,"/new"),Msg(107,admin,"fresh"),Press(108,other,remove),Press(109,other,remove));
        await Wait(()=>mock.LastOffset==110&&prompts.Count==3);
        Check(prompts[2].Length==2&&prompts[2][0].content.Contains("private_alf")&&config.PersonalFor(other).Length==0,
            "New chat keeps explicit notes, deletion is personal and single-use");
        config.Change(file,0,admin,config.User(admin)!,"rights");
        Check(config.PersonalFor(admin).Length==1&&config.Connect(111,"AnotherBot",TestKey).Personal.Count==0,"Access edits preserve notes, changing bot isolates them");
        memoryBot.Stop();try{await runMemory;}catch(OperationCanceledException){}
        Check(PhonePhrases.Parse("Открой третью песню на обоих компьютерах") is ("/open 3",PhoneTarget.Both)
            &&PhonePhrases.Parse("Покажи второй куплет") is ("/stanza 2",null)
            &&PhonePhrases.Parse("Выведи Иоанна 3:16 только на основном компьютере") is ("/verse иоанна 3:16",PhoneTarget.Primary)
            &&PhonePhrases.Parse("Останови музыку и верни фон") is ("/stopbackground",null)
            &&PhonePhrases.Parse("Что сейчас показывается на втором компьютере?") is ("/status",PhoneTarget.Secondary),"Audit requests 5/5");
        Check(PhonePhrases.Parse("Ні, покажи третій куплет") is ("/stanza 3",null)
            &&PhonePhrases.Parse("Повтори приспів") is ("/chorus 1",null),"Correction and repeat");
        Check(SongCommands.Section(["1. Мир","продолжение","Приспів","2. Свет"],false,2)==3
            &&SongCommands.Section(["Куплет 2","Куплет 2"],false,2)==-1
            &&SongCommands.Suggest(["Свет","Поём","Мир","Поём"],false,2)==2,"Stanza boundaries and unlabelled suggestion");
        var queueSample=new List<string>{"Мир.pptx","Свет дня.pptx","Свет утра.pptx"};
        Check(JarvisBotSession.Describe("/open 3",false)=="Открыть песню № 3"&&
            JarvisBotSession.Describe("/next",true)=="Наступний слайд"&&
            !JarvisBotSession.PossibleInstruction("Как лучше оформить слайды?")&&
            !JarvisBotSession.PossibleInstruction("Не переключай слайды"),"Human-readable commands and excluded questions");
        var remoteId=Guid.NewGuid();
        var actionsTaken=new List<(PhoneTarget,PhoneAction,string)>();
        var dialogue=new JarvisBotSession(api,config,file,false,()=>true,_=>{},_=>{},
            (_,_)=>Task.FromResult("stream next"),()=>"ready",()=>""){
            Paired=()=>true,QueueSnapshot=()=>queueSample.ToArray(),
            Control=(dest,kind,arg,_)=>{actionsTaken.Add((dest,kind,arg));return Task.FromResult(kind==PhoneAction.SelectionList?$"{remoteId:N}|0|2|1. Мир\n2. Свет":"ok");}};
        var conversation=dialogue.Run();
        Push(Msg(110,admin,"offline"));await Wait(()=>mock.LastOffset==111);
        Push(Msg(111,admin,"Найди песню «Свет»"),Msg(112,admin,"Открой вторую"));
        await Wait(()=>mock.LastOffset==113);
        Check(actionsTaken.SequenceEqual([(PhoneTarget.Primary,PhoneAction.Open,"3")]),"Ordinal maps to latest hall results");
        Push(Msg(113,admin,"Покажи второй куплет"),Msg(114,admin,"Трансляция"));
        await Wait(()=>mock.LastOffset==115);
        Check(actionsTaken.Count==2&&actionsTaken.Last()==(PhoneTarget.Secondary,PhoneAction.Stanza,"2"),"One-off target clarification");
        Push(Msg(115,admin,"Найди песню «Свет»"));await Wait(()=>mock.LastOffset==116);
        queueSample.Reverse();
        Push(Msg(116,admin,"Открой вторую"),Msg(117,admin,"Хочется увидеть продолжение слайдов"));
        await Wait(()=>mock.LastOffset==118);
        Check(actionsTaken.Count==2,"Changed queue expires the list and model proposal cannot execute");
        Push(Msg(118,admin,"Выполни"));await Wait(()=>mock.LastOffset==119);
        Check(actionsTaken.Count==3&&actionsTaken.Last()==(PhoneTarget.Secondary,PhoneAction.Next,""),"Model suggestion confirmed through command checks");
        Push(Msg(119,admin,"Покажи очередь на трансляции"),Msg(120,admin,"Відкрий другу"));
        await Wait(()=>mock.LastOffset==121);
        Check(actionsTaken.Count==5&&actionsTaken.Last()==(PhoneTarget.Secondary,PhoneAction.SelectionOpen,$"{remoteId:N} 2"),"Stream choice keeps its original target and ticket");
        Push(Msg(121,admin,"Найди песню «Свет» на втором ПК"),Msg(122,admin,"Открой вторую",age:10));
        await Wait(()=>mock.LastOffset==123);
        Check(actionsTaken.Count==6&&actionsTaken.Last().Item2==PhoneAction.SelectionList,"Expired stream choice cannot run");
        dialogue.Stop();try{await conversation;}catch(OperationCanceledException){}
        Check(config.Connect(111,"AnotherBot",TestKey).People.Length==0,"No implicit transfer of operators");
    }
    static async Task PhoneWindow(MainWindow w,bool live)
    {
        if(Environment.GetEnvironmentVariable("SC_TEST_VOICE") is {Length:>0} fixture)
        {
            var settings=Get<AppState>(w,"state");
            string old=settings.ComponentParent;
            try
            {
                settings.ComponentParent=fixture;
                var probe=typeof(MainWindow).GetMethod("PhoneVoice",BindingFlags.Instance|BindingFlags.NonPublic)!;
                string transcript=await (Task<string>)probe.Invoke(w,[Path.Combine(fixture,"probe.ogg"),CancellationToken.None])!;
                Check(transcript.Contains("пес",StringComparison.OrdinalIgnoreCase),"Local voice recognition · "+transcript);
            }
            finally{settings.ComponentParent=old;}
        }
        var mock=new PhoneApi();using var http=new HttpClient(mock);
        w.BotConnection=token=>new(token,http);
        void Call(string method,params object[] args)=>typeof(MainWindow).GetMethod(method,BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(w,args);
        Call("AssistantPreferences");w.UpdateLayout();
        var form=Get<Dictionary<string,StackPanel>>(w,"settingsForms")["assistant"];
        var panel=form.Children.OfType<StackPanel>().Single(p=>Equals(p.Tag,"BotSettings"));
        T Widget<T>(string tag) where T:FrameworkElement=>Descend(panel).OfType<T>().Single(x=>Equals(x.Tag,tag));
        IEnumerable<FrameworkElement> Descend(FrameworkElement parent)
        {
            foreach(var child in LogicalTreeHelper.GetChildren(parent).OfType<FrameworkElement>())
            {yield return child;foreach(var item in Descend(child))yield return item;}
        }
        var field=Widget<PasswordBox>("BotToken");
        field.Password=TestKey;Click(Widget<Button>("BotConnect"));await Wait(()=>!Get<bool>(w,"botBusy"));
        Check(field.Password==""&&Get<JarvisBotAccess>(w,"botAccess").BotId==123456789L&&
            !Descend(panel).OfType<Button>().Any(x=>Equals(x.Tag,"BotStart")),"Masked setup, no bot outside service");
        var avatar=w.BotAvatar();
        Check(avatar.Length>2000&&avatar[0]==255&&avatar[1]==216,"Jarvis avatar JPEG");
        Call("SetService",true);Click(Widget<Button>("BotStart"));
        mock.Updates.Writer.TryWrite([Msg(1,10,"/start")]);await Wait(()=>mock.LastOffset==2);
        mock.Updates.Writer.TryWrite([Msg(2,10,"/start")]);await Wait(()=>mock.LastOffset==3);
        Check(Widget<Button>("BotApprove:10").IsEnabled,"First administrator request in settings");
        w.UpdateLayout();Render(panel,"bot.png");
        if(live)
        {
            var session=Get<JarvisBotSession>(w,"phoneBot");
            Check(session.Decide(session.Requests.Single(),true,0,true),"Local test administrator");
            await Wait(()=>mock.Sent.Count==2);
            mock.Updates.Writer.TryWrite([Msg(3,10,"Сколько минут в одном часе? Ответь цифрами.")]);
            await Wait(()=>mock.Sent.Count==3,200000);
            var answer=mock.Sent.Last().GetProperty("text").GetString()!;
            Console.WriteLine("LIVE PHONE "+answer);
            Check(answer.Contains("60")&&mock.Sent.Last().GetProperty("chat_id").GetInt64()==10,"Local model replies to requesting operator");
        }
        else await Assignments(w,mock);
        int count=mock.Sent.Count;
        Call("SetService",false);
        Check(Get<JarvisBotSession?>(w,"phoneBot")==null&&mock.Sent.Count==count,"Silent service shutdown");
        Call("Presenter");
    }
}
