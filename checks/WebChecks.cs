using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Starter;
using static Starter.Paths;

static class WebChecks
{
    static void Check(bool ok,string what)
    {
        if(!ok)throw new Exception(what);
        Console.WriteLine("OK  "+what);
    }

    static void Reject(Action run,string text)
    {
        try {run();}
        catch(Exception ex) when(ex is InvalidDataException or InvalidOperationException){Check(true,text);return;}
        throw new Exception(text);
    }

    static V8List Read(string text)=>V8List.FromBytes(Encoding.UTF8.GetBytes(text));

    internal const string WebList="""
            [Торговля · веб]
            ID=5bda7ac7-971c-452a-99bf-24bcfc97549f
            Folder=/Публикации
            Connect=ws="https://demo.invalid/trade/";
            App=WebClient
            Version=8.5
            [Склад · филиал]
            Folder=/Публикации
            Connect=WS="https://demo.invalid:8443/warehouse/";
            App=ThinClient
            Version=8.3.*
            [Бухгалтерия · веб]
            Folder=/Публикации
            Connect=ws="https://example.invalid/accounting/";
            App=Auto
            Version=8
            DefaultVersion=8.5
            """;
    internal static Library Sample()
    {
        var input=Read(WebList);
        var importer=new Exchange(new(),input);
        using var vault=new Vault();
        var list=importer.ImportInto(new(),importer.Rows.ToArray(),false,vault,_=>throw new Exception());
        if(!list.Groups.Contains("Публикации"))list.Groups.Add("Публикации");
        list.Bases[0].Favorite=true;
        list.Bases[0].LastUsed=DateTime.Now;
        list.Bases.Add(new Base{Name="Склад · сервер",Remote=true,Server="demo.invalid",Catalog="warehouse"});
        return list;
    }

    public static void Rules()
    {
        var list=Sample();
        var web=list.Bases[0];
        Check(list.Bases.Count(b=>b.IsWeb)==3 && web.Browser && !list.Bases[1].Browser && list.Bases[2].Version=="8.5","import WS, WebClient, ThinClient, Auto and fallback version");
        var browser=WebPublication.Open(web.Address);
        Check(browser.UseShellExecute && browser.FileName==web.WebUrl && browser.ArgumentList.Count==0 && browser.Arguments=="","browser address only");
        string key=WebPublication.Key("https://DEMO.invalid:443/trade");
        Check(key==web.Key && !key.Equals(WebPublication.Key("https://demo.invalid/Trade"),StringComparison.OrdinalIgnoreCase),"URL host, port and case-sensitive path");
        foreach(var bad in new[]{"file:///C:/bad","javascript:bad","https://user:secret@example.invalid/","https://example.invalid/a?token=secret","https://example.invalid/#token","https://example.invalid/\nother"})
            Reject(()=>WebPublication.Open(bad),"reject unsafe address");
        var rejected=Read("[Bad]\nConnect=ws=\"https://user:SECRET@example.invalid/\";");
        Check(rejected.Bases.Count==0 && rejected.Warnings.Count==1 && !rejected.Warnings.Single().Contains("SECRET"),"invalid URL never echoed in import warning");
        using var vault=new Vault();
        vault.Unlock(list,"fixture-web");
        var accounts=new Accounts{Enterprise=new Login{Name="example-user",Password="secret-test"},Others=[new UserProfile{Label="Тест"}]};
        vault.Seal(web,accounts);
        var export=Full("web.v8i");
        var outgoing=new Exchange(list,V8List.Open(export,true),true);
        outgoing.Export(outgoing.Rows.Where(r=>r.Enabled).ToArray());
        var raw=File.ReadAllText(export);
        var imported=V8List.Open(export);
        Check(raw.Contains("Connect=ws=\"https://demo.invalid/trade/\";") && raw.Contains("App=WebClient") &&
            !raw.Contains("secret-test") && !raw.Contains("example-user") &&
            imported.Bases.Count(b=>b.IsWeb)==3 && !new Exchange(list,imported).Rows.Any(r=>r.Enabled),"v8i export, no secrets and repeat import");
        var restored=Snapshot.Merge(new Library(),list,[web],true,(_,_)=>throw new Exception());
        using var reader=new Vault();
        reader.Unlock(restored,"fixture-web");
        Check(reader.Open(restored.Bases.Single()).Enterprise.Password=="secret-test" && restored.Bases.Single().Browser &&
            restored.Bases.Single().Favorite,"snapshot preserves URL, favorite, profiles and browser preference");
        Reject(()=>Launch.Build(web,accounts,true),"no designer");
        Reject(()=>BackupPlan.Active(web).Validate(web),"no backup");
        Reject(()=>ScheduledJob.Create(web,new(),new()),"no schedules");
        Reject(()=>IntegrityTarget.Resolve(web),"no chdbfl");
        Reject(()=>Launch.CheckedOptions("/WS https://other.invalid/"),"no WS override");
        var fake=Full("1cv8c.exe");
        File.WriteAllText(fake,"test");
        web.Platform=fake;
        var start=Launch.Build(web,accounts,false);
        Check(start.FileName==fake && start.ArgumentList.SequenceEqual(new[]{"ENTERPRISE","/WS",web.Address,"/WA-","/N","example-user","/P","secret-test"}),"thin client uses /WS and 1C credentials");
        web.Platform=Full("1cv8.exe");
        Reject(()=>Launch.Build(web,accounts,false),"no thick client for web");
    }

