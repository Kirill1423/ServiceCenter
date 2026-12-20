using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ServiceCenter.Assistant;

public sealed record Turn(string role,string content);
public sealed class LocalModel
{
    internal const string InvitationRu="Ты редактор. Пиши простыми словами по-русски. Используй только факты из запроса. Не добавляй расписание, время, адрес, имена, требования к одежде, правила или обещания. Если сведений не хватает, пропусти подробности. Не придумывай цитаты и не утверждай, что выполнил действия. Для приглашения используй образец «Друзья, приглашаем вас на воскресное богослужение! Будем рады видеть каждого».";
    public const string Large="qwen3.5:9b",Small="qwen3.5:4b",Legacy="qwen3:1.7b";
    public const string Default=Small;
    internal static bool Candidate(string name)=>name is Large or Small;
    static readonly HttpClient Local=new(new HttpClientHandler{AllowAutoRedirect=false,UseProxy=false,UseCookies=false})
        {BaseAddress=new Uri("http://127.0.0.1:11434/"),Timeout=TimeSpan.FromSeconds(115),MaxResponseContentBufferSize=1024*1024};
    readonly HttpClient client;
    public string Name{get;}
    public LocalModel(string name,HttpClient? testClient=null)
    {
        if(!Valid(name))throw new ArgumentException("Укажите локальную модель Ollama / Вкажіть локальну модель Ollama");
        Name=name;client=testClient??Local;
    }
    public static bool Valid(string? name)=>name is {Length:>0 and <=90}&&
        Regex.IsMatch(name,@"\A[a-zA-Z0-9][a-zA-Z0-9_.-]*(:[a-zA-Z0-9_.-]+)?\z")&&!name.Contains("cloud",StringComparison.OrdinalIgnoreCase);

    static readonly Regex ScheduleTime=new(@"(?<!\d)(?:[01]?\d|2[0-3])[:.][0-5]\d(?!\d)|\b(?:[01]?\d|2[0-3])\s*(?:утра|ранку|вечера|вечора|час(?:а|ов)?|годин[іау]?)\b",RegexOptions.IgnoreCase);
    public static bool ExtraTime(string input,string draft)=>ScheduleTime.Matches(draft)
        .Any(m=>!input.Contains(m.Value,StringComparison.OrdinalIgnoreCase));

    internal async Task Download(Action<string> progress,CancellationToken token,Action<long,long>? onBytes=null)
    {
        // This is an explicit UI action on the machine with Ollama, never available over the relay.
        if(!Candidate(Name)&&Name!=Legacy)throw new InvalidOperationException();
        using var req=new HttpRequestMessage(HttpMethod.Post,"api/pull"){Content=JsonContent.Create(new{model=Name,stream=true})};
        try
        {
            using var response=await client.SendAsync(req,HttpCompletionOption.ResponseHeadersRead,token);
            response.EnsureSuccessStatusCode();
            using var reader=new StreamReader(await response.Content.ReadAsStreamAsync(token));
            string last="";
            while(await reader.ReadLineAsync(token) is {} line)
            {
                if(string.IsNullOrWhiteSpace(line))continue;
                using var packet=JsonDocument.Parse(line);var data=packet.RootElement;
                if(data.TryGetProperty("error",out var error))throw new IOException(error.GetString());
                if(data.TryGetProperty("status",out var state)&&state.GetString()=="success")return;
                if(data.TryGetProperty("total",out var size)&&size.GetInt64()>100000000&&data.TryGetProperty("completed",out var done))
                {
                    onBytes?.Invoke(done.GetInt64(),size.GetInt64());
                    string label=$"{done.GetInt64()/1e9:F2} / {size.GetInt64()/1e9:F2} ГБ";
                    if(label!=last){progress(label);last=label;}
                }
            }
            throw new IOException("Загрузка прервана / Завантаження перервано.");
        }
        catch(HttpRequestException){throw new IOException("Проверьте Ollama и интернет / Перевірте Ollama та інтернет.");}
    }

    public Task<string> Ask(Turn[] turns,CancellationToken token)=>Chat(turns,null,token);

    internal async Task<(long? Size,long? Vram)> Memory(CancellationToken token)
    {
        var info=await client.GetFromJsonAsync<JsonElement>("api/ps",token);
        foreach(var entry in info.GetProperty("models").EnumerateArray())
            if(entry.GetProperty("name").GetString()==Name)
                return (entry.TryGetProperty("size",out var size)?size.GetInt64():null,
                        entry.TryGetProperty("size_vram",out var gpu)?gpu.GetInt64():null);
        return (null,null);
    }

