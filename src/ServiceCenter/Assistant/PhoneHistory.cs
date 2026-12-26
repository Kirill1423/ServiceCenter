// SPDX-License-Identifier: GPL-3.0-only
using System.Windows.Controls;
using ServiceCenter.Assistant;

namespace ServiceCenter.Assistant
{
    internal sealed partial class JarvisBotSession
    {
        // Only internal action codes. Never record arguments, messages, file names or callback payloads.
        void Audit(long actor,string code,string result,PhoneTarget? target=null)
        {
            if(file.Length==0||!Active)return;
            try{access.Record(file,new(DateTimeOffset.UtcNow,actor,code,0,result,target));}
            catch(Exception){state(T("Журнал Джарвиса не сохранён","Журнал Джарвіса не збережено"));}
        }
    }
}
namespace ServiceCenter
{
    public sealed partial class MainWindow
    {
        void BotHistory(StackPanel panel,JarvisBotAccess config)
        {
            string Label(string key)=>key switch{
                "admin"=>T("Назначение администратора","Призначення адміністратора"),
                "approve"=>T("Доступ разрешён","Доступ надано"),"deny"=>T("Заявка отклонена","Заявку відхилено"),
                "remove"=>T("Доступ отозван","Доступ відкликано"),"rights"=>T("Изменены права","Змінено права"),
                "personal"=>T("Личные заметки","Особисті нотатки"),"new"=>T("Новый разговор","Нова розмова"),
                "removed"=>T("удалено","видалено"),"chat" or "material.ask"=>T("Диалог","Діалог"),"alerts"=>T("Уведомления","Сповіщення"),
                "task"=>T("Поручение","Доручення"),"draft" or "material.draft"=>T("Черновик","Чернетка"),
                "detail"=>T("Просмотр поручения","Перегляд доручення"),
                "material.voice"=>T("Голосовое","Голосове"),"material.ocr"=>T("Текст на фото","Текст на фото"),
                "material.attach"=>T("Привязка трека","Прив’язка треку"),
                "material.music"=>T("Добавление в плейлист","Додавання до плейлиста"),
                "material.queue"=>T("Добавление в очередь","Додавання до черги"),
                "material.note" or "remember"=>T("Общая заметка","Спільна нотатка"),
                "material.search"=>T("Поиск песен","Пошук пісень"),
                "material.tgsearch" or "files.tg"=>T("Поиск в Telegram","Пошук у Telegram"),
                "material.save"=>T("Приём файла","Приймання файлу"),
                "material.apply" or "material.edit" or "edit"=>T("Правка слайда","Редагування слайда"),
                "files.pc"=>T("Передача в Unigram","Передача в Unigram"),
                "files.sent"=>T("Отправка файлов","Надсилання файлів"),
                "files.song"=>"/send","files.music"=>"/musicfile","files.all"=>"/send all",
                "Previous"=>"/prev","requested"=>T("запрос","запит"),"selected"=>T("выбрано","вибрано"),
                "denied"=>T("нет доступа","немає доступу"),"expired"=>T("просрочено","прострочено"),
                "invalid"=>T("ошибка ввода","помилка введення"),"failed"=>T("ошибка","помилка"),
                "saved"=>T("сохранено","збережено"),"finished"=>T("завершено","завершено"),
                "partial"=>T("отправлено частично","надіслано частково"),"sent"=>T("отправлено","надіслано"),
                "preview"=>T("предпросмотр","перегляд"),"stopped"=>T("остановлено","зупинено"),
                _=>"/"+key.ToLowerInvariant()};
            string Who(long id)=>id==0?T("Этот ПК","Цей ПК"):(config.User(id)?.Name??"")+" #"+id;
            string Line(BotEvent e)
            {
                var device=e.Device switch{PhoneTarget.Primary=>T("основной ПК","основний ПК"),
                    PhoneTarget.Secondary=>T("второй ПК","другий ПК"),PhoneTarget.Both=>T("оба ПК","обидва ПК"),_=>""};
                return $"{e.At.LocalDateTime:dd.MM HH:mm:ss}  {Who(e.Actor)} · {Label(e.Action)}"+
                    (e.Target!=0?" → "+Who(e.Target):"")+(device==""?"":" · "+device)+(e.Result==null?"":" · "+Label(e.Result));
            }
            var box=new StackPanel();
            var filter=new TextBox{Tag="BotHistoryFilter",ToolTip=T("Имя, ID, команда или результат","Ім’я, ID, команда або результат")};
            var rows=Text("",true);
            int page=0;
            var prev=Button("←",()=>{});var next=Button("→",()=>{});
            var count=Text("");
            void Draw()
            {
                var list=config.Recent().Reverse().Select(Line).Where(x=>x.Contains(filter.Text.Trim(),StringComparison.OrdinalIgnoreCase)).ToArray();
                int last=Math.Max(0,(list.Length-1)/30);
                page=Math.Clamp(page,0,last);prev.IsEnabled=page>0;next.IsEnabled=page<last;
                count.Text=$"{page+1} / {last+1} · {list.Length}";
                rows.Text=string.Join("\n\n",list.Skip(page*30).Take(30));
            }
            prev.Click+=(_,_)=>{page--;Draw();};next.Click+=(_,_)=>{page++;Draw();};
            filter.TextChanged+=(_,_)=>{page=0;Draw();};
            box.Children.Add(Text(T("Поиск по имени, ID, команде или результату","Пошук за ім’ям, ID, командою або результатом"),true));
            box.Children.Add(filter);
            box.Children.Add(new WrapPanel{Children={prev,count,next,Button(T("Обновить","Оновити"),Draw)}});
            box.Children.Add(new ScrollViewer{MaxHeight=300,Content=rows});
            var history=new Expander{Tag="BotHistory",Header=T("Журнал Джарвиса · 30 дней","Журнал Джарвіса · 30 днів"),Content=box};
            history.Expanded+=(_,_)=>Draw();panel.Children.Add(history);
        }
    }
}
