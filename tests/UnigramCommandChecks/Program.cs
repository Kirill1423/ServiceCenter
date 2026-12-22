using System.IO.Pipes;
using System.Text.Json;
using ServiceCenter.Telegram.Unigram;
using Telegram.Services;

static void Check(bool value,string name){if(!value)throw new Exception(name);Console.WriteLine("PASS "+name);}
static void Reject(Action action,string name){try{action();}catch(InvalidDataException){Check(true,name);return;}throw new Exception(name);}
Reject(()=>CommandProtocol.Create("tdRequest",new Dictionary<string,object>{{"@type","sendMessage"}}),"Host cannot send arbitrary Telegram messages");
Reject(()=>CommandProtocol.Create("tdRequest",new Dictionary<string,object>{{"@type","checkAuthenticationCode"}}),"Host cannot submit account authentication through query channel");
Reject(()=>CommandProtocol.Create("sendOriginalFiles",new SendOriginalFiles(["C:/demo.exe"])),"Sharing only accepts original presentation formats");
Check(CommandProtocol.Create("openJarvisChat",new OpenJarvisChat(987654321,"JarvisDemoBot")).Kind=="openJarvisChat","Open configured bot by ID and username");
Reject(()=>CommandProtocol.Create("openJarvisChat",new OpenJarvisChat(-1,"BadBot")),"Reject group as assistant");
Reject(()=>CommandProtocol.Create("openJarvisChat",new OpenJarvisChat(456,"path/toBot")),"Bot username cannot be a link");
string name="ServiceCenter.Unigram.CommandsTest."+Guid.NewGuid().ToString("N");
using var stop=new CancellationTokenSource();
string large=new('я',500000);
int received=0;
var server=new ClientCommandServer(name,Environment.ProcessId,(command,token)=>
{
    Interlocked.Increment(ref received);
    return Task.FromResult(JsonSerializer.SerializeToElement(new{requestId=command.Id,text=large}));
});
var serving=server.Run(stop.Token);var client=new UnigramCommands(name,Environment.ProcessId);
try
{
    using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(15));
    var result=await client.Send("tdRequest",new Dictionary<string,object>{{"@type","getChats"}},timeout.Token);
    Check(result.GetProperty("text").GetString()==large,"Large Unicode search results cross the real protected pipe without truncation");
    Check(received==1,"Only the correlated request is executed");
    result=await client.Send("tdRequest",new Dictionary<string,object>{{"@type","getAuthorizationState"}},timeout.Token);
    Check(received==2,"Listener accepts the next command after connection closes");
    await client.Send("shareMaterial",new ShareMaterial("C:/data/Вступление.mp3",null),timeout.Token);
    await client.Send("shareMaterial",new ShareMaterial(null,"Встреча в субботу"),timeout.Token);
    Check(received==4,"Material file and text reach the test recipient picker endpoint without sending");
    try{await new UnigramCommands(name,Environment.ProcessId+1).Send("tdRequest",new Dictionary<string,object>{{"@type","getChats"}},timeout.Token);throw new Exception("PID mismatch accepted");}
    catch(InvalidDataException){Check(true,"Host rejects a command server from an unexpected process");}
}
finally{stop.Cancel();await serving;}
Console.WriteLine("UNIGRAM COMMAND CHECKS PASSED");
