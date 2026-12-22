using System.Net;
using System.Net.Http;

namespace Starter;

static class WebPublication
{
    internal const string Browser="В браузере", Thin="Тонкий клиент";
    internal const string Unsupported="Для веб-публикации нужен прямой доступ к исходной файловой или серверной базе. Выберите её запись в списке.";

    internal static Uri Parse(string value)
    {
        if(string.IsNullOrWhiteSpace(value) || value.Any(char.IsControl) || value.IndexOfAny(['\\','"','?','#'])>=0 ||
            !Uri.TryCreate(value,UriKind.Absolute,out var uri) || uri.Scheme is not ("http" or "https") ||
            uri.Host.Length==0 || uri.UserInfo.Length!=0 || uri.Port<1 || !value.StartsWith(uri.Scheme+"://",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Укажите адрес публикации HTTP или HTTPS без данных входа, параметров и фрагмента. Например, https://server/trade/.");
        return uri;
    }

    internal static string Key(string value)
    {
        var uri=Parse(value);
        // Keys in the shared list are compared case-insensitively. URL paths can be case-sensitive.
        return "W:"+uri.GetLeftPart(UriPartial.Authority)+"/"+Convert.ToHexString(Encoding.UTF8.GetBytes(uri.AbsolutePath.TrimEnd('/')));
    }

    internal static ProcessStartInfo Open(string address)=>new(Parse(address).AbsoluteUri){UseShellExecute=true,Verb="open"};

    static readonly HttpClient client=new(new HttpClientHandler{
        AllowAutoRedirect=false,UseCookies=false,UseDefaultCredentials=false
    }){Timeout=Timeout.InfiniteTimeSpan};

    // Only an explicit user action contacts the host. Do not follow redirects or submit credentials.
    internal static async Task<string> Check(string value,CancellationToken token)
    {
        var uri=Parse(value);
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(6));
        async Task<HttpStatusCode> Request(HttpMethod method)
        {
            using var request=new HttpRequestMessage(method,uri);
            using var response=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,deadline.Token);
            return response.StatusCode;
        }
        try
        {
            var code=await Request(HttpMethod.Head);
            if(code is HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotImplemented)code=await Request(HttpMethod.Get);
            return $"HTTP {(int)code} · "+((int)code switch {
                >=200 and <300=>"Адрес доступен. Вход в 1С не проверялся.",
                >=300 and <400=>"Сервер перенаправляет запрос. Проверьте адрес в браузере.",
                401=>"Сервер требует входа.",
                403=>"Сервер запретил доступ.",
                404=>"Публикация не найдена. Проверьте путь.",
                _=>"Сервер вернул ошибку."
            });
        }
        catch(OperationCanceledException) when(!token.IsCancellationRequested){return "Нет ответа за 6 секунд.";}
        catch(HttpRequestException ex){return ex.HttpRequestError==HttpRequestError.SecureConnectionError
            ?"Не удалось установить защищённое соединение. Проверьте сертификат."
            :"Нет соединения с веб-сервером. Проверьте адрес и сеть.";}
    }
}
