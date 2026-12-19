// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Microsoft.Win32;
using ServiceCenter.Comparison;
using ServiceCenter.Telegram;

namespace ServiceCenter;
public sealed partial class MainWindow
{
    sealed partial class ComparisonPane
    {
        sealed class Result(int index,SharedSong primary)
        {
            public int Index{get;}=index;
            public SharedSong Primary{get;}=primary;
            public string? Path;
            public bool Manual;
            public SongPair? Pair;
            public string Issue="";
            public int Count=>Pair?.Changes.Count??-1;
            public TextBlock Status=null!;
        }
        readonly List<Result> results=[];
        ListBox songs=null!;
        DockPanel details=null!;
        string activeCode="";
        string[] queue=[];
        List<Song> library=[];
        void BuildSecondary()
        {
            results.Clear();activeCode="";
            var page=new DockPanel();content.Content=page;
            var connection=new DockPanel{Margin=new Thickness(0,0,0,10)};
            var fetch=ActionButton(T("Сравнить","Порівняти"),()=>Run(LoadSongs),"FetchComparison",true);
            Docked(connection,fetch,Dock.Right);
            connection.Children.Add(Label(T("Сверить песни основного компьютера с местными презентациями",
                "Звірити пісні основного комп’ютера з місцевими презентаціями"),true));
            Docked(page,connection,Dock.Top);
            songs=new ListBox{Tag="ComputerSongs",HorizontalContentAlignment=HorizontalAlignment.Stretch,Margin=new Thickness(0,0,14,0)};
            ScrollViewer.SetHorizontalScrollBarVisibility(songs,ScrollBarVisibility.Disabled);
            songs.SelectionChanged+=(_,_)=>ShowResult();
            var grid=new Grid();grid.ColumnDefinitions.Add(new(){Width=new GridLength(28,GridUnitType.Star),MinWidth=190});
            grid.ColumnDefinitions.Add(new(){Width=new GridLength(72,GridUnitType.Star)});
            grid.Children.Add(songs);
            details=new DockPanel{LastChildFill=true};Grid.SetColumn(details,1);grid.Children.Add(details);page.Children.Add(grid);
            var instructions=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(16)};
            instructions.Children.Add(Heading(T("Сравните текст, сохранив свой дизайн","Порівняйте текст, зберігаючи свій дизайн")));
            instructions.Children.Add(Label(T("На основном компьютере отметьте песни и нажмите «Передать выбранные». Затем нажмите «Сравнить» здесь.",
                "На основному комп’ютері позначте пісні та натисніть «Передати вибрані». Потім натисніть «Порівняти» тут.")));
            instructions.Children.Add(Label(T("Здесь программа ищет пары в вашей очереди и библиотеке. Исправления вносятся только после подтверждения на этом компьютере.",
                "Програма шукає пари у вашій черзі й бібліотеці. Виправлення вносяться лише після підтвердження на цьому комп’ютері."),true));
            details.Children.Add(instructions);
        }
        async Task LoadSongs(CancellationToken token)
        {
            string code=owner.comparisonRemoteCode;
            note.Text=T("Подключаюсь к основному компьютеру…","Підключаюся до основного комп’ютера…");
            var remote=await ComparisonLink.Fetch(code,token);
            queue=owner.state.SongQueue.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            library=await Task.Run(()=>owner.library.List(),token);
            library.AddRange(owner.state.Materials.Where(m=>m.Kind==MaterialKind.Presentation)
                .Select(m=>new Song(m.Source,m.Title,"","",false,false)));
            var prepared=new List<Result>();
            var manual=activeCode==code?results.Where(r=>r.Path!=null).ToDictionary(r=>r.Index):[];
            var catalog=await Task.Run(()=>new SongCatalog(queue,library),token);
            for(int i=0;i<remote.Length;i++)
            {
                token.ThrowIfCancellationRequested();
                var r=new Result(i,remote[i]);prepared.Add(r);
                note.Text=T("Проверяю ","Перевіряю ")+(i+1)+" / "+remote.Length+"  ·  "+r.Primary.Name;
                r.Path=manual.TryGetValue(i,out var original)&&original.Primary.Name==r.Primary.Name&&original.Manual?
                    original.Path:catalog.Match(r.Primary);
                r.Manual=original?.Manual==true&&r.Path==original.Path;
                await Calculate(r,token);
            }
            token.ThrowIfCancellationRequested();
            activeCode=code;results.Clear();results.AddRange(prepared);songs.Items.Clear();
            foreach(var r in results)
            {
                var row=new StackPanel{Margin=new Thickness(5,4,5,4),Tag=r};
                var title=Label((r.Index+1).ToString("00")+"   "+Path.GetFileNameWithoutExtension(r.Primary.Name));
                title.Margin=new Thickness(3,0,3,1);title.FontWeight=FontWeights.SemiBold;
                r.Status=Label("",true);r.Status.Margin=new Thickness(3,2,3,1);row.Children.Add(title);row.Children.Add(r.Status);
                SetStatus(r);songs.Items.Add(row);
            }
            songs.SelectedIndex=Math.Max(0,results.FindIndex(r=>r.Count!=0));
            await SendCounts(token);
        }
        async Task Calculate(Result row,CancellationToken token)
        {
            row.Pair=null;
            if(row.Primary.Issue!=""){row.Issue=Problem(row.Primary.Issue);return;}
            if(row.Path==null){row.Issue=T("Нет однозначного совпадения. Выберите местную презентацию.","Немає однозначного збігу. Виберіть місцеву презентацію.");return;}
            var local=await Task.Run(()=>SongComparison.Read(row.Path,Cache,token),token);
            row.Issue=Problem(local.Song.Issue);
            if(row.Issue=="")row.Pair=await Task.Run(()=>SongPair.Compare(row.Primary,local,token),token);
        }
        string Problem(string issue)=>issue switch
        {
            ""=>"",
            "missing"=>T("Файл не найден.","Файл не знайдено."),
            "format"=>T("Для сравнения нужен файл PPT или PPTX.","Для порівняння потрібен файл PPT або PPTX."),
            "noText"=>T("На слайдах нет доступного текста.","На слайдах немає доступного тексту."),
            "limit"=>T("Слишком большой объём текста.","Завеликий обсяг тексту."),
            _=>T("Не удалось прочитать презентацию. Проверьте файл.","Не вдалося прочитати презентацію. Перевірте файл.")
        };
        async Task SendCounts(CancellationToken token)
        {
            var counts=results.Select(r=>r.Count).ToArray();
            owner.RecordComparisons(results.Select(r=>r.Path).ToArray(),counts);
            string summary=Summary(counts);
            note.Text=summary;
            bool detailed=owner.TransferReady;
            var positions=results.Select(r=>r.Pair?.Changes.Take(100).SelectMany((c,i)=>{
                var end=r.Pair.Alignment!.Ends[i];
                return detailed?new[]{c.LocalNumber??0,c.RemoteNumber??0,end.First,end.Last}:new[]{c.LocalNumber??0,c.RemoteNumber??0};
            }).ToArray()??Array.Empty<int>()).ToArray();
            try{await ComparisonLink.Fetch(activeCode,token,counts:counts,positions:positions,selectionId:results[0].Primary.SelectionId);}
            catch(Exception)when(!token.IsCancellationRequested){note.Text=summary+T("   ·   Не удалось передать итог.","   ·   Не вдалося передати підсумок.");}
        }
        void SetStatus(Result r)
        {
            r.Status.Text=ResultLabel(r.Count);
            r.Status.Foreground=r.Count==0?owner.accent:r.Count>0?Brushes.SandyBrown:owner.muted;
        }
        async Task RefreshResult(Result result,CancellationToken token)
        {
            await Calculate(result,token);SetStatus(result);ShowResult();await SendCounts(token);
        }
        void ShowResult()
        {
            details.Children.Clear();
            if(songs.SelectedItem is not FrameworkElement{Tag:Result r})return;
            var header=new StackPanel();
            var paths=new DockPanel();
            var choose=ActionButton(T("Выбрать пару…","Вибрати пару…"),()=>Choose(r),"ChoosePair");
            Docked(paths,choose,Dock.Right);
            var primary=Heading(r.Primary.Name);primary.TextTrimming=TextTrimming.CharacterEllipsis;primary.TextWrapping=TextWrapping.NoWrap;
            paths.Children.Add(primary);header.Children.Add(paths);
            var local=Label(T("На этом ПК  ·  ","На цьому ПК  ·  ")+(r.Path==null?"—":Path.GetFileName(r.Path)),true);
            local.ToolTip=r.Path;header.Children.Add(local);
            Docked(details,header,Dock.Top);
            var footer=new StackPanel{Margin=new Thickness(0,7,0,0)};
            Docked(details,footer,Dock.Bottom);
            if(r.Path!=null&&undo.TryGetValue(r.Path,out var receipt))
            {
                var recovery=new WrapPanel();
                recovery.Children.Add(ActionButton(T("Отменить исправление","Скасувати виправлення"),()=>Restore(r,receipt),"RestoreSong"));
                recovery.Children.Add(ActionButton(T("Резервная копия","Резервна копія"),()=>OpenBackup(receipt)));
                footer.Children.Add(recovery);
            }
            if(r.Pair==null)
            {
                var missing=new StackPanel();missing.Children.Add(Label(r.Issue));
                if(r.Primary.Slides.FirstOrDefault(s=>s.Length>0) is string sample)missing.Children.Add(Label(sample,true));
                details.Children.Add(Scroll(missing));return;
            }
            var pair=r.Pair;
            var titles=Columns(Label(T("Основной ПК","Основний ПК")+"  ·  "+pair.Primary.Slides.Length,true),
                Label(T("Этот ПК","Цей ПК")+"  ·  "+pair.Secondary.Song.Slides.Length,true));
            header.Children.Add(titles);
            var map=pair.Alignment!;
            if(map.Matching.Count>0)
            {
                var numbers=map.Matching.Select(m=>m.Key+" ↔ "+string.Join(", ",m.Value));
                var content=Label(string.Join("     ·     ",numbers),true);
                header.Children.Add(new Expander{Header=T("Соответствие слайдов","Відповідність слайдів"),
                    Tag="SlideMapping",Foreground=owner.fg,Margin=new Thickness(3,4,3,6),Content=new ScrollViewer{
                        MaxHeight=108,Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}});
            }
            if(pair.Changes.Count==0)
            {
                var ok=Heading(T("Текст слайдов совпадает","Текст слайдів збігається"));ok.Foreground=owner.accent;
                details.Children.Add(ok);return;
            }
            var items=new StackPanel();details.Children.Add(Scroll(items));
            var boxes=new List<CheckBox>();var selected=new HashSet<int>();
            var apply=ActionButton(T("Исправить отмеченные","Виправити позначені"),()=>ConfirmRepair(r,pair,selected.ToArray()),"RepairChanges",true);
            apply.IsEnabled=false;
            for(int i=0;i<pair.Changes.Count;i++)
            {
                var change=pair.Changes[i];int index=i;
                var gap=map.Gaps[i];var end=map.Ends[i];
                string verb=gap.Expected==0?T("Убрать лишний текст","Прибрати зайвий текст"):
                    gap.Actual==0?T("Восстановить пропуск","Відновити пропуск"):T("Исправить текст","Виправити текст");
                var box=new CheckBox{Content=verb,Foreground=owner.fg,Margin=new Thickness(5,12,5,4),IsEnabled=pair.Editable,Tag="Change:"+i};
                void Update(){apply.IsEnabled=selected.Count>0;apply.Content=T("Исправить отмеченные","Виправити позначені")+"  ·  "+selected.Count;}
                box.Checked+=(_,_)=>{selected.Add(index);Update();};box.Unchecked+=(_,_)=>{selected.Remove(index);Update();};
                boxes.Add(box);items.Children.Add(box);
                items.Children.Add(Columns(Cell(change.LocalNumber,end.First,map.Primary,gap.A,gap.B,owner.accent),
                    Cell(change.RemoteNumber,end.Last,map.Local,gap.C,gap.D,Brushes.SandyBrown)));
            }
            if(pair.Editable)
            {
                var actions=new WrapPanel();actions.Children.Add(ActionButton(T("Все","Усі"),()=>boxes.ForEach(b=>b.IsChecked=true),"MarkChanges"));
                actions.Children.Add(ActionButton(T("Снять отметки","Зняти позначки"),()=>boxes.ForEach(b=>b.IsChecked=false)));
                actions.Children.Add(apply);footer.Children.Add(actions);
            }
            else footer.Children.Add(Label(T("Для исправления сохраните местную презентацию как PPTX и выберите её заново.","Для виправлення збережіть місцеву презентацію як PPTX і виберіть її знову.")));
        }
        static ScrollViewer Scroll(UIElement view)=>new(){VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Content=view};
        static Grid Columns(UIElement a,UIElement b)
        {
            var grid=new Grid();grid.ColumnDefinitions.Add(new());grid.ColumnDefinitions.Add(new());
            Grid.SetColumn(b,1);grid.Children.Add(a);grid.Children.Add(b);return grid;
        }
        Border Cell(int? number,int end,LyricAlignment.Word[] text,int from,int to,Brush color)
        {
            var panel=new StackPanel{Margin=new Thickness(10)};
            string caption=number==null?T("Нет фрагмента","Немає фрагмента"):
                number==end?T("Слайд ","Слайд ")+number:T("Слайды ","Слайди ")+number+"–"+end;
            panel.Children.Add(Label(caption,true));
            if(number!=null)
            {
                int left=from,right=to;
                while(left>0&&left>from-10&&text[left-1].Slide+1==number)left--;
                while(right<text.Length&&right<to+10&&text[right].Slide+1==end)right++;
                var body=Label("");body.FontSize=owner.FontSize+1;
                if(left<from)body.Inlines.Add(new Run(LyricAlignment.Join(text[left..from])+" "));
                body.Inlines.Add(new Run(from==to?"[…]":LyricAlignment.Join(text[from..to])){Foreground=color,FontWeight=FontWeights.SemiBold});
                if(right>to)body.Inlines.Add(new Run(" "+LyricAlignment.Join(text[to..right])));
                panel.Children.Add(body);
            }
            return new Border{Child=panel,Background=owner.surface,CornerRadius=new CornerRadius(8),Margin=new Thickness(3)};
        }
    }
}
