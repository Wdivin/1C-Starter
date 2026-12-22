using System.Net;
using System.Net.Sockets;
using System.Xml;
using System.Xml.Linq;

namespace Starter;

static class Diagnostics
{
    internal static (string Host,int Port) Endpoint(string server)
    {
        var address=server.Trim();
        if(IPAddress.TryParse(address,out var ip) && ip.AddressFamily==AddressFamily.InterNetworkV6)
            return (ip.ToString(),1541);
        var match=Regex.Match(address,@"^(?:\[(?<host>[a-fA-F0-9:%.]+)\]|(?<host>[^\\/:,\s]+))(?::(?<port>\d+))?$");
        if(!match.Success || !int.TryParse(match.Groups["port"].Success?match.Groups["port"].Value:"1541",out int port)
            || port<1 || port>65535)
            throw new InvalidDataException("Укажите сервер или сервер:порт.");
        return (match.Groups["host"].Value,port);
    }

    public static async Task<string> Connection(Base b,CancellationToken token)
    {
        try
        {
            if(b.IsWeb)return await WebPublication.Check(b.WebUrl!,token);
            if(b.IsFile)
                return await PathProbe.Files.Read(()=>{
                    var path=Path.Combine(Full(b.Folder),"1Cv8.1CD");
                    using var file=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                    return file.Length==0?"Файл 1Cv8.1CD пуст.":"Файл 1Cv8.1CD доступен для чтения.";
                },5000).WaitAsync(token);
            var (host,port)=Endpoint(b.Server);
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(4));
            using var socket=new TcpClient();
            await socket.ConnectAsync(host,port,deadline.Token);
            return $"Порт {port} доступен. Для проверки входа обновите сведения.";
        }
        catch(FileNotFoundException){return "Файл 1Cv8.1CD не найден. Проверьте каталог базы.";}
        catch(DirectoryNotFoundException){return "Каталог базы не найден. Проверьте путь.";}
        catch(UnauthorizedAccessException){return "Нет прав на чтение файла.";}
        catch(SocketException e) when(e.SocketErrorCode==SocketError.HostNotFound){return "Не найден сервер. Проверьте его имя и сеть.";}
        catch(SocketException e) when(e.SocketErrorCode==SocketError.AccessDenied){return "Windows запретила сетевое подключение. Проверьте ограничения среды запуска.";}
        catch(SocketException e){return "Нет соединения с портом кластера. Проверьте сеть и порт. "+e.SocketErrorCode;}
        catch(OperationCanceledException) when(!token.IsCancellationRequested){return "Сервер не ответил за 4 секунды.";}
        catch(TimeoutException){return "Каталог не ответил за 5 секунд.";}
        catch(Exception e) when(e is IOException or ArgumentException or InvalidDataException){return e.Message;}
    }
}

record ConfigInfo(string Name,string Version);

static class ConfigReader
{
    internal static ConfigInfo Parse(string path)
    {
        using var reader=XmlReader.Create(path,new XmlReaderSettings{
            DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=64*1024*1024});
        while(reader.Read())
        {
            if(reader.NodeType!=XmlNodeType.Element || reader.LocalName!="Properties" || reader.Depth!=2)continue;
            var props=(XElement)XNode.ReadFrom(reader);
            var name=props.Element(props.Name.Namespace+"Name")?.Value.Trim();
            if(!string.IsNullOrWhiteSpace(name))
                return new(name,props.Element(props.Name.Namespace+"Version")?.Value.Trim()??"");
            break;
        }
        throw new InvalidDataException("1С не вернула название конфигурации.");
    }

    internal static string Failure(string log,bool windowsAuth=false)
    {
        string s=log.ToLowerInvariant();
        if(s.Contains("пользователь иб не идентифицирован") || s.Contains("infobase user is not identified"))
            return windowsAuth
                ? "1С не распознала пользователя Windows. Проверьте привязку учётной записи в этой базе."
                : "1С не распознала пользователя базы. Проверьте вход в Конфигуратор в разделе «Аутентификация» (F2).";
        if(s.Contains("лиценз") || s.Contains("license"))return "1С не получила лицензию.";
        if(s.Contains("парол") || s.Contains("аутентиф") || s.Contains("password") || s.Contains("authentication"))
            return "1С отклонила вход. Проверьте данные Конфигуратора в свойствах.";
        if(s.Contains("монопольн") || s.Contains("блокиров") || s.Contains("locked"))
            return "База заблокирована или занята. Повторите позже.";
        if(s.Contains("сокет") || s.Contains("socket") || s.Contains("tcp://") || s.Contains("10013"))
            return "Ошибка сетевого подключения к 1С. Проверьте доступ к серверу из среды запуска.";
        if(Regex.IsMatch(s,@"\bправ(а|ами|ом|о)?\b") || s.Contains("permission to read"))
            return "Недостаточно прав на чтение конфигурации.";
        if(s.Contains("доступ запрещ") || s.Contains("отказано в доступе") || s.Contains("permission denied") || s.Contains("access denied"))
            return "Отказано в доступе. Проверьте ограничения Windows и права пользователя 1С.";
        if(s.Contains("верси") || s.Contains("version"))return "Проверьте совместимость версии клиента с базой и сервером.";
        if(s.Contains("соединен") || s.Contains("сервер") || s.Contains("server"))
            return "Ошибка соединения с 1С. Проверьте сервер, порт и имя базы.";
        return "Конфигуратор не вернул сведения. Проверьте подключение, права и лицензию.";
    }

    internal static ProcessStartInfo Command(Base b,Accounts accounts,string dir)
    {
        var info=Launch.Build(b,accounts,true,"/DumpConfigToFiles",dir,Path.Combine(dir,"result.log"));
        int at=info.ArgumentList.Count-4;
        info.ArgumentList.Insert(at,"-listFile");
        info.ArgumentList.Insert(at+1,Path.Combine(dir,"objects.txt"));
        info.ArgumentList.Add("/DisableSplash");
        info.WindowStyle=ProcessWindowStyle.Hidden;
        return info;
    }

    public static async Task<ConfigInfo> Read(Base b,Accounts accounts,CancellationToken token)
    {
        b.RequireDirect();
        token.ThrowIfCancellationRequested();
        var dir=Directory.CreateTempSubdirectory("StarterMetadata-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir,"objects.txt"),"Configuration",new UTF8Encoding(true));
            var info=Command(b,accounts,dir);
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromMinutes(2));
            token.ThrowIfCancellationRequested();
            using var p=Process.Start(info)??throw new IOException("Не удалось открыть Конфигуратор.");
            try {await p.WaitForExitAsync(deadline.Token);}
            catch(OperationCanceledException)
            {
                if(!p.HasExited)
                {
                    try { p.Kill(); }catch(InvalidOperationException) { }
                    await p.WaitForExitAsync(CancellationToken.None);
                }
                token.ThrowIfCancellationRequested();
                throw new TimeoutException("Конфигуратор не ответил за две минуты.");
            }
            string xml=Path.Combine(dir,"Configuration.xml"),log=Path.Combine(dir,"result.log");
            if(p.ExitCode!=0 || !File.Exists(xml))
            {
                string details=File.Exists(log)?File.ReadAllText(log):"";
                throw new IOException(Failure(details,b.WindowsAuth)+$" Код 1С: {p.ExitCode}.");
            }
            return Parse(xml);
        }
        finally
        {
            // Only this call owns the randomly generated temporary export directory.
            try {Directory.Delete(dir,true);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
}
