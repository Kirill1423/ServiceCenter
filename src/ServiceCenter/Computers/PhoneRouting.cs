// SPDX-License-Identifier: GPL-3.0-only
using System.Windows;
using System.Windows.Controls;
using ServiceCenter.Assistant;
using ServiceCenter.Computers;

namespace ServiceCenter.Computers
{
    internal sealed record PhoneOrder(Guid Ticket,long Stamp,PhoneAction Action,string Arg="");
    internal sealed record PhoneView(Guid Ticket,long Stamp,string Status,Guid Receipt,string Result,bool? Locked=null,bool? DisplayLost=null);
}

namespace ServiceCenter
{
    public sealed partial class MainWindow
    {
        Button? phoneGuard;
        Guid phoneTicket=Guid.NewGuid(),phoneReceipt;
        string phoneResult="";
        PhoneOrder? phoneOrder;
        PhoneView? peerPhone;
        TaskCompletionSource<string>? phoneWait;
        string NoPhone=>T("Нет связи или версия не поддерживает управление.","Немає зв’язку або версія не підтримує керування.");
        string GuardLabel=>state.PhoneLocked?T("Управление заблокировано","Керування заблоковано"):T("Управление разрешено","Керування дозволено");
        void RefreshGuard()
        {
            if(phoneGuard!=null)phoneGuard.Content=T("Джарвис · этот ПК · ","Джарвіс · цей ПК · ")+
                (state.PhoneLocked?T("Разрешить управление с телефона","Дозволити керування з телефона"):
                    T("Заблокировать управление с телефона","Заблокувати керування з телефона"));
        }
        void SetPhoneGuard(bool locked)
        {
            CancelPhoneWork();state.PhoneLocked=locked;phoneTicket=Guid.NewGuid();RefreshGuard();Persist();
            AddHistory("Telegram · "+GuardLabel);
        }
        string lastPhoneTitle="";
        string LivePhoneTitle()=>videoScreen==null&&output is {Connected:true,Live:true}&&lastPhoneTitle.Length is >0 and <=180
            &&lastPhoneTitle.IndexOfAny(['\\','/','\n','\r'])<0?" · "+lastPhoneTitle:"";
        string LocalPhone(PhoneAction action)
        {
            if(closingWindow||!ServiceRunning)return T("Служение не запущено","Служіння не розпочато");
            if(action==PhoneAction.Status)return state.ComputerName+" · "+GuardLabel+"\n"+OutputLabel()+LivePhoneTitle()+"\n"+
                T("В очереди","У черзі")+" · "+state.SongQueue.Count;
            if(action is PhoneAction.Lock or PhoneAction.Unlock)
            {
                SetPhoneGuard(action==PhoneAction.Lock);return GuardLabel;
            }
            if(state.PhoneLocked)return GuardLabel;
            if(action==PhoneAction.Hide)
            {
                if(videoScreen!=null)HideVideo();
                output?.Clear();return OutputLabel();
            }
            if(videoScreen!=null||presenterDocument==null||center.Content is not FrameworkElement {Tag:"PresenterSlides"})
                return T("Откройте презентацию в докладчике.","Відкрийте презентацію в доповідачі.");
            if(outputDeviceLost||!OutputDisplays().Any(m=>m.Device==state.OutputDevice&&!m.Primary))
                return T("Экран недоступен","Екран недоступний");
            if(action==PhoneAction.Show)SendToOutput();
            else if(action is PhoneAction.Next or PhoneAction.Previous)
            {
                int step=action==PhoneAction.Next?1:-1;
                if(state.BiblePreviewActive?!CanStepBible(step):previewSlide+step<0||previewSlide+step>=presenterDocument.Slides.Count)
                    return T("Больше слайдов нет.","Більше слайдів немає.");
                StepPreview(step,true);
            }
            return OutputLabel();
        }
        string TryPhone(PhoneAction action)
        {
            try{return LocalPhone(action);}
            catch(Exception){return T("Ошибка управления на ПК.","Помилка керування на ПК.");}
        }
        PhoneView PhoneSnapshot()=>new(phoneTicket,Environment.TickCount64,TryPhone(PhoneAction.Status),phoneReceipt,phoneResult,ServiceRunning?state.PhoneLocked:null,ServiceRunning&&state.OutputDevice!=""?outputDeviceLost:null);
        void ClearPhoneLink()
        {
            CancelPhoneWork();phoneTicket=Guid.NewGuid();phoneReceipt=Guid.Empty;phoneResult="";
            peerPhone=null;phoneOrder=null;phoneWait?.TrySetResult(NoPhone);
        }
        void ReceivePhone(ComputerFrame frame)
        {
            if(computerPair is not {Saved:true} pair)return;
            if(pair.Primary)
            {
                peerPhone=frame.Phone;
                if(phoneOrder!=null&&peerPhone?.Receipt==phoneOrder.Ticket)phoneWait?.TrySetResult(peerPhone.Result);
                return;
            }
            // Echo the secondary's monotonic clock. Consume the ticket before touching the UI.
            if(frame.PhoneCommand is not {} cmd){phoneResult="";phoneReceipt=Guid.Empty;return;}
            if(cmd.Ticket!=phoneTicket)return;
            phoneTicket=Guid.NewGuid();
            _=FinishPhone(cmd);
        }
        async Task FinishPhone(PhoneOrder cmd)
        {
            var epoch=phoneEpoch;
            var result=Environment.TickCount64-cmd.Stamp is >=0 and <=3500?await PhoneWork(cmd.Action,cmd.Arg,CancellationToken.None):
                T("Команда устарела","Команда застаріла");
            if(epoch!=phoneEpoch&&cmd.Action is not (PhoneAction.Lock or PhoneAction.Unlock))return;
            phoneReceipt=cmd.Ticket;phoneResult=result;
        }
        async Task<string> RemotePhone(PhoneAction action,string arg,CancellationToken token)
        {
            if(!computerOnline||computerPair is not {Primary:true,Saved:true}||peerPhone is not {} view||
                Environment.TickCount64-lastFrame>2200)return NoPhone;
            if(action==PhoneAction.Status)return view.Status;
            if(phoneOrder!=null)return T("ПК занят","ПК зайнятий");
            phoneOrder=new(view.Ticket,view.Stamp,action,arg);
            phoneWait=new(TaskCreationOptions.RunContinuationsAsynchronously);
            try{return await phoneWait.Task.WaitAsync(TimeSpan.FromSeconds(action is PhoneAction.Open or PhoneAction.MatchedOpen or PhoneAction.OpenNamed or PhoneAction.SelectionOpen?22:7),token);}
            catch(TimeoutException){return T("Нет подтверждения. Проверьте /status.","Немає підтвердження. Перевірте /status.");}
            finally{phoneOrder=null;phoneWait=null;}
        }
        async Task<string> RoutePhone(PhoneTarget target,PhoneAction action,string arg,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if(!ServiceRunning||!state.ComparisonPrimary||closingWindow)return NoPhone;
            if(action is PhoneAction.SelectionList or PhoneAction.SelectionOpen)
                return target==PhoneTarget.Secondary?await RemotePhone(action,arg,token):
                    target==PhoneTarget.Primary?await PhoneWork(action,arg,token):NoPhone;
            if(target==PhoneTarget.Both&&action==PhoneAction.OpenNamed)
            {
                var songs=SongCommands.Matches(state.SongQueue,Telegram.PresentationFiles.Key(arg+".pptx"));
                if(songs.Length!=1)return T("Уточните песню из /queue.","Уточніть пісню з /queue.");
                arg=(songs[0]+1).ToString();action=PhoneAction.Open;
            }
            if(target==PhoneTarget.Both&&action==PhoneAction.Open)return await OpenPair(arg,token);
            if(target==PhoneTarget.Both&&action==PhoneAction.Slide)
                return T("Разбивка может отличаться. Выберите один ПК или укажите куплет.","Поділ може відрізнятися. Виберіть один ПК або вкажіть куплет.");
            var lines=new List<string>();
            var remote=target==PhoneTarget.Primary?null:RemotePhone(action,arg,token);
            if(target!=PhoneTarget.Secondary)lines.Add(T("Основной ПК · ","Основний ПК · ")+await PhoneWork(action,arg,token));
            if(remote!=null)lines.Add(T("Второй ПК · ","Другий ПК · ")+await remote);
            return string.Join("\n\n",lines);
        }
    }
}
