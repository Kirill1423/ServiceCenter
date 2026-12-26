// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using ServiceCenter.Assistant;
using ServiceCenter.Comparison;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    async Task<PhoneChange> PhoneEditPreview(string instruction,CancellationToken ct)
    {
        var path=state.OpenSong;
        int index=previewSlide;
        var document=presenterDocument;
        long epoch=phoneEpoch;
        bool Current()=>ServiceRunning&&state.ComparisonPrimary&&!closingWindow&&!state.PhoneLocked&&phoneEpoch==epoch&&
            !state.BiblePreviewActive&&document!=null&&document==presenterDocument&&index==previewSlide&&path==state.OpenSong;
        if(!Current()||path==null||!path.EndsWith(".pptx",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException();
        var local=await SongComparison.Read(path,Path.Combine(store.DirectoryPath,"presentation-cache"),ct);
        var before=local.Song.Slides[index];
        if(string.IsNullOrWhiteSpace(before)||before.Length>1600)throw new InvalidDataException();
        var after=SlideSuggestion.LiteralEdit(instruction,before)??await AskModel(SlideSuggestion.EditRequest(instruction,before),ct);
        if(!Current()||after.Length>1600)throw new InvalidOperationException();
        var pair=SlideSuggestion.Create(local,index,after);
        string preview=Path.GetFileName(path)+" · слайд "+(index+1)+"\n\n"+before+"\n\n↓\n\n"+after;
        return new(preview,async token=>{
            if(!Current())throw new InvalidOperationException();
            await Task.Run(()=>SlideRepair.Apply(pair,[0],Path.Combine(store.DirectoryPath,"assistant-backups"),token),token);
            SchedulePreparation(path);
            return T("Сохранено с резервной копией. Откройте песню заново, чтобы увидеть изменения.",
                "Збережено з резервною копією. Відкрийте пісню знову, щоб побачити зміни.");
        });
    }
}
