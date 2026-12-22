// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ServiceCenter.Assistant;

[Flags]
internal enum BotRights
{
    Chat=1,Status=2,Projector=4,Media=8,Send=16,Edit=32,Delete=64,
    Operator=Chat|Status|Projector|Media|Send|Edit,All=Operator|Delete
}
internal sealed record BotPerson(long Id,string Name,bool Admin=false,BotRights Rights=BotRights.Operator)
{
    internal bool Has(BotRights right)=>Admin||Rights.HasFlag(right);
}
internal sealed record BotEvent(DateTimeOffset At,long Actor,string Action,long Target);
internal sealed class JarvisBotAccess
{
    public long BotId {get;init;}
    public string Username {get;init;}="";
    public string Token {get;init;}="";
    public BotPerson[] People {get;private set;}=[];
    public BotEvent[] Log {get;private set;}=[];
    [JsonConstructor]
    public JarvisBotAccess(long botId,string username,string token,BotPerson[]? people=null,BotEvent[]? log=null)
    {
        BotId=botId;Username=username;Token=token;
        People=people??[];Log=log??[];
        if(BotId<=0||People.Length>100||People.Any(x=>x.Id<=0||x.Name.Length>128)||
            People.DistinctBy(x=>x.Id).Count()!=People.Length||People.Length>0&&!People.Any(x=>x.Admin))
            throw new InvalidDataException();
    }
    internal BotPerson? User(long id)=>People.FirstOrDefault(x=>x.Id==id);
    internal JarvisBotAccess Connect(long id,string name,string token)=>
        id==BotId?new(id,name,token,People,Log):new(id,name,token);
    internal bool Change(string path,long actor,long id,BotPerson? value,string action)
    {
        if(id<=0||value!=null&&value.Id!=id||actor!=0&&User(actor)?.Admin!=true)return false;
        var people=People.Where(p=>p.Id!=id).ToList();
        if(value!=null)people.Add(value);
        if(people.Count>100||(People.Length>0||people.Count>0)&&!people.Any(x=>x.Admin))return false;
        var log=Recent().Append(new BotEvent(DateTimeOffset.UtcNow,actor,action,id)).ToArray();
        var next=new JarvisBotAccess(BotId,Username,Token,people.ToArray(),log);
        next.Save(path);
        People=next.People;Log=log;return true;
    }
    internal IEnumerable<BotEvent> Recent()=>Log.Where(e=>e.At>DateTimeOffset.UtcNow.AddDays(-30));
    internal void Prune(string path)
    {
        var keep=Recent().ToArray();
        if(keep.Length==Log.Length)return;
        Log=keep;Save(path);
    }
    internal void Save(string path)
    {
        var plain=JsonSerializer.SerializeToUtf8Bytes(this);
        string temp=path+"."+Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllBytes(temp,ProtectedData.Protect(plain,null,DataProtectionScope.CurrentUser));
            File.Move(temp,path,true);
        }
        finally{CryptographicOperations.ZeroMemory(plain);if(File.Exists(temp))File.Delete(temp);}
    }
    internal static JarvisBotAccess Load(string path)
    {
        var plain=ProtectedData.Unprotect(File.ReadAllBytes(path),null,DataProtectionScope.CurrentUser);
        try
        {
            var config=JsonSerializer.Deserialize<JarvisBotAccess>(plain)??throw new InvalidDataException();
            _=new JarvisBotApi(config.Token);
            config.Prune(path);
            return config;
        }
        finally{CryptographicOperations.ZeroMemory(plain);}
    }
}
