using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ServiceCenter.Speech;

public sealed record SpeechPairing(string Host,int Port,string Key,string Fingerprint)
{
    public string Encode()=>"SCSP1-"+Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(this)).TrimEnd('=').Replace('+','-').Replace('/','_');
    public static bool LocalAddress(IPAddress ip)
    {
        var bytes=ip.GetAddressBytes();return IPAddress.IsLoopback(ip)||bytes.Length==4&&(bytes[0]==10||bytes[0]==192&&bytes[1]==168||bytes[0]==172&&bytes[1]>=16&&bytes[1]<=31||bytes[0]==169&&bytes[1]==254);
    }
    public static SpeechPairing Parse(string code)
    {
        code=code.Trim();if(code.Length>2048||!code.StartsWith("SCSP1-"))throw new InvalidDataException("Неверный код подключения / Неправильний код підключення");
        try
        {
            string encoded=code[6..].Replace('-','+').Replace('_','/');encoded=encoded.PadRight((encoded.Length+3)/4*4,'=');
            var result=JsonSerializer.Deserialize<SpeechPairing>(Convert.FromBase64String(encoded),SpeechProtocol.Json)??throw new InvalidDataException();
            if(!IPAddress.TryParse(result.Host,out var address)||!LocalAddress(address)||result.Port<1||result.Port>65535||result.Key?.Length!=64||result.Fingerprint?.Length!=64||!result.Key.All(Uri.IsHexDigit)||!result.Fingerprint.All(Uri.IsHexDigit))throw new InvalidDataException();return result;
        }catch(Exception e)when(e is FormatException or JsonException or InvalidDataException){throw new InvalidDataException("Неверный код подключения / Неправильний код підключення");}
    }
}
public sealed record SpeechPacket(int Version,string Kind,long Sequence=0,string Text="",string Key="");
public static class SpeechProtocol
{
    public const int MaxFrame=16384,MaxText=2000;
    public static readonly JsonSerializerOptions Json=new(){MaxDepth=5};
    public static string CleanText(string text)=>new(text.Select(c=>char.IsWhiteSpace(c)?' ':c).Where(c=>!char.IsControl(c)&&char.GetUnicodeCategory(c)!=System.Globalization.UnicodeCategory.Format).Take(MaxText).ToArray());
    public static bool EqualSecret(string first,string second)
    {
        if(first.Length!=second.Length)return false;return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(first.ToUpperInvariant()),Encoding.ASCII.GetBytes(second.ToUpperInvariant()));
    }
    public static async Task<SpeechPacket> Read(Stream stream,CancellationToken token)
    {
        using var data=new MemoryStream();var single=new byte[1];
        while(true){int read=await stream.ReadAsync(single,token);if(read==0)throw new EndOfStreamException();if(single[0]==10)break;if(data.Length>=MaxFrame)throw new InvalidDataException("Speech frame too large");data.WriteByte(single[0]);}
        var packet=JsonSerializer.Deserialize<SpeechPacket>(data.GetBuffer().AsSpan(0,(int)data.Length),Json)??throw new InvalidDataException("Invalid speech frame");
        if(packet.Version!=1||packet.Text==null||packet.Text.Length>MaxText||packet.Key==null||packet.Key.Length>64||packet.Kind is not ("hello" or "ready" or "text" or "heartbeat" or "stopped"))throw new InvalidDataException("Invalid speech packet");return packet;
    }
    public static async Task Write(Stream stream,SpeechPacket packet,CancellationToken token)
    {
        var data=JsonSerializer.SerializeToUtf8Bytes(packet,Json);if(data.Length>MaxFrame)throw new InvalidDataException("Speech frame too large");await stream.WriteAsync(data,token);await stream.WriteAsync(new byte[]{10},token);await stream.FlushAsync(token);
    }
}
