// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using ServiceCenter.Telegram.Unigram;

namespace ServiceCenter;


internal sealed record MaterialRow(MaterialItem Item,string Format,string Glyph,string Detail,bool Missing,bool InLibrary,PreparationBadge? Preparation)
{
    public string Display=>Item.Title;
    public bool Pinned=>Item.Pinned;
    public string Hint=>string.IsNullOrEmpty(Detail)?Format:Format+" · "+Detail;
}

internal static class MaterialCatalog
{
    public static IEnumerable<Category> Chain(AppState state,Guid? folder)
    {
        HashSet<Guid> seen=[];
        while(folder is Guid id && seen.Add(id)&&state.Categories.FirstOrDefault(c=>c.Id==id) is {} node)
        {
            yield return node;
            folder=node.Parent;
        }
    }
    public static bool Visible(AppState state,Category folder)=>!Chain(state,folder.Id).Any(c=>c.Deleted);
    public static string Breadcrumb(AppState state,Category folder)=>string.Join("  ›  ",Chain(state,folder.Id).Reverse().Select(c=>c.Name));
    public static MaterialItem? Find(AppState state,MaterialItem item)=>state.Materials.FirstOrDefault(m=>
        m.Id==item.Id||m.Kind==item.Kind&&(item.Kind switch{
            MaterialKind.YouTube=>item.Source==m.Source,
            MaterialKind.Scripture=>m.Translation==item.Translation&&m.Places.SequenceEqual(item.Places),
            MaterialKind.Announcement or MaterialKind.Note=>false,
            _=>string.Equals(m.Source,item.Source,StringComparison.OrdinalIgnoreCase)}));
    public static MaterialItem Keep(AppState state,MaterialItem item,Guid? folder)
    {
        var match=Find(state,item);
        if(match==null){match=item;state.Materials.Add(match);}
        if(folder is Guid id&&!match.Folders.Contains(id))match.Folders.Add(id);
        return match;
    }
    public static MaterialItem YouTube(string link,string title="")
    {
        var id=SelectedVideo.ParseLink(link)??throw new InvalidDataException("YouTube");
        return new(){Kind=MaterialKind.YouTube,Source="https://youtu.be/"+id,Title=string.IsNullOrWhiteSpace(title)?"YouTube · "+id:title.Trim()};
    }
    public static bool Matches(MaterialItem m,string query)=>query.Length==0||
        m.Title.Contains(query,StringComparison.CurrentCultureIgnoreCase)||m.Body.Contains(query,StringComparison.CurrentCultureIgnoreCase)||
        m.Kind==MaterialKind.YouTube&&m.Source.Contains(query,StringComparison.OrdinalIgnoreCase);

    // Rearrange visible positions only. Items hidden by a filter keep their slots.
    public static void Move(List<string> order,IReadOnlyList<MaterialRow> all,MaterialRow from,MaterialRow to)
    {
        if(from==to||from.Pinned!=to.Pinned)return;
        var keys=all.Select(r=>r.Item.Key).ToList();
        int start=keys.IndexOf(from.Item.Key),target=keys.IndexOf(to.Item.Key);
        if(start<0||target<0)return;
        keys.RemoveAt(start);keys.Insert(target,from.Item.Key);
        var visible=keys.ToHashSet(StringComparer.Ordinal);
        int next=0;
        for(int i=0;i<order.Count;i++)if(visible.Remove(order[i]))order[i]=keys[next++];
        order.AddRange(keys.Skip(next));
    }
}

