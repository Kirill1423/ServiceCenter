// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using ServiceCenter.Assistant;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    void BotPeople(StackPanel panel,JarvisBotAccess config,JarvisBotSession? session,Action<string> redraw)
    {
        void Save(Func<bool> change)
        {
            try
            {
                redraw(change()?T("Сохранено","Збережено"):T("Проверьте срок заявки. Нужен хотя бы один администратор.","Перевірте термін заявки. Потрібен хоча б один адміністратор."));
            }
            catch(Exception e){redraw(BotError(e));}
        }
        string Role(bool admin)=>admin?T("Администратор","Адміністратор"):T("Оператор","Оператор");
        var shared=new StackPanel();
        shared.Children.Add(Text(T("Выберите события для всех операторов. Личные подписки доступны в чате по /notifications. Все сообщения без звука.",
            "Виберіть події для всіх операторів. Особисті підписки доступні в чаті за /notifications. Усі повідомлення без звуку."),true));
        var choices=new Dictionary<BotAlerts,CheckBox>();
        foreach(var (kind,ru,ua) in BotAlertRules.Categories)
        {
            if((kind&BotAlerts.Shared)==0)continue;
            var option=new CheckBox{Content=T(ru,ua),IsChecked=config.SharedAlerts.HasFlag(kind),Margin=new Thickness(4)};
            choices.Add(kind,option);shared.Children.Add(option);
        }
        var apply=Button(T("Сохранить уведомления","Зберегти сповіщення"),()=>Save(()=>{
            BotAlerts enabled=0;
            foreach(var (kind,option) in choices)if(option.IsChecked==true)enabled|=kind;
            return config.SaveAlerts(BotFile,0,enabled);
        }));
        apply.Tag="SaveSharedAlerts";shared.Children.Add(apply);
        panel.Children.Add(new Expander{Header=T("Общие уведомления","Спільні сповіщення"),Content=shared});
        if(session!=null)
        {
            if(config.People.Length==0)
                panel.Children.Add(Text(T("Сверьте ID в сообщении бота. Первого администратора назначьте на этом ПК.",
                    "Звірте ID в повідомленні бота. Першого адміністратора призначте на цьому ПК.")));
            foreach(var request in session.Requests)
            {
                var p=request.Person;
                panel.Children.Add(Text(T("Заявка","Заявка")+" · "+p.Name+" · ID "+p.Id));
                var picture=new Image{Width=64,Height=64,HorizontalAlignment=HorizontalAlignment.Left,Visibility=Visibility.Collapsed};
                var warning=Text("",true);warning.Visibility=Visibility.Collapsed;
                var row=new WrapPanel();
                row.Children.Add(Button(T("Фото","Фото"),async()=>{
                    try
                    {
                        var api=BotConnection(config.Token);
                        var photo=await api.Photo(p.Id,assistantLife.Token);
                        if(photo==null)throw new InvalidDataException();
                        var bytes=await api.Preview(photo,assistantLife.Token);
                        if(phoneBot!=session||!session.Requests.Contains(request))return;
                        using var data=new MemoryStream(bytes);
                        var bitmap=new BitmapImage();bitmap.BeginInit();bitmap.CacheOption=BitmapCacheOption.OnLoad;
                        bitmap.DecodePixelWidth=96;bitmap.StreamSource=data;bitmap.EndInit();
                        picture.Source=bitmap;picture.Visibility=Visibility.Visible;warning.Visibility=Visibility.Collapsed;
                    }
                    catch{warning.Text=T("Фото недоступно","Фото недоступне");warning.Visibility=Visibility.Visible;}
                }));
                bool first=config.People.Length==0;
                var allow=Button(first?T("Назначить администратором","Призначити адміністратором"):T("Принять оператором","Прийняти оператором"),()=>{
                    if(first&&!AppDialogs.Confirm(this,T("Дать права администратора?","Надати права адміністратора?"),
                        p.Name+"\nTelegram ID "+p.Id,()=>{},state.Language=="uk"))return;
                    Save(()=>session.Decide(request,true,0,first));
                });
                allow.Tag="BotApprove:"+p.Id;row.Children.Add(allow);
                row.Children.Add(Button(T("Отклонить","Відхилити"),()=>Save(()=>session.Decide(request,false,0))));
                panel.Children.Add(picture);panel.Children.Add(warning);panel.Children.Add(row);
            }
        }
        foreach(var person in config.People.OrderByDescending(x=>x.Admin))
        {
            var body=new StackPanel();
            body.Children.Add(Text("Telegram ID "+person.Id,true));
            var admin=new CheckBox{Content=Role(true),Margin=new Thickness(4),IsChecked=person.Admin};
            body.Children.Add(admin);
            var options=new WrapPanel{IsEnabled=!person.Admin};
            admin.Click+=(_,_)=>options.IsEnabled=admin.IsChecked!=true;
            var grants=new Dictionary<BotRights,CheckBox>();
            void Grant(BotRights key,string name)
            {
                var check=new CheckBox{Content=name,Tag="Grant:"+key,IsChecked=person.Effective.HasFlag(key),Margin=new Thickness(4,4,14,4)};
                grants[key]=check;options.Children.Add(check);
            }
            Grant(BotRights.Chat,T("Диалог","Діалог"));Grant(BotRights.Status,T("Состояние ПК","Стан ПК"));
            Grant(BotRights.Send,T("Переписка и общие поручения","Листування та спільні доручення"));
            Grant(BotRights.Projector,T("Показ слайдов","Показ слайдів"));
            Grant(BotRights.Queue,T("Просмотр очереди","Перегляд черги"));
            Grant(BotRights.Verse,T("Вывод стихов","Показ віршів"));
            Grant(BotRights.Shot,T("Снимки слайдов","Знімки слайдів"));
            Grant(BotRights.Search,T("Поиск стихов и песен","Пошук віршів і пісень"));
            Grant(BotRights.Media,T("Музыка","Музика"));
            Grant(BotRights.Video,T("Видео","Відео"));
            Grant(BotRights.Voice,T("Голосовые сообщения","Голосові повідомлення"));
            Grant(BotRights.Import,T("Приём файлов на ПК","Приймання файлів на ПК"));
            Grant(BotRights.Files,T("Отправка файлов","Надсилання файлів"));
            Grant(BotRights.Edit,T("Правка слайдов","Редагування слайдів"));
            body.Children.Add(options);
            body.Children.Add(Text(T("Для поручений и голосовых нужен диалог. Для вывода стиха и видео нужен показ слайдов. Для импорта нужны права на показ или музыку. Администратору доступны все функции.",
                "Для доручень і голосових потрібен діалог. Для показу вірша та відео потрібен показ слайдів. Для імпорту потрібні права на показ або музику. Адміністратору доступні всі функції."),true));
            var actions=new WrapPanel();
            void Change(BotPerson? next)
            {
                if(next==null||next.Admin!=person.Admin)
                {
                    if(!AppDialogs.Confirm(this,T("Изменить доступ?","Змінити доступ?"),
                        person.Name+" · ID "+person.Id+"\n"+(next==null?T("Удалить","Видалити"):Role(next.Admin)),()=>{},state.Language=="uk"))return;
                }
                Save(()=>{
                    if(config.User(person.Id)!=person||!config.Change(BotFile,0,person.Id,next,next==null?"remove":next.Admin?"admin":"rights"))return false;
                    session?.Forget(person.Id);return true;
                });
            }
            actions.Children.Add(Button(T("Сохранить права","Зберегти права"),()=>{
                var rights=person.Effective;
                foreach(var (flag,check) in grants)rights=check.IsChecked==true?rights|flag:rights&~flag;
                Change(person with{Admin=admin.IsChecked==true,Rights=rights});
            }));
            actions.Children.Add(Button(T("Убрать доступ","Забрати доступ"),()=>Change(null)));
            body.Children.Add(actions);
            panel.Children.Add(new Expander{Header=Role(person.Admin)+" · "+person.Name,Content=body});
        }
        BotHistory(panel,config);
    }
}
