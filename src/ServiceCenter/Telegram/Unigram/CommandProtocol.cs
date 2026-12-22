// SPDX-License-Identifier: GPL-3.0-only
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ServiceCenter.Telegram.Unigram;

public sealed record ClientCommand(Guid Id,string Kind,JsonElement Data);
public sealed record ClientResult(Guid Id,bool Success,JsonElement Data,string? Error);

// Only the explicitly launched client and owner use this channel. It cannot send
// arbitrary TDLib requests. Text delegation is separate and restricted to a chosen private chat.
public sealed record ShareMaterial(string? Path,string? Text);
public sealed record OpenJarvisChat(long BotId,string Username);
public sealed record ContactSearch(string Query);
public sealed record AssistantContact(int Account,long Owner,long ChatId,string Title);
public sealed record Delegation(Guid TaskId,AssistantContact Contact,string Question);
public sealed record TaskTicket(Guid TaskId,int Account,long Owner);
public sealed record TaskUpdate(string State,string[] Lines);
public sealed record PrivateHistory(AssistantContact Contact,int Count);
public sealed record PrivateLine(bool Outgoing,int Date,string Body);
public static class CommandProtocol
{
    public const int MaxCharacters=4*1024*1024;
    static readonly HashSet<string> Queries=new(StringComparer.Ordinal)
    {"getAuthorizationState","loadChats","getChats","getChat","searchChatMessages","getMessage","getMessageProperties","downloadFile","getFile","cancelDownloadFile"};
    public static ClientCommand Create<T>(string kind,T data)=>Validate(new(Guid.NewGuid(),kind,JsonSerializer.SerializeToElement(data,BridgeProtocol.JsonOptions)));
    public static ClientCommand Validate(ClientCommand command)
    {
        if(command.Id==Guid.Empty)throw new InvalidDataException("Invalid client command identifier.");
        if(command.Kind=="tdRequest")
        {
            if(command.Data.ValueKind!=JsonValueKind.Object||!command.Data.TryGetProperty("@type",out var type)||type.ValueKind!=JsonValueKind.String||!Queries.Contains(type.GetString()!))throw new InvalidDataException("This Telegram operation is not available to the host.");
        }
        else if(command.Kind=="assistantContacts")
        {
            if(command.Data.Deserialize<ContactSearch>(BridgeProtocol.JsonOptions)?.Query is not {Length:>0 and <=80} q || string.IsNullOrWhiteSpace(q))
                throw new InvalidDataException("Invalid contact query.");
        }
        else if(command.Kind=="assistantHistory")
        {
            if(command.Data.Deserialize<PrivateHistory>(BridgeProtocol.JsonOptions) is not
                {Count:>=1 and <=20,Contact:{Account:>=0,Owner:>0,ChatId:>0,Title.Length:>0 and <=256}} query||
                query.Contact.Owner==query.Contact.ChatId)throw new InvalidDataException("Invalid history request.");
        }
        else if(command.Kind=="assistantDelegate")
        {
            var job=command.Data.Deserialize<Delegation>(BridgeProtocol.JsonOptions);
            if(job is not {Contact:{Account:>=0,Owner:>0,ChatId:>0,Title.Length:>0 and <=256},Question.Length:>0 and <=700}
                ||job.TaskId==Guid.Empty||job.Contact.ChatId==job.Contact.Owner||string.IsNullOrWhiteSpace(job.Question)
                ||job.Question.IndexOfAny(new[]{'\0','\r','\n'})>=0)
                throw new InvalidDataException("Invalid delegation.");
        }
        else if(command.Kind is "assistantRead" or "assistantEnd" or "assistantIdentify")
        {
            if(command.Data.Deserialize<TaskTicket>(BridgeProtocol.JsonOptions) is not {Account:>=0,Owner:>0} ticket||ticket.TaskId==Guid.Empty)
                throw new InvalidDataException("Invalid task.");
        }
        else if(command.Kind=="openJarvisChat")
        {
            if(command.Data.Deserialize<OpenJarvisChat>(BridgeProtocol.JsonOptions) is not { BotId:>0,Username.Length:>=5 and <=32 } target||
                !System.Text.RegularExpressions.Regex.IsMatch(target.Username,@"\A[A-Za-z0-9_]+\z"))
                throw new InvalidDataException("Invalid bot target.");
        }
        else if(command.Kind=="openNoticeChat")
        {
            if(command.Data.Deserialize<OpenNoticeChat>(BridgeProtocol.JsonOptions) is not {Account:>=0,ChatId:not 0})
                throw new InvalidDataException("Invalid chat target.");
        }
        else if(command.Kind=="shareMaterial")
        {
            var item=command.Data.Deserialize<ShareMaterial>(BridgeProtocol.JsonOptions);
            if(item==null||(item.Path!=null
                ? item.Text!=null||!SelectedMaterial.Local(item.Path)||!SelectedMaterial.Supported(System.IO.Path.GetFileName(item.Path))
                : string.IsNullOrWhiteSpace(item.Text)||item.Text.Length>4096))
                throw new InvalidDataException("Invalid shared material.");
        }
        else if(command.Kind=="sendOriginalFiles")
            BridgeProtocol.Create(command.Kind,command.Id,command.Data.Deserialize<SendOriginalFiles>(BridgeProtocol.JsonOptions));
        else throw new InvalidDataException("Unknown client command.");
        return command;
    }
    public static ClientResult Result(Guid id,JsonElement data)=>new(id,true,data,null);
    public static ClientResult Failure(Guid id,string error)=>new(id,false,JsonSerializer.SerializeToElement<object?>(null),error);
    public static Task Write<T>(StreamWriter writer,T packet,CancellationToken token)=>WriteLine(writer,JsonSerializer.Serialize(packet,BridgeProtocol.JsonOptions),token);
    static async Task WriteLine(StreamWriter writer,string line,CancellationToken token)
    {
        if(line.Length>MaxCharacters)throw new InvalidDataException("Client response exceeds the size limit.");
        await writer.WriteLineAsync(line.AsMemory(),token).ConfigureAwait(false);await writer.FlushAsync(token).ConfigureAwait(false);
    }
    public static async Task<T> Read<T>(StreamReader reader,CancellationToken token)
    {
        var text=new StringBuilder();var buffer=new char[4096];
        while(true)
        {
            int count=await reader.ReadAsync(buffer.AsMemory(),token).ConfigureAwait(false);
            if(count==0)throw new EndOfStreamException("Incomplete client command.");
            int end=Array.IndexOf(buffer,'\n',0,count),length=end<0?count:end;
            if(text.Length+length>MaxCharacters)throw new InvalidDataException("Client response exceeds the size limit.");
            text.Append(buffer,0,length);
            if(end>=0)return JsonSerializer.Deserialize<T>(text.ToString(),BridgeProtocol.JsonOptions)??throw new InvalidDataException("Empty client command.");
        }
    }
}
