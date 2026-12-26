// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Diagnostics;
using ServiceCenter.Assistant;
using ServiceCenter.Telegram;
using ServiceCenter.Telegram.Unigram;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    internal void BindSending(JarvisBotSession session)
    {
        session.SendChoices=PhoneChoices;
        session.SendDesktop=async (files,ct)=>{
            if(unigramProcess?.Commands==null||telegram?.Ready!=true)throw new InvalidOperationException();
            ct.ThrowIfCancellationRequested();
            if(!Layout.TelegramVisible)ToggleWorkspacePanel("telegram");
            if(assistantOpen)OpenAssistant(false);
            if(files.All(PhoneMaterial.Song))
            {
                await unigramProcess.Commands.Send("sendOriginalFiles",new SendOriginalFiles(files),ct);
                return T("Выберите адресата и подтвердите отправку в Unigram на ПК.","Виберіть одержувача та підтвердьте надсилання в Unigram на ПК.");
            }
            if(files.Length!=1||!PhoneMaterial.Sound(files[0]))throw new InvalidOperationException();
            Process.Start(new ProcessStartInfo("explorer.exe","/select,\""+files[0]+"\""){UseShellExecute=true});
            return T("На ПК выделен трек. Перетащите его в нужный чат Unigram.","На ПК виділено трек. Перетягніть його в потрібний чат Unigram.");
        };
    }

    async Task<PhoneMaterial[]> PhoneChoices(string kind,string query,CancellationToken ct)
    {
        if(kind=="tg")
        {
            if(telegram is not {Ready:true} session||state.TelegramSongChats.Count==0)throw new InvalidOperationException();
            if(unigramWire!=null)await unigramWire.EnsureGroups(ct);
            var scope=state.TelegramSongChats.ToArray();
            var found=await TelegramSongs.QuickFind(session,query,scope,ct);
            return found.Candidates.Where(x=>x.Message!=null&&PhoneMaterial.Song(x.Name)).Take(8).Select(x=>
            {
                var message=x.Message!;
                bool Allowed()=>telegram==session&&session.Ready&&state.TelegramSongChats.Contains(message.ChatId)&&
                    session.Chats.TryGetValue(message.ChatId,out var chat)&&chat.SongScope;
                return new PhoneMaterial(x.Name+" · "+x.Source,null,async token=>{
                    if(!Allowed())throw new InvalidOperationException();
                    string path=await session.ImportPresentation(message,token);
                    if(!Allowed())throw new InvalidOperationException();
                    return PhonePiece.Read(path,false)??throw new InvalidDataException();
                });
            }).ToArray();
        }
        var queue=state.SongQueue.ToArray();
        var tracks=new Dictionary<string,string>(state.SongTracks,StringComparer.OrdinalIgnoreCase);
        var music=state.MusicPlaylists.SelectMany(p=>p.Tracks).Concat(tracks.Values)
            .Append(CurrentMusicPath??"").ToArray();
        return await Task.Run(()=>{
            bool audio=kind=="music";
            bool numbered=int.TryParse(query,out int index);
            var title=LibraryService.Normalize(query);
            bool Match(string p)=>title.Length>0&&LibraryService.Normalize(Path.GetFileNameWithoutExtension(p)).Contains(title);
            IEnumerable<string> paths;
            if(kind=="all")paths=queue;
            else if(numbered)
            {
                if(index<1||index>queue.Length)return Array.Empty<PhoneMaterial>();
                var selected=queue[index-1];paths=[audio?tracks.GetValueOrDefault(selected,""):selected];
            }
            else if(audio)paths=music.Where(Match);
            else paths=queue.Where(Match).Concat(library.Search(query,ct).Where(x=>!x.Deleted&&!x.Missing).Select(x=>x.Path));
            var output=new List<PhoneMaterial>();
            foreach(string path in paths.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                ct.ThrowIfCancellationRequested();
                if(PhonePiece.Read(path,audio) is not {} file)
                {
                    if(kind=="all"&&PhoneMaterial.Song(path))throw new FileNotFoundException();
                    continue;
                }
                var track=!audio&&tracks.TryGetValue(path,out var source)?PhonePiece.Read(source,true):null;
                output.Add(new(Path.GetFileName(path),track,_=>Task.FromResult(file),file));
                if(kind!="all"&&output.Count==8)break;
            }
            return output.ToArray();
        },ct);
    }
}