    internal async Task SetLoaded(bool load,CancellationToken token)
    {
        // Verify installed local weights before asking Ollama to allocate memory.
        await Chat([],null,token);
        using var response=await client.PostAsJsonAsync("api/generate",
            new{model=Name,stream=false,keep_alive=load?-1:0,options=new{num_ctx=4096}},token);
        response.EnsureSuccessStatusCode();
        var data=await response.Content.ReadFromJsonAsync<JsonElement>(token);
        if(!data.TryGetProperty("done",out var done)||done.ValueKind!=JsonValueKind.True)throw new InvalidDataException();
    }

    static readonly object PreviewFormat=new {
        type="object",additionalProperties=false,required=new[]{"song","slide"},
        properties=new {song=new{type="integer"},slide=new{type="integer"}}
    };
    static readonly object PlanFormat=new {
        type="array",maxItems=5,
        items=new {
            type="object",additionalProperties=false,required=new[]{"kind"},
            properties=new {
                kind=new {type="string",@enum=new[]{"queue","openIndex","slide","open","find","add","verse","plan","status"}},
                number=new {type="integer",minimum=1,maximum=2000},
                arg=new {type="string",maxLength=160}
            }
        }
    };
    internal async Task<string> Chat(Turn[] turns,string? image,CancellationToken token)
    {
        if(turns==null||turns.Length>12||turns.Any(t=>t is null||t.role is not ("system" or "user" or "assistant")
            ||string.IsNullOrWhiteSpace(t.content))||turns.Sum(t=>t.content.Length)>12000)throw new InvalidDataException("Слишком большой запрос / Завеликий запит");
        try
        {
            // Inspect the installed entry before every request. Never pull a model or use a remote model.
            var info=await client.GetFromJsonAsync<JsonElement>("api/tags",token);
            if(!info.GetProperty("models").EnumerateArray().Any(m=>m.TryGetProperty("name",out var n)&&
                (n.GetString()==Name||n.GetString()==Name+":latest")&&!m.TryGetProperty("remote_host",out _)&&!m.TryGetProperty("remote_model",out _)))
                throw new InvalidOperationException("Установите локальную модель / Встановіть локальну модель — ollama pull "+Name);
            if(turns.Length==0)return Name;
            bool tuned=Candidate(Name);
            var options=new Dictionary<string,object>{{"seed",42},{"temperature",tuned?0.0:0.1},{"num_ctx",4096},{"num_predict",640}};
            // Leave CPU headroom for the four Whisper workers on the recognition PC.
            if(tuned)options["num_thread"]=Math.Clamp(Environment.ProcessorCount/3,1,6);
            object messages=turns;
            if(image!=null)
            {
                if(!tuned||turns[^1].role!="user"||image.Length is <8 or >1_000_000)
                    throw new InvalidDataException("Для изображения нужна Qwen3.5 4B или 9B / Для зображення потрібна Qwen3.5 4B або 9B.");
                messages=turns.Take(turns.Length-1).Cast<object>().Append(new{role="user",turns[^1].content,images=new[]{image}}).ToArray();
            }
            // The fixed planning prompt also travels over the existing paired model connection.
            bool planning=image==null&&turns is [{role:"system",content:JarvisPlan.PlannerPrompt},{role:"user"}];
            bool preview=image==null&&turns is [{role:"system",content:JarvisPlan.PreviewPrompt},{role:"user"}];
            object request=planning||preview
                ?new{model=Name,messages,stream=false,think=false,keep_alive=tuned?"10m":"3m",options,format=preview?PreviewFormat:PlanFormat}
                :new{model=Name,messages,stream=false,
                think=false,keep_alive=tuned?"10m":"3m",options};
            using var response=await client.PostAsJsonAsync("api/chat",request,token);
            if(!response.IsSuccessStatusCode)throw new InvalidOperationException("Ollama — ошибка модели / помилка моделі "+(int)response.StatusCode);
            var data=await response.Content.ReadFromJsonAsync<JsonElement>(token);
            var text=data.GetProperty("message").GetProperty("content").GetString()?.Trim();
            if(string.IsNullOrEmpty(text)||text.Length>8192||data.TryGetProperty("done_reason",out var reason)&&reason.GetString()=="length")
                throw new InvalidDataException("Неполный ответ модели / Неповна відповідь моделі");
            return text;
        }
        catch(HttpRequestException){throw new IOException("Запустите Ollama на компьютере с моделью / Запустіть Ollama на комп’ютері з моделлю.");}
    }
}
