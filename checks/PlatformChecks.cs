using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.IO;
using System.Net;
using System.Net.Sockets;
using Starter;
using static Starter.Paths;

static class PlatformChecks
{
    static void Verify(bool ok,string text)
    {
        if(!ok)throw new InvalidOperationException(text);
        Console.WriteLine("OK  "+text);
    }

    public static async Task Run(Base original)
    {
        var file=Clone(original);
        file.Config="Вручную";
        file.Release="2.0";
        var cache=new ConfigCache();
        var denied=ConfigReader.Failure("Недостаточно прав для выполнения операции.");
        const string unidentified="Пользователь ИБ не идентифицирован\r\n";
        Verify(ConfigReader.Failure("Ошибка отправки запроса на сервер").Contains("соединения") &&
            ConfigReader.Failure("Windows socket error 10013: access denied").Contains("сетевого") &&
            ConfigReader.Failure("Access denied").Contains("Windows"),"network failure is not proof of missing 1C rights");
        Verify(ConfigReader.Failure(unidentified,true).Contains("Windows") &&
            ConfigReader.Failure(unidentified).Contains("Аутентификация") &&
            !ConfigReader.Failure(unidentified).Contains("Windows"),"unidentified user differs from missing rights and license failures");
        cache.Record(file,null,denied);
        Verify(denied.Contains("прав") && cache.Get(file)?.Info==null && file.Config=="Вручную" && file.Release=="2.0","denied access preserves manual values");
        file.Platform=Full(@"fixture\1cv8.exe");
        Directory.CreateDirectory(Full("fixture"));
        File.WriteAllText(file.Platform,"test client");
        cache.SetAuto(file,true);
        var info=new ConfigInfo("Проверка","3.0");
        cache.Record(file,info,"");
        var last=cache.Get(file)!.Confirmed;
        cache.Record(file,null,denied);
        var prior=new ConfigCache().Get(file)!;
        Verify(prior.Info==info && prior.Confirmed==last && prior.Error==denied && prior.Auto && !prior.Due,"persistent cache, failure and daily limit");
        var changed=Clone(file); changed.Folder="Elsewhere";
        var copy=Backup.NewBase(file,"Копия","Копия настроек","Копии");
        Verify(cache.Get(changed)==null && cache.Get(copy)==null && copy.InheritedConfiguration,"other connection and copied base unverified");
        cache.Forget(file);
        file.Platform="";
        Verify(await Diagnostics.Connection(file,default)=="Файл 1Cv8.1CD доступен для чтения.","readable 1CD");
        Verify((await Diagnostics.Connection(changed,default)).Contains("не найден"),"missing 1CD");
        using var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        int port=((IPEndPoint)listener.LocalEndpoint).Port;
        var remote=new Base{Remote=true,Name="Проба",Server="127.0.0.1:"+port,Catalog="demo"};
        var ok=await Diagnostics.Connection(remote,default);
        listener.Stop();
        var offline=await Diagnostics.Connection(remote,default);
        Verify(ok.Contains("проверки входа") && offline.Contains("Нет соединения") && Diagnostics.Endpoint("server").Port==1541,"local TCP listener, closed port and default");
        var config=Full("sample.cfg");
        var custom=Directory.CreateDirectory(Full(@"Платформы\Особый каталог\bin")).FullName;
        File.WriteAllText(config,"InstalledLocation = \"Платформы\"\r\nInstalledLocation=Платформы\r\n");
        var bad=PlatformCatalog.Scan(["Missing", "Unknown.exe"],[],[config]);
        Verify(bad.Clients.Count==0 && bad.Sources.Count==3,"missing paths and repeated InstalledLocation");
        var standard=Platform.Installed().FirstOrDefault(x=>x.Thick && x.Thin);
        if(standard==null)return;

        var thick=Path.Combine(custom,"1cv8.exe");
        var thin=Path.Combine(custom,"1cv8c.exe");
        File.Copy(standard.PathTo(false),thick);
        File.Copy(standard.PathTo(true),thin);
        string[] manual=["Платформы",custom,thick,thin,custom.ToUpperInvariant()];
        var scan=PlatformCatalog.Scan(manual,[],[config]);
        Verify(scan.Clients.Count==1 && scan.Clients[0].Bits==standard.Bits &&
            scan.Clients[0].Release==standard.Release && scan.Clients[0].Thin && scan.Clients[0].Thick,
            "version from EXE, architecture, duplicate folder / client paths");
        var cfgOnly=PlatformCatalog.Scan([],[],[config]);
        Verify(cfgOnly.Clients.Single().Source=="1CEStart.cfg","InstalledLocation with a non-version directory");
        try
        {
            PlatformCatalog.Apply([thick],PlatformCatalog.Scan([thick]));
            PlatformCatalog.Invalidate();
            file.Version=remote.Version=standard.Release.ToString();
            file.Bits=remote.Bits=standard.Bits;
            remote.Client="Тонкий клиент";
            Verify(Launch.Resolve(file,false)==thick && Launch.Resolve(remote,false)==thin && Launch.Resolve(remote,true)==thick,
                "manual EXE after catalog reload, two profiles, Designer and thin client");
            var cmd=ConfigReader.Command(remote,new Accounts(),Root);
            Verify(cmd.ArgumentList.Contains("/S") && cmd.ArgumentList.Contains(remote.Address) &&
                cmd.ArgumentList.Contains("-listFile") && !cmd.ArgumentList.Contains("/Execute"),"server metadata command");
            PlatformCatalog.Apply([],PlatformCatalog.Scan([]));
            Verify(File.Exists(thick) && Launch.Resolve(file,false)!=thick,"forget path without deleting the platform");
        }
        finally { PlatformCatalog.Apply([],PlatformCatalog.Scan([])); }
    }

