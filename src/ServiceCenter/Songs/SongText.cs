// SPDX-License-Identifier: GPL-3.0-only
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using ServiceCenter.Telegram;

namespace ServiceCenter;

internal sealed record SongPart(string Label,string[] Lines,int Index);
internal sealed record SongPage(string Label,string[] Lines,string Note,int Source,int Number,int Total);
internal sealed record SongText(List<SongPart> Parts,SpeakerNotes? Notes=null)
{
    static readonly Regex Heading=new(
        @"^\s*[\[(]?\s*(?<section>(?:\d{1,2}\s*[.)-]?\s*)?(?:куплет|приспів|приспев|припев|приспiв|бридж|міст|мост|вступление|вступ|проигрыш|програш|кода|verse|chorus|bridge|intro|outro|pre[- ]?chorus|предприпев|передприспів)(?:\s*\d{1,2})?|[0-9]{1,2}[.)])\s*[\])]?\s*(?::\s*(?<rest>.*))?$",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    internal static string[] Lines(string text)=>text.ReplaceLineEndings("\n").Split('\n',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
    public static SongText Parse(string text)
    {
        if(text.Length>1_000_000)throw new InvalidDataException("Слишком длинный текст / Задовгий текст");
        List<SongPart> parts=[];List<string> rows=[];
        var earlier=new Dictionary<string,string[]>(StringComparer.OrdinalIgnoreCase);
        string label="";
        void Finish()
        {
            var lines=rows.ToArray();
            if(lines.Length==0&&label!=""&&!earlier.TryGetValue(label,out lines))
                throw new InvalidDataException("Нет слов раздела / Немає слів розділу · "+label);
            if(lines.Length!=0)
            {
                if(label!="")earlier[label]=lines;
                parts.Add(new(label,lines,parts.Count));
            }
            rows.Clear();label="";
        }
        foreach(var value in text.TrimStart('\uFEFF').ReplaceLineEndings("\n").Split('\n'))
        {
            string line=value.Trim();
            if(line==""){if(rows.Count>0)Finish();continue;}
            var match=Heading.Match(line);
            if(match.Success)
            {
                Finish();label=match.Groups["section"].Value;
                if(match.Groups["rest"].Value.Trim() is {Length:>0} body)rows.Add(body);
            }
            else rows.Add(line);
        }
        Finish();
        if(parts.Count==0)throw new InvalidDataException("Вставьте слова песни / Вставте слова пісні");
        return new(parts);
    }
    public static async Task<SongText> FromFile(string path,CancellationToken token)
    {
        using var guard=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        var notes=await SpeakerNotes.OpenAsync(path,token).ConfigureAwait(false);
        var texts=notes.Legacy?await PresentationLoader.LegacyNotesAsync(path,token,slideText:true).ConfigureAwait(false)
            :PresentationComparison.ReadSlides(path,token);
        if(texts.Length!=notes.Count||texts.Sum(t=>(long)t.Length)>1_000_000)
            throw new InvalidDataException("Не удалось сопоставить слайды и заметки / Не вдалося зіставити слайди й нотатки");
        var parts=new List<SongPart>();
        for(int i=0;i<texts.Length;i++)
        {
            token.ThrowIfCancellationRequested();
            var lines=Lines(texts[i]);
            if(lines.Length==0)throw new InvalidDataException($"Слайд {i+1} без текста. Проверьте файл. / Слайд {i+1} без тексту. Перевірте файл.");
            parts.Add(new("",lines,i));
        }
        return new(parts,notes);
    }
    public List<SongPage> Pages(SongLayout layout,CancellationToken token)
    {
        var result=new List<SongPage>();
        var group=new List<SongPart>();
        void Emit()
        {
            if(group.Count==0)return;
            var last=group[^1];
            var lines=group.SelectMany(part=>part.Lines).SelectMany(layout.Wrap).ToArray();
            var chunks=lines.Chunk(layout.Capacity).ToArray();
            for(int i=0;i<chunks.Length;i++)
            {
                if(result.Count>=500)throw new InvalidDataException("Больше 500 слайдов / Понад 500 слайдів");
                result.Add(new(group[0].Label,chunks[i],Notes?.ForFragment(last.Index,i,chunks.Length)??"",group[0].Index,i+1,chunks.Length));
            }
            group.Clear();
        }
        foreach(var part in Parts)
        {
            token.ThrowIfCancellationRequested();
            // Merge consecutive short captions for the hall only, never past a speaker cue.
            if(group.Count>0&&(Notes==null||layout.Key||Notes.HasNote(group[^1].Index)||
                group.Sum(s=>s.Lines.Length)+part.Lines.Length>layout.Capacity))Emit();
            group.Add(part);
        }
        Emit();return result;
    }
}

// Font sizes and bounds are expressed in PowerPoint points.
internal sealed class SongLayout(bool key,int capacity,double width,double height,string font,bool bold,int points)
{
    public int Capacity=>capacity;
    public bool Key=>key;
    readonly Typeface face=new(new FontFamily(font),FontStyles.Normal,bold?FontWeights.Bold:FontWeights.Normal,FontStretches.Normal);
    double Measure(string text)=>new FormattedText(text,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,face,100,Brushes.Black,1).WidthIncludingTrailingWhitespace/100;
    public int Hundredths(string[] lines)
    {
        var longest=lines.Max(Measure);
        double fit=Math.Min((width*.94)/Math.Max(.1,longest),height*.94/lines.Length/Math.Max(1.2,face.FontFamily.LineSpacing));
        return Math.Max(100,(int)(Math.Min(points,fit)*100));
    }
    public IEnumerable<string> Wrap(string line)
    {
        if(line.Length>8192)throw new InvalidDataException("Длинная строка / Задовгий рядок");
        // Prefer the author's line breaks. Wrap unusually wide lines at word boundaries.
        double max=width/(Math.Min(points,height/Capacity/1.2)*.72);
        if(Measure(line)<=max){yield return line;yield break;}
        var words=line.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
        var buffer=new StringBuilder();
        foreach(var word in words)
        {
            if(buffer.Length>0&&Measure(buffer.ToString()+" "+word)>max)
            {yield return buffer.ToString();buffer.Clear();}
            if(Measure(word)>width)throw new InvalidDataException("Проверьте длинное слово / Перевірте довге слово");
            if(buffer.Length>0)buffer.Append(' ');
            buffer.Append(word);
        }
        if(buffer.Length>0)yield return buffer.ToString();
    }
}
