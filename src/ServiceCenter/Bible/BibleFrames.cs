// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    // Cache only the first page of individual verses. Ranges and continuations use the document cache.
    sealed record VerseFrame(BibleRow Row,ProjectionProfile Profile,BibleTranslation? Primary,BibleTranslation? Secondary,
        bool Parallel,int Width,DateTime Background,DateTime Book);
    readonly Dictionary<VerseFrame,byte[]> verseFrames=new();
    readonly Queue<VerseFrame> verseFrameOrder=new();
    VerseFrame? stagedVerseKey;
    int verseWarmup;

    VerseFrame FrameKey(BibleRow row,int width)
    {
        var profile=state.ActiveProjection with{};
        static DateTime Changed(string? file)=>File.Exists(file)?File.GetLastWriteTimeUtc(file):default;
        var translations=CurrentTranslations();
        return new(row,profile,translations.FirstOrDefault(t=>t.Id==state.BiblePrimary),
            translations.FirstOrDefault(t=>t.Id==state.BibleSecondary),state.BibleParallel&&state.BibleOutputParallel,
            width,Changed(profile.BackgroundImage),Changed(profile.BookImage));
    }

    void KeepVerseFrame(VerseFrame key,byte[] png)
    {
        const int limit=16*1024*1024;
        if(png.Length>limit||verseFrames.ContainsKey(key))return;
        while(verseFrames.Count>=5||verseFrames.Values.Sum(frame=>frame.Length)+png.Length>limit)
            verseFrames.Remove(verseFrameOrder.Dequeue());
        verseFrameOrder.Enqueue(key);
        verseFrames.Add(key,png);
    }

    byte[] EncodePresentationPage(int width)
    {
        var page=presenterDocument!.Slides[previewSlide];
        if(!state.BiblePreviewActive||presentedBibleRows.Count!=1||previewSlide!=0)
            return SlideBitmap.Encode(page,width);
        if(stagedVerseKey==null)return SlideBitmap.Encode(page,width);
        var key=stagedVerseKey with{Width=width};
        if(!verseFrames.TryGetValue(key,out var png))
        {
            png=SlideBitmap.Encode(page,width);
            KeepVerseFrame(key,png);
        }
        _=WarmVerseNeighbors(key,presenterDocument,++verseWarmup);
        return png;
    }

    async Task WarmVerseNeighbors(VerseFrame key,PresenterDocument document,int request)
    {
        bool Current()=>!closingWindow&&request==verseWarmup&&presenterDocument==document&&
            output?.Live==true&&state.BiblePreviewActive&&key==FrameKey(key.Row,key.Width);
        try
        {
            // Let repeated key presses and the first live frame take priority.
            await Task.Delay(90);
            foreach(int direction in new[]{1,-1})
            {
                await Dispatcher.Yield(DispatcherPriority.Background);
                if(!Current()||key.Primary==null)return;
                var verse=bible.AdjacentVerse(key.Primary.Id,key.Row.Verse,direction);
                if(verse==null)continue;
                var row=MakeBibleRows([verse]).Single();
                var neighbor=key with{Row=row};
                if(verseFrames.ContainsKey(neighbor))continue;
                var page=BibleSlides.Render([row],key.Primary,key.Secondary,key.Profile,key.Parallel).Slides[0];
                var source=SlideBitmap.Source(page,key.Width);
                var png=await Task.Run(()=>
                {
                    var encoder=new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(source));
                    using var stream=new MemoryStream();
                    encoder.Save(stream);
                    return stream.ToArray();
                });
                if(!Current())return;
                KeepVerseFrame(neighbor,png);
            }
        }
        catch(Exception error)
        {
            // Prefetch is optional. A requested page still goes through the normal renderer on a miss.
            System.Diagnostics.Trace.WriteLine(error.Message);
        }
    }
}
