using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    List<BibleRow> presentedBibleRows=new();
    BibleVerse? CurrentPresentedBibleVerse()
    {
        if(presenterDocument==null||presenterDocument.Slides.Count==0)return null;
        string? reference=presenterDocument.Slides[Math.Clamp(previewSlide,0,presenterDocument.Slides.Count-1)].Tag as string;
        return presentedBibleRows.FirstOrDefault(row=>row.Reference==reference)?.Verse;
    }
    bool CanStepBible(int direction)
    {
        if(presenterDocument==null||state.BiblePrimary==null)return false;
        int target=previewSlide+direction;
        if(target>=0&&target<presenterDocument.Slides.Count&&Equals(presenterDocument.Slides[target].Tag,presenterDocument.Slides[previewSlide].Tag))return true;
        return CurrentPresentedBibleVerse() is BibleVerse current&&bible.AdjacentVerse(state.BiblePrimary,current,direction)!=null;
    }
    void FocusBibleSearch(bool reference)
    {
        if(!Layout.BibleVisible)ToggleWorkspacePanel("bible");
        var input=reference?bibleReference:bibleQuery;
        if(input?.IsEnabled!=true){BibleManager();status.Text=T("Подключите перевод Библии в настройках.","Підключіть переклад Біблії в налаштуваннях.");return;}
        input.Focus();Keyboard.Focus(input);input.SelectAll();input.BringIntoView();
    }
    bool HandleBibleFocusKey(KeyEventArgs e)
    {
        if(MatchesBinding(state.BibleReferenceKey,e)&&UniqueBinding("reference")){FocusBibleSearch(true);return true;}
        if(MatchesBinding(state.BibleQueryKey,e)&&UniqueBinding("query")){FocusBibleSearch(false);return true;}
        return false;
    }
    void NavigateBibleVerse(int direction,bool fromPresentation=false)
    {
        if(testPreviewActive||state.BiblePrimary==null)return;
        var selection=SelectedBibleRows();BibleVerse? current=direction>0?selection.LastOrDefault()?.Verse:selection.FirstOrDefault()?.Verse;
        if(fromPresentation&&presenterDocument!=null&&state.BiblePreviewActive)
        {
            current=CurrentPresentedBibleVerse()??current;
        }
        if(current==null)return;
        var next=bible.AdjacentVerse(state.BiblePrimary,current,direction);
        if(next==null){status.Text=direction>0?T("Следующего стиха нет.","Наступного вірша немає."):T("Предыдущего стиха нет.","Попереднього вірша немає.");return;}
        bibleQueryCancel?.Cancel();bibleDelay.Stop();
        state.BibleBook=next.Book;state.BibleChapter=next.Chapter;state.BibleSelected=new(){next.Number};
        var target=!bibleSearchMode&&bibleVerses.ItemsSource is List<BibleRow> chapter
            ?chapter.FirstOrDefault(r=>r.Verse==next):null;
        if(target!=null)
        {
            buildingBible=true;
            try{bibleVerses.SelectedItems.Clear();bibleVerses.SelectedItem=target;}
            finally{buildingBible=false;}
            RefreshBiblePreview();
        }
        else LoadBibleNavigation();
        var row=SelectedBibleRows().FirstOrDefault();if(row!=null){bibleReference.Text=row.Reference;bibleVerses.ScrollIntoView(row);}
        ShowBibleSelection(true);
    }
    ContextMenu BibleActionsMenu()
    {
        var menu=new ContextMenu();
        void Item(string title,Action action){var item=new MenuItem{Header=title};item.Click+=(_,_)=>action();menu.Items.Add(item);}
        Item(T("Предпросмотр","Передперегляд"),()=>ShowBibleSelection(false));
        Item(T("В материалы","У матеріали"),SaveScripture);
        Item(T("Сравнение переводов","Порівняння перекладів"),BibleCompare);
        Item(T("Сохранить стихи в PPTX","Зберегти вірші у PPTX"),()=>{if(SelectedBibleRows().Count==0)return;var old=presenterDocument;ShowBibleSelection(false);if(!ReferenceEquals(old,presenterDocument))SaveBiblePresentation();});
        menu.Items.Add(new Separator());
        Item(T("Предыдущая глава / страница поиска","Попередній розділ / сторінка пошуку"),()=>BiblePage(-1));
        Item(T("Следующая глава / страница поиска","Наступний розділ / сторінка пошуку"),()=>BiblePage(1));
        return menu;
    }
}
