using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
namespace ServiceCenter;
public sealed partial class MainWindow
{
    PresenterDocument? presenterDocument;int previewSlide;bool testPreviewActive;string? presentationTitle;
    readonly Dictionary<int,System.Windows.Media.Imaging.BitmapSource> thumbnailCache=new();
    Viewbox? presenterImage;TextBlock? presenterCounter;Button? presenterPrevious,presenterNext;ListBox? presenterThumbnails;
    PresenterDocument? visiblePresenterDocument;
    CancellationTokenSource? presenterOpenCancel;
    object? presenterLoadingPrevious;
    void UpdatePresenterSlide()
    {
        if(presenterDocument==null)return;
        if(state.ServiceActive)Schedule();
        if(!ReferenceEquals(visiblePresenterDocument,presenterDocument)||center.Content is not FrameworkElement{Tag:"PresenterSlides"}||presenterImage==null){Presenter();return;}
        var canvas=presenterDocument.Slides[previewSlide];PrepareVisiblePage();if(!ReferenceEquals(presenterImage.Child,canvas)){presenterImage.Child=null;Detach(canvas);presenterImage.Child=canvas;}
        presenterCounter!.Text=(previewSlide+1)+" / "+presenterDocument.Slides.Count;
        presenterPrevious!.IsEnabled=state.BiblePreviewActive?CanStepBible(-1):previewSlide>0;
        presenterNext!.IsEnabled=state.BiblePreviewActive?CanStepBible(1):previewSlide<presenterDocument.Slides.Count-1;
        presenterThumbnails!.SelectedIndex=previewSlide;presenterThumbnails.ScrollIntoView(presenterThumbnails.SelectedItem);
        RefreshSpeakerNote();
    }
    async void OpenPresenter(string path)=>await LoadPresenterAsync(path,default);
    async Task LoadPresenterAsync(string path,CancellationToken token)
    {
        if(!File.Exists(path)){Badge(path).Update(PreparationState.Failed,state.Language=="uk");ShowNotice(NoticeLevel.Warning,T("Файл недоступен","Файл недоступний"),T("Файл не найден: ","Файл не знайдено: ")+Path.GetFileName(path));return;}
        presenterOpenCancel?.Cancel();using var cancellation=CancellationTokenSource.CreateLinkedTokenSource(token);presenterOpenCancel=cancellation;
        preparation?.Foreground(true);
        var previousBadge=Badge(path).State;
        Badge(path).Update(PreparationState.Working,state.Language=="uk");
        var previousView=center.Content is FrameworkElement{Tag:"PresenterLoading"}?presenterLoadingPrevious:center.Content;UIElement? loadingView=null;
        try{
            status.Text=T("Подготовка презентации…","Підготовка презентації…");
            if(presenterDocument==null){presenterLoadingPrevious=previousView;var loading=Stack(Text(T("Подготовка презентации","Підготовка презентації")),Text(Path.GetFileNameWithoutExtension(path),true),Skeleton(4),Button(T("Отмена","Скасувати"),()=>{if(!cancellation.IsCancellationRequested)cancellation.Cancel();}));loading.Tag="PresenterLoading";loadingView=loading;center.Content=loadingView;}
            var document=await PresentationLoader.OpenAsync(path,Path.Combine(store.DirectoryPath,"presentation-cache"),cancellation.Token);if(closingWindow||cancellation.IsCancellationRequested){document.Archive?.Dispose();return;}
            try{await PrepareSongStyle(document,state.ActiveProjection,cancellation.Token);}
            catch{document.Archive?.Dispose();throw;}
            if(closingWindow||cancellation.IsCancellationRequested){document.Archive?.Dispose();return;}
            StyleSong(document,state.ActiveProjection);
            ActivatePresentation(path,document);
        }catch(OperationCanceledException){}
        catch(Exception e){if(!cancellation.IsCancellationRequested){Badge(path).Update(PreparationState.Failed,state.Language=="uk");preparation?.Opened(path,null);ReportError(T("Не удалось открыть презентацию","Не вдалося відкрити презентацію"),e,T("Повторить","Повторити"),()=>OpenPresenter(path));}}
        finally{
            if(cancellation.IsCancellationRequested&&Badge(path).State==PreparationState.Working)
                Badge(path).Update(previousBadge==PreparationState.Working?PreparationState.Waiting:previousBadge,state.Language=="uk");
            if(ReferenceEquals(presenterOpenCancel,cancellation)){
                resumeFile=null;
                preparation?.Foreground(false);presenterOpenCancel=null;presenterLoadingPrevious=null;if(loadingView!=null&&ReferenceEquals(center.Content,loadingView)&&!closingWindow)center.Content=previousView;}}
    }
    void ActivatePresentation(string path,PresenterDocument document,int? initialSlide=null)
    {
            var previous=presenterDocument;
            RecordOpening(path,document);
            bool sameSong=string.Equals(state.OpenSong,path,StringComparison.OrdinalIgnoreCase);presenterDocument=document;ResetPresentationFrames();previous?.Archive?.Dispose();thumbnailCache.Clear();var restored=RestoredSlide(path,document.Slides.Count);previewSlide=initialSlide??restored;state.BiblePreviewActive=false;presentationTitle=Path.GetFileNameWithoutExtension(path);state.OpenSong=path;if(!sameSong||CurrentMusicPath==null)OfferSongTrack(path);RefreshQueue();CloseSearch();
            if(mode!="presenter")Switch("presenter");else Presenter();AddHistory(T("Открыто в докладчике: ","Відкрито в доповідачі: ")+Path.GetFileNameWithoutExtension(path));
            if(initialSlide.HasValue)Schedule();else Persist();
            status.Text=document.RenderWarning??(document.HasUnsupported?T("Есть неподдержанные элементы. Проверьте оформление, исходник доступен через ПКМ.","Є непідтримувані елементи. Перевірте оформлення, оригінал доступний через ПКМ."):path.EndsWith(".pdf",StringComparison.OrdinalIgnoreCase)?T("PDF импортирован страницами-изображениями. Вывод выключен.","PDF імпортовано як зображення сторінок. Виведення вимкнено."):T("Презентация открыта. Вывод выключен.","Презентацію відкрито. Виведення вимкнено."));
    }
    void OpenPresentationDialog(){var dialog=new OpenFileDialog{Filter="Презентации|*.pptx;*.ppt;*.pdf|Изображения|*.png;*.jpg;*.jpeg"};if(dialog.ShowDialog(this)==true){if(new[]{".png",".jpg",".jpeg"}.Contains(Path.GetExtension(dialog.FileName).ToLowerInvariant()))OpenPicture(dialog.FileName);else OpenPresenter(dialog.FileName);}}
    void OpenPicture(string path){try{var imported=Path.Combine(store.DirectoryPath,"image-"+Guid.NewGuid().ToString("N")+".pptx");DeckFactory.FromPicture(imported,path);OpenPresenter(imported);}catch(Exception e){ReportError(T("Не удалось открыть изображение","Не вдалося відкрити зображення"),e);}}
    UIElement Thumbnails(PresenterDocument document,Action<int> select)
    {
        var list=new ListBox{Width=158,MaxHeight=560,Padding=new Thickness(0)};
        ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
        noteMarkers.Clear();
        for(int i=0;i<document.Slides.Count;i++)
        {
            int index=i;
            var stack=new StackPanel();
            var heading=new DockPanel{Width=136};
            if(document.Notes!=null)
            {
                var marker=NoteIcon(13);
                marker.ToolTip=T("Есть заметка докладчика","Є нотатка доповідача");
                marker.Visibility=document.Notes.HasNote(index)?Visibility.Visible:Visibility.Collapsed;
                noteMarkers.Add(marker);
                DockPanel.SetDock(marker,Dock.Right);
                heading.Children.Add(marker);
            }
            heading.Children.Add(new TextBlock{Text=(i+1).ToString(),Foreground=fg});
            stack.Children.Add(heading);
            var image=new Image{Width=136,Height=80,Stretch=Stretch.Uniform};
            stack.Children.Add(image);
            var item=new ListBoxItem{Content=stack,Padding=new Thickness(2)};
            item.MouseLeftButtonUp+=(s,e)=>select(index);
            item.Loaded+=(s,e)=>{
                if(closingWindow||presenterDocument!=document)return;
                try
                {
                    if(!thumbnailCache.TryGetValue(index,out var source))
                    {
                        source=SlideBitmap.Source(document.Slides[index],170);
                        thumbnailCache[index]=source;
                        if(thumbnailCache.Count>80)thumbnailCache.Remove(thumbnailCache.Keys.First(k=>k!=index));
                    }
                    image.Source=source;
                }
                catch{}
            };
            list.Items.Add(item);
        }
        return list;
    }
    void ClosePresentation(){presenterOpenCancel?.Cancel();output?.Clear();presenterDocument?.Archive?.Dispose();presenterDocument=null;visiblePresenterDocument=null;presenterImage=null;presenterThumbnails=null;ResetNotesView();stagedDocument=null;stagedPreview=null;ResetPresentationFrames();state.OpenSong=null;state.BiblePreviewActive=false;presentationTitle=null;thumbnailCache.Clear();RefreshQueue();Presenter();Persist();}
    void StepPreview(int direction,bool send=false){if(presenterDocument==null)return;if(state.BiblePreviewActive){int target=previewSlide+direction;if(target<0||target>=presenterDocument.Slides.Count||!Equals(presenterDocument.Slides[target].Tag,presenterDocument.Slides[previewSlide].Tag)){NavigateBibleVerse(direction,true);return;}}previewSlide=Math.Clamp(previewSlide+direction,0,presenterDocument.Slides.Count-1);UpdatePresenterSlide();if(send)SendToOutput();}
    TextBlock? presenterHeading;
    void ReplaceScriptureView(PresenterDocument document)
    {
        // Retain the presenter controls and music player, but bind the thumbnails to the new pages.
        var layout=(Grid)center.Content;
        layout.Children.Remove(presenterThumbnails!);
        presenterThumbnails=(ListBox)Thumbnails(document,index=>{previewSlide=index;UpdatePresenterSlide();});
        layout.Children.Insert(0,presenterThumbnails);
        presenterHeading!.Text=T("Режим докладчика — ","Режим доповідача — ")+presentationTitle;
        visiblePresenterDocument=document;
        UpdatePresenterSlide();
    }
    UIElement PresenterSlides()
    {
        var document=presenterDocument!;previewSlide=Math.Clamp(previewSlide,0,document.Slides.Count-1);var canvas=document.Slides[previewSlide];PrepareVisiblePage();Detach(canvas);
        var image=new Viewbox{Stretch=Stretch.Uniform,Child=canvas,Height=220};var controls=new WrapPanel();var previous=Button(T("Назад","Назад"),()=>StepPreview(-1,output?.Live==true));previous.IsEnabled=state.BiblePreviewActive?CanStepBible(-1):previewSlide>0;controls.Children.Add(previous);controls.Children.Add(Text((previewSlide+1)+" / "+document.Slides.Count));var next=Button(T("Далее","Далі"),()=>StepPreview(1,output?.Live==true));next.IsEnabled=state.BiblePreviewActive?CanStepBible(1):previewSlide<document.Slides.Count-1;controls.Children.Add(next);var overview=Button(T("Все слайды","Усі слайди"),OpenSlideOverview);
        overview.Tag="AllSlides";controls.Children.Add(overview);
        controls.Children.Add(CommandButton("PresenterSendCaption",SendToOutput));controls.Children.Add(CommandButton("PresenterClearCaption",()=>{output?.Clear();Presenter();}));controls.Children.Add(Button(T("Закрыть презентацию","Закрити презентацію"),ClosePresentation));
        var menu=state.BiblePreviewActive?BibleActionsMenu():new ContextMenu();var inspect=new MenuItem{Header=T("Проверка без вывода в зал","Перевірка без виведення до залу")};inspect.Click+=(_,_)=>TestPreview();menu.Items.Add(inspect);var more=Button("⋯",()=>{});more.ContextMenu=menu;more.Click+=(_,_)=>{menu.PlacementTarget=more;menu.IsOpen=true;};controls.Children.Add(more);
        Detach(outputStatus);outputStatus.Text=OutputLabel();outputStatus.Foreground=muted;outputStatus.TextWrapping=TextWrapping.Wrap;
        var view=Stack(presenterHeading=Text(T("Режим докладчика — ","Режим доповідача — ")+(presentationTitle??Path.GetFileNameWithoutExtension(state.OpenSong)??"")),image,SongTrackAttachment(),controls,outputStatus);
        ResetNotesView();
        if(document.Notes!=null)view.Children.Add(SpeakerNotesPane());
        else if(!state.BiblePreviewActive&&Comparison.SongComparison.Supported(document.SourcePath))
            view.Children.Add(Text(T("Не удалось прочитать заметки. Откройте оригинал в PowerPoint.","Не вдалося прочитати нотатки. Відкрийте оригінал у PowerPoint."),true));
        view.Children.Add(MusicPane());view.Tag="PresenterSlides";
        var layout=new Grid();layout.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(162)});layout.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});presenterThumbnails=(ListBox)Thumbnails(document,index=>{previewSlide=index;UpdatePresenterSlide();});presenterThumbnails.SelectedIndex=previewSlide;layout.Children.Add(presenterThumbnails);Grid.SetColumn(view,1);layout.Children.Add(view);layout.Tag="PresenterSlides";
        visiblePresenterDocument=document;presenterImage=image;presenterCounter=controls.Children.OfType<TextBlock>().Single();presenterPrevious=previous;presenterNext=next;return layout;
    }
    void TestPreview(){if(presenterDocument==null)return;testPreviewActive=true;var source=SlideBitmap.Source(presenterDocument.Slides[previewSlide],1280);center.Content=Stack(Text(T("Тестовый просмотр — только оператору","Тестовий перегляд — лише оператору")),new Image{Source=source,Height=350},Button(T("Вернуться","Повернутися"),Presenter));}
}
