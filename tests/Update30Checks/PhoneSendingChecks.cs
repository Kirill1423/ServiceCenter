// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using ServiceCenter.Assistant;

static partial class JarvisChecks
{
    sealed class DeliveryApi:HttpMessageHandler
    {
        internal string Code="";
        internal List<string> Files=[];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            if(request.RequestUri!.Segments[^1]=="sendDocument")
            {
                var parts=((MultipartFormDataContent)request.Content!).ToDictionary(x=>x.Headers.ContentDisposition!.Name!.Trim('"'));
                if(await parts["chat_id"].ReadAsStringAsync(ct)!="17"||await parts["disable_notification"].ReadAsStringAsync(ct)!="true")
                    throw new InvalidOperationException();
                Files.Add(await parts["document"].ReadAsStringAsync(ct));
            }
            else
            {
                using var doc=JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
                if(doc.RootElement.TryGetProperty("reply_markup",out var markup)&&markup.ValueKind==JsonValueKind.Object)
                    Code=markup.GetProperty("inline_keyboard")[1][0].GetProperty("callback_data").GetString()!;
            }
            return new(HttpStatusCode.OK){Content=new StringContent("{\"ok\":true,\"result\":true}",Encoding.UTF8,"application/json")};
        }
    }

    static async Task PhoneSendingChecks()
    {
        var sender=new BotPerson(17,"A",true);
        var config=new JarvisBotAccess(123456789L,"Jarvis_TestBot",TestKey,[sender,new(18,"B")]);
        var mock=new DeliveryApi();using var http=new HttpClient(mock);
        int epoch=0;
        string song=Path.Combine(root,"send.pptx"),music=Path.Combine(root,"send.mp3");
        File.WriteAllText(song,"song");File.WriteAllText(music,"track");
        var session=new JarvisBotSession(new JarvisBotApi(TestKey,http),config,"",false,()=>true,_=>{},_=>{},
            (_,_)=>Task.FromResult(""),()=>"",()=>"")
        {
            CanChange=()=>true,LockVersion=()=>epoch,
            SendChoices=(_,_,_)=>Task.FromResult<PhoneMaterial[]>([new("send.pptx",PhonePiece.Read(music,true),
                _=>Task.FromResult(PhonePiece.Read(song,false)!))])
        };
        await session.SendingText(sender,"/send all");
        string first=mock.Code;session.SendingClick(18,first);
        epoch++;session.SendingClick(17,first);
        Check(first.EndsWith(":music")&&mock.Files.Count==0,"Offer requires owner and unchanged lock version");
        await session.SendingText(sender,"/send 1");
        string valid=mock.Code;
        session.SendingClick(18,valid);
        session.SendingClick(17,valid);
        session.SendingClick(17,valid);
        for(int i=0;i<100&&mock.Files.Count<2;i++)await Task.Delay(20);
        Check(mock.Files.SequenceEqual(["song","track"]),"One confirmation, silent file delivery with music, replay blocked");
        session.Stop();
    }
}
