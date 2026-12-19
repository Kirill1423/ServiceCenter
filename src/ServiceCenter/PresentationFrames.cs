namespace ServiceCenter;

public sealed partial class MainWindow
{
    PresenterDocument? frameDocument;
    readonly Dictionary<(int Slide,int Width),byte[]> presentationFrames=new();
    readonly LinkedList<(int Slide,int Width)> frameOrder=new();
    readonly Dictionary<int,System.Windows.Media.Imaging.BitmapSource> adjacent=new();
    bool preloadingSlides;
    void ResetPresentationFrames(){adjacent.Clear();frameDocument=null;presentationFrames.Clear();frameOrder.Clear();}
    void PrepareVisiblePage()
    {
        if(presenterDocument?.Archive is not {} archive||presenterDocument.Slides[previewSlide] is not CachedSlide page)return;
        adjacent[previewSlide]=page.Show(adjacent.GetValueOrDefault(previewSlide));
        const int reach=4;
        foreach(var old in adjacent.Keys.Where(i=>Math.Abs(i-previewSlide)>reach).ToArray())adjacent.Remove(old);
        if(!preloadingSlides)_=PreloadNeighbors(archive);
    }
    async Task PreloadNeighbors(SlideArchive archive)
    {
        preloadingSlides=true;
        try
        {
            while(!closingWindow&&presenterDocument?.Archive==archive)
            {
                int index=new[]{1,-1,2,-2,3,-3,4,-4}.Select(offset=>previewSlide+offset).FirstOrDefault(i=>i>=0&&i<archive.Count&&!adjacent.ContainsKey(i),-1);
                if(index<0)return;
                var source=await Task.Run(()=>archive.Preview(index));
                if(!closingWindow&&presenterDocument?.Archive==archive&&Math.Abs(index-previewSlide) is >=1 and <=4)adjacent[index]=source;
            }
        }
        catch(Exception ex)when(ex is ObjectDisposedException or System.IO.IOException or NotSupportedException){}
        finally
        {
            preloadingSlides=false;
            if(!closingWindow&&presenterDocument?.Archive is {} next&&next!=archive)_=PreloadNeighbors(next);
        }
    }
    byte[] PresentationFrame(int width)
    {
        if(!ReferenceEquals(frameDocument,presenterDocument)){presentationFrames.Clear();frameOrder.Clear();frameDocument=presenterDocument;}
        var key=(previewSlide,Math.Clamp(width,1,4096));
        if(presentationFrames.TryGetValue(key,out var frame)){frameOrder.Remove(key);frameOrder.AddLast(key);return frame;}
        frame=SlideBitmap.Encode(presenterDocument!.Slides[previewSlide],key.Item2);
        while(frameOrder.Count>0&&(presentationFrames.Count>=8||presentationFrames.Values.Sum(bytes=>(long)bytes.Length)+frame.Length>32L*1024*1024))
        {var oldest=frameOrder.First!.Value;frameOrder.RemoveFirst();presentationFrames.Remove(oldest);}
        if(frame.Length<=32*1024*1024){presentationFrames[key]=frame;frameOrder.AddLast(key);}return frame;
    }
}
