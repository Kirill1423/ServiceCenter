// SPDX-License-Identifier: GPL-3.0-only
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using ServiceCenter.Speech;

namespace ServiceCenter.Computers;

// One request on the local segment, never a scan. A reply is a routing hint, not proof of identity.
internal static class ComputerDiscovery
{
    internal const int Port=47634;
    const string Prefix="ServiceCenter/1 ";
    sealed record Route(IPAddress Address,IPAddress Mask)
    {
        internal bool Contains(IPAddress ip)
        {
            var left=Address.GetAddressBytes();var right=ip.GetAddressBytes();var mask=Mask.GetAddressBytes();
            return Enumerable.Range(0,4).All(i=>(left[i]&mask[i])==(right[i]&mask[i]));
        }
        internal IPAddress Broadcast=>new(Address.GetAddressBytes().Zip(Mask.GetAddressBytes(),(a,m)=>(byte)(a|~m)).ToArray());
    }
    static Route[] Routes()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces().Where(i=>i.OperationalStatus==OperationalStatus.Up)
                .SelectMany(i=>i.GetIPProperties().UnicastAddresses)
                .Where(u=>u.Address.AddressFamily==AddressFamily.InterNetwork&&!IPAddress.IsLoopback(u.Address)
                    &&SpeechPairing.LocalAddress(u.Address)&&u.PrefixLength is >0 and <31)
                .Select(u=>new Route(u.Address,u.IPv4Mask)).Distinct().ToArray();
        }
        catch(NetworkInformationException){return [];}
    }
    internal static IPAddress Current(IPAddress selected)
    {
        if(IPAddress.IsLoopback(selected))return selected;
        var routes=Routes();
        if(routes.Any(r=>r.Address.Equals(selected)))return selected;
        var same=routes.Where(r=>r.Contains(selected)).ToArray();
        return same.Length==1?same[0].Address:routes.Length==1?routes[0].Address:selected;
    }
    internal static async Task Advertise(IPAddress ip,int port,Func<ComputerPair> current,CancellationToken token)
    {
        bool local=IPAddress.IsLoopback(ip);
        var route=Routes().FirstOrDefault(r=>r.Address.Equals(ip));
        if(!local&&route==null)return;
        try
        {
            using var socket=new UdpClient(new IPEndPoint(local?ip:IPAddress.Any,port));
            while(!token.IsCancellationRequested)
            {
                var packet=await socket.ReceiveAsync(token).ConfigureAwait(false);
                var from=packet.RemoteEndPoint.Address;
                if(!SpeechPairing.LocalAddress(from)||(local?!IPAddress.IsLoopback(from):!route!.Contains(from))
                    ||packet.Buffer.Length is <40 or >128)continue;
                string request=Encoding.ASCII.GetString(packet.Buffer);
                if(!request.StartsWith(Prefix,StringComparison.Ordinal))continue;
                var fields=request[Prefix.Length..].Split(' ');
                var pair=current();
                if(fields.Length!=2||fields[0].Length!=32||!fields[0].All(Uri.IsHexDigit)||
                    fields[1]!=(pair.Saved?pair.Address.Fingerprint:"?"))continue;
                var reply=Encoding.ASCII.GetBytes(Prefix+fields[0]+" "+pair.Address.Fingerprint);
                await socket.SendAsync(reply,packet.RemoteEndPoint,token).ConfigureAwait(false);
            }
        }
        catch(Exception e)when(e is SocketException or OperationCanceledException or ObjectDisposedException){}
    }
    internal static async Task<SpeechPairing?> Find(SpeechPairing? saved,CancellationToken token,bool loopbackOnly=false)
    {
        int port=saved?.Port??Port;
        var nonce=Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        string expected=Prefix+nonce+" ";
        byte[] query=Encoding.ASCII.GetBytes(expected+(saved?.Fingerprint??"?"));
        using var life=CancellationTokenSource.CreateLinkedTokenSource(token);
        life.CancelAfter(2200);
        var results=new Dictionary<string,SpeechPairing>();
        var targets=new List<(IPAddress source,IPAddress target)>();
        if(!loopbackOnly&&(saved==null||!IPAddress.IsLoopback(IPAddress.Parse(saved.Host))))
            targets.AddRange(Routes().Select(r=>(r.Address,r.Broadcast)));
        if(saved==null||IPAddress.IsLoopback(IPAddress.Parse(saved.Host)))targets.Add((IPAddress.Loopback,IPAddress.Loopback));
        async Task Search(IPAddress source,IPAddress target)
        {
            try
            {
                using var socket=new UdpClient(new IPEndPoint(source,0)){EnableBroadcast=true};
                for(int i=0;i<2;i++)
                {
                    await socket.SendAsync(query,new IPEndPoint(target,port),life.Token);
                    using var round=CancellationTokenSource.CreateLinkedTokenSource(life.Token);
                    round.CancelAfter(950);
                    try
                    {
                        while(!round.IsCancellationRequested)
                        {
                            var reply=await socket.ReceiveAsync(round.Token).ConfigureAwait(false);
                            var ip=reply.RemoteEndPoint.Address;
                            if(reply.RemoteEndPoint.Port!=port||!SpeechPairing.LocalAddress(ip)||
                                IPAddress.IsLoopback(ip)!=IPAddress.IsLoopback(source)||reply.Buffer.Length!=expected.Length+64)continue;
                            var data=Encoding.ASCII.GetString(reply.Buffer);
                            if(!data.StartsWith(expected,StringComparison.Ordinal))continue;
                            string fingerprint=data[expected.Length..];
                            if(!fingerprint.All(Uri.IsHexDigit)||saved!=null&&saved.Fingerprint!=fingerprint)continue;
                            lock(results)results[ip.ToString()]=new(ip.ToString(),port,saved?.Key??"",fingerprint);
                        }
                    }
                    catch(OperationCanceledException)when(round.IsCancellationRequested){}
                }
            }
            catch(Exception e)when(e is SocketException or OperationCanceledException or ObjectDisposedException){}
        }
        await Task.WhenAll(targets.Select(t=>Search(t.source,t.target)));
        token.ThrowIfCancellationRequested();
        return results.Count==1?results.Values.First():null;
    }
}
