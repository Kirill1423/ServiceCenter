// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
namespace ServiceCenter;

internal static class ServicePlans
{
    internal static ServicePlan? Active(AppState state)=>state.Plans.Find(p=>!p.Template&&p.Id==state.ActivePlan);
    internal static ServiceStep? Current(ServicePlan plan)=>plan.Steps.Find(s=>s.Id==plan.Current);
    internal static ServicePlan[] Examples(bool uk)
    {
        ServicePlan Example(string name,params string[] steps)=>new(){Name=name,Template=true,
            Steps=steps.Select(title=>new ServiceStep{Title=title}).ToList()};
        return uk?[
            Example("Недільне служіння","Фонова музика","Вітальна заставка","Прославлення","Читання Писання","Молитва","Проповідь","Оголошення","Завершальна пісня"),
            Example("Причастя","Вітання","Пісня","Читання Писання","Молитва","Хліб і чаша","Подяка"),
            Example("Молодіжна зустріч","Вітання","Прославлення","Відео","Обговорення","Молитва","Оголошення")
        ]:[
            Example("Воскресное служение","Фоновая музыка","Приветственная заставка","Прославление","Чтение Писания","Молитва","Проповедь","Объявления","Заключительная песня"),
            Example("Причастие","Приветствие","Песня","Чтение Писания","Молитва","Хлеб и чаша","Благодарение"),
            Example("Молодёжная встреча","Приветствие","Прославление","Видео","Обсуждение","Молитва","Объявления")
        ];
    }
    internal static string Unique(AppState state,string name,bool template=false)
    {
        var names=state.Plans.Where(p=>p.Template==template).Select(p=>p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if(!names.Contains(name))return name;
        for(int i=2;;i++)
        {
            string suffix=" ("+i+")";
            string next=name[..Math.Min(name.Length,100-suffix.Length)]+suffix;
            if(!names.Contains(next))return next;
        }
    }
    // Each occurrence owns a snapshot. Local folders and playback bindings belong to the library.
    internal static MaterialItem Copy(MaterialItem item)=>new(){
        Kind=item.Kind,Title=item.Title,Body=item.Body,Source=item.Source,Translation=item.Translation,
        Places=[..item.Places],ReceivedVerses=item.ReceivedVerses?.ToArray()
    };
    internal static MaterialItem FileItem(string path)=>new(){Kind=MaterialFiles.Classify(path),
        Title=Path.GetFileNameWithoutExtension(path),Source=path};
    internal static ServicePlan Create(AppState state,string name,ServicePlan? source=null,bool template=false)
    {
        var plan=new ServicePlan{Name=Unique(state,name.Trim(),template),Template=template};
        if(source!=null)foreach(var step in source.Steps)
            plan.Steps.Add(new(){Title=step.Title,Note=step.Note,Items=step.Items.Select(Copy).ToList()});
        state.Plans.Add(plan);
        if(!template)state.ActivePlan=plan.Id;
        return plan;
    }
    internal static void Reset(ServicePlan plan)
    {
        plan.Current=null;
        foreach(var step in plan.Steps){step.Done=false;step.Position=0;}
    }
    internal static ServiceStep? Adjacent(ServicePlan plan,int delta)
    {
        int index=plan.Steps.FindIndex(s=>s.Id==plan.Current);
        return plan.Steps.ElementAtOrDefault(index+delta);
    }
    internal static void Move<T>(List<T> list,T from,int to)
    {
        int index=list.IndexOf(from);
        if(index<0||to<0||to>=list.Count||to==index)return;
        list.RemoveAt(index);list.Insert(to,from);
    }
    internal static void MoveItem(ServiceStep step,MaterialItem item,int to)
    {
        var selected=step.Items.ElementAtOrDefault(step.Position);
        Move(step.Items,item,to);
        step.Position=selected==null?0:step.Items.IndexOf(selected);
    }
    internal static void RemoveItem(ServiceStep step,MaterialItem item)
    {
        int i=step.Items.IndexOf(item);
        if(i<0)return;
        step.Items.RemoveAt(i);
        if(i<step.Position||step.Position==step.Items.Count)step.Position=Math.Max(0,step.Position-1);
    }
    internal static ServiceStep Append(ServicePlan plan,MaterialItem source)
    {
        var step=new ServiceStep{Title=source.Title,Items=[Copy(source)]};
        plan.Steps.Add(step);return step;
    }
}
