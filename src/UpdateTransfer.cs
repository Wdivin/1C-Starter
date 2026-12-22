using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;

namespace Starter;

internal readonly record struct DownloadProgress(long Received,long? Total,int Retry=0)
{
    internal string Amount=>Total is >0?$"{Math.Min(100,Received*100/Total.Value)} %":Cache.Format(Received);
    internal string Caption=>Retry>0?$"Повтор {Retry} из {UpdateTransfer.Retries} · {Amount}":
        Received==0 && Total==null?"Загрузка…":"Загрузка · "+Amount;
}

// Only the HTTP requests have a deadline. Each successful read renews it.
// The signed manifest pins the expected EXE even across different CDN connections.
internal sealed class UpdateTransfer(HttpClient http,TimeSpan idle,TimeSpan backoff)
{
    internal const int Retries=2;
    internal static readonly UpdateTransfer Default=new(
        new HttpClient{Timeout=Timeout.InfiniteTimeSpan},TimeSpan.FromMinutes(1),TimeSpan.FromSeconds(2));

    static bool Temporary(HttpRequestException ex)=>ex.StatusCode is HttpStatusCode.RequestTimeout or
        HttpStatusCode.TooManyRequests or HttpStatusCode.InternalServerError or HttpStatusCode.BadGateway or
        HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout ||
        ex.StatusCode==null && ex.HttpRequestError is HttpRequestError.Unknown or HttpRequestError.ConnectionError or
            HttpRequestError.NameResolutionError or HttpRequestError.ResponseEnded or HttpRequestError.HttpProtocolError;

    internal async Task Download(string url,Stream output,long limit,CancellationToken token,
        IProgress<DownloadProgress>? progress=null,bool resume=false)
    {
        long? total=null;
        EntityTagHeaderValue? tag=null;
        for(int attempt=0;;attempt++)
        {
            token.ThrowIfCancellationRequested();
            var delay=backoff*(attempt+1);
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
            try
            {
                long offset=resume?output.Position:0;
                using var request=new HttpRequestMessage(HttpMethod.Get,url);
                request.Headers.UserAgent.ParseAdd("1C-Starter/"+Updates.Current);
                if(offset>0)
                {
                    request.Headers.Range=new RangeHeaderValue(offset,null);
                    if(tag is {IsWeak:false})request.Headers.IfRange=new RangeConditionHeaderValue(tag);
                }
                deadline.CancelAfter(idle);
                using var response=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,deadline.Token).ConfigureAwait(false);
                if(response.Headers.RetryAfter is {} after)
                {
                    var suggested=after.Delta??(after.Date-DateTimeOffset.UtcNow);
                    if(suggested>delay)delay=suggested.Value;
                }
                if(response.StatusCode==HttpStatusCode.RequestedRangeNotSatisfiable && offset>0 && attempt<Retries)
                {
                    output.SetLength(0);
                    output.Position=0;
                    total=null;
                    tag=null;
                    throw new HttpRequestException("Сервер не поддерживает продолжение загрузки.");
                }
                response.EnsureSuccessStatusCode();
                var size=response.Content.Headers.ContentLength;
                if(response.StatusCode==HttpStatusCode.PartialContent)
                {
                    var range=response.Content.Headers.ContentRange;
                    if(offset==0 || range==null || range.Unit!="bytes" || range.From!=offset || range.Length is not >0 ||
                        range.To!=range.Length-1 || total!=null && range.Length!=total ||
                        size!=null && size!=range.Length-offset || tag!=null && response.Headers.ETag!=null && !tag.Equals(response.Headers.ETag))
                        throw new InvalidDataException("Сервер вернул неверный диапазон обновления.");
                    total=range.Length;
                }
                else
                {
                    if(response.StatusCode!=HttpStatusCode.OK)throw new InvalidDataException("Неожиданный ответ сервера обновлений.");
                    // The server can ignore Range and send a full response.
                    output.SetLength(0);
                    output.Position=0;
                    total=size;
                    tag=response.Headers.ETag;
                }
                if(total>limit)throw new InvalidDataException("Превышен размер файла обновления.");
                deadline.CancelAfter(idle);
                using var input=await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
                await Copy(input,output,limit,total,progress,token,deadline,idle).ConfigureAwait(false);
                return;
            }
            catch(OperationCanceledException) when(!token.IsCancellationRequested)
            {
                if(attempt>=Retries)throw new TimeoutException("Сервер обновлений не передаёт данные. Повторите проверку позже.");
            }
            catch(HttpRequestException ex) when(attempt<Retries && Temporary(ex) && delay<=TimeSpan.FromMinutes(1))
            { /* Retry transient HTTP failures only. Disk writes and verification are not retried. */ }
            token.ThrowIfCancellationRequested();
            progress?.Report(new(output.Position,total,attempt+1));
            await Task.Delay(delay,token).ConfigureAwait(false);
        }
    }

    internal static async Task Copy(Stream input,Stream output,long limit,long? total,
        IProgress<DownloadProgress>? progress,CancellationToken token,CancellationTokenSource? deadline=null,TimeSpan idle=default)
    {
        var buffer=new byte[81920];
        var timer=new Stopwatch();
        progress?.Report(new(output.Position,total));
        while(true)
        {
            token.ThrowIfCancellationRequested();
            deadline?.CancelAfter(idle);
            int count;
            try {count=await input.ReadAsync(buffer.AsMemory(),deadline?.Token??token).ConfigureAwait(false);}
            catch(IOException e) when(deadline!=null){throw new HttpRequestException("Соединение прервано.",e);}
            deadline?.CancelAfter(Timeout.InfiniteTimeSpan);
            if(count==0)break;
            if(output.Position+count>limit || output.Position+count>total)
                throw new InvalidDataException("Превышен размер файла обновления.");
            await output.WriteAsync(buffer.AsMemory(0,count),token).ConfigureAwait(false);
            if(!timer.IsRunning || timer.ElapsedMilliseconds>=150)
            {
                progress?.Report(new(output.Position,total));
                timer.Restart();
            }
        }
        token.ThrowIfCancellationRequested();
        if(total!=null && output.Position!=total)throw new HttpRequestException("Файл обновления загружен не полностью.");
        progress?.Report(new(output.Position,total));
    }
}
