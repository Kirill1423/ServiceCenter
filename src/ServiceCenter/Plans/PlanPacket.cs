// SPDX-License-Identifier: GPL-3.0-only
using System.IO;

namespace ServiceCenter.Comparison;

// Only the order and explicitly selected content cross the wire. No source paths or playback state.
internal sealed record ItemLink(int Index,string Title);
internal sealed record StepPacket(string Title,string Note,ItemLink[] Items);
internal sealed record PlanPacket(Guid Id,string Name,StepPacket[] Steps,MaterialPacket[] Materials)
{
    internal void Validate()
    {
        static bool Valid(string? value,int limit)=>!string.IsNullOrWhiteSpace(value)&&value.Length<=limit&&!value.Contains('\0');
        static InvalidDataException Invalid()=>new("Недопустимый сценарий / Неприпустимий сценарій");
        if(Id==Guid.Empty||!Valid(Name,100)||Steps is not {Length:>0 and <=500}||Materials is not {Length:<=512})throw Invalid();
        HashSet<int> used=[];
        int count=0;
        foreach(var step in Steps)
        {
            if(step==null||!Valid(step.Title,512)||step.Note==null||step.Note.Length>4096||step.Note.Contains('\0')||
                step.Items==null||(count+=step.Items.Length)>2000)throw Invalid();
            foreach(var link in step.Items)
            {
                if(link==null||link.Index<0||link.Index>=Materials.Length||!Valid(link.Title,512))throw Invalid();
                used.Add(link.Index);
            }
        }
        if(used.Count!=Materials.Length)throw Invalid();
        foreach(var item in Materials)
        {
            if(item==null)throw Invalid();
            item.Validate();
        }
    }
    internal async Task<ServicePlan> Receive(Stream stream,string inbox,CancellationToken token)
    {
        Validate();
        var items=new List<MaterialItem>();
        foreach(var file in Materials)items.Add(await file.Receive(stream,inbox,token));
        return new ServicePlan{Name=Name,Steps=Steps.Select(s=>new ServiceStep{
            Title=s.Title,Note=s.Note,Items=s.Items.Select(link=>{
                var copy=ServicePlans.Copy(items[link.Index]);copy.Title=link.Title;return copy;
            }).ToList()
        }).ToList()};
    }
}

internal sealed record PlanDraft(string Name,StepPacket[] Steps,MaterialItem[] Items,int Skipped,int Paired)
{
    // Paired exports are saved with the very same relative name under the two sibling folders.
    internal static string OtherDesign(string path,string? exportRoot,bool primary)
    {
        if(!string.Equals(Path.GetExtension(path),".pptx",StringComparison.OrdinalIgnoreCase))return path;
        var dir=new FileInfo(path).Directory;
        string local=primary?"Зал":"Хромакей",remote=primary?"Хромакей":"Зал";
        for(;dir?.Parent!=null;dir=dir.Parent)
        {
            if(!string.Equals(dir.Name,local,StringComparison.OrdinalIgnoreCase))continue;
            if(!string.IsNullOrWhiteSpace(exportRoot)&&!MaterialFiles.Under(dir.FullName,exportRoot))continue;
            string other=Path.Combine(dir.Parent.FullName,remote,Path.GetRelativePath(dir.FullName,path));
            return File.Exists(other)?other:path;
        }
        return path;
    }
    internal static PlanDraft Prepare(ServicePlan plan,AppState state,bool notes,Func<MaterialItem,MaterialItem> prepare)
    {
        int skipped=0,paired=0;
        var items=new List<MaterialItem>();
        var steps=new List<StepPacket>();
        var paths=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        foreach(var step in plan.Steps)
        {
            var indexes=new List<ItemLink>();
            foreach(var source in step.Items)
            {
                if(!MaterialPacket.Allowed(source,state)||(!notes&&source.Kind==MaterialKind.Note)){skipped++;continue;}
                var item=prepare(source);
                if(item.Kind==MaterialKind.Presentation)
                {
                    var path=OtherDesign(item.Source,state.SongExportDirectory,state.ComparisonPrimary);
                    if(path!=item.Source){paired++;item.Source=path;}
                }
                if(item.Kind<MaterialKind.YouTube)
                {
                    if(!File.Exists(item.Source))throw new FileNotFoundException(item.Source);
                    if(paths.TryGetValue(item.Source,out int index)){indexes.Add(new(index,item.Title));continue;}
                    paths.Add(item.Source,items.Count);
                }
                indexes.Add(new(items.Count,item.Title));items.Add(item);
            }
            steps.Add(new(step.Title,notes?step.Note:"",indexes.ToArray()));
        }
        return new(plan.Name,steps.ToArray(),items.ToArray(),skipped,paired);
    }
}