    static IEnumerable<Button> Buttons(DependencyObject parent)
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
        {
            var child=VisualTreeHelper.GetChild(parent,i);
            if(child is Button button)yield return button;
            foreach(var b in Buttons(child))yield return b;
        }
    }

    public static void RunMetadataUI(Library library)
    {
        var app=new Application{Resources=new ResourceDictionary{Source=new Uri("/Starter;component/Style.xaml",UriKind.Relative)}};
        Updates.Source="";
        var auto=library.Bases[0];
        var manual=library.Bases[1];
        var cache=new ConfigCache();
        cache.SetAuto(auto,true);
        Store.Save(library);
        var main=new Main(library);
        main.Show();
        bool pressed=false;
        var deadline=DateTime.UtcNow.AddSeconds(70);
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(300)};
        timer.Tick+=(_,_)=>{
            var card=app.Windows.OfType<Window>().FirstOrDefault(w=>w.Title=="Карточка базы");
            if(card==null)return;
            if(!pressed)
            {
                var update=Buttons(card).FirstOrDefault(x=>x.Content as string=="Обновить сведения");
                if(update!=null)
                {
                    pressed=true;
                    update.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
            }
            var saved=new ConfigCache();
            if((saved.Get(auto)?.Attempt!=null && saved.Get(manual)?.Attempt!=null) || DateTime.UtcNow>deadline)
            {
                timer.Stop();
                card.Close();
            }
        };
        timer.Start();
        main.ShowInfo(manual);
        timer.Stop();
        var result=new ConfigCache();
        foreach(var b in library.Bases)
        {
            var item=result.Get(b);
            Verify(item?.Info==new ConfigInfo(b==auto?"Стартер85":"Стартер83","2.7.19.508") && item.Confirmed!=null &&
                item.Auto==(b==auto) && main.Bases.Items.OfType<Entry>().Any(e=>e.Item?.Id==b.Id && e.Release=="2.7.19.508"),
                $"{b.Version} {(b==auto?"auto":"Ctrl+I")} metadata and list: {item?.Info} {item?.Error}");
        }
        main.ExitApplication();
        app.Shutdown();
    }
}
