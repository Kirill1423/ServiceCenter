// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using ServiceCenter.Comparison;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    async Task PrepareSongStyle(PresenterDocument document,ProjectionProfile profile,CancellationToken token)
    {
        if(profile.Songs=="original"||document.SongLines!=null||!SongComparison.Supported(document.SourcePath))return;
        var path=document.SourcePath;
        try
        {
            var slides=path.EndsWith(".ppt",StringComparison.OrdinalIgnoreCase)
                ?await PresentationLoader.LegacyNotesAsync(path,token,slideText:true)
                :await Task.Run(()=>Telegram.PresentationComparison.ReadSlides(path,token),token);
            token.ThrowIfCancellationRequested();
            if(slides.Length==document.Slides.Count&&slides.Any(t=>!string.IsNullOrWhiteSpace(t))&&
                slides.All(t=>t.Length<=65536)&&slides.Sum(t=>(long)t.Length)<=1_000_000)
            {
                document.SongLines=slides;return;
            }
        }
        catch(Exception ex)when(ex is not OperationCanceledException)
        {
            // Keep a rendered slide available even for decks without readable text.
        }
        document.RenderWarning=T("Не удалось сопоставить текст со слайдами. Показано исходное оформление.",
            "Не вдалося зіставити текст зі слайдами. Показано оригінальне оформлення.");
    }
    internal static void StyleSong(PresenterDocument document,ProjectionProfile profile)
    {
        if(document.SongLines==null)return;
        var original=document.OriginalSlides??=document.Slides.ToArray();
        if(profile.Songs=="original")
        {
            document.Slides.Clear();document.Slides.AddRange(original);return;
        }
        var background=BibleSlides.Background(profile with{LowerThird=profile.Songs=="lower"});
        var slides=new List<Canvas>(original.Length);
        for(int i=0;i<original.Length;i++)
        {
            var text=document.SongLines[i];
            // Pictures and title slides without extractable text keep their artwork.
            slides.Add(string.IsNullOrWhiteSpace(text)?original[i]:BibleSlides.Song(text,profile,background));
        }
        document.Slides.Clear();document.Slides.AddRange(slides);
    }
    void RefreshStagedBible()
    {
        if(!state.BiblePreviewActive||presenterDocument==null||presentedBibleRows.Count==0)return;
        var translations=bible.Translations();
        var primary=translations.FirstOrDefault(t=>t.Id==state.BiblePrimary);
        if(primary==null)return;
        var previous=presenterDocument.Slides[previewSlide].Tag;
        var rows=MakeBibleRows(presentedBibleRows.Select(r=>r.Verse));
        var second=translations.FirstOrDefault(t=>t.Id==state.BibleSecondary);
        var updated=BibleSlides.Create(rows,primary,second,state);
        if(updated.Slides.Count==0)return;
        int start=updated.Slides.FindIndex(s=>Equals(s.Tag,previous));
        int offset=previewSlide-presenterDocument.Slides.FindIndex(s=>Equals(s.Tag,previous));
        previewSlide=start<0?0:start+Math.Min(offset,updated.Slides.Count(s=>Equals(s.Tag,previous))-1);
        stagedVerseKey=rows.Count==1?FrameKey(rows[0],0):null;
        presentedBibleRows=rows;presenterDocument=updated;
        ResetPresentationFrames();thumbnailCache.Clear();
    }
    async Task<bool> SaveProjection(ProjectionProfile draft,bool copy)
    {
        var profile=draft.Normalize();
        if(copy)profile.Id=Guid.NewGuid();
        var document=presenterDocument;
        if(document!=null&&!state.BiblePreviewActive)
            await PrepareSongStyle(document,profile,preparationLifetime.Token);
        if(closingWindow||document!=presenterDocument)return false;
        var previous=state.ActiveProjection;
        var profiles=state.ProjectionProfiles;
        var updated=profiles.ToList();
        int index=updated.FindIndex(p=>p.Id==profile.Id);
        if(index<0)updated.Add(profile);else updated[index]=profile;
        state.ProjectionProfiles=updated;
        profile.Activate(state);
        if(!TryPersist()){state.ProjectionProfiles=profiles;previous.Activate(state);return false;}
        RefreshProjection(profile);
        return true;
    }
    void RefreshProjection(ProjectionProfile profile)
    {
        var document=presenterDocument;
        output?.SetBackground(state.OutputColor,OutputBackground());
        settingsForms.Remove("output");
        RefreshBiblePreview();
        if(state.BiblePreviewActive)RefreshStagedBible();
        else if(document!=null)
        {
            StyleSong(document,profile);
            ResetPresentationFrames();thumbnailCache.Clear();
            if(profile.Songs!="original"&&document.SongLines==null&&document.RenderWarning!=null)
                ShowNotice(NoticeLevel.Warning,document.RenderWarning);
        }
        status.Text=T("Оформление сохранено · ","Оформлення збережено · ")+profile.Name;
    }
}
