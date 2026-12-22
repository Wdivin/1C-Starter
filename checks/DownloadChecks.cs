using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Starter;
using static Starter.Paths;

static class DownloadChecks
{
    static void Check(bool valid,string description)
    {
        if(!valid)throw new Exception(description);
        Console.WriteLine("OK  "+description);
    }
    sealed class Sink(Action<DownloadProgress> callback):IProgress<DownloadProgress>
    {
        public void Report(DownloadProgress value)=>callback(value);
    }
    sealed class Server(Func<HttpRequestMessage,int,HttpResponseMessage> reply):HttpMessageHandler
    {
        internal int Count;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
            =>Task.FromResult(reply(request,++Count));
    }

    sealed class Stall(byte[] bytes):MemoryStream(bytes)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken token=default)
        {
            if(Position==Length)await Task.Delay(Timeout.Infinite,token);
            return await base.ReadAsync(buffer,token);
        }
    }

    static HttpResponseMessage Body(Stream input,long? size=null,int? from=null)
    {
        var response=new HttpResponseMessage(from.HasValue?HttpStatusCode.PartialContent:HttpStatusCode.OK)
            {Content=new StreamContent(input)};
        response.Content.Headers.ContentLength=size;
        if(from.HasValue)response.Content.Headers.ContentRange=new ContentRangeHeaderValue(from.Value,from.Value+size!.Value-1,from.Value+size.Value);
        return response;
    }

    public static async Task Transport()
    {
        async Task<byte[]> Read(Server server,CancellationToken token=default,Action<DownloadProgress>? report=null,int wait=1)
        {
            using var http=new HttpClient(server){Timeout=Timeout.InfiniteTimeSpan};
            using var file=new MemoryStream();
            var transfer=new UpdateTransfer(http,TimeSpan.FromMilliseconds(300),TimeSpan.FromMilliseconds(wait));
            await transfer.Download("https://example.invalid/app",file,16,token,new Sink(p=>report?.Invoke(p)),true);
            return file.ToArray();
        }
        var retries=new List<int>();
        var range=new Server((r,i)=>{
            if(i==1)return Body(new MemoryStream("abc"u8.ToArray()),6);
            Check(r.Headers.Range?.Ranges.Single().From==3,"retry requests remaining bytes");
            if(i==2)return new(HttpStatusCode.ServiceUnavailable);
            return Body(new MemoryStream("def"u8.ToArray()),3,3);
        });
        var result=await Read(range,report:p=>{if(p.Retry!=0)retries.Add(p.Retry);});
        Check(result.SequenceEqual("abcdef"u8.ToArray()) && retries.SequenceEqual([1,2]),"interrupted response, 503, resume without duplicate bytes");
        var full=new Server((r,i)=>i==1?Body(new Stall("abc"u8.ToArray()),6):Body(new MemoryStream("abcdef"u8.ToArray()),6));
        Check((await Read(full)).SequenceEqual(result) && full.Count==2,"idle timeout and full response when Range ignored");
        var stalled=new Server((r,i)=>Body(new Stall([]),6));
        try {await Read(stalled);throw new Exception("No idle timeout");}
        catch(TimeoutException){Check(stalled.Count==3,"two retries then stop");}
        var invalid=new Server((r,i)=>i==1?Body(new MemoryStream("abc"u8.ToArray()),6):Body(new MemoryStream("xyz"u8.ToArray()),3,1));
        try {await Read(invalid);throw new Exception("invalid offset accepted");}
        catch(InvalidDataException){Check(invalid.Count==2,"invalid range rejected");}
        var oversized=new Server((r,i)=>Body(new MemoryStream(new byte[17]),17));
        try {await Read(oversized);throw new Exception("size limit ignored");}
        catch(InvalidDataException){Check(oversized.Count==1,"oversize is not retried");}
        var missing=new Server((r,i)=>new(HttpStatusCode.NotFound));
        try {await Read(missing);throw new Exception("404 accepted");}
        catch(HttpRequestException){Check(missing.Count==1,"404 is not retried");}
        using var cancel=new CancellationTokenSource();
        var again=new Server((r,i)=>new(HttpStatusCode.BadGateway));
        try {await Read(again,cancel.Token,p=>{if(p.Retry==1)cancel.Cancel();},3000);throw new Exception("cancel ignored");}
        catch(OperationCanceledException){Check(again.Count==1,"cancel during retry delay");}
        Check(new DownloadProgress(2048,null).Amount==Cache.Format(2048) && new DownloadProgress(43,100).Amount=="43 %","unknown length and percentage");
    }
    public static void Run(string folder)
    {
        Transport().GetAwaiter().GetResult();
        Reconnect().GetAwaiter().GetResult();
        var manifest=File.ReadAllText(Path.Combine(folder,"release.json"));
        var signed=Updates.Verify(manifest,true);
        var exe=Path.Combine(folder,"unpack","Starter.exe");
        Updates.Source="";
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown,
            Resources=new ResourceDictionary{Source=new Uri("/Starter;component/Style.xaml",UriKind.Relative)}};
        var main=new Main(WebChecks.Sample()){Width=750,Height=410};
        main.Show();
        ((FrameworkElement)main.Content).Margin=new Thickness(0);
        void Wait(Func<bool> condition)
        {
            var clock=Stopwatch.StartNew();
            do
            {
                main.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
                if(condition())return;
                Thread.Sleep(15);
            }while(clock.Elapsed.TotalSeconds<12);
            throw new TimeoutException("UI did not reach expected state: "+main.DownloadLabel.Text);
        }
        Wait(()=>main.IsLoaded);
        Updates.Source=Updates.GitHub;
        var old=new Version(0,9,1,0);
        bool stall=true;
        var server=new Server((r,i)=>r.RequestUri!.AbsolutePath.EndsWith("release.json")?
            new(HttpStatusCode.OK){Content=new StringContent(manifest)}:
            stall?Body(new Stall(new byte[43000]),100000):Body(File.OpenRead(exe),new FileInfo(exe).Length));
        using var http=new HttpClient(server){Timeout=Timeout.InfiniteTimeSpan};
        var transfer=new UpdateTransfer(http,TimeSpan.FromSeconds(10),TimeSpan.FromMilliseconds(100));
        Task Start()=>main.RunUpdate(false,(token,progress)=>Updates.Check(old,token,progress,transfer));
        var first=Start();
        Wait(()=>main.UpdateActivity.IsVisible && main.DownloadLabel.Text.Contains("43 %"));
        Check(!main.UpdateReady.IsVisible && main.UpdateActivity.ActualWidth<200,"compact header while loading");
        TreeChecks.Render((FrameworkElement)main.Content,"update-progress");
        Check(Start().IsCompleted && server.Count==2,"single active transfer");
        main.UpdateActivity.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Wait(()=>first.IsCompleted);
        first.GetAwaiter().GetResult();
        Check(!main.UpdateActivity.IsVisible && !main.UpdateReady.IsVisible && Updates.Pending==null &&
            !Directory.EnumerateFiles(Full(".update")).Any() && server.Count==2,"cancel button stops active read and removes temporary file");
        stall=false;
        var next=Start();
        Wait(()=>next.IsCompleted);
        next.GetAwaiter().GetResult();
        Check(Updates.ReadyVersion?.ToString()==signed.Version && main.UpdateReady.IsVisible && !main.UpdateActivity.IsVisible,
            "new check succeeds after cancellation, signed EXE ready");
        Updates.Source="";
        main.ShowUpdate(null);
        Updates.Source=Updates.GitHub;
        stall=true;
        var closing=Start();
        Wait(()=>main.UpdateActivity.IsVisible && main.DownloadLabel.Text.Contains("43 %"));
        main.ExitApplication();
        main.FinishDownload();
        Wait(()=>closing.IsCompleted);
        closing.GetAwaiter().GetResult();
        Check(Updates.Pending==null && !Directory.EnumerateFiles(Full(".update"),"*.tmp").Any(),
            "exit during read removes incomplete download without installing");
        app.Shutdown();
    }

    static async Task Reconnect()
    {
        using var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        var url="http://127.0.0.1:"+((IPEndPoint)listener.LocalEndpoint).Port+"/broken";
        using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(12));
        using var output=new MemoryStream();
        var token=stop.Token;
        var transfer=UpdateTransfer.Default.Download(url,output,12,token,resume:true);
        for(int i=0;i<2;i++)
        {
            using var peer=await listener.AcceptTcpClientAsync(token);
            using var stream=peer.GetStream();
            using var reader=new StreamReader(stream,Encoding.ASCII,leaveOpen:true);
            bool range=false;
            while(await reader.ReadLineAsync(token) is {Length:>0} line)
                if(line.Equals("Range: bytes=3-",StringComparison.OrdinalIgnoreCase))range=true;
            Check(range==(i==1),"loopback request #"+(i+1));
            var headers=i==0?"200 OK\r\nContent-Length: 6":"206 Partial Content\r\nContent-Length: 3\r\nContent-Range: bytes 3-5/6";
            await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 "+headers+"\r\nConnection: close\r\n\r\n"+(i==0?"abc":"def")),token);
        }
        await transfer;
        Check(Encoding.ASCII.GetString(output.ToArray())=="abcdef","real TCP disconnect and Range recovery");
    }

    public static async Task Slow()
    {
        using var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        var url="http://127.0.0.1:"+((IPEndPoint)listener.LocalEndpoint).Port+"/slow";
        using var stop=new CancellationTokenSource(TimeSpan.FromMinutes(5));
        var token=stop.Token;
        var watch=Stopwatch.StartNew();
        using var output=new MemoryStream();
        int last=-1;
        var transfer=UpdateTransfer.Default.Download(url,output,500_000,token,new Sink(p=>{
            if(p.Retry!=0)throw new Exception("Unexpected retry");
            int step=(int)p.Received/30720;
            if(step>last){last=step;Console.WriteLine($"{watch.Elapsed.TotalSeconds:F1} s  {p.Amount}");}
        }),true);
        using var peer=await listener.AcceptTcpClientAsync(token);
        using var stream=peer.GetStream();
        using var reader=new StreamReader(stream,Encoding.ASCII,leaveOpen:true);
        while(await reader.ReadLineAsync(token) is {Length:>0}){}
        const int blocks=187;
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Length: {blocks*1024}\r\nConnection: close\r\n\r\n"),token);
        for(int i=0;i<blocks;i++)
        {
            if(i>0)await Task.Delay(1000,token);
            await stream.WriteAsync(Enumerable.Repeat((byte)i,1024).ToArray(),token);
        }
        await transfer;
        Check(watch.Elapsed.TotalSeconds>180 && output.Length==blocks*1024 &&
            output.ToArray().Select((b,i)=>b==i/1024).All(x=>x),"continuous download exceeds 3 minutes without restarting");
    }
}