    static async Task Respond(TcpListener server,int code,string method,CancellationToken token)
    {
        using var socket=await server.AcceptTcpClientAsync(token);
        using var stream=socket.GetStream();
        using var reader=new StreamReader(stream,Encoding.ASCII,leaveOpen:true);
        var first=await reader.ReadLineAsync(token);
        Check(first?.StartsWith(method+" /publication/ ")==true,"HTTP "+method+" to loopback publication");
        while(await reader.ReadLineAsync(token) is {Length:>0} line)
            if(line.StartsWith("Authorization:",StringComparison.OrdinalIgnoreCase) || line.StartsWith("Cookie:",StringComparison.OrdinalIgnoreCase))throw new Exception("unexpected credentials");
        var location=code==302?"Location: /other\r\n":"";
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {code} Test\r\n{location}Content-Length: 0\r\nConnection: close\r\n\r\n"),token);
    }

    static async Task Http()
    {
        using var server=new TcpListener(IPAddress.Loopback,0);
        server.Start();
        var item=new Base{Name="Test",WebUrl=$"http://127.0.0.1:{((IPEndPoint)server.LocalEndpoint).Port}/publication/"};
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(15));
        foreach(int code in new[]{200,401,403,404,405,302})
        {
            var request=Diagnostics.Connection(item,deadline.Token);
            await Respond(server,code,"HEAD",deadline.Token);
            if(code==405)await Respond(server,200,"GET",deadline.Token);
            Check((await request).StartsWith("HTTP "+(code==405?200:code)),"response "+code);
        }
        server.Stop();
        Check((await Diagnostics.Connection(item,default)).Contains("Нет соединения"),"closed port");
    }

    public static async Task Clients()
    {
        foreach(var version in new[]{"8.3","8.5"})
        {
            using var server=new TcpListener(IPAddress.Loopback,0);
            server.Start();
            var b=new Base{Name="Web test",WebUrl=$"http://127.0.0.1:{((IPEndPoint)server.LocalEndpoint).Port}/publication/",
                Version=version,Client=WebPublication.Thin};
            var login=new Accounts();
            var start=Launch.Build(b,login,false);
            Check(Path.GetFileName(start.FileName)=="1cv8c.exe" && FileVersionInfo.GetVersionInfo(start.FileName).FileVersion!.StartsWith(version+"."),"selected "+version+" thin client");
            start.ArgumentList.Add("/DisableStartupMessages");
            start.ArgumentList.Add("/DisableStartupDialogs");
            start.ArgumentList.Add("/Out");
            start.ArgumentList.Add(Full("web-"+version+".log"));
            using var child=Process.Start(start)!;
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(22));
            bool requested=false;
            try
            {
                var ended=child.WaitForExitAsync(timeout.Token);
                while(!ended.IsCompleted && !timeout.IsCancellationRequested)
                {
                    var accept=server.AcceptTcpClientAsync(timeout.Token).AsTask();
                    if(await Task.WhenAny(accept,ended)==ended)break;
                    using var peer=await accept;
                    using var stream=peer.GetStream();
                    using var reader=new StreamReader(stream,Encoding.ASCII,leaveOpen:true);
                    var line=await reader.ReadLineAsync(timeout.Token);
                    if(line?.Contains("/publication/")==true)requested=true;
                    await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"),timeout.Token);
                }
            }
            catch(OperationCanceledException) when(timeout.IsCancellationRequested){}
            finally
            {
                timeout.Cancel();
                if(!child.HasExited){child.Kill();await child.WaitForExitAsync();}
            }
            Check(requested,version+" requested the local publication, expected 404");
        }
    }

    public static void Browser()
    {
        using var server=new TcpListener(IPAddress.Loopback,0);
        server.Start();
        var web=new Base{Name="Starter web test",Client=WebPublication.Browser,WebUrl=$"http://127.0.0.1:{((IPEndPoint)server.LocalEndpoint).Port}/publication/"};
        var list=new Library{Bases=[web]};
        using(var vault=new Vault())
        {
            vault.Unlock(list,"test-browser");
            vault.Seal(web,new Accounts{Enterprise=new Login{Name="not-for-browser",Password="not-for-browser"}});
        }
        Updates.Source="";
        Store.Save(list);
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown,Resources=new ResourceDictionary{Source=new Uri("/Starter;component/Style.xaml",UriKind.Relative)}};
        var main=new Main(list);
        main.Show();
        using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var response=Task.Run(async()=>{
            using var peer=await server.AcceptTcpClientAsync(limit.Token);
            using var stream=peer.GetStream();
            using var reader=new StreamReader(stream,Encoding.ASCII,leaveOpen:true);
            var line=await reader.ReadLineAsync(limit.Token);
            Check(line?.StartsWith("GET /publication/ ")==true,"default browser requested exact URL without credentials");
            while(await reader.ReadLineAsync(limit.Token) is {Length:>0} header)
                if(header.Contains("not-for-browser"))throw new Exception("Unexpected login");
            await stream.WriteAsync("HTTP/1.1 204 No Content\r\nConnection: close\r\n\r\n"u8.ToArray(),limit.Token);
        });
        main.Side.Children.OfType<Button>().First().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        while(!limit.IsCancellationRequested && (!response.IsCompleted || Store.Read(Store.FileName).Bases[0].LastUsed==null))
        {
            main.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
            Thread.Sleep(40);
        }
        response.GetAwaiter().GetResult();
        Check(Store.Read(Store.FileName).Bases[0].LastUsed!=null,"browser launch without unlock recorded in history");
        main.ExitApplication();
        app.Shutdown();
    }

    public static void Run()
    {
        Rules();
        Http().GetAwaiter().GetResult();
        Updates.Source="";
        var data=Sample();
        Store.Save(data);
        File.Copy(Store.FileName,Path.Combine(AppContext.BaseDirectory,"web-example.json"),true);
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"web-example.v8i"),WebList,new UTF8Encoding(true));
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown,Resources=new ResourceDictionary{Source=new Uri("/Starter;component/Style.xaml",UriKind.Relative)}};
        GuideWindow.Register();
        var main=new Main(data){Width=920,Height=450};
        main.Show();
        main.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
        var index=main.Bases.Items.OfType<Entry>().First(row=>row.Item?.Browser==true);
        main.Bases.SelectedItem=index;
        var buttons=main.Side.Children.OfType<Button>().ToList();
        var labels=buttons.Take(2).Select(b=>((StackPanel)b.Content).Children.OfType<TextBlock>().Single().Text);
        Check(labels.SequenceEqual(new[]{WebPublication.Browser,WebPublication.Thin}) && buttons.TakeLast(2).All(b=>!b.IsEnabled),"web side panel");
        Check(!index.Stats.Missing && index.Stats.Size=="—" && index.Icon!=null,"web icon and no file checks");
        var shell=(FrameworkElement)main.Content;
        shell.Margin=new Thickness(0);
        main.UpdateLayout();
        TreeChecks.Render(shell,"web-list");
        var menu=main.Bases.ContextMenu!.Items.OfType<MenuItem>();
        Check(menu.Where(i=>i.Header.ToString() is "Открыть каталог" or "Создать копию базы…" or "Проверить целостность…").Count(i=>!i.IsEnabled)==3,"unavailable actions disabled");
        var tray=main.RebuildTray().Items.OfType<System.Windows.Forms.ToolStripMenuItem>().Where(i=>i.Tag is Guid).ToArray();
        Check(tray.Length==2 && tray.All(i=>i.DropDownItems[0].Text==WebPublication.Browser && i.DropDownItems[1].Text==WebPublication.Thin),"favorite and recent web tray commands");
        void Modal(string action,string image,Action<Window>? inspect=null)
        {
            Exception? failure=null;
            bool seen=false;
            main.Dispatcher.InvokeAsync(()=>{
                var w=app.Windows.OfType<DialogWindow>().LastOrDefault(d=>d.IsVisible);
                try
                {
                    if(w==null)throw new Exception("Dialog missing");
                    inspect?.Invoke(w);
                    if(w.IsVisible)DialogChecks.Render(w,image);
                    seen=true;
                }
                catch(Exception ex){failure=ex;}
                finally {if(w?.IsVisible==true)w.Close();}
            },DispatcherPriority.ApplicationIdle);
            menu.Single(x=>x.Header.ToString()==action).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            if(failure!=null)throw failure;
            Check(seen,action);
        }
        Modal("Свойства информационной базы…","web-editor",w=>{
            var nav=((DockPanel)((DockPanel)w.Content).Children[1]).Children.OfType<ListBox>().Single();
            nav.SelectedIndex=1;
            w.UpdateLayout();
            Check(w.Tag as string=="Веб-публикации" && !((ListBoxItem)nav.ItemContainerGenerator.ContainerFromIndex(3)).IsEnabled,"web help and backup section");
            GuideWindow.Open(w);
            var help=w.OwnedWindows.OfType<GuideWindow>().Single();
            Check(help.Navigation.SelectedItem is HelpTopic{Title:"Веб-публикации"},"web context guide");
            help.Close();
        });
        Modal("Карточка базы…","web-card");
        Modal("Свойства информационной базы…","web-auth",w=>{
            var nav=((DockPanel)((DockPanel)w.Content).Children[1]).Children.OfType<ListBox>().Single();
            nav.SelectedIndex=2;
        });
        Modal("Свойства информационной базы…","web-change",w=>{
            var panel=(DockPanel)w.Content;
            var editor=(DockPanel)panel.Children[1];
            editor.Children.OfType<ListBox>().Single().SelectedIndex=1;
            w.UpdateLayout();
            var fields=(StackPanel)editor.Children.OfType<ScrollViewer>().Single().Content;
            var config=fields.Children.OfType<StackPanel>().Single(x=>x.IsVisible);
            var mode=config.Children.OfType<DockPanel>().SelectMany(row=>row.Children.OfType<ComboBox>()).Single();
            mode.SelectedItem=WebPublication.Thin;
            DialogChecks.Render(w,"web-change");
            var commands=(DockPanel)((Border)panel.Children[0]).Child;
            commands.Children.OfType<StackPanel>().Single().Children.OfType<Button>().Single(btn=>btn.IsDefault)
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        });
        Check(Store.Read(Store.FileName).Bases.First().Client==WebPublication.Thin &&
            labels.SequenceEqual(new[]{WebPublication.Thin,WebPublication.Browser}),"persisted thin preference and swapped commands");
        main.Bases.SelectedItem=main.Bases.Items.OfType<Entry>().First(r=>r.Item?.Remote==true);
        Check(labels.SequenceEqual(new[]{"1С:Предприятие","Конфигуратор"}) && buttons.TakeLast(2).All(b=>b.IsEnabled),"return to direct connection");
        Modal("Добавить базу…","web-add",w=>{
            var panel=(DockPanel)w.Content;
            var editor=(DockPanel)panel.Children[1];
            editor.Children.OfType<DockPanel>().Single().Children.OfType<TextBox>().Single().Text="Новая веб-база";
            editor.Children.OfType<ListBox>().Single().SelectedIndex=1;
            w.UpdateLayout();
            var fields=(StackPanel)editor.Children.OfType<ScrollViewer>().Single().Content;
            fields.Children.OfType<DockPanel>().SelectMany(r=>r.Children.OfType<ComboBox>()).Single().SelectedIndex=2;
            w.UpdateLayout();
            var web=fields.Children.OfType<StackPanel>().Single(p=>p.IsVisible);
            web.Children.OfType<DockPanel>().First().Children.OfType<TextBox>().Single().Text="https://demo.invalid/other/";
            DialogChecks.Render(w,"web-add");
            var commands=(DockPanel)((Border)panel.Children[0]).Child;
            commands.Children.OfType<StackPanel>().Single().Children.OfType<Button>().Single(button=>button.IsDefault)
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        });
        var added=Store.Read(Store.FileName).Bases.Last();
        Check(added is {Browser:true,WebUrl:"https://demo.invalid/other/",BackupPlans.Count:0},"manual entry defaults to browser and has no backup plans");
        var input=new Exchange(new(),Read(WebList));
        main.Dispatcher.InvokeAsync(()=>{
            var w=app.Windows.OfType<DialogWindow>().Single(d=>d.IsVisible);
            DialogChecks.Render(w,"web-import");
            w.Close();
        },DispatcherPriority.ApplicationIdle);
        Starter.Main.SelectChanges(input,"Список 1С → Стартер","ibases.v8i",false,out _);
        Check(input.Rows.Count(c=>c.Enabled && c.Item?.IsWeb==true)==3 && input.Notes.Count==0,"three web bases available for import");
        main.ExitApplication();
        app.Shutdown();
    }
}
