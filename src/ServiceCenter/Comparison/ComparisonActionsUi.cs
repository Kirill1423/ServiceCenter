// SPDX-License-Identifier: GPL-3.0-only
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using ServiceCenter.Comparison;
using ServiceCenter.Telegram;

namespace ServiceCenter;
public sealed partial class MainWindow
{
    sealed partial class ComparisonPane
    {
        sealed record Choice(string Path,bool Queued,string Label)
        {
            public override string ToString()=>Label;
        }
        void Choose(Result row)
        {
            var form=new DockPanel{Margin=new Thickness(18)};
            var header=new StackPanel();
            header.Children.Add(Heading(row.Primary.Name));
            if(row.Primary.Slides.FirstOrDefault(s=>s.Length>0) is string first)
                header.Children.Add(Label(first[..Math.Min(190,first.Length)],true));
            var search=new TextBox{Margin=new Thickness(3,5,3,10),Tag="PairSearch"};
            header.Children.Add(Label(T("Поиск в очереди и библиотеке","Пошук у черзі й бібліотеці")));header.Children.Add(search);
            Docked(form,header,Dock.Top);
            var controls=new WrapPanel();
            Docked(form,controls,Dock.Bottom);
            var list=new ListBox{Tag="PairChoices"};form.Children.Add(list);
            var dialog=AppDialogs.Create(Window,T("Выбрать местную презентацию","Вибрати місцеву презентацію"),form,730,570);
            var titles=queue.Where(SongComparison.Supported).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var all=queue.Concat(library.Where(s=>!s.Missing&&!s.Deleted).Select(s=>s.Path)).Where(SongComparison.Supported)
                .Distinct(StringComparer.OrdinalIgnoreCase).Select(path=>new Choice(path,titles.Contains(path),
                    (titles.Contains(path)?T("Очередь","Черга"):T("Библиотека","Бібліотека"))+"   ·   "+Path.GetFileName(path)+"   ·   "+Path.GetDirectoryName(path))).ToArray();
            string key=PresentationFiles.Key(row.Primary.Name);
            var ordered=all.OrderByDescending(c=>PresentationFiles.Key(c.Path)==key).ThenByDescending(c=>c.Queued).ToList();
            void Refresh()
            {
                string query=TelegramSongs.Normalize(search.Text);
                list.ItemsSource=ordered.Where(c=>query.Length==0||TelegramSongs.Normalize(Path.GetFileNameWithoutExtension(c.Path)).Contains(query)).ToList();
            }
            search.TextChanged+=(_,_)=>Refresh();Refresh();
            string? result=null;
            void Select()
            {
                if(list.SelectedItem is Choice chosen){result=chosen.Path;dialog.DialogResult=true;}
            }
            list.MouseDoubleClick+=(_,_)=>Select();
            controls.Children.Add(ActionButton(T("Файл с диска…","Файл з диска…"),()=>
            {
                var picker=new OpenFileDialog{Filter="PowerPoint|*.pptx;*.ppt",Multiselect=false};
                if(picker.ShowDialog(dialog)==true){result=picker.FileName;dialog.DialogResult=true;}
            }));
            controls.Children.Add(ActionButton(T("Отмена","Скасувати"),dialog.Close));
            controls.Children.Add(ActionButton(T("Выбрать","Вибрати"),Select,"AcceptPair",true));
            if(dialog.ShowDialog()!=true||result==null)return;
            row.Path=result;row.Manual=true;row.Pair=null;SetStatus(row);ShowResult();
            Run(token=>RefreshResult(row,token));
        }
        void ConfirmRepair(Result row,SongPair pair,int[] selected)
        {
            if(selected.Length==0||pair!=row.Pair)return;
            string path=pair.Secondary.Path;
            string description=T("Изменится только файл на этом компьютере","Зміниться лише файл на цьому комп’ютері")+
                "\n"+path+"\n\n"+T("Выбрано фрагментов — ","Вибрано фрагментів — ")+selected.Length+
                "\n"+T("Программа сохранит резервную копию. При добавлении или удалении текста число слайдов может измениться. Проверьте результат перед показом.",
                    "Програма збереже резервну копію. Після додавання або видалення тексту кількість слайдів може змінитися. Перевірте результат перед показом.");
            if(!AppDialogs.Confirm(Window,T("Исправить презентацию?","Виправити презентацію?"),description,()=>{},owner.state.Language=="uk"))return;
            Run(async token=>
            {
                note.Text=T("Проверяю обе версии…","Перевіряю обидві версії…");
                var fresh=await ComparisonLink.Fetch(activeCode,token,row.Index,selectionId:pair.Primary.SelectionId);
                if(!fresh[0].Same(pair.Primary))throw new IOException(T("Основная версия изменилась. Сравните ещё раз.","Основна версія змінилася. Порівняйте ще раз."));
                var receipt=await Task.Run(()=>SlideRepair.Apply(pair,selected,Backups,token),token);
                undo[path]=receipt;
                await AfterWrite(path,token);
            });
        }
        void Restore(Result row,RepairReceipt receipt)
        {
            if(row.Path!=receipt.Path||!AppDialogs.Confirm(Window,T("Восстановить исходную версию?","Відновити початкову версію?"),
                receipt.Path,()=>{},owner.state.Language=="uk"))return;
            Run(async token=>
            {
                await Task.Run(()=>SlideRepair.Restore(receipt),token);
                undo.Remove(receipt.Path);await AfterWrite(receipt.Path,token);
            });
        }
        async Task AfterWrite(string path,CancellationToken token)
        {
            owner.SchedulePreparation(path);
            foreach(var row in results.Where(r=>string.Equals(path,r.Path,StringComparison.OrdinalIgnoreCase)))
            {
                await Calculate(row,CancellationToken.None);SetStatus(row);
            }
            ShowResult();await SendCounts(token);
            owner.status.Text=string.Equals(path,owner.state.OpenSong,StringComparison.OrdinalIgnoreCase)?
                T("Файл обновлён. Откройте презентацию заново, чтобы обновить предпросмотр.","Файл оновлено. Відкрийте презентацію знову, щоб оновити попередній перегляд."):
                T("Файл обновлён · ","Файл оновлено · ")+Path.GetFileName(path);
        }
        void OpenBackup(RepairReceipt receipt)
        {
            try
            {
                using var started=Process.Start(new ProcessStartInfo(Path.GetDirectoryName(receipt.Backup)!){UseShellExecute=true});
            }
            catch{note.Text=receipt.Backup;}
        }
    }
}
