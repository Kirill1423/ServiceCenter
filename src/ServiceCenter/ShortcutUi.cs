using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    static (Key Key,ModifierKeys Modifiers) ParseBinding(string value)
    {
        if(Enum.TryParse<Key>(value.Trim(),true,out var simple)&&simple!=Key.None)return(simple,ModifierKeys.None);
        var gesture=(KeyGesture)new KeyGestureConverter().ConvertFromString(value.Trim())!;
        if(gesture.Key==Key.None)throw new ArgumentException("Укажите клавишу / Вкажіть клавішу");
        return(gesture.Key,gesture.Modifiers);
    }
    static bool MatchesBinding(string text,KeyEventArgs e)
    {
        try{var binding=ParseBinding(text);return (e.Key==Key.System?e.SystemKey:e.Key)==binding.Key&&Keyboard.Modifiers==binding.Modifiers;}catch{return false;}
    }
    static bool IsTextEditing(DependencyObject? source)
    {
        for(var node=source;node!=null;node=node is Visual?VisualTreeHelper.GetParent(node):LogicalTreeHelper.GetParent(node))
            if(node is TextBoxBase or PasswordBox or ComboBox)return true;
        return false;
    }
    Dictionary<string,string> CurrentBindings()=>new()
    {
        ["save"]=state.SaveKey,["settings"]=state.SettingsKey,["history"]=state.HistoryKey,["open"]=state.OpenKey,
        ["queueAdd"]=state.QueueAddKey,["queueUp"]=state.QueueUpKey,["queueDown"]=state.QueueDownKey,
        ["send"]=state.SendKey,["clear"]=state.ClearKey,["next"]=state.NextKey,["previous"]=state.PreviousKey,
        ["reference"]=state.BibleReferenceKey,["query"]=state.BibleQueryKey
    };
    void ValidateBindings(params (string Id,string Value)[] changes)
    {
        var bindings=CurrentBindings();foreach(var change in changes)bindings[change.Id]=change.Value.Trim();
        var used=new HashSet<(Key,ModifierKeys)>();
        foreach(var binding in bindings)
        {
            var key=ParseBinding(binding.Value);
            if(!used.Add(key))throw new ArgumentException(T("Горячие клавиши должны различаться","Гарячі клавіші мають відрізнятися"));
            if(binding.Key is "reference" or "query")
            {
                bool function=key.Key>=Key.F1&&key.Key<=Key.F24;
                if(key.Key==Key.F12||key.Modifiers.HasFlag(ModifierKeys.Windows)||(key.Key==Key.F4&&key.Modifiers.HasFlag(ModifierKeys.Alt))||(!function&&(key.Modifiers&(ModifierKeys.Control|ModifierKeys.Alt))==0))
                    throw new ArgumentException(T("Для поиска Библии выберите функциональную клавишу (кроме F12) или сочетание с Ctrl/Alt, свободное от системных команд.","Для пошуку Біблії оберіть функціональну клавішу (крім F12) або сполучення з Ctrl/Alt, вільне від системних команд."));
            }
        }
    }
    static string DisplayBinding(string value)
    {
        try
        {
            var key=ParseBinding(value);string prefix="";
            if(key.Modifiers.HasFlag(ModifierKeys.Control))prefix+="Ctrl+";
            if(key.Modifiers.HasFlag(ModifierKeys.Alt))prefix+="Alt+";
            if(key.Modifiers.HasFlag(ModifierKeys.Shift))prefix+="Shift+";
            if(key.Modifiers.HasFlag(ModifierKeys.Windows))prefix+="Win+";
            return prefix+(key.Key==Key.Escape?"Esc":key.Key.ToString());
        }catch{return value;}
    }
    void RefreshCommandLabels()
    {
        Resources["BibleSendCaption"]=T("На экран","На екран")+" · "+DisplayBinding(state.SendKey);
        Resources["BibleClearCaption"]=T("Скрыть","Приховати")+" · "+DisplayBinding(state.ClearKey);
        Resources["PresenterSendCaption"]=Resources["BibleSendCaption"];
        Resources["PresenterClearCaption"]=T("Вывод выключить","Вимкнути виведення")+" · "+DisplayBinding(state.ClearKey);
        Resources["BibleReferenceCaption"]=T("Ссылка на стих","Посилання на вірш")+" · "+DisplayBinding(state.BibleReferenceKey);
        Resources["BibleQueryCaption"]=T("Поиск по тексту","Пошук за текстом")+" · "+DisplayBinding(state.BibleQueryKey);
    }
    Button CommandButton(string resource,Action action){var button=Button("",action);button.SetResourceReference(ContentControl.ContentProperty,resource);return button;}
    TextBlock BibleSearchLabel(bool reference){var label=Text("",true);label.SetResourceReference(TextBlock.TextProperty,reference?"BibleReferenceCaption":"BibleQueryCaption");return label;}
}
