// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.IO.Packaging;
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using ServiceCenter.Telegram;

namespace ServiceCenter.Comparison;

public sealed record RepairReceipt(string Path,string Backup,string OriginalHash,string UpdatedHash);
public static class SlideRepair
{
    sealed record PlanEntry(int Template,string Text,bool Inserted,bool Modified);
    static List<PlanEntry> Plan(SongPair pair,HashSet<int> selected)
    {
        if(pair.Alignment is not {} map)
        {
            // The assistant asks for one exact slide replacement, without whole-song alignment.
            if(pair.Changes.Count!=1||pair.Changes[0] is not {LocalNumber:int n,RemoteNumber:int r} edit||
                n!=r||n<1||n>pair.Secondary.Song.Slides.Length)throw new InvalidOperationException();
            return pair.Secondary.Song.Slides.Select((text,i)=>i+1==n?
                new PlanEntry(i,edit.Local,false,true):new PlanEntry(i,text,false,false)).ToList();
        }
        var src=map.Primary;var dst=map.Local;
        var slides=pair.Secondary.Song.Slides;
        var words=Enumerable.Range(0,slides.Length).Select(_=>new List<LyricAlignment.Word>()).ToArray();
        var inserts=new Dictionary<int,List<PlanEntry>>();
        var lines=slides.Select(SongText.Lines).ToArray();
        int cursor=0;
        void KeepUntil(int offset)
        {
            while(cursor<offset){var word=dst[cursor++];words[word.Slide].Add(word);}
        }
        foreach(int index in selected.Order())
        {
            var g=map.Gaps[index];
            KeepUntil(g.C);
            cursor=g.D;
            if(g.Expected==0)continue;
            var incoming=src[g.A..g.B];
            var rows=incoming.ChunkByLine().ToArray();
            bool wholeLines=LyricAlignment.LineBreak(src,g.A)&&LyricAlignment.LineBreak(src,g.B);
            if(g.Actual==0&&LyricAlignment.Boundary(dst,g.C)&&(wholeLines||rows.Length>1))
            {
                int at=g.C<dst.Length?dst[g.C].Slide:slides.Length;
                int template=Enumerable.Range(0,slides.Length).Where(s=>lines[s].Length!=0).MinBy(s=>Math.Abs(s-at+.5));
                var additions=new List<PlanEntry>();
                foreach(var chunk in rows.Chunk(lines[template].Length))
                {
                    string value=string.Join('\n',chunk);
                    int exact=Array.FindIndex(slides,s=>SongComparison.Normalize(s)==SongComparison.Normalize(value));
                    additions.Add(new(exact>=0?exact:template,value,true,true));
                }
                inserts[at]=additions;
                continue;
            }
            if(g.Actual==0)
            {
                int near=g.C==dst.Length||g.C>0&&!LyricAlignment.LineBreak(src,g.A)&&LyricAlignment.LineBreak(src,g.B)?g.C-1:g.C;
                var anchor=dst[near];
                foreach(var w in incoming)
                    words[anchor.Slide].Add(wholeLines||rows.Length>1?w with{Slide=~w.Slide}:anchor with{Text=w.Text});
                continue;
            }
            // Reuse the original local rows and boundaries for corresponding portions.
            var destinations=dst[g.C..g.D].DistinctBy(w=>(w.Slide,w.Line)).ToArray();
            if(wholeLines&&LyricAlignment.LineBreak(dst,g.C)&&LyricAlignment.LineBreak(dst,g.D)&&rows.Length>=destinations.Length)
            {
                int line=-1,previous=-1,slide=-1;
                foreach(var w in incoming)
                {
                    if(w.Slide!=slide||w.Line!=previous){line++;slide=w.Slide;previous=w.Line;}
                    var target=destinations[line*destinations.Length/rows.Length];
                    words[target.Slide].Add(w with{Slide=~w.Slide});
                }
            }
            else for(int k=0;k<incoming.Length;k++)
            {
                var target=dst[g.C+(int)((long)k*g.Actual/g.Expected)];
                words[target.Slide].Add(target with{Text=incoming[k].Text});
            }
        }
        KeepUntil(dst.Length);
        var actions=new List<PlanEntry>();
        for(int i=0;i<=slides.Length;i++)
        {
            if(inserts.TryGetValue(i,out var additions))actions.AddRange(additions);
            if(i==slides.Length)break;
            if(lines[i].Length==0){actions.Add(new(i,slides[i],false,false));continue;}
            if(words[i].Count==0)continue;
            var chunks=words[i].ChunkByLine().Chunk(lines[i].Length).ToArray();
            for(int j=0;j<chunks.Length;j++)
            {
                var value=string.Join('\n',chunks[j]);
                bool insert=j+1<chunks.Length; // the original, with its note, stays last
                actions.Add(new(i,value,insert,insert||SongComparison.Normalize(value)!=SongComparison.Normalize(slides[i])));
            }
        }
        if(actions.Count is 0 or >2000)throw new InvalidDataException("Проверьте количество слайдов / Перевірте кількість слайдів.");
        if(selected.Count==map.Gaps.Count&&SongComparison.Normalize(string.Join(" ",actions.Select(a=>a.Text)))!=
            SongComparison.Normalize(string.Join(" ",pair.Primary.Slides)))throw new InvalidDataException("Проверьте текст / Перевірте текст");
        return actions;
    }
    static string Hash(Stream stream)=>Convert.ToHexString(SHA256.HashData(stream));
    static FileStream Lock(string path,string digest)
    {
        if(File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))throw new IOException("Выберите сам файл / Оберіть сам файл.");
        var guard=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
        try
        {
            if(Hash(guard)!=digest)throw new IOException("Файл изменён. Сравните ещё раз / Файл змінено. Порівняйте ще раз.");
            return guard;
        }
        catch{guard.Dispose();throw;}
    }
    public static RepairReceipt Apply(SongPair pair,IEnumerable<int> indices,string backupRoot,CancellationToken token=default)
    {
        var selected=indices.ToHashSet();
        if(!pair.Editable||selected.Count==0||selected.Any(i=>i<0||i>=pair.Changes.Count))throw new InvalidOperationException();
        var plan=Plan(pair,selected);
        string path=pair.Secondary.Path,original=pair.Secondary.Digest;
        token.ThrowIfCancellationRequested();
        using var guard=Lock(path,original);
        string stage=Path.Combine(Path.GetDirectoryName(path)!,"~$sc-"+Guid.NewGuid().ToString("N")+".tmp");
        string folder=Path.Combine(backupRoot,DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")[..10]);
        string backup=Path.Combine(folder,Path.GetFileName(path));
        try
        {
            File.Copy(path,stage);
            EditPackage(stage,plan,token);
            var actual=PresentationComparison.ReadSlides(stage,token);
            if(!actual.Select(SongComparison.Normalize).SequenceEqual(plan.Select(p=>SongComparison.Normalize(p.Text)))||
                !actual.Any(s=>s.Length>0))throw new InvalidDataException("Проверка исправлений не прошла / Перевірка виправлень не пройшла.");
            string updated=PresentationFiles.Digest(stage);
            Directory.CreateDirectory(folder);
            File.Copy(path,backup);
            if(PresentationFiles.Digest(backup)!=original)throw new IOException("Проверьте резервную копию / Перевірте резервну копію.");
            using var final=Lock(path,original);
            token.ThrowIfCancellationRequested();
            File.Replace(stage,path,null);
            return new(path,backup,original,updated);
        }
        finally{if(File.Exists(stage))File.Delete(stage);}
    }
    public static void Restore(RepairReceipt receipt)
    {
        using var current=Lock(receipt.Path,receipt.UpdatedHash);
        using var saved=Lock(receipt.Backup,receipt.OriginalHash);
        var temp=Path.Combine(Path.GetDirectoryName(receipt.Path)!,"~$sc-"+Guid.NewGuid().ToString("N")+".tmp");
        try
        {
            File.Copy(receipt.Backup,temp);
            if(PresentationFiles.Digest(temp)!=receipt.OriginalHash)throw new InvalidDataException();
            File.Replace(temp,receipt.Path,null);
        }
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
    static XDocument Read(PackagePart part)
    {
        using var stream=part.GetStream(FileMode.Open,FileAccess.Read);
        using var reader=XmlReader.Create(stream,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=8*1024*1024});
        return XDocument.Load(reader,LoadOptions.PreserveWhitespace);
    }
    static void Save(PackagePart part,XDocument doc)
    {
        using var stream=part.GetStream(FileMode.Create,FileAccess.Write);
        doc.Save(stream,SaveOptions.DisableFormatting);
    }
    static Uri Target(PackageRelationship rel)=>PackUriHelper.ResolvePartUri(rel.SourceUri,rel.TargetUri);
    static InvalidDataException Complex()=>new("Связанные слайды или нестандартная структура. Измените в PowerPoint. / Пов’язані слайди або нестандартна структура. Змініть у PowerPoint.");
    static void EditPackage(string path,List<PlanEntry> plan,CancellationToken token)
    {
        using var package=Package.Open(path,FileMode.Open,FileAccess.ReadWrite);
        if(package.GetParts().Any(p=>p.Uri.OriginalString.StartsWith("/_xmlsignatures/",StringComparison.OrdinalIgnoreCase)))throw Complex();
        var main=package.GetPart(new Uri("/ppt/presentation.xml",UriKind.Relative));
        var doc=Read(main);
        var order=doc.Root!.Elements().Single(e=>e.Name.LocalName=="sldIdLst");
        var ids=order.Elements().Where(e=>e.Name.LocalName=="sldId").ToArray();
        var rid=ids[0].Attributes().Single(a=>a.Name.LocalName=="id"&&a.Name.Namespace!=XNamespace.None).Name;
        var rels=ids.Select(n=>main.GetRelationship(n.Attribute(rid)!.Value)).ToArray();
        var parts=rels.Select(r=>package.GetPart(Target(r))).ToArray();
        if(parts.Select(p=>p.Uri).Distinct().Count()!=parts.Length)throw Complex();
        var remaining=plan.Where(p=>!p.Inserted).Select(p=>p.Template).ToHashSet();
        bool structure=plan.Any(p=>p.Inserted)||remaining.Count!=ids.Length;
        if(structure&&doc.Descendants().Any(n=>n.Name.LocalName is "custShowLst" or "sectionLst"))throw Complex();
        uint next=ids.Max(n=>(uint)n.Attribute("id")!);
        var finalIds=new List<XElement>();
        int partNumber=1;
        // Clone the local template before applying any text edits to that template.
        foreach(var item in plan)
        {
            token.ThrowIfCancellationRequested();
            int index=item.Template;
            if(!item.Inserted){finalIds.Add(new XElement(ids[index]));continue;}
            var template=parts[index];
            Uri uri;
            do{uri=new Uri("/ppt/slides/slide"+(partNumber++)+".xml",UriKind.Relative);}while(package.PartExists(uri));
            var clone=package.CreatePart(uri,template.ContentType,CompressionOption.Normal);
            foreach(var rel in template.GetRelationships())
            {
                if(rel.RelationshipType.EndsWith("/notesSlide")||rel.RelationshipType.EndsWith("/comments")||rel.RelationshipType.EndsWith("/tags"))continue;
                clone.CreateRelationship(rel.TargetUri,rel.TargetMode,rel.RelationshipType,rel.Id);
            }
            var slide=Read(template);
            foreach(var id in slide.Descendants().Where(n=>n.Name.LocalName=="creationId"&&n.Attribute("val")!=null))
                id.SetAttributeValue("val",RandomNumberGenerator.GetInt32(1,int.MaxValue));
            SlideText.Write(slide,item.Text);Save(clone,slide);
            var relation=main.CreateRelationship(PackUriHelper.GetRelativeUri(main.Uri,uri),TargetMode.Internal,rels[index].RelationshipType);
            if(next>=int.MaxValue)throw Complex();
            finalIds.Add(new XElement(ids[index].Name,new XAttribute("id",++next),new XAttribute(rid,relation.Id)));
        }
        foreach(var item in plan.Where(p=>!p.Inserted&&p.Modified))
        {
            token.ThrowIfCancellationRequested();
            var part=parts[item.Template];var slide=Read(part);
            SlideText.Write(slide,item.Text);Save(part,slide);
        }
        if(!structure)return;
        var remove=new HashSet<Uri>();
        for(int i=0;i<parts.Length;i++)
        {
            if(remaining.Contains(i))continue;
            remove.Add(parts[i].Uri);main.DeleteRelationship(rels[i].Id);
            foreach(var rel in parts[i].GetRelationships().Where(r=>r.TargetMode==TargetMode.Internal))
                if(rel.RelationshipType.EndsWith("/notesSlide")||rel.RelationshipType.EndsWith("/comments"))remove.Add(Target(rel));
        }
        if(remove.Count>0)
        {
            foreach(var part in package.GetParts().Where(p=>!PackUriHelper.IsRelationshipPartUri(p.Uri)&&!remove.Contains(p.Uri)))
                if(part.GetRelationships().Any(r=>r.TargetMode==TargetMode.Internal&&remove.Contains(Target(r))))throw Complex();
            foreach(var uri in remove)package.DeletePart(uri);
        }
        order.ReplaceNodes(finalIds);Save(main,doc);
        var propsUri=new Uri("/docProps/app.xml",UriKind.Relative);
        if(package.PartExists(propsUri))
        {
            var part=package.GetPart(propsUri);var props=Read(part);
            var count=props.Root?.Elements().FirstOrDefault(e=>e.Name.LocalName=="Slides");
            if(count!=null){count.Value=plan.Count.ToString();Save(part,props);}
        }
    }
}
