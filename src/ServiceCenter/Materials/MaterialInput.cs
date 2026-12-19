// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using ServiceCenter.Telegram.Unigram;

namespace ServiceCenter;
public sealed partial class MainWindow
{
    string MaterialDirectory=>string.IsNullOrWhiteSpace(state.MaterialDirectory)?Path.Combine(store.DirectoryPath,"materials"):state.MaterialDirectory;
    void MaterialLocationSettings(StackPanel form)
    {
        form.Children.Add(Text(T("Хранение материалов","Зберігання матеріалів")));
        var location=Text(MaterialDirectory,true);location.Tag="MaterialLocation";form.Children.Add(location);
        form.Children.Add(Text(T("Новые копии из Telegram, загрузок и со съёмных дисков будут сохраняться здесь. Ранее добавленные файлы останутся на своих местах.",
            "Нові копії з Telegram, завантажень і зі знімних дисків зберігатимуться тут. Раніше додані файли залишаться на своїх місцях."),true));
        var buttons=new WrapPanel();
        buttons.Children.Add(Button(T("Выбрать папку…","Вибрати папку…"),()=>{
            var dialog=new OpenFolderDialog{Title=T("Папка для материалов","Папка для матеріалів")};
            if(dialog.ShowDialog(this)!=true)return;
            state.MaterialDirectory=dialog.FolderName;location.Text=MaterialDirectory;Persist();
        }));
        buttons.Children.Add(Button(T("По умолчанию","За замовчуванням"),()=>{
            state.MaterialDirectory=null;location.Text=MaterialDirectory;Persist();
        }));
        form.Children.Add(buttons);
    }
    string MaterialPickerFilter=>T("Материалы","Матеріали")+"|*.ppt;*.pptx;*.pdf;*.mp3;*.wav;*.flac;*.ogg;*.m4a;*.aac;*.wma;*.aif;*.aiff;*.mp4;*.webm;*.m4v;*.mov;*.mkv;*.avi;*.wmv;*.mpg;*.mpeg;*.png;*.jpg;*.jpeg;*.bmp;*.tiff;*.tif";
    void PickMaterials()
    {
        var dialog=new OpenFileDialog{Multiselect=true,Filter=MaterialPickerFilter};
        if(dialog.ShowDialog(this)==true)_=ImportMaterials(dialog.FileNames,selectedCategory);
    }
    async Task ImportMaterials(string[] paths,Guid? folder,string? telegramName=null)
    {
        var roots=state.Roots.ToArray();string location=MaterialDirectory;
        var token=preparationLifetime.Token;
        List<string> failed=[];List<MaterialItem> done=[];
        var unique=new HashSet<Guid>();
        foreach(string path in paths)
        {
            if(closingWindow)return;
            try
            {
                var result=await Task.Run(()=>MaterialFiles.Import(path,roots,location,telegramName,token),token);
                if(closingWindow)return;
                if(folder!=null&&!state.Categories.Any(c=>c.Id==folder&&!c.Deleted))folder=null;
                var item=MaterialCatalog.Keep(state,result,folder);
                if(unique.Add(item.Id))done.Add(item);
                if(item.Kind is MaterialKind.Presentation or MaterialKind.Pdf&&telegramName!=null)LocalTelegramFile(item.Source);
            }
            catch(OperationCanceledException)when(token.IsCancellationRequested){return;}
            catch(Exception e){failed.Add(Path.GetFileName(path)+" · "+e.Message);}
        }
        if(done.Count>0)
        {
            Reveal(done[0],folder);
            status.Text=T("Добавлено в материалы · ","Додано до матеріалів · ")+done.Count;
        }
        if(failed.Count>0)ShowNotice(NoticeLevel.Warning,T("Не удалось добавить · ","Не вдалося додати · ")+failed.Count,string.Join("\n",failed.Take(3)));
    }
    void Reveal(MaterialItem item,Guid? folder)
    {
        if(!Layout.MaterialsVisible)ToggleWorkspacePanel("materials");
        SelectFolder(folder);FilterMaterials(item.Key);UpdatePreparation();
        if(TryPersist())ShowNotice(NoticeLevel.Success,T("В материалах","У матеріалах"),item.Title);
    }
    async Task IncomingMaterial(SelectedMaterial message)
    {
        if(!message.Valid()||closingWindow)return;
        if(message.Kind is "music" or "musicLink"){await IncomingMusic(message);return;}
        var folder=selectedCategory;
        if(message.Kind=="file"){await ImportMaterials([message.PathOrText],folder,message.Name);return;}
        var item=message.Kind=="youtube"?MaterialCatalog.YouTube("https://youtu.be/"+message.PathOrText):
            new MaterialItem{Kind=MaterialKind.Note,Title=ShortTitle(message.PathOrText),Body=message.PathOrText};
        Reveal(MaterialCatalog.Keep(state,item,folder),folder);
    }
    static string ShortTitle(string text)
    {
        var title=text.Trim().Split(['\n','\r'],2)[0].Trim();
        return title.Length<=70?title:title[..70]+"…";
    }
    void MaterialEditor(MaterialKind kind,MaterialItem? edit=null)
    {
        bool link=kind==MaterialKind.YouTube;
        var name=new TextBox{Tag="MaterialTitle",Text=edit?.Title??"",MaxLength=120,Margin=new Thickness(3)};
        var content=new TextBox{Tag="MaterialContent",Text=link?edit?.Source??"":edit?.Body??"",AcceptsReturn=!link,TextWrapping=TextWrapping.Wrap,
            MaxLength=kind==MaterialKind.Announcement?1200:4096,MinHeight=link?32:150,MaxHeight=320,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Margin=new Thickness(3)};
        var errors=Text("",true);
        var issue=kind switch {
            MaterialKind.YouTube=>T("Вставьте ссылку на видео YouTube","Вставте посилання на відео YouTube"),
            MaterialKind.Announcement=>T("В зал выводится только текст. До показа доступен предпросмотр.","У зал виводиться лише текст. Перед показом доступний перегляд."),
            _=>T("Эту заметку видит только оператор","Цю нотатку бачить лише оператор")};
        var folder=selectedCategory;
        void Save(bool preview)
        {
            var title=name.Text.Trim();var body=content.Text.Trim();
            if(body.Length==0){errors.Text=T("Заполните поле","Заповніть поле");return;}
            if(link&&SelectedVideo.ParseLink(body)==null){errors.Text=T("Проверьте ссылку YouTube","Перевірте посилання YouTube");return;}
            var item=link?MaterialCatalog.YouTube(body,title):new MaterialItem{Kind=kind,Body=body,Title=title==""?ShortTitle(body):title};
            var existing=MaterialCatalog.Find(state,item);
            if(edit!=null)
            {
                if(existing!=null&&edit!=existing){errors.Text=T("Такая ссылка уже есть","Таке посилання вже є");return;}
                edit.Source=item.Source;edit.Title=item.Title;edit.Body=item.Body;item=edit;
            }
            else item=MaterialCatalog.Keep(state,item,folder);
            Reveal(item,folder);
            if(preview)PreviewMaterial();else Presenter();
        }
        var buttons=new WrapPanel();
        var save=Button(T("Сохранить","Зберегти"),()=>Save(false));save.Tag="SaveMaterial";save.Style=(Style)FindResource("AccentButton");
        buttons.Children.Add(save);buttons.Children.Add(Button(T("Сохранить и открыть","Зберегти й відкрити"),()=>Save(true)));
        buttons.Children.Add(Button(T("Отмена","Скасувати"),Presenter));
        var heading=Text(MaterialKinds[(int)kind]);heading.Style=(Style)FindResource("SettingsHeading");
        center.Content=Stack(heading,Text(T("Название в списке","Назва у списку")),name,Text(issue,true),content,buttons,errors);
        name.Focus();
    }
    void SaveScripture()
    {
        var rows=SelectedBibleRows();
        if(rows.Count==0||state.BiblePrimary==null){ShowNotice(NoticeLevel.Warning,T("Сначала выберите стихи в Библии","Спочатку виберіть вірші в Біблії"));return;}
        var translation=bible.Translations().FirstOrDefault(t=>t.Id==state.BiblePrimary);
        if(translation==null)return;
        string title=rows[0].Reference+(rows.Count>1?" … "+rows[^1].Reference:"")+" · "+translation.ShortName;
        var item=new MaterialItem{Kind=MaterialKind.Scripture,Title=title,Translation=translation.Id,
            Places=rows.Select(r=>new BiblePlace(r.Verse.Book,r.Verse.Chapter,r.Verse.Number)).ToList()};
        Reveal(MaterialCatalog.Keep(state,item,selectedCategory),selectedCategory);
    }
    List<BibleRow> ScriptureRows(MaterialItem item)
    {
        if(item.Translation==null||item.Places.Count==0||!bible.Translations().Any(t=>t.Id==item.Translation))
        {
            if(item.Places.Count>0&&item.ReceivedVerses is {} saved&&saved.Length==item.Places.Count)
                return item.Places.Select((p,i)=>new BibleRow(new BibleVerse(p.Book,p.Chapter,p.Verse,saved[i].Text),saved[i].Reference,saved[i].Text)).ToList();
            throw new InvalidOperationException(T("Подключите сохранённый перевод Библии","Підключіть збережений переклад Біблії"));
        }
        var books=bible.Books(item.Translation).ToDictionary(b=>b.Key);
        return item.Places.Select(place=>{
            var verse=bible.Verse(item.Translation,place.Book,place.Chapter,place.Verse)??throw new InvalidDataException(item.Title);
            return new BibleRow(verse,books[place.Book].Name+" "+place.Chapter+":"+place.Verse,verse.Text);
        }).ToList();
    }
    void PreviewScripture(MaterialItem item)
    {
        var rows=ScriptureRows(item);
        if(item.ReceivedVerses!=null&&!bible.Translations().Any(t=>t.Id==item.Translation))
        {
            var snapshot=new BibleTranslation(item.Translation!,item.Title,"","","","","",0,rows.Count);
            var doc=BibleSlides.Create(rows,snapshot,null,state);
            presenterOpenCancel?.Cancel();presenterDocument?.Archive?.Dispose();ResetPresentationFrames();
            presenterDocument=doc;RememberStage(item);previewSlide=0;presentationTitle=item.Title;state.OpenSong=null;state.BiblePreviewActive=false;
            thumbnailCache.Clear();RefreshQueue();CloseSearch();Presenter();Persist();
            status.Text=T("Полученный текст · ","Отриманий текст · ")+item.Title;
            return;
        }
        var first=rows[0].Verse;
        buildingBible=true;
        try
        {
            bibleTranslation.SelectedItem=bibleTranslation.Items.OfType<BibleTranslation>().First(t=>t.Id==item.Translation);
            state.BiblePrimary=item.Translation;state.BibleBook=first.Book;state.BibleChapter=first.Chapter;
            state.BibleSelected=rows.Where(r=>r.Verse.Book==first.Book&&r.Verse.Chapter==first.Chapter).Select(r=>r.Verse.Number).ToList();
            state.BibleSelection=item.Places.ToList();
        }
        finally{buildingBible=false;}
        LoadBibleNavigation();speechRevision=-1;RefreshSpeech();
        StageBible(MakeBibleRows(rows.Select(r=>r.Verse)),false);
    }
}

