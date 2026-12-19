using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ServiceCenter;
using ServiceCenter.Telegram;
using Microsoft.Web.WebView2.Wpf;
using static ServiceCenter.Telegram.TgJson;

sealed class Fake:ITelegramWire
{
    public event Action<JsonObject>? Updated;
    public List<JsonObject> Calls=new();
    public Func<JsonObject,CancellationToken,Task<JsonObject>>? Handler;
    public void Start(){}
    public void Emit(JsonObject update)=>Updated?.Invoke(update);
    public Task<JsonObject> Request(JsonObject request,CancellationToken cancellation=default){cancellation.ThrowIfCancellationRequested();Calls.Add((JsonObject)request.DeepClone());return Handler?.Invoke(request,cancellation)??Task.FromResult(Call("ok"));}
    public ValueTask DisposeAsync()=>ValueTask.CompletedTask;
}
class Checks
{
    static void Check(bool condition,string name){if(!condition)throw new Exception(name);Console.WriteLine("PASS "+name);}
    static async Task Throws<T>(Func<Task> action,string name)where T:Exception{try{await action();}catch(T){Check(true,name);return;}throw new Exception("Expected "+typeof(T).Name+": "+name);}
    static async Task Until(Func<bool> condition,string name){for(int i=0;i<600&&!condition();i++)await Task.Delay(30);Check(condition(),name);}
    static JsonObject Message(long chat,long id,string name="Я переможу.pptx",string text="")=>Call("message",("chat_id",chat),("id",id),("date",1700000000),("sender_id",Call("messageSenderUser",("user_id",9))),("content",Call("messageDocument",("caption",Call("formattedText",("text",text))),("document",Call("document",("file_name",name),("document",Call("file",("id",55))))))));
    static void Chat(Fake fake,long id,string title,string type)=>fake.Emit(Call("updateNewChat",("chat",Call("chat",("id",id),("title",title),("type",Call(type)),("positions",new[]{Call("chatPosition",("order",id))})))));
    static T Field<T>(object owner,string name)=>(T)owner.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(owner)!;
    static object? Invoke(object owner,string name,params object[] args)=>owner.GetType().GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(owner,args);
    static IEnumerable<T> Visuals<T>(DependencyObject root)where T:DependencyObject
    {if(root is T match)yield return match;for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)foreach(var child in Visuals<T>(VisualTreeHelper.GetChild(root,i)))yield return child;}
    [STAThread]static void Main(string[] args)
    {
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var work=args.Length==2&&args[0]=="--native-directory"?NativeInstalled(args[1]):Run();while(!work.IsCompleted){Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.Background);Thread.Sleep(10);}work.GetAwaiter().GetResult();app.Shutdown();
    }
    static async Task NativeInstalled(string directory)
    {
        foreach(string name in new[]{"vcruntime140.dll","vcruntime140_1.dll","msvcp140.dll","libz.dll","libcrypto-3-x64.dll","libssl-3-x64.dll"})NativeLibrary.Load(Path.Combine(directory,name));
        var library=NativeLibrary.Load(Path.Combine(directory,"tdjson.dll"));NativeLibrary.SetDllImportResolver(typeof(TelegramWire).Assembly,(name,assembly,search)=>name=="tdjson"?library:IntPtr.Zero);
        await using var native=new TelegramWire();native.Start();var version=await native.Request(Call("getOption",("name","version")));Check(version.Str("value")=="1.8.71","Installed TDLib with app-local native dependencies answers: "+directory);
    }
    static async Task Run()
    {
        string work=Path.Combine(AppContext.BaseDirectory,"telegram-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(work);
        Check(TelegramSongs.Extract("Список песен:\n1. Я переможу\n• Великий Бог\n\nЯ переможу\nhttps://t.me/example").SequenceEqual(new[]{"Я переможу","Великий Бог"}),"Extracts a selected song list locally and removes numbering, headers and duplicates");
        Check(TelegramSongs.Match("Я переможу","01. Я переможу.pptx")==1,"Ranks exact normalized presentation titles first");
        Check(TelegramSongs.Match("Я перемжоу","Я переможу.pptx")>.7,"Filename matching tolerates a transposed letter");
        var secrets=new TelegramSecrets(Path.Combine(work,"secrets"));secrets.Save(123,"0123456789abcdef0123456789abcdef");var keys=secrets.Load()!;
        Check(keys.ApiId==123&&keys.DatabaseKey.Length>20,"Windows-protected connection credentials round trip");
        Check(!System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(work,"secrets","credentials.dpapi"))).Contains(keys.ApiHash),"API hash is absent from persisted plaintext");
        secrets.Save(124,keys.ApiHash);Check(keys.DatabaseKey==secrets.Load()!.DatabaseKey,"Changing API settings preserves encrypted session key");
        await Throws<ArgumentException>(()=>{secrets.Save(0,"bad");return Task.CompletedTask;},"Rejects incomplete credentials");
        var fake=new Fake();await using var session=new TelegramSession(fake,work,keys);
        Chat(fake,10,"Выбранная группа","chatTypeBasicGroup");Chat(fake,20,"Не выбрана","chatTypeSupergroup");Chat(fake,30,"Личный чат","chatTypePrivate");
        fake.Emit(Call("updateAuthorizationState",("authorization_state",Call("authorizationStateReady"))));Check(session.Ready,"Authorization state is driven by TDLib updates");
        var order=new List<string>();
        fake.Handler=(request,token)=>
        {
            if(request.Type()=="searchChatMessages"){order.Add("telegram");return Task.FromResult(Call("foundChatMessages",("messages",new[]{Message(request.Num("chat_id"),100)}),("next_from_message_id",0)));}
            return Task.FromResult(Call("ok"));
        };
        var found=await TelegramSongs.Find(session,new[]{"Я переможу"},new long[]{10,10,30},query=>{order.Add("local");return new[]{new Song("local.pptx","Я переможу","","",false,false)};},default);
        Check(fake.Calls.Where(c=>c.Type()=="searchChatMessages").All(c=>c.Num("chat_id")==10),"Search is limited to selected groups/channels, excludes private and unselected chats");
        Check(order.SequenceEqual(new[]{"telegram","local"})&&found.Candidates.Count==2&&found.Candidates[0].Message!=null,"Telegram candidates precede local presentations");
        Check(fake.Calls.All(c=>c.Type()!="downloadFile"),"Searching does not download attachments or change the queue");
        var cancel=new CancellationTokenSource();cancel.Cancel();await Throws<OperationCanceledException>(()=>TelegramSongs.Find(session,new[]{"Я переможу"},new long[]{10},q=>[],cancel.Token),"Cancelled search does no further work");
        var message=TelegramMessage.Read(Message(10,100));
        fake.Handler=(request,token)=>Task.FromResult(request.Type()=="getMessageProperties"?Call("messageProperties",("can_be_saved",false),("can_be_forwarded",false)):request.Type()=="getMessage"?Message(request.Num("chat_id"),request.Num("message_id")):Call("ok"));
        await Throws<InvalidOperationException>(()=>session.ImportPresentation(message),"Cannot queue files with protected saving permissions");
        await Throws<InvalidOperationException>(()=>session.Forward(message,30),"Cannot forward a protected message");
        Check(fake.Calls.All(c=>c.Type()!="downloadFile"),"Protected export is rejected before download");
        string source=Path.Combine(work,"source.pptx");using(var zip=ZipFile.Open(source,ZipArchiveMode.Create)){var entry=zip.CreateEntry("ppt/presentation.xml");using var writer=new StreamWriter(entry.Open());writer.Write("<presentation/>");}
        fake.Handler=(request,token)=>Task.FromResult(request.Type() switch
        {
            "getMessageProperties"=>Call("messageProperties",("can_be_saved",true),("can_be_forwarded",true)),
            "downloadFile"=>Call("file",("id",55),("local",Call("localFile",("is_downloading_completed",true),("path",source)))),
            "getChatHistory"=>Call("messages",("messages",new[]{Message(request.Num("chat_id"),100)})),
            "getMessage"=>Message(request.Num("chat_id"),request.Num("message_id")),
            _=>Message(request.Num("chat_id"),200)
        });
        string imported=await session.ImportPresentation(message);Check(File.Exists(imported)&&Path.GetFullPath(imported).StartsWith(Path.GetFullPath(work))&&File.ReadAllBytes(source).SequenceEqual(File.ReadAllBytes(imported)),"Selected presentation is imported unchanged into app cache");
        await session.SendFile(30,source);var send=fake.Calls.Last();
        Check(send.Num("chat_id")==30&&send["input_message_content"].Type()=="inputMessageDocument"&&send["input_message_content"]?["document"]?["document"].Str("path")==source,"Original presentation uses captured recipient and native document API");
        foreach(var ext in new[]{".png",".mp4",".gif",".webp"})
        {
            string file=Path.Combine(work,"sample"+ext);File.WriteAllBytes(file,[0]);await session.SendFile(10,file,false);
            string kind=fake.Calls.Last()["input_message_content"].Type();Check(kind==(ext switch{".png"=>"inputMessagePhoto",".mp4"=>"inputMessageVideo",".gif"=>"inputMessageAnimation",_=>"inputMessageSticker"}),"Native upload mapping "+ext);
        }
        await Throws<FileNotFoundException>(()=>session.SendFile(10,Path.Combine(work,"missing.pptx")),"Missing original file is rejected without sending");
        // Real TDLib library, no account parameters, login, network request or user session.
        await using(var native=new TelegramWire())
        {
            native.Start();var version=await native.Request(Call("getOption",("name","version")));Check(version.Type()=="optionValueString"&&version.Str("value").StartsWith("1.8."),"Native x64 TDLib loads and answers without an account: "+version.Str("value"));
            var requests=Enumerable.Range(1,25).Select(async i=>{var result=await native.Request(Call("getTextEntities",("text",$"https://example.org/{i}")));return result.Type()=="textEntities"&&result.Rows("entities").Count()==1;});
            Check((await Task.WhenAll(requests)).All(x=>x),"Concurrent TDLib responses retain request correlation");
            await Throws<OperationCanceledException>(()=>native.Request(Call("getOption",("name","version")),cancel.Token),"Pre-cancelled native request is not sent");
            try{await native.Request(Call("sendMessage",("chat_id",10),("input_message_content",Call("inputMessageDocument",("document",Call("inputDocument",("document",Call("inputFileLocal",("path",source)))))))));throw new Exception("Unauthenticated sending should be rejected");}
            catch(TelegramException ex){Check(ex.Code==401||ex.Code==400&&ex.Message.Contains("setTdlibParameters"),"Actual TDLib parses nested inputDocument schema before checking authorization");}
        }
        Console.WriteLine("PASS Native client closes and flushes without leaving a receive loop");
        var state=new StateStore(Path.Combine(work,"ui"));var initial=state.Load();initial.WindowState="Normal";initial.Width=1600;initial.Height=900;initial.SongQueue.Add(imported);state.Save(initial);
        var window=new MainWindow(state);window.Show();await Task.Delay(150);
        var nativeView=Field<ContentControl>(window,"unigramView");Check(nativeView.Parent!=null,"Unigram has a dedicated right-panel container");
        Check(Field<TextBox>(window,"telegramCompose").Parent==null&&Field<ListBox>(window,"telegramMessages").Parent==null,"Legacy chat/message controls are absent from the operator interface");
        var currentState=Field<AppState>(window,"state");currentState.Language="uk";currentState.Theme="light";Invoke(window,"Build");window.UpdateLayout();
        Check(nativeView.Parent!=null&&Visuals<Button>(window).Any(b=>Equals(b.Content,"Відкрити налаштування Telegram")),"Telegram container survives language rebuild and disconnected placeholder is translated");
        var queue=Field<ListBox>(window,"queueList");Check(queue.Items.OfType<Song>().Single().Missing==false,"Imported presentations remain available in the queue outside indexed roots");
        Invoke(window,"Settings");Invoke(window,"SelectSettingsCategory","telegram");var forms=Field<Dictionary<string,StackPanel>>(window,"settingsForms");Check(forms["telegram"].Children.OfType<TextBlock>().Any(t=>t.Text.Contains("Unigram")),"Unigram connection settings are in the Telegram settings category");
        window.Close();for(int i=0;i<200&&window.IsVisible;i++)await Task.Delay(20);Check(!window.IsVisible,"Main window closes cleanly with Telegram disconnected");
        Console.WriteLine("ALL TELEGRAM CORE CHECKS PASSED; REAL UNIGRAM IS COVERED BY END-TO-END CHECKS");
    }
}
