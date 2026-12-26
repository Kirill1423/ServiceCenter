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
    Shot=128,Video=256,Files=512,Queue=1024,Verse=2048,Import=4096,Voice=8192,Search=16384,
    Custom=32768,Operator=Chat|Status|Projector|Media|Send|Edit|Shot|Video|Files|Queue|Verse|Import|Voice|Search|Custom,
    All=Operator|Delete
}
internal sealed record BotPerson(long Id,string Name,bool Admin=false,BotRights Rights=BotRights.Operator)
{
    // Preserve the effective permissions of profiles created before individual switches.
    internal BotRights Effective=>Rights.HasFlag(BotRights.Custom)?Rights:Rights|BotRights.Custom|
        (Rights.HasFlag(BotRights.Projector)?BotRights.Shot|BotRights.Verse:0)|
        (Rights.HasFlag(BotRights.Media)?BotRights.Video:0)|
        (Rights.HasFlag(BotRights.Send)?BotRights.Files:0)|
        (Rights.HasFlag(BotRights.Status)?BotRights.Queue|BotRights.Search:0)|
        (Rights.HasFlag(BotRights.Chat)?BotRights.Voice:0)|
        ((Rights&(BotRights.Projector|BotRights.Media))!=0?BotRights.Import:0);
    internal bool Has(BotRights right)=>Admin||Effective.HasFlag(right);
}
internal sealed record BotEvent(DateTimeOffset At,long Actor,string Action,long Target,string? Result=null,PhoneTarget? Device=null);
internal sealed class JarvisBotAccess
{
    public long BotId {get;init;}
    public string Username {get;init;}="";
    public string Token {get;init;}="";
    public BotPerson[] People {get;private set;}=[];
    public BotEvent[] Log {get;private set;}=[];
    public Dictionary<long,BotAlerts> Alerts {get;set;}=[];
    public Dictionary<long,string[]> Personal {get;set;}=[];
    internal string[] PersonalFor(long id)=>Personal.GetValueOrDefault(id)??[];
    internal bool SavePersonal(string path,long id,string[] notes)
    {
        if(User(id)?.Has(BotRights.Chat)!=true||notes.Length>12||notes.Any(n=>string.IsNullOrWhiteSpace(n)||n.Length>200))return false;
        var before=Personal;
        Personal=new(before);
        if(notes.Length==0)Personal.Remove(id);else Personal[id]=notes;
        try{Save(path);return true;}
        catch{Personal=before;return false;}
    }
    public BotAlerts SharedAlerts {get;set;}=BotAlerts.Shared;
    internal BotAlerts Preferences(long id)=>Alerts.GetValueOrDefault(id,BotAlerts.Default);
    internal bool Subscribed(long id,BotAlerts kind)=>User(id) is {} person&&
        BotAlertRules.Available(person).HasFlag(kind)&&Preferences(id).HasFlag(kind)&&
        ((kind&BotAlerts.Shared)==0||SharedAlerts.HasFlag(kind));
    internal bool SaveAlerts(string path,long id,BotAlerts value)
    {
        if(id!=0&&User(id)==null)return false;
        var copy=new Dictionary<long,BotAlerts>(Alerts);
        if(id!=0)copy[id]=value&BotAlerts.All;
        var next=new JarvisBotAccess(BotId,Username,Token,People,Recent().Append(new BotEvent(DateTimeOffset.UtcNow,id,"alerts",0,"saved")).ToArray())
            {Personal=new(Personal),Alerts=copy,SharedAlerts=id==0?value&BotAlerts.Shared:SharedAlerts};
        next.Save(path);
        Log=next.Log;Alerts=copy;SharedAlerts=next.SharedAlerts;return true;
    }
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
        id==BotId?new(id,name,token,People,Log){Personal=new(Personal),Alerts=new(Alerts),SharedAlerts=SharedAlerts}:new(id,name,token);
    internal bool Change(string path,long actor,long id,BotPerson? value,string action)
    {
        if(id<=0||value!=null&&value.Id!=id||actor!=0&&User(actor)?.Admin!=true)return false;
        var people=People.Where(p=>p.Id!=id).ToList();
        if(value!=null)people.Add(value);
        if(people.Count>100||(People.Length>0||people.Count>0)&&!people.Any(x=>x.Admin))return false;
        var log=Recent().Append(new BotEvent(DateTimeOffset.UtcNow,actor,action,id)).ToArray();
        var next=new JarvisBotAccess(BotId,Username,Token,people.ToArray(),log){Personal=new(Personal),Alerts=new(Alerts),SharedAlerts=SharedAlerts};
        if(value==null){next.Alerts.Remove(id);next.Personal.Remove(id);}
        next.Save(path);
        People=next.People;Log=log;Alerts=next.Alerts;Personal=next.Personal;return true;
    }
    internal void Record(string path,BotEvent entry)
    {
        var old=Log;
        Log=Recent().Append(entry).ToArray();
        try{Save(path);}catch{Log=old;throw;}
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
