// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using ServiceCenter.Assistant;
using ServiceCenter.Components;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    static string ComponentSize(long bytes)=>bytes>=1_000_000_000?$"{bytes/1e9:0.##} ГБ":$"{bytes/1e6:0.#} МБ";
    void ComponentSettings(StackPanel form)
    {
        if(computerPair is {Primary:true,Saved:true} paired)PeerCatalog(form,paired.Peer);
        var heading=new DockPanel();
        var scan=Button(T("Проверить","Перевірити"),Refresh);
        scan.Tag="ScanComponents";DockPanel.SetDock(scan,Dock.Right);heading.Children.Add(scan);
        var identity=Text(state.ComputerName+"   ·   "+ComputerSetup.From(state).RoleTitle);
        identity.VerticalAlignment=VerticalAlignment.Center;identity.FontWeight=FontWeights.SemiBold;
        heading.Children.Add(identity);form.Children.Add(heading);
        if(state.ComparisonPrimary&&!state.Standalone)
            form.Children.Add(Text(T("Если модели работают на втором ПК, здесь ничего загружать не нужно.",
                "Якщо моделі працюють на другому ПК, тут нічого завантажувати не потрібно."),true));
        var path=new DockPanel();
        var folder=Button(T("Выбрать папку","Вибрати папку"),ChooseFolder);
        folder.Tag="ComponentFolder";DockPanel.SetDock(folder,Dock.Right);path.Children.Add(folder);
        var location=Text("",true);location.VerticalAlignment=VerticalAlignment.Center;
        path.Children.Add(location);form.Children.Add(path);
        var progress=new ProgressBar{Minimum=0,Maximum=100,Height=5,Margin=new Thickness(3,6,3,3),Foreground=accent};
        form.Children.Add(progress);
        var feedback=new DockPanel();
        var cancel=Button(T("Отменить","Скасувати"),()=>componentJob?.Cancel());cancel.Tag="CancelComponent";
        DockPanel.SetDock(cancel,Dock.Right);feedback.Children.Add(cancel);
        var message=Text("");message.Tag="ComponentStatus";feedback.Children.Add(message);form.Children.Add(feedback);
        var rows=new StackPanel();form.Children.Add(rows);
        var mutedLine=new SolidColorBrush(Color.FromRgb(48,65,83));
        long ram=GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        bool smallMachine=ram<11_000_000_000||Environment.ProcessorCount<6;

        void Refresh()=>RunComponent(T("Проверка на этом ПК","Перевірка на цьому ПК"),async ct=>inventory=await ComponentEngine.Detect(ct),true);
        void ChooseFolder()
        {
            if(componentJob!=null)return;
            var dlg=new OpenFolderDialog{Title=T("Папка для дополнительных компонентов","Папка для додаткових компонентів")};
            if(dlg.ShowDialog(this)!=true)return;
            try
            {
                var target=new DriveInfo(Path.GetPathRoot(dlg.FolderName)!);
                if(target.DriveType!=DriveType.Fixed)throw new IOException();
                var prev=state.ComponentParent;
                state.ComponentParent=dlg.FolderName;
                if(!TryPersist())state.ComponentParent=prev;
                Refresh();
            }
            catch(Exception){componentNote=T("Выберите папку на локальном диске.","Виберіть папку на локальному диску.");renderTransfer?.Invoke();}
        }
        void ShowProgress()
        {
            bool busy=componentJob!=null;
            progress.Visibility=busy?Visibility.Visible:Visibility.Collapsed;
            cancel.Visibility=progress.Visibility;
            feedback.Visibility=busy||componentNote.Length>0?Visibility.Visible:Visibility.Collapsed;
            string label=busy?componentOperation:componentNote;
            progress.IsIndeterminate=componentProgress==null;
            if(componentProgress is {} part&&part.Total>0)
            {
                progress.Value=100d*part.Done/part.Total;
                label+=$"   ·   {progress.Value:0}%   ·   {ComponentSize(part.Done)} / {ComponentSize(part.Total)}";
                if(part.Done>=part.Total)label+=T("   ·   проверка и установка","   ·   перевірка та встановлення");
                else if(part.Speed>0)label+=$"   ·   {ComponentSize((long)part.Speed)}/с   ·   ≈ {part.Remaining:hh\\:mm\\:ss}";
            }
            message.Text=label;
        }
        void Heading(string title)
        {
            rows.Children.Add(new TextBlock{Text=title,Style=(Style)FindResource("SectionHeading"),Margin=new Thickness(3,15,3,6)});
        }
        void Row(string title,string subtitle,string id,bool active,params Button[] buttons)
        {
            var body=new Grid{Margin=new Thickness(3,7,3,7),Tag="Package:"+id};
            body.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            body.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            var caption=Text(title);caption.FontWeight=FontWeights.SemiBold;caption.Margin=new Thickness(0,0,4,2);
            var detail=Text(subtitle,true);detail.Margin=new Thickness(0,0,6,0);if(active)detail.Foreground=accent;
            var summary=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Children={caption,detail}};
            var actions=new WrapPanel{VerticalAlignment=VerticalAlignment.Center,MaxWidth=310};
            foreach(var button in buttons)actions.Children.Add(button);
            Grid.SetColumn(actions,1);
            body.Children.Add(summary);body.Children.Add(actions);
            rows.Children.Add(new Border{BorderThickness=new Thickness(0,1,0,0),BorderBrush=mutedLine,Child=body});
        }
        Button ActionButton(string title,string tag,Action action,bool highlight=false)
        {
            var button=Button(title,action);button.Tag=tag;
            if(highlight)button.Style=(Style)FindResource("AccentButton");
            return button;
        }
        Button Remove(string title,string id,Func<CancellationToken,Task> remove,bool external=false)=>ActionButton(
            T("Удалить","Видалити"),"Remove:"+id,()=>{
                if(!AppDialogs.Confirm(this,T("Удалить компонент?","Видалити компонент?"),
                    title+"\n\n"+(external?T("Модель исчезнет из Ollama для всех программ. ","Модель зникне з Ollama для всіх програм. "):"")+
                    T("История и память Джарвиса сохранятся.","Історія та пам’ять Джарвіса збережуться."),()=>{},state.Language=="uk"))return;
                RunComponent(title,remove);
            });
        void Package(ComponentPackage p,string name,string info,bool recommended=false)
        {
            var files=Packages;
            var version=files.Version(p);
            var engine=p==ComponentPackage.Engine;
            bool external=engine&&version==null&&(inventory.Online||File.Exists(ExistingEngine));
            bool installed=external||version!=null;
            bool locked=engine?Running(localEngineProcess)||assistantRelay!=null||loadingModel:Running(recognizerProcess)||changingSpeech||managedSpeech;
            long pending=files.Pending(p);
            var actions=new List<Button>();
            string subtitle;
            if(external)subtitle=inventory.Online?"Ollama "+inventory.Version+T(" · уже работает"," · уже працює"):T("Уже установлена","Уже встановлено");
            else if(version!=null)
                subtitle=(p.Archive?"v"+version+" · ":"")+ComponentSize(files.Size(p))+T(" на диске"," на диску");
            else subtitle=ComponentSize(p.Length)+(pending>0?T(" · загружено "," · завантажено ")+ComponentSize(pending):"");
            if(info!="")subtitle+="   ·   "+info;
            if(!installed||!external&&version!=p.Version&&!locked)
            {
                string label=pending>0?T("Продолжить","Продовжити"):installed?T("Обновить","Оновити"):T("Установить","Установити");
                actions.Add(ActionButton(label,"Install:"+p.Id,()=>InstallComponent(p,name),recommended));
            }
            if(engine&&installed)
            {
                if(!inventory.Online)actions.Add(ActionButton(T("Запустить","Запустити"),"StartEngine",()=>RunComponent("Ollama",LaunchEngine),true));
                if(Running(localEngineProcess)&&assistantRelay==null)
                    actions.Add(ActionButton(T("Остановить","Зупинити"),"StopEngine",()=>RunComponent("Ollama",async ct=>{
                        if(Running(localEngineProcess)){localEngineProcess!.Kill(true);await localEngineProcess.WaitForExitAsync(ct);}
                        inventory=await ComponentEngine.Detect(ct);
                    })));
            }
            else if(!engine&&installed&&!locked&&files.Version(ComponentPackage.Speech)!=null)
                actions.Add(ActionButton(T("Открыть","Відкрити"),"Open:"+p.Id,()=>RunComponent(name,ct=>LaunchSpeech(p==ComponentPackage.Speech?null:p,ct))));
            if(!external&&!locked&&(installed||pending>0))
                actions.Add(Remove(name,p.Id,ct=>Task.Run(()=>files.Remove(p),ct)));
            Row(name,subtitle,p.Id,installed,actions.ToArray());
        }
        void Model(string title,string id,long size,bool recommended)
        {
            var found=inventory.Models.TryGetValue(id,out var installed);
            string label=found?ComponentSize(installed)+T(" в Ollama"," в Ollama"):"≈ "+ComponentSize(size);
            if(recommended)label+=T("   ·   рекомендуется","   ·   рекомендовано");
            if(!inventory.Online)label+=T("   ·   сначала запустите Ollama","   ·   спершу запустіть Ollama");
            var actions=new List<Button>();
            if(inventory.Online&&assistantRelay==null)
            {
                actions.Add(ActionButton(found?T("Обновить","Оновити"):T("Установить","Установити"),"Pull:"+id,()=>PullComponent(id),!found&&recommended));
                if(found)actions.Add(Remove(title,id,async ct=>{
                    await ComponentEngine.Remove(id,ct);
                    inventory=await ComponentEngine.Detect(ct);
                },true));
            }
            Row(title,label,id,found,actions.ToArray());
        }
        void Render()
        {
            scan.IsEnabled=componentJob==null;rows.IsEnabled=scan.IsEnabled;
            rows.Children.Clear();
            try
            {
                var files=Packages;
                var drive=new DriveInfo(Path.GetPathRoot(files.Root)!);
                location.ToolTip=files.Root;
                location.Text=(string.IsNullOrWhiteSpace(state.ComponentParent)?T("Папка профиля","Папка профілю")+" ("+drive.Name.TrimEnd('\\')+")":files.Root)+
                    "   ·   "+T("свободно ","вільно ")+ComponentSize(drive.AvailableFreeSpace);
                folder.IsEnabled=scan.IsEnabled&&!Directory.Exists(Path.Combine(files.Root,"models"))&&
                    !ComponentPackage.All.Any(p=>files.Version(p)!=null||files.Pending(p)>0);
                folder.ToolTip=T("Папку можно выбрать до первой загрузки.","Папку можна вибрати до першого завантаження.");
                Heading(T("Джарвис","Джарвіс"));
                Package(ComponentPackage.Engine,"Ollama",T("движок Джарвиса","рушій Джарвіса"),true);
                Model("Qwen3.5 · 4B",LocalModel.Small,3_300_000_000,!smallMachine);
                Model("Qwen3.5 · 9B",LocalModel.Large,6_600_000_000,false);
                Model("Qwen3 · 1.7B",LocalModel.Legacy,1_400_000_000,smallMachine);
                if(assistantRelay!=null)rows.Children.Add(Text(T("Для изменения моделей сначала выключите доступ к ним со второго ПК.","Щоб змінити моделі, спершу вимкніть доступ до них з іншого ПК."),true));
                rows.Children.Add(Button(T("Выбрать рабочую модель Джарвиса","Вибрати робочу модель Джарвіса"),()=>SelectSettingsCategory("assistant")));
                Heading(T("Субтитры","Субтитри"));
                Package(ComponentPackage.Speech,T("Распознавание речи","Розпізнавання мовлення"),"Whisper Tiny · "+T("быстрая","швидка"),true);
                Package(ComponentPackage.Base,"Whisper Base",T("баланс скорости и точности","баланс швидкості й точності"));
                Package(ComponentPackage.Small,"Whisper Small",T("повышенная точность","підвищена точність"));
                rows.Children.Add(Text(smallMachine?T("Для этого ПК начните с Tiny.","Для цього ПК почніть з Tiny."):
                    T("Для этого ПК начните с Base. Tiny входит в модуль. Перед сменой модели закройте окно распознавания.",
                      "Для цього ПК почніть з Base. Tiny входить до модуля. Перед зміною моделі закрийте вікно розпізнавання."),true));
            }
            catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                componentNote=T("Проверьте доступ к папке компонентов.","Перевірте доступ до папки компонентів.");
                folder.IsEnabled=componentJob==null;
            }
            ShowProgress();
        }
        renderTransfer=ShowProgress;renderComponents=Render;
        Render();
        form.Loaded+=(_,_)=>{if(!closingWindow&&componentJob==null)Refresh();};
    }
}
