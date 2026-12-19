// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ServiceCenter;
public sealed partial class MainWindow
{
    void PreviewMaterial()
    {
        if(materialList.SelectedItem is not MaterialRow row){status.Text=T("Выберите материал","Виберіть матеріал");return;}
        PreviewPlanMaterial(row.Item,false);
    }
    void PreviewPlanMaterial(MaterialItem item,bool inPlan)
    {
        try
        {
            if(item.Kind<MaterialKind.YouTube&&!File.Exists(item.Source))
                throw new FileNotFoundException(T("Файл недоступен · ","Файл недоступний · ")+item.Title);
            switch(item.Kind)
            {
                case MaterialKind.Presentation:
                case MaterialKind.Pdf: OpenPresenter(item.Source);break;
                case MaterialKind.Music: Presenter();SelectMusic(item.Source);break;
                case MaterialKind.Video:
                case MaterialKind.YouTube: AddVideos([item.Source]);break;
                case MaterialKind.Scripture:PreviewScripture(item);break;
                case MaterialKind.Note:
                    var note=Stack(Text(item.Title),Text(T("Только для оператора","Лише для оператора"),true),
                        new TextBox{Text=item.Body,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,MinHeight=120,
                            MaxHeight=390,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
                    if(!inPlan)note.Children.Add(Button(T("Изменить","Змінити"),()=>MaterialEditor(MaterialKind.Note,item)));
                    note.Children.Add(Button(T("К докладчику","До доповідача"),Presenter));
                    note.Tag="PrivateNote";center.Content=note;break;
                case MaterialKind.Announcement:
                case MaterialKind.Picture:StageMaterial(item);break;
            }
        }
        catch(Exception error){ReportError(T("Не удалось открыть материал","Не вдалося відкрити матеріал"),error);}
    }
    void StageMaterial(MaterialItem item)
    {
        var page=new Canvas{Width=1920,Height=1080,Background=Brushes.Black};
        if(item.Kind==MaterialKind.Picture)
        {
            using var input=File.OpenRead(item.Source);
            var source=new BitmapImage();source.BeginInit();source.StreamSource=input;source.CacheOption=BitmapCacheOption.OnLoad;
            source.DecodePixelWidth=1920;source.EndInit();source.Freeze();
            page.Children.Add(new Image{Width=1920,Height=1080,Stretch=Stretch.Uniform,Source=source});
        }
        else
        {
            var text=new TextBlock{Text=item.Body,FontFamily=new FontFamily("Segoe UI"),FontWeight=FontWeights.SemiBold,
                Foreground=Brushes.White,TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center,Width=1680};
            for(int size=124;size>=16;size-=2)
            {
                text.FontSize=size;text.Measure(new Size(text.Width,double.PositiveInfinity));
                if(text.DesiredSize.Height<=900)break;
            }
            if(text.DesiredSize.Height>900)throw new InvalidOperationException(T("Сократите объявление или число строк","Скоротіть оголошення або кількість рядків"));
            Canvas.SetTop(text,(1080-text.DesiredSize.Height)/2);Canvas.SetLeft(text,120);
            page.Children.Add(text);
        }
        presenterOpenCancel?.Cancel();presenterDocument?.Archive?.Dispose();ResetPresentationFrames();
        presenterDocument=new PresenterDocument();presenterDocument.Slides.Add(page);
        RememberStage(item);previewSlide=0;presentationTitle=item.Title;state.OpenSong=null;state.BiblePreviewActive=false;
        thumbnailCache.Clear();RefreshQueue();CloseSearch();Presenter();Persist();
        status.Text=T("Предпросмотр · ","Перегляд · ")+item.Title;
    }
}

