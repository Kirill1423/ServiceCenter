// SPDX-License-Identifier: GPL-3.0-only
using System.Buffers.Binary;
using System.Globalization;
using System.Net.Security;
using System.Runtime.InteropServices;
using System.Security.Authentication;
using System.Security.Authentication.ExtendedProtection;
using System.Security.Cryptography;
using ServiceCenter.Speech;

namespace ServiceCenter.Computers;

// Only used for the first, operator-attended connection. No digits on the wire or disk.
internal sealed class PairPrompt(string peer,string digits,bool showCode)
{
    readonly TaskCompletionSource<bool> decision=new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal string Peer=>peer;
    internal string Display=>showCode?digits:"";
    internal int Attempts{get;private set;}=3;
    internal Task<bool> Decision=>decision.Task;
    internal void Reject()=>decision.TrySetResult(false);
    internal void Confirm(){if(showCode)decision.TrySetResult(true);}
    internal bool Submit(string input)
    {
        if(showCode||decision.Task.IsCompleted||input.Length!=6||!input.All(char.IsAsciiDigit))return false;
        if(SpeechProtocol.EqualSecret(input,digits))return decision.TrySetResult(true);
        if(--Attempts==0)Reject();
        return false;
    }
    // Windows Schannel tls-unique is only available for TLS 1.2. No session reuse
    // on this path. Never substitute certificate data or a shared constant.
    internal static string Digits(SslStream tls)
    {
        if(tls.SslProtocol!=SslProtocols.Tls12)throw new AuthenticationException();
        using var binding=tls.TransportContext?.GetChannelBinding(ChannelBindingKind.Unique);
        if(binding==null||binding.IsInvalid||binding.Size<=32)throw new AuthenticationException();
        var data=new byte[binding.Size];
        Marshal.Copy(binding.DangerousGetHandle(),data,0,data.Length);
        var digest=SHA256.HashData(data);
        return (BinaryPrimitives.ReadUInt32BigEndian(digest)%1000000).ToString("D6",CultureInfo.InvariantCulture);
    }
}
