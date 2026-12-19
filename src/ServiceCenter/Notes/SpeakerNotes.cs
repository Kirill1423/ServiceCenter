// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Security.Cryptography;
using System.Xml;
using ServiceCenter.Telegram;

namespace ServiceCenter;

// A local operator-only view. Projector frames, song text and comparison messages never use it.
public sealed class SpeakerNotes
{
    readonly string path;
    string hash;
    readonly string[] notes;
    readonly SemaphoreSlim writes=new(1,1);
    public const int MaxLength=100000;
    public int Count=>notes.Length;
    public string this[int index]=>notes[index];
    public bool Legacy=>path.EndsWith(".ppt",StringComparison.OrdinalIgnoreCase);
    public bool HasNote(int index)=>!string.IsNullOrWhiteSpace(notes[index]);

    // For later chroma-key exports, one cue belongs at the end of the source fragment.
    public string ForFragment(int slide,int fragment,int count)
    {
        if(fragment<0||fragment>=count)throw new ArgumentOutOfRangeException(nameof(fragment));
        return fragment==count-1?notes[slide]:"";
    }

    internal SpeakerNotes(string path,string hash,string[] notes)=>(this.path,this.hash,this.notes)=(path,hash,notes);
    public static Task<SpeakerNotes> OpenAsync(string source,CancellationToken token=default)=>Task.Run(async()=>{
        var path=Path.GetFullPath(source);
        using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        string hash=Convert.ToHexString(await SHA256.HashDataAsync(input,token));
        var values=Path.GetExtension(path).ToLowerInvariant() switch{
            ".ppt"=>await PresentationLoader.LegacyNotesAsync(path,token),
            ".pptx"=>PowerPointNotes.ReadAll(path,token),
            _=>throw new NotSupportedException()
        };
        return new SpeakerNotes(path,hash,values);
    },token);

    FileStream CheckOriginal()
    {
        if(File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))throw new IOException("Выберите сам файл / Оберіть сам файл.");
        var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
        try
        {
            if(hash!=Convert.ToHexString(SHA256.HashData(input)))
                throw new IOException("Презентация изменилась. Откройте её заново. / Презентацію змінено. Відкрийте її знову.");
            return input;
        }
        catch{input.Dispose();throw;}
    }

    // Empty result means the user made no change. The original is never the edit target.
    public async Task<string?> SaveAsync(int index,string edited,string backupRoot,CancellationToken token=default)
    {
        string value=XmlConvert.VerifyXmlChars(edited.ReplaceLineEndings("\n"));
        if(value.Length>MaxLength)throw new InvalidDataException("Заметка слишком длинная. / Нотатка надто довга.");
        await writes.WaitAsync(token);
        try
        {
            if(value==notes[index])return null;
            var expected=(string[])notes.Clone();
            expected[index]=value;
            var result=await Task.Run(()=>CommitAsync(index,value,expected,backupRoot,token),token);
            hash=result.UpdatedHash;
            notes[index]=value;
            return result.Backup;
        }
        finally{writes.Release();}
    }

    async Task<(string Backup,string UpdatedHash)> CommitAsync(int index,string value,string[] expected,string backupRoot,CancellationToken token)
    {
        var id=Guid.NewGuid().ToString("N");
        var stage=Path.Combine(Path.GetDirectoryName(path)!,"~$notes-"+id+Path.GetExtension(path));
        var folder=Path.Combine(backupRoot,DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+id[..8]);
        var backup=Path.Combine(folder,Path.GetFileName(path));
        using var source=CheckOriginal();
        try
        {
            token.ThrowIfCancellationRequested();
            File.Copy(path,stage);
            if(PresentationFiles.Digest(stage)!=hash)throw new IOException("Файл изменился. / Файл змінено.");
            string[] actual;
            if(Legacy)actual=await PresentationLoader.LegacyNotesAsync(stage,token,index,value);
            else
            {
                PowerPointNotes.EditCopy(stage,index,value);
                actual=PowerPointNotes.ReadAll(stage,token);
            }
            if(!actual.SequenceEqual(expected))throw new InvalidDataException("Ошибка проверки заметок. / Помилка перевірки нотаток.");
            var updated=PresentationFiles.Digest(stage);
            token.ThrowIfCancellationRequested();
            Directory.CreateDirectory(folder);
            File.Copy(path,backup);
            if(PresentationFiles.Digest(backup)!=hash)throw new IOException("Проверьте резервную копию. / Перевірте резервну копію.");
            using var current=CheckOriginal();
            token.ThrowIfCancellationRequested();
            File.Replace(stage,path,null);
            return (backup,updated);
        }
        finally{if(File.Exists(stage))File.Delete(stage);}
    }
}
