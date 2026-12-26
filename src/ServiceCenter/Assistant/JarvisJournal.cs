// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using ServiceCenter.Telegram;

namespace ServiceCenter.Assistant;

internal record JournalLine(Guid Id,string Text,bool Mine=false,bool Dialogue=false,Guid Thread=default,Guid ReplyTo=default);
internal record JournalChange(string Kind,Guid Id=default,string Text="",bool Mine=false,long Since=-1,bool Dialogue=false,Guid Thread=default,Guid ReplyTo=default);
internal record JournalPage(long Revision,JournalLine[] Messages,JournalLine[] Notes)
{
    internal static readonly JournalPage Empty=new(0,[],[]);
}
internal sealed class JarvisJournal
{
    readonly string path;
    readonly object gate=new();
    JournalPage page=JournalPage.Empty;
    public bool Unreadable{get;private set;}
    public JarvisJournal(string directory)
    {
        path=Path.Combine(directory,"jarvis.dpapi");
        if(!File.Exists(path))return;
        try
        {
            if(new FileInfo(path).Length>2_000_000)throw new InvalidDataException();
            var bytes=TelegramSecrets.ProtectData(File.ReadAllBytes(path),false,"ServiceCenter Jarvis");
            try
            {
                var data=JsonSerializer.Deserialize<JournalPage>(bytes);
                if(data is not {Messages.Length:<=160,Notes.Length:<=50}||
                    data.Messages.Concat(data.Notes).Any(x=>string.IsNullOrWhiteSpace(x?.Text)))throw new InvalidDataException();
                page=data;
            }
            finally{CryptographicOperations.ZeroMemory(bytes);}
        }
        catch(Exception e)when(e is CryptographicException or IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {Unreadable=true;}
    }
    internal JournalPage Read(){lock(gate)return page;}
    internal JournalPage? Change(JournalChange change)
    {
        lock(gate)
        {
            if(Unreadable)throw new IOException("Не удалось открыть память Джарвиса / Не вдалося відкрити пам’ять Джарвіса.");
            if(change.Kind=="read")return change.Since==page.Revision?null:page;
            if(change.Kind!="clear"&&change.Id==Guid.Empty)throw new InvalidDataException();
            var notes=page.Notes.ToList();var messages=page.Messages.ToList();
            var text=change.Text?.Trim()??"";
            switch(change.Kind)
            {
                case "append" when text.Length is >0 and <=8192:
                    if(messages.Any(m=>m.Id==change.Id))return page;
                    messages.Add(new(change.Id,text,change.Mine,change.Dialogue,change.Thread,change.ReplyTo));
                    while(messages.Count>160||messages.Sum(m=>m.Text.Length)>90000)messages.RemoveAt(0);
                    break;
                case "note" when text.Length is >0 and <=400:
                    notes.RemoveAll(n=>n.Id==change.Id);
                    if(notes.Count>=50)throw new InvalidDataException("Максимум 50 записей / Щонайбільше 50 записів.");
                    notes.Add(new(change.Id,text));break;
                case "remove":notes.RemoveAll(n=>n.Id==change.Id);break;
                case "clear":messages.Clear();break;
                default:throw new InvalidDataException("Недопустимая запись / Неприпустимий запис.");
            }
            var next=new JournalPage(page.Revision+1,[..messages],[..notes]);
            byte[] bytes=JsonSerializer.SerializeToUtf8Bytes(next);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var temp=path+".new";
                File.WriteAllBytes(temp,TelegramSecrets.ProtectData(bytes,true,"ServiceCenter Jarvis"));
                File.Move(temp,path,true);
                return page=next;
            }
            finally{CryptographicOperations.ZeroMemory(bytes);}
        }
    }
}
