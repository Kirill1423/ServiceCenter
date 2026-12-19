// SPDX-License-Identifier: GPL-3.0-only
using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.Streams;

namespace ServiceCenter;

// A fixed-size index allows opening even the last slide without decoding earlier pages.
internal sealed class SlideArchive:IDisposable
{
    const int Magic=0x53435033, EntrySize=52;
    readonly record struct Page(long Offset,int Length,int Width,int Height,byte[] Digest);
    readonly FileStream input;
    readonly List<Page> pages=[];
    public int Count=>pages.Count/2;
    public string Folder=>Path.GetDirectoryName(input.Name)!;
    internal const string FileName="frames.bin";
    internal static async Task CreateAsync(string pdfPath,string folder,CancellationToken token)
    {
        var file=await StorageFile.GetFileFromPathAsync(Path.GetFullPath(pdfPath));
        var pdf=await PdfDocument.LoadFromFileAsync(file);
        if(pdf.PageCount is 0 or >500)throw new InvalidDataException("PDF: 1–500 страниц / сторінок");
        var target=Path.Combine(folder,FileName);
        var pending=target+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            using(var output=new FileStream(pending,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            using(var writer=new BinaryWriter(output))
            {
                writer.Write(Magic);writer.Write(pdf.PageCount);
                output.Position=8+2*EntrySize*pdf.PageCount;
                var metadata=new List<Page>();
                for(uint i=0;i<pdf.PageCount;i++)
                {
                    token.ThrowIfCancellationRequested();
                    using var page=pdf.GetPage(i);
                    double ratio=page.Size.Width/page.Size.Height;
                    if(!double.IsFinite(ratio)||ratio<=0)throw new InvalidDataException();
                    // The control surface and projector have separate, independently rendered images.
                    foreach(var bounds in new[]{(Width:1920,Height:8192),(Width:800,Height:640)})
                    {
                        token.ThrowIfCancellationRequested();
                        using var stream=new InMemoryRandomAccessStream();
                        uint width=(uint)Math.Clamp(Math.Floor(bounds.Height*ratio),1,bounds.Width);
                        uint height=(uint)Math.Clamp(Math.Round(width/ratio),1,bounds.Height);
                        var options=new PdfPageRenderOptions{DestinationWidth=width,DestinationHeight=height,
                            BitmapEncoderId=Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId};
                        await page.RenderToStreamAsync(stream,options);
                        stream.Seek(0);
                        using var reader=new DataReader(stream.GetInputStreamAt(0));
                        await reader.LoadAsync((uint)stream.Size);
                        var bytes=new byte[checked((int)stream.Size)];reader.ReadBytes(bytes);
                        metadata.Add(new(output.Position,bytes.Length,(int)width,(int)height,SHA256.HashData(bytes)));
                        await output.WriteAsync(bytes,token);
                    }
                }
                output.Position=8;
                foreach(var page in metadata)
                {
                    writer.Write(page.Offset);writer.Write(page.Length);writer.Write(page.Width);
                    writer.Write(page.Height);writer.Write(page.Digest);
                }
            }
            token.ThrowIfCancellationRequested();
            File.Move(pending,target,true);
        }
        finally{if(File.Exists(pending))File.Delete(pending);}
    }

    public SlideArchive(string folder)
    {
        input=new FileStream(Path.Combine(folder,FileName),FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
        try
        {
            using var reader=new BinaryReader(input,System.Text.Encoding.UTF8,true);
            if(reader.ReadInt32()!=Magic)throw new InvalidDataException();
            int count=reader.ReadInt32();
            if(count is <1 or >500)throw new InvalidDataException();
            count*=2;
            long next=8+count*EntrySize;
            for(int i=0;i<count;i++)
            {
                var page=new Page(reader.ReadInt64(),reader.ReadInt32(),reader.ReadInt32(),reader.ReadInt32(),reader.ReadBytes(32));
                if(page.Offset!=next||page.Length is <24 or >80_000_000||page.Width is <1 or >1920||page.Height is <1 or >8192)
                    throw new InvalidDataException();
                next+=page.Length;
                pages.Add(page);
            }
            if(next!=input.Length)throw new InvalidDataException();
        }
        catch{input.Dispose();throw;}
    }

    // Validate cached bytes off the UI thread before they become available for projection.
    public void Verify(CancellationToken token)
    {
        var buffer=new byte[pages.Max(p=>p.Length)];
        foreach(var page in pages)
        {
            token.ThrowIfCancellationRequested();
            var span=buffer.AsSpan(0,page.Length);
            input.Position=page.Offset;input.ReadExactly(span);
            if(BinaryPrimitives.ReadInt32BigEndian(span[16..])!=page.Width||
               BinaryPrimitives.ReadInt32BigEndian(span[20..])!=page.Height||
               !SHA256.HashData(span).AsSpan().SequenceEqual(page.Digest))throw new InvalidDataException();
        }
    }

    public void Attach(PresenterDocument document)
    {
        for(int i=0;i<Count;i++)document.Slides.Add(new CachedSlide(this,i,pages[i*2].Width,pages[i*2].Height));
        document.Archive=this;
    }

    internal byte[] Bytes(int index)
    {
        var page=pages[index];
        var data=new byte[page.Length];
        int offset=0;
        while(offset<data.Length)
        {
            int read=RandomAccess.Read(input.SafeFileHandle,data.AsSpan(offset),page.Offset+offset);
            if(read==0)throw new EndOfStreamException();
            offset+=read;
        }
        return data;
    }
    public bool IsDisposed {get;private set;}
    public void Dispose(){IsDisposed=true;input.Dispose();}
    internal BitmapSource Preview(int index)=>CachedSlide.Read(Bytes(index*2+1),pages[index*2+1].Width);
}

internal sealed class CachedSlide:Canvas
{
    readonly SlideArchive archive;
    readonly int index;
    readonly Image picture=new();
    public CachedSlide(SlideArchive archive,int index,int width,int height)
    {
        this.archive=archive;this.index=index;
        Width=picture.Width=width;Height=picture.Height=height;Background=Brushes.White;
        Children.Add(picture);
        // WPF can deliver a pending Loaded after a presenter rebuild or window close.
        Loaded+=(_,_)=>{if(!archive.IsDisposed)picture.Source??=archive.Preview(index);};
        Unloaded+=(_,_)=>picture.Source=null;
    }
    public byte[] Png()=>archive.Bytes(index*2);
    public BitmapSource Decode(int width)
    {
        if(picture.Source is BitmapSource visible&&visible.PixelWidth==width)return visible;
        return Read(width<=170?archive.Bytes(index*2+1):Png(),Math.Clamp(width,1,Math.Max(1,(int)(8192*Width/Height))));
    }
    internal static BitmapSource Read(byte[] png,int width)
    {
        using var stream=new MemoryStream(png,false);
        var image=new BitmapImage();
        image.BeginInit();
        image.CacheOption=BitmapCacheOption.OnLoad;
        image.DecodePixelWidth=width;
        image.StreamSource=stream;
        image.EndInit();image.Freeze();
        return image;
    }
    public BitmapSource Show(BitmapSource? prepared)
    {
        var preview=prepared??picture.Source as BitmapSource??archive.Preview(index);
        picture.Source=preview;return preview;
    }
}
