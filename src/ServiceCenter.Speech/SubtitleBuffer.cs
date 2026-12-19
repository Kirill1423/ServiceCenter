namespace ServiceCenter.Speech;

public sealed record SubtitleSnapshot(string Text,string State,long Revision,DateTimeOffset Updated);
public sealed class SubtitleBuffer
{
    readonly object gate=new();string text="",state="stopped";long revision;DateTimeOffset updated;
    public void Set(string value,string status){lock(gate){text=SpeechProtocol.CleanText(value);state=status;updated=DateTimeOffset.UtcNow;revision++;}}
    public SubtitleSnapshot Snapshot(){lock(gate){if(text.Length>0&&DateTimeOffset.UtcNow-updated>TimeSpan.FromSeconds(30)){text="";revision++;}return new(text,state,revision,updated);}}
}
